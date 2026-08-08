namespace NormalMapDraw.Painting.Projection
{
    /// <summary>
    /// Strict lifecycle states of <see cref="ProjectionPainter"/>.
    /// </summary>
    public enum ProjectionPainterState
    {
        /// <summary>No stroke is active; BeginStroke is the only valid entry.</summary>
        Idle = 0,

        /// <summary>A stroke is open and samples are being accumulated.</summary>
        Recording = 1,

        /// <summary>EndStrokeAsync is flushing the remaining samples.</summary>
        Flushing = 2,

        /// <summary>The painter has been disposed and rejects all calls.</summary>
        Disposed = 3,
    }
}
