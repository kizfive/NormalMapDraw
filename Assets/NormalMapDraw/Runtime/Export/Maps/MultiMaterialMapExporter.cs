using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using NormalMapDraw.Core;
using UnityEngine;

namespace NormalMapDraw.Export.Maps
{
    /// <summary>
    /// Exports one normal (8-bit RGB PNG) and one height (true 16-bit grayscale
    /// PNG) per requested material, plus a manifest.json and Simplified-Chinese
    /// and English Blender setup guides.
    /// </summary>
    /// <remarks>
    /// Must be called on the Unity main thread because map retrieval can read
    /// GPU textures. File names follow
    /// <c>{model}_{materialIndex}_{materialName}_normal_gl|dx.png</c> and
    /// <c>{model}_{materialIndex}_{materialName}_height16.png</c>; the material
    /// index guarantees unique names even when material names collide. This
    /// implementation never writes PMX data or Blender Python scripts.
    /// </remarks>
    public sealed class MultiMaterialMapExporter : IMultiMaterialMapExporter
    {
        private const string ManifestFileName = "manifest.json";

        private readonly IExportMapSource _mapSource;
        private readonly SafePngEncoder _encoder;

        public MultiMaterialMapExporter(IExportMapSource mapSource)
            : this(mapSource, new SafePngEncoder())
        {
        }

        public MultiMaterialMapExporter(IExportMapSource mapSource, SafePngEncoder encoder)
        {
            _mapSource = mapSource ?? throw new ArgumentNullException(nameof(mapSource));
            _encoder = encoder ?? throw new ArgumentNullException(nameof(encoder));
        }

