using System;
using System.Collections.Generic;
using NormalMapDraw.Core;
using UnityEngine;

namespace NormalMapDraw.Pmx.Pose
{
    /// <summary>
    /// Deterministic PMX hierarchy and declared-IK solver. It intentionally
    /// excludes physics, VMD/VPD and inferred humanoid controls.
    /// </summary>
    public sealed class PmxPoseSolver : IPoseSolver
    {
        private const int MaximumIkIterations = 256;
        private const float PositionEpsilonSquared = 1e-10f;
        private readonly object _sync = new();

        private PmxAsset _asset;
        private PmxBoneData[] _bones = Array.Empty<PmxBoneData>();
        private BoneState[] _states = Array.Empty<BoneState>();
        private Matrix4x4[] _restWorld = Array.Empty<Matrix4x4>();
        private Matrix4x4[] _world = Array.Empty<Matrix4x4>();
        private Matrix4x4[] _skinning = Array.Empty<Matrix4x4>();
        private byte[] _evaluationState = Array.Empty<byte>();

        public void Bind(PmxAsset asset)
        {
            lock (_sync)
            {
            _asset = asset ?? throw new ArgumentNullException(nameof(asset));
            _bones = new PmxBoneData[asset.Bones.Count];
            _states = new BoneState[_bones.Length];
            _restWorld = new Matrix4x4[_bones.Length];
            _world = new Matrix4x4[_bones.Length];
            _skinning = new Matrix4x4[_bones.Length];
            _evaluationState = new byte[_bones.Length];

            for (int i = 0; i < _bones.Length; i++)
            {
                _bones[i] = asset.Bones[i] ?? throw new ArgumentException($"Bone {i} is null.", nameof(asset));
                if (_bones[i].Index != i)
                {
                    throw new ArgumentException($"Bone list index {i} contains bone index {_bones[i].Index}.", nameof(asset));
                }

                ValidateReference(_bones[i].ParentIndex, i, "parent", allowMissing: true);
                ValidateReference(_bones[i].InheritParentIndex, i, "inherit parent", allowMissing: true);
                _states[i] = new BoneState
                {
                    LocalRotation = Quaternion.identity,
                    LocalTranslation = Vector3.zero,
                };
            }

            EvaluateRestPose();
            EvaluateWorld();
            }
        }

        public void SetLocalRotation(int boneIndex, Quaternion rotation)
        {
            lock (_sync)
            {
            EnsureBound();
            ValidateBoneIndex(boneIndex);
            if (!_bones[boneIndex].CanRotate)
            {
                return;
            }

            _states[boneIndex].LocalRotation = ConstrainRotation(_bones[boneIndex], NormalizeSafe(rotation));
            EvaluateWorld();
            }
        }

        public void SetLocalTranslation(int boneIndex, Vector3 translation)
        {
            lock (_sync)
            {
            EnsureBound();
            ValidateBoneIndex(boneIndex);
            if (!_bones[boneIndex].CanTranslate && _bones[boneIndex].ParentIndex >= 0)
            {
                return;
            }

            _states[boneIndex].LocalTranslation = IsFinite(translation) ? translation : Vector3.zero;
            EvaluateWorld();
            }
        }

