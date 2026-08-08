using System;
using System.Collections.Generic;
using UnityEngine;

namespace NormalMapDraw.Pmx.Textures
{
    /// <summary>Runtime decoder for common MMD BMP/TGA/DDS texture payloads.</summary>
    public sealed class LegacyTextureDecoder : ITextureDecoder
    {
        private static readonly TextureFormatKind[] Supported =
        {
            TextureFormatKind.Bmp,
            TextureFormatKind.Tga,
            TextureFormatKind.Dds,
        };

        public IReadOnlyList<TextureFormatKind> SupportedFormats => Supported;
        public bool CanDecode(TextureFormatKind format)
            => format == TextureFormatKind.Bmp || format == TextureFormatKind.Tga || format == TextureFormatKind.Dds;

        public Texture2D Decode(byte[] data, TextureDecodeOptions options)
        {
            if (data == null || data.Length == 0) throw new TextureDecodeException(TextureFormatKind.Unknown, "Texture payload is empty.");
            TextureFormatKind format = TextureFormatDetector.Detect(data);
            int maxDimension = options?.MaxDimension ?? 8192;
            if (maxDimension <= 0) throw new TextureDecodeException(format, "Maximum texture dimension must be positive.");
            return format switch
            {
                TextureFormatKind.Bmp => DecodeBmp(data, options, maxDimension),
                TextureFormatKind.Tga => DecodeTga(data, options, maxDimension),
                TextureFormatKind.Dds => DecodeDds(data, options, maxDimension),
                _ => throw new TextureDecodeException(format, "LegacyTextureDecoder supports BMP, TGA and DDS only."),
            };
        }

        private static Texture2D DecodeBmp(byte[] data, TextureDecodeOptions options, int maxDimension)
        {
            const TextureFormatKind format = TextureFormatKind.Bmp;
            if (data.Length < 54 || data[0] != 'B' || data[1] != 'M') throw Invalid(format, "BMP header is truncated.");
            int pixelOffset = ReadInt32(data, 10);
            int dibSize = ReadInt32(data, 14);
            if (dibSize < 40 || 14L + dibSize > pixelOffset || pixelOffset > data.Length) throw Invalid(format, "Unsupported BMP DIB header.");
            int width = ReadInt32(data, 18);
            int signedHeight = ReadInt32(data, 22);
            bool topDown = signedHeight < 0;
            int height = signedHeight == int.MinValue ? 0 : Math.Abs(signedHeight);
            ValidateDimensions(format, width, height, maxDimension);
            if (ReadUInt16(data, 26) != 1) throw Invalid(format, "BMP plane count must be 1.");
            int bits = ReadUInt16(data, 28);
            uint compression = ReadUInt32(data, 30);
            if (compression != 0 || (bits != 8 && bits != 24 && bits != 32))
            {
                throw Invalid(format, "Only uncompressed 8/24/32-bit BMP is supported.");
            }

            int rowBytes = checked(((width * bits + 31) / 32) * 4);
            if ((long)pixelOffset + (long)rowBytes * height > data.Length) throw Invalid(format, "BMP pixel payload is truncated.");
            Color32[] palette = null;
            if (bits == 8)
            {
                int paletteCount = ReadInt32(data, 46);
                if (paletteCount <= 0) paletteCount = 256;
                int paletteOffset = 14 + dibSize;
                if (paletteCount > 256 || paletteOffset + paletteCount * 4 > pixelOffset) throw Invalid(format, "BMP palette is invalid.");
                palette = new Color32[paletteCount];
                for (int index = 0; index < paletteCount; index++)
                {
                    int source = paletteOffset + index * 4;
                    palette[index] = new Color32(data[source + 2], data[source + 1], data[source], 255);
                }
            }

            var pixels = new Color32[checked(width * height)];
            for (int fileY = 0; fileY < height; fileY++)
            {
                int outputY = topDown ? height - 1 - fileY : fileY;
                int row = pixelOffset + fileY * rowBytes;
                for (int x = 0; x < width; x++)
                {
                    Color32 color;
                    if (bits == 8)
                    {
                        int paletteIndex = data[row + x];
                        if (paletteIndex >= palette.Length) throw Invalid(format, "BMP palette index is out of range.");
                        color = palette[paletteIndex];
                    }
                    else
                    {
                        int source = row + x * (bits / 8);
                        color = new Color32(data[source + 2], data[source + 1], data[source], bits == 32 ? data[source + 3] : (byte)255);
                    }

                    pixels[outputY * width + x] = color;
                }
            }

            return CreateRgbaTexture(width, height, pixels, options);
        }

