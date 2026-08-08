using NUnit.Framework;
using NormalMapDraw.Core;

namespace NormalMapDraw.Tests
{
    public sealed class ProjectSchemaTests
    {
        [Test]
        public void NewProjectUsesCurrentSchemaAndNoActiveMaterial()
        {
            var project = new PaintProjectV1();

            Assert.That(project.schemaVersion, Is.EqualTo(ProjectSchema.CurrentVersion));
            Assert.That(project.activeMaterialIndex, Is.EqualTo(-1));
            Assert.That(project.materialWorkspaces, Is.Empty);
        }

        [Test]
        public void MaterialWorkspacesKeepIndependentCanvasSettings()
        {
            var project = new PaintProjectV1();
            project.materialWorkspaces.Add(new MaterialWorkspaceRecord
            {
                materialIndex = 0,
                canvasWidth = 1024,
                canvasHeight = 1024,
            });
            project.materialWorkspaces.Add(new MaterialWorkspaceRecord
            {
                materialIndex = 1,
                canvasWidth = 4096,
                canvasHeight = 2048,
            });

            Assert.That(project.materialWorkspaces[0].canvasWidth, Is.EqualTo(1024));
            Assert.That(project.materialWorkspaces[1].canvasWidth, Is.EqualTo(4096));
            Assert.That(project.materialWorkspaces[1].canvasHeight, Is.EqualTo(2048));
        }
    }
}

