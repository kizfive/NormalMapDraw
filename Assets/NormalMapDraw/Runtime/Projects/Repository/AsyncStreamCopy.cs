using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace NormalMapDraw.Projects.Repository
{
    internal static class AsyncStreamCopy
    {
        /// <summary>
        /// Copies bytes while observing the cancellation token and a hard byte
        /// limit. The destination may be null to read and discard (validation).
        /// </summary>
        public static async Task<long> CopyAsync(
            Stream source,
            Stream destination,
            long limitBytes,
            ProjectRepositoryError limitError,
            CancellationToken cancellationToken,
            int bufferSize)
        {
            var buffer = new byte[bufferSize];
            long copied = 0L;
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                int read = await source.ReadAsync(buffer, 0, buffer.Length, cancellationToken).ConfigureAwait(false);
                if (read <= 0)
                {
                    break;
                }

                copied += read;
                if (copied > limitBytes)
                {
                    throw new ProjectRepositoryException(
                        limitError,
                        "Data exceeded the " + limitBytes + " byte limit while copying stream.");
                }

                if (destination != null)
                {
                    await destination.WriteAsync(buffer, 0, read, cancellationToken).ConfigureAwait(false);
                }
            }

            return copied;
        }
    }
}
