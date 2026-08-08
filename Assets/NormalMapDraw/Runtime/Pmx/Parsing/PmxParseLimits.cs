using System;

namespace NormalMapDraw.Pmx.Parsing
{
    /// <summary>
    /// Practical, configurable upper bounds applied while parsing a PMX stream.
    /// Counts are validated before any array allocation, and text and skip sizes
    /// are validated before any large allocation, so a malformed file cannot
    /// force unbounded memory use. Defaults target the MVP acceptance envelope
    /// (up to roughly 500k triangles per model).
    /// </summary>
    public sealed class PmxParseLimits
    {
        public int MaxVertices { get; set; } = 1_000_000;

        // One surface is one index; 500k triangles are 1.5M surfaces.
        public int MaxSurfaces { get; set; } = 2_000_000;

        public int MaxTextures { get; set; } = 8_192;

        public int MaxMaterials { get; set; } = 8_192;

        public int MaxBones { get; set; } = 65_536;

        public int MaxMorphs { get; set; } = 65_536;

        public int MaxDisplayFrames { get; set; } = 65_536;

        public int MaxRigidBodies { get; set; } = 65_536;

        public int MaxJoints { get; set; } = 65_536;

        public int MaxSoftBodies { get; set; } = 65_536;

        public int MaxMorphOffsets { get; set; } = 1_000_000;

        public int MaxDisplayFrameElements { get; set; } = 1_000_000;

        public int MaxIkLinks { get; set; } = 4_096;

        public int MaxSoftBodyAnchors { get; set; } = 1_000_000;

        public int MaxSoftBodyPins { get; set; } = 1_000_000;

        public int MaxStringBytes { get; set; } = 1_048_576;

        public long MaxTotalStringBytes { get; set; } = 64L * 1024L * 1024L;

        public long MaxFileBytes { get; set; } = 1024L * 1024L * 1024L;

        public int MaxWarnings { get; set; } = 1_000;

        public static PmxParseLimits Default { get; } = new PmxParseLimits();

        public void Validate()
        {
            void Check(string name, int value)
            {
                if (value <= 0)
                {
                    throw new ArgumentException($"{name} must be positive; got {value}.", name);
                }
            }

            Check(nameof(MaxVertices), MaxVertices);
            Check(nameof(MaxSurfaces), MaxSurfaces);
            Check(nameof(MaxTextures), MaxTextures);
            Check(nameof(MaxMaterials), MaxMaterials);
            Check(nameof(MaxBones), MaxBones);
            Check(nameof(MaxMorphs), MaxMorphs);
            Check(nameof(MaxDisplayFrames), MaxDisplayFrames);
            Check(nameof(MaxRigidBodies), MaxRigidBodies);
            Check(nameof(MaxJoints), MaxJoints);
            Check(nameof(MaxSoftBodies), MaxSoftBodies);
            Check(nameof(MaxMorphOffsets), MaxMorphOffsets);
            Check(nameof(MaxDisplayFrameElements), MaxDisplayFrameElements);
            Check(nameof(MaxIkLinks), MaxIkLinks);
            Check(nameof(MaxSoftBodyAnchors), MaxSoftBodyAnchors);
            Check(nameof(MaxSoftBodyPins), MaxSoftBodyPins);
            Check(nameof(MaxStringBytes), MaxStringBytes);
            Check(nameof(MaxWarnings), MaxWarnings);
            if (MaxTotalStringBytes <= 0) throw new ArgumentException("MaxTotalStringBytes must be positive.", nameof(MaxTotalStringBytes));
            if (MaxFileBytes <= 0) throw new ArgumentException("MaxFileBytes must be positive.", nameof(MaxFileBytes));
            if (MaxTotalStringBytes > MaxFileBytes)
            {
                throw new ArgumentException("MaxTotalStringBytes cannot exceed MaxFileBytes.", nameof(MaxTotalStringBytes));
            }
        }
    }
}
