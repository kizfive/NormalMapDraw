using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using NormalMapDraw.Core;
using NormalMapDraw.Projects.Repository;

namespace NormalMapDraw.Tests.Projects
{
    public sealed class ZipProjectRepositoryTests
    {
        private string _root;

        [SetUp]
        public void SetUp()
        {
            _root = Path.Combine(Path.GetTempPath(), "NormalMapDrawTests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_root);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(_root)) Directory.Delete(_root, true);
        }

        [Test]
        public async Task RoundTripPreservesManifestAndReferencedLayerPayload()
        {
            string entries = Path.Combine(_root, "entries");
            Directory.CreateDirectory(Path.Combine(entries, "materials", "3"));
            const string entryName = "materials/3/height-layer.r16f";
            byte[] payload = Encoding.ASCII.GetBytes("signed-r16f-fixture");
            File.WriteAllBytes(Path.Combine(entries, "materials", "3", "height-layer.r16f"), payload);
            PaintProjectV1 project = CreateProject(entryName);
            var options = new ProjectRepositoryOptions
            {
                EntrySource = new FileSystemProjectEntrySource(entries),
                CacheRootDirectory = Path.Combine(_root, "cache"),
                TemporaryDirectory = Path.Combine(_root, "temp"),
                RecoveryFilePath = Path.Combine(_root, "recovery", "recovery.nmdproj"),
            };
            var repository = new ZipProjectRepository(options);
            using var archive = new MemoryStream();

            await repository.SaveAsync(project, archive, CancellationToken.None);
            archive.Position = 0;
            PaintProjectV1 loaded = await repository.LoadAsync(archive, CancellationToken.None);

            Assert.That(loaded.projectId, Is.EqualTo(project.projectId));
            Assert.That(loaded.materialWorkspaces[0].layers[0].dataEntry, Is.EqualTo(entryName));
            string extracted = repository.GetExtractedEntryPath(project.projectId, entryName);
            CollectionAssert.AreEqual(payload, File.ReadAllBytes(extracted));
        }

        [Test]
        public void SavingReferencedPayloadWithoutEntrySourceFailsBeforeWritingDestination()
        {
            PaintProjectV1 project = CreateProject("materials/0/missing.r16f");
            var repository = new ZipProjectRepository(new ProjectRepositoryOptions
            {
                CacheRootDirectory = Path.Combine(_root, "cache"),
                TemporaryDirectory = Path.Combine(_root, "temp"),
                RecoveryFilePath = Path.Combine(_root, "recovery", "recovery.nmdproj"),
            });
            using var destination = new MemoryStream();

            ProjectRepositoryException error = Assert.ThrowsAsync<ProjectRepositoryException>(async () =>
                await repository.SaveAsync(project, destination, CancellationToken.None));

            Assert.That(error.Error, Is.EqualTo(ProjectRepositoryError.EntrySourceMissing));
            Assert.That(destination.Length, Is.Zero);
        }

        private static PaintProjectV1 CreateProject(string dataEntry)
        {
            var project = new PaintProjectV1 { displayName = "Round trip" };
            project.materialWorkspaces.Add(new MaterialWorkspaceRecord
            {
                materialIndex = 3,
                materialName = "服",
                uvSignature = "fixture",
                canvasWidth = 1024,
                canvasHeight = 1024,
                layers =
                {
                    new HeightLayerRecord { name = "Seams", dataEntry = dataEntry },
                },
            });
            project.activeMaterialIndex = 3;
            return project;
        }
    }
}
