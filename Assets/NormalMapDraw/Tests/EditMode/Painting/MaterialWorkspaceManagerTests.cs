using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using NormalMapDraw.Core;
using NormalMapDraw.Painting;

namespace NormalMapDraw.Tests.Painting
{
    public sealed class MaterialWorkspaceManagerTests
    {
        [Test]
        public async Task SwitchingMaterialsFlushesBeforeLoadingAndPreservesRecords()
        {
            var project = new PaintProjectV1();
            var residency = new RecordingResidency();
            using var manager = new MaterialWorkspaceManager(project, residency);

            MaterialWorkspaceRecord first = await manager.CreateAsync(2, 1024, 1024, CancellationToken.None);
            first.layers[0].name = "Cloth seams";
            await manager.CreateAsync(7, 2048, 2048, CancellationToken.None);
            await manager.SwitchAsync(2, CancellationToken.None);

            Assert.That(manager.ActiveMaterialIndex, Is.EqualTo(2));
            Assert.That(manager.State, Is.EqualTo(WorkspaceLoadState.Ready));
            Assert.That(manager.GetRecord(2).layers[0].name, Is.EqualTo("Cloth seams"));
            Assert.That(manager.GetRecord(7).canvasWidth, Is.EqualTo(2048));
            CollectionAssert.Contains(residency.Events, "save:2");
            CollectionAssert.Contains(residency.Events, "load:7");
        }

        [Test]
        public void GlobalUndoBudgetEvictsOldestAcrossMaterials()
        {
            var released = new List<int>();
            var budget = new GlobalUndoBudget(capacityBytes: 10, stepLimit: 50);
            budget.Push(4, "a", 6, () => { }, () => released.Add(4));
            budget.Push(9, "b", 6, () => { }, () => released.Add(9));

            Assert.That(budget.Count, Is.EqualTo(1));
            Assert.That(budget.UsedBytes, Is.EqualTo(6));
            CollectionAssert.AreEqual(new[] { 4 }, released);
        }

        [Test]
        public async Task LayerEditorKeepsIndependentEightLayerLimits()
        {
            var project = new PaintProjectV1();
            using var manager = new MaterialWorkspaceManager(project);
            await manager.CreateAsync(1, 1024, 1024, CancellationToken.None);
            await manager.CreateAsync(2, 2048, 2048, CancellationToken.None);
            var editor = new HeightLayerEditor(manager);
            for (int index = 1; index < ProjectSchema.MaxLayersPerMaterial; index++)
            {
                editor.Add(1, $"Layer {index + 1}");
            }

            Assert.Throws<System.InvalidOperationException>(() => editor.Add(1, "Too many"));
            Assert.That(editor.GetLayers(2).Count, Is.EqualTo(1));
            HeightLayerRecord secondMaterialLayer = editor.Add(2, "Detail");
            editor.SetOpacity(2, secondMaterialLayer.layerId, 0.25f);
            Assert.That(editor.GetLayers(2)[1].opacity, Is.EqualTo(0.25f));
        }

        private sealed class RecordingResidency : IMaterialWorkspaceResidency
        {
            public List<string> Events { get; } = new();

            public Task SaveDirtyTilesAsync(MaterialWorkspaceRecord workspace, CancellationToken cancellationToken)
            {
                Events.Add($"save:{workspace.materialIndex}");
                return Task.CompletedTask;
            }

            public Task LoadAsync(MaterialWorkspaceRecord workspace, CancellationToken cancellationToken)
            {
                Events.Add($"load:{workspace.materialIndex}");
                return Task.CompletedTask;
            }

            public Task UnloadAsync(MaterialWorkspaceRecord workspace, CancellationToken cancellationToken)
            {
                Events.Add($"unload:{workspace.materialIndex}");
                return Task.CompletedTask;
            }
        }
    }
}
