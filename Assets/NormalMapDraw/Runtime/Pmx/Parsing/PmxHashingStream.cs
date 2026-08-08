using System;
using System.IO;
using System.Security.Cryptography;

namespace NormalMapDraw.Pmx.Parsing
{
    /// <summary>
    /// Stream wrapper that feeds every byte read from the underlying PMX stream
    /// into a SHA-256 instance while the parser reads it, so the source hash is
    /// computed in a single streaming pass without a second file read or any
    /// full-file buffering.
    /// </summary>
    internal sealed class PmxHashingStream : Stream
    {
        private readonly Stream _inner;
        private readonly SHA256 _sha = SHA256.Create();
        private string _finalizedHex;
        private long _bytesRead;

        public PmxHashingStream(Stream inner)
        {
            _inner = inner ?? throw new ArgumentNullException(nameof(inner));
        }

        public override bool CanRead => _inner.CanRead;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public long BytesRead => _bytesRead;

        public string FinalizeHash()
        {
            if (_finalizedHex == null)
            {
                _sha.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
                _finalizedHex = PmxHex.Encode(_sha.Hash);
            }

            return _finalizedHex;
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            int read = _inner.Read(buffer, offset, count);
            if (read > 0)
            {
                _sha.TransformBlock(buffer, offset, read, null, 0);
                _bytesRead += read;
            }

            return read;
        }

        public override void Flush()
        {
            _inner.Flush();
        }

        public override long Seek(long offset, SeekOrigin origin)
        {
            throw new NotSupportedException();
        }

        public override void SetLength(long value)
        {
            throw new NotSupportedException();
        }

        public override void Write(byte[] buffer, int offset, int count)
        {
            throw new NotSupportedException();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _sha.Dispose();
                _inner.Dispose();
            }

            base.Dispose(disposing);
        }
    }
}
