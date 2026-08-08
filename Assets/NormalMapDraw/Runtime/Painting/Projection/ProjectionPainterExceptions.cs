using System;

namespace NormalMapDraw.Painting.Projection
{
    /// <summary>
    /// Base exception for projection-painting lifecycle violations.
    /// </summary>
    public class ProjectionPaintException : InvalidOperationException
    {
        public ProjectionPaintException(string message)
            : base(message)
        {
        }

        public ProjectionPaintException(string message, Exception innerException)
            : base(message, innerException)
        {
        }
    }

    /// <summary>
    /// Raised when Begin/AddSamples/End/Cancel is invoked in the wrong state.
    /// </summary>
    public sealed class ProjectionPaintStateException : ProjectionPaintException
    {
        public ProjectionPaintStateException(string message)
            : base(message)
        {
        }
    }

    /// <summary>
    /// Raised when a painting gate (workspace ready, material visible, pose stable)
    /// prevents a stroke from starting or continuing.
    /// </summary>
    public sealed class ProjectionPaintGateException : ProjectionPaintException
    {
        public ProjectionPaintGateException(string message)
            : base(message)
        {
        }
    }
}
