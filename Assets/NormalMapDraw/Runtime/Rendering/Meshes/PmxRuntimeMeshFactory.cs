using System;
using NormalMapDraw.Core;
using UnityEngine;
using UnityEngine.Rendering;

namespace NormalMapDraw.Rendering.Meshes
{
    /// <summary>
    /// Builds runtime material-section meshes. Unity's tangent recalculation
    /// uses the MikkTSpace-compatible path required by the URP/Blender handoff.
    /// </summary>
    public static class PmxRuntimeMeshFactory
    {
        public static Mesh Create(PmxMeshSection section, bool markDynamic = true)
        {
            if (section == null) throw new ArgumentNullException(nameof(section));
            int vertexCount = section.Positions?.Length ?? 0;
            if (vertexCount == 0) throw new ArgumentException("PMX mesh section has no vertices.", nameof(section));
            if (section.Normals == null || section.Normals.Length != vertexCount)
            {
                throw new ArgumentException("PMX mesh positions and normals must have equal lengths.", nameof(section));
            }
            if (section.Uv0 == null || section.Uv0.Length != vertexCount)
            {
                throw new ArgumentException("PMX mesh section has no complete UV0 set; it cannot be painted.", nameof(section));
            }
            if (section.Indices == null || section.Indices.Length == 0 || section.Indices.Length % 3 != 0)
            {
                throw new ArgumentException("PMX mesh section must contain triangle indices.", nameof(section));
            }

            var mesh = new Mesh
            {
                name = $"PMX Material {section.MaterialIndex}",
                indexFormat = vertexCount > ushort.MaxValue ? IndexFormat.UInt32 : IndexFormat.UInt16,
            };
            if (markDynamic) mesh.MarkDynamic();
            try
            {
                mesh.vertices = section.Positions;
                mesh.normals = section.Normals;
                mesh.uv = section.Uv0;
                if (section.Uv1 != null && section.Uv1.Length == vertexCount)
                {
                    var subTextureUv = new Vector2[vertexCount];
                    for (int index = 0; index < vertexCount; index++) subTextureUv[index] = section.Uv1[index];
                    mesh.uv2 = subTextureUv;
                }
                mesh.SetIndices(section.Indices, MeshTopology.Triangles, 0, calculateBounds: true);
                mesh.RecalculateTangents();
                return mesh;
            }
            catch
            {
                UnityEngine.Object.Destroy(mesh);
                throw;
            }
        }

        public static void UpdateDeformedVertices(Mesh mesh, Vector3[] positions, Vector3[] normals)
        {
            if (mesh == null) throw new ArgumentNullException(nameof(mesh));
            if (positions == null || normals == null || positions.Length != mesh.vertexCount || normals.Length != mesh.vertexCount)
            {
                throw new ArgumentException("Deformed position and normal arrays must match the mesh vertex count.");
            }

            mesh.vertices = positions;
            mesh.normals = normals;
            mesh.RecalculateBounds();
            mesh.RecalculateTangents();
        }
    }
}
