using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using NormalMapDraw.Core;
using UnityEngine;

namespace NormalMapDraw.Export.Maps
{
    /// <summary>
    /// GPU inputs resolved by <see cref="RenderTextureExportMapSource"/>.
    /// </summary>
    public readonly struct RenderTextureExportInput
    {
        public RenderTextureExportInput(
            RenderTexture normal,
            RenderTexture height,
            bool includesBaseNormal)
        {
            Normal = normal;
            Height = height;
            IncludesBaseNormal = includesBaseNormal;
        }

        /// <summary>Final OpenGL +Y tangent-space normal (RNM already applied).</summary>
        public RenderTexture Normal { get; }

        /// <summary>Signed composited height (RHalf).</summary>
        public RenderTexture Height { get; }

        /// <summary>True when the normal map includes a composed external base normal.</summary>
        public bool IncludesBaseNormal { get; }
    }

    /// <summary>
    /// Default <see cref="IExportMapSource"/> that reads the compositor's final
    /// normal/height RenderTextures into CPU-readable Texture2D copies.
    /// Must be driven from the Unity main thread.
    /// </summary>
    public sealed class RenderTextureExportMapSource : IExportMapSource
    {
        private readonly Func<MaterialWorkspaceRecord, CancellationToken, Task<RenderTextureExportInput>> _resolve;

        public RenderTextureExportMapSource(
            Func<MaterialWorkspaceRecord, CancellationToken, Task<RenderTextureExportInput>> resolve)
        {
            _resolve = resolve ?? throw new ArgumentNullException(nameof(resolve));
        }

        public async Task<MaterialExportMaps> GetMapsAsync(
            MaterialWorkspaceRecord workspace,
            CancellationToken cancellationToken)
        {
            if (workspace == null)
            {
                throw new ArgumentNullException(nameof(workspace));
            }

            RenderTextureExportInput input = await _resolve(workspace, cancellationToken);
            ValidateRenderTexture(input.Normal, "normal");
            ValidateRenderTexture(input.Height, "height");
            if (input.Normal.width != input.Height.width || input.Normal.height != input.Height.height)
            {
                throw new MapExportException(
                    MapExportError.InvalidMap,
                    "Normal and height render textures must share the same dimensions.");
            }

            Texture2D normal = ReadRenderTexture(input.Normal, TextureFormat.RGBA32, "normal");
            var warnings = new List<string>();
            TextureFormat heightFormat = SystemInfo.SupportsTextureFormat(TextureFormat.RHalf)
                ? TextureFormat.RHalf
                : TextureFormat.RFloat;
            if (heightFormat == TextureFormat.RFloat)
            {
                warnings.Add("Device does not support RHalf CPU textures; height was read as 32-bit float.");
            }

            Texture2D height = ReadRenderTexture(input.Height, heightFormat, "height");
            return new MaterialExportMaps
            {
                NormalRgba32 = normal,
                HeightR16F = height,
                IncludesBaseNormal = input.IncludesBaseNormal,
                EdgeDilationPixelsApplied = 0,
                Warnings = warnings,
            };
        }

        private static void ValidateRenderTexture(RenderTexture texture, string label)
        {
            if (texture == null)
            {
                throw new MapExportException(
                    MapExportError.InvalidMap,
                    $"{label} render texture is null.");
            }

            if (!texture.IsCreated())
            {
                throw new MapExportException(
                    MapExportError.InvalidMap,
                    $"{label} render texture is not created.");
            }

            if (texture.width <= 0 || texture.width > ProjectSchema.MaxCanvasDimension
                || texture.height <= 0 || texture.height > ProjectSchema.MaxCanvasDimension)
            {
                throw new MapExportException(
                    MapExportError.InvalidMap,
                    $"{label} render texture dimensions {texture.width}x{texture.height} are outside 1..{ProjectSchema.MaxCanvasDimension}.");
            }
        }

        private static Texture2D ReadRenderTexture(
            RenderTexture source,
            TextureFormat format,
            string label)
        {
            Texture2D texture = null;
            RenderTexture previous = RenderTexture.active;
            try
            {
                RenderTexture.active = source;
                texture = new Texture2D(source.width, source.height, format, false, true);
                texture.ReadPixels(new Rect(0, 0, source.width, source.height), 0, 0, false);
            }
            catch (Exception ex)
            {
                if (texture != null)
                {
                    UnityEngine.Object.Destroy(texture);
                }

                throw new MapExportException(
                    MapExportError.EncodingFailed,
                    $"Could not read the {label} render texture into a CPU texture.",
                    ex);
            }
            finally
            {
                RenderTexture.active = previous;
            }

            texture.Apply(false, false);
            return texture;
        }
    }
}