        private static Texture2D DecodeTga(byte[] data, TextureDecodeOptions options, int maxDimension)
        {
            const TextureFormatKind format = TextureFormatKind.Tga;
            if (data.Length < 18) throw Invalid(format, "TGA header is truncated.");
            int idLength = data[0];
            int colorMapType = data[1];
            int imageType = data[2];
            if (colorMapType != 0) throw Invalid(format, "Color-mapped TGA is not supported.");
            bool rle = imageType == 10 || imageType == 11;
            bool grayscale = imageType == 3 || imageType == 11;
            if (!rle && imageType != 2 && imageType != 3) throw Invalid(format, "Unsupported TGA image type.");
            int width = ReadUInt16(data, 12);
            int height = ReadUInt16(data, 14);
            ValidateDimensions(format, width, height, maxDimension);
            int bits = data[16];
            if (grayscale ? bits != 8 : bits != 16 && bits != 24 && bits != 32)
            {
                throw Invalid(format, "Unsupported TGA pixel depth.");
            }

            int offset = checked(18 + idLength);
            if (offset > data.Length) throw Invalid(format, "TGA image ID is truncated.");
            int count = checked(width * height);
            var fileOrder = new Color32[count];
            int written = 0;
            while (written < count)
            {
                int packetCount = 1;
                bool repeated = false;
                if (rle)
                {
                    if (offset >= data.Length) throw Invalid(format, "TGA RLE stream is truncated.");
                    byte header = data[offset++];
                    packetCount = (header & 0x7F) + 1;
                    repeated = (header & 0x80) != 0;
                    if (written + packetCount > count) throw Invalid(format, "TGA RLE packet exceeds image bounds.");
                }

                if (repeated)
                {
                    Color32 color = ReadTgaPixel(data, ref offset, bits, grayscale);
                    for (int index = 0; index < packetCount; index++) fileOrder[written++] = color;
                }
                else
                {
                    for (int index = 0; index < packetCount; index++) fileOrder[written++] = ReadTgaPixel(data, ref offset, bits, grayscale);
                }
            }

            bool topOrigin = (data[17] & 0x20) != 0;
            bool rightOrigin = (data[17] & 0x10) != 0;
            var pixels = new Color32[count];
            for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                int outputX = rightOrigin ? width - 1 - x : x;
                int outputY = topOrigin ? height - 1 - y : y;
                pixels[outputY * width + outputX] = fileOrder[y * width + x];
            }

            return CreateRgbaTexture(width, height, pixels, options);
        }

        private static Texture2D DecodeDds(byte[] data, TextureDecodeOptions options, int maxDimension)
        {
            const TextureFormatKind format = TextureFormatKind.Dds;
            if (data.Length < 128 || ReadUInt32(data, 0) != 0x20534444 || ReadUInt32(data, 4) != 124)
            {
                throw Invalid(format, "DDS header is truncated or invalid.");
            }

            int height = ReadInt32(data, 12);
            int width = ReadInt32(data, 16);
            ValidateDimensions(format, width, height, maxDimension);
            if (ReadUInt32(data, 76) != 32) throw Invalid(format, "DDS pixel-format header is invalid.");
            uint pixelFlags = ReadUInt32(data, 80);
            uint fourCc = ReadUInt32(data, 84);
            if ((pixelFlags & 0x4) != 0)
            {
                TextureFormat unityFormat;
                int blockBytes;
                if (fourCc == FourCc('D', 'X', 'T', '1')) { unityFormat = TextureFormat.DXT1; blockBytes = 8; }
                else if (fourCc == FourCc('D', 'X', 'T', '5')) { unityFormat = TextureFormat.DXT5; blockBytes = 16; }
                else throw Invalid(format, "Only DXT1 and DXT5 compressed DDS are supported.");

                int mipCount = Math.Max(1, ReadInt32(data, 28));
                int maximumMipCount = 1;
                for (int size = Math.Max(width, height); size > 1; size /= 2) maximumMipCount++;
                if (mipCount > maximumMipCount) throw Invalid(format, "DDS mip count exceeds the dimensions of the texture.");
                int payloadBytes = ComputeDxtBytes(width, height, mipCount, blockBytes);
                if (128L + payloadBytes > data.Length) throw Invalid(format, "DDS compressed payload is truncated.");
                var payload = new byte[payloadBytes];
                Buffer.BlockCopy(data, 128, payload, 0, payloadBytes);
                var texture = new Texture2D(width, height, unityFormat, mipCount > 1, options?.Linear ?? false);
                try
                {
                    texture.LoadRawTextureData(payload);
                    texture.Apply(false, options?.MakeNoLongerReadable ?? true);
                    Configure(texture);
                    return texture;
                }
                catch
                {
                    UnityEngine.Object.Destroy(texture);
                    throw;
                }
            }

            int bits = ReadInt32(data, 88);
            if (bits != 24 && bits != 32) throw Invalid(format, "Only 24/32-bit uncompressed DDS is supported.");
            uint rMask = ReadUInt32(data, 92);
            uint gMask = ReadUInt32(data, 96);
            uint bMask = ReadUInt32(data, 100);
            uint aMask = ReadUInt32(data, 104);
            int bytesPerPixel = bits / 8;
            int byteCount = checked(width * height * bytesPerPixel);
            if (128L + byteCount > data.Length) throw Invalid(format, "DDS pixel payload is truncated.");
            var pixels = new Color32[checked(width * height)];
            for (int index = 0; index < pixels.Length; index++)
            {
                uint value = bytesPerPixel == 4 ? ReadUInt32(data, 128 + index * 4) : ReadUInt24(data, 128 + index * 3);
                pixels[index] = new Color32(
                    ExtractMask(value, rMask),
                    ExtractMask(value, gMask),
                    ExtractMask(value, bMask),
                    aMask == 0 ? (byte)255 : ExtractMask(value, aMask));
            }

            return CreateRgbaTexture(width, height, pixels, options);
        }

