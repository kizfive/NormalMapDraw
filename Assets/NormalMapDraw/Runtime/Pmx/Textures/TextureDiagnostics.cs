using System.Text;

namespace NormalMapDraw.Pmx.Textures
{
    public static class TextureDiagnostics
    {
        /// <summary>
        /// Human-readable multi-line summary of a load result, including the
        /// failure reason when a missing-texture fallback was returned.
        /// </summary>
        public static string Describe(TextureLoadResult result)
        {
            if (result == null)
            {
                return "Texture load result is null.";
            }

            var builder = new StringBuilder();
            builder.Append("TreeUri: ").AppendLine(string.IsNullOrEmpty(result.TreeUri) ? "(none)" : result.TreeUri);
            builder.Append("RequestedPath: ").AppendLine(result.RequestedPath);
            builder.Append("ResolvedPath: ").AppendLine(result.ResolvedPath);
            builder.Append("DetectedFormat: ").AppendLine(result.DetectedFormat == TextureFormatKind.Unknown ? "(unknown)" : TextureFormatDetector.GetDisplayName(result.DetectedFormat));
            builder.Append("BytesRead: ").AppendLine(result.BytesRead.ToString());
            builder.Append("CaseInsensitiveResolution: ").AppendLine(result.UsedCaseInsensitiveResolution ? "used" : "not used");
            builder.Append("Status: ").AppendLine(result.Succeeded ? "success" : result.UsedFallback ? "fallback texture returned" : "failed");
            builder.Append("ErrorCode: ").AppendLine(result.ErrorCode.ToString());
            builder.Append("Error: ").AppendLine(result.ErrorMessage);
            return builder.ToString();
        }
    }
}
