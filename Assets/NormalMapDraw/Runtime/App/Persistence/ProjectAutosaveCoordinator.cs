using System;
using System.Threading;
using System.Threading.Tasks;
using NormalMapDraw.Core;
using UnityEngine;

namespace NormalMapDraw.App
{
    /// <summary>
    /// Coordinates the 30-second/background/material-switch recovery save.
    /// Initialize after the project and repositories are ready.
    /// </summary>
    public sealed class ProjectAutosaveCoordinator : MonoBehaviour
    {
        private readonly SemaphoreSlim _saveGate = new(1, 1);
        private CancellationTokenSource _lifetime;
        private PaintProjectV1 _project;
        private IProjectRepository _repository;
        private IMaterialWorkspaceManager _workspaces;
        private float _nextAutosaveTime;
        private bool _initialized;

        public float IntervalSeconds { get; set; } = 30f;
        public bool SaveInProgress => _saveGate.CurrentCount == 0;
        public event Action<Exception> SaveFailed;
        public event Action SaveCompleted;

        public void Initialize(
            PaintProjectV1 project,
            IProjectRepository repository,
            IMaterialWorkspaceManager workspaces)
        {
            if (_initialized) throw new InvalidOperationException("Autosave coordinator is already initialized.");
            _project = project ?? throw new ArgumentNullException(nameof(project));
            _repository = repository ?? throw new ArgumentNullException(nameof(repository));
            _workspaces = workspaces ?? throw new ArgumentNullException(nameof(workspaces));
            _lifetime = new CancellationTokenSource();
            _nextAutosaveTime = Time.unscaledTime + Mathf.Max(5f, IntervalSeconds);
            _initialized = true;
            if (AppBootstrap.Instance != null) AppBootstrap.Instance.ApplicationPauseChanged += OnApplicationPauseChanged;
        }

        public Task SaveRecoveryAsync(CancellationToken cancellationToken = default)
            => SaveRecoveryCoreAsync(cancellationToken);

        public Task NotifyMaterialSwitchCompletedAsync(CancellationToken cancellationToken = default)
            => SaveRecoveryCoreAsync(cancellationToken);

        private void Update()
        {
            if (!_initialized || Time.unscaledTime < _nextAutosaveTime) return;
            _nextAutosaveTime = Time.unscaledTime + Mathf.Max(5f, IntervalSeconds);
            _ = SaveRecoveryCoreAsync(_lifetime.Token);
        }

        private async Task SaveRecoveryCoreAsync(CancellationToken cancellationToken)
        {
            if (!_initialized) throw new InvalidOperationException("Initialize the autosave coordinator first.");
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _lifetime.Token);
            bool entered = await _saveGate.WaitAsync(0, linked.Token);
            if (!entered) return;
            try
            {
                await _workspaces.FlushActiveAsync(linked.Token);
                _project.modifiedUtcTicks = DateTime.UtcNow.Ticks;
                await _repository.SaveRecoveryAsync(_project, linked.Token);
                SaveCompleted?.Invoke();
            }
            catch (OperationCanceledException) when (_lifetime.IsCancellationRequested)
            {
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception error)
            {
                SaveFailed?.Invoke(error);
                Debug.LogException(error);
            }
            finally
            {
                _saveGate.Release();
            }
        }

        private void OnApplicationPauseChanged(bool paused)
        {
            if (paused && _initialized) _ = SaveRecoveryCoreAsync(_lifetime.Token);
        }

        private void OnDestroy()
        {
            if (AppBootstrap.Instance != null) AppBootstrap.Instance.ApplicationPauseChanged -= OnApplicationPauseChanged;
            if (_lifetime != null)
            {
                _lifetime.Cancel();
            }
        }
    }
}
