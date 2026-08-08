using System.Text;

namespace NormalMapDraw.Pmx.Parsing
{
    internal static class PmxHex
    {
        public static string Encode(byte[] bytes)
        {
            var builder = new StringBuilder(bytes.Length * 2);
            foreach (byte value in bytes)
            {
                builder.Append(value.ToString("x2"));
            }

            return builder.ToString();
        }
    }
}