        public void SolveDeclaredIk()
        {
            lock (_sync)
            {
            EnsureBound();
            EvaluateWorld();
            for (int goalIndex = 0; goalIndex < _bones.Length; goalIndex++)
            {
                PmxIkData ik = _bones[goalIndex].Ik;
                if (!_bones[goalIndex].IsIkTarget || ik == null)
                {
                    continue;
                }

                if (!IsBoneIndex(ik.EffectorBoneIndex) || ik.Links == null)
                {
                    continue;
                }

                int iterations = Mathf.Clamp(ik.Iterations, 0, MaximumIkIterations);
                float stepLimit = IsFinite(ik.AngleLimitRadians)
                    ? Mathf.Clamp(Mathf.Abs(ik.AngleLimitRadians), 0f, Mathf.PI)
                    : Mathf.PI;

                for (int iteration = 0; iteration < iterations; iteration++)
                {
                    Vector3 goalPosition = GetWorldPosition(goalIndex);
                    Vector3 effectorPosition = GetWorldPosition(ik.EffectorBoneIndex);
                    if ((goalPosition - effectorPosition).sqrMagnitude <= PositionEpsilonSquared)
                    {
                        break;
                    }

                    bool changed = false;
                    for (int linkIndex = 0; linkIndex < ik.Links.Count; linkIndex++)
                    {
                        PmxIkLinkData link = ik.Links[linkIndex];
                        if (!IsBoneIndex(link.BoneIndex))
                        {
                            continue;
                        }

                        Vector3 pivot = GetWorldPosition(link.BoneIndex);
                        Vector3 toEffector = effectorPosition - pivot;
                        Vector3 toGoal = goalPosition - pivot;
                        if (toEffector.sqrMagnitude <= PositionEpsilonSquared
                            || toGoal.sqrMagnitude <= PositionEpsilonSquared)
                        {
                            continue;
                        }

                        Quaternion worldDelta = Quaternion.FromToRotation(toEffector, toGoal);
                        worldDelta.ToAngleAxis(out float angleDegrees, out Vector3 axis);
                        if (!IsFinite(angleDegrees) || !IsFinite(axis))
                        {
                            continue;
                        }

                        float clampedDegrees = Mathf.Min(Mathf.Abs(angleDegrees), stepLimit * Mathf.Rad2Deg);
                        worldDelta = Quaternion.AngleAxis(clampedDegrees, axis);
                        int parentIndex = _bones[link.BoneIndex].ParentIndex;
                        Quaternion parentWorldRotation = parentIndex >= 0
                            ? ExtractRotation(_world[parentIndex])
                            : Quaternion.identity;
                        Quaternion localDelta = Quaternion.Inverse(parentWorldRotation)
                            * worldDelta
                            * parentWorldRotation;
                        Quaternion candidate = localDelta * _states[link.BoneIndex].LocalRotation;
                        candidate = ApplyLinkLimits(candidate, link);
                        candidate = ConstrainRotation(_bones[link.BoneIndex], candidate);
                        _states[link.BoneIndex].LocalRotation = NormalizeSafe(candidate);
                        changed = true;

                        EvaluateWorld();
                        goalPosition = GetWorldPosition(goalIndex);
                        effectorPosition = GetWorldPosition(ik.EffectorBoneIndex);
                    }

                    if (!changed)
                    {
                        break;
                    }
                }
            }

            EvaluateWorld();
            }
        }

        public void ResetBone(int boneIndex)
        {
            lock (_sync)
            {
            EnsureBound();
            ValidateBoneIndex(boneIndex);
            _states[boneIndex].LocalRotation = Quaternion.identity;
            _states[boneIndex].LocalTranslation = Vector3.zero;
            EvaluateWorld();
            }
        }

        public void ResetAll()
        {
            lock (_sync)
            {
            EnsureBound();
            for (int i = 0; i < _states.Length; i++)
            {
                _states[i].LocalRotation = Quaternion.identity;
                _states[i].LocalTranslation = Vector3.zero;
            }

            EvaluateWorld();
            }
        }

        public IReadOnlyList<Matrix4x4> GetSkinningMatrices()
        {
            lock (_sync)
            {
                EnsureBound();
                EvaluateWorld();
                return Array.AsReadOnly((Matrix4x4[])_skinning.Clone());
            }
        }

        private void EvaluateRestPose()
        {
            Array.Clear(_evaluationState, 0, _evaluationState.Length);
            for (int i = 0; i < _bones.Length; i++)
            {
                EvaluateRestBone(i);
            }
        }

        private Matrix4x4 EvaluateRestBone(int index)
        {
            if (_evaluationState[index] == 2)
            {
                return _restWorld[index];
            }

            if (_evaluationState[index] == 1)
            {
                throw new InvalidOperationException($"Bone parent cycle detected at {index} ('{_bones[index].Name}').");
            }

            _evaluationState[index] = 1;
            int parentIndex = _bones[index].ParentIndex;
            Vector3 localPosition = parentIndex >= 0
                ? _bones[index].RestPosition - _bones[parentIndex].RestPosition
                : _bones[index].RestPosition;
            Matrix4x4 local = Matrix4x4.TRS(localPosition, Quaternion.identity, Vector3.one);
            _restWorld[index] = parentIndex >= 0 ? EvaluateRestBone(parentIndex) * local : local;
            _evaluationState[index] = 2;
            return _restWorld[index];
        }

        private void EvaluateWorld()
        {
            Array.Clear(_evaluationState, 0, _evaluationState.Length);
            for (int i = 0; i < _bones.Length; i++)
            {
                EvaluateWorldBone(i);
            }

            for (int i = 0; i < _bones.Length; i++)
            {
                _skinning[i] = _world[i] * _restWorld[i].inverse;
            }
        }

