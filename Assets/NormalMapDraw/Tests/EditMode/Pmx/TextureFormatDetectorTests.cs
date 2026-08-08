using NUnit.Framework;
using NormalMapDraw.Pmx.Textures;

namespace NormalMapDraw.Tests.Pmx
{
    public sealed class TextureFormatDetectorTests
    {
        [Test]
        public void DetectsFormatsFromContentRatherThanExtension()
        {
            Assert.That(TextureFormatDetector.Detect(new byte[]
            {
                0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A,
            }), Is.EqualTo(TextureFormatKind.Png));
            Assert.That(TextureFormatDetector.Detect(new byte[] { 0xFF, 0xD8, 0xFF, 0xE0 }),
                Is.EqualTo(TextureFormatKind.Jpeg));
            Assert.That(TextureFormatDetector.Detect(new byte[] { (byte)'B', (byte)'M', 0, 0 }),
                Is.EqualTo(TextureFormatKind.Bmp));
            Assert.That(TextureFormatDetector.Detect(new byte[] { 0x76, 0x2F, 0x31, 0x01 }),
                Is.EqualTo(TextureFormatKind.OpenExr));
        }

        [Test]
        public void RejectsUnknownShortPayload()
        {
            Assert.That(TextureFormatDetector.Detect(new byte[] { 1, 2, 3 }),
                Is.EqualTo(TextureFormatKind.Unknown));
        }
    }
}

