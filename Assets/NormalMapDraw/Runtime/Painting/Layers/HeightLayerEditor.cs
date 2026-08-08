using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using NormalMapDraw.Core;
using UnityEngine;

namespace NormalMapDraw.Painting
{
    public interface IHeightLayerDataOperations
    {
        Task<string> DuplicateAsync(string sourceEntry, string destinationLayerId, CancellationToken cancellationToken);
        Task<string> MergeAsync(
            HeightLayerRecord lower,
            HeightLayerRecord upper,
            string destinationLayerId,
            CancellationToken cancellationToken);
        Task DeleteAsync(string dataEntry, CancellationToken cancellationToken);
    }

    public sealed class MetadataOnlyHeightLayerDataOperations : IHeightLayerDataOperations
    {
        public Task<string> DuplicateAsync(string sourceEntry, string destinationLayerId, CancellationToken cancellationToken)
            => Task.FromResult(string.Empty);

        public Task<string> MergeAsync(
            HeightLayerRecord lower,
            HeightLayerRecord upper,
            string destinationLayerId,
            CancellationToken cancellationToken)
            => Task.FromResult(string.Empty);

        public Task DeleteAsync(string dataEntry, CancellationToken cancellationToken) => Task.CompletedTask;
    }

    /// <summary>
    /// Transactional metadata editor for the independent layer stack of each material.
    /// Pixel duplication/merge/deletion is delegated to the active residency backend.
    /// </summary>
    public sealed class HeightLayerEditor : IHeightLayerEditor
    {
        private readonly IMaterialWorkspaceManager _workspaces;
        private readonly IHeightLayerDataOperations _data;
        private readonly Action<int, HeightLayerRecord> _layerAdded;

        public HeightLayerEditor(
            IMaterialWorkspaceManager workspaces,
            IHeightLayerDataOperations data = null,
            Action<int, HeightLayerRecord> layerAdded = null)
        {
            _workspaces = workspaces ?? throw new ArgumentNullException(nameof(workspaces));
            _data = data ?? new MetadataOnlyHeightLayerDataOperations();
            _layerAdded = layerAdded;
        }

        public IReadOnlyList<HeightLayerRecord> GetLayers(int materialIndex)
            => _workspaces.GetRecord(materialIndex).layers;

        public HeightLayerRecord Add(int materialIndex, string name)
        {
            MaterialWorkspaceRecord workspace = _workspaces.GetRecord(materialIndex);
            if (workspace.layers.Count >= ProjectSchema.MaxLayersPerMaterial)
            {
                throw new InvalidOperationException($"A material can have at most {ProjectSchema.MaxLayersPerMaterial} height layers.");
            }

            var layer = new HeightLayerRecord { name = NormalizeName(name) };
            workspace.layers.Add(layer);
            _layerAdded?.Invoke(materialIndex, layer);
            return layer;
        }

        public void Rename(int materialIndex, string layerId, string name)
            => Find(materialIndex, layerId).name = NormalizeName(name);

        public void SetVisible(int materialIndex, string layerId, bool visible)
            => Find(materialIndex, layerId).visible = visible;

        public void SetOpacity(int materialIndex, string layerId, float opacity)
            => Find(materialIndex, layerId).opacity = Mathf.Clamp01(FiniteOr(opacity, 1f));

        public void SetHeightScale(int materialIndex, string layerId, float heightScale)
            => Find(materialIndex, layerId).heightScale = FiniteOr(heightScale, 1f);

        public void SetInverted(int materialIndex, string layerId, bool inverted)
            => Find(materialIndex, layerId).inverted = inverted;

        public void Move(int materialIndex, string layerId, int destinationIndex)
        {
            List<HeightLayerRecord> layers = _workspaces.GetRecord(materialIndex).layers;
            int sourceIndex = IndexOf(layers, layerId);
            if (destinationIndex < 0 || destinationIndex >= layers.Count)
            {
                throw new ArgumentOutOfRangeException(nameof(destinationIndex));
            }

            HeightLayerRecord layer = layers[sourceIndex];
            layers.RemoveAt(sourceIndex);
            layers.Insert(destinationIndex, layer);
        }

