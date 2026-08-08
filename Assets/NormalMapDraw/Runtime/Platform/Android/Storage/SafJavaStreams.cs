using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

namespace NormalMapDraw.Platform.Android.Storage
{
    /// <summary>
    /// Stream over a ContentResolver InputStream. Buffer reads use raw AndroidJNI with
    /// explicit copy-back so Java-written bytes are guaranteed to reach managed code.
    /// </summary>
    public sealed class SafReadStream : Stream
    {
        private readonly AndroidJavaObject _java;
        private readonly IntPtr _raw;
        private readonly string _uri;
        private readonly bool _ownsJavaStream;
        private int _closed;

        public SafReadStream(AndroidJavaObject inputStream, string uri, bool ownsJavaStream = true)
        {
            if (inputStream == null)
            {
                throw new ArgumentNullException(nameof(inputStream));
            }

            _java = inputStream;
            _raw = inputStream.GetRawObject();
            _uri = uri ?? string.Empty;
            _ownsJavaStream = ownsJavaStream;
            SafJniStreamMethods.EnsureInitialized();
        }

        public override bool CanRead
        {
            get { return true; }
        }

        public override bool CanSeek
        {
            get { return false; }
        }

        public override bool CanWrite
        {
            get { return false; }
        }

        public override long Length
        {
            get { throw new NotSupportedException("SAF read streams are not seekable."); }
        }

        public override long Position
        {
            get { throw new NotSupportedException("SAF read streams are not seekable."); }
            set { throw new NotSupportedException("SAF read streams are not seekable."); }
        }

        public int Available
        {
            get
            {
                ThrowIfClosed();
                return SafJavaGuard.Run("InputStream.available", () => _java.Call<int>("available"));
            }
        }

        public long Skip(long count)
        {
            ThrowIfClosed();
            return SafJavaGuard.Run("InputStream.skip", () => _java.Call<long>("skip", count));
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            ValidateBufferArguments(buffer, offset, count);
            ThrowIfClosed();
            if (count == 0)
            {
                return 0;
            }

            var chunk = new sbyte[count];
            IntPtr arrayRef = IntPtr.Zero;
            bool attached = false;
            try
            {
                attached = SafPlatform.AttachWorkerJniThread();
                SafJniStreamMethods.EnsureInitialized();
                arrayRef = AndroidJNI.NewSByteArray(chunk);
                var args = new jvalue[3];
                args[0].l = arrayRef;
                args[1].i = 0;
                args[2].i = count;
                int read = AndroidJNI.CallIntMethod(_raw, SafJniStreamMethods.Read, args);
                AndroidJNI.CopySByteArray(arrayRef, chunk);
                if (read <= 0)
                {
                    return 0;
                }

                Buffer.BlockCopy(chunk, 0, buffer, offset, read);
                return read;
            }
            catch (SafBridgeException)
            {
                throw;
            }
            catch (Exception ex)
            {
                throw new SafBridgeException(SafErrorCode.Io,
                    $"Failed to read from SAF document '{_uri}': {ex.Message}", ex);
            }
            finally
            {
                if (arrayRef != IntPtr.Zero)
                {
                    AndroidJNI.DeleteLocalRef(arrayRef);
                }
                SafPlatform.DetachWorkerJniThread(attached);
            }
        }

        public override int ReadByte()
        {
            var one = new byte[1];
            int read = Read(one, 0, 1);
            return read == 0 ? -1 : one[0];
        }

        public override long Seek(long offset, SeekOrigin origin)
        {
            throw new NotSupportedException("SAF read streams are not seekable.");
        }

        public override void SetLength(long value)
        {
            throw new NotSupportedException("SAF read streams are not seekable.");
        }

        public override void Write(byte[] buffer, int offset, int count)
        {
            throw new NotSupportedException("SAF read streams are read-only.");
        }

        public override void Flush()
        {
            // Read streams have nothing to flush.
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && Interlocked.Exchange(ref _closed, 1) == 0)
            {
                try
                {
                    if (_ownsJavaStream)
                    {
                        SafJavaGuard.Run("InputStream.close", () => _java.Call("close"));
                    }
                }
                catch (Exception ex)
                {
                    Debug.LogWarning("[NormalMapDraw SAF] Failed to close InputStream for " + _uri + ": " + ex.Message);
                }

                _java.Dispose();
            }

            base.Dispose(disposing);
        }

