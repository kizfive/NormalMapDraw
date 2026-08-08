using System;

namespace NormalMapDraw.Pmx.Textures
{
    /// <summary>
    /// Content-based image format detection. Detection is deterministic and
    /// deliberately independent of the file extension so that .sph/.spa files
    /// work when their payload is a supported image format.
    /// </summary>
    public static class TextureFormatDetector
    {
        /// <summary>Bytes required for reliable detection of every supported format.</summary>
        public const int MinimumBytes = 18;

        private static readonly byte[] PngMagic = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };

        public static TextureFormatKind Detect(ReadOnlySpan<byte> data)
        {
            if (data.Length < 4)
            {
                return TextureFormatKind.Unknown;
            }

            if (StartsWith(data, PngMagic))
            {
                return TextureFormatKind.Png;
            }

            if (data[0] == 0xFF && data[1] == 0xD8 && data[2] == 0xFF)
            {
                return TextureFormatKind.Jpeg;
            }

            if (data[0] == (byte)'B' && data[1] == (byte)'M')
            {
                return TextureFormatKind.Bmp;
            }

            if (data[0] == (byte)'D' && data[1] == (byte)'D' && data[2] == (byte)'S' && data[3] == (byte)' '
                && data.Length >= 8 && data[4] == 124 && data[5] == 0 && data[6] == 0 && data[7] == 0)
            {
                return TextureFormatKind.Dds;
            }

            if (data[0] == 0x76 && data[1] == 0x2F && data[2] == 0x31 && data[3] == 0x01)
            {
                return TextureFormatKind.OpenExr;
            }

            if (TryDetectRadianceHdr(data))
            {
                return TextureFormatKind.RadianceHdr;
            }

            if (data.Length >= MinimumBytes && TryDetectTga(data))
            {
                return TextureFormatKind.Tga;
            }

            return TextureFormatKind.Unknown;
        }

        public static string GetDisplayName(TextureFormatKind format)
        {
            return format switch
            {
                TextureFormatKind.Png => "PNG",
                TextureFormatKind.Jpeg => "JPEG",
                TextureFormatKind.Bmp => "BMP",
                TextureFormatKind.Tga => "TGA",
                TextureFormatKind.Dds => "DDS",
                TextureFormatKind.RadianceHdr => "Radiance HDR",
                TextureFormatKind.OpenExr => "OpenEXR",
                _ => "unknown",
            };
        }

        private static bool TryDetectRadianceHdr(ReadOnlySpan<byte> data)
        {
            if (data.Length < 16 || data[0] != (byte)'#' || data[1] != (byte)'?')
            {
                return false;
            }

            ReadOnlySpan<byte> head = data.Slice(0, 16);
            return ContainsAscii(head, "RADIANCE") || ContainsAscii(head, "RGBE");
        }

        private static bool TryDetectTga(ReadOnlySpan<byte> data)
        {
            byte colorMapType = data[1];
            byte imageType = data[2];
            if (colorMapType != 0 && colorMapType != 1)
            {
                return false;
            }

            if (imageType != 1 && imageType != 2 && imageType != 3
                && imageType != 9 && imageType != 10 && imageType != 11)
            {
                return false;
            }

            if (colorMapType == 0)
            {
                for (int i = 3; i <= 7; i++)
                {
                    if (data[i] != 0)
                    {
                        return false;
                    }
                }
            }
            else
            {
                int colorMapLength = data[5] | (data[6] << 8);
                byte colorMapEntrySize = data[7];
                if (colorMapLength <= 0)
                {
                    return false;
                }

                if (colorMapEntrySize != 15 && colorMapEntrySize != 16
                    && colorMapEntrySize != 24 && colorMapEntrySize != 32)
                {
                    return false;
                }
            }

            int width = data[12] | (data[13] << 8);
            int height = data[14] | (data[15] << 8);
            if (width <= 0 || height <= 0)
            {
                return false;
            }

            byte pixelDepth = data[16];
            if (pixelDepth != 8 && pixelDepth != 15 && pixelDepth != 16
                && pixelDepth != 24 && pixelDepth != 32)
            {
                return false;
            }

            if ((imageType == 2 || imageType == 10) && pixelDepth < 15)
            {
                return false;
            }

            return true;
        }

        private static bool StartsWith(ReadOnlySpan<byte> data, byte[] magic)
        {
            if (data.Length < magic.Length)
            {
                return false;
            }

            for (int i = 0; i < magic.Length; i++)
            {
                if (data[i] != magic[i])
                {
                    return false;
                }
            }

            return true;
        }

        private static bool ContainsAscii(ReadOnlySpan<byte> data, string ascii)
        {
            if (data.Length < ascii.Length)
            {
                return false;
            }

            for (int start = 0; start <= data.Length - ascii.Length; start++)
            {
                bool match = true;
                for (int i = 0; i < ascii.Length; i++)
                {
                    if (data[start + i] != (byte)ascii[i])
                    {
                        match = false;
                        break;
                    }
                }

                if (match)
                {
                    return true;
                }
            }

            return false;
        }
    }
}
