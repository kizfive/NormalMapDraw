using System;
using System.Collections.Generic;
using UnityEngine;

namespace NormalMapDraw.Core
{
    public sealed class PmxAsset
    {
        public string Name { get; set; } = string.Empty;
        public string NameEnglish { get; set; } = string.Empty;
        public string SourceSha256 { get; set; } = string.Empty;
        public IReadOnlyList<PmxMaterialData> Materials { get; set; } = Array.Empty<PmxMaterialData>();
        public IReadOnlyList<PmxBoneData> Bones { get; set; } = Array.Empty<PmxBoneData>();
        public IReadOnlyList<PmxMeshSection> MeshSections { get; set; } = Array.Empty<PmxMeshSection>();
        public IReadOnlyList<string> Warnings { get; set; } = Array.Empty<string>();
    }

    public sealed class PmxMaterialData
    {
        public int Index { get; set; }
        public string Name { get; set; } = string.Empty;
        public string NameEnglish { get; set; } = string.Empty;
        public Color Diffuse { get; set; } = Color.white;
        public Color Specular { get; set; } = Color.black;
        public Color Ambient { get; set; } = Color.black;
        public float Shininess { get; set; } = 1f;
        public bool DoubleSided { get; set; }
        public string BaseTexturePath { get; set; } = string.Empty;
        public string SphereTexturePath { get; set; } = string.Empty;
        public string ToonTexturePath { get; set; } = string.Empty;
        public SphereTextureMode SphereMode { get; set; }
        public int SurfaceIndexStart { get; set; }
        public int SurfaceIndexCount { get; set; }
    }

    public sealed class PmxBoneData
    {
        public int Index { get; set; }
        public string Name { get; set; } = string.Empty;
        public string NameEnglish { get; set; } = string.Empty;
        public int ParentIndex { get; set; } = -1;
        public Vector3 RestPosition { get; set; }
        public int TransformLayer { get; set; }
        public bool CanRotate { get; set; }
        public bool CanTranslate { get; set; }
        public bool IsVisible { get; set; }
        public bool IsEnabled { get; set; }
        public int TailBoneIndex { get; set; } = -1;
        public Vector3 TailOffset { get; set; }
        public int InheritParentIndex { get; set; } = -1;
        public float InheritWeight { get; set; }
        public bool InheritRotation { get; set; }
        public bool InheritTranslation { get; set; }
        public bool HasFixedAxis { get; set; }
        public Vector3 FixedAxis { get; set; }
        public bool HasLocalAxes { get; set; }
        public Vector3 LocalAxisX { get; set; } = Vector3.right;
        public Vector3 LocalAxisZ { get; set; } = Vector3.forward;
        public int ExternalParentKey { get; set; }
        public bool IsIkTarget { get; set; }
        public PmxIkData Ik { get; set; }
    }

    public sealed class PmxIkData
    {
        public int EffectorBoneIndex { get; set; } = -1;
        public int Iterations { get; set; }
        public float AngleLimitRadians { get; set; }
        public IReadOnlyList<PmxIkLinkData> Links { get; set; } = Array.Empty<PmxIkLinkData>();
    }

    public readonly struct PmxIkLinkData
    {
        public PmxIkLinkData(int boneIndex, bool limited, Vector3 minimumRadians, Vector3 maximumRadians)
        {
            BoneIndex = boneIndex;
            Limited = limited;
            MinimumRadians = minimumRadians;
            MaximumRadians = maximumRadians;
        }

        public int BoneIndex { get; }
        public bool Limited { get; }
        public Vector3 MinimumRadians { get; }
        public Vector3 MaximumRadians { get; }
    }

    public sealed class PmxMeshSection
    {
        public int MaterialIndex { get; set; }
        public Vector3[] Positions { get; set; } = Array.Empty<Vector3>();
        public Vector3[] Normals { get; set; } = Array.Empty<Vector3>();
        public Vector2[] Uv0 { get; set; } = Array.Empty<Vector2>();
        public Vector4[] Uv1 { get; set; } = Array.Empty<Vector4>();
        public int[] Indices { get; set; } = Array.Empty<int>();
        public PmxVertexSkinning[] Skinning { get; set; } = Array.Empty<PmxVertexSkinning>();
        public string UvSignature { get; set; } = string.Empty;
    }

    public struct PmxVertexSkinning
    {
        public PmxSkinningType Type;
        public Int4 BoneIndices;
        public Vector4 BoneWeights;
        public Vector3 SdefC;
        public Vector3 SdefR0;
        public Vector3 SdefR1;
    }

    public struct Int4
    {
        public int X;
        public int Y;
        public int Z;
        public int W;

        public Int4(int x, int y, int z, int w)
        {
            X = x;
            Y = y;
            Z = z;
            W = w;
        }

        public int this[int index]
        {
            get
            {
                return index switch
                {
                    0 => X,
                    1 => Y,
                    2 => Z,
                    3 => W,
                    _ => throw new IndexOutOfRangeException(),
                };
            }
        }
    }
}
