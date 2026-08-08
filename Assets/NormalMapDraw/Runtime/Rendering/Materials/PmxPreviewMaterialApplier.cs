using System;
using NormalMapDraw.Core;
using UnityEngine;
using UnityEngine.Rendering;

namespace NormalMapDraw.Rendering.Materials
{
    /// <summary>
    /// Applies <see cref="PmxMaterialData"/> and <see cref="MaterialPreviewRecord"/> to a
    /// runtime Unity Material using the <see cref="PmxPreviewShaderContract"/> bindings.
    /// Must be called on the main thread; Material is not thread-safe.
    /// </summary>
    public sealed class PmxPreviewMaterialApplier
    {
        private const float TransparentAlphaThreshold = 0.999f;

        /// <summary>
        /// Fully configures a preview material from the PMX material, its preview record
        /// and the resolved texture set.
        /// </summary>
        public void Apply(
            Material material,
            PmxMaterialData pmxMaterial,
            MaterialPreviewRecord preview,
            PmxMaterialTextures textures,
            PreviewMode previewMode)
        {
            if (material == null)
            {
                throw new ArgumentNullException(nameof(material));
            }

            if (pmxMaterial == null)
            {
                throw new ArgumentNullException(nameof(pmxMaterial));
            }

            ApplyPmxMaterial(material, pmxMaterial, textures);
            ApplyPreviewRecord(material, preview);
            ApplyPreviewMode(material, previewMode);
        }

        /// <summary>
        /// Applies PMX-derived surface data: colors, shininess-derived roughness, metallic
        /// base, transparency, double-sidedness, sphere mode and texture bindings.
        /// </summary>
        public void ApplyPmxMaterial(
            Material material,
            PmxMaterialData data,
            PmxMaterialTextures textures)
        {
            if (material == null)
            {
                throw new ArgumentNullException(nameof(material));
            }

            if (data == null)
            {
                throw new ArgumentNullException(nameof(data));
            }

            material.SetColor(PmxPreviewShaderContract.BaseColorId, data.Diffuse);
            material.SetColor(PmxPreviewShaderContract.SpecColorId, data.Specular);
            material.SetColor(PmxPreviewShaderContract.AmbientColorId, data.Ambient);
            material.SetFloat(PmxPreviewShaderContract.ShininessId, data.Shininess);
            material.SetFloat(
                PmxPreviewShaderContract.RoughnessId,
                MaterialMath.RoughnessFromPmxShininess(data.Shininess));
            material.SetFloat(PmxPreviewShaderContract.MetallicId, 0f);

            ApplyTransparency(material, data.Diffuse.a);
            ApplyDoubleSided(material, data.DoubleSided);
            ApplySphereMode(material, data.SphereMode);
            ApplyTextures(material, textures);
        }

        /// <summary>
        /// Applies the user overrides from <paramref name="record"/>: preview mode, roughness,
        /// metallic, normal strength, sphere strength and exposure. Roughness and metallic
        /// fall back to values written by <see cref="ApplyPmxMaterial"/> when overrides are off.
        /// </summary>
        public void ApplyPreviewRecord(Material material, MaterialPreviewRecord record)
        {
            if (material == null)
            {
                throw new ArgumentNullException(nameof(material));
            }

            if (record == null)
            {
                record = new MaterialPreviewRecord();
            }

            if (record.overrideRoughness)
            {
                material.SetFloat(
                    PmxPreviewShaderContract.RoughnessId,
                    Mathf.Clamp01(FiniteOr(record.roughness, 0.5f)));
            }

            if (record.overrideMetallic)
            {
                material.SetFloat(
                    PmxPreviewShaderContract.MetallicId,
                    Mathf.Clamp01(FiniteOr(record.metallic, 0f)));
            }

            float normalStrength = Mathf.Max(0f, FiniteOr(record.normalStrength, 1f));
            material.SetFloat(PmxPreviewShaderContract.BumpScaleId, normalStrength);
            material.SetFloat(PmxPreviewShaderContract.NormalStrengthId, normalStrength);
            material.SetFloat(
                PmxPreviewShaderContract.SphereStrengthId,
                Mathf.Max(0f, FiniteOr(record.sphereStrength, 1f)));
            material.SetFloat(PmxPreviewShaderContract.ExposureId, FiniteOr(record.exposure, 0f));
        }

