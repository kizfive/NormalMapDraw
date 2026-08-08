using NUnit.Framework;
using NormalMapDraw.Pmx.Textures;

namespace NormalMapDraw.Tests.Pmx
{
    public sealed class PmxTexturePathTests
    {
        [TestCase("textures\\body.png", "textures/body.png")]
        [TestCase("./textures//顔.png", "textures/顔.png")]
        public void NormalizesSafeRelativePaths(string input, string expected)
        {
            bool success = PmxTexturePath.TryNormalize(input, out string normalized, out string error);

            Assert.That(success, Is.True, error);
            Assert.That(normalized, Is.EqualTo(expected));
        }

        [TestCase("../outside.png")]
        [TestCase("C:\\outside.png")]
        [TestCase("/outside.png")]
        [TestCase("content://provider/file.png")]
        public void RejectsPathsOutsideAuthorizedTree(string input)
        {
            bool success = PmxTexturePath.TryNormalize(input, out _, out _, out TextureLoadErrorCode code);

            Assert.That(success, Is.False);
            Assert.That(code, Is.EqualTo(TextureLoadErrorCode.UnauthorizedPath));
        }

        [Test]
        public void CaseInsensitiveResolutionRejectsAmbiguity()
        {
            string[] listing = { "textures/Body.png", "textures/BODY.PNG" };

            bool success = PmxTexturePath.TryResolveCaseInsensitive(
                "textures/body.png", listing, out _, out _, out TextureLoadErrorCode code);

            Assert.That(success, Is.False);
            Assert.That(code, Is.EqualTo(TextureLoadErrorCode.CaseAmbiguous));
        }
    }
}

