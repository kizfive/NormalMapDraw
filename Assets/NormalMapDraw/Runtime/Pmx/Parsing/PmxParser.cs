using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using NormalMapDraw.Core;
using UnityEngine;

namespace NormalMapDraw.Pmx.Parsing
{
    /// <summary>
    /// Single-pass, stream-based PMX 2.0/2.1 core parser. Geometry, the texture
    /// table, materials and the bone metadata needed by a pose solver are
    /// materialized; morph, display frame, rigid body, joint and soft body
    /// payloads are validated for count and size, then skipped while warnings
    /// are recorded. No AssetDatabase, unsafe code or full-file buffering is
    /// used, and all allocations are bounded by PmxParseLimits.
    /// </summary>
    internal sealed class PmxParser
    {
        private const float Version20 = 2.0f;
        private const float Version21 = 2.1f;
        private const float VersionTolerance = 0.01f;
        private const int CancellationInterval = 0x3FFF;

        private readonly PmxParseLimits _limits;
        private readonly List<string> _warnings = new List<string>();
        private PmxBinaryReader _reader;
        private PmxAsset _asset;
        private bool _is21;
        private bool _warningsSuppressed;
        private int _additionalUvCount;

        private int _vertexCount;
        private Vector3[] _positions;
        private Vector3[] _normals;
        private Vector2[] _uv0;
        private Vector4[] _uv1;
        private PmxVertexSkinning[] _skinning;
        private int[] _indices;
        private List<string> _textures;
        private List<PmxMaterialData> _materials;
        private List<PmxBoneData> _bones;

        private int _morphCount;
        private int _displayFrameCount;
        private int _rigidBodyCount;
        private int _jointCount;
        private int _softBodyCount;

        public PmxParser(PmxParseLimits limits)
        {
            _limits = limits ?? PmxParseLimits.Default;
        }

        public PmxAsset Parse(Stream stream, CancellationToken cancellationToken)
        {
            _limits.Validate();
            _reader = new PmxBinaryReader(stream);
            _reader.MaxTextBytes = _limits.MaxStringBytes;
            _reader.MaxTotalTextBytes = _limits.MaxTotalStringBytes;
            _reader.MaxTotalBytes = _limits.MaxFileBytes;

            try
            {
                ParseCore(cancellationToken);
            }
            catch (EndOfStreamException ex)
            {
                throw new PmxParseException("Unexpected end of file while reading the PMX stream.", _reader.Section, _reader.Offset, ex);
            }
            catch (IOException ex)
            {
                throw new PmxParseException("I/O error while reading the PMX stream.", _reader.Section, _reader.Offset, ex);
            }
            catch (DecoderFallbackException ex)
            {
                throw new PmxParseException("PMX text contains invalid bytes for its declared encoding.", _reader.Section, _reader.Offset, ex);
            }

            return _asset;
        }

        private void ParseCore(CancellationToken ct)
        {
            ReadHeader(ct);
            ReadModelInfo(ct);
            ReadVertices(ct);
            ReadSurfaces(ct);
            ReadTextures(ct);
            ReadMaterials(ct);
            ReadBones(ct);

            ValidateBoneReferences();
            ValidateVertexSkinning();

            ReadMorphs(ct);
            ReadDisplayFrames(ct);
            ReadRigidBodies(ct);
            ReadJoints(ct);
            ReadSoftBodies(ct);

            long trailingBytes = _reader.SkipToEnd(ct);
            if (trailingBytes > 0)
            {
                AddWarning($"Ignored {trailingBytes} trailing byte(s) after the final PMX section.");
            }

            AddSkippedSectionWarnings();

            _asset.Materials = _materials.ToArray();
            _asset.Bones = _bones.ToArray();
            _asset.MeshSections = BuildMeshSections();
            _asset.Warnings = _warnings.ToArray();
        }

        private void ReadHeader(CancellationToken ct)
        {
            _reader.Section = "header";
            byte[] magic = _reader.ReadBytes(4);
            if (magic[0] != 0x50 || magic[1] != 0x4D || magic[2] != 0x58 || magic[3] != 0x20)
            {
                throw Error("File signature is not 'PMX ' (0x50 0x4D 0x58 0x20); this is not a PMX file.");
            }

            float version = _reader.ReadSingle();
            bool is20 = Math.Abs(version - Version20) <= VersionTolerance;
            _is21 = Math.Abs(version - Version21) <= VersionTolerance;
            if (!is20 && !_is21)
            {
                throw Error($"Unsupported PMX version {version}; expected 2.0 or 2.1.");
            }

            byte globalsCount = _reader.ReadByte();
            if (globalsCount < 8)
            {
                throw Error($"PMX header declares {globalsCount} global byte(s); at least 8 are required.");
            }

            byte[] globals = _reader.ReadBytes(globalsCount);
            if (globalsCount > 8)
            {
                AddWarning($"PMX header declares {globalsCount - 8} extension global byte(s); they were read and ignored.");
            }

            byte encoding = globals[0];
            if (encoding == 0)
            {
                _reader.TextEncoding = new UnicodeEncoding(false, false, true);
            }
            else if (encoding == 1)
            {
                _reader.TextEncoding = new UTF8Encoding(false, true);
            }
            else
            {
                throw Error($"Unknown PMX text encoding {encoding}; expected 0 (UTF-16LE) or 1 (UTF-8).");
            }

            byte additionalUv = globals[1];
            if (additionalUv > 4)
            {
                throw Error($"Additional UV count {additionalUv} exceeds the format maximum of 4.");
            }

            _reader.VertexIndexSize = ValidateIndexSize(globals[2], "vertex");
            _reader.TextureIndexSize = ValidateIndexSize(globals[3], "texture");
            _reader.MaterialIndexSize = ValidateIndexSize(globals[4], "material");
            _reader.BoneIndexSize = ValidateIndexSize(globals[5], "bone");
            _reader.MorphIndexSize = ValidateIndexSize(globals[6], "morph");
            _reader.RigidIndexSize = ValidateIndexSize(globals[7], "rigid body");

            if (additionalUv > 1)
            {
                AddWarning($"Model has {additionalUv} additional UV channels; only the first is retained as Uv1.");
            }

            _additionalUvCount = additionalUv;
            ct.ThrowIfCancellationRequested();
        }

