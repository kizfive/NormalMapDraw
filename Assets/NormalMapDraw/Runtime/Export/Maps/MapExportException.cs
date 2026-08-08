using System;

namespace NormalMapDraw.Export.Maps
{
    /// <summary>
    /// Error codes used by the multi-material map exporter and its PNG encoder.
    /// </summary>
    public enum MapExportError
    {
        InvalidArgument = 1,
        MissingWorkspace = 2,
        InvalidMap = 3,
        TextureNotReadable = 4,
        UnsupportedTextureFormat = 5,
        EncodingFailed = 6,
        FileWriteFailed = 7,
    }

    /// <summary>
    /// Typed failure for export validation, GPU readback and PNG encoding.
    /// </summary>
    public sealed class MapExportException : Exception
    {
        public MapExportError Error { get; }

        public MapExportException(MapExportError error, string message)
            : base(message)
        {
            Error = error;
        }

        public MapExportException(MapExportError error, string message, Exception innerException)
            : base(message, innerException)
        {
            Error = error;
        }
    }
}
