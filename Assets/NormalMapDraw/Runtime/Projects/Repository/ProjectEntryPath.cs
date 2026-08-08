using System;
using System.IO;

namespace NormalMapDraw.Projects.Repository
{
    /// <summary>
    /// Cross-platform rules for project entry names. A valid name is a relative
    /// path with forward slashes, no '.'/'..' segments, no reserved characters,
    /// and no Windows-reserved device names.
    /// </summary>
    internal static class ProjectEntryPath
    {
        public static bool IsValidEntryName(string name, int maxLength, out string error)
        {
            error = null;
            if (string.IsNullOrEmpty(name))
            {
                error = "Entry name is empty.";
                return false;
            }

            if (name.Length > maxLength)
            {
                error = "Entry name exceeds the maximum length of " + maxLength + " characters.";
                return false;
            }

            if (name != name.Trim())
            {
                error = "Entry name has leading or trailing whitespace.";
                return false;
            }

            if (name.IndexOf('\\') >= 0)
            {
                error = "Entry name must use forward slashes as separators.";
                return false;
            }

            if (name.StartsWith("/", StringComparison.Ordinal))
            {
                error = "Entry name must be relative to the project root.";
                return false;
            }

            for (int index = 0; index < name.Length; index++)
            {
                char c = name[index];
                if (c < 0x20 || c == '"' || c == '*' || c == ':' || c == '<' || c == '>' || c == '?' || c == '|')
                {
                    error = "Entry name contains an invalid character U+" + ((int)c).ToString("X4") + ".";
                    return false;
                }
            }

            string[] segments = name.Split('/');
            for (int index = 0; index < segments.Length; index++)
            {
                string segment = segments[index];
                if (segment.Length == 0)
                {
                    error = "Entry name contains an empty segment.";
                    return false;
                }

                if (segment == "." || segment == "..")
                {
                    error = "Entry name must not contain '.' or '..' segments.";
                    return false;
                }

                if (segment.EndsWith(".", StringComparison.Ordinal) || segment.EndsWith(" ", StringComparison.Ordinal))
                {
                    error = "Entry name segment ends with a dot or space.";
                    return false;
                }

                if (IsReservedWindowsName(segment))
                {
                    error = "Entry name segment '" + segment + "' is reserved on Windows.";
                    return false;
                }
            }

            return true;
        }

        public static void ThrowIfInvalidEntryName(string name, int maxLength, string fieldName)
        {
            if (!IsValidEntryName(name, maxLength, out string error))
            {
                throw new ProjectRepositoryException(
                    ProjectRepositoryError.InvalidEntryPath,
                    fieldName + " '" + name + "' is not a valid project entry path: " + error);
            }
        }

        public static bool IsValidProjectId(string projectId)
        {
            if (string.IsNullOrEmpty(projectId) || projectId.Length > 64)
            {
                return false;
            }

            for (int index = 0; index < projectId.Length; index++)
            {
                char c = projectId[index];
                if (!IsAsciiLetterOrDigit(c) && c != '_' && c != '-')
                {
                    return false;
                }
            }

            return true;
        }

        public static void ThrowIfInvalidProjectId(string projectId)
        {
            if (!IsValidProjectId(projectId))
            {
                throw new ProjectRepositoryException(
                    ProjectRepositoryError.InvalidProject,
                    "Project ID is not usable as a cache key.");
            }
        }

        /// <summary>
        /// True when the value is an external URI (or an absolute path) instead of
        /// an entry inside the .nmdproj archive.
        /// </summary>
        public static bool IsExternalUri(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return false;
            }

            if (value.IndexOf("://", StringComparison.Ordinal) >= 0)
            {
                return true;
            }

            if (value.StartsWith("/", StringComparison.Ordinal) || value.StartsWith("\\", StringComparison.Ordinal))
            {
                return true;
            }

            if (value.Length >= 2 && char.IsLetter(value[0]) && value[1] == ':')
            {
                return true;
            }

            return false;
        }

        /// <summary>
        /// Resolves an entry name below a root directory and verifies the result
        /// stays inside that root. Throws on traversal attempts.
        /// </summary>
        public static string ResolveWithinRoot(string rootDirectory, string entryName)
        {
            string rootFull = Path.GetFullPath(rootDirectory).TrimEnd(
                Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string relative = entryName.Replace('/', Path.DirectorySeparatorChar);
            string target = Path.GetFullPath(Path.Combine(rootFull, relative));
            string prefix = rootFull + Path.DirectorySeparatorChar;
            if (!target.StartsWith(prefix, StringComparison.Ordinal))
            {
                throw new ProjectRepositoryException(
                    ProjectRepositoryError.InvalidEntryPath,
                    "Entry '" + entryName + "' resolves outside the project directory.");
            }

            return target;
        }

        private static bool IsAsciiLetterOrDigit(char c)
        {
            return (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9');
        }

        private static bool IsReservedWindowsName(string segment)
        {
            int dot = segment.IndexOf('.');
            string stem = dot >= 0 ? segment.Substring(0, dot) : segment;
            if (stem.Equals("CON", StringComparison.OrdinalIgnoreCase) ||
                stem.Equals("PRN", StringComparison.OrdinalIgnoreCase) ||
                stem.Equals("AUX", StringComparison.OrdinalIgnoreCase) ||
                stem.Equals("NUL", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (stem.Length == 4 &&
                (stem.StartsWith("COM", StringComparison.OrdinalIgnoreCase) ||
                 stem.StartsWith("LPT", StringComparison.OrdinalIgnoreCase)))
            {
                char last = stem[3];
                return last >= '1' && last <= '9';
            }

            return false;
        }
    }
}