        private void ReadModelInfo(CancellationToken ct)
        {
            _reader.Section = "model info";
            _asset = new PmxAsset();
            _asset.Name = _reader.ReadText("model name (local)");
            _asset.NameEnglish = _reader.ReadText("model name (universal)");
            _reader.ReadText("model comment (local)");
            _reader.ReadText("model comment (universal)");
            ct.ThrowIfCancellationRequested();
        }

        private void ReadVertices(CancellationToken ct)
        {
            _reader.Section = "vertices";
            _vertexCount = ReadCount("vertex", _limits.MaxVertices);
            _positions = new Vector3[_vertexCount];
            _normals = new Vector3[_vertexCount];
            _uv0 = new Vector2[_vertexCount];
            _uv1 = new Vector4[_vertexCount];
            _skinning = new PmxVertexSkinning[_vertexCount];

            for (int i = 0; i < _vertexCount; i++)
            {
                if ((i & CancellationInterval) == 0)
                {
                    ct.ThrowIfCancellationRequested();
                }

                _positions[i] = PmxCoordinate.ToUnityPosition(ReadFiniteVector3("vertex position", $"vertex {i}"));
                _normals[i] = PmxCoordinate.ToUnityDirection(ReadFiniteVector3("vertex normal", $"vertex {i}"));
                _uv0[i] = PmxCoordinate.ToUnityUv(ReadFiniteVector2("vertex uv", $"vertex {i}"));

                if (_additionalUvCount > 0)
                {
                    Vector4 first = ReadFiniteVector4("additional uv 0", $"vertex {i}");
                    _uv1[i] = PmxCoordinate.ToUnityAdditionalUv(first);
                    for (int channel = 1; channel < _additionalUvCount; channel++)
                    {
                        _reader.SkipBytes(16, $"additional uv {channel}", ct);
                    }
                }
                else
                {
                    _uv1[i] = Vector4.zero;
                }

                byte deformType = _reader.ReadByte();
                _skinning[i] = ReadSkinning(deformType, i);
                _reader.SkipBytes(4, "vertex edge scale", ct);
            }
        }

        private PmxVertexSkinning ReadSkinning(byte deformType, int vertexIndex)
        {
            var skinning = new PmxVertexSkinning();
            switch (deformType)
            {
                case 0: // BDEF1
                    skinning.Type = PmxSkinningType.Bdef1;
                    skinning.BoneIndices = new Int4(_reader.ReadSignedBoneIndex("BDEF1 bone index"), -1, -1, -1);
                    skinning.BoneWeights = new Vector4(1f, 0f, 0f, 0f);
                    break;

                case 1: // BDEF2
                {
                    skinning.Type = PmxSkinningType.Bdef2;
                    int bone0 = _reader.ReadSignedBoneIndex("BDEF2 bone index 0");
                    int bone1 = _reader.ReadSignedBoneIndex("BDEF2 bone index 1");
                    float weight0 = ReadFiniteSingle("BDEF2 weight", vertexIndex);
                    ValidatePairWeight(vertexIndex, weight0);
                    skinning.BoneIndices = new Int4(bone0, bone1, -1, -1);
                    skinning.BoneWeights = new Vector4(weight0, 1f - weight0, 0f, 0f);
                    break;
                }

                case 2: // BDEF4
                case 4: // QDEF
                {
                    skinning.Type = deformType == 2 ? PmxSkinningType.Bdef4 : PmxSkinningType.Qdef;
                    int bone0 = _reader.ReadSignedBoneIndex($"{(deformType == 2 ? "BDEF4" : "QDEF")} bone index 0");
                    int bone1 = _reader.ReadSignedBoneIndex($"{(deformType == 2 ? "BDEF4" : "QDEF")} bone index 1");
                    int bone2 = _reader.ReadSignedBoneIndex($"{(deformType == 2 ? "BDEF4" : "QDEF")} bone index 2");
                    int bone3 = _reader.ReadSignedBoneIndex($"{(deformType == 2 ? "BDEF4" : "QDEF")} bone index 3");
                    float weight0 = ReadFiniteSingle("bone weight 0", vertexIndex);
                    float weight1 = ReadFiniteSingle("bone weight 1", vertexIndex);
                    float weight2 = ReadFiniteSingle("bone weight 2", vertexIndex);
                    float weight3 = ReadFiniteSingle("bone weight 3", vertexIndex);
                    skinning.BoneIndices = new Int4(bone0, bone1, bone2, bone3);
                    skinning.BoneWeights = new Vector4(weight0, weight1, weight2, weight3);
                    break;
                }

                case 3: // SDEF
                {
                    skinning.Type = PmxSkinningType.Sdef;
                    int bone0 = _reader.ReadSignedBoneIndex("SDEF bone index 0");
                    int bone1 = _reader.ReadSignedBoneIndex("SDEF bone index 1");
                    float weight0 = ReadFiniteSingle("SDEF weight", vertexIndex);
                    ValidatePairWeight(vertexIndex, weight0);
                    Vector3 c = ReadFiniteVector3("SDEF C", $"vertex {vertexIndex}");
                    Vector3 r0 = ReadFiniteVector3("SDEF R0", $"vertex {vertexIndex}");
                    Vector3 r1 = ReadFiniteVector3("SDEF R1", $"vertex {vertexIndex}");
                    skinning.BoneIndices = new Int4(bone0, bone1, -1, -1);
                    skinning.BoneWeights = new Vector4(weight0, 1f - weight0, 0f, 0f);
                    skinning.SdefC = PmxCoordinate.ToUnityDirection(c);
                    skinning.SdefR0 = PmxCoordinate.ToUnityDirection(r0);
                    skinning.SdefR1 = PmxCoordinate.ToUnityDirection(r1);
                    break;
                }

                default:
                    throw Error($"Vertex {vertexIndex} has unsupported deform type {deformType}; expected 0..4.");
            }

            return skinning;
        }

