using System;
using System.IO;
using System.IO.Compression;
using System.Threading;
using NormalMapDraw.Core;

namespace NormalMapDraw.Export.Maps
{
    /// <summary>
    /// Output pixel layouts supported by <see cref="SafePngEncoder"/>.
    /// </summary>
    public enum PngFormat
    {
        /// <summary>8-bit truecolor RGB (color type 2).</summary>
        Rgb8 = 0,

        /// <summary>16-bit grayscale (color type 0).</summary>
        Grayscale16 = 1,
    }

    /// <summary>
    /// Row-oriented pixel source for the PNG encoder. Rows are requested in
    /// PNG order: row 0 is the top row of the image.
    /// </summary>
    public interface IPngRowReader
    {
        int Width { get; }

        int Height { get; }

        /// <summary>Bytes per row, excluding the PNG filter byte.</summary>
        int RowBytes { get; }

        void CopyRow(int rowFromTop, byte[] destination, CancellationToken cancellationToken);
    }

    /// <summary>
    /// Minimal safe PNG encoder: filter type 0 (None), raw Deflate inside a
    /// zlib stream, CRC32 chunk checksums and big-endian integer fields. It
    /// does not use Unity's ImageConversion/Editor APIs, enforces dimension and
    /// byte limits, streams IDAT data in bounded chunks and honors cancellation.
    /// </summary>
    public sealed class SafePngEncoder
    {
        public const int MaxDimension = ProjectSchema.MaxCanvasDimension;
        public const long MaxUncompressedBytes = 64L * 1024 * 1024;
        public const int IdatChunkSize = 1024 * 1024;

        private static readonly byte[] Signature =
        {
            0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A,
        };

        private static readonly byte[] IhdrType = { 0x49, 0x48, 0x44, 0x52 };
        private static readonly byte[] IdatType = { 0x49, 0x44, 0x41, 0x54 };
        private static readonly byte[] IendType = { 0x49, 0x45, 0x4E, 0x44 };

        public void Encode(
            Stream output,
            PngFormat format,
            IPngRowReader rows,
            CancellationToken cancellationToken)
        {
            if (output == null)
            {
                throw new ArgumentNullException(nameof(output));
            }

            if (rows == null)
            {
                throw new ArgumentNullException(nameof(rows));
            }

            ValidateDimensions(rows.Width, rows.Height);
            int bytesPerPixel = format == PngFormat.Grayscale16 ? 2 : 3;
            if (rows.RowBytes != rows.Width * bytesPerPixel)
            {
                throw new MapExportException(
                    MapExportError.InvalidMap,
                    $"Row size {rows.RowBytes} does not match {rows.Width} pixels at {bytesPerPixel} bytes per pixel.");
            }

            long uncompressedBytes = (long)rows.Height * (rows.RowBytes + 1L);
            if (uncompressedBytes > MaxUncompressedBytes)
            {
                throw new MapExportException(
                    MapExportError.InvalidMap,
                    $"Uncompressed PNG data would be {uncompressedBytes} bytes; maximum is {MaxUncompressedBytes}.");
            }

            cancellationToken.ThrowIfCancellationRequested();
            output.Write(Signature, 0, Signature.Length);
            WriteIhdr(output, rows.Width, rows.Height, format, cancellationToken);

            var idat = new IdatChunkWriter(output, cancellationToken);
            idat.Write(new byte[] { 0x78, 0x01 }, 0, 2);
            var adler = new Adler32();
            using (var deflate = new DeflateStream(idat, CompressionLevel.Fastest, leaveOpen: true))
            {
                var row = new byte[rows.RowBytes];
                for (int y = 0; y < rows.Height; y++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    rows.CopyRow(y, row, cancellationToken);
                    deflate.WriteByte(0);
                    adler.Append(0);
                    deflate.Write(row, 0, row.Length);
                    adler.Append(row);
                }
            }

            idat.Write(adler.ToBigEndianBytes(), 0, 4);
            idat.FlushFinalChunk();
            WriteChunk(output, IendType, null, 0, cancellationToken);
        }

        private static void ValidateDimensions(int width, int height)
        {
            if (width <= 0 || width > MaxDimension)
            {
                throw new MapExportException(
                    MapExportError.InvalidMap,
                    $"PNG width {width} is outside the supported range 1..{MaxDimension}.");
            }

            if (height <= 0 || height > MaxDimension)
            {
                throw new MapExportException(
                    MapExportError.InvalidMap,
                    $"PNG height {height} is outside the supported range 1..{MaxDimension}.");
            }
        }

        private static void WriteIhdr(
            Stream output,
            int width,
            int height,
            PngFormat format,
            CancellationToken cancellationToken)
        {
            var data = new byte[13];
            WriteBigEndianUInt32(data, 0, (uint)width);
            WriteBigEndianUInt32(data, 4, (uint)height);
            data[8] = format == PngFormat.Grayscale16 ? (byte)16 : (byte)8;
            data[9] = format == PngFormat.Grayscale16 ? (byte)0 : (byte)2;
            data[10] = 0; // compression method: deflate
            data[11] = 0; // filter method: adaptive (only type 0 used here)
            data[12] = 0; // interlace: none
            WriteChunk(output, IhdrType, data, data.Length, cancellationToken);
        }

        private static void WriteChunk(
            Stream output,
            byte[] type,
            byte[] data,
            int dataLength,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            WriteBigEndianUInt32(output, (uint)dataLength);
            output.Write(type, 0, type.Length);
            if (dataLength > 0)
            {
                output.Write(data, 0, dataLength);
            }

            uint crc = Crc32.Compute(type, 0, type.Length, data, 0, dataLength);
            WriteBigEndianUInt32(output, crc);
        }

