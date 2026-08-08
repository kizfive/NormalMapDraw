using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using NormalMapDraw.Core;
using UnityEngine;

namespace NormalMapDraw.Painting
{
    public readonly struct HeightLayerBinding
    {
        public HeightLayerBinding(RenderTexture height, bool visible, float opacity, float heightScale, bool inverted)
        {
            Height = height;
            Visible = visible;
            Opacity = Mathf.Clamp01(opacity);
            HeightScale = heightScale;
            Inverted = inverted;
        }

        public RenderTexture Height { get; }
        public bool Visible { get; }
        public float Opacity { get; }
        public float HeightScale { get; }
        public bool Inverted { get; }
    }

    /// <summary>
    /// Tile-aware signed-height compositor. Dispatches ordered GPU kernels and
    /// produces an OpenGL +Y tangent-space normal suitable for Blender.
    /// </summary>
    public sealed class ComputeHeightLayerCompositor : IHeightLayerCompositor, IDisposable
    {
        private const int ThreadGroupSize = 8;
        private readonly ComputeShader _shader;
        private readonly int _clearKernel;
        private readonly int _addKernel;
        private readonly int _normalKernel;
        private readonly List<HeightLayerBinding> _layers = new(ProjectSchema.MaxLayersPerMaterial);
        private RectInt _dirty;
        private Texture _baseNormal;
        private NormalConvention _baseNormalConvention;
        private bool _disposed;

        public ComputeHeightLayerCompositor(ComputeShader shader, int width, int height)
        {
            _shader = shader != null ? shader : throw new ArgumentNullException(nameof(shader));
            if (width <= 0 || width > ProjectSchema.MaxCanvasDimension) throw new ArgumentOutOfRangeException(nameof(width));
            if (height <= 0 || height > ProjectSchema.MaxCanvasDimension) throw new ArgumentOutOfRangeException(nameof(height));

            Width = width;
            Height = height;
            _clearKernel = shader.FindKernel("ClearHeight");
            _addKernel = shader.FindKernel("AddHeight");
            _normalKernel = shader.FindKernel("HeightToNormal");
            CompositeHeight = CreateTarget(width, height, RenderTextureFormat.RHalf, "NMD Composite Height");
            CompositeNormal = CreateTarget(width, height, RenderTextureFormat.ARGB32, "NMD Composite Normal");
            MarkDirty(new RectInt(0, 0, width, height));
        }

        public int Width { get; }
        public int Height { get; }
        public float NormalStrength { get; set; } = 1f;
        public RenderTexture CompositeHeight { get; }
        public RenderTexture CompositeNormal { get; }

        public void SetLayers(IReadOnlyList<HeightLayerBinding> layers)
        {
            ThrowIfDisposed();
            if (layers == null) throw new ArgumentNullException(nameof(layers));
            if (layers.Count > ProjectSchema.MaxLayersPerMaterial)
            {
                throw new ArgumentOutOfRangeException(nameof(layers), $"At most {ProjectSchema.MaxLayersPerMaterial} layers are supported.");
            }

            _layers.Clear();
            for (int i = 0; i < layers.Count; i++)
            {
                HeightLayerBinding binding = layers[i];
                if (binding.Height == null || binding.Height.width != Width || binding.Height.height != Height)
                {
                    throw new ArgumentException($"Layer {i} must be a {Width}x{Height} render texture.", nameof(layers));
                }

                _layers.Add(binding);
            }

            MarkDirty(new RectInt(0, 0, Width, Height));
        }

        public void SetBaseNormal(Texture texture, NormalConvention convention)
        {
            ThrowIfDisposed();
            _baseNormal = texture;
            _baseNormalConvention = convention;
            MarkDirty(new RectInt(0, 0, Width, Height));
        }

        public void MarkDirty(RectInt texelRegion)
        {
            ThrowIfDisposed();
            RectInt bounded = Intersect(texelRegion, new RectInt(0, 0, Width, Height));
            if (bounded.width <= 0 || bounded.height <= 0) return;
            _dirty = _dirty.width <= 0 || _dirty.height <= 0 ? bounded : Union(_dirty, bounded);
        }

        public Task RecomposeDirtyAsync(CancellationToken cancellationToken)
        {
            ThrowIfDisposed();
            cancellationToken.ThrowIfCancellationRequested();
            if (_dirty.width <= 0 || _dirty.height <= 0) return Task.CompletedTask;
            RectInt region = _dirty;
            _dirty = default;
            Dispatch(region);
            return Task.CompletedTask;
        }

