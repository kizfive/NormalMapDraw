using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using NormalMapDraw.Core;
using NormalMapDraw.Painting.Projection;
using UnityEngine;
using UnityEngine.UIElements;

namespace NormalMapDraw.UI
{
    [RequireComponent(typeof(UIDocument), typeof(NormalMapDrawShellController))]
    public sealed class ShellProjectPresenter : MonoBehaviour, IProjectionPaintingGates
    {
        private readonly CancellationTokenSource _lifetime = new();
        private UIDocument _document;
        private NormalMapDrawShellController _shellController;
        private PmxAsset _asset;
        private PaintProjectV1 _project;
        private IMaterialWorkspaceManager _workspaces;
        private IHeightLayerEditor _layers;
        private bool _poseStable = true;

        public event Action<Exception> OperationFailed;
        public event Action<int, bool> MaterialVisibilityChanged;

        private void Awake()
        {
            _document = GetComponent<UIDocument>();
            _shellController = GetComponent<NormalMapDrawShellController>();
        }

        public void Bind(
            PmxAsset asset,
            PaintProjectV1 project,
            IMaterialWorkspaceManager workspaces,
            IHeightLayerEditor layers)
        {
            _asset = asset ?? throw new ArgumentNullException(nameof(asset));
            _project = project ?? throw new ArgumentNullException(nameof(project));
            ProjectCompatibilityValidator.ThrowIfIncompatible(project, asset);
            _workspaces = workspaces ?? throw new ArgumentNullException(nameof(workspaces));
            _layers = layers ?? throw new ArgumentNullException(nameof(layers));
            BindStaticActions();
            Refresh();
        }

        public void SetPoseStable(bool stable)
        {
            _poseStable = stable;
            UpdatePaintBlockOverlay();
        }

        public bool IsPoseStable() => _poseStable;

        public bool IsActiveMaterialVisible(int materialIndex)
            => GetVisibility(materialIndex, create: false)?.visible ?? true;

        public void Refresh()
        {
            if (_asset == null || _document == null) return;
            VisualElement root = _document.rootVisualElement;
            root.Q<Label>("nmd-project-name").text = _project.displayName;
            root.Q<Label>("nmd-material-count").text = Localize(
                $"{_asset.Materials.Count} 个材质",
                $"{_asset.Materials.Count} materials");
            RebuildMaterials(root);
            RebuildLayers(root);
            UpdatePaintBlockOverlay();
        }

        private void BindStaticActions()
        {
            VisualElement root = _document.rootVisualElement;
            Button addLayer = root.Q<Button>("nmd-add-layer");
            addLayer?.RegisterCallback<ClickEvent>(_ =>
            {
                if (_workspaces.ActiveMaterialIndex < 0) return;
                try
                {
                    _layers.Add(_workspaces.ActiveMaterialIndex, Localize("新图层", "New layer"));
                    Refresh();
                }
                catch (Exception error) { Report(error); }
            });
            BindBrushTool(root, "nmd-tool-raise", BrushTool.Raise);
            BindBrushTool(root, "nmd-tool-lower", BrushTool.Lower);
            BindBrushTool(root, "nmd-tool-blur", BrushTool.Blur);
            BindBrushTool(root, "nmd-tool-erase", BrushTool.Erase);
            BindBrushTool(root, "nmd-tool-stamp", BrushTool.Stamp);
            root.Q<Toggle>("nmd-pressure-size")?.RegisterValueChangedCallback(evt => UpdateBrush(brush => brush.pressureAffectsSize = evt.newValue));
            root.Q<Toggle>("nmd-pressure-strength")?.RegisterValueChangedCallback(evt => UpdateBrush(brush => brush.pressureAffectsStrength = evt.newValue));
            root.Q<Toggle>("nmd-x-mirror-toggle")?.RegisterValueChangedCallback(evt => UpdateBrush(brush => brush.mirrorLocalX = evt.newValue));
        }

        private void BindBrushTool(VisualElement root, string buttonName, BrushTool tool)
            => root.Q<Button>(buttonName)?.RegisterCallback<ClickEvent>(_ => UpdateBrush(brush => brush.tool = tool));

