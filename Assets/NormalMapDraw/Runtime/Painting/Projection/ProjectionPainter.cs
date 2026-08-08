using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using NormalMapDraw.Core;
using UnityEngine;

namespace NormalMapDraw.Painting.Projection
{
    /// <summary>
    /// Result of the CPU-side pressure gamma mapping. Size and strength are
    /// mapped independently so the UI can later bind separate curves.
    /// </summary>
    public readonly struct ProjectionPressureMapping
    {
        public ProjectionPressureMapping(float sizeScale, float strengthScale)
        {
            SizeScale = sizeScale;
            StrengthScale = strengthScale;
        }

        public float SizeScale { get; }
        public float StrengthScale { get; }
    }

    /// <summary>
    /// GPU projection painting controller. Owns the strict stroke state machine
    /// and sample batching; all ComputeBuffer/Shader work is delegated to an
    /// injected <see cref="IProjectionDispatchBackend"/> so this folder compiles
    /// and tests without a real projection kernel.
    ///
    /// This class intentionally does not implement projection math. The backend
    /// contract is responsible for depth projection, UV tiling, mirror strokes
    /// and dirty-tile resolution.
    /// </summary>
    public sealed class ProjectionPainter : IProjectionPainter, IDisposable
    {
        public const int DefaultMaxSamplesPerBatch = 2048;
        private const float MaxPressureGamma = 10f;

        private readonly IProjectionDispatchBackend _backend;
        private readonly IMaterialWorkspaceManager _workspaces;
        private readonly IProjectionPaintingGates _gates;
        private readonly bool _ownsBackend;
        private readonly List<ProjectionBrushSample> _pending = new();

        private ProjectionStrokeDescriptor _strokeDescriptor;
        private bool _eraserOverride;
        private bool _invertOverride;
        private bool _hasSpacingAnchor;
        private BrushSample _spacingAnchor;
        private bool _stampAccepted;
        private int _strokeGeneration;
        private ProjectionPainterState _state = ProjectionPainterState.Idle;
        private bool _disposed;

        public ProjectionPainter(
            IProjectionDispatchBackend backend,
            IMaterialWorkspaceManager workspaceManager,
            IProjectionPaintingGates gates = null,
            int maxSamplesPerBatch = DefaultMaxSamplesPerBatch,
            bool ownsBackend = true)
        {
            _backend = backend ?? throw new ArgumentNullException(nameof(backend));
            _workspaces = workspaceManager ?? throw new ArgumentNullException(nameof(workspaceManager));
            _gates = gates ?? DefaultProjectionPaintingGates.Instance;
            if (maxSamplesPerBatch <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(maxSamplesPerBatch));
            }

            MaxSamplesPerBatch = maxSamplesPerBatch;
            _ownsBackend = ownsBackend;
        }

        /// <summary>Maximum samples accepted in one upload batch.</summary>
        public int MaxSamplesPerBatch { get; }

        /// <summary>Current strict lifecycle state.</summary>
        public ProjectionPainterState State => _disposed ? ProjectionPainterState.Disposed : _state;

        /// <summary>Samples buffered but not yet uploaded.</summary>
        public int PendingSampleCount => _pending.Count;

        /// <summary>
        /// True only when a stroke may start right now: painter idle, workspace
        /// Ready for the active material, material visible and pose stable.
        /// </summary>
        public bool CanPaint =>
            !_disposed &&
            _state == ProjectionPainterState.Idle &&
            IsWorkspaceReady(out int activeIndex) &&
            _gates.IsActiveMaterialVisible(activeIndex) &&
            _gates.IsPoseStable();

