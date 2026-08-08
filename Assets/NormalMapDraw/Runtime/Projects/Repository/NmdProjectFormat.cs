using System;
using NormalMapDraw.Core;

namespace NormalMapDraw.Projects.Repository
{
    /// <summary>
    /// Constants that define the versioned .nmdproj ZIP container.
    /// </summary>
    public static class NmdProjectFormat
    {
        public const string FormatId = "NormalMapDrawProject";
        public const string ManifestEntryName = "manifest.json";
        public const string CacheCompleteFileName = ".nmdproj-cache.complete";
        public const string RecoveryFileName = "recovery.nmdproj";
    }

    [Serializable]
    public sealed class NmdProjectManifest
    {
        public int schemaVersion = ProjectSchema.CurrentVersion;
        public string formatId = NmdProjectFormat.FormatId;
        public string projectId = string.Empty;
        public string savedBy = "NormalMapDraw";
        public long savedAtUtcTicks;
        public PaintProjectV1 project;
    }
}
