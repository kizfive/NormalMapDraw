using System;
using System.Collections.Generic;
using NormalMapDraw.Core;
using NormalMapDraw.Painting.Projection;
using NormalMapDraw.Painting.Projection.Gpu;
using NormalMapDraw.Painting.Input;
using NormalMapDraw.Rendering.Materials;
using NormalMapDraw.Rendering.Meshes;
using UnityEngine;

namespace NormalMapDraw.Composition
{
    /// <summary>Creates the visible PMX material sections and resolves front-face screen hits.</summary>
    public sealed class PmxSceneView : MonoBehaviour, IProjectionHitResolver
    {
        private readonly Dictionary<Collider, int> _materialByCollider = new();
        private readonly Dictionary<int, Mesh> _meshByMaterial = new();
        private readonly Dictionary<int, Material> _materialInstances = new();
        private readonly Dictionary<int, Renderer> _renderers = new();
        private readonly Dictionary<int, Collider> _colliders = new();
        private readonly List<UnityEngine.Object> _owned = new();
        private Camera _camera;

        public void Build(PmxAsset asset, Shader previewShader)
        {
            if (asset == null) throw new ArgumentNullException(nameof(asset));
            Clear();
            _camera = Camera.main ?? throw new InvalidOperationException("A main camera is required.");
            Shader shader = previewShader != null
                ? previewShader
                : throw new InvalidOperationException("NormalMapDraw/PmxPreview shader was not included in the build.");
            var applier = new PmxPreviewMaterialApplier();
            Bounds bounds = default;
            bool hasBounds = false;
            foreach (PmxMeshSection section in asset.MeshSections)
            {
                Mesh mesh = PmxRuntimeMeshFactory.Create(section);
                _owned.Add(mesh);
                _meshByMaterial[section.MaterialIndex] = mesh;
                var child = new GameObject($"Material {section.MaterialIndex}");
                child.transform.SetParent(transform, false);
                _owned.Add(child);
                child.AddComponent<MeshFilter>().sharedMesh = mesh;
                var renderer = child.AddComponent<MeshRenderer>();
                _renderers[section.MaterialIndex] = renderer;
                var material = new Material(shader) { name = $"PMX Material {section.MaterialIndex}" };
                _owned.Add(material);
                _materialInstances[section.MaterialIndex] = material;
                PmxMaterialData data = FindMaterial(asset, section.MaterialIndex);
                applier.Apply(material, data, new MaterialPreviewRecord(), new PmxMaterialTextures(), PreviewMode.PbrFinal);
                renderer.sharedMaterial = material;
                var collider = child.AddComponent<MeshCollider>();
                collider.sharedMesh = mesh;
                _materialByCollider.Add(collider, section.MaterialIndex);
                _colliders[section.MaterialIndex] = collider;
                Bounds worldBounds = renderer.bounds;
                if (!hasBounds) { bounds = worldBounds; hasBounds = true; }
                else bounds.Encapsulate(worldBounds);
            }
            if (hasBounds) Frame(bounds);
        }

        public Mesh GetMesh(int materialIndex)
            => _meshByMaterial.TryGetValue(materialIndex, out Mesh mesh)
                ? mesh
                : throw new KeyNotFoundException($"Rendered material {materialIndex} was not found.");

        public void SetPaintMaps(int materialIndex, Texture normal, Texture height)
        {
            if (!_materialInstances.TryGetValue(materialIndex, out Material material)) return;
            material.SetTexture(PmxPreviewShaderContract.BumpMapId, normal);
            material.SetTexture(PmxPreviewShaderContract.HeightMapId, height);
        }

        public void SetMaterialVisible(int materialIndex, bool visible)
        {
            if (_renderers.TryGetValue(materialIndex, out Renderer renderer)) renderer.enabled = visible;
            if (_colliders.TryGetValue(materialIndex, out Collider collider)) collider.enabled = visible;
        }

        public void ApplyViewGesture(ViewGesture gesture)
        {
            if (gesture.RotateDelta.sqrMagnitude > 0f)
            {
                transform.Rotate(Vector3.up, -gesture.RotateDelta.x * 0.15f, Space.World);
                transform.Rotate(_camera != null ? _camera.transform.right : Vector3.right,
                    gesture.RotateDelta.y * 0.15f, Space.World);
            }
            if (_camera != null)
            {
                float scale = Mathf.Max(0.0001f, Vector3.Distance(_camera.transform.position, transform.position) / 1000f);
                _camera.transform.position -= (_camera.transform.right * gesture.PanDelta.x
                    + _camera.transform.up * gesture.PanDelta.y) * scale;
                _camera.transform.position += _camera.transform.forward * gesture.ZoomDelta * scale;
            }
        }

        public bool TryResolve(
            in ProjectionBrushSample sample,
            in ProjectionStrokeDescriptor stroke,
            out ProjectionSurfaceHit hit)
        {
            hit = default;
            if (_camera == null) return false;
            Ray ray = _camera.ScreenPointToRay(sample.ScreenPosition);
            if (!Physics.Raycast(ray, out RaycastHit rayHit, _camera.farClipPlane, ~0, QueryTriggerInteraction.Ignore)
                || !_materialByCollider.TryGetValue(rayHit.collider, out int materialIndex)
                || materialIndex != stroke.MaterialIndex)
                return false;
            bool front = Vector3.Dot(rayHit.normal, -ray.direction) > 0f;
            Transform owner = rayHit.collider.transform;
            Vector3 localPosition = owner.InverseTransformPoint(rayHit.point);
            Vector3 localNormal = owner.InverseTransformDirection(rayHit.normal).normalized;
            float depth = Vector3.Dot(rayHit.point - _camera.transform.position, _camera.transform.forward);
            float worldPerPixel = _camera.orthographic
                ? _camera.orthographicSize * 2f / Mathf.Max(1, Screen.height)
                : 2f * Mathf.Max(depth, 0.01f) * Mathf.Tan(_camera.fieldOfView * 0.5f * Mathf.Deg2Rad)
                    / Mathf.Max(1, Screen.height);
            float localRadius = worldPerPixel * stroke.Settings.sizePixels * 0.5f
                / Mathf.Max(owner.lossyScale.x, 1e-5f);
            hit = new ProjectionSurfaceHit(localPosition, localNormal, localRadius, front);
            return true;
        }

        public void Clear()
        {
            _materialByCollider.Clear();
            _meshByMaterial.Clear();
            _materialInstances.Clear();
            _renderers.Clear();
            _colliders.Clear();
            for (int index = _owned.Count - 1; index >= 0; index--)
            {
                if (_owned[index] != null) Destroy(_owned[index]);
            }
            _owned.Clear();
        }

        private void Frame(Bounds bounds)
        {
            float radius = Mathf.Max(bounds.extents.magnitude, 0.5f);
            _camera.transform.position = bounds.center + new Vector3(0f, radius * 0.2f, -radius * 2.5f);
            _camera.transform.LookAt(bounds.center);
            _camera.nearClipPlane = Mathf.Max(0.01f, radius * 0.01f);
            _camera.farClipPlane = radius * 10f;
        }

        private static PmxMaterialData FindMaterial(PmxAsset asset, int index)
        {
            foreach (PmxMaterialData material in asset.Materials) if (material.Index == index) return material;
            throw new InvalidOperationException($"PMX material {index} was not found.");
        }

        private void OnDestroy() => Clear();
    }
}
