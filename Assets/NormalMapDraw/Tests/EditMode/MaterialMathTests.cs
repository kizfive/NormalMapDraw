using NUnit.Framework;
using NormalMapDraw.Core;
using UnityEngine;

namespace NormalMapDraw.Tests
{
    public sealed class MaterialMathTests
    {
        [TestCase(1f, 1f)]
        [TestCase(50f, 0.235143f)]
        public void RoughnessMatchesPmxReferenceFormula(float shininess, float expected)
        {
            Assert.That(MaterialMath.RoughnessFromPmxShininess(shininess), Is.EqualTo(expected).Within(0.0001f));
        }

        [Test]
        public void DirectXDecodeFlipsGreenChannel()
        {
            var encoded = new Color(0.5f, 0.75f, 1f, 1f);

            var openGl = MaterialMath.DecodeNormal(encoded, NormalConvention.OpenGlPositiveY);
            var directX = MaterialMath.DecodeNormal(encoded, NormalConvention.DirectXNegativeY);

            Assert.That(directX.x, Is.EqualTo(openGl.x).Within(0.0001f));
            Assert.That(directX.y, Is.EqualTo(-openGl.y).Within(0.0001f));
            Assert.That(directX.z, Is.EqualTo(openGl.z).Within(0.0001f));
        }

        [Test]
        public void RnmWithFlatBasePreservesDetail()
        {
            var detail = new Vector3(0.2f, -0.3f, 0.93f).normalized;
            var result = MaterialMath.ReorientedNormalBlend(Vector3.forward, detail);

            Assert.That(result.x, Is.EqualTo(detail.x).Within(0.0001f));
            Assert.That(result.y, Is.EqualTo(detail.y).Within(0.0001f));
            Assert.That(result.z, Is.EqualTo(detail.z).Within(0.0001f));
        }
    }
}

