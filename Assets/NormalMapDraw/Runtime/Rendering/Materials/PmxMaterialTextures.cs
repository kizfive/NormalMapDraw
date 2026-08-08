using UnityEngine;

namespace NormalMapDraw.Rendering.Materials
{
    /// <summary>
    /// Texture inputs for the PMX preview material. The painting compositor and
    /// texture loader provide these; this layer only binds them to the shader contract.
    /// </summary>
    public sealed class PmxMaterialTextures
    {
        /// <summary>PMX diffuse/base texture.</summary>
        public Texture BaseMap;

        /// <summary>SPH/SPA or SubTex texture.</summary>
        public Texture SphereMap;

        /// <summary>PMX toon ramp texture.</summary>
        public Texture ToonMap;

        /// <summary>Combined tangent-space normal map produced by the painting compositor.</summary>
        public Texture NormalMap;

        /// <summary>Combined signed height map used by the height preview and parallax.</summary>
        public Texture HeightMap;
    }
}
