using System;
using System.Collections.Generic;
using NormalMapDraw.Core;
using UnityEngine;

namespace NormalMapDraw.Painting.Projection.Gpu
{
    public sealed class GpuProjectionDispatchBackend : IProjectionDispatchBackend
    {
        private const int ThreadGroupSize = 8;
        private const int MaximumResolvedSamples = 4096;
        private const int MaximumTilesPerBatch = 512;
        private readonly ComputeShader _shader;
        private readonly IProjectionHitResolver _hits;
        private readonly IProjectionTileIndex _tiles;
        private readonly IGpuProjectionResourceProvider _resources;
        private readonly int _paintKernel;
        private readonly int _blurKernel;
        private readonly List<GpuStrokeSample> _gpuSamples = new(MaximumResolvedSamples);
        private readonly List<RectInt> _batchTiles = new(MaximumTilesPerBatch);
        private readonly List<RectInt> _dirty = new();
        private ComputeBuffer _sampleBuffer;
        private ProjectionStrokeDescriptor _descriptor;
        private GpuProjectionResources _active;
        private bool _recording;
        private bool _disposed;

        public GpuProjectionDispatchBackend(
            ComputeShader shader,
            IProjectionHitResolver hitResolver,
            IProjectionTileIndex tileIndex,
            IGpuProjectionResourceProvider resources)
        {
            _shader = shader != null ? shader : throw new ArgumentNullException(nameof(shader));
            _hits = hitResolver ?? throw new ArgumentNullException(nameof(hitResolver));
            _tiles = tileIndex ?? throw new ArgumentNullException(nameof(tileIndex));
            _resources = resources ?? throw new ArgumentNullException(nameof(resources));
            _paintKernel = shader.FindKernel("PaintHeight");
            _blurKernel = shader.FindKernel("BlurHeight");
        }

        public void BeginStroke(in ProjectionStrokeDescriptor descriptor)
        {
            ThrowIfDisposed();
            if (_recording) throw new InvalidOperationException("A GPU projection stroke is already active.");
            _descriptor = descriptor;
            _active = _resources.BeginStroke(descriptor)
                ?? throw new InvalidOperationException("Projection resource provider returned null.");
            ValidateResources(_active, descriptor.CanvasWidth, descriptor.CanvasHeight);
            _dirty.Clear();
            _recording = true;
        }

        public void UploadBatch(in ProjectionStrokeBatch batch)
        {
            ThrowIfDisposed();
            if (!_recording) throw new InvalidOperationException("BeginStroke must be called before UploadBatch.");
            if (batch.MaterialIndex != _descriptor.MaterialIndex) throw new InvalidOperationException("Projection batch material changed mid-stroke.");
            ResolveSamples(batch);
            if (_gpuSamples.Count == 0) return;
            BuildTiles();
            if (_batchTiles.Count == 0) return;
            EnsureBuffer(_gpuSamples.Count);
            _sampleBuffer.SetData(_gpuSamples);
            BindCommon(_paintKernel);
            BindCommon(_blurKernel);
            bool hasBlur = false;
            for (int index = 0; index < _gpuSamples.Count; index++)
            {
                if (_gpuSamples[index].Parameters.z == (float)BrushTool.Blur) { hasBlur = true; break; }
            }
            if (hasBlur)
            {
                if (_active.BlurSnapshot == null) throw new InvalidOperationException("Blur requires a snapshot render texture.");
                Graphics.Blit(_active.TargetHeight, _active.BlurSnapshot);
            }

            foreach (RectInt tile in _batchTiles)
            {
                int kernel = hasBlur ? _blurKernel : _paintKernel;
                _shader.SetInts("_RegionOffset", tile.xMin, tile.yMin);
                _shader.SetInts("_RegionSize", tile.width, tile.height);
                _shader.Dispatch(
                    kernel,
                    Mathf.CeilToInt(tile.width / (float)ThreadGroupSize),
                    Mathf.CeilToInt(tile.height / (float)ThreadGroupSize),
                    1);
                _dirty.Add(tile);
            }
        }

        public void EndStroke()
        {
            ThrowIfDisposed();
            if (!_recording) throw new InvalidOperationException("No GPU projection stroke is active.");
            _resources.CommitStroke(_dirty);
            ResetRecording();
        }

        public void CancelStroke()
        {
            if (_disposed || !_recording) return;
            _resources.CancelStroke();
            ResetRecording();
        }

        public void Dispose()
        {
            if (_disposed) return;
            if (_recording) CancelStroke();
            _sampleBuffer?.Dispose();
            _sampleBuffer = null;
            _disposed = true;
        }

        private void ResolveSamples(in ProjectionStrokeBatch batch)
        {
            _gpuSamples.Clear();
            for (int index = 0; index < batch.Samples.Length; index++)
            {
                ProjectionBrushSample sample = batch.Samples[index];
                if (!_hits.TryResolve(sample, _descriptor, out ProjectionSurfaceHit hit) || !hit.FrontFacing
                    || hit.LocalRadius <= 0f || !IsFinite(hit.LocalPosition) || !IsFinite(hit.LocalNormal)) continue;
                AddResolved(sample, hit);
                if (batch.MirrorLocalX) AddResolved(sample, hit.MirroredLocalX());
                if (_descriptor.Settings.tool == BrushTool.Stamp) break;
                if (_gpuSamples.Count >= MaximumResolvedSamples) break;
            }
        }