        private static Color32 ReadTgaPixel(byte[] data, ref int offset, int bits, bool grayscale)
        {
            int bytes = bits / 8;
            if (offset < 0 || offset + bytes > data.Length) throw Invalid(TextureFormatKind.Tga, "TGA pixel stream is truncated.");
            if (grayscale)
            {
                byte value = data[offset++];
                return new Color32(value, value, value, 255);
            }

            if (bits == 16)
            {
                ushort packed = (ushort)(data[offset] | data[offset + 1] << 8);
                offset += 2;
                return new Color32(
                    (byte)(((packed >> 10) & 31) * 255 / 31),
                    (byte)(((packed >> 5) & 31) * 255 / 31),
                    (byte)((packed & 31) * 255 / 31),
                    255);
            }

            Color32 result = new Color32(data[offset + 2], data[offset + 1], data[offset], bits == 32 ? data[offset + 3] : (byte)255);
            offset += bytes;
            return result;
        }

        private static Texture2D CreateRgbaTexture(int width, int height, Color32[] pixels, TextureDecodeOptions options)
        {
            var texture = new Texture2D(width, height, TextureFormat.RGBA32, options?.GenerateMipmaps ?? false, options?.Linear ?? false);
            try
            {
                texture.SetPixels32(pixels);
                texture.Apply(options?.GenerateMipmaps ?? false, options?.MakeNoLongerReadable ?? true);
                Configure(texture);
                return texture;
            }
            catch
            {
                UnityEngine.Object.Destroy(texture);
                throw;
            }
        }

        private static void Configure(Texture2D texture)
        {
            texture.wrapMode = TextureWrapMode.Clamp;
            texture.filterMode = FilterMode.Bilinear;
        }

        private static void ValidateDimensions(TextureFormatKind format, int width, int height, int maxDimension)
        {
            if (width <= 0 || height <= 0 || width > maxDimension || height > maxDimension)
            {
                throw Invalid(format, $"Image dimensions {width}x{height} exceed the configured {maxDimension}x{maxDimension} limit.");
            }
            if ((long)width * height > int.MaxValue) throw Invalid(format, "Image pixel count is too large.");
        }

        private static int ComputeDxtBytes(int width, int height, int mipCount, int blockBytes)
        {
            long total = 0;
            for (int mip = 0; mip < mipCount; mip++)
            {
                total += (long)Math.Max(1, (width + 3) / 4) * Math.Max(1, (height + 3) / 4) * blockBytes;
                if (total > int.MaxValue) throw Invalid(TextureFormatKind.Dds, "DDS mip chain is too large.");
                width = Math.Max(1, width / 2);
                height = Math.Max(1, height / 2);
            }
            return (int)total;
        }

        private static byte ExtractMask(uint value, uint mask)
        {
            if (mask == 0) return 0;
            int shift = 0;
            while (((mask >> shift) & 1) == 0) shift++;
            uint normalizedMask = mask >> shift;
            uint component = (value & mask) >> shift;
            return (byte)((component * 255u + normalizedMask / 2u) / normalizedMask);
        }

        private static uint FourCc(char a, char b, char c, char d)
            => (uint)a | (uint)b << 8 | (uint)c << 16 | (uint)d << 24;
        private static ushort ReadUInt16(byte[] data, int offset) => (ushort)(data[offset] | data[offset + 1] << 8);
        private static int ReadInt32(byte[] data, int offset) => unchecked((int)ReadUInt32(data, offset));
        private static uint ReadUInt24(byte[] data, int offset) => (uint)(data[offset] | data[offset + 1] << 8 | data[offset + 2] << 16);
        private static uint ReadUInt32(byte[] data, int offset)
            => (uint)(data[offset] | data[offset + 1] << 8 | data[offset + 2] << 16 | data[offset + 3] << 24);
        private static TextureDecodeException Invalid(TextureFormatKind format, string message) => new(format, message);
    }
}
