using System;
using System.Collections.Generic;
using NormalMapDraw.Core;
using UnityEngine;

namespace NormalMapDraw.Painting.Projection.Gpu
{
    public sealed class PmxUvTileIndex : IProjectionTileIndex
    {
        private readonly List<TileBounds> _tiles = new();

        public PmxUvTileIndex(PmxMeshSection section, int canvasWidth, int canvasHeight, int tileSize = 256)
        {
            if (section == null) throw new ArgumentNullException(nameof(section));
            if (tileSize <= 0) throw new ArgumentOutOfRangeException(nameof(tileSize));
            var byKey = new Dictionary<int, TileBounds>();
            int tilesX = Mathf.CeilToInt(canvasWidth / (float)tileSize);
            int tilesY = Mathf.CeilToInt(canvasHeight / (float)tileSize);
            for (int triangle = 0; triangle < section.Indices.Length; triangle += 3)
            {
                int a = section.Indices[triangle]; int b = section.Indices[triangle + 1]; int c = section.Indices[triangle + 2];
                Vector2 uvA = Repeat(section.Uv0[a]); Vector2 uvB = Repeat(section.Uv0[b]); Vector2 uvC = Repeat(section.Uv0[c]);
                int minX = Mathf.Clamp(Mathf.FloorToInt(Mathf.Min(uvA.x, Mathf.Min(uvB.x, uvC.x)) * canvasWidth / tileSize), 0, tilesX - 1);
                int maxX = Mathf.Clamp(Mathf.FloorToInt(Mathf.Max(uvA.x, Mathf.Max(uvB.x, uvC.x)) * canvasWidth / tileSize), 0, tilesX - 1);
                int minY = Mathf.Clamp(Mathf.FloorToInt(Mathf.Min(uvA.y, Mathf.Min(uvB.y, uvC.y)) * canvasHeight / tileSize), 0, tilesY - 1);
                int maxY = Mathf.Clamp(Mathf.FloorToInt(Mathf.Max(uvA.y, Mathf.Max(uvB.y, uvC.y)) * canvasHeight / tileSize), 0, tilesY - 1);
                Bounds triangleBounds = new Bounds(section.Positions[a], Vector3.zero);
                triangleBounds.Encapsulate(section.Positions[b]); triangleBounds.Encapsulate(section.Positions[c]);
                for (int y = minY; y <= maxY; y++)
                for (int x = minX; x <= maxX; x++)
                {
                    int key = y * tilesX + x;
                    if (!byKey.TryGetValue(key, out TileBounds tile))
                    {
                        tile = new TileBounds
                        {
                            Region = new RectInt(x * tileSize, y * tileSize,
                                Mathf.Min(tileSize, canvasWidth - x * tileSize),
                                Mathf.Min(tileSize, canvasHeight - y * tileSize)),
                            LocalBounds = triangleBounds,
                        };
                        byKey.Add(key, tile);
                    }
                    else
                    {
                        Bounds combined = tile.LocalBounds; combined.Encapsulate(triangleBounds); tile.LocalBounds = combined;
                    }
                }
            }
            _tiles.AddRange(byKey.Values);
        }

        public void QueryIntersectingTiles(in ProjectionSurfaceHit hit, ICollection<RectInt> destination)
        {
            float radiusSquared = hit.LocalRadius * hit.LocalRadius;
            foreach (TileBounds tile in _tiles)
            {
                if ((tile.LocalBounds.ClosestPoint(hit.LocalPosition) - hit.LocalPosition).sqrMagnitude <= radiusSquared)
                    destination.Add(tile.Region);
            }
        }

        private static Vector2 Repeat(Vector2 uv) => new(RepeatCoordinate(uv.x), RepeatCoordinate(uv.y));
        private static float RepeatCoordinate(float value)
            => value >= 0f && value <= 1f ? value : Mathf.Repeat(value, 1f);

        private sealed class TileBounds
        {
            public RectInt Region;
            public Bounds LocalBounds;
        }
    }
}
