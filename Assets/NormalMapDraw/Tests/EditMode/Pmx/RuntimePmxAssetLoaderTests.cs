using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using NormalMapDraw.Core;
using NormalMapDraw.Pmx.Parsing;

namespace NormalMapDraw.Tests.Pmx
{
    public sealed class RuntimePmxAssetLoaderTests
    {
        [Test]
        public async Task LoadsMinimalPmx20Stream()
        {
            byte[] bytes = CreateMinimalPmx20();
            var request = new PmxLoadRequest(
                "test://model",
                "model.pmx",
                (_, _) => Task.FromResult<Stream>(new MemoryStream(bytes, false)));

            PmxAsset asset = await new RuntimePmxAssetLoader().LoadAsync(request, CancellationToken.None);

            Assert.That(asset.Materials, Is.Empty);
            Assert.That(asset.Bones, Is.Empty);
            Assert.That(asset.MeshSections, Is.Empty);
            Assert.That(asset.SourceSha256, Has.Length.EqualTo(64));
        }

        [Test]
        public void RejectsInvalidSignatureWithTypedException()
        {
            byte[] bytes = CreateMinimalPmx20();
            bytes[0] = (byte)'B';
            var request = new PmxLoadRequest(
                "test://model",
                "model.pmx",
                (_, _) => Task.FromResult<Stream>(new MemoryStream(bytes, false)));

            Assert.ThrowsAsync<PmxParseException>(async () =>
                await new RuntimePmxAssetLoader().LoadAsync(request, CancellationToken.None));
        }

        [Test]
        public void RejectsStreamBeyondConfiguredFileBudget()
        {
            byte[] bytes = CreateMinimalPmx20();
            var limits = new PmxParseLimits
            {
                MaxFileBytes = 32,
                MaxTotalStringBytes = 16,
                MaxStringBytes = 8,
            };
            var request = new PmxLoadRequest(
                "test://model",
                "model.pmx",
                (_, _) => Task.FromResult<Stream>(new MemoryStream(bytes, false)));

            Assert.ThrowsAsync<PmxParseException>(async () =>
                await new RuntimePmxAssetLoader(limits).LoadAsync(request, CancellationToken.None));
        }

        [Test]
        public void LimitsRejectNonPositiveWarningBudget()
        {
            Assert.Throws<System.ArgumentException>(() => new PmxParseLimits { MaxWarnings = 0 }.Validate());
        }

        private static byte[] CreateMinimalPmx20()
        {
            using var output = new MemoryStream();
            using var writer = new BinaryWriter(output, Encoding.UTF8, true);
            writer.Write(new[] { (byte)'P', (byte)'M', (byte)'X', (byte)' ' });
            writer.Write(2.0f);
            writer.Write((byte)8);
            writer.Write((byte)1); // UTF-8
            writer.Write((byte)0); // additional UV count
            writer.Write((byte)1); // vertex index size
            writer.Write((byte)1); // texture index size
            writer.Write((byte)1); // material index size
            writer.Write((byte)1); // bone index size
            writer.Write((byte)1); // morph index size
            writer.Write((byte)1); // rigid body index size
            for (int i = 0; i < 4; i++)
            {
                writer.Write(0); // model name/comment text byte length
            }

            for (int section = 0; section < 9; section++)
            {
                writer.Write(0); // vertices through joints
            }

            writer.Flush();
            return output.ToArray();
        }
    }
}
