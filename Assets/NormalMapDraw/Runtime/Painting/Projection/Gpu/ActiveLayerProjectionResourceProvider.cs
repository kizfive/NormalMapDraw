using System;
using System.Collections.Generic;
using System.Threading;
using NormalMapDraw.Core;
using UnityEngine;

namespace NormalMapDraw.Painting.Projection.Gpu
{
    public interface IProjectionSurfaceMapProvider
    {
        Texture UvLocalPosition { get; }
        Texture UvLocalNormal { get; }
        Texture BrushTip { get; }
    }

    /// <summary>Connects projected GPU writes to the resident active layer, undo snapshot and compositor.</summary>
    public sealed class ActiveLayerProjectionResourceProvider : IGpuProjectionResourceProvider, IDisposable
    {
        private readonly CompressedR16fWorkspaceResidency _residency;
        private readonly IHeightLayerCompositor _compositor;
        private readonly IProjectionSurfaceMapProvider _surfaceMaps;
        private readonly Func<string> _activeLayerId;
        private RenderTexture _undo;
        private RenderTexture _blur;
        private string _strokeLayerId;

        public ActiveLayerProjectionResourceProvider(
            CompressedR16fWorkspaceResidency residency,
            IHeightLayerCompositor compositor,
            IProjectionSurfaceMapProvider surfaceMaps,
            Func<string> activeLayerId)
        {
            _residency = residency ?? throw new ArgumentNullException(nameof(residency));
            _compositor = compositor ?? throw new ArgumentNullException(nameof(compositor));
            _surfaceMaps = surfaceMaps ?? throw new ArgumentNullException(nameof(surfaceMaps));
            _activeLayerId = activeLayerId ?? throw new ArgumentNullException(nameof(activeLayerId));
        }

        public GpuProjectionResources BeginStroke(in ProjectionStrokeDescriptor descriptor)
        {
            _strokeLayerId = _activeLayerId();
            if (string.IsNullOrWhiteSpace(_strokeLayerId)
                || !_residency.ActiveLayers.TryGetValue(_strokeLayerId, out RenderTexture target))
                throw new InvalidOperationException("The selected height layer is not GPU-resident.");
            EnsureSnapshots(target.width, target.height);
            Graphics.Blit(target, _undo);
            return new GpuProjectionResources
            {
                TargetHeight = target,
                BlurSnapshot = _blur,
                UvLocalPosition = _surfaceMaps.UvLocalPosition,
                UvLocalNormal = _surfaceMaps.UvLocalNormal,
                BrushTip = _surfaceMaps.BrushTip,
            };
        }

        public void CommitStroke(IReadOnlyList<RectInt> dirtyRegions)
        {
            if (string.IsNullOrEmpty(_strokeLayerId)) return;
            _residency.MarkDirty(_strokeLayerId);
            for (int index = 0; index < dirtyRegions.Count; index++) _compositor.MarkDirty(dirtyRegions[index]);
            _compositor.RecomposeDirtyAsync(CancellationToken.None).GetAwaiter().GetResult();
            _strokeLayerId = string.Empty;
        }

        public void CancelStroke()
        {
            if (!string.IsNullOrEmpty(_strokeLayerId)
                && _residency.ActiveLayers.TryGetValue(_strokeLayerId, out RenderTexture target)
                && _undo != null)
                Graphics.Blit(_undo, target);
            _strokeLayerId = string.Empty;
        }

        public void Dispose()
        {
            Release(ref _undo);
            Release(ref _blur);
        }

        private void EnsureSnapshots(int width, int height)
        {
            if (_undo != null && _undo.width == width && _undo.height == height) return;
            Release(ref _undo);
            Release(ref _blur);
            _undo = CreateR16f(width, height, "NMD Stroke Undo");
            _blur = CreateR16f(width, height, "NMD Blur Snapshot");
        }

        private static RenderTexture CreateR16f(int width, int height, string name)
        {
            var texture = new RenderTexture(width, height, 0, RenderTextureFormat.RHalf, RenderTextureReadWrite.Linear)
            {
                name = name,
                enableRandomWrite = true,
                wrapMode = TextureWrapMode.Repeat,
            };
            if (!texture.Create()) throw new InvalidOperationException($"Could not create {name}.");
            return texture;
        }

        private static void Release(ref RenderTexture texture)
        {
            if (texture == null) return;
            texture.Release();
            UnityEngine.Object.Destroy(texture);
            texture = null;
        }
    }
}
