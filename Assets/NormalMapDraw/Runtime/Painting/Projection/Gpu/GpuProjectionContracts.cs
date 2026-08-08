using System.Collections.Generic;
using UnityEngine;

namespace NormalMapDraw.Painting.Projection.Gpu
{
    public readonly struct ProjectionSurfaceHit
    {
        public ProjectionSurfaceHit(Vector3 localPosition, Vector3 localNormal, float localRadius, bool frontFacing)
        {
            LocalPosition = localPosition;
            LocalNormal = localNormal;
            LocalRadius = localRadius;
            FrontFacing = frontFacing;
        }
        public Vector3 LocalPosition { get; }
        public Vector3 LocalNormal { get; }
        public float LocalRadius { get; }
        public bool FrontFacing { get; }
        public ProjectionSurfaceHit MirroredLocalX()
            => new(new Vector3(-LocalPosition.x, LocalPosition.y, LocalPosition.z),
                new Vector3(-LocalNormal.x, LocalNormal.y, LocalNormal.z), LocalRadius, FrontFacing);
    }

    public interface IProjectionHitResolver
    {
        bool TryResolve(
            in ProjectionBrushSample sample,
            in ProjectionStrokeDescriptor stroke,
            out ProjectionSurfaceHit hit);
    }

    public interface IProjectionTileIndex
    {
        void QueryIntersectingTiles(in ProjectionSurfaceHit hit, ICollection<RectInt> destination);
    }

    public sealed class GpuProjectionResources
    {
        public RenderTexture TargetHeight;
        public RenderTexture BlurSnapshot;
        public Texture UvLocalPosition;
        public Texture UvLocalNormal;
        public Texture BrushTip;
    }

    public interface IGpuProjectionResourceProvider
    {
        GpuProjectionResources BeginStroke(in ProjectionStrokeDescriptor descriptor);
        void CommitStroke(IReadOnlyList<RectInt> dirtyRegions);
        void CancelStroke();
    }
}