        private void UpdateBrush(Action<BrushSettingsRecord> update)
        {
            if (_workspaces == null || _workspaces.ActiveMaterialIndex < 0) return;
            update(_workspaces.GetRecord(_workspaces.ActiveMaterialIndex).brush);
        }

        private void RebuildMaterials(VisualElement root)
        {
            ScrollView list = root.Q<ScrollView>("nmd-material-list");
            if (list == null) return;
            RemoveGeneratedRows(list.contentContainer, "nmd-generated-material-row");
            root.Q<VisualElement>("nmd-material-list-empty").style.display =
                _asset.Materials.Count == 0 ? DisplayStyle.Flex : DisplayStyle.None;
            foreach (PmxMaterialData material in _asset.Materials)
            {
                VisualElement row = CreateMaterialRow(material);
                list.Add(row);
            }
        }

        private VisualElement CreateMaterialRow(PmxMaterialData material)
        {
            var row = new VisualElement { name = $"nmd-material-row-{material.Index}" };
            row.AddToClassList("nmd-material-row");
            row.AddToClassList("nmd-generated-material-row");
            if (material.Index == _workspaces.ActiveMaterialIndex) row.AddToClassList("nmd-row--selected");
            row.Add(new Label(material.Index.ToString()) { name = "nmd-material-index" }.WithClass("nmd-material-index"));

            var names = new VisualElement().WithClass("nmd-material-name-block");
            names.Add(new Label(string.IsNullOrWhiteSpace(material.Name) ? Localize("未命名", "Unnamed") : material.Name)
                .WithClass("nmd-material-name"));
            names.Add(new Label(material.NameEnglish ?? string.Empty).WithClass("nmd-material-name-en"));
            row.Add(names);

            var chips = new VisualElement().WithClass("nmd-chip-stack");
            if (!string.IsNullOrWhiteSpace(material.BaseTexturePath)) chips.Add(new Label("BASE").WithClass("nmd-asset-chip"));
            if (material.SphereMode != SphereTextureMode.Disabled)
            {
                chips.Add(new Label(material.SphereMode == SphereTextureMode.Add ? "SPA" : "SPH")
                    .WithClasses("nmd-asset-chip", "nmd-asset-chip--sphere"));
            }
            row.Add(chips);

            var state = new VisualElement().WithClass("nmd-material-state-block");
            MaterialVisibilityRecord visibility = GetVisibility(material.Index, create: true);
            var visible = new Label(visibility.visible ? "●" : "○").WithClass("nmd-visibility-glyph");
            visible.RegisterCallback<PointerUpEvent>(evt =>
            {
                visibility.visible = !visibility.visible;
                MaterialVisibilityChanged?.Invoke(material.Index, visibility.visible);
                evt.StopPropagation();
                Refresh();
            });
            state.Add(visible);
            bool painted = HasWorkspace(material.Index);
            state.Add(new Label(painted ? Localize("已绘制", "Painted") : Localize("未绘制", "Empty"))
                .WithClass("nmd-paint-state"));
            row.Add(state);
            row.RegisterCallback<PointerUpEvent>(_ => _ = SelectMaterialAsync(material.Index));
            return row;
        }

        private void RebuildLayers(VisualElement root)
        {
            VisualElement list = root.Q<VisualElement>("nmd-layer-list");
            if (list == null) return;
            RemoveGeneratedRows(list, "nmd-generated-layer-row");
            int active = _workspaces?.ActiveMaterialIndex ?? -1;
            IReadOnlyList<HeightLayerRecord> records = active >= 0 && HasWorkspace(active)
                ? _layers.GetLayers(active)
                : Array.Empty<HeightLayerRecord>();
            root.Q<Label>("nmd-layer-count").text = $"{records.Count} / {ProjectSchema.MaxLayersPerMaterial}";
            root.Q<VisualElement>("nmd-layer-list-empty").style.display = records.Count == 0 ? DisplayStyle.Flex : DisplayStyle.None;
            foreach (HeightLayerRecord layer in records)
            {
                var row = new VisualElement().WithClasses("nmd-layer-row", "nmd-generated-layer-row");
                row.Add(new Label("⋮⋮").WithClass("nmd-drag-handle"));
                row.Add(new Label(layer.visible ? "●" : "○").WithClass("nmd-visibility-glyph"));
                row.Add(new VisualElement().WithClass("nmd-layer-swatch"));
                var copy = new VisualElement().WithClass("nmd-layer-copy");
                copy.Add(new Label(layer.name).WithClass("nmd-layer-name"));
                copy.Add(new Label(Localize("高度", "Height")).WithClass("nmd-layer-subtitle"));
                row.Add(copy);
                row.Add(new Label($"{Mathf.RoundToInt(layer.opacity * 100f)}%").WithClass("nmd-layer-value"));
                list.Add(row);
            }
        }

