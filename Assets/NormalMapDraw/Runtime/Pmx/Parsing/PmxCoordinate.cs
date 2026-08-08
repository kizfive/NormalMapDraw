using UnityEngine;

namespace NormalMapDraw.Pmx.Parsing
{
    /// <summary>
    /// Documented conversion between PMX file space and Unity space.
    ///
    /// PMX stores coordinates in a Y-up, left-handed (DirectX) space where +X is
    /// right, +Y is up and +Z points away from the default camera. Unity uses
    /// the same Y-up left-handed convention, so positions, normals, bone rest
    /// positions, axes and SDEF data are copied unchanged. PMX triangle winding
    /// is clockwise (DirectX front face), which is also Unity's front-face
    /// winding, so surface indices are preserved as-is.
    ///
    /// Texture V is the one coordinate that differs: PMX/DirectX UVs have V=0 at
    /// the top of the image, while Unity mesh UVs (like Blender's) have V=0 at
    /// the bottom. V is therefore flipped for UV0 and for the UV part of the
    /// first additional vec4 (SubTexture), which keeps exported normal and
    /// height maps aligned with the mmd_tools Blender import convention.
    ///
    /// This module deliberately does not apply the +90 degree X axis rotation
    /// used by Blender importers, because that conversion exists only to move
    /// from Blender's Z-up space to MMD's Y-up space.
    /// </summary>
    public static class PmxCoordinate
    {
        public static Vector3 ToUnityPosition(Vector3 pmxValue)
        {
            return pmxValue;
        }

        public static Vector3 ToUnityDirection(Vector3 pmxValue)
        {
            return pmxValue;
        }

        public static Vector2 ToUnityUv(Vector2 pmxUv)
        {
            return new Vector2(pmxUv.x, 1f - pmxUv.y);
        }

        public static Vector4 ToUnityAdditionalUv(Vector4 pmxUv)
        {
            return new Vector4(pmxUv.x, 1f - pmxUv.y, pmxUv.z, pmxUv.w);
        }
    }
}
