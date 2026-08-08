using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using NormalMapDraw.Core;
using UnityEngine;

namespace NormalMapDraw.Export.Maps
{
    /// <summary>
    /// Resolves final export-ready maps for a material workspace.
    /// </summary>
    /// <remarks>
    /// Implementations must be driven from the Unity main thread because the
    /// default implementation reads RenderTextures through the graphics API.
    /// The exporter takes ownership of the returned textures and destroys them
    /// after encoding; implementations should return fresh textures or copies,
    /// never a live GPU texture that is still used elsewhere.
    /// </remarks>
    public interface IExportMapSource
    {
        Task<MaterialExportMaps> GetMapsAsync(
            MaterialWorkspaceRecord workspace,
            CancellationToken cancellationToken);
    }

    /// <summary>
    /// Final map data for one material. <see cref="NormalRgba32"/> is the fully
    /// composited tangent-space normal (RNM base normal and strength already
    /// applied) in OpenGL +Y convention. <see cref="HeightR16F"/> is the signed
    /// composited height, stored as RHalf (or RFloat fallback) values.
    /// </summary>
    public sealed class MaterialExportMaps
    {
        public Texture2D NormalRgba32;

        public Texture2D HeightR16F;

        public bool IncludesBaseNormal;
        public int EdgeDilationPixelsApplied;

        public IReadOnlyList<string> Warnings = Array.Empty<string>();
    }
}
