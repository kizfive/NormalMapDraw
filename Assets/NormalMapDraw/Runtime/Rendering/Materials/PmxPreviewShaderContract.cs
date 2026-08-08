using NormalMapDraw.Core;
using UnityEngine;

namespace NormalMapDraw.Rendering.Materials
{
    /// <summary>
    /// Property and keyword contract for the URP PMX preview shader.
    /// The preview shader does not exist yet; every binding made by
    /// <see cref="PmxPreviewMaterialApplier"/> is expressed through these IDs so the
    /// future shader and this runtime layer can evolve independently.
    /// </summary>
    public static class PmxPreviewShaderContract
    {
        // Texture properties.
        public static readonly int BaseMapId = Shader.PropertyToID("_BaseMap");
        public static readonly int BumpMapId = Shader.PropertyToID("_BumpMap");
        public static readonly int HeightMapId = Shader.PropertyToID("_HeightMap");
        public static readonly int SphereMapId = Shader.PropertyToID("_SphereMap");
        public static readonly int ToonMapId = Shader.PropertyToID("_ToonMap");

        // Color properties.
        public static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        public static readonly int SpecColorId = Shader.PropertyToID("_SpecColor");
        public static readonly int AmbientColorId = Shader.PropertyToID("_AmbientColor");

        // Scalar properties.
        public static readonly int ShininessId = Shader.PropertyToID("_Shininess");
        public static readonly int RoughnessId = Shader.PropertyToID("_Roughness");
        public static readonly int MetallicId = Shader.PropertyToID("_Metallic");
        public static readonly int BumpScaleId = Shader.PropertyToID("_BumpScale");
        public static readonly int NormalStrengthId = Shader.PropertyToID("_NormalStrength");
        public static readonly int SphereStrengthId = Shader.PropertyToID("_SphereStrength");
        public static readonly int ExposureId = Shader.PropertyToID("_Exposure");
        public static readonly int SurfaceId = Shader.PropertyToID("_Surface");
        public static readonly int CullId = Shader.PropertyToID("_Cull");
        public static readonly int SrcBlendId = Shader.PropertyToID("_SrcBlend");
        public static readonly int DstBlendId = Shader.PropertyToID("_DstBlend");
        public static readonly int ZWriteId = Shader.PropertyToID("_ZWrite");
        public static readonly int AlphaClipId = Shader.PropertyToID("_AlphaClip");
        public static readonly int PreviewModeId = Shader.PropertyToID("_PreviewMode");
        public static readonly int SphereModeId = Shader.PropertyToID("_SphereMode");

        // Surface keywords.
        public const string SurfaceTransparentKeyword = "_SURFACE_TYPE_TRANSPARENT";
        public const string DoubleSidedKeyword = "_NMD_DOUBLE_SIDED";

        // Sphere/SPH/SPA/SubTex keywords. Disabled mode uses no keyword.
        public const string SphereMultiplyKeyword = "_NMD_SPHERE_MULTIPLY";
        public const string SphereAddKeyword = "_NMD_SPHERE_ADD";
        public const string SphereSubTexKeyword = "_NMD_SPHERE_SUBTEX";

        // Preview mode keywords. PbrFinal uses no keyword and acts as the default pass.
        public const string PreviewUnlitKeyword = "_NMD_PREVIEW_MODE_UNLIT";
        public const string PreviewClayKeyword = "_NMD_PREVIEW_MODE_CLAY";
        public const string PreviewNormalRgbKeyword = "_NMD_PREVIEW_MODE_NORMAL_RGB";
        public const string PreviewHeightKeyword = "_NMD_PREVIEW_MODE_HEIGHT";
        public const string PreviewUvWireframeKeyword = "_NMD_PREVIEW_MODE_UV_WIREFRAME";

        /// <summary>
        /// Returns the keyword that selects <paramref name="mode"/>, or an empty string for
        /// <see cref="PreviewMode.PbrFinal"/> which is the default state.
        /// </summary>
        public static string GetPreviewModeKeyword(PreviewMode mode)
        {
            return mode switch
            {
                PreviewMode.UnlitMaterial => PreviewUnlitKeyword,
                PreviewMode.LitClay => PreviewClayKeyword,
                PreviewMode.NormalRgb => PreviewNormalRgbKeyword,
                PreviewMode.HeightGrayscale => PreviewHeightKeyword,
                PreviewMode.UvWireframe => PreviewUvWireframeKeyword,
                _ => string.Empty,
            };
        }

        /// <summary>
        /// Returns the keyword that selects <paramref name="mode"/>, or an empty string for
        /// <see cref="SphereTextureMode.Disabled"/> which is the default state.
        /// </summary>
        public static string GetSphereModeKeyword(SphereTextureMode mode)
        {
            return mode switch
            {
                SphereTextureMode.Multiply => SphereMultiplyKeyword,
                SphereTextureMode.Add => SphereAddKeyword,
                SphereTextureMode.SubTexture => SphereSubTexKeyword,
                _ => string.Empty,
            };
        }
    }
}
