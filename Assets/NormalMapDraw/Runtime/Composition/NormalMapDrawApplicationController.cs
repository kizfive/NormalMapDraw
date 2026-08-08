using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using NormalMapDraw.App;
using NormalMapDraw.Core;
using NormalMapDraw.Export.Maps;
using NormalMapDraw.Painting;
using NormalMapDraw.Painting.Input;
using NormalMapDraw.Painting.Projection;
using NormalMapDraw.Painting.Projection.Gpu;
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
        private PmxSceneView _sceneView;
        [SerializeField] private ComputeShader heightCompositorShader;
        [SerializeField] private ComputeShader projectedHeightShader;
        [SerializeField] private Shader pmxPreviewShader;
        [SerializeField] private Shader uvSurfaceBakeShader;
        private ComputeHeightLayerCompositor _compositor;
        private UvSurfaceMapBaker _surfaceBaker;
        private ActiveLayerProjectionResourceProvider _projectionResources;
        private ProjectionInputBinding _inputBinding;
        private PmxAsset _asset;
        private MultiMaterialMapExporter _exporter;
        private PaintingInputRouter _inputRouter;

        public void ConfigureShaders(
            ComputeShader heightCompositor,
            ComputeShader projectedHeight,
            Shader pmxPreview,
            Shader uvSurfaceBake)
        {
            heightCompositorShader = heightCompositor;
            projectedHeightShader = projectedHeight;
            pmxPreviewShader = pmxPreview;
            uvSurfaceBakeShader = uvSurfaceBake;
        }

        private void Awake()
        {
            _lifetime = new CancellationTokenSource();
            _document = GetComponent<UIDocument>();
            _presenter = GetComponent<ShellProjectPresenter>();
            _presenter.MaterialVisibilityChanged += OnMaterialVisibilityChanged;
            _inputRouter = GetComponent<PaintingInputRouter>();
            _inputRouter.ViewGestureChanged += OnViewGesture;
        }

        private void Start()
        {
            Toggle fingerPaint = _document.rootVisualElement.Q<Toggle>("nmd-finger-paint-toggle");
            if (fingerPaint != null)
            {
                _inputRouter.FingerPaintingEnabled = fingerPaint.value;
                fingerPaint.RegisterValueChangedCallback(evt => _inputRouter.FingerPaintingEnabled = evt.newValue);
            }
            _document.rootVisualElement.Q<Button>("nmd-import-pmx")
                ?.RegisterCallback<ClickEvent>(_ => _ = ImportPmxAsync(_lifetime.Token));
            _document.rootVisualElement.Q<Button>("nmd-save-project")
                ?.RegisterCallback<ClickEvent>(_ => _ = SaveProjectAsync(_lifetime.Token));
            _document.rootVisualElement.Q<Button>("nmd-export-maps")
                ?.RegisterCallback<ClickEvent>(_ => _ = ExportMapsAsync(_lifetime.Token));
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
                _asset = asset;
                _sceneView = GetComponent<PmxSceneView>() ?? gameObject.AddComponent<PmxSceneView>();
                _sceneView.Build(asset, pmxPreviewShader);
                VisualElement placeholder = _document.rootVisualElement.Q<VisualElement>("nmd-model-placeholder");
                if (placeholder != null) placeholder.style.display = DisplayStyle.None;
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
                _workspaces.ActiveMaterialChanged += ConfigurePaintingForMaterial;
                var layerEditor = new HeightLayerEditor(
                    _workspaces,
                    layerAdded: (materialIndex, layer) =>
                    {
                        if (_workspaces.ActiveMaterialIndex != materialIndex) return;
                        _residency.AddResidentLayer(_workspaces.GetRecord(materialIndex), layer);
                        ConfigurePaintingForMaterial(materialIndex);
                    });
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
                _exporter = new MultiMaterialMapExporter(new RenderTextureExportMapSource(
                    async (workspace, token) =>
                    {
                        if (_workspaces.ActiveMaterialIndex != workspace.materialIndex)
                            await _workspaces.SwitchAsync(workspace.materialIndex, token);
                        return new RenderTextureExportInput(
                            _compositor.CompositeNormal,
                            _compositor.CompositeHeight,
                            !string.IsNullOrWhiteSpace(workspace.baseNormalEntry));
                    }));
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

        private void ConfigurePaintingForMaterial(int materialIndex)
        {
            DisposePainting();
            if (heightCompositorShader == null || projectedHeightShader == null)
                throw new InvalidOperationException("Painting compute shaders were not assigned by the project build configuration.");
            MaterialWorkspaceRecord workspace = _workspaces.GetRecord(materialIndex);
            PmxMeshSection section = FindSection(materialIndex);
            Mesh mesh = _sceneView.GetMesh(materialIndex);
            _surfaceBaker = new UvSurfaceMapBaker(uvSurfaceBakeShader);
            _surfaceBaker.Bake(mesh, workspace.canvasWidth, workspace.canvasHeight);
            _compositor = new ComputeHeightLayerCompositor(
                heightCompositorShader,
                workspace.canvasWidth,
                workspace.canvasHeight)
            {
                NormalStrength = workspace.preview.normalStrength,
            };
            var layerBindings = new System.Collections.Generic.List<HeightLayerBinding>();
            foreach (HeightLayerRecord layer in workspace.layers)
            {
                if (_residency.ActiveLayers.TryGetValue(layer.layerId, out RenderTexture texture))
                    layerBindings.Add(new HeightLayerBinding(texture, layer.visible, layer.opacity, layer.heightScale, layer.inverted));
            }
            _compositor.SetLayers(layerBindings);
            _compositor.RecomposeAllAsync(CancellationToken.None).GetAwaiter().GetResult();
            _sceneView.SetPaintMaps(materialIndex, _compositor.CompositeNormal, _compositor.CompositeHeight);
            _projectionResources = new ActiveLayerProjectionResourceProvider(
                _residency,
                _compositor,
                _surfaceBaker,
                () => workspace.layers.Count == 0 ? string.Empty : workspace.layers[workspace.layers.Count - 1].layerId);
            var backend = new GpuProjectionDispatchBackend(
                projectedHeightShader,
                _sceneView,
                new PmxUvTileIndex(section, workspace.canvasWidth, workspace.canvasHeight),
                _projectionResources);
            var painter = new ProjectionPainter(backend, _workspaces, _presenter);
            _inputBinding = new ProjectionInputBinding(GetComponent<PaintingInputRouter>(), painter, _workspaces);
        }

        private PmxMeshSection FindSection(int materialIndex)
        {
            foreach (PmxMeshSection section in _asset.MeshSections)
                if (section.MaterialIndex == materialIndex) return section;
            throw new InvalidOperationException($"PMX section for material {materialIndex} was not found.");
        }

        private void OnMaterialVisibilityChanged(int materialIndex, bool visible)
            => _sceneView?.SetMaterialVisible(materialIndex, visible);

        private void OnViewGesture(ViewGesture gesture) => _sceneView?.ApplyViewGesture(gesture);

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

        public async Task ExportMapsAsync(CancellationToken cancellationToken)
        {
            if (_project == null || _exporter == null)
            {
                ShowWarning(Localize("请先导入并绘制 PMX。", "Import and paint a PMX first."));
                return;
            }
            try
            {
                await _workspaces.FlushActiveAsync(cancellationToken);
                var requests = new System.Collections.Generic.List<MaterialExportRequest>();
                foreach (MaterialWorkspaceRecord workspace in _project.materialWorkspaces)
                {
                    bool hasData = false;
                    foreach (HeightLayerRecord layer in workspace.layers)
                        if (!string.IsNullOrWhiteSpace(layer.dataEntry)) { hasData = true; break; }
                    if (!hasData) continue;
                    requests.Add(new MaterialExportRequest
                    {
                        Workspace = workspace,
                        Convention = NormalConvention.OpenGlPositiveY,
                    });
                }
                if (requests.Count == 0)
                {
                    ShowWarning(Localize("没有可导出的材质。", "No painted materials are available for export."));
                    return;
                }
                SafPickResult output = await SafStorageBridge.RequestDirectoryAsync(cancellationToken);
                if (!output.IsSuccess) return;
                ExportResult result = await _exporter.ExportAsync(
                    _project,
                    requests,
                    (fileName, token) => SafStorageBridge.CreateWriteAsync(
                        output.Uri,
                        fileName,
                        MimeTypeFor(fileName),
                        overwriteExisting: false,
                        cancellationToken: token),
                    cancellationToken);
                if (result.Warnings.Count > 0) ShowWarning(string.Join(Environment.NewLine, result.Warnings));
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
            catch (Exception error) { Debug.LogException(error); ShowWarning(error.Message); }
        }

        private static string MimeTypeFor(string fileName)
            => fileName.EndsWith(".png", StringComparison.OrdinalIgnoreCase)
                ? "image/png"
                : fileName.EndsWith(".json", StringComparison.OrdinalIgnoreCase)
                    ? "application/json"
                    : "text/plain";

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
            DisposePainting();
            if (_autosave != null) Destroy(_autosave.gameObject);
            _autosave = null;
            _workspaces?.Dispose();
            _residency?.Dispose();
            _workspaces = null;
            _residency = null;
            _project = null;
            _repository = null;
            _exporter = null;
        }

        private void DisposePainting()
        {
            _inputBinding?.Dispose(); _inputBinding = null;
            _projectionResources?.Dispose(); _projectionResources = null;
            _surfaceBaker?.Dispose(); _surfaceBaker = null;
            _compositor?.Dispose(); _compositor = null;
        }

        private void OnDestroy()
        {
            _lifetime.Cancel();
            _presenter.MaterialVisibilityChanged -= OnMaterialVisibilityChanged;
            _inputRouter.ViewGestureChanged -= OnViewGesture;
            _lifetime.Dispose();
            DisposeProjectServices();
            SafStorageBridge.Shutdown();
        }
    }
}