        public Task RecomposeAllAsync(CancellationToken cancellationToken)
        {
            MarkDirty(new RectInt(0, 0, Width, Height));
            return RecomposeDirtyAsync(cancellationToken);
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            CompositeHeight.Release();
            CompositeNormal.Release();
            UnityEngine.Object.Destroy(CompositeHeight);
            UnityEngine.Object.Destroy(CompositeNormal);
        }

        private void Dispatch(RectInt region)
        {
            SetRegion(region);
            _shader.SetTexture(_clearKernel, "_CompositeHeight", CompositeHeight);
            DispatchKernel(_clearKernel, region);

            for (int i = 0; i < _layers.Count; i++)
            {
                HeightLayerBinding layer = _layers[i];
                if (!layer.Visible || Mathf.Approximately(layer.Opacity, 0f) || Mathf.Approximately(layer.HeightScale, 0f))
                {
                    continue;
                }

                _shader.SetTexture(_addKernel, "_LayerHeight", layer.Height);
                _shader.SetTexture(_addKernel, "_CompositeHeight", CompositeHeight);
                float sign = layer.Inverted ? -1f : 1f;
                _shader.SetFloat("_LayerWeight", layer.Opacity * layer.HeightScale * sign);
                DispatchKernel(_addKernel, region);
            }

            _shader.SetTexture(_normalKernel, "_CompositeHeight", CompositeHeight);
            _shader.SetTexture(_normalKernel, "_CompositeNormal", CompositeNormal);
            _shader.SetTexture(_normalKernel, "_BaseNormal", _baseNormal != null ? _baseNormal : Texture2D.whiteTexture);
            _shader.SetInt("_UseBaseNormal", _baseNormal != null ? 1 : 0);
            _shader.SetInt("_BaseNormalDirectX", _baseNormalConvention == NormalConvention.DirectXNegativeY ? 1 : 0);
            _shader.SetFloat("_NormalStrength", Mathf.Max(0f, NormalStrength));
            DispatchKernel(_normalKernel, region);
        }

        private void SetRegion(RectInt region)
        {
            _shader.SetInts("_TextureSize", Width, Height);
            _shader.SetInts("_RegionOffset", region.xMin, region.yMin);
            _shader.SetInts("_RegionSize", region.width, region.height);
        }

        private void DispatchKernel(int kernel, RectInt region)
        {
            int groupsX = Mathf.CeilToInt(region.width / (float)ThreadGroupSize);
            int groupsY = Mathf.CeilToInt(region.height / (float)ThreadGroupSize);
            _shader.Dispatch(kernel, groupsX, groupsY, 1);
        }

        private static RenderTexture CreateTarget(int width, int height, RenderTextureFormat format, string name)
        {
            var target = new RenderTexture(width, height, 0, format, RenderTextureReadWrite.Linear)
            {
                name = name,
                enableRandomWrite = true,
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                useMipMap = false,
                autoGenerateMips = false,
            };
            if (!target.Create()) throw new InvalidOperationException($"Could not allocate {name} ({width}x{height}, {format}).");
            return target;
        }

        private static RectInt Intersect(RectInt left, RectInt right)
        {
            int xMin = Mathf.Max(left.xMin, right.xMin);
            int yMin = Mathf.Max(left.yMin, right.yMin);
            int xMax = Mathf.Min(left.xMax, right.xMax);
            int yMax = Mathf.Min(left.yMax, right.yMax);
            return xMax > xMin && yMax > yMin ? new RectInt(xMin, yMin, xMax - xMin, yMax - yMin) : default;
        }

        private static RectInt Union(RectInt left, RectInt right)
        {
            int xMin = Mathf.Min(left.xMin, right.xMin);
            int yMin = Mathf.Min(left.yMin, right.yMin);
            int xMax = Mathf.Max(left.xMax, right.xMax);
            int yMax = Mathf.Max(left.yMax, right.yMax);
            return new RectInt(xMin, yMin, xMax - xMin, yMax - yMin);
        }

        private void ThrowIfDisposed()
        {
            if (_disposed) throw new ObjectDisposedException(nameof(ComputeHeightLayerCompositor));
        }
    }
}