        private void ThrowIfClosed()
        {
            if (_closed != 0)
            {
                throw new ObjectDisposedException(nameof(SafReadStream));
            }
        }
    }

    /// <summary>
    /// Stream over a ContentResolver OutputStream. Buffer writes use raw AndroidJNI.
    /// </summary>
    public sealed class SafWriteStream : Stream
    {
        private readonly AndroidJavaObject _java;
        private readonly IntPtr _raw;
        private readonly string _uri;
        private readonly bool _ownsJavaStream;
        private int _closed;

        public SafWriteStream(AndroidJavaObject outputStream, string uri, bool ownsJavaStream = true)
        {
            if (outputStream == null)
            {
                throw new ArgumentNullException(nameof(outputStream));
            }

            _java = outputStream;
            _raw = outputStream.GetRawObject();
            _uri = uri ?? string.Empty;
            _ownsJavaStream = ownsJavaStream;
            SafJniStreamMethods.EnsureInitialized();
        }

        public override bool CanRead
        {
            get { return false; }
        }

        public override bool CanSeek
        {
            get { return false; }
        }

        public override bool CanWrite
        {
            get { return true; }
        }

        public override long Length
        {
            get { throw new NotSupportedException("SAF write streams are not seekable."); }
        }

        public override long Position
        {
            get { throw new NotSupportedException("SAF write streams are not seekable."); }
            set { throw new NotSupportedException("SAF write streams are not seekable."); }
        }

        public override void Write(byte[] buffer, int offset, int count)
        {
            ValidateBufferArguments(buffer, offset, count);
            ThrowIfClosed();
            if (count == 0)
            {
                return;
            }

            var chunk = new sbyte[count];
            Buffer.BlockCopy(buffer, offset, chunk, 0, count);
            IntPtr arrayRef = IntPtr.Zero;
            bool attached = false;
            try
            {
                attached = SafPlatform.AttachWorkerJniThread();
                SafJniStreamMethods.EnsureInitialized();
                arrayRef = AndroidJNI.NewSByteArray(chunk);
                var args = new jvalue[3];
                args[0].l = arrayRef;
                args[1].i = 0;
                args[2].i = count;
                AndroidJNI.CallVoidMethod(_raw, SafJniStreamMethods.Write, args);
            }
            catch (SafBridgeException)
            {
                throw;
            }
            catch (Exception ex)
            {
                throw new SafBridgeException(SafErrorCode.Io,
                    $"Failed to write to SAF document '{_uri}': {ex.Message}", ex);
            }
            finally
            {
                if (arrayRef != IntPtr.Zero)
                {
                    AndroidJNI.DeleteLocalRef(arrayRef);
                }
                SafPlatform.DetachWorkerJniThread(attached);
            }
        }

        public override void WriteByte(byte value)
        {
            Write(new[] { value }, 0, 1);
        }

        public override void Flush()
        {
            ThrowIfClosed();
            SafJavaGuard.Run("OutputStream.flush", () => _java.Call("flush"));
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            throw new NotSupportedException("SAF write streams are write-only.");
        }

        public override long Seek(long offset, SeekOrigin origin)
        {
            throw new NotSupportedException("SAF write streams are not seekable.");
        }

        public override void SetLength(long value)
        {
            throw new NotSupportedException("SAF write streams are not seekable.");
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && Interlocked.Exchange(ref _closed, 1) == 0)
            {
                try
                {
                    if (_ownsJavaStream)
                    {
                        SafJavaGuard.Run("OutputStream.close", () => _java.Call("close"));
                    }
                }
                catch (Exception ex)
                {
                    Debug.LogWarning("[NormalMapDraw SAF] Failed to close OutputStream for " + _uri + ": " + ex.Message);
                }

                _java.Dispose();
            }

            base.Dispose(disposing);
        }

        private void ThrowIfClosed()
        {
            if (_closed != 0)
            {
                throw new ObjectDisposedException(nameof(SafWriteStream));
            }
        }
    }

    /// <summary>
    /// Cancellation-aware copy helper for SAF streams. The actual Java read/write calls
    /// cannot be aborted mid-call; cancellation is checked between chunks.
    /// </summary>
    public static class SafStreamCopy
    {
        public const int DefaultBufferSize = 64 * 1024;

        public static long Copy(Stream source, Stream destination, CancellationToken cancellationToken,
            int bufferSize = DefaultBufferSize, IProgress<long> progress = null)
        {
            if (source == null)
            {
                throw new ArgumentNullException(nameof(source));
            }

            if (destination == null)
            {
                throw new ArgumentNullException(nameof(destination));
            }

            if (bufferSize <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(bufferSize));
            }

            var buffer = new byte[bufferSize];
            long total = 0;
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                int read = source.Read(buffer, 0, buffer.Length);
                if (read == 0)
                {
                    break;
                }

                destination.Write(buffer, 0, read);
                total += read;
                if (progress != null)
                {
                    progress.Report(total);
                }
            }

            return total;
        }

        public static Task<long> CopyAsync(Stream source, Stream destination, CancellationToken cancellationToken,
            int bufferSize = DefaultBufferSize, IProgress<long> progress = null)
        {
            return Task.Run(() => Copy(source, destination, cancellationToken, bufferSize, progress), cancellationToken);
        }
    }
}
