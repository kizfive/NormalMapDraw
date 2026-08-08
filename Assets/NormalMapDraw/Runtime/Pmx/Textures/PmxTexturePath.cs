using System;
using System.Collections.Generic;
using System.Text;

namespace NormalMapDraw.Pmx.Textures
{
    /// <summary>
    /// Safe normalization and case-insensitive resolution for PMX texture paths
    /// inside an Android document tree. Paths are always relative, slash
    /// normalized, Unicode preserving and may never escape the authorized tree.
    /// </summary>
    public static class PmxTexturePath
    {
        public static bool TryNormalize(string relativePath, out string normalized, out string error)
        {
            return TryNormalize(relativePath, out normalized, out error, out _);
        }

        public static bool TryNormalize(string relativePath, out string normalized, out string error, out TextureLoadErrorCode errorCode)
        {
            normalized = string.Empty;
            error = string.Empty;
            errorCode = TextureLoadErrorCode.EmptyPath;

            if (string.IsNullOrWhiteSpace(relativePath))
            {
                error = "PMX texture path is null, empty or whitespace-only.";
                return false;
            }

            if (relativePath.IndexOf('\0') >= 0)
            {
                error = "PMX texture path contains a NUL character.";
                return false;
            }

            string unified = relativePath.Replace('\\', '/');
            if (unified.StartsWith("/", StringComparison.Ordinal))
            {
                errorCode = TextureLoadErrorCode.UnauthorizedPath;
                error = $"Rooted path '{relativePath}' is not allowed inside a document tree.";
                return false;
            }

            if (unified.IndexOf(':') >= 0)
            {
                errorCode = TextureLoadErrorCode.UnauthorizedPath;
                error = $"Path '{relativePath}' contains ':' which can indicate a drive letter or URI scheme; document-tree paths are relative.";
                return false;
            }

            foreach (char c in unified)
            {
                if (char.IsControl(c))
                {
                    errorCode = TextureLoadErrorCode.UnauthorizedPath;
                    error = $"Path '{relativePath}' contains a control character U+{(int)c:X4}.";
                    return false;
                }
            }

            string[] rawSegments = unified.Split('/');
            var builder = new StringBuilder();
            int written = 0;
            foreach (string segment in rawSegments)
            {
                if (segment.Length == 0 || segment == ".")
                {
                    continue;
                }

                if (segment == "..")
                {
                    errorCode = TextureLoadErrorCode.UnauthorizedPath;
                    error = $"Path '{relativePath}' escapes the authorized document tree with a '..' segment.";
                    return false;
                }

                if (written > 0)
                {
                    builder.Append('/');
                }

                builder.Append(segment);
                written++;
            }

            if (written == 0)
            {
                error = $"Path '{relativePath}' resolves to an empty relative path.";
                return false;
            }

            normalized = builder.ToString();
            return true;
        }

        public static bool TryResolveCaseInsensitive(string normalizedPath, IReadOnlyList<string> directoryListing, out string resolvedPath, out string error)
        {
            return TryResolveCaseInsensitive(normalizedPath, directoryListing, out resolvedPath, out error, out _);
        }

        public static bool TryResolveCaseInsensitive(string normalizedPath, IReadOnlyList<string> directoryListing, out string resolvedPath, out string error, out TextureLoadErrorCode errorCode)
        {
            resolvedPath = normalizedPath;
            error = string.Empty;
            errorCode = TextureLoadErrorCode.None;

            if (directoryListing == null || directoryListing.Count == 0)
            {
                // No listing injected: the caller must try the exact path directly.
                return true;
            }

            string exactMatch = null;
            var ignoreCaseMatches = new List<string>();
            foreach (string entry in directoryListing)
            {
                if (!TryNormalize(entry, out string normalizedEntry, out _, out _))
                {
                    continue;
                }

                if (string.Equals(normalizedEntry, normalizedPath, StringComparison.Ordinal))
                {
                    if (exactMatch == null)
                    {
                        exactMatch = normalizedEntry;
                    }
                }
                else if (string.Equals(normalizedEntry, normalizedPath, StringComparison.OrdinalIgnoreCase))
                {
                    ignoreCaseMatches.Add(normalizedEntry);
                }
            }

            if (exactMatch != null)
            {
                resolvedPath = exactMatch;
                return true;
            }

            if (ignoreCaseMatches.Count == 1)
            {
                resolvedPath = ignoreCaseMatches[0];
                return true;
            }

            if (ignoreCaseMatches.Count > 1)
            {
                errorCode = TextureLoadErrorCode.CaseAmbiguous;
                error = $"Case-insensitive lookup for '{normalizedPath}' is ambiguous: {ignoreCaseMatches.Count} entries match ({string.Join(", ", ignoreCaseMatches)}). Provide the exact path or rename the files.";
                return false;
            }

            errorCode = TextureLoadErrorCode.FileNotFound;
            error = $"Case-insensitive lookup for '{normalizedPath}' found no match in the directory listing ({directoryListing.Count} entries).";
            return false;
        }
    }
}