        public void BeginStroke(BrushSettingsRecord settings)
        {
            ThrowIfDisposed();
            EnsureState(ProjectionPainterState.Idle, nameof(BeginStroke));
            if (settings == null)
            {
                throw new ArgumentNullException(nameof(settings));
            }

            if (!IsWorkspaceReady(out int materialIndex))
            {
                throw new ProjectionPaintGateException(
                    $"Cannot begin a stroke: workspace is {_workspaces.State} and active material is " +
                    $"{_workspaces.ActiveMaterialIndex}. Painting requires an active material with a Ready workspace.");
            }

            if (!_gates.IsActiveMaterialVisible(materialIndex))
            {
                throw new ProjectionPaintGateException($"Cannot begin a stroke: material {materialIndex} is hidden.");
            }

            if (!_gates.IsPoseStable())
            {
                throw new ProjectionPaintGateException("Cannot begin a stroke: pose is not stable.");
            }

            MaterialWorkspaceRecord record;
            try
            {
                record = _workspaces.GetRecord(materialIndex);
            }
            catch (KeyNotFoundException)
            {
                throw new ProjectionPaintGateException(
                    $"Cannot begin a stroke: material {materialIndex} has no painting workspace.");
            }

            _strokeDescriptor = new ProjectionStrokeDescriptor(
                materialIndex,
                record.canvasWidth,
                record.canvasHeight,
                CloneSettings(settings));
            _pending.Clear();
            _eraserOverride = false;
            _invertOverride = false;
            _hasSpacingAnchor = false;
            _stampAccepted = false;
            _strokeGeneration++;
            _state = ProjectionPainterState.Recording;
            try
            {
                _backend.BeginStroke(_strokeDescriptor);
            }
            catch
            {
                _pending.Clear();
                _state = ProjectionPainterState.Idle;
                try { _backend.CancelStroke(); } catch { }
                throw;
            }
        }

        public void AddSamples(ReadOnlySpan<BrushSample> samples)
        {
            ThrowIfDisposed();
            EnsureState(ProjectionPainterState.Recording, nameof(AddSamples));
            if (samples.Length == 0)
            {
                return;
            }

            EnsureStrokeGatesStillHold();

            float gamma = Mathf.Clamp(FiniteOr(_strokeDescriptor.Settings.pressureGamma, 1f), 0.01f, MaxPressureGamma);
            try
            {
                for (int i = 0; i < samples.Length; i++)
                {
                    BrushSample source = samples[i];
                    if (!_hasSpacingAnchor)
                    {
                        AddProcessed(source, gamma);
                        _spacingAnchor = source;
                        _hasSpacingAnchor = true;
                        continue;
                    }

                    float spacingPixels = Mathf.Max(1f,
                        _strokeDescriptor.Settings.sizePixels * Mathf.Max(0.01f, _strokeDescriptor.Settings.spacing));
                    Vector2 delta = source.ScreenPosition - _spacingAnchor.ScreenPosition;
                    float distance = delta.magnitude;
                    while (distance >= spacingPixels)
                    {
                        float amount = spacingPixels / distance;
                        var interpolated = new BrushSample(
                            Vector2.Lerp(_spacingAnchor.ScreenPosition, source.ScreenPosition, amount),
                            Mathf.Lerp(_spacingAnchor.Pressure, source.Pressure, amount),
                            _spacingAnchor.TimeSeconds
                                + (source.TimeSeconds - _spacingAnchor.TimeSeconds) * amount);
                        AddProcessed(interpolated, gamma);
                        _spacingAnchor = interpolated;
                        delta = source.ScreenPosition - _spacingAnchor.ScreenPosition;
                        distance = delta.magnitude;
                    }
                }

                UploadOverflowBatches();
            }
            catch
            {
                CancelAndReset(_strokeGeneration);
                throw;
            }
        }

        /// <summary>
        /// Uploads the samples accumulated since the last flush as one batch.
        /// Call once per input frame after AddSamples; EndStrokeAsync flushes
        /// whatever remains. Cancellation abandons the whole stroke.
        /// </summary>
        public Task FlushPendingAsync(CancellationToken cancellationToken)
        {
            ThrowIfDisposed();
            EnsureState(ProjectionPainterState.Recording, nameof(FlushPendingAsync));
            try
            {
                return FlushPendingCoreAsync(cancellationToken);
            }
            catch (OperationCanceledException)
            {
                CancelAndReset(_strokeGeneration);
                throw;
            }
            catch
            {
                CancelAndReset(_strokeGeneration);
                throw;
            }
        }