        private void ReadSurfaces(CancellationToken ct)
        {
            _reader.Section = "surfaces";
            int surfaceCount = ReadCount("surface", _limits.MaxSurfaces);
            if (surfaceCount % 3 != 0)
            {
                throw Error($"PMX surface count {surfaceCount} is not a multiple of 3.");
            }

            _indices = new int[surfaceCount];
            for (int i = 0; i < surfaceCount; i++)
            {
                if ((i & CancellationInterval) == 0)
                {
                    ct.ThrowIfCancellationRequested();
                }

                int vertexIndex = _reader.ReadVertexIndex("surface vertex index");
                if (vertexIndex >= _vertexCount)
                {
                    throw Error($"Surface {i} references vertex {vertexIndex}, but the model has {_vertexCount} vertices.");
                }

                _indices[i] = vertexIndex;
            }
        }

        private void ReadTextures(CancellationToken ct)
        {
            _reader.Section = "textures";
            int textureCount = ReadCount("texture", _limits.MaxTextures);
            _textures = new List<string>(textureCount);
            for (int i = 0; i < textureCount; i++)
            {
                ct.ThrowIfCancellationRequested();
                _textures.Add(_reader.ReadText($"texture path {i}"));
            }
        }

        private void ReadMaterials(CancellationToken ct)
        {
            _reader.Section = "materials";
            int materialCount = ReadCount("material", _limits.MaxMaterials);
            _materials = new List<PmxMaterialData>(materialCount);

            int pointLineCount = 0;
            var pointLineNames = new List<string>();
            long surfaceCursor = 0;

            for (int i = 0; i < materialCount; i++)
            {
                ct.ThrowIfCancellationRequested();
                var material = new PmxMaterialData { Index = i };
                material.Name = _reader.ReadText($"material name {i}");
                material.NameEnglish = _reader.ReadText($"material name (universal) {i}");

                material.Diffuse = ReadFiniteColor("material diffuse", i);
                Vector3 specular = ReadFiniteVector3("material specular", $"material {i}");
                material.Specular = new Color(specular.x, specular.y, specular.z, 1f);
                material.Shininess = ReadFiniteSingle("material shininess", i);
                Vector3 ambient = ReadFiniteVector3("material ambient", $"material {i}");
                material.Ambient = new Color(ambient.x, ambient.y, ambient.z, 1f);

                byte flags = _reader.ReadByte();
                material.DoubleSided = (flags & 0x01) != 0;
                bool pointDrawing = (flags & 0x40) != 0;
                bool lineDrawing = (flags & 0x80) != 0;
                if (pointDrawing || lineDrawing)
                {
                    pointLineCount++;
                    if (pointLineNames.Count < 3)
                    {
                        pointLineNames.Add(material.Name);
                    }
                }

                _reader.SkipBytes(16, "material edge color", ct);
                _reader.SkipBytes(4, "material edge size", ct);

                int textureIndex = _reader.ReadSignedTextureIndex("material texture index");
                int environmentIndex = _reader.ReadSignedTextureIndex("material environment index");
                byte environmentMode = _reader.ReadByte();
                byte toonReference = _reader.ReadByte();

                if (textureIndex < -1 || textureIndex >= _textures.Count)
                {
                    throw Error($"Material {i} texture index {textureIndex} is out of range (texture count {_textures.Count}).");
                }

                if (environmentIndex < -1 || environmentIndex >= _textures.Count)
                {
                    throw Error($"Material {i} environment index {environmentIndex} is out of range (texture count {_textures.Count}).");
                }

                if (environmentMode > 3)
                {
                    throw Error($"Material {i} has unsupported environment blend mode {environmentMode}; expected 0..3.");
                }

                if (toonReference > 1)
                {
                    throw Error($"Material {i} has unsupported toon reference {toonReference}; expected 0 (texture) or 1 (built-in).");
                }

                string toonPath;
                if (toonReference == 0)
                {
                    int toonIndex = _reader.ReadSignedTextureIndex("material toon texture index");
                    if (toonIndex < -1 || toonIndex >= _textures.Count)
                    {
                        throw Error($"Material {i} toon texture index {toonIndex} is out of range (texture count {_textures.Count}).");
                    }

                    toonPath = toonIndex >= 0 ? _textures[toonIndex] : string.Empty;
                }
                else
                {
                    byte toonValue = _reader.ReadByte();
                    toonPath = ToonPathFromBuiltInValue(toonValue, i);
                }

                _reader.ReadText($"material memo {i}");

                int surfaceCount = _reader.ReadInt32();
                if (surfaceCount < 0)
                {
                    throw Error($"Material {i} has negative surface count {surfaceCount}.");
                }

                if (surfaceCount % 3 != 0)
                {
                    throw Error($"Material {i} has surface count {surfaceCount}, which is not a multiple of 3.");
                }

                material.SurfaceIndexStart = checked((int)surfaceCursor);
                material.SurfaceIndexCount = surfaceCount;
                material.BaseTexturePath = textureIndex >= 0 ? _textures[textureIndex] : string.Empty;
                material.SphereTexturePath = environmentIndex >= 0 ? _textures[environmentIndex] : string.Empty;
                material.ToonTexturePath = toonPath;
                material.SphereMode = environmentMode switch
                {
                    0 => SphereTextureMode.Disabled,
                    1 => SphereTextureMode.Multiply,
                    2 => SphereTextureMode.Add,
                    3 => SphereTextureMode.SubTexture,
                    _ => SphereTextureMode.Disabled,
                };

                surfaceCursor += surfaceCount;
                if (surfaceCursor > _indices.Length)
                {
                    throw Error($"Materials cover {surfaceCursor} surfaces, exceeding the model surface count {_indices.Length}.");
                }

                _materials.Add(material);
            }

            if (surfaceCursor != _indices.Length)
            {
                throw Error($"Material surface counts cover {surfaceCursor} of {_indices.Length} surfaces.");
            }

            if (pointLineCount > 0)
            {
                string names = string.Join(", ", pointLineNames);
                if (pointLineCount > pointLineNames.Count)
                {
                    names += ", ...";
                }

                AddWarning($"{pointLineCount} material(s) use PMX 2.1 point/line drawing and will be treated as triangles: {names}");
            }

        }

