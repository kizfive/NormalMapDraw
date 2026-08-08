using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using NormalMapDraw.App;
using NormalMapDraw.Core;
using NormalMapDraw.Painting;
using NormalMapDraw.Platform.Android.Storage;
using NormalMapDraw.Pmx.Parsing;
using NormalMapDraw.Projects.Repository;
using NormalMapDraw.UI;
using UnityEngine;
using UnityEngine.UIElements;

namespace NormalMapDraw.Composition
{
    [RequireComponent(typeof(UIDocument), typeof(ShellProjectPresenter))]
    public sealed class NormalMapDrawApplicationController : MonoBehaviour
    {
        private CancellationTokenSource _lifetime;
        private UIDocument _document;
        private ShellProjectPresenter _presenter;
        private MaterialWorkspaceManager _workspaces;
        private CompressedR16fWorkspaceResidency _residency;
        private ProjectAutosaveCoordinator _autosave;
        private PaintProjectV1 _project;
        private ZipProjectRepository _repository;
        private bool _importing;

        private void Awake()
        {
            _lifetime = new CancellationTokenSource();
            _document = GetComponent<UIDocument>();
            _presenter = GetComponent<ShellProjectPresenter>();
        }

        private void Start()
        {
            _document.rootVisualElement.Q<Button>("nmd-import-pmx")
                ?.RegisterCallback<ClickEvent>(_ => _ = ImportPmxAsync(_lifetime.Token));
            _document.rootVisualElement.Q<Button>("nmd-save-project")
                ?.RegisterCallback<ClickEvent>(_ => _ = SaveProjectAsync(_lifetime.Token));
        }

        public async Task ImportPmxAsync(CancellationToken cancellationToken)
        {
            if (_importing) return;
            if (_workspaces != null)
            {
                ShowWarning(Localize(
                    "请重新启动应用后再导入另一个模型；当前工程会继续自动保存。",
                    "Restart the app before importing another model; the current project remains autosaved."));
                return;
            }
            _importing = true;
            SetLoading(true, Localize("请选择模型目录", "Select the model directory"), 0.05f);
            try
            {
                SafPickResult directory = await SafStorageBridge.RequestDirectoryAsync(cancellationToken);
                if (!directory.IsSuccess) return;
                SetLoading(true, Localize("请选择目录中的 PMX", "Select the PMX inside that directory"), 0.15f);
                SafPickResult pmx = await SafStorageBridge.RequestFileAsync(
                    "application/octet-stream",
                    null,
                    cancellationToken);
                if (!pmx.IsSuccess) return;

                string relativePmxPath = string.IsNullOrWhiteSpace(pmx.DisplayName) ? "model.pmx" : pmx.DisplayName;
                var request = new PmxLoadRequest(
                    directory.Uri,
                    relativePmxPath,
                    (relativePath, token) => OpenModelFileAsync(directory.Uri, pmx, relativePmxPath, relativePath, token));
                SetLoading(true, Localize("正在解析 PMX、材质与骨骼", "Parsing PMX, materials and bones"), 0.3f);
                PmxAsset asset = await new RuntimePmxAssetLoader().LoadAsync(request, cancellationToken);
                SetLoading(true, Localize("正在创建多材质工程", "Creating multi-material project"), 0.8f);

                var project = new PaintProjectV1
                {
                    displayName = string.IsNullOrWhiteSpace(asset.Name) ? Path.GetFileNameWithoutExtension(relativePmxPath) : asset.Name,
                    sourceTreeUri = directory.Uri,
                    relativePmxPath = relativePmxPath,
                    sourcePmxSha256 = asset.SourceSha256,
                };
                foreach (PmxMaterialData material in asset.Materials)
                {
                    project.materialVisibility.Add(new MaterialVisibilityRecord
                    {
                        materialIndex = material.Index,
                        visible = true,
                    });
                }

                DisposeProjectServices();
                string projectRoot = Path.Combine(Application.persistentDataPath, "NormalMapDraw", "Projects", project.projectId);
                string entryRoot = Path.Combine(projectRoot, "entries");
                _residency = new CompressedR16fWorkspaceResidency(entryRoot);
                _workspaces = new MaterialWorkspaceManager(project, _residency);
                var layerEditor = new HeightLayerEditor(_workspaces);
                var repository = new ZipProjectRepository(new ProjectRepositoryOptions
                {
                    EntrySource = new FileSystemProjectEntrySource(entryRoot),
                    CacheRootDirectory = Path.Combine(projectRoot, "loaded"),
                    TemporaryDirectory = Path.Combine(projectRoot, "temp"),
                    RecoveryFilePath = Path.Combine(projectRoot, "recovery.nmdproj"),
                });
                _presenter.Bind(asset, project, _workspaces, layerEditor);
                _project = project;
                _repository = repository;
                var autosaveObject = new GameObject("Project Autosave");
                autosaveObject.transform.SetParent(transform, false);
                _autosave = autosaveObject.AddComponent<ProjectAutosaveCoordinator>();
                _autosave.Initialize(project, repository, _workspaces);
                SetLoading(true, Localize("模型已就绪", "Model ready"), 1f);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
            }
            catch (Exception error)
            {
                Debug.LogException(error);
                ShowWarning(error.Message);
            }
            finally
            {
                _importing = false;
                SetLoading(false, string.Empty, 0f);
            }
        }