        public async Task EndStrokeAsync(CancellationToken cancellationToken)
        {
            ThrowIfDisposed();
            EnsureState(ProjectionPainterState.Recording, nameof(EndStrokeAsync));
            int generation = _strokeGeneration;
            _state = ProjectionPainterState.Flushing;
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                await FlushPendingCoreAsync(cancellationToken);
                ThrowIfDisposed();
                if (generation != _strokeGeneration)
                {
                    // CancelStroke ran while flushing; it already reset the state.
                    return;
                }

                cancellationToken.ThrowIfCancellationRequested();
                _backend.EndStroke();
                _state = ProjectionPainterState.Idle;
            }
            catch (OperationCanceledException)
            {
                CancelAndReset(generation);
                throw;
            }
            catch
            {
                CancelAndReset(generation);
                throw;
            }
        }

        public void CancelStroke()
        {
            ThrowIfDisposed();
            if (_state == ProjectionPainterState.Idle)
            {
                return;
            }

            _pending.Clear();
            _strokeGeneration++;
            _state = ProjectionPainterState.Idle;
            _backend.CancelStroke();
        }

        /// <summary>
        /// Runtime pen-tail eraser override. When enabled, subsequent samples are
        /// flagged as erase regardless of the configured tool. Resets on
        /// BeginStroke; toggle again after BeginStroke to apply mid-stroke.
        /// </summary>
        public void SetPenTailEraserOverride(bool enabled)
        {
            ThrowIfDisposed();
            _eraserOverride = enabled;
        }

        /// <summary>
        /// Runtime side-button invert override. When enabled, subsequent samples
        /// swap Raise and Lower (unless the eraser override is also active).
        /// Resets on BeginStroke; toggle again after BeginStroke to apply
        /// mid-stroke.
        /// </summary>
        public void SetSideButtonInvertOverride(bool enabled)
        {
            ThrowIfDisposed();
            _invertOverride = enabled;
        }

        /// <summary>
        /// Applies the pressure gamma curve and returns independent size and
        /// strength multipliers. A disabled channel maps to 1.
        /// </summary>
        public static ProjectionPressureMapping MapPressure(
            float pressure,
            float gamma,
            bool affectsSize,
            bool affectsStrength)
        {
            float clampedPressure = Mathf.Clamp01(FiniteOr(pressure, 1f));
            float mapped = Mathf.Pow(clampedPressure, Mathf.Clamp(FiniteOr(gamma, 1f), 0.01f, MaxPressureGamma));
            return new ProjectionPressureMapping(
                affectsSize ? mapped : 1f,
                affectsStrength ? mapped : 1f);
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            if (_state != ProjectionPainterState.Idle)
            {
                try
                {
                    _backend.CancelStroke();
                }
                catch
                {
                    // Best effort: dispose must still release resources.
                }
            }

            _pending.Clear();
            _strokeGeneration++;
            _state = ProjectionPainterState.Disposed;
            if (_ownsBackend)
            {
                _backend.Dispose();
            }
        }

        private Task FlushPendingCoreAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (_pending.Count == 0)
            {
                return Task.CompletedTask;
            }

            ProjectionBrushSample[] samples = _pending.ToArray();
            _pending.Clear();
            cancellationToken.ThrowIfCancellationRequested();
            _backend.UploadBatch(new ProjectionStrokeBatch(
                _strokeDescriptor.MaterialIndex,
                samples,
                _strokeDescriptor.Settings.mirrorLocalX));
            return Task.CompletedTask;
        }

        private void UploadOverflowBatches()
        {
            while (_pending.Count > MaxSamplesPerBatch)
            {
                var chunk = new ProjectionBrushSample[MaxSamplesPerBatch];
                for (int i = 0; i < chunk.Length; i++)
                {
                    chunk[i] = _pending[i];
                }

                _pending.RemoveRange(0, chunk.Length);
                _backend.UploadBatch(new ProjectionStrokeBatch(
                    _strokeDescriptor.MaterialIndex,
                    chunk,
                    _strokeDescriptor.Settings.mirrorLocalX));
            }
        }

        private void AddProcessed(in BrushSample source, float gamma)
        {
            if (_strokeDescriptor.Settings.tool == BrushTool.Stamp)
            {
                if (_stampAccepted) return;
                _stampAccepted = true;
            }
            ProjectionPressureMapping mapping = MapPressure(
                source.Pressure,
                gamma,
                _strokeDescriptor.Settings.pressureAffectsSize,
                _strokeDescriptor.Settings.pressureAffectsStrength);
            _pending.Add(new ProjectionBrushSample(
                source.ScreenPosition,
                source.Pressure,
                source.TimeSeconds,
                mapping.SizeScale,
                mapping.StrengthScale,
                _eraserOverride,
                _invertOverride));
        }

        private void EnsureStrokeGatesStillHold()
        {
            if (_workspaces.State != WorkspaceLoadState.Ready)
            {
                throw new ProjectionPaintGateException(
                    $"Cannot continue the stroke: workspace is {_workspaces.State}; painting is paused.");
            }

            if (_workspaces.ActiveMaterialIndex != _strokeDescriptor.MaterialIndex)
            {
                throw new ProjectionPaintGateException(
                    "Cannot continue the stroke: active material changed while painting.");
            }

            if (!_gates.IsActiveMaterialVisible(_strokeDescriptor.MaterialIndex))
            {
                throw new ProjectionPaintGateException(
                    $"Cannot continue the stroke: material {_strokeDescriptor.MaterialIndex} is hidden.");
            }

            if (!_gates.IsPoseStable())
            {
                throw new ProjectionPaintGateException("Cannot continue the stroke: pose is not stable.");
            }
        }

        private void CancelAndReset(int generation)
        {
            if (generation != _strokeGeneration)
            {
                return;
            }

            _pending.Clear();
            _strokeGeneration++;
            _state = ProjectionPainterState.Idle;
            try
            {
                _backend.CancelStroke();
            }
            catch
            {
                // Best effort: the state machine must still return to Idle.
            }
        }

        private bool IsWorkspaceReady(out int materialIndex)
        {
            materialIndex = _workspaces.ActiveMaterialIndex;
            return materialIndex >= 0 && _workspaces.State == WorkspaceLoadState.Ready;
        }

        private void EnsureState(ProjectionPainterState required, string operation)
        {
            if (_state != required)
            {
                throw new ProjectionPaintStateException(
                    $"{operation} requires {required}, but current state is {_state}.");
            }
        }

        private static BrushSettingsRecord CloneSettings(BrushSettingsRecord source)
        {
            return new BrushSettingsRecord
            {
                tool = source.tool,
                sizePixels = source.sizePixels,
                hardness = source.hardness,
                spacing = source.spacing,
                rotationDegrees = source.rotationDegrees,
                strength = source.strength,
                pressureAffectsSize = source.pressureAffectsSize,
                pressureAffectsStrength = source.pressureAffectsStrength,
                pressureGamma = source.pressureGamma,
                mirrorLocalX = source.mirrorLocalX,
                customTipEntry = source.customTipEntry,
            };
        }

        private static float FiniteOr(float value, float fallback)
            => float.IsNaN(value) || float.IsInfinity(value) ? fallback : value;

        private void ThrowIfDisposed()
        {
            if (_disposed)
            {
                throw new ObjectDisposedException(nameof(ProjectionPainter));
            }
        }
    }
}
