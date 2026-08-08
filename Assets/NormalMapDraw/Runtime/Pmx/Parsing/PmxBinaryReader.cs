using System;
using System.IO;
using System.Text;
using System.Threading;
using UnityEngine;

namespace NormalMapDraw.Pmx.Parsing
{
    /// <summary>
    /// Little-endian stream reader for the PMX binary layout. Tracks a logical
    /// byte offset without requiring the underlying stream to be seekable and
    /// enforces bounded text and skip sizes before allocating.
    /// </summary>
    internal sealed class PmxBinaryReader
    {
        private const int SkipBufferSize = 8192;

        private readonly BinaryReader _reader;
        private readonly byte[] _skipBuffer = new byte[SkipBufferSize];
        private long _offset;
        private long _textBytes;

        public PmxBinaryReader(Stream stream)
        {
            _reader = new BinaryReader(stream ?? throw new ArgumentNullException(nameof(stream)), Encoding.UTF8, leaveOpen: true);
        }

        public string Section { get; set; } = "header";

        public Encoding TextEncoding { get; set; } = Encoding.UTF8;

        public int MaxTextBytes { get; set; } = 1_048_576;

        public long MaxTotalTextBytes { get; set; } = 64L * 1024L * 1024L;

        public long MaxTotalBytes { get; set; } = 1024L * 1024L * 1024L;

        public byte VertexIndexSize { get; set; } = 4;

        public byte TextureIndexSize { get; set; } = 4;

        public byte MaterialIndexSize { get; set; } = 4;

        public byte BoneIndexSize { get; set; } = 4;

        public byte MorphIndexSize { get; set; } = 4;

        public byte RigidIndexSize { get; set; } = 4;

        public long Offset => _offset;

        public byte ReadByte()
        {
            EnsureCanRead(1);
            int value = _reader.ReadByte();
            if (value < 0)
            {
                throw new EndOfStreamException();
            }

            _offset += 1;
            return (byte)value;
        }

        public short ReadInt16()
        {
            EnsureCanRead(2);
            short value = _reader.ReadInt16();
            _offset += 2;
            return value;
        }

        public ushort ReadUInt16()
        {
            EnsureCanRead(2);
            ushort value = _reader.ReadUInt16();
            _offset += 2;
            return value;
        }

        public int ReadInt32()
        {
            EnsureCanRead(4);
            int value = _reader.ReadInt32();
            _offset += 4;
            return value;
        }

        public uint ReadUInt32()
        {
            EnsureCanRead(4);
            uint value = _reader.ReadUInt32();
            _offset += 4;
            return value;
        }

        public float ReadSingle()
        {
            EnsureCanRead(4);
            float value = _reader.ReadSingle();
            _offset += 4;
            return value;
        }

        public byte[] ReadBytes(int count)
        {
            if (count < 0)
            {
                throw Error($"Cannot read a negative byte count ({count}).");
            }

            EnsureCanRead(count);

            byte[] data = _reader.ReadBytes(count);
            if (data.Length != count)
            {
                throw new EndOfStreamException();
            }

            _offset += count;
            return data;
        }

        public string ReadText(string what)
        {
            int length = ReadInt32();
            if (length < 0 || length > MaxTextBytes)
            {
                throw Error($"Text field '{what}' has invalid byte length {length} (limit {MaxTextBytes}).");
            }

            if (length == 0)
            {
                return string.Empty;
            }

            if (_textBytes > MaxTotalTextBytes - length)
            {
                throw Error($"Total PMX text exceeds the {MaxTotalTextBytes}-byte limit.");
            }

            if (TextEncoding.CodePage == 1200 && (length & 1) != 0)
            {
                throw Error($"UTF-16 text field '{what}' has odd byte length {length}.");
            }

            _textBytes += length;
            byte[] bytes = ReadBytes(length);
            return TextEncoding.GetString(bytes).TrimEnd('\0');
        }

