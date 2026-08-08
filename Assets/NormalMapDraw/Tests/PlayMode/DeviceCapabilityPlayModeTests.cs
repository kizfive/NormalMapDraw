using NUnit.Framework;
using NormalMapDraw.App;

namespace NormalMapDraw.Tests
{
    public sealed class DeviceCapabilityPlayModeTests
    {
        [Test]
        public void CapabilityProbeAlwaysReturnsSupportedCanvasFallback()
        {
            DeviceCapabilityReport report = DeviceCapabilities.Evaluate();

            Assert.That(report, Is.Not.Null);
            Assert.That(report.MaxCanvasDimension, Is.GreaterThan(0).And.LessThanOrEqualTo(4096));
            if (!report.SupportsCompute || !report.SupportsR16Float)
            {
                Assert.That(report.MaxCanvasDimension, Is.LessThanOrEqualTo(2048));
            }
            Assert.That(report.GraphicsDevice, Is.Not.Null.And.Not.Empty);
        }
    }
}
