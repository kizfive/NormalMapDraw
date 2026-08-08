using System;

namespace NormalMapDraw.Pmx.Parsing
{
    /// <summary>
    /// Typed failure raised when a PMX stream cannot be parsed. The message is
    /// actionable: it names the file section and byte offset where parsing
    /// stopped so callers can surface the exact location to the user.
    /// </summary>
    public sealed class PmxParseException : Exception
    {
        public string Section { get; }

        public long Offset { get; }

        public PmxParseException(string message, string section = null, long offset = -1, Exception innerException = null)
            : base(BuildMessage(message, section, offset), innerException)
        {
            Section = section;
            Offset = offset;
        }

        private static string BuildMessage(string message, string section, long offset)
        {
            if (offset >= 0)
            {
                return $"{message} (section: {section ?? "unknown"}, byte offset: {offset})";
            }

            if (!string.IsNullOrEmpty(section))
            {
                return $"{message} (section: {section})";
            }

            return message;
        }
    }
}