        private static void WriteBigEndianUInt32(Stream output, uint value)
        {
            output.WriteByte((byte)(value >> 24));
            output.WriteByte((byte)(value >> 16));
            output.WriteByte((byte)(value >> 8));
            output.WriteByte((byte)value);
        }

        private static void WriteBigEndianUInt32(byte[] destination, int offset, uint value)
        {
            destination[offset] = (byte)(value >> 24);
            destination[offset + 1] = (byte)(value >> 16);
            destination[offset + 2] = (byte)(value >> 8);
            destination[offset + 3] = (byte)value;
        }

        /// <summary>
        /// Accumulates compressed zlib bytes and emits them as bounded IDAT
        /// chunks. Once a write fails (for example cancellation) the writer
        /// becomes inert so disposal of the deflate stream cannot mask the
        /// original exception.
        /// </summary>
        private sealed class IdatChunkWriter : Stream
        {
            private readonly Stream _output;
            private readonly CancellationToken _cancellationToken;
            private readonly byte[] _buffer = new byte[IdatChunkSize];
            private int _position;
            private bool _failed;

            public IdatChunkWriter(Stream output, CancellationToken cancellationToken)
            {
                _output = output;
                _cancellationToken = cancellationToken;
            }

            public override bool CanRead => false;

            public override bool CanSeek => false;

            public override bool CanWrite => true;

            public override long Length => throw new NotSupportedException();

            public override long Position
            {
                get => throw new NotSupportedException();
                set => throw new NotSupportedException();
            }

            public override void Flush()
            {
                FlushFinalChunk();
            }

            public override void Write(byte[] buffer, int offset, int count)
            {
                if (_failed)
                {
                    return;
                }

                ThrowIfCanceled();
                while (count > 0)
                {
                    int copy = Math.Min(_buffer.Length - _position, count);
                    Buffer.BlockCopy(buffer, offset, _buffer, _position, copy);
                    _position += copy;
                    offset += copy;
                    count -= copy;
                    if (_position == _buffer.Length)
                    {
                        FlushChunk();
                        ThrowIfCanceled();
                    }
                }
            }

            public override int Read(byte[] buffer, int offset, int count)
            {
                throw new NotSupportedException();
            }

            public override long Seek(long offset, SeekOrigin origin)
            {
                throw new NotSupportedException();
            }

            public override void SetLength(long value)
            {
                throw new NotSupportedException();
            }

            public void FlushFinalChunk()
            {
                if (_position > 0 && !_failed)
                {
                    FlushChunk();
                }
            }

            private void FlushChunk()
            {
                WriteBigEndianUInt32(_output, (uint)_position);
                _output.Write(IdatType, 0, IdatType.Length);
                _output.Write(_buffer, 0, _position);
                uint crc = Crc32.Compute(IdatType, 0, IdatType.Length, _buffer, 0, _position);
                WriteBigEndianUInt32(_output, crc);
                _position = 0;
            }

            private void ThrowIfCanceled()
            {
                if (_cancellationToken.IsCancellationRequested)
                {
                    _failed = true;
                    throw new OperationCanceledException(_cancellationToken);
                }
            }
        }

        private sealed class Adler32
        {
            private const uint Modulo = 65521u;
            private const int ReduceInterval = 1024;
            private uint _s1 = 1;
            private uint _s2;

            public void Append(byte value)
            {
                _s1 = (_s1 + value) % Modulo;
                _s2 = (_s2 + _s1) % Modulo;
            }

            public void Append(byte[] data)
            {
                int index = 0;
                while (index < data.Length)
                {
                    int end = Math.Min(index + ReduceInterval, data.Length);
                    while (index < end)
                    {
                        _s1 += data[index];
                        _s2 += _s1;
                        index++;
                    }

                    _s1 %= Modulo;
                    _s2 %= Modulo;
                }
            }

            public byte[] ToBigEndianBytes()
            {
                uint value = (_s2 << 16) | _s1;
                return new[]
                {
                    (byte)(value >> 24),
                    (byte)(value >> 16),
                    (byte)(value >> 8),
                    (byte)value,
                };
            }
        }

        private static class Crc32
        {
            private const uint Polynomial = 0xEDB88320u;
            private static readonly uint[] Table = BuildTable();

            public static uint Compute(
                byte[] first,
                int firstOffset,
                int firstCount,
                byte[] second,
                int secondOffset,
                int secondCount)
            {
                uint crc = 0xFFFFFFFFu;
                crc = Update(crc, first, firstOffset, firstCount);
                crc = Update(crc, second, secondOffset, secondCount);
                return crc ^ 0xFFFFFFFFu;
            }

            private static uint Update(uint crc, byte[] data, int offset, int count)
            {
                for (int i = offset; i < offset + count; i++)
                {
                    crc = Table[(crc ^ data[i]) & 0xFF] ^ (crc >> 8);
                }

                return crc;
            }

            private static uint[] BuildTable()
            {
                var table = new uint[256];
                for (uint i = 0; i < table.Length; i++)
                {
                    uint value = i;
                    for (int bit = 0; bit < 8; bit++)
                    {
                        value = (value & 1) != 0 ? Polynomial ^ (value >> 1) : value >> 1;
                    }

                    table[i] = value;
                }

                return table;
            }
        }
    }
}