        private void ReadBones(CancellationToken ct)
        {
            _reader.Section = "bones";
            int boneCount = ReadCount("bone", _limits.MaxBones);
            _bones = new List<PmxBoneData>(boneCount);

            for (int i = 0; i < boneCount; i++)
            {
                ct.ThrowIfCancellationRequested();
                var bone = new PmxBoneData { Index = i };
                bone.Name = _reader.ReadText($"bone name {i}");
                bone.NameEnglish = _reader.ReadText($"bone name (universal) {i}");
                bone.RestPosition = PmxCoordinate.ToUnityPosition(ReadFiniteVector3("bone position", $"bone {i}"));

                int parent = _reader.ReadSignedBoneIndex("bone parent index");
                bone.ParentIndex = parent;
                bone.TransformLayer = _reader.ReadInt32();
                ushort flags = _reader.ReadUInt16();

                if ((flags & 0x0001) != 0)
                {
                    bone.TailBoneIndex = _reader.ReadSignedBoneIndex("bone tail index");
                }
                else
                {
                    bone.TailOffset = PmxCoordinate.ToUnityDirection(ReadFiniteVector3("bone tail offset", $"bone {i}"));
                }

                bone.InheritRotation = (flags & 0x0100) != 0;
                bone.InheritTranslation = (flags & 0x0200) != 0;
                if (bone.InheritRotation || bone.InheritTranslation)
                {
                    bone.InheritParentIndex = _reader.ReadSignedBoneIndex("bone inherit parent index");
                    bone.InheritWeight = ReadFiniteSingle("bone inherit weight", i);
                }

                bone.HasFixedAxis = (flags & 0x0400) != 0;
                if (bone.HasFixedAxis)
                {
                    bone.FixedAxis = PmxCoordinate.ToUnityDirection(ReadFiniteVector3("bone fixed axis", $"bone {i}"));
                }

                bone.HasLocalAxes = (flags & 0x0800) != 0;
                if (bone.HasLocalAxes)
                {
                    bone.LocalAxisX = PmxCoordinate.ToUnityDirection(ReadFiniteVector3("bone local axis X", $"bone {i}"));
                    bone.LocalAxisZ = PmxCoordinate.ToUnityDirection(ReadFiniteVector3("bone local axis Z", $"bone {i}"));
                }

                if ((flags & 0x2000) != 0)
                {
                    bone.ExternalParentKey = _reader.ReadInt32();
                }

                bone.CanRotate = (flags & 0x0002) != 0;
                bone.CanTranslate = (flags & 0x0004) != 0;
                bone.IsVisible = (flags & 0x0008) != 0;
                bone.IsEnabled = (flags & 0x0010) != 0;
                // The bone carrying the IK flag is the IK goal; the target index
                // stored in the IK block is the effector bone driven by the solver.
                bone.IsIkTarget = (flags & 0x0020) != 0;
                if (bone.IsIkTarget)
                {
                    bone.Ik = ReadIk(i, ct);
                }

                _bones.Add(bone);
            }
        }