        private void AddResolved(in ProjectionBrushSample sample, in ProjectionSurfaceHit hit)
        {
            BrushTool tool = sample.Eraser ? BrushTool.Erase : _descriptor.Settings.tool;
            if (sample.Invert)
            {
                if (tool == BrushTool.Raise) tool = BrushTool.Lower;
                else if (tool == BrushTool.Lower) tool = BrushTool.Raise;
            }
            float strength = Mathf.Max(0f, _descriptor.Settings.strength) * sample.StrengthScale;
            _gpuSamples.Add(new GpuStrokeSample
            {
                PositionRadius = new Vector4(hit.LocalPosition.x, hit.LocalPosition.y, hit.LocalPosition.z,
                    hit.LocalRadius * Mathf.Max(0.001f, sample.SizeScale)),
                NormalStrength = new Vector4(hit.LocalNormal.x, hit.LocalNormal.y, hit.LocalNormal.z, strength),
                Parameters = new Vector4(
                    _descriptor.Settings.rotationDegrees * Mathf.Deg2Rad,
                    Mathf.Clamp01(_descriptor.Settings.hardness),
                    (float)tool,
                    0f),
            });
        }

        private void BuildTiles()
        {
            _batchTiles.Clear();
            for (int index = 0; index < _gpuSamples.Count && _batchTiles.Count < MaximumTilesPerBatch; index++)
            {
                Vector4 positionRadius = _gpuSamples[index].PositionRadius;
                var hit = new ProjectionSurfaceHit(positionRadius, _gpuSamples[index].NormalStrength, positionRadius.w, true);
                var queried = new List<RectInt>();
                _tiles.QueryIntersectingTiles(hit, queried);
                foreach (RectInt tile in queried)
                {
                    RectInt bounded = Intersect(tile, new RectInt(0, 0, _descriptor.CanvasWidth, _descriptor.CanvasHeight));
                    if (bounded.width <= 0 || bounded.height <= 0 || Contains(_batchTiles, bounded)) continue;
                    _batchTiles.Add(bounded);
                    if (_batchTiles.Count >= MaximumTilesPerBatch) break;
                }
            }
        }

        private void BindCommon(int kernel)
        {
            _shader.SetBuffer(kernel, "_StrokeSamples", _sampleBuffer);
            _shader.SetInt("_StrokeCount", _gpuSamples.Count);
            _shader.SetInts("_TextureSize", _descriptor.CanvasWidth, _descriptor.CanvasHeight);
            _shader.SetTexture(kernel, "_TargetHeight", _active.TargetHeight);
            _shader.SetTexture(kernel, "_HeightRead", _active.BlurSnapshot != null ? _active.BlurSnapshot : _active.TargetHeight);
            _shader.SetTexture(kernel, "_UvLocalPosition", _active.UvLocalPosition);
            _shader.SetTexture(kernel, "_UvLocalNormal", _active.UvLocalNormal);
            _shader.SetTexture(kernel, "_BrushTip", _active.BrushTip != null ? _active.BrushTip : Texture2D.whiteTexture);
        }

        private void EnsureBuffer(int count)
        {
            if (_sampleBuffer != null && _sampleBuffer.count >= count) return;
            _sampleBuffer?.Dispose();
            int capacity = Mathf.NextPowerOfTwo(Mathf.Clamp(count, 1, MaximumResolvedSamples));
            _sampleBuffer = new ComputeBuffer(capacity, 48, ComputeBufferType.Structured);
        }

        private void ResetRecording()
        {
            _recording = false;
            _active = null;
            _gpuSamples.Clear();
            _batchTiles.Clear();
            _dirty.Clear();
        }

        private static void ValidateResources(GpuProjectionResources resources, int width, int height)
        {
            if (resources.TargetHeight == null || !resources.TargetHeight.IsCreated()
                || resources.TargetHeight.width != width || resources.TargetHeight.height != height)
                throw new InvalidOperationException("Projection target height is missing or has the wrong dimensions.");
            if (resources.UvLocalPosition == null || resources.UvLocalNormal == null)
                throw new InvalidOperationException("UV-space local position and normal maps are required.");
        }

        private static bool Contains(IReadOnlyList<RectInt> regions, RectInt candidate)
        {
            for (int index = 0; index < regions.Count; index++) if (regions[index].Equals(candidate)) return true;
            return false;
        }
        private static RectInt Intersect(RectInt left, RectInt right)
        {
            int x0 = Mathf.Max(left.xMin, right.xMin); int y0 = Mathf.Max(left.yMin, right.yMin);
            int x1 = Mathf.Min(left.xMax, right.xMax); int y1 = Mathf.Min(left.yMax, right.yMax);
            return x1 > x0 && y1 > y0 ? new RectInt(x0, y0, x1 - x0, y1 - y0) : default;
        }
        private static bool IsFinite(Vector3 value)
            => !float.IsNaN(value.x) && !float.IsInfinity(value.x)
                && !float.IsNaN(value.y) && !float.IsInfinity(value.y)
                && !float.IsNaN(value.z) && !float.IsInfinity(value.z);
        private void ThrowIfDisposed() { if (_disposed) throw new ObjectDisposedException(nameof(GpuProjectionDispatchBackend)); }

        private struct GpuStrokeSample
        {
            public Vector4 PositionRadius;
            public Vector4 NormalStrength;
            public Vector4 Parameters;
        }
    }
}
