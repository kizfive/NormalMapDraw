using UnityEngine;
using UnityEngine.Experimental.Rendering;

namespace NormalMapDraw.App
{
    public readonly struct DeviceCapabilityReport
    {
        public DeviceCapabilityReport(
            bool supportsCompute,
            bool supportsR16Float,
            int maxTextureSize,
            int maxCanvasDimension,
            string graphicsDevice)
        {
            SupportsCompute = supportsCompute;
            SupportsR16Float = supportsR16Float;
            MaxTextureSize = maxTextureSize;
            MaxCanvasDimension = maxCanvasDimension;
            GraphicsDevice = graphicsDevice;
        }

        public bool SupportsCompute { get; }
        public bool SupportsR16Float { get; }
        public int MaxTextureSize { get; }
        public int MaxCanvasDimension { get; }
        public string GraphicsDevice { get; }
        public bool SupportsFullQuality => SupportsCompute && SupportsR16Float && MaxCanvasDimension >= 4096;
    }

    public static class DeviceCapabilities
    {
        public static DeviceCapabilityReport Evaluate()
        {
            bool supportsCompute = SystemInfo.supportsComputeShaders;
            bool supportsR16Float = SystemInfo.IsFormatSupported(
                GraphicsFormat.R16_SFloat,
                FormatUsage.Render);
            int hardwareLimit = Mathf.Max(1, SystemInfo.maxTextureSize);
            int appLimit = supportsCompute && supportsR16Float ? 4096 : 2048;
            int maxCanvas = Mathf.Min(hardwareLimit, appLimit);
            return new DeviceCapabilityReport(
                supportsCompute,
                supportsR16Float,
                hardwareLimit,
                maxCanvas,
                $"{SystemInfo.graphicsDeviceName} ({SystemInfo.graphicsDeviceType})");
        }
    }
}

