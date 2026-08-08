using System;
using System.Collections.Generic;
using NormalMapDraw.Core;

namespace NormalMapDraw.Export.Maps
{
    /// <summary>
    /// Versioned manifest.json written next to the exported maps. Serialized
    /// with JsonUtility, so it uses public fields only.
    /// </summary>
    [Serializable]
    public sealed class MapExportManifest
    {
        public int formatVersion = 1;
        public string application = "NormalMapDraw";
        public long exportedAtUtcTicks;
        public string normalConvention = "OPENGL_POSITIVE_Y";
        public MapExportSourceInfo source = new();
        public List<MapExportManifestMaterial> materials = new();
        public MapExportBlenderNodeSetup blenderNodeSetup = new();

        public static string ConventionToString(NormalConvention convention)
        {
            return convention == NormalConvention.DirectXNegativeY
                ? "DIRECTX_NEGATIVE_Y"
                : "OPENGL_POSITIVE_Y";
        }
    }

    [Serializable]
    public sealed class MapExportSourceInfo
    {
        public string sourceTreeUri = string.Empty;
        public string relativePmxPath = string.Empty;
        public string pmxSha256 = string.Empty;
        public string modelDisplayName = string.Empty;
    }

    [Serializable]
    public sealed class MapExportManifestMaterial
    {
        public int materialIndex;
        public string workspaceId = string.Empty;
        public string materialName = string.Empty;
        public string uvSignature = string.Empty;
        public string normalFile = string.Empty;
        public string heightFile = string.Empty;
        public int width;
        public int height;
        public int edgeDilationPx;
        public bool includesBaseNormal;
        public string normalConvention = "OPENGL_POSITIVE_Y";
    }

    [Serializable]
    public sealed class MapExportBlenderNodeSetup
    {
        public string normalMapNode = "Normal Map (Tangent Space)";
        public string normalColorSpace = "Non-Color";
        public string heightColorSpace = "Non-Color";
        public string heightEncoding = "16-bit grayscale PNG; 0.5 = neutral height";
        public string heightUsage = "Bump Height or Displacement; 0.5 is flat, above is raised, below is recessed";
        public string roughnessHint = "roughness = 1 / max(shininess, 1)^0.37; metallic defaults to 0";
        public string directXNote = "DirectX -Y exports are already green-flipped; Blender's tangent-space Normal Map expects OpenGL, so invert the green channel when using a DIRECTX_NEGATIVE_Y file.";
        public string baseNormalNote = "If includesBaseNormal is true, the normal PNG contains the RNM-composited base normal; the height PNG contains height layers only.";
    }
}
