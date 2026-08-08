using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using NormalMapDraw.Core;

namespace NormalMapDraw.Pmx.Parsing
{
    /// <summary>
    /// Runtime, stream-based implementation of IPmxAssetLoader. Opens the PMX
    /// through the request's injected stream factory, parses it with bounded
    /// limits in a single pass and computes the source SHA-256 while reading,
    /// without AssetDatabase, unsafe code or full-file buffering.
    /// </summary>
    public sealed class RuntimePmxAssetLoader : IPmxAssetLoader
    {
        private const int BufferSize = 64 * 1024;

        private readonly PmxParseLimits _limits;

        public RuntimePmxAssetLoader(PmxParseLimits limits = null)
        {
            _limits = limits ?? PmxParseLimits.Default;
        }

        public async Task<PmxAsset> LoadAsync(PmxLoadRequest request, CancellationToken cancellationToken)
        {
            if (string.IsNullOrWhiteSpace(request.RelativePath))
            {
                throw new ArgumentException("PmxLoadRequest.RelativePath must name the PMX file.", nameof(request));
            }

            if (request.OpenRelativeFile == null)
            {
                throw new ArgumentException("PmxLoadRequest.OpenRelativeFile must be provided.", nameof(request));
            }

            Stream stream;
            try
            {
                stream = await request.OpenRelativeFile(request.RelativePath, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                throw new PmxParseException($"Unable to open PMX file '{request.RelativePath}': {ex.Message}", "I/O", -1, ex);
            }

            if (stream == null)
            {
                throw new PmxParseException($"The stream factory returned null for PMX file '{request.RelativePath}'.", "I/O");
            }

            if (!stream.CanRead)
            {
                stream.Dispose();
                throw new PmxParseException($"The stream for PMX file '{request.RelativePath}' is not readable.", "I/O");
            }

            using (var hashing = new PmxHashingStream(stream))
            using (var buffered = new BufferedStream(hashing, BufferSize))
            {
                PmxAsset asset;
                try
                {
                    asset = await Task.Run(() => new PmxParser(_limits).Parse(buffered, cancellationToken), cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (PmxParseException)
                {
                    throw;
                }
                catch (OverflowException ex)
                {
                    throw new PmxParseException($"PMX counts or sizes overflowed while parsing '{request.RelativePath}'.", "stream", -1, ex);
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                    throw new PmxParseException($"I/O failure while reading PMX file '{request.RelativePath}': {ex.Message}", "I/O", -1, ex);
                }

                asset.SourceSha256 = hashing.FinalizeHash();
                return asset;
            }
        }
    }
}
