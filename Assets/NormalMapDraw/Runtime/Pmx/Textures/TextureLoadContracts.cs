using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

namespace NormalMapDraw.Pmx.Textures
{
    public enum TextureLoadErrorCode
    {
        None = 0,
        InvalidRequest = 1,
        EmptyPath = 2,
        UnauthorizedPath = 3,
        FileNotFound = 4,
        CaseAmbiguous = 5,
        TooLarge = 6,
        EmptyFile = 7,
        UnknownFormat = 8,
        DecodeUnsupported = 9,
        DecodeFailed = 10,
        ReadFailed = 11,
    }

    public sealed class PmxTextureLoadRequest
    {
        public const long DefaultMaxTextureBytes = 256L * 1024 * 1024;
        public const int DefaultFallbackTextureSize = 64;

        /// <summary>Optional display URI of the authorized document tree.</summary>
        public string TreeUri { get; set; } = string.Empty;

        /// <summary>PMX-relative texture path. May contain backslashes or forward slashes.</summary>
        public string RelativePath { get; set; } = string.Empty;

        /// <summary>
        /// Injected stream factory. Receives the normalized (and optionally
        /// case-resolved) relative path and must return a readable stream.
        /// </summary>
        public Func<string, CancellationToken, Task<Stream>> OpenRelativeFile { get; set; }

        public long MaxBytes { get; set; } = DefaultMaxTextureBytes;

        public bool EnableCaseInsensitiveFallback { get; set; } = true;

        /// <summary>
        /// Flat list of relative file paths inside the document tree, used for
        /// case-insensitive fallback resolution. Entries may use either slash
        /// direction; they are normalized before comparison.
        /// </summary>
        public IReadOnlyList<string> DirectoryListing { get; set; }

        /// <summary>When true, failed loads return a magenta checker instead of no texture.</summary>
        public bool UseMissingTextureFallback { get; set; } = true;

        public int FallbackTextureSize { get; set; } = DefaultFallbackTextureSize;
    }

    /// <summary>
    /// Outcome of a texture load. Expected failures are returned as results
    /// with an error code and an actionable message; only cancellation is
    /// propagated as an exception.
    /// </summary>
    public sealed class TextureLoadResult
    {
        public bool Succeeded => ErrorCode == TextureLoadErrorCode.None;
        public bool HasData => Data != null && Data.Length > 0;
        public bool HasTexture => Texture != null;

        public byte[] Data { get; internal set; }
        public Texture2D Texture { get; internal set; }
        public TextureFormatKind DetectedFormat { get; internal set; }
        public string RequestedPath { get; internal set; } = string.Empty;
        public string ResolvedPath { get; internal set; } = string.Empty;
        public string TreeUri { get; internal set; } = string.Empty;
        public TextureLoadErrorCode ErrorCode { get; internal set; }
        public string ErrorMessage { get; internal set; } = string.Empty;
        public long BytesRead { get; internal set; }
        public bool UsedCaseInsensitiveResolution { get; internal set; }
        public bool UsedFallback { get; internal set; }

        internal static TextureLoadResult Success(byte[] data, TextureFormatKind format, string requestedPath, string resolvedPath, string treeUri, bool usedCaseInsensitive)
        {
            return new TextureLoadResult
            {
                Data = data,
                DetectedFormat = format,
                RequestedPath = requestedPath,
                ResolvedPath = resolvedPath,
                TreeUri = treeUri,
                BytesRead = data.Length,
                UsedCaseInsensitiveResolution = usedCaseInsensitive,
                ErrorCode = TextureLoadErrorCode.None,
            };
        }

        internal static TextureLoadResult Failure(TextureLoadErrorCode code, string message, string requestedPath, string resolvedPath, string treeUri)
        {
            return new TextureLoadResult
            {
                ErrorCode = code,
                ErrorMessage = message,
                RequestedPath = requestedPath,
                ResolvedPath = resolvedPath,
                TreeUri = treeUri,
            };
        }

        internal static TextureLoadResult WithTexture(Texture2D texture, TextureLoadResult source)
        {
            return new TextureLoadResult
            {
                Data = source.Data,
                Texture = texture,
                DetectedFormat = source.DetectedFormat,
                RequestedPath = source.RequestedPath,
                ResolvedPath = source.ResolvedPath,
                TreeUri = source.TreeUri,
                BytesRead = source.BytesRead,
                UsedCaseInsensitiveResolution = source.UsedCaseInsensitiveResolution,
                ErrorCode = TextureLoadErrorCode.None,
            };
        }
    }

    public sealed class TextureDecodeOptions
    {
        /// <summary>
        /// Maximum texture dimension decoders should accept. Extension decoders
        /// are responsible for enforcing it.
        /// </summary>
        public int MaxDimension { get; set; } = 8192;

        public bool GenerateMipmaps { get; set; }
        public bool MakeNoLongerReadable { get; set; } = true;
        public bool Linear { get; set; }
    }

    public interface ITextureLoader
    {
        Task<TextureLoadResult> LoadBytesAsync(PmxTextureLoadRequest request, CancellationToken cancellationToken);
        Task<TextureLoadResult> LoadAsync(PmxTextureLoadRequest request, CancellationToken cancellationToken);
    }

    public sealed class PmxTextureException : Exception
    {
        public TextureLoadErrorCode Code { get; }

        public PmxTextureException(TextureLoadErrorCode code, string message)
            : base(message)
        {
            Code = code;
        }
    }

    public sealed class TextureDecodeException : Exception
    {
        public TextureFormatKind Format { get; }

        public TextureDecodeException(TextureFormatKind format, string message)
            : base(message)
        {
            Format = format;
        }

        public TextureDecodeException(TextureFormatKind format, string message, Exception innerException)
            : base(message, innerException)
        {
            Format = format;
        }
    }
}
