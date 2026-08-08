using System;
using UnityEngine;

namespace NormalMapDraw.Core
{
    public static class MaterialMath
    {
        public static float RoughnessFromPmxShininess(float shininess)
        {
            return Mathf.Clamp01(1f / Mathf.Pow(Mathf.Max(shininess, 1f), 0.37f));
        }

        public static Vector3 DecodeNormal(Color encoded, NormalConvention convention)
        {
            var normal = new Vector3(
                encoded.r * 2f - 1f,
                encoded.g * 2f - 1f,
                encoded.b * 2f - 1f);
            if (convention == NormalConvention.DirectXNegativeY)
            {
                normal.y = -normal.y;
            }

            return NormalizeSafe(normal);
        }

        public static Color EncodeNormal(Vector3 normal, NormalConvention convention)
        {
            normal = NormalizeSafe(normal);
            if (convention == NormalConvention.DirectXNegativeY)
            {
                normal.y = -normal.y;
            }

            return new Color(
                normal.x * 0.5f + 0.5f,
                normal.y * 0.5f + 0.5f,
                normal.z * 0.5f + 0.5f,
                1f);
        }

        public static Vector3 ReorientedNormalBlend(Vector3 baseNormal, Vector3 detailNormal)
        {
            baseNormal = NormalizeSafe(baseNormal);
            detailNormal = NormalizeSafe(detailNormal);
            var t = baseNormal + Vector3.forward;
            var u = new Vector3(-detailNormal.x, -detailNormal.y, detailNormal.z);
            var denominator = Mathf.Max(t.z, 1e-5f);
            return NormalizeSafe(t * (Vector3.Dot(t, u) / denominator) - u);
        }

        private static Vector3 NormalizeSafe(Vector3 value)
        {
            if (!IsFinite(value) || value.sqrMagnitude < 1e-12f)
            {
                return Vector3.forward;
            }

            return value.normalized;
        }

        private static bool IsFinite(Vector3 value)
        {
            return !float.IsNaN(value.x) && !float.IsInfinity(value.x)
                && !float.IsNaN(value.y) && !float.IsInfinity(value.y)
                && !float.IsNaN(value.z) && !float.IsInfinity(value.z);
        }
    }
}