        private async Task SelectMaterialAsync(int materialIndex)
        {
            if (_workspaces.State == WorkspaceLoadState.Loading || _workspaces.State == WorkspaceLoadState.Saving) return;
            try
            {
                if (!HasWorkspace(materialIndex))
                {
                    MaterialWorkspaceRecord created = await _workspaces.CreateAsync(
                        materialIndex,
                        2048,
                        2048,
                        _lifetime.Token);
                    PopulateWorkspaceIdentity(created, materialIndex);
                }
                else
                {
                    await _workspaces.SwitchAsync(materialIndex, _lifetime.Token);
                }
                Refresh();
            }
            catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
            catch (Exception error) { Report(error); }
        }

        private void UpdatePaintBlockOverlay()
        {
            if (_document == null || _workspaces == null) return;
            bool blocked = !_poseStable || _workspaces.State != WorkspaceLoadState.Ready
                || (_workspaces.ActiveMaterialIndex >= 0 && !IsActiveMaterialVisible(_workspaces.ActiveMaterialIndex));
            VisualElement overlay = _document.rootVisualElement.Q<VisualElement>("nmd-paint-block-overlay");
            overlay?.EnableInClassList("nmd-overlay--hidden", !blocked);
        }

        private MaterialVisibilityRecord GetVisibility(int materialIndex, bool create)
        {
            for (int index = 0; index < _project.materialVisibility.Count; index++)
            {
                if (_project.materialVisibility[index].materialIndex == materialIndex) return _project.materialVisibility[index];
            }
            if (!create) return null;
            var record = new MaterialVisibilityRecord { materialIndex = materialIndex, visible = true };
            _project.materialVisibility.Add(record);
            return record;
        }

        private bool HasWorkspace(int materialIndex)
        {
            try { _workspaces.GetRecord(materialIndex); return true; }
            catch (KeyNotFoundException) { return false; }
        }

        private void PopulateWorkspaceIdentity(MaterialWorkspaceRecord workspace, int materialIndex)
        {
            for (int index = 0; index < _asset.Materials.Count; index++)
            {
                PmxMaterialData material = _asset.Materials[index];
                if (material.Index != materialIndex) continue;
                workspace.materialName = material.Name ?? string.Empty;
                workspace.materialNameEnglish = material.NameEnglish ?? string.Empty;
                workspace.surfaceIndexStart = material.SurfaceIndexStart;
                workspace.surfaceIndexCount = material.SurfaceIndexCount;
                break;
            }
            for (int index = 0; index < _asset.MeshSections.Count; index++)
            {
                PmxMeshSection section = _asset.MeshSections[index];
                if (section.MaterialIndex == materialIndex)
                {
                    workspace.uvSignature = section.UvSignature ?? string.Empty;
                    break;
                }
            }
        }

        private string Localize(string chinese, string english)
            => _shellController.Locale == ShellLocale.SimplifiedChinese ? chinese : english;

        private void Report(Exception error)
        {
            OperationFailed?.Invoke(error);
            Debug.LogException(error);
        }

        private static void RemoveGeneratedRows(VisualElement parent, string className)
        {
            var remove = new List<VisualElement>();
            parent.Query<VisualElement>(className: className).ForEach(remove.Add);
            foreach (VisualElement element in remove) element.RemoveFromHierarchy();
        }

        private void OnDestroy()
        {
            _lifetime.Cancel();
            _lifetime.Dispose();
        }
    }

    internal static class ShellElementExtensions
    {
        public static T WithClass<T>(this T element, string className) where T : VisualElement
        {
            element.AddToClassList(className);
            return element;
        }

        public static T WithClasses<T>(this T element, params string[] classes) where T : VisualElement
        {
            foreach (string className in classes) element.AddToClassList(className);
            return element;
        }
    }
}
