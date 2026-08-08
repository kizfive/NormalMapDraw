using NUnit.Framework;
using NormalMapDraw.Core;
using NormalMapDraw.Pmx.Pose;
using UnityEngine;

namespace NormalMapDraw.Tests.Pmx
{
    public sealed class PmxPoseAndSkinningTests
    {
        [Test]
        public void SolverProducesSkinningMatrixAndResetRestoresIdentity()
        {
            var asset = new PmxAsset
            {
                Bones = new[]
                {
                    new PmxBoneData
                    {
                        Index = 0,
                        ParentIndex = -1,
                        RestPosition = Vector3.zero,
                        CanRotate = true,
                        CanTranslate = true,
                    },
                },
            };
            var solver = new PmxPoseSolver();
            solver.Bind(asset);
            solver.SetLocalRotation(0, Quaternion.Euler(0f, 0f, 90f));

            Vector3 rotated = solver.GetSkinningMatrices()[0].MultiplyVector(Vector3.right);

            Assert.That(rotated.x, Is.EqualTo(0f).Within(0.0001f));
            Assert.That(rotated.y, Is.EqualTo(1f).Within(0.0001f));

            solver.ResetAll();
            Assert.That(solver.GetSkinningMatrices()[0], Is.EqualTo(Matrix4x4.identity));
        }

        [Test]
        public void Bdef1TransformsPositionAndNormal()
        {
            var section = new PmxMeshSection
            {
                Positions = new[] { Vector3.zero },
                Normals = new[] { Vector3.up },
                Skinning = new[]
                {
                    new PmxVertexSkinning
                    {
                        Type = PmxSkinningType.Bdef1,
                        BoneIndices = new Int4(0, -1, -1, -1),
                        BoneWeights = new Vector4(1f, 0f, 0f, 0f),
                    },
                },
            };
            var positions = new Vector3[1];
            var normals = new Vector3[1];

            CpuPmxSkinner.Deform(
                section,
                new[] { Matrix4x4.TRS(new Vector3(2f, 3f, 4f), Quaternion.identity, Vector3.one) },
                positions,
                normals);

            Assert.That(positions[0], Is.EqualTo(new Vector3(2f, 3f, 4f)));
            Assert.That(normals[0], Is.EqualTo(Vector3.up));
        }

        [Test]
        public void SolverSupportsParentDeclaredAfterChild()
        {
            var asset = new PmxAsset
            {
                Bones = new[]
                {
                    new PmxBoneData
                    {
                        Index = 0,
                        ParentIndex = 1,
                        RestPosition = Vector3.up,
                        CanRotate = true,
                    },
                    new PmxBoneData
                    {
                        Index = 1,
                        ParentIndex = -1,
                        RestPosition = Vector3.zero,
                        CanRotate = true,
                    },
                },
            };
            var solver = new PmxPoseSolver();
            solver.Bind(asset);
            solver.SetLocalRotation(1, Quaternion.Euler(0f, 0f, 90f));

            Vector3 childPosition = solver.GetSkinningMatrices()[0].MultiplyPoint3x4(Vector3.up);

            Assert.That(childPosition.x, Is.EqualTo(-1f).Within(0.0001f));
            Assert.That(childPosition.y, Is.EqualTo(0f).Within(0.0001f));
        }
    }
}