        private Matrix4x4 EvaluateWorldBone(int index)
        {
            if (_evaluationState[index] == 2)
            {
                return _world[index];
            }

            if (_evaluationState[index] == 1)
            {
                throw new InvalidOperationException($"Bone dependency cycle detected at {index} ('{_bones[index].Name}').");
            }

            _evaluationState[index] = 1;
            PmxBoneData bone = _bones[index];
            Quaternion rotation = NormalizeSafe(_states[index].LocalRotation);
            Vector3 translation = _states[index].LocalTranslation;

            if (IsBoneIndex(bone.InheritParentIndex) && bone.InheritParentIndex != index)
            {
                EvaluateWorldBone(bone.InheritParentIndex);
                float weight = Mathf.Clamp(bone.InheritWeight, -1f, 1f);
                if (bone.InheritRotation)
                {
                    Quaternion inherited = Quaternion.SlerpUnclamped(
                        Quaternion.identity,
                        _states[bone.InheritParentIndex].LocalRotation,
                        weight);
                    rotation = inherited * rotation;
                }

                if (bone.InheritTranslation)
                {
                    translation += _states[bone.InheritParentIndex].LocalTranslation * weight;
                }
            }

            rotation = ConstrainRotation(bone, rotation);
            int parentIndex = bone.ParentIndex;
            Vector3 restLocal = parentIndex >= 0
                ? bone.RestPosition - _bones[parentIndex].RestPosition
                : bone.RestPosition;
            Matrix4x4 local = Matrix4x4.TRS(restLocal + translation, rotation, Vector3.one);
            _world[index] = parentIndex >= 0 ? EvaluateWorldBone(parentIndex) * local : local;
            _evaluationState[index] = 2;
            return _world[index];
        }

        private static Quaternion ApplyLinkLimits(Quaternion rotation, PmxIkLinkData link)
        {
            if (!link.Limited)
            {
                return NormalizeSafe(rotation);
            }

            Vector3 euler = SignedEulerRadians(rotation);
            Vector3 minimum = Vector3.Min(link.MinimumRadians, link.MaximumRadians);
            Vector3 maximum = Vector3.Max(link.MinimumRadians, link.MaximumRadians);
            euler.x = Mathf.Clamp(euler.x, minimum.x, maximum.x);
            euler.y = Mathf.Clamp(euler.y, minimum.y, maximum.y);
            euler.z = Mathf.Clamp(euler.z, minimum.z, maximum.z);
            return Quaternion.Euler(euler * Mathf.Rad2Deg);
        }

        private static Quaternion ConstrainRotation(PmxBoneData bone, Quaternion rotation)
        {
            rotation = NormalizeSafe(rotation);
            if (!bone.HasFixedAxis || bone.FixedAxis.sqrMagnitude <= 1e-10f)
            {
                return rotation;
            }

            rotation.ToAngleAxis(out float angle, out Vector3 axis);
            if (!IsFinite(angle) || !IsFinite(axis))
            {
                return Quaternion.identity;
            }

            Vector3 fixedAxis = bone.FixedAxis.normalized;
            float sign = Mathf.Sign(Vector3.Dot(axis, fixedAxis));
            return Quaternion.AngleAxis(angle * sign, fixedAxis);
        }

        private static Vector3 SignedEulerRadians(Quaternion rotation)
        {
            Vector3 degrees = rotation.eulerAngles;
            degrees.x = Mathf.DeltaAngle(0f, degrees.x);
            degrees.y = Mathf.DeltaAngle(0f, degrees.y);
            degrees.z = Mathf.DeltaAngle(0f, degrees.z);
            return degrees * Mathf.Deg2Rad;
        }

        private Vector3 GetWorldPosition(int boneIndex)
        {
            return _world[boneIndex].MultiplyPoint3x4(Vector3.zero);
        }

        private void ValidateReference(int referenced, int owner, string field, bool allowMissing)
        {
            if (allowMissing && referenced == -1)
            {
                return;
            }

            if (!IsBoneIndex(referenced) || referenced == owner)
            {
                throw new ArgumentException($"Bone {owner} has invalid {field} index {referenced}.");
            }
        }

        private void ValidateBoneIndex(int index)
        {
            if (!IsBoneIndex(index))
            {
                throw new ArgumentOutOfRangeException(nameof(index), index, "Bone index is out of range.");
            }
        }

        private bool IsBoneIndex(int index)
        {
            return index >= 0 && index < _bones.Length;
        }

        private void EnsureBound()
        {
            if (_asset == null)
            {
                throw new InvalidOperationException("Bind a PMX asset before manipulating its pose.");
            }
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
            float length = Mathf.Sqrt(
                value.x * value.x + value.y * value.y + value.z * value.z + value.w * value.w);
            if (!IsFinite(length) || length < 1e-8f)
            {
                return Quaternion.identity;
            }

            float inverse = 1f / length;
            return new Quaternion(value.x * inverse, value.y * inverse, value.z * inverse, value.w * inverse);
        }

        private static bool IsFinite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }

        private static bool IsFinite(Vector3 value)
        {
            return IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z);
        }

        private struct BoneState
        {
            public Vector3 LocalTranslation;
            public Quaternion LocalRotation;
        }
    }
}