        public int ReadVertexIndex(string what)
        {
            return ReadUnsignedIndex(VertexIndexSize, what);
        }

        public int ReadSignedBoneIndex(string what)
        {
            return ReadSignedIndex(BoneIndexSize, what);
        }

        public int ReadSignedTextureIndex(string what)
        {
            return ReadSignedIndex(TextureIndexSize, what);
        }

        public int ReadSignedMaterialIndex(string what)
        {
            return ReadSignedIndex(MaterialIndexSize, what);
        }

        public int ReadSignedMorphIndex(string what)
        {
            return ReadSignedIndex(MorphIndexSize, what);
        }

        public int ReadSignedRigidIndex(string what)
        {
            return ReadSignedIndex(RigidIndexSize, what);
        }

        public Vector2 ReadVector2(string what)
        {
            float x = ReadSingle();
            float y = ReadSingle();
            return new Vector2(x, y);
        }

        public Vector3 ReadVector3(string what)
        {
            float x = ReadSingle();
            float y = ReadSingle();
            float z = ReadSingle();
            return new Vector3(x, y, z);
        }

        public Vector4 ReadVector4(string what)
        {
            float x = ReadSingle();
            float y = ReadSingle();
            float z = ReadSingle();
            float w = ReadSingle();
            return new Vector4(x, y, z, w);
        }

        public void SkipBytes(long count, string what, CancellationToken cancellationToken = default)
        {
            if (count < 0)
            {
                throw Error($"Cannot skip negative byte count {count} for '{what}'.");
            }

            EnsureCanRead(count);

            long remaining = count;
            while (remaining > 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
                int chunk = (int)Math.Min(remaining, _skipBuffer.Length);
                int read = _reader.Read(_skipBuffer, 0, chunk);
                if (read <= 0)
                {
                    throw new EndOfStreamException();
                }

                _offset += read;
                remaining -= read;
            }
        }

        public long SkipToEnd(CancellationToken cancellationToken = default)
        {
            long skipped = 0;
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                long capacity = MaxTotalBytes - _offset;
                if (capacity <= 0)
                {
                    if (_reader.ReadByte() < 0) break;
                    throw Error($"PMX stream exceeds the {MaxTotalBytes}-byte file limit.");
                }

                int chunk = (int)Math.Min(capacity, _skipBuffer.Length);
                int read = _reader.Read(_skipBuffer, 0, chunk);
                if (read <= 0)
                {
                    break;
                }

                _offset += read;
                skipped += read;
            }

            return skipped;
        }

        private int ReadUnsignedIndex(byte size, string what)
        {
            switch (size)
            {
                case 1:
                    return ReadByte();
                case 2:
                    return ReadUInt16();
                case 4:
                {
                    uint value = ReadUInt32();
                    if (value > int.MaxValue)
                    {
                        throw Error($"Index field '{what}' value {value} exceeds the supported 32-bit vertex index limit.");
                    }

                    return (int)value;
                }
                default:
                    throw Error($"Unsupported index size {size} for '{what}'.");
            }
        }

        private int ReadSignedIndex(byte size, string what)
        {
            switch (size)
            {
                case 1:
                {
                    byte value = ReadByte();
                    if (value == 0xFF)
                    {
                        return -1;
                    }

                    if (value > 0x7F)
                    {
                        throw Error($"Signed byte index field '{what}' has invalid value 0x{value:X2}; only 0x00..0x7F and 0xFF (-1) are valid.");
                    }

                    return value;
                }
                case 2:
                    return ReadInt16();
                case 4:
                    return ReadInt32();
                default:
                    throw Error($"Unsupported index size {size} for '{what}'.");
            }
        }

        private PmxParseException Error(string message)
        {
            return new PmxParseException(message, Section, Offset);
        }

        private void EnsureCanRead(long count)
        {
            if (count < 0 || _offset > MaxTotalBytes - count)
            {
                throw Error($"PMX stream exceeds the {MaxTotalBytes}-byte file limit.");
            }
        }
    }
}