        /// <summary>
        /// Selects one of the six preview modes. <see cref="PreviewMode.PbrFinal"/> disables
        /// every preview keyword and leaves <c>_PreviewMode</c> at its PBR default value.
        /// </summary>
        public static void ApplyPreviewMode(Material material, PreviewMode mode)
        {
            if (material == null)
            {
                throw new ArgumentNullException(nameof(material));
            }

            material.SetFloat(PmxPreviewShaderContract.PreviewModeId, (float)mode);
            SetKeyword(
                material,
                PmxPreviewShaderContract.PreviewUnlitKeyword,
                mode == PreviewMode.UnlitMaterial);
            SetKeyword(
                material,
                PmxPreviewShaderContract.PreviewClayKeyword,
                mode == PreviewMode.LitClay);
            SetKeyword(
                material,
                PmxPreviewShaderContract.PreviewNormalRgbKeyword,
                mode == PreviewMode.NormalRgb);
            SetKeyword(
                material,
                PmxPreviewShaderContract.PreviewHeightKeyword,
                mode == PreviewMode.HeightGrayscale);
            SetKeyword(
                material,
                PmxPreviewShaderContract.PreviewUvWireframeKeyword,
                mode == PreviewMode.UvWireframe);
        }

        /// <summary>
        /// Selects the SPH multiply, SPA add, SubTex or disabled sphere mode. The
        /// <c>_SphereMode</c> values 0/1/2 match the NmdApplySphereTexture helper semantics.
        /// </summary>
        public static void ApplySphereMode(Material material, SphereTextureMode mode)
        {
            if (material == null)
            {
                throw new ArgumentNullException(nameof(material));
            }

            material.SetFloat(PmxPreviewShaderContract.SphereModeId, (float)mode);
            SetKeyword(
                material,
                PmxPreviewShaderContract.SphereMultiplyKeyword,
                mode == SphereTextureMode.Multiply);
            SetKeyword(
                material,
                PmxPreviewShaderContract.SphereAddKeyword,
                mode == SphereTextureMode.Add);
            SetKeyword(
                material,
                PmxPreviewShaderContract.SphereSubTexKeyword,
                mode == SphereTextureMode.SubTexture);
        }

        /// <summary>
        /// Enables or disables a material keyword without allocating when the keyword is empty.
        /// </summary>
        public static void SetKeyword(Material material, string keyword, bool enabled)
        {
            if (material == null)
            {
                throw new ArgumentNullException(nameof(material));
            }

            if (string.IsNullOrEmpty(keyword))
            {
                return;
            }

            if (enabled)
            {
                material.EnableKeyword(keyword);
            }
            else
            {
                material.DisableKeyword(keyword);
            }
        }

        private static void ApplyTransparency(Material material, float alpha)
        {
            bool transparent = alpha < TransparentAlphaThreshold;
            material.SetFloat(PmxPreviewShaderContract.SurfaceId, transparent ? 1f : 0f);
            SetKeyword(
                material,
                PmxPreviewShaderContract.SurfaceTransparentKeyword,
                transparent);
            material.SetFloat(PmxPreviewShaderContract.SrcBlendId, (float)BlendMode.SrcAlpha);
            material.SetFloat(
                PmxPreviewShaderContract.DstBlendId,
                (float)BlendMode.OneMinusSrcAlpha);
            material.SetFloat(PmxPreviewShaderContract.ZWriteId, transparent ? 0f : 1f);
            material.SetFloat(PmxPreviewShaderContract.AlphaClipId, 0f);
            material.SetOverrideTag("RenderType", transparent ? "Transparent" : "Opaque");
            material.renderQueue = transparent ? (int)RenderQueue.Transparent : -1;
        }

        private static void ApplyDoubleSided(Material material, bool doubleSided)
        {
            material.SetFloat(
                PmxPreviewShaderContract.CullId,
                doubleSided ? (float)CullMode.Off : (float)CullMode.Back);
            SetKeyword(material, PmxPreviewShaderContract.DoubleSidedKeyword, doubleSided);
        }

        private static void ApplyTextures(Material material, PmxMaterialTextures textures)
        {
            material.SetTexture(PmxPreviewShaderContract.BaseMapId, textures?.BaseMap);
            material.SetTexture(PmxPreviewShaderContract.BumpMapId, textures?.NormalMap);
            material.SetTexture(PmxPreviewShaderContract.HeightMapId, textures?.HeightMap);
            material.SetTexture(PmxPreviewShaderContract.SphereMapId, textures?.SphereMap);
            material.SetTexture(PmxPreviewShaderContract.ToonMapId, textures?.ToonMap);
        }

        private static float FiniteOr(float value, float fallback)
        {
            return float.IsNaN(value) || float.IsInfinity(value) ? fallback : value;
        }
    }
}
