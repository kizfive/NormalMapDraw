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

        [Test]
        public void ValidatorRejectsDuplicateMaterialWorkspaces()
        {
            var project = new PaintProjectV1();
            project.materialWorkspaces.Add(new MaterialWorkspaceRecord { materialIndex = 3 });
            project.materialWorkspaces.Add(new MaterialWorkspaceRecord { materialIndex = 3 });

            var errors = ProjectSchemaValidator.Validate(project);

            Assert.That(errors, Has.Some.Contains("Duplicate material workspace"));
        }

        [Test]
        public void CompatibilityValidatorRejectsChangedPmxOrUvTopology()
        {
            var project = new PaintProjectV1 { sourcePmxSha256 = "old" };
            project.materialWorkspaces.Add(new MaterialWorkspaceRecord
            {
                materialIndex = 2,
                uvSignature = "old-uv",
            });
            var asset = new PmxAsset
            {
                SourceSha256 = "new",
                MeshSections = new[]
                {
                    new PmxMeshSection { MaterialIndex = 2, UvSignature = "new-uv" },
                },
            };

            var errors = ProjectCompatibilityValidator.Validate(project, asset);

            Assert.That(errors, Has.Some.Contains("SHA-256"));
            Assert.That(errors, Has.Some.Contains("UV topology changed"));
        }
    }
}