        private PmxIkData ReadIk(int boneIndex, CancellationToken ct)
        {
            int target = _reader.ReadSignedBoneIndex("IK target bone index");
            int iterations = _reader.ReadInt32();
            float angleLimit = _reader.ReadSingle();
            if (iterations < 0)
            {
                throw Error($"Bone {boneIndex} has negative IK iteration count {iterations}.");
            }

            if (!float.IsFinite(angleLimit))
            {
                throw Error($"Bone {boneIndex} has non-finite IK angle limit.");
            }

            int linkCount = ReadCount($"IK link (bone {boneIndex})", _limits.MaxIkLinks);
            var links = new PmxIkLinkData[linkCount];
            for (int j = 0; j < linkCount; j++)
            {
                ct.ThrowIfCancellationRequested();
                int linkBone = _reader.ReadSignedBoneIndex($"IK link bone index (bone {boneIndex}, link {j})");
                byte hasLimits = _reader.ReadByte();
                if (hasLimits > 1)
                {
                    throw Error($"Bone {boneIndex} IK link {j} has invalid limit flag {hasLimits}; expected 0 or 1.");
                }

                if (hasLimits == 1)
                {
                    Vector3 minimum = PmxCoordinate.ToUnityDirection(ReadFiniteVector3("IK link limit minimum", $"bone {boneIndex} link {j}"));
                    Vector3 maximum = PmxCoordinate.ToUnityDirection(ReadFiniteVector3("IK link limit maximum", $"bone {boneIndex} link {j}"));
                    links[j] = new PmxIkLinkData(linkBone, true, minimum, maximum);
                }
                else
                {
                    links[j] = new PmxIkLinkData(linkBone, false, Vector3.zero, Vector3.zero);
                }
            }

            return new PmxIkData
            {
                EffectorBoneIndex = target,
                Iterations = iterations,
                AngleLimitRadians = angleLimit,
                Links = links,
            };
        }

        private void ValidateBoneReferences()
        {
            int boneCount = _bones.Count;
            for (int i = 0; i < boneCount; i++)
            {
                var bone = _bones[i];
                if (bone.ParentIndex < -1 || bone.ParentIndex >= boneCount || bone.ParentIndex == i)
                {
                    throw Error($"Bone {i} ('{bone.Name}') has invalid parent index {bone.ParentIndex}.");
                }

                if (bone.TailBoneIndex < -1 || bone.TailBoneIndex >= boneCount)
                {
                    throw Error($"Bone {i} ('{bone.Name}') has tail bone index {bone.TailBoneIndex}, which is out of range 0..{boneCount - 1}.");
                }

                if (bone.InheritParentIndex < -1 || bone.InheritParentIndex >= boneCount)
                {
                    throw Error($"Bone {i} ('{bone.Name}') has inherit parent index {bone.InheritParentIndex}, which is out of range 0..{boneCount - 1}.");
                }

                if (bone.Ik != null)
                {
                    if (bone.Ik.EffectorBoneIndex < 0 || bone.Ik.EffectorBoneIndex >= boneCount)
                    {
                        throw Error($"Bone {i} ('{bone.Name}') has IK target index {bone.Ik.EffectorBoneIndex}, which is out of range 0..{boneCount - 1}.");
                    }

                    foreach (var link in bone.Ik.Links)
                    {
                        if (link.BoneIndex < 0 || link.BoneIndex >= boneCount)
                        {
                            throw Error($"Bone {i} ('{bone.Name}') has IK link index {link.BoneIndex}, which is out of range 0..{boneCount - 1}.");
                        }
                    }
                }
            }

            ValidateBoneDependencyCycles();
        }

        private void ValidateBoneDependencyCycles()
        {
            var state = new byte[_bones.Count];
            var stack = new List<int>();
            var nextDependency = new List<byte>();
            for (int start = 0; start < _bones.Count; start++)
            {
                if (state[start] != 0) continue;
                stack.Clear();
                nextDependency.Clear();
                stack.Add(start);
                nextDependency.Add(0);
                state[start] = 1;
                while (stack.Count > 0)
                {
                    int top = stack.Count - 1;
                    int boneIndex = stack[top];
                    byte edge = nextDependency[top];
                    if (edge >= 2)
                    {
                        state[boneIndex] = 2;
                        stack.RemoveAt(top);
                        nextDependency.RemoveAt(top);
                        continue;
                    }

                    nextDependency[top]++;
                    PmxBoneData bone = _bones[boneIndex];
                    int dependency = edge == 0
                        ? bone.ParentIndex
                        : bone.InheritRotation || bone.InheritTranslation ? bone.InheritParentIndex : -1;
                    if (dependency < 0) continue;
                    if (state[dependency] == 1)
                    {
                        throw Error(
                            $"Bone hierarchy contains a parent/inherit dependency cycle involving bone {dependency} ('{_bones[dependency].Name}').");
                    }

                    if (state[dependency] == 0)
                    {
                        state[dependency] = 1;
                        stack.Add(dependency);
                        nextDependency.Add(0);
                    }
                }
            }
        }

