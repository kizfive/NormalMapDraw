using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NormalMapDraw.Core;

namespace NormalMapDraw.Painting
{
    public interface IMaterialWorkspaceResidency
    {
        Task SaveDirtyTilesAsync(MaterialWorkspaceRecord workspace, CancellationToken cancellationToken);
        Task LoadAsync(MaterialWorkspaceRecord workspace, CancellationToken cancellationToken);
        Task UnloadAsync(MaterialWorkspaceRecord workspace, CancellationToken cancellationToken);
    }

    public sealed class NullMaterialWorkspaceResidency : IMaterialWorkspaceResidency
    {
        public Task SaveDirtyTilesAsync(MaterialWorkspaceRecord workspace, CancellationToken cancellationToken)
            => Task.CompletedTask;

        public Task LoadAsync(MaterialWorkspaceRecord workspace, CancellationToken cancellationToken)
            => Task.CompletedTask;

        public Task UnloadAsync(MaterialWorkspaceRecord workspace, CancellationToken cancellationToken)
            => Task.CompletedTask;
    }

    /// <summary>
    /// Serializes material switches so only one full-resolution workspace is resident.
    /// The active index changes only after the destination has loaded successfully.
    /// </summary>
    public sealed class MaterialWorkspaceManager : IMaterialWorkspaceManager, IDisposable
    {
        private readonly PaintProjectV1 _project;
        private readonly IMaterialWorkspaceResidency _residency;
        private readonly SemaphoreSlim _switchGate = new(1, 1);
        private readonly object _recordsSync = new();
        private bool _disposed;

        public MaterialWorkspaceManager(PaintProjectV1 project, IMaterialWorkspaceResidency residency = null)
        {
            _project = project ?? throw new ArgumentNullException(nameof(project));
            _residency = residency ?? new NullMaterialWorkspaceResidency();
            ActiveMaterialIndex = project.activeMaterialIndex;
            State = ActiveMaterialIndex >= 0 ? WorkspaceLoadState.Unloaded : WorkspaceLoadState.Ready;
        }

        public int ActiveMaterialIndex { get; private set; }
        public WorkspaceLoadState State { get; private set; }
        public event Action<WorkspaceLoadState> StateChanged;
        public event Action<int> ActiveMaterialChanged;

        public MaterialWorkspaceRecord GetRecord(int materialIndex)
        {
            ThrowIfDisposed();
            MaterialWorkspaceRecord record = _project.materialWorkspaces
                .FirstOrDefault(item => item != null && item.materialIndex == materialIndex);
            return record ?? throw new KeyNotFoundException($"Material {materialIndex} has no painting workspace.");
        }

        public async Task<MaterialWorkspaceRecord> CreateAsync(
            int materialIndex,
            int width,
            int height,
            CancellationToken cancellationToken)
        {
            ThrowIfDisposed();
            if (materialIndex < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(materialIndex));
            }

            ValidateDimension(width, nameof(width));
            ValidateDimension(height, nameof(height));
            MaterialWorkspaceRecord created;
            lock (_recordsSync)
            {
                MaterialWorkspaceRecord existing = _project.materialWorkspaces
                    .FirstOrDefault(item => item != null && item.materialIndex == materialIndex);
                if (existing != null)
                {
                    return existing;
                }

                created = new MaterialWorkspaceRecord
                {
                    materialIndex = materialIndex,
                    canvasWidth = width,
                    canvasHeight = height,
                    layers = new List<HeightLayerRecord>
                    {
                        new() { name = "Layer 1" },
                    },
                };
                _project.materialWorkspaces.Add(created);
                _project.modifiedUtcTicks = DateTime.UtcNow.Ticks;
            }
            await SwitchAsync(materialIndex, cancellationToken);
            return created;
        }

        public async Task SwitchAsync(int materialIndex, CancellationToken cancellationToken)
        {
            ThrowIfDisposed();
            MaterialWorkspaceRecord destination = GetRecord(materialIndex);
            await _switchGate.WaitAsync(cancellationToken);
            try
            {
                if (State == WorkspaceLoadState.Ready && ActiveMaterialIndex == materialIndex)
                {
                    return;
                }

                MaterialWorkspaceRecord previous = TryGetRecord(ActiveMaterialIndex);
                SetState(previous == null ? WorkspaceLoadState.Loading : WorkspaceLoadState.Saving);
                if (previous != null)
                {
                    await _residency.SaveDirtyTilesAsync(previous, cancellationToken);
                    await _residency.UnloadAsync(previous, cancellationToken);
                }

                SetState(WorkspaceLoadState.Loading);
                try
                {
                    await _residency.LoadAsync(destination, cancellationToken);
                }
                catch
                {
                    if (previous != null)
                    {
                        try
                        {
                            await _residency.LoadAsync(previous, CancellationToken.None);
                        }
                        catch
                        {
                            // Preserve the original load failure; Failed prevents painting.
                        }
                    }

                    SetState(WorkspaceLoadState.Failed);
                    throw;
                }

                ActiveMaterialIndex = materialIndex;
                _project.activeMaterialIndex = materialIndex;
                destination.lastActivatedUtcTicks = DateTime.UtcNow.Ticks;
                _project.modifiedUtcTicks = destination.lastActivatedUtcTicks;
                SetState(WorkspaceLoadState.Ready);
                ActiveMaterialChanged?.Invoke(materialIndex);
            }
            finally
            {
                _switchGate.Release();
            }
        }

        public async Task FlushActiveAsync(CancellationToken cancellationToken)
        {
            ThrowIfDisposed();
            await _switchGate.WaitAsync(cancellationToken);
            try
            {
                MaterialWorkspaceRecord active = TryGetRecord(ActiveMaterialIndex);
                if (active == null)
                {
                    return;
                }

                SetState(WorkspaceLoadState.Saving);
                try
                {
                    await _residency.SaveDirtyTilesAsync(active, cancellationToken);
                    _project.modifiedUtcTicks = DateTime.UtcNow.Ticks;
                    SetState(WorkspaceLoadState.Ready);
                }
                catch
                {
                    SetState(WorkspaceLoadState.Failed);
                    throw;
                }
            }
            finally
            {
                _switchGate.Release();
            }
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _switchGate.Dispose();
        }

        private MaterialWorkspaceRecord TryGetRecord(int materialIndex)
        {
            return materialIndex < 0
                ? null
                : _project.materialWorkspaces.FirstOrDefault(item => item != null && item.materialIndex == materialIndex);
        }

        private void SetState(WorkspaceLoadState state)
        {
            State = state;
            StateChanged?.Invoke(state);
        }

        private static void ValidateDimension(int value, string parameter)
        {
            if (value <= 0 || value > ProjectSchema.MaxCanvasDimension)
            {
                throw new ArgumentOutOfRangeException(parameter, value,
                    $"Canvas dimensions must be between 1 and {ProjectSchema.MaxCanvasDimension}.");
            }
        }

        private void ThrowIfDisposed()
        {
            if (_disposed)
            {
                throw new ObjectDisposedException(nameof(MaterialWorkspaceManager));
            }
        }
    }
}
