using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace NormalMapDraw.Painting.Projection.Gpu
{
    public sealed class UvSurfaceMapBaker : IProjectionSurfaceMapProvider, IDisposable
    {
        private readonly Material _material;
        private RenderTexture _position;
        private RenderTexture _normal;
        private RenderTexture _depth;

        public UvSurfaceMapBaker(Shader shader)
        {
            _material = new Material(shader != null ? shader : throw new ArgumentNullException(nameof(shader)));
        }

        public Texture UvLocalPosition => _position;
        public Texture UvLocalNormal => _normal;
        public Texture BrushTip { get; set; }

        public void Bake(Mesh mesh, int width, int height)
        {
            if (mesh == null) throw new ArgumentNullException(nameof(mesh));
            Allocate(width, height);
            using var command = new CommandBuffer { name = "NormalMapDraw UV Surface Bake" };
            command.SetRenderTarget(
                new[] { new RenderTargetIdentifier(_position), new RenderTargetIdentifier(_normal) },
                new RenderTargetIdentifier(_depth));
            command.ClearRenderTarget(true, true, Color.clear);
            command.DrawMesh(mesh, Matrix4x4.identity, _material, 0, 0);
            Graphics.ExecuteCommandBuffer(command);
        }

        public void Dispose()
        {
            Release(ref _position); Release(ref _normal); Release(ref _depth);
            UnityEngine.Object.Destroy(_material);
        }

        private void Allocate(int width, int height)
        {
            if (_position != null && _position.width == width && _position.height == height) return;
            Release(ref _position); Release(ref _normal); Release(ref _depth);
            _position = Create(width, height, 0, RenderTextureFormat.ARGBHalf, "NMD UV Position");
            _normal = Create(width, height, 0, RenderTextureFormat.ARGBHalf, "NMD UV Normal");
            _depth = Create(width, height, 24, RenderTextureFormat.Depth, "NMD UV Depth");
        }

        private static RenderTexture Create(int width, int height, int depth, RenderTextureFormat format, string name)
        {
            var texture = new RenderTexture(width, height, depth, format, RenderTextureReadWrite.Linear)
            {
                name = name,
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Repeat,
                useMipMap = false,
            };
            if (!texture.Create()) throw new InvalidOperationException($"Could not create {name}.");
            return texture;
        }

        private static void Release(ref RenderTexture texture)
        {
            if (texture == null) return;
            texture.Release(); UnityEngine.Object.Destroy(texture); texture = null;
        }
    }
}
