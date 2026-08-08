using System;
using System.Threading;
using UnityEngine;

namespace NormalMapDraw.Export.Maps
{
    /// <summary>
    /// Converts an RGBA32 normal texture into PNG RGB8 rows (top row first).
    /// Green is inverted when exporting DirectX -Y convention.
    /// </summary>
    internal sealed class NormalRgbRowReader : IPngRowReader
    {
        private readonly Texture2D _texture;
        private readonly bool _flipGreen;

        public NormalRgbRowReader(Texture2D texture, bool flipGreen)
        {
            _texture = texture;
            _flipGreen = flipGreen;
        }

        public int Width => _texture.width;

        public int Height => _texture.height;

        public int RowBytes => Width * 3;

        public void CopyRow(int rowFromTop, byte[] destination, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (destination == null || destination.Length < RowBytes)
            {
                throw new MapExportException(
                    MapExportError.InvalidMap,
                    $"Normal row buffer must hold at least {RowBytes} bytes.");
            }

            Color32[] pixels;
            try
            {
                pixels = _texture.GetPixels32(0, _texture.height - 1 - rowFromTop, Width, 1);
            }
            catch (Exception ex)
            {
                throw new MapExportException(
                    MapExportError.TextureNotReadable,
                    "Could not read normal texture pixels; the texture must be CPU-readable.",
                    ex);
            }

            if (pixels == null || pixels.Length < Width)
            {
                throw new MapExportException(
                    MapExportError.TextureNotReadable,
                    "Normal texture returned an unexpected pixel row size.");
            }

            for (int x = 0; x < Width; x++)
            {
                int offset = x * 3;
                destination[offset] = pixels[x].r;
                destination[offset + 1] = _flipGreen ? (byte)(255 - pixels[x].g) : pixels[x].g;
                destination[offset + 2] = pixels[x].b;
            }
        }
    }

    /// <summary>
    /// Converts a signed RHalf/RFloat height texture into PNG 16-bit grayscale
    /// rows (top row first). Signed height h in [-1, 1] maps to
    /// <c>0.5 + 0.5 * h</c>, so 0.5 is neutral; out-of-range and non-finite
    /// samples are clamped and reported through <see cref="SawOutOfRange"/>.
    /// </summary>
    internal sealed class HeightR16RowReader : IPngRowReader
    {
        private readonly Texture2D _texture;

        public HeightR16RowReader(Texture2D texture)
        {
            _texture = texture;
        }

        public int Width => _texture.width;

        public int Height => _texture.height;

        public int RowBytes => Width * 2;

        public bool SawOutOfRange { get; private set; }

        public void CopyRow(int rowFromTop, byte[] destination, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (destination == null || destination.Length < RowBytes)
            {
                throw new MapExportException(
                    MapExportError.InvalidMap,
                    $"Height row buffer must hold at least {RowBytes} bytes.");
            }

            Color[] pixels;
            try
            {
                pixels = _texture.GetPixels(0, _texture.height - 1 - rowFromTop, Width, 1);
            }
            catch (Exception ex)
            {
                throw new MapExportException(
                    MapExportError.TextureNotReadable,
                    "Could not read height texture pixels; the texture must be CPU-readable.",
                    ex);
            }

            if (pixels == null || pixels.Length < Width)
            {
                throw new MapExportException(
                    MapExportError.TextureNotReadable,
                    "Height texture returned an unexpected pixel row size.");
            }

            for (int x = 0; x < Width; x++)
            {
                float height = pixels[x].r;
                float normalized;
                if (height >= -1f && height <= 1f)
                {
                    normalized = height * 0.5f + 0.5f;
                }
                else
                {
                    SawOutOfRange = true;
                    normalized = height < -1f ? 0f : height > 1f ? 1f : 0.5f;
                }

                ushort value = (ushort)Mathf.RoundToInt(normalized * 65535f);
                destination[x * 2] = (byte)(value >> 8);
                destination[x * 2 + 1] = (byte)(value & 0xFF);
            }
        }
    }
}
