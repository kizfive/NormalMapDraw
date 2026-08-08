using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

namespace NormalMapDraw.Core
{
    public readonly struct PmxLoadRequest
    {
        public PmxLoadRequest(string treeUri, string relativePath, Func<string, CancellationToken, Task<Stream>> openRelativeFile)
        {
            TreeUri = treeUri;
            RelativePath = relativePath;
            OpenRelativeFile = openRelativeFile;
        }

        public string TreeUri { get; }
        public string RelativePath { get; }
        public Func<string, CancellationToken, Task<Stream>> OpenRelativeFile { get; }
    }

    public interface IPmxAssetLoader
    {
        Task<PmxAsset> LoadAsync(PmxLoadRequest request, CancellationToken cancellationToken);
    }

    public interface IPoseSolver
    {
        void Bind(PmxAsset asset);
        void SetLocalRotation(int boneIndex, Quaternion rotation);
        void SetLocalTranslation(int boneIndex, Vector3 translation);
        void SolveDeclaredIk();
        void ResetBone(int boneIndex);
        void ResetAll();
        IReadOnlyList<Matrix4x4> GetSkinningMatrices();
    }

    public interface IMaterialWorkspaceManager
    {
        int ActiveMaterialIndex { get; }
        WorkspaceLoadState State { get; }
        MaterialWorkspaceRecord GetRecord(int materialIndex);
        Task<MaterialWorkspaceRecord> CreateAsync(int materialIndex, int width, int height, CancellationToken cancellationToken);
        Task SwitchAsync(int materialIndex, CancellationToken cancellationToken);
        Task FlushActiveAsync(CancellationToken cancellationToken);
    }

    public readonly struct BrushSample
    {
        public BrushSample(Vector2 screenPosition, float pressure, double timeSeconds)
        {
            ScreenPosition = screenPosition;
            Pressure = Mathf.Clamp01(pressure);
            TimeSeconds = timeSeconds;
        }

        public Vector2 ScreenPosition { get; }
        public float Pressure { get; }
        public double TimeSeconds { get; }
    }

    public interface IProjectionPainter
    {
        bool CanPaint { get; }
        void BeginStroke(BrushSettingsRecord settings);
        void AddSamples(ReadOnlySpan<BrushSample> samples);
        Task EndStrokeAsync(CancellationToken cancellationToken);
        void CancelStroke();
    }

    public interface IHeightLayerCompositor
    {
        RenderTexture CompositeHeight { get; }
        RenderTexture CompositeNormal { get; }
        void MarkDirty(RectInt texelRegion);
        Task RecomposeDirtyAsync(CancellationToken cancellationToken);
        Task RecomposeAllAsync(CancellationToken cancellationToken);
    }

    public interface IHeightLayerEditor
    {
        IReadOnlyList<HeightLayerRecord> GetLayers(int materialIndex);
        HeightLayerRecord Add(int materialIndex, string name);
        void Rename(int materialIndex, string layerId, string name);
        void SetVisible(int materialIndex, string layerId, bool visible);
        void SetOpacity(int materialIndex, string layerId, float opacity);
        void SetHeightScale(int materialIndex, string layerId, float heightScale);
        void SetInverted(int materialIndex, string layerId, bool inverted);
        void Move(int materialIndex, string layerId, int destinationIndex);
        Task<HeightLayerRecord> DuplicateAsync(int materialIndex, string layerId, CancellationToken cancellationToken);
        Task MergeDownAsync(int materialIndex, string layerId, CancellationToken cancellationToken);
        Task DeleteAsync(int materialIndex, string layerId, CancellationToken cancellationToken);
    }

    public interface IProjectRepository
    {
        Task<PaintProjectV1> LoadAsync(Stream projectStream, CancellationToken cancellationToken);
        Task SaveAsync(PaintProjectV1 project, Stream destination, CancellationToken cancellationToken);
        Task SaveRecoveryAsync(PaintProjectV1 project, CancellationToken cancellationToken);
        Task<PaintProjectV1> TryLoadRecoveryAsync(CancellationToken cancellationToken);
    }

    public sealed class MaterialExportRequest
    {
        public MaterialWorkspaceRecord Workspace { get; set; }
        public NormalConvention Convention { get; set; } = NormalConvention.OpenGlPositiveY;
    }

    public sealed class ExportResult
    {
        public IReadOnlyList<string> WrittenFiles { get; set; } = Array.Empty<string>();
        public IReadOnlyList<string> Warnings { get; set; } = Array.Empty<string>();
    }

    public interface IMultiMaterialMapExporter
    {
        Task<ExportResult> ExportAsync(
            PaintProjectV1 project,
            IReadOnlyList<MaterialExportRequest> materials,
            Func<string, CancellationToken, Task<Stream>> createFile,
            CancellationToken cancellationToken);
    }
}
