using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

namespace NormalMapDraw.Pmx.Textures
{
    /// <summary>
    /// Async PMX texture loader. Byte loading is platform-neutral and driven by
    /// an injected stream callback; decoding is delegated to registered
    /// ITextureDecoder implementations.
    /// </summary>
    public sealed class PmxTextureLoader : ITextureLoader
    {
        private const int CopyChunkSize = 64 * 1024;
        private readonly ITextureDecoderRegistry _registry;
        private TextureDecodeOptions _decodeOptions;

        public PmxTextureLoader()
            : this(new TextureDecoderRegistry(), new UnityTextureDecoder(), new LegacyTextureDecoder())
        {
        }

        public PmxTextureLoader(ITextureDecoderRegistry registry, params ITextureDecoder[] decoders)
        {
            _registry = registry ?? throw new ArgumentNullException(nameof(registry));
            if (decoders != null)
            {
                foreach (ITextureDecoder decoder in decoders)
                {
                    _registry.Register(decoder);
                }
            }

            _decodeOptions = new TextureDecodeOptions();
        }

        public TextureDecodeOptions DecodeOptions
        {
            get => _decodeOptions;
            set => _decodeOptions = value ?? throw new ArgumentNullException(nameof(value));
        }

        /// <summary>
        /// Loads and detects texture bytes without decoding. Continuations keep
        /// the caller's SynchronizationContext so UnityTextureDecoder can run on
        /// the Unity main thread.
        /// </summary>
        public async Task<TextureLoadResult> LoadBytesAsync(PmxTextureLoadRequest request, CancellationToken cancellationToken)
        {
            ValidateRequest(request);

            if (!PmxTexturePath.TryNormalize(request.RelativePath, out string normalized, out string pathError, out TextureLoadErrorCode pathErrorCode))
            {
                return TextureLoadResult.Failure(pathErrorCode, pathError, request.RelativePath, string.Empty, request.TreeUri);
            }

            string pathToOpen = normalized;
            bool usedCaseInsensitive = false;
            if (request.EnableCaseInsensitiveFallback && request.DirectoryListing != null && request.DirectoryListing.Count > 0)
            {
                if (!PmxTexturePath.TryResolveCaseInsensitive(normalized, request.DirectoryListing, out string resolved, out string resolveError, out TextureLoadErrorCode resolveErrorCode))
                {
                    return TextureLoadResult.Failure(resolveErrorCode, resolveError, request.RelativePath, normalized, request.TreeUri);
                }

                if (!PmxTexturePath.TryNormalize(resolved, out string renormalized, out string renormalizeError, out TextureLoadErrorCode renormalizeErrorCode))
                {
                    return TextureLoadResult.Failure(renormalizeErrorCode, renormalizeError, request.RelativePath, resolved, request.TreeUri);
                }

                pathToOpen = renormalized;
                usedCaseInsensitive = !string.Equals(renormalized, normalized, StringComparison.Ordinal);
            }

            Stream stream;
            try
            {
                stream = await request.OpenRelativeFile(pathToOpen, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (FileNotFoundException)
            {
                return TextureLoadResult.Failure(TextureLoadErrorCode.FileNotFound, $"Texture '{pathToOpen}' was not found in tree '{request.TreeUri}'. Verify the file exists and matches the PMX path.", request.RelativePath, pathToOpen, request.TreeUri);
            }
            catch (DirectoryNotFoundException)
            {
                return TextureLoadResult.Failure(TextureLoadErrorCode.FileNotFound, $"Directory for texture '{pathToOpen}' was not found in tree '{request.TreeUri}'.", request.RelativePath, pathToOpen, request.TreeUri);
            }
            catch (UnauthorizedAccessException ex)
            {
                return TextureLoadResult.Failure(TextureLoadErrorCode.ReadFailed, $"Access to '{pathToOpen}' was denied by the document provider: {ex.Message}", request.RelativePath, pathToOpen, request.TreeUri);
            }
            catch (Exception ex)
            {
                return TextureLoadResult.Failure(TextureLoadErrorCode.ReadFailed, $"Opening '{pathToOpen}' failed: {ex.GetType().Name}: {ex.Message}", request.RelativePath, pathToOpen, request.TreeUri);
            }

            try
            {
                using (stream)
                {
                    if (stream == null)
                    {
                        return TextureLoadResult.Failure(TextureLoadErrorCode.ReadFailed, $"OpenRelativeFile returned null for '{pathToOpen}'. The injected callback must return a readable stream or throw.", request.RelativePath, pathToOpen, request.TreeUri);
                    }

                    if (stream.CanSeek && stream.Length > request.MaxBytes)
                    {
                        return TextureLoadResult.Failure(TextureLoadErrorCode.TooLarge, $"Texture '{pathToOpen}' is {stream.Length} bytes, exceeding the {request.MaxBytes}-byte limit. Raise MaxBytes or replace the file with a smaller one.", request.RelativePath, pathToOpen, request.TreeUri);
                    }

                    var buffer = new byte[CopyChunkSize];
                    using var output = new MemoryStream();
                    long total = 0;
                    int read;
                    while ((read = await stream.ReadAsync(buffer, 0, buffer.Length, cancellationToken)) > 0)
                    {
                        total += read;
                        if (total > request.MaxBytes)
                        {
                            return TextureLoadResult.Failure(TextureLoadErrorCode.TooLarge, $"Texture '{pathToOpen}' exceeds the {request.MaxBytes}-byte limit while streaming. Raise MaxBytes or replace the file with a smaller one.", request.RelativePath, pathToOpen, request.TreeUri);
                        }

                        await output.WriteAsync(buffer, 0, read, cancellationToken);
                    }

                    byte[] data = output.ToArray();
                    if (data.Length == 0)
                    {
                        return TextureLoadResult.Failure(TextureLoadErrorCode.EmptyFile, $"Texture '{pathToOpen}' is empty (0 bytes).", request.RelativePath, pathToOpen, request.TreeUri);
                    }

                    TextureFormatKind format = TextureFormatDetector.Detect(data);
                    if (format == TextureFormatKind.Unknown)
                    {
                        return TextureLoadResult.Failure(TextureLoadErrorCode.UnknownFormat, $"Texture '{pathToOpen}' has no recognized image header. First bytes: {HexPreview(data)}. Supported formats: PNG, JPEG, BMP, TGA, DDS, Radiance HDR, OpenEXR.", request.RelativePath, pathToOpen, request.TreeUri);
                    }

                    return TextureLoadResult.Success(data, format, request.RelativePath, pathToOpen, request.TreeUri, usedCaseInsensitive);
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                return TextureLoadResult.Failure(TextureLoadErrorCode.ReadFailed, $"Reading '{pathToOpen}' failed: {ex.GetType().Name}: {ex.Message}", request.RelativePath, pathToOpen, request.TreeUri);
            }
        }

        /// <summary>
        /// Loads bytes and decodes them. Call from the Unity main thread so
        /// UnityTextureDecoder can create Texture2D objects.
        /// </summary>
        public async Task<TextureLoadResult> LoadAsync(PmxTextureLoadRequest request, CancellationToken cancellationToken)
        {
            TextureLoadResult bytesResult = await LoadBytesAsync(request, cancellationToken);
            if (!bytesResult.Succeeded)
            {
                return ApplyFallback(bytesResult, request);
            }

            if (!_registry.TryGetDecoder(bytesResult.DetectedFormat, out ITextureDecoder decoder))
            {
                string unsupportedMessage = $"Detected {TextureFormatDetector.GetDisplayName(bytesResult.DetectedFormat)} for '{bytesResult.ResolvedPath}', but no ITextureDecoder supports it. UnityTextureDecoder decodes PNG and JPEG; register an extension decoder for {bytesResult.DetectedFormat}.";
                return ApplyFallback(TextureLoadResult.Failure(TextureLoadErrorCode.DecodeUnsupported, unsupportedMessage, bytesResult.RequestedPath, bytesResult.ResolvedPath, bytesResult.TreeUri), request);
            }

            try
            {
                Texture2D texture = decoder.Decode(bytesResult.Data, DecodeOptions);
                return TextureLoadResult.WithTexture(texture, bytesResult);
            }
            catch (TextureDecodeException ex)
            {
                string decodeMessage = $"Decoding {TextureFormatDetector.GetDisplayName(bytesResult.DetectedFormat)} failed for '{bytesResult.ResolvedPath}': {ex.Message}";
                return ApplyFallback(TextureLoadResult.Failure(TextureLoadErrorCode.DecodeFailed, decodeMessage, bytesResult.RequestedPath, bytesResult.ResolvedPath, bytesResult.TreeUri), request);
            }
            catch (Exception ex)
            {
                string decodeMessage = $"Decoder {decoder.GetType().Name} threw {ex.GetType().Name} for '{bytesResult.ResolvedPath}': {ex.Message}";
                return ApplyFallback(TextureLoadResult.Failure(TextureLoadErrorCode.DecodeFailed, decodeMessage, bytesResult.RequestedPath, bytesResult.ResolvedPath, bytesResult.TreeUri), request);
            }
        }

        private static TextureLoadResult ApplyFallback(TextureLoadResult result, PmxTextureLoadRequest request)
        {
            if (result.Succeeded || !request.UseMissingTextureFallback)
            {
                return result;
            }

            result.Texture = MissingTextureFactory.CreateChecker(request.FallbackTextureSize, request.FallbackTextureSize);
            result.UsedFallback = true;
            return result;
        }

        private static void ValidateRequest(PmxTextureLoadRequest request)
        {
            if (request == null)
            {
                throw new ArgumentNullException(nameof(request));
            }

            if (request.OpenRelativeFile == null)
            {
                throw new ArgumentException("PmxTextureLoadRequest.OpenRelativeFile must be provided.", nameof(request));
            }

            if (request.MaxBytes <= 0)
            {
                throw new ArgumentException("PmxTextureLoadRequest.MaxBytes must be positive.", nameof(request));
            }

            if (request.FallbackTextureSize <= 0)
            {
                throw new ArgumentException("PmxTextureLoadRequest.FallbackTextureSize must be positive.", nameof(request));
            }

            if (request.FallbackTextureSize > 1024)
            {
                throw new ArgumentException("Fallback texture size must not exceed 1024 pixels.", nameof(request));
            }
        }

        private static string HexPreview(byte[] data)
        {
            int count = Math.Min(data.Length, 8);
            var parts = new string[count];
            for (int i = 0; i < count; i++)
            {
                parts[i] = data[i].ToString("X2");
            }

            return string.Join(" ", parts);
        }
    }
}
