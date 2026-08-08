using System;
using NormalMapDraw.Core;
using UnityEngine;

namespace NormalMapDraw.Painting.Projection
{
    /// <summary>
    /// One processed sample handed to the dispatch backend. The painter applies
    /// the pressure gamma mapping on the CPU, producing separate size and
    /// strength multipliers, and snapshots the pen-tail eraser and side-button
    /// invert overrides that were active when the sample was added.
    /// </summary>
    public readonly struct ProjectionBrushSample
    {
        public ProjectionBrushSample(
            Vector2 screenPosition,
            float pressure,
            double timeSeconds,
            float sizeScale,
            float strengthScale,
            bool eraser,
            bool invert)
        {
            ScreenPosition = screenPosition;
            Pressure = pressure;
            TimeSeconds = timeSeconds;
            SizeScale = sizeScale;
            StrengthScale = strengthScale;
            Eraser = eraser;
            Invert = invert;
        }

        public Vector2 ScreenPosition { get; }
        public float Pressure { get; }
        public double TimeSeconds { get; }

        /// <summary>Multiplier applied to the base brush size for this sample.</summary>
        public float SizeScale { get; }

        /// <summary>Multiplier applied to the base brush strength for this sample.</summary>
        public float StrengthScale { get; }

        /// <summary>
        /// When true, this sample must be treated as an erase stroke regardless
        /// of the configured tool (pen-tail eraser override).
        /// </summary>
        public bool Eraser { get; }

        /// <summary>
        /// When true and <see cref="Eraser"/> is false, Raise and Lower are
        /// swapped for this sample (side-button invert override).
        /// </summary>
        public bool Invert { get; }
    }

    /// <summary>
    /// Immutable snapshot of everything a backend needs to configure one
    /// projected stroke. Brush settings are copied at BeginStroke time so later
    /// UI mutations cannot affect an open stroke.
    /// </summary>
    public readonly struct ProjectionStrokeDescriptor
    {
        public ProjectionStrokeDescriptor(
            int materialIndex,
            int canvasWidth,
            int canvasHeight,
            BrushSettingsRecord settings)
        {
            MaterialIndex = materialIndex;
            CanvasWidth = canvasWidth;
            CanvasHeight = canvasHeight;
            Settings = settings ?? throw new ArgumentNullException(nameof(settings));
        }

        public int MaterialIndex { get; }
        public int CanvasWidth { get; }
        public int CanvasHeight { get; }
        public BrushSettingsRecord Settings { get; }
    }

    /// <summary>
    /// One batched upload. The painter never dispatches per point: samples
    /// accumulated for an input frame are uploaded as a single batch, and any
    /// overflow beyond <see cref="ProjectionPainter.MaxSamplesPerBatch"/> is
    /// split into full batches. When <see cref="MirrorLocalX"/> is true the
    /// backend processes the original and its model-space local-X mirror as
    /// two strokes inside the same batch.
    /// </summary>
    public readonly struct ProjectionStrokeBatch
    {
        public ProjectionStrokeBatch(int materialIndex, ProjectionBrushSample[] samples, bool mirrorLocalX)
        {
            if (samples == null)
            {
                throw new ArgumentNullException(nameof(samples));
            }

            if (samples.Length == 0)
            {
                throw new ArgumentException("A projection batch must contain at least one sample.", nameof(samples));
            }

            MaterialIndex = materialIndex;
            Samples = samples;
            MirrorLocalX = mirrorLocalX;
        }

        public int MaterialIndex { get; }
        public ProjectionBrushSample[] Samples { get; }
        public bool MirrorLocalX { get; }
    }

    /// <summary>
    /// Isolation boundary for all GPU work. Implementations own the ComputeBuffer
    /// and shader dispatch and must release their GPU resources in Dispose.
    /// The backend must tolerate CancelStroke after BeginStroke (including before
    /// any UploadBatch), and EndStroke after a stroke that uploaded no samples.
    /// </summary>
    public interface IProjectionDispatchBackend : IDisposable
    {
        /// <summary>Configures a new stroke from an immutable settings snapshot.</summary>
        void BeginStroke(in ProjectionStrokeDescriptor descriptor);

        /// <summary>Uploads one batch of samples and dispatches it once.</summary>
        void UploadBatch(in ProjectionStrokeBatch batch);

        /// <summary>Finalizes the active stroke (e.g. resolves dirty tiles).</summary>
        void EndStroke();

        /// <summary>Abandons the active stroke without finalizing it.</summary>
        void CancelStroke();
    }
}
