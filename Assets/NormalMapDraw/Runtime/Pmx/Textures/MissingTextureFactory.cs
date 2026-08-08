using System;
using UnityEngine;

namespace NormalMapDraw.Pmx.Textures
{
    /// <summary>
    /// Deterministic magenta/black checker used when a requested texture cannot
    /// be found or decoded. The same inputs always produce the same pixels.
    /// </summary>
    public static class MissingTextureFactory
    {
        public static readonly Color32 Magenta = new Color32(255, 0, 255, 255);
        public static readonly Color32 Black = new Color32(0, 0, 0, 255);

        public const int DefaultSize = 64;
        public const int DefaultCheckerSize = 16;

        public static Texture2D CreateDefault()
        {
            return CreateChecker(DefaultSize, DefaultSize, DefaultCheckerSize);
        }

        public static Texture2D CreateChecker(int width, int height, int checkerSize = DefaultCheckerSize, bool linear = false)
        {
            if (width <= 0 || height <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(width), "Checker texture dimensions must be positive.");
            }

            if ((long)width * height > int.MaxValue)
            {
                throw new ArgumentOutOfRangeException(nameof(width), "Checker texture dimensions exceed the pixel array limit.");
            }

            if (checkerSize <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(checkerSize), "Checker cell size must be positive.");
            }

            var texture = new Texture2D(width, height, TextureFormat.RGBA32, false, linear);
            var pixels = new Color32[width * height];
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    bool isMagenta = ((x / checkerSize) + (y / checkerSize)) % 2 == 0;
                    pixels[y * width + x] = isMagenta ? Magenta : Black;
                }
            }

            texture.SetPixels32(pixels);
            texture.wrapMode = TextureWrapMode.Repeat;
            texture.filterMode = FilterMode.Point;
            texture.Apply(false, false);
            return texture;
        }
    }
}