        public async Task<HeightLayerRecord> DuplicateAsync(
            int materialIndex,
            string layerId,
            CancellationToken cancellationToken)
        {
            MaterialWorkspaceRecord workspace = _workspaces.GetRecord(materialIndex);
            if (workspace.layers.Count >= ProjectSchema.MaxLayersPerMaterial)
            {
                throw new InvalidOperationException($"A material can have at most {ProjectSchema.MaxLayersPerMaterial} height layers.");
            }

            int sourceIndex = IndexOf(workspace.layers, layerId);
            HeightLayerRecord source = workspace.layers[sourceIndex];
            var copy = new HeightLayerRecord
            {
                name = source.name + " copy",
                visible = source.visible,
                opacity = source.opacity,
                heightScale = source.heightScale,
                inverted = source.inverted,
            };
            copy.dataEntry = await _data.DuplicateAsync(source.dataEntry, copy.layerId, cancellationToken);
            workspace.layers.Insert(sourceIndex + 1, copy);
            _layerAdded?.Invoke(materialIndex, copy);
            return copy;
        }

        public async Task MergeDownAsync(int materialIndex, string layerId, CancellationToken cancellationToken)
        {
            MaterialWorkspaceRecord workspace = _workspaces.GetRecord(materialIndex);
            int upperIndex = IndexOf(workspace.layers, layerId);
            if (upperIndex <= 0)
            {
                throw new InvalidOperationException("The bottom layer cannot be merged down.");
            }

            HeightLayerRecord upper = workspace.layers[upperIndex];
            HeightLayerRecord lower = workspace.layers[upperIndex - 1];
            var merged = new HeightLayerRecord
            {
                name = lower.name,
                visible = lower.visible || upper.visible,
                opacity = 1f,
                heightScale = 1f,
            };
            merged.dataEntry = await _data.MergeAsync(lower, upper, merged.layerId, cancellationToken);
            workspace.layers[upperIndex - 1] = merged;
            workspace.layers.RemoveAt(upperIndex);
            await TryDeletePayloadAsync(lower.dataEntry);
            await TryDeletePayloadAsync(upper.dataEntry);
        }

        public async Task DeleteAsync(int materialIndex, string layerId, CancellationToken cancellationToken)
        {
            MaterialWorkspaceRecord workspace = _workspaces.GetRecord(materialIndex);
            if (workspace.layers.Count <= 1)
            {
                throw new InvalidOperationException("A workspace must keep at least one height layer.");
            }

            int index = IndexOf(workspace.layers, layerId);
            HeightLayerRecord removed = workspace.layers[index];
            await DeletePayloadAsync(removed.dataEntry, cancellationToken);
            workspace.layers.RemoveAt(index);
        }

        private HeightLayerRecord Find(int materialIndex, string layerId)
        {
            List<HeightLayerRecord> layers = _workspaces.GetRecord(materialIndex).layers;
            return layers[IndexOf(layers, layerId)];
        }

        private static int IndexOf(IReadOnlyList<HeightLayerRecord> layers, string layerId)
        {
            if (string.IsNullOrWhiteSpace(layerId)) throw new ArgumentException("Layer ID is required.", nameof(layerId));
            for (int index = 0; index < layers.Count; index++)
            {
                if (string.Equals(layers[index]?.layerId, layerId, StringComparison.Ordinal)) return index;
            }

            throw new KeyNotFoundException($"Height layer '{layerId}' was not found.");
        }

        private Task DeletePayloadAsync(string entry, CancellationToken cancellationToken)
            => string.IsNullOrEmpty(entry) ? Task.CompletedTask : _data.DeleteAsync(entry, cancellationToken);

        private async Task TryDeletePayloadAsync(string entry)
        {
            if (string.IsNullOrEmpty(entry)) return;
            try
            {
                await _data.DeleteAsync(entry, CancellationToken.None);
            }
            catch
            {
                // The merged layer is already durable. A stale cache entry is safe
                // and will be collected by the next project/cache compaction.
            }
        }

        private static string NormalizeName(string name)
            => string.IsNullOrWhiteSpace(name) ? "Layer" : name.Trim();

        private static float FiniteOr(float value, float fallback)
            => float.IsNaN(value) || float.IsInfinity(value) ? fallback : value;
    }
}
