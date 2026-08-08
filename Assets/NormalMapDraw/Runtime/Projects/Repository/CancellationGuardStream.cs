using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace NormalMapDraw.Projects.Repository
{
    /// <summary>
    /// Stream wrapper that observes a cancellation token on every operation.
    /// Disposing the guard does not dispose the wrapped stream.
    /// </summary>
    internal sealed class CancellationGuardStream : Stream
    {
        private readonly Stream _inner;
        private readonly CancellationToken _cancellationToken;

        public CancellationGuardStream(Stream inner, CancellationToken cancellationToken)
        {
            _inner = inner;
            _cancellationToken = cancellationToken;
        }

        public override bool CanRead
        {
            get
            {
                return _inner.CanRead;
            }
        }

        public override bool CanSeek
        {
            get
            {
                return _inner.CanSeek;
            }
        }

        public override bool CanWrite
        {
            get
            {
                return _inner.CanWrite;
            }
        }

        public override long Length
        {
            get
            {
                _cancellationToken.ThrowIfCancellationRequested();
                return _inner.Length;
            }
        }

        public override long Position
        {
            get
            {
                _cancellationToken.ThrowIfCancellationRequested();
                return _inner.Position;
            }
            set
            {
                _cancellationToken.ThrowIfCancellationRequested();
                _inner.Position = value;
            }
        }

        public override void Flush()
        {
            _cancellationToken.ThrowIfCancellationRequested();
            _inner.Flush();
        }

        public override Task FlushAsync(CancellationToken cancellationToken)
        {
            _cancellationToken.ThrowIfCancellationRequested();
            return _inner.FlushAsync(cancellationToken);
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            _cancellationToken.ThrowIfCancellationRequested();
            return _inner.Read(buffer, offset, count);
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        {
            _cancellationToken.ThrowIfCancellationRequested();
            return _inner.ReadAsync(buffer, offset, count, cancellationToken);
        }

        public override long Seek(long offset, SeekOrigin origin)
        {
            _cancellationToken.ThrowIfCancellationRequested();
            return _inner.Seek(offset, origin);
        }

        public override void SetLength(long value)
        {
            _cancellationToken.ThrowIfCancellationRequested();
            _inner.SetLength(value);
        }

        public override void Write(byte[] buffer, int offset, int count)
        {
            _cancellationToken.ThrowIfCancellationRequested();
            _inner.Write(buffer, offset, count);
        }

        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        {
            _cancellationToken.ThrowIfCancellationRequested();
            return _inner.WriteAsync(buffer, offset, count, cancellationToken);
        }

        protected override void Dispose(bool disposing)
        {
            // The guarded stream is owned by the caller and stays open.
        }
    }
}
