using System;
using System.Collections.Generic;

namespace NormalMapDraw.Platform.Android.Storage
{
    /// <summary>
    /// Safe relative path handling for per-segment document resolution.
    /// '..', absolute paths, drive letters/URI schemes and control characters are rejected.
    /// Unicode (including Japanese) passes through untouched.
    /// </summary>
    public static class SafPath
    {
        public const int MaxPathLength = 4096;

        public static IReadOnlyList<string> Normalize(string relativePath)
        {
            if (string.IsNullOrEmpty(relativePath))
            {
                return Array.Empty<string>();
            }

            if (relativePath.Length > MaxPathLength)
            {
                throw new SafUnauthorizedPathException("Path is not allowed: it exceeds the maximum length.");
            }

            if (relativePath.IndexOf('\0') >= 0)
            {
                throw new SafUnauthorizedPathException("Path is not allowed: it contains a NUL character.");
            }

            string unified = relativePath.Replace('\\', '/');
            if (unified.StartsWith("/", StringComparison.Ordinal))
            {
                throw new SafUnauthorizedPathException(
                    $"Path is not allowed: rooted/absolute paths are rejected: {relativePath}");
            }

            if (unified.IndexOf(':') >= 0)
            {
                throw new SafUnauthorizedPathException(
                    $"Path is not allowed: ':' can indicate a drive letter or URI scheme; paths must be relative: {relativePath}");
            }

            foreach (char c in unified)
            {
                if (char.IsControl(c))
                {
                    throw new SafUnauthorizedPathException(
                        $"Path is not allowed: control character U+{(int)c:X4} in: {relativePath}");
                }
            }

            string[] rawSegments = unified.Split('/');
            var segments = new List<string>(rawSegments.Length);
            foreach (string segment in rawSegments)
            {
                if (segment.Length == 0)
                {
                    continue;
                }

                if (segment == "." || segment == "..")
                {
                    throw new SafUnauthorizedPathException(
                        $"Path is not allowed: segment '{segment}' escapes the document tree: {relativePath}");
                }

                segments.Add(segment);
            }

            return segments;
        }

        public static void ValidateSegment(string segment, string parameterName)
        {
            if (string.IsNullOrWhiteSpace(segment))
            {
                throw new SafUnauthorizedPathException($"{parameterName} is empty; a single document name is required.");
            }

            if (segment.IndexOf('/') >= 0 || segment.IndexOf('\\') >= 0 || segment.IndexOf(':') >= 0 ||
                segment.IndexOf('\0') >= 0 || segment == "." || segment == "..")
            {
                throw new SafUnauthorizedPathException(
                    $"{parameterName} must be a single document name without separators, ':', or traversal segments: '{segment}'");
            }

            foreach (char c in segment)
            {
                if (char.IsControl(c))
                {
                    throw new SafUnauthorizedPathException(
                        $"{parameterName} contains a control character U+{(int)c:X4}.");
                }
            }
        }
    }
}