        public async Task<ExportResult> ExportAsync(
            PaintProjectV1 project,
            IReadOnlyList<MaterialExportRequest> materials,
            Func<string, CancellationToken, Task<Stream>> createFile,
            CancellationToken cancellationToken)
        {
            if (project == null)
            {
                throw new ArgumentNullException(nameof(project));
            }

            if (materials == null)
            {
                throw new ArgumentNullException(nameof(materials));
            }

            if (materials.Count == 0)
            {
                throw new MapExportException(
                    MapExportError.InvalidArgument,
                    "At least one material is required for export.");
            }

            if (createFile == null)
            {
                throw new ArgumentNullException(nameof(createFile));
            }

            var written = new List<string>();
            var warnings = new List<string>();
            var manifest = new MapExportManifest
            {
                exportedAtUtcTicks = DateTime.UtcNow.Ticks,
                source = new MapExportSourceInfo
                {
                    sourceTreeUri = project.sourceTreeUri ?? string.Empty,
                    relativePmxPath = project.relativePmxPath ?? string.Empty,
                    pmxSha256 = project.sourcePmxSha256 ?? string.Empty,
                    modelDisplayName = project.displayName ?? string.Empty,
                },
            };

            for (int index = 0; index < materials.Count; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                MaterialExportRequest request = materials[index];
                if (request == null)
                {
                    throw new MapExportException(
                        MapExportError.InvalidArgument,
                        $"materials[{index}] is null.");
                }

                MaterialWorkspaceRecord workspace = request.Workspace;
                if (workspace == null)
                {
                    throw new MapExportException(
                        MapExportError.MissingWorkspace,
                        $"materials[{index}] has no workspace record.");
                }

                ValidateWorkspace(workspace, index, warnings);
                MaterialExportMaps maps = await _mapSource.GetMapsAsync(workspace, cancellationToken);
                if (maps == null)
                {
                    throw new MapExportException(
                        MapExportError.InvalidMap,
                        $"Map source returned null for material {workspace.materialIndex}.");
                }

                if (maps.Warnings != null)
                {
                    warnings.AddRange(maps.Warnings);
                }

                try
                {
                    ValidateMapTextures(workspace, maps);
                    NormalConvention convention = request.Convention;
                    string baseName = ExportFileNaming.BuildMaterialBaseName(project, workspace);
                    bool flipGreen = convention == NormalConvention.DirectXNegativeY;
                    string conventionSuffix = flipGreen ? "dx" : "gl";
                    string normalFileName = baseName + "_normal_" + conventionSuffix + ".png";
                    string heightFileName = baseName + "_height16.png";
                    int requiredDilation = ExportFileNaming.GetEdgeDilationPixels(
                        maps.NormalRgba32.width,
                        maps.NormalRgba32.height);
                    int dilation = Mathf.Max(0, maps.EdgeDilationPixelsApplied);
                    if (dilation < requiredDilation)
                    {
                        warnings.Add(
                            $"Material {workspace.materialIndex}: UV edge dilation is {dilation}px; "
                            + $"the required minimum for this resolution is {requiredDilation}px.");
                    }
                    bool includesBaseNormal = maps.IncludesBaseNormal
                        || !string.IsNullOrWhiteSpace(workspace.baseNormalEntry);

                    using (Stream stream = await OpenFile(createFile, normalFileName, cancellationToken))
                    {
                        _encoder.Encode(
                            stream,
                            PngFormat.Rgb8,
                            new NormalRgbRowReader(maps.NormalRgba32, flipGreen),
                            cancellationToken);
                    }

                    written.Add(normalFileName);

                    var heightReader = new HeightR16RowReader(maps.HeightR16F);
                    using (Stream stream = await OpenFile(createFile, heightFileName, cancellationToken))
                    {
                        _encoder.Encode(
                            stream,
                            PngFormat.Grayscale16,
                            heightReader,
                            cancellationToken);
                    }

                    if (heightReader.SawOutOfRange)
                    {
                        warnings.Add(
                            $"Material {workspace.materialIndex}: height samples outside [-1, 1] "
                            + "were clamped to the 16-bit range.");
                    }

                    written.Add(heightFileName);
                    manifest.materials.Add(new MapExportManifestMaterial
                    {
                        materialIndex = workspace.materialIndex,
                        workspaceId = workspace.workspaceId,
                        materialName = string.IsNullOrWhiteSpace(workspace.materialName)
                            ? "material" + workspace.materialIndex
                            : workspace.materialName,
                        uvSignature = workspace.uvSignature,
                        normalFile = normalFileName,
                        heightFile = heightFileName,
                        width = maps.NormalRgba32.width,
                        height = maps.NormalRgba32.height,
                        edgeDilationPx = dilation,
                        includesBaseNormal = includesBaseNormal,
                        normalConvention = MapExportManifest.ConventionToString(convention),
                    });
                }
                finally
                {
                    DestroyTexture(maps.NormalRgba32);
                    DestroyTexture(maps.HeightR16F);
                }
            }

            cancellationToken.ThrowIfCancellationRequested();
            manifest.normalConvention = manifest.materials.Count > 0
                ? AllConventionsMatch(manifest.materials)
                    ? manifest.materials[0].normalConvention
                    : "PER_MATERIAL"
                : MapExportManifest.ConventionToString(NormalConvention.OpenGlPositiveY);

            using (Stream stream = await OpenFile(createFile, ManifestFileName, cancellationToken))
            {
                WriteText(stream, JsonUtility.ToJson(manifest, prettyPrint: true));
            }

            written.Add(ManifestFileName);

            using (Stream stream = await OpenFile(createFile, BlenderGuideText.FileNameZhCn, cancellationToken))
            {
                WriteText(stream, BlenderGuideText.Chinese);
            }

            written.Add(BlenderGuideText.FileNameZhCn);

            using (Stream stream = await OpenFile(createFile, BlenderGuideText.FileNameEn, cancellationToken))
            {
                WriteText(stream, BlenderGuideText.English);
            }

            written.Add(BlenderGuideText.FileNameEn);
            return new ExportResult
            {
                WrittenFiles = written,
                Warnings = warnings,
            };
        }

        private static async Task<Stream> OpenFile(
            Func<string, CancellationToken, Task<Stream>> createFile,
            string fileName,
            CancellationToken cancellationToken)
        {
            Stream stream = await createFile(fileName, cancellationToken);
            if (stream == null)
            {
                throw new MapExportException(
                    MapExportError.FileWriteFailed,
                    $"File provider returned null for '{fileName}'.");
            }

            if (!stream.CanWrite)
            {
                stream.Dispose();
                throw new MapExportException(
                    MapExportError.FileWriteFailed,
                    $"File provider returned a non-writable stream for '{fileName}'.");
            }

            return stream;
        }

