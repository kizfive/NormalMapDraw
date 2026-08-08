namespace NormalMapDraw.Painting.Projection
{
    /// <summary>
    /// Read-only gates consulted at stroke start and on every AddSamples call.
    /// The painter itself reads workspace readiness from
    /// <see cref="NormalMapDraw.Core.IMaterialWorkspaceManager"/>; the app wires
    /// the material-visibility and pose-stability checks through this interface.
    /// </summary>
    public interface IProjectionPaintingGates
    {
        /// <summary>Returns false while the active material is hidden.</summary>
        bool IsActiveMaterialVisible(int materialIndex);

        /// <summary>Returns false while the pose is being edited or solved.</summary>
        bool IsPoseStable();
    }

    /// <summary>
    /// Permissive gates used when no external state is wired up; useful for
    /// standalone tests and headless integration.
    /// </summary>
    public sealed class DefaultProjectionPaintingGates : IProjectionPaintingGates
    {
        public static readonly DefaultProjectionPaintingGates Instance = new();

        private DefaultProjectionPaintingGates()
        {
        }

        public bool IsActiveMaterialVisible(int materialIndex) => true;
        public bool IsPoseStable() => true;
    }
}