        public async Task SaveProjectAsync(CancellationToken cancellationToken)
        {
            if (_project == null || _repository == null)
            {
                ShowWarning(Localize("请先导入 PMX。", "Import a PMX first."));
                return;
            }
            try
            {
                SafPickResult directory = await SafStorageBridge.RequestDirectoryAsync(cancellationToken);
                if (!directory.IsSuccess) return;
                await _workspaces.FlushActiveAsync(cancellationToken);
                string fileName = "NormalMapDraw_" + _project.projectId + "_" + DateTime.UtcNow.Ticks
                    + ProjectSchema.FileExtension;
                using (Stream destination = await SafStorageBridge.CreateWriteAsync(
                    directory.Uri,
                    fileName,
                    "application/zip",
                    overwriteExisting: false,
                    cancellationToken: cancellationToken))
                {
                    await _repository.SaveAsync(_project, destination, cancellationToken);
                }
                Label saveState = _document.rootVisualElement.Q<Label>("nmd-save-state");
                if (saveState != null) saveState.text = Localize("已保存", "Saved");
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
            catch (Exception error)
            {
                Debug.LogException(error);
                ShowWarning(error.Message);
            }
        }

        private static Task<Stream> OpenModelFileAsync(
            string treeUri,
            SafPickResult selectedPmx,
            string selectedRelativePath,
            string requestedRelativePath,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (string.Equals(selectedRelativePath, requestedRelativePath, StringComparison.Ordinal))
            {
                return SafStorageBridge.OpenReadAsync(selectedPmx.Uri, cancellationToken);
            }
            SafDocumentInfo? document = SafStorageBridge.ResolveRelative(treeUri, requestedRelativePath);
            if (!document.HasValue || !document.Value.IsFile)
            {
                throw new FileNotFoundException($"Model-relative file '{requestedRelativePath}' was not found.");
            }
            return SafStorageBridge.OpenReadAsync(document.Value.Uri, cancellationToken);
        }

        private void SetLoading(bool visible, string detail, float progress)
        {
            if (_document == null) return;
            VisualElement root = _document.rootVisualElement;
            root.Q<VisualElement>("nmd-load-overlay")?.EnableInClassList("nmd-overlay--hidden", !visible);
            Label label = root.Q<Label>("nmd-load-detail");
            if (label != null) label.text = detail;
            ProgressBar bar = root.Q<ProgressBar>("nmd-load-progress");
            if (bar != null) bar.value = Mathf.Clamp01(progress);
        }

        private void ShowWarning(string message)
        {
            VisualElement tray = _document.rootVisualElement.Q<VisualElement>("nmd-global-warning-tray");
            Label label = _document.rootVisualElement.Q<Label>("nmd-warning-banner");
            if (label != null) label.text = message;
            if (tray != null) tray.style.display = DisplayStyle.Flex;
        }

        private string Localize(string chinese, string english)
            => GetComponent<NormalMapDrawShellController>().Locale == ShellLocale.SimplifiedChinese ? chinese : english;

        private void DisposeProjectServices()
        {
            if (_autosave != null) Destroy(_autosave.gameObject);
            _autosave = null;
            _workspaces?.Dispose();
            _residency?.Dispose();
            _workspaces = null;
            _residency = null;
            _project = null;
            _repository = null;
        }

        private void OnDestroy()
        {
            _lifetime.Cancel();
            _lifetime.Dispose();
            DisposeProjectServices();
            SafStorageBridge.Shutdown();
        }
    }
}
