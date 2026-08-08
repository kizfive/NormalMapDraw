using System;
using System.Collections.Generic;

namespace NormalMapDraw.Core
{
    public static class ProjectSchema
    {
        public const int CurrentVersion = 1;
        public const string FileExtension = ".nmdproj";
        public const int MaxLayersPerMaterial = 8;
        public const int MaxCanvasDimension = 4096;
    }

    [Serializable]
    public sealed class PaintProjectV1
    {
        public int schemaVersion = ProjectSchema.CurrentVersion;
        public string projectId = Guid.NewGuid().ToString("N");
        public string displayName = "Untitled";
        public string sourceTreeUri = string.Empty;
        public string relativePmxPath = string.Empty;
        public string sourcePmxSha256 = string.Empty;
        public int activeMaterialIndex = -1;
        public List<MaterialVisibilityRecord> materialVisibility = new();
        public List<MaterialWorkspaceRecord> materialWorkspaces = new();
        public List<BonePoseRecord> bonePose = new();
        public GlobalPreviewRecord globalPreview = new();
        public long modifiedUtcTicks;
    }

    [Serializable]
    public sealed class MaterialWorkspaceRecord
    {
        public string workspaceId = Guid.NewGuid().ToString("N");
        public int materialIndex;
        public string materialName = string.Empty;
        public string materialNameEnglish = string.Empty;
        public string uvSignature = string.Empty;
        public int surfaceIndexStart;
        public int surfaceIndexCount;
        public int canvasWidth = 2048;
        public int canvasHeight = 2048;
        public int heightStorageBits = 16;
        public string baseNormalEntry = string.Empty;
        public NormalConvention baseNormalConvention = NormalConvention.OpenGlPositiveY;
        public List<HeightLayerRecord> layers = new();
        public BrushSettingsRecord brush = new();
        public MaterialPreviewRecord preview = new();
        public string thumbnailEntry = string.Empty;
        public long lastActivatedUtcTicks;
    }

    [Serializable]
    public sealed class HeightLayerRecord
    {
        public string layerId = Guid.NewGuid().ToString("N");
        public string name = "Layer";
        public string dataEntry = string.Empty;
        public bool visible = true;
        public float opacity = 1f;
        public float heightScale = 1f;
        public bool inverted;
    }

    [Serializable]
    public sealed class BrushSettingsRecord
    {
        public BrushTool tool = BrushTool.Raise;
        public float sizePixels = 64f;
        public float hardness = 0.75f;
        public float spacing = 0.15f;
        public float rotationDegrees;
        public float strength = 0.2f;
        public bool pressureAffectsSize;
        public bool pressureAffectsStrength = true;
        public float pressureGamma = 1f;
        public bool mirrorLocalX;
        public string customTipEntry = string.Empty;
    }

    [Serializable]
    public sealed class MaterialPreviewRecord
    {
        public bool overrideRoughness;
        public float roughness = 0.5f;
        public bool overrideMetallic;
        public float metallic;
        public float normalStrength = 1f;
        public float sphereStrength = 1f;
        public float exposure;
    }

    [Serializable]
    public sealed class GlobalPreviewRecord
    {
        public PreviewMode mode = PreviewMode.PbrFinal;
        public string hdriEntryOrUri = string.Empty;
        public float environmentRotationDegrees;
        public float environmentExposure;
        public float keyLightYawDegrees = 35f;
        public float keyLightPitchDegrees = 45f;
        public float keyLightIntensity = 1f;
    }

    [Serializable]
    public sealed class MaterialVisibilityRecord
    {
        public int materialIndex;
        public bool visible = true;
    }

    [Serializable]
    public sealed class BonePoseRecord
    {
        public int boneIndex;
        public float positionX;
        public float positionY;
        public float positionZ;
        public float rotationX;
        public float rotationY;
        public float rotationZ;
        public float rotationW = 1f;
    }
}