        private void ValidateVertexSkinning()
        {
            int boneCount = _bones.Count;
            for (int i = 0; i < _skinning.Length; i++)
            {
                var skinning = _skinning[i];
                switch (skinning.Type)
                {
                    case PmxSkinningType.Bdef1:
                        CheckSingleBone(i, skinning.BoneIndices.X, 1f);
                        break;

                    case PmxSkinningType.Bdef2:
                    case PmxSkinningType.Sdef:
                        ValidateWeightedBones(i, skinning, checkTotal: true);
                        break;

                    case PmxSkinningType.Bdef4:
                    case PmxSkinningType.Qdef:
                        ValidateWeightedBones(i, skinning, checkTotal: false);
                        break;

                    default:
                        throw Error($"Vertex {i} has unsupported skinning type {(int)skinning.Type}.");
                }

                if (skinning.Type == PmxSkinningType.Sdef)
                {
                    if (!float.IsFinite(skinning.SdefC.x) || !float.IsFinite(skinning.SdefC.y) || !float.IsFinite(skinning.SdefC.z) ||
                        !float.IsFinite(skinning.SdefR0.x) || !float.IsFinite(skinning.SdefR0.y) || !float.IsFinite(skinning.SdefR0.z) ||
                        !float.IsFinite(skinning.SdefR1.x) || !float.IsFinite(skinning.SdefR1.y) || !float.IsFinite(skinning.SdefR1.z))
                    {
                        throw Error($"Vertex {i} has non-finite SDEF data.");
                    }
                }
            }
        }

        private void ValidateWeightedBones(int vertexIndex, PmxVertexSkinning skinning, bool checkTotal)
        {
            int validCount = 0;
            float total = 0f;
            CheckWeightedSlot(vertexIndex, 0, skinning.BoneIndices.X, skinning.BoneWeights.x, ref validCount, ref total, requireBone: false);
            CheckWeightedSlot(vertexIndex, 1, skinning.BoneIndices.Y, skinning.BoneWeights.y, ref validCount, ref total, requireBone: false);
            CheckWeightedSlot(vertexIndex, 2, skinning.BoneIndices.Z, skinning.BoneWeights.z, ref validCount, ref total, requireBone: false);
            CheckWeightedSlot(vertexIndex, 3, skinning.BoneIndices.W, skinning.BoneWeights.w, ref validCount, ref total, requireBone: false);

            if (validCount == 0)
            {
                throw Error($"Vertex {vertexIndex} is not bound to any bone.");
            }

            if (checkTotal && Math.Abs(total - 1f) > 0.001f)
            {
                throw Error($"Vertex {vertexIndex} has BDEF2/SDEF weights totaling {total}; expected 1.0.");
            }
        }

        private void CheckWeightedSlot(int vertexIndex, int slot, int boneIndex, float weight, ref int validCount, ref float total, bool requireBone)
        {
            if (!float.IsFinite(weight))
            {
                throw Error($"Vertex {vertexIndex} bone slot {slot} has non-finite weight.");
            }

            if (weight < -0.001f)
            {
                throw Error($"Vertex {vertexIndex} bone slot {slot} has negative weight {weight}.");
            }

            if (boneIndex < -1 || boneIndex >= _bones.Count)
            {
                throw Error($"Vertex {vertexIndex} bone slot {slot} references bone {boneIndex}, but the model has {_bones.Count} bones.");
            }

            if (boneIndex == -1)
            {
                if (requireBone || weight > 0.001f)
                {
                    throw Error($"Vertex {vertexIndex} bone slot {slot} has weight {weight} but no bone index (-1).");
                }

                return;
            }

            validCount++;
            total += weight;
        }

        private void CheckSingleBone(int vertexIndex, int boneIndex, float weight)
        {
            if (!float.IsFinite(weight))
            {
                throw Error($"Vertex {vertexIndex} has non-finite BDEF1 weight.");
            }

            if (boneIndex < 0 || boneIndex >= _bones.Count)
            {
                throw Error($"Vertex {vertexIndex} references BDEF1 bone {boneIndex}, but the model has {_bones.Count} bones.");
            }
        }

        private void ReadMorphs(CancellationToken ct)
        {
            _reader.Section = "morphs";
            _morphCount = ReadCount("morph", _limits.MaxMorphs);
            for (int i = 0; i < _morphCount; i++)
            {
                ct.ThrowIfCancellationRequested();
                _reader.ReadText($"morph name {i}");
                _reader.ReadText($"morph name (universal) {i}");
                _reader.ReadByte(); // panel type
                byte morphType = _reader.ReadByte();
                int offsetCount = ReadCount($"morph {i} offset", _limits.MaxMorphOffsets);
                long offsetBytes = MorphOffsetBytes(morphType, i);
                _reader.SkipBytes(offsetBytes * offsetCount, $"morph {i} offsets", ct);
            }
        }

        private long MorphOffsetBytes(byte morphType, int morphIndex)
        {
            switch (morphType)
            {
                case 0: // group
                    return _reader.MorphIndexSize + 4L;
                case 1: // vertex
                    return _reader.VertexIndexSize + 12L;
                case 2: // bone
                    return _reader.BoneIndexSize + 28L;
                case 3: // UV
                case 4: // UV ext 1
                case 5: // UV ext 2
                case 6: // UV ext 3
                case 7: // UV ext 4
                    return _reader.VertexIndexSize + 16L;
                case 8: // material
                    return _reader.MaterialIndexSize + 113L;
                case 9: // flip
                    return _reader.MorphIndexSize + 4L;
                case 10: // impulse
                    return _reader.RigidIndexSize + 25L;
                default:
                    throw Error($"Morph {morphIndex} has unsupported morph type {morphType}; expected 0..10.");
            }
        }

