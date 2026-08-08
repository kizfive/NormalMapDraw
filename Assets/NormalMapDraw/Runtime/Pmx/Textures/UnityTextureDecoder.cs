using System.Collections.Generic;
using UnityEngine;

namespace NormalMapDraw.Pmx.Textures
{
    /// <summary>
    /// Default decoder for the formats Unity Texture2D.LoadImage can safely
    /// decode: PNG and JPEG. Must be called on the Unity main thread.
    /// </summary>
    public sealed class UnityTextureDecoder : ITextureDecoder
    {
        private static readonly TextureFormatKind[] Supported =
        {
            TextureFormatKind.Png,
            TextureFormatKind.Jpeg,
        };

        public IReadOnlyList<TextureFormatKind> SupportedFormats => Supported;

        public bool CanDecode(TextureFormatKind format)
        {
            return format == TextureFormatKind.Png || format == TextureFormatKind.Jpeg;
        }

        public Texture2D Decode(byte[] data, TextureDecodeOptions options)
        {
            if (data == null || data.Length == 0)
            {
                throw new TextureDecodeException(TextureFormatKind.Unknown, "Cannot decode an empty byte array.");
            }

            TextureFormatKind detected = TextureFormatDetector.Detect(data);
            if (!CanDecode(detected))
            {
                throw new TextureDecodeException(detected, $"UnityTextureDecoder only decodes PNG and JPEG; detected {TextureFormatDetector.GetDisplayName(detected)}.");
            }

            bool generateMipmaps = options != null && options.GenerateMipmaps;
            bool linear = options != null && options.Linear;
            int maxDimension = options?.MaxDimension ?? 8192;
            if (maxDimension <= 0)
            {
                throw new TextureDecodeException(detected, "Maximum texture dimension must be positive.");
            }

            if (!TryReadDimensions(data, detected, out int width, out int height))
            {
                throw new TextureDecodeException(detected, "Image dimensions could not be read before allocation.");
            }

            if (width <= 0 || height <= 0 || width > maxDimension || height > maxDimension)
            {
                throw new TextureDecodeException(
                    detected,
                    $"Image dimensions {width}x{height} exceed the configured {maxDimension}x{maxDimension} limit.");
            }

            var texture = new Texture2D(2, 2, TextureFormat.RGBA32, generateMipmaps, linear);
            if (!texture.LoadImage(data))
            {
                UnityEngine.Object.Destroy(texture);
                throw new TextureDecodeException(detected, "Unity Texture2D.LoadImage rejected the PNG/JPEG payload (corrupt or truncated file).");
            }

            texture.wrapMode = TextureWrapMode.Clamp;
            texture.filterMode = FilterMode.Bilinear;
            if (options != null && options.MakeNoLongerReadable)
            {
                texture.Apply(false, true);
            }

            return texture;
        }

        private static bool TryReadDimensions(byte[] data, TextureFormatKind format, out int width, out int height)
        {
            width = 0;
            height = 0;
            if (format == TextureFormatKind.Png)
            {
                if (data.Length < 24)
                {
                    return false;
                }

                width = ReadBigEndianInt32(data, 16);
                height = ReadBigEndianInt32(data, 20);
                return width > 0 && height > 0;
            }

            if (format != TextureFormatKind.Jpeg || data.Length < 4)
            {
                return false;
            }

            int offset = 2;
            while (offset + 8 < data.Length)
            {
                while (offset < data.Length && data[offset] != 0xFF)
                {
                    offset++;
                }

                while (offset < data.Length && data[offset] == 0xFF)
                {
                    offset++;
                }

                if (offset >= data.Length)
                {
                    return false;
                }

                byte marker = data[offset++];
                if (marker == 0xD8 || marker == 0xD9 || (marker >= 0xD0 && marker <= 0xD7))
                {
                    continue;
                }

                if (offset + 1 >= data.Length)
                {
                    return false;
                }

                int segmentLength = (data[offset] << 8) | data[offset + 1];
                if (segmentLength < 2 || offset + segmentLength > data.Length)
                {
                    return false;
                }

                bool isStartOfFrame = marker >= 0xC0 && marker <= 0xCF
                    && marker != 0xC4 && marker != 0xC8 && marker != 0xCC;
                if (isStartOfFrame)
                {
                    if (segmentLength < 7)
                    {
                        return false;
                    }

                    height = (data[offset + 3] << 8) | data[offset + 4];
                    width = (data[offset + 5] << 8) | data[offset + 6];
                    return width > 0 && height > 0;
                }

                offset += segmentLength;
            }

            return false;
        }

        private static int ReadBigEndianInt32(byte[] data, int offset)
        {
            uint value = ((uint)data[offset] << 24)
                | ((uint)data[offset + 1] << 16)
                | ((uint)data[offset + 2] << 8)
                | data[offset + 3];
            return value > int.MaxValue ? -1 : (int)value;
        }
    }
}
