using NUnit.Framework;
using NormalMapDraw.Pmx.Textures;
using UnityEngine;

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

        [Test]
        public void LegacyDecoderReadsBottomUp24BitBmp()
        {
            byte[] bmp = new byte[58];
            bmp[0] = (byte)'B';
            bmp[1] = (byte)'M';
            WriteInt32(bmp, 2, bmp.Length);
            WriteInt32(bmp, 10, 54);
            WriteInt32(bmp, 14, 40);
            WriteInt32(bmp, 18, 1);
            WriteInt32(bmp, 22, 1);
            bmp[26] = 1;
            bmp[28] = 24;
            bmp[54] = 3;
            bmp[55] = 2;
            bmp[56] = 1;
            var decoder = new LegacyTextureDecoder();

            Texture2D texture = decoder.Decode(bmp, new TextureDecodeOptions { MakeNoLongerReadable = false });
            try
            {
                Color color = texture.GetPixel(0, 0);
                Assert.That(color.r, Is.EqualTo(1f / 255f).Within(0.001f));
                Assert.That(color.g, Is.EqualTo(2f / 255f).Within(0.001f));
                Assert.That(color.b, Is.EqualTo(3f / 255f).Within(0.001f));
            }
            finally
            {
                Object.DestroyImmediate(texture);
            }
        }

        private static void WriteInt32(byte[] data, int offset, int value)
        {
            data[offset] = (byte)value;
            data[offset + 1] = (byte)(value >> 8);
            data[offset + 2] = (byte)(value >> 16);
            data[offset + 3] = (byte)(value >> 24);
        }
    }
}