        private void ReadDisplayFrames(CancellationToken ct)
        {
            _reader.Section = "display frames";
            _displayFrameCount = ReadCount("display frame", _limits.MaxDisplayFrames);
            for (int i = 0; i < _displayFrameCount; i++)
            {
                ct.ThrowIfCancellationRequested();
                _reader.ReadText($"display frame name {i}");
                _reader.ReadText($"display frame name (universal) {i}");
                _reader.ReadByte(); // special flag
                int elementCount = ReadCount($"display frame {i} element", _limits.MaxDisplayFrameElements);
                for (int j = 0; j < elementCount; j++)
                {
                    byte targetType = _reader.ReadByte();
                    switch (targetType)
                    {
                        case 0:
                            _reader.SkipBytes(_reader.BoneIndexSize, $"display frame {i} bone element", ct);
                            break;
                        case 1:
                            _reader.SkipBytes(_reader.MorphIndexSize, $"display frame {i} morph element", ct);
                            break;
                        default:
                            throw Error($"Display frame {i} element {j} has unsupported target type {targetType}; expected 0 (bone) or 1 (morph).");
                    }
                }
            }
        }

        private void ReadRigidBodies(CancellationToken ct)
        {
            _reader.Section = "rigid bodies";
            _rigidBodyCount = ReadCount("rigid body", _limits.MaxRigidBodies);
            for (int i = 0; i < _rigidBodyCount; i++)
            {
                ct.ThrowIfCancellationRequested();
                _reader.ReadText($"rigid body name {i}");
                _reader.ReadText($"rigid body name (universal) {i}");
                int boneIndex = _reader.ReadSignedBoneIndex("rigid body bone index");
                if (boneIndex < -1 || boneIndex >= _bones.Count)
                {
                    throw Error($"Rigid body {i} references bone {boneIndex}, but the model has {_bones.Count} bones.");
                }

                _reader.SkipBytes(1 + 2 + 1, "rigid body group, mask and shape", ct);
                _reader.SkipBytes(12 * 3, "rigid body shape size/position/rotation", ct);
                _reader.SkipBytes(4 * 5, "rigid body mass/attenuation/recoil/friction", ct);
                _reader.SkipBytes(1, "rigid body physics mode", ct);
            }
        }

        private void ReadJoints(CancellationToken ct)
        {
            _reader.Section = "joints";
            _jointCount = ReadCount("joint", _limits.MaxJoints);
            for (int i = 0; i < _jointCount; i++)
            {
                ct.ThrowIfCancellationRequested();
                _reader.ReadText($"joint name {i}");
                _reader.ReadText($"joint name (universal) {i}");
                _reader.ReadByte(); // joint type
                _reader.SkipBytes(_reader.RigidIndexSize * 2L, "joint rigid body indices", ct);
                _reader.SkipBytes(12 * 6L, "joint transform and limits", ct);
                _reader.SkipBytes(12 * 2L, "joint spring constants", ct);
            }
        }

        private void ReadSoftBodies(CancellationToken ct)
        {
            if (!_is21)
            {
                return;
            }

            _reader.Section = "soft bodies";
            _softBodyCount = ReadCount("soft body", _limits.MaxSoftBodies);
            for (int i = 0; i < _softBodyCount; i++)
            {
                ct.ThrowIfCancellationRequested();
                _reader.ReadText($"soft body name {i}");
                _reader.ReadText($"soft body name (universal) {i}");
                _reader.ReadByte(); // shape type
                _reader.SkipBytes(_reader.MaterialIndexSize, "soft body material index", ct);
                _reader.SkipBytes(1 + 2 + 1, "soft body group, mask and flags", ct);
                _reader.SkipBytes(4 + 4L, "soft body link distance and cluster count", ct);
                _reader.SkipBytes(4 + 4L, "soft body mass and collision margin", ct);
                _reader.SkipBytes(4, "soft body aerodynamics model", ct);
                _reader.SkipBytes(4 * 12L, "soft body configuration", ct);
                _reader.SkipBytes(4 * 6L, "soft body cluster configuration", ct);
                _reader.SkipBytes(4 * 4L, "soft body solver iterations", ct);

                // LST/AST/VST are 32-bit floats per pmx_parser and PMXUtil;
                // some English spec transcriptions incorrectly list them as int.
                _reader.SkipBytes(4 * 3L, "soft body material stiffness", ct);

                int anchorCount = ReadCount($"soft body {i} anchor", _limits.MaxSoftBodyAnchors);
                _reader.SkipBytes((long)anchorCount * (_reader.RigidIndexSize + _reader.VertexIndexSize + 1), $"soft body {i} anchors", ct);

                int pinCount = ReadCount($"soft body {i} vertex pin", _limits.MaxSoftBodyPins);
                _reader.SkipBytes((long)pinCount * _reader.VertexIndexSize, $"soft body {i} vertex pins", ct);
            }
        }

