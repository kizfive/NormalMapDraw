using System;
using System.Collections.Generic;
using NormalMapDraw.Core;
using UnityEngine;

namespace NormalMapDraw.Pmx.Pose
{
    /// <summary>
    /// Allocation-free CPU PMX deformation for the mesh snapshot used by
    /// picking and projection painting. SDEF follows the permissively licensed
    /// Saba formulation; QDEF uses normalized dual-quaternion blending.
    /// </summary>
    public static class CpuPmxSkinner
    {
        public static void Deform(
            PmxMeshSection section,
            IReadOnlyList<Matrix4x4> skinningMatrices,
            Vector3[] outputPositions,
            Vector3[] outputNormals)
        {
            if (section == null)
            {
                throw new ArgumentNullException(nameof(section));
            }

            if (skinningMatrices == null)
            {
                throw new ArgumentNullException(nameof(skinningMatrices));
            }

            int count = section.Positions.Length;
            if (section.Normals.Length != count || section.Skinning.Length != count)
            {
                throw new ArgumentException("Mesh position, normal and skinning arrays must have equal lengths.", nameof(section));
            }

            if (outputPositions == null || outputPositions.Length < count)
            {
                throw new ArgumentException("Output position array is too small.", nameof(outputPositions));
            }

            if (outputNormals == null || outputNormals.Length < count)
            {
                throw new ArgumentException("Output normal array is too small.", nameof(outputNormals));
            }

            for (int i = 0; i < count; i++)
            {
                Vector3 position = section.Positions[i];
                Vector3 normal = section.Normals[i];
                PmxVertexSkinning skinning = section.Skinning[i];
                switch (skinning.Type)
                {
                    case PmxSkinningType.Bdef1:
                    case PmxSkinningType.Bdef2:
                    case PmxSkinningType.Bdef4:
                        DeformLinear(position, normal, skinning, skinningMatrices, out position, out normal);
                        break;
                    case PmxSkinningType.Sdef:
                        DeformSdef(position, normal, skinning, skinningMatrices, out position, out normal);
                        break;
                    case PmxSkinningType.Qdef:
                        DeformQdef(position, normal, skinning, skinningMatrices, out position, out normal);
                        break;
                    default:
                        normal = NormalizeSafe(normal);
                        break;
                }

                outputPositions[i] = IsFinite(position) ? position : section.Positions[i];
                outputNormals[i] = NormalizeSafe(normal);
            }
        }

        private static void DeformLinear(
            Vector3 position,
            Vector3 normal,
            PmxVertexSkinning skinning,
            IReadOnlyList<Matrix4x4> matrices,
            out Vector3 outputPosition,
            out Vector3 outputNormal)
        {
            float total = SumValidWeights(skinning, matrices);
            if (total <= 1e-8f)
            {
                outputPosition = position;
                outputNormal = normal;
                return;
            }

            outputPosition = Vector3.zero;
            outputNormal = Vector3.zero;
            for (int slot = 0; slot < 4; slot++)
            {
                int bone = skinning.BoneIndices[slot];
                float weight = GetWeight(skinning.BoneWeights, slot);
                if (!IsValidBone(bone, matrices.Count) || weight <= 0f || !IsFinite(weight))
                {
                    continue;
                }

                float normalizedWeight = weight / total;
                outputPosition += matrices[bone].MultiplyPoint3x4(position) * normalizedWeight;
                outputNormal += matrices[bone].MultiplyVector(normal) * normalizedWeight;
            }
        }

        private static void DeformSdef(
            Vector3 position,
            Vector3 normal,
            PmxVertexSkinning skinning,
            IReadOnlyList<Matrix4x4> matrices,
            out Vector3 outputPosition,
            out Vector3 outputNormal)
        {
            int bone0 = skinning.BoneIndices.X;
            int bone1 = skinning.BoneIndices.Y;
            if (!IsValidBone(bone0, matrices.Count) || !IsValidBone(bone1, matrices.Count))
            {
                DeformLinear(position, normal, skinning, matrices, out outputPosition, out outputNormal);
                return;
            }

            float weight0 = Mathf.Clamp01(skinning.BoneWeights.x);
            float weight1 = 1f - weight0;
            Vector3 center = skinning.SdefC;
            Vector3 weightedR = skinning.SdefR0 * weight0 + skinning.SdefR1 * weight1;
            Vector3 correctedR0 = center + (skinning.SdefR0 - weightedR) * 0.5f;
            Vector3 correctedR1 = center + (skinning.SdefR1 - weightedR) * 0.5f;

            Quaternion rotation0 = ExtractRotation(matrices[bone0]);
            Quaternion rotation1 = ExtractRotation(matrices[bone1]);
            if (Quaternion.Dot(rotation0, rotation1) < 0f)
            {
                rotation1 = Negate(rotation1);
            }

            Quaternion blendedRotation = NormalizeSafe(Quaternion.Slerp(rotation0, rotation1, weight1));
            outputPosition = blendedRotation * (position - center)
                + matrices[bone0].MultiplyPoint3x4(correctedR0) * weight0
                + matrices[bone1].MultiplyPoint3x4(correctedR1) * weight1;
            outputNormal = blendedRotation * normal;
        }

