using System;
using System.IO;
using System.Text;
using NormalMapDraw.Core;

namespace NormalMapDraw.Export.Maps
{
    /// <summary>
    /// Canonical export file naming and edge-dilation policy.
    /// </summary>
    internal static class ExportFileNaming
    {
        private const int MaxSegmentLength = 96;

        private static readonly char[] InvalidFileNameCharacters =
        {
            '<', '>', ':', '"', '/', '\\', '|', '?', '*',
        };

        private static readonly string[] ReservedDeviceNames =
        {
            "CON", "PRN", "AUX", "NUL",
            "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
            "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
        };

        /// <summary>
        /// Returns the model segment used in exported file names: the PMX file
        /// base name when available, otherwise the project display name.
        /// </summary>
        public static string BuildModelBaseName(PaintProjectV1 project)
        {
            string fromPath = string.Empty;
            if (!string.IsNullOrWhiteSpace(project.relativePmxPath))
            {
                fromPath = Path.GetFileNameWithoutExtension(project.relativePmxPath);
            }

            string value = string.IsNullOrWhiteSpace(fromPath) ? project.displayName : fromPath;
            return Sanitize(value, "model");
        }

        /// <summary>
        /// Returns <c>{model}_{materialIndex}_{materialName}</c>. The material
        /// index is always present so materials that share a name never collide.
        /// </summary>
        public static string BuildMaterialBaseName(PaintProjectV1 project, MaterialWorkspaceRecord workspace)
        {
            string model = BuildModelBaseName(project);
            string name = string.IsNullOrWhiteSpace(workspace.materialName)
                ? "material" + workspace.materialIndex
                : workspace.materialName;
            return model + "_" + workspace.materialIndex + "_" + Sanitize(name, "material");
        }

        /// <summary>
        /// Removes characters that are illegal or control characters in file
        /// names, trims edge dots/spaces, avoids Windows reserved device names
        /// and caps the segment length.
        /// </summary>
        public static string Sanitize(string value, string fallback)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return fallback;
            }

            var builder = new StringBuilder(value.Length);
            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                builder.Append(char.IsControl(c) || Array.IndexOf(InvalidFileNameCharacters, c) >= 0 ? '_' : c);
            }

            string result = builder.ToString().Trim().Trim('.', ' ');
            if (result.Length == 0)
            {
                return fallback;
            }

            if (result.Length > MaxSegmentLength)
            {
                result = result.Substring(0, MaxSegmentLength).TrimEnd('.', ' ');
                if (result.Length == 0)
                {
                    return fallback;
                }
            }

            string firstSegment = result.Split('.')[0];
            if (IsReservedDeviceName(firstSegment))
            {
                result = "_" + result;
            }

            return result;
        }

        /// <summary>
        /// Edge dilation for UV-island seams: at least 4 px at 1K, 8 px at 2K
        /// and 16 px at 4K, based on the larger canvas dimension.
        /// </summary>
        public static int GetEdgeDilationPixels(int width, int height)
        {
            int maxDimension = Math.Max(width, height);
            if (maxDimension <= 1024)
            {
                return 4;
            }

            if (maxDimension <= 2048)
            {
                return 8;
            }

            return 16;
        }

        private static bool IsReservedDeviceName(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return false;
            }

            for (int i = 0; i < ReservedDeviceNames.Length; i++)
            {
                if (string.Equals(value, ReservedDeviceNames[i], StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }
    }
}