        private PmxMeshSection[] BuildMeshSections()
        {
            var sections = new PmxMeshSection[_materials.Count];
            for (int materialIndex = 0; materialIndex < _materials.Count; materialIndex++)
            {
                var material = _materials[materialIndex];
                int start = material.SurfaceIndexStart;
                int count = material.SurfaceIndexCount;

                var used = new List<int>(count);
                for (int k = 0; k < count; k++)
                {
                    used.Add(_indices[start + k]);
                }

                used.Sort();
                var unique = new List<int>(used.Count);
                int previous = -1;
                foreach (int global in used)
                {
                    if (global == previous)
                    {
                        continue;
                    }

                    previous = global;
                    unique.Add(global);
                }

                var localByGlobal = new Dictionary<int, int>(unique.Count);
                for (int local = 0; local < unique.Count; local++)
                {
                    localByGlobal[unique[local]] = local;
                }

                int vertexCount = localByGlobal.Count;
                var positions = new Vector3[vertexCount];
                var normals = new Vector3[vertexCount];
                var uv0 = new Vector2[vertexCount];
                var uv1 = new Vector4[vertexCount];
                var skinning = new PmxVertexSkinning[vertexCount];
                foreach (int global in unique)
                {
                    int local = localByGlobal[global];
                    positions[local] = _positions[global];
                    normals[local] = _normals[global];
                    uv0[local] = _uv0[global];
                    uv1[local] = _uv1[global];
                    skinning[local] = _skinning[global];
                }

                var indices = new int[count];
                for (int k = 0; k < count; k++)
                {
                    indices[k] = localByGlobal[_indices[start + k]];
                }

                sections[materialIndex] = new PmxMeshSection
                {
                    MaterialIndex = materialIndex,
                    Positions = positions,
                    Normals = normals,
                    Uv0 = uv0,
                    Uv1 = uv1,
                    Indices = indices,
                    Skinning = skinning,
                    UvSignature = PmxSignature.ComputeUvSignature(materialIndex, start, count, uv0, indices),
                };
            }

            return sections;
        }

        private void AddSkippedSectionWarnings()
        {
            if (_morphCount > 0)
            {
                AddWarning($"Skipped {_morphCount} morph(s); morph animation is not supported in the MVP.");
            }

            if (_displayFrameCount > 0)
            {
                AddWarning($"Skipped {_displayFrameCount} display frame(s); they are only used by the MMD UI.");
            }

            if (_rigidBodyCount > 0)
            {
                AddWarning($"Skipped {_rigidBodyCount} rigid body definition(s); physics is not simulated.");
            }

            if (_jointCount > 0)
            {
                AddWarning($"Skipped {_jointCount} joint(s); physics is not simulated.");
            }

            if (_softBodyCount > 0)
            {
                AddWarning($"Skipped {_softBodyCount} soft body definition(s); soft-body physics is not supported.");
            }
        }

        private void AddWarning(string message)
        {
            if (_warningsSuppressed)
            {
                return;
            }

            if (_warnings.Count >= _limits.MaxWarnings)
            {
                _warnings.Add("Additional warnings were suppressed because the warning limit was reached.");
                _warningsSuppressed = true;
                return;
            }

            _warnings.Add(message);
        }

        private string ToonPathFromBuiltInValue(byte value, int materialIndex)
        {
            if (value <= 9)
            {
                // PMX files normally store 0..9 for toon01..toon10.
                return $"toon{value + 1:00}.bmp";
            }

            AddWarning($"Material {materialIndex} references built-in toon index {value}, which is outside the PMX 0..9 range; toon was disabled.");
            return string.Empty;
        }

        private int ReadCount(string what, int max)
        {
            int count = _reader.ReadInt32();
            if (count < 0 || count > max)
            {
                throw Error($"{what} count {count} is outside the supported range 0..{max}.");
            }

            return count;
        }

        private byte ValidateIndexSize(byte size, string what)
        {
            if (size != 1 && size != 2 && size != 4)
            {
                throw Error($"Invalid {what} index size {size}; expected 1, 2 or 4.");
            }

            return size;
        }

        private float ReadFiniteSingle(string what, int itemIndex)
        {
            float value = _reader.ReadSingle();
            if (!float.IsFinite(value))
            {
                throw Error($"{what} for item {itemIndex} is not finite.");
            }

            return value;
        }

        private Vector2 ReadFiniteVector2(string what, string where)
        {
            Vector2 value = _reader.ReadVector2(what);
            if (!float.IsFinite(value.x) || !float.IsFinite(value.y))
            {
                throw Error($"{what} at {where} contains a non-finite value.");
            }

            return value;
        }

        private Vector3 ReadFiniteVector3(string what, string where)
        {
            Vector3 value = _reader.ReadVector3(what);
            if (!float.IsFinite(value.x) || !float.IsFinite(value.y) || !float.IsFinite(value.z))
            {
                throw Error($"{what} at {where} contains a non-finite value.");
            }

            return value;
        }

        private Vector4 ReadFiniteVector4(string what, string where)
        {
            Vector4 value = _reader.ReadVector4(what);
            if (!float.IsFinite(value.x) || !float.IsFinite(value.y) || !float.IsFinite(value.z) || !float.IsFinite(value.w))
            {
                throw Error($"{what} at {where} contains a non-finite value.");
            }

            return value;
        }

        private Color ReadFiniteColor(string what, int itemIndex)
        {
            Vector4 value = ReadFiniteVector4(what, $"item {itemIndex}");
            return new Color(value.x, value.y, value.z, value.w);
        }

        private void ValidatePairWeight(int vertexIndex, float weight)
        {
            if (weight < -0.001f || weight > 1.001f)
            {
                throw Error($"Vertex {vertexIndex} has BDEF2/SDEF weight {weight} outside the expected [0, 1] range.");
            }
        }

        private PmxParseException Error(string message)
        {
            return new PmxParseException(message, _reader.Section, _reader.Offset);
        }
    }
}