        private static void DeformQdef(
            Vector3 position,
            Vector3 normal,
            PmxVertexSkinning skinning,
            IReadOnlyList<Matrix4x4> matrices,
            out Vector3 outputPosition,
            out Vector3 outputNormal)
        {
            DualQuaternion blended = default;
            Quaternion reference = Quaternion.identity;
            bool hasReference = false;
            float total = 0f;

            for (int slot = 0; slot < 4; slot++)
            {
                int bone = skinning.BoneIndices[slot];
                float weight = GetWeight(skinning.BoneWeights, slot);
                if (!IsValidBone(bone, matrices.Count) || weight <= 0f)
                {
                    continue;
                }

                DualQuaternion current = DualQuaternion.FromMatrix(matrices[bone]);
                if (!hasReference)
                {
                    reference = current.Real;
                    hasReference = true;
                }
                else if (Quaternion.Dot(reference, current.Real) < 0f)
                {
                    current = current.Negated();
                }

                blended = blended.AddScaled(current, weight);
                total += weight;
            }

            if (!hasReference || total <= 1e-8f || !blended.TryNormalize(out DualQuaternion normalized))
            {
                DeformLinear(position, normal, skinning, matrices, out outputPosition, out outputNormal);
                return;
            }

            outputPosition = normalized.TransformPoint(position);
            outputNormal = normalized.Real * normal;
        }

        private static float SumValidWeights(PmxVertexSkinning skinning, IReadOnlyList<Matrix4x4> matrices)
        {
            float total = 0f;
            for (int slot = 0; slot < 4; slot++)
            {
                float weight = GetWeight(skinning.BoneWeights, slot);
                if (IsValidBone(skinning.BoneIndices[slot], matrices.Count) && weight > 0f && IsFinite(weight))
                {
                    total += weight;
                }
            }

            return total;
        }

        private static float GetWeight(Vector4 weights, int slot)
        {
            return slot == 0 ? weights.x : slot == 1 ? weights.y : slot == 2 ? weights.z : weights.w;
        }

        private static bool IsValidBone(int index, int count)
        {
            return index >= 0 && index < count;
        }

        private static Quaternion ExtractRotation(Matrix4x4 matrix)
        {
            Vector3 forward = matrix.GetColumn(2);
            Vector3 up = matrix.GetColumn(1);
            return forward.sqrMagnitude > 1e-10f && up.sqrMagnitude > 1e-10f
                ? Quaternion.LookRotation(forward, up)
                : Quaternion.identity;
        }

        private static Quaternion NormalizeSafe(Quaternion value)
        {
            float magnitude = Mathf.Sqrt(Quaternion.Dot(value, value));
            if (!IsFinite(magnitude) || magnitude < 1e-8f)
            {
                return Quaternion.identity;
            }

            float inverse = 1f / magnitude;
            return new Quaternion(value.x * inverse, value.y * inverse, value.z * inverse, value.w * inverse);
        }

        private static Vector3 NormalizeSafe(Vector3 value)
        {
            return IsFinite(value) && value.sqrMagnitude > 1e-12f ? value.normalized : Vector3.forward;
        }

        private static Quaternion Negate(Quaternion value)
        {
            return new Quaternion(-value.x, -value.y, -value.z, -value.w);
        }

        private static bool IsFinite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }

        private static bool IsFinite(Vector3 value)
        {
            return IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z);
        }

        private readonly struct DualQuaternion
        {
            public DualQuaternion(Quaternion real, Quaternion dual)
            {
                Real = real;
                Dual = dual;
            }

            public Quaternion Real { get; }
            public Quaternion Dual { get; }

            public static DualQuaternion FromMatrix(Matrix4x4 matrix)
            {
                Quaternion rotation = ExtractRotation(matrix);
                Vector3 translation = matrix.GetColumn(3);
                Quaternion translationQuaternion = new Quaternion(translation.x, translation.y, translation.z, 0f);
                Quaternion dual = Multiply(translationQuaternion, rotation);
                dual = Scale(dual, 0.5f);
                return new DualQuaternion(rotation, dual);
            }

            public DualQuaternion AddScaled(DualQuaternion other, float scale)
            {
                return new DualQuaternion(
                    Add(Real, Scale(other.Real, scale)),
                    Add(Dual, Scale(other.Dual, scale)));
            }

            public DualQuaternion Negated()
            {
                return new DualQuaternion(Negate(Real), Negate(Dual));
            }

            public bool TryNormalize(out DualQuaternion normalized)
            {
                float magnitude = Mathf.Sqrt(Quaternion.Dot(Real, Real));
                if (!IsFinite(magnitude) || magnitude < 1e-8f)
                {
                    normalized = default;
                    return false;
                }

                float inverse = 1f / magnitude;
                Quaternion real = Scale(Real, inverse);
                Quaternion dual = Scale(Dual, inverse);
                float orthogonal = Quaternion.Dot(real, dual);
                dual = Add(dual, Scale(real, -orthogonal));
                normalized = new DualQuaternion(real, dual);
                return true;
            }

            public Vector3 TransformPoint(Vector3 point)
            {
                Vector3 rotated = Real * point;
                Quaternion translation = Multiply(Dual, Conjugate(Real));
                return rotated + new Vector3(translation.x, translation.y, translation.z) * 2f;
            }

            private static Quaternion Multiply(Quaternion lhs, Quaternion rhs)
            {
                return lhs * rhs;
            }

            private static Quaternion Conjugate(Quaternion value)
            {
                return new Quaternion(-value.x, -value.y, -value.z, value.w);
            }

            private static Quaternion Scale(Quaternion value, float scale)
            {
                return new Quaternion(value.x * scale, value.y * scale, value.z * scale, value.w * scale);
            }

            private static Quaternion Add(Quaternion left, Quaternion right)
            {
                return new Quaternion(
                    left.x + right.x,
                    left.y + right.y,
                    left.z + right.z,
                    left.w + right.w);
            }
        }
    }
}
