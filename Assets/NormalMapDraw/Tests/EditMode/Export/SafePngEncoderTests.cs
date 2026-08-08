using System.IO;
using System.Threading;
using NUnit.Framework;
using NormalMapDraw.Export.Maps;

namespace NormalMapDraw.Tests.Export
{
    public sealed class SafePngEncoderTests
    {
        [Test]
        public void WritesTrueSixteenBitGrayscaleIhdr()
        {
            using var output = new MemoryStream();
            new SafePngEncoder().Encode(output, PngFormat.Grayscale16, new OnePixelHeight(), CancellationToken.None);
            byte[] png = output.ToArray();

            CollectionAssert.AreEqual(
                new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A },
                new System.ArraySegment<byte>(png, 0, 8));
            Assert.That(png[24], Is.EqualTo(16));
            Assert.That(png[25], Is.EqualTo(0));
        }

        private sealed class OnePixelHeight : IPngRowReader
        {
            public int Width => 1;
            public int Height => 1;
            public int RowBytes => 2;
            public void CopyRow(int rowFromTop, byte[] destination, CancellationToken cancellationToken)
            {
                destination[0] = 0x80;
                destination[1] = 0x00;
            }
        }
    }
}