        private static void ValidateWorkspace(
            MaterialWorkspaceRecord workspace,
            int requestIndex,
            ICollection<string> warnings)
        {
            if (workspace.canvasWidth <= 0 || workspace.canvasWidth > ProjectSchema.MaxCanvasDimension
                || workspace.canvasHeight <= 0 || workspace.canvasHeight > ProjectSchema.MaxCanvasDimension)
            {
                throw new MapExportException(
                    MapExportError.InvalidArgument,
                    $"materials[{requestIndex}] canvas {workspace.canvasWidth}x{workspace.canvasHeight} "
                    + $"is outside 1..{ProjectSchema.MaxCanvasDimension}.");
            }

            if (workspace.layers == null)
            {
                throw new MapExportException(
                    MapExportError.InvalidArgument,
                    $"materials[{requestIndex}] layer list is null.");
            }

            if (workspace.layers.Count > ProjectSchema.MaxLayersPerMaterial)
            {
                throw new MapExportException(
                    MapExportError.InvalidArgument,
                    $"materials[{requestIndex}] has {workspace.layers.Count} layers; "
                    + $"maximum is {ProjectSchema.MaxLayersPerMaterial}.");
            }

            if (workspace.layers.Count == 0)
            {
                warnings.Add(
                    $"Material {workspace.materialIndex} has no height layers; exported maps may be flat.");
            }
        }

        private static void ValidateMapTextures(MaterialWorkspaceRecord workspace, MaterialExportMaps maps)
        {
            if (maps.NormalRgba32 == null || maps.HeightR16F == null)
            {
                throw new MapExportException(
                    MapExportError.InvalidMap,
                    $"Map source returned null textures for material {workspace.materialIndex}.");
            }

            if (!maps.NormalRgba32.isReadable || !maps.HeightR16F.isReadable)
            {
                throw new MapExportException(
                    MapExportError.TextureNotReadable,
                    $"Map textures for material {workspace.materialIndex} must be CPU-readable.");
            }

            if (maps.NormalRgba32.format != TextureFormat.RGBA32)
            {
                throw new MapExportException(
                    MapExportError.UnsupportedTextureFormat,
                    $"Normal texture for material {workspace.materialIndex} must be RGBA32; got {maps.NormalRgba32.format}.");
            }

            if (maps.HeightR16F.format != TextureFormat.RHalf
                && maps.HeightR16F.format != TextureFormat.RFloat)
            {
                throw new MapExportException(
                    MapExportError.UnsupportedTextureFormat,
                    $"Height texture for material {workspace.materialIndex} must be RHalf or RFloat; got {maps.HeightR16F.format}.");
            }

            if (maps.NormalRgba32.width != maps.HeightR16F.width
                || maps.NormalRgba32.height != maps.HeightR16F.height)
            {
                throw new MapExportException(
                    MapExportError.InvalidMap,
                    $"Normal and height maps for material {workspace.materialIndex} must share dimensions.");
            }

            if (maps.NormalRgba32.width <= 0 || maps.NormalRgba32.width > ProjectSchema.MaxCanvasDimension
                || maps.NormalRgba32.height <= 0 || maps.NormalRgba32.height > ProjectSchema.MaxCanvasDimension)
            {
                throw new MapExportException(
                    MapExportError.InvalidMap,
                    $"Map dimensions {maps.NormalRgba32.width}x{maps.NormalRgba32.height} "
                    + $"for material {workspace.materialIndex} are outside 1..{ProjectSchema.MaxCanvasDimension}.");
            }
        }

        private static void WriteText(Stream stream, string text)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(text);
            stream.Write(bytes, 0, bytes.Length);
        }

        private static bool AllConventionsMatch(IReadOnlyList<MapExportManifestMaterial> materials)
        {
            if (materials.Count < 2) return true;
            string first = materials[0].normalConvention;
            for (int index = 1; index < materials.Count; index++)
            {
                if (!string.Equals(first, materials[index].normalConvention, StringComparison.Ordinal)) return false;
            }
            return true;
        }

        private static void DestroyTexture(Texture2D texture)
        {
            if (texture != null)
            {
                UnityEngine.Object.Destroy(texture);
            }
        }
    }
}
