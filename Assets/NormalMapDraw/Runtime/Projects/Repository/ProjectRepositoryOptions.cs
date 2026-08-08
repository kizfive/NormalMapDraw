using System;
using System.IO;
using UnityEngine;

namespace NormalMapDraw.Projects.Repository
{
    public sealed class ProjectRepositoryOptions
    {
        private const long ArchiveOverheadBytes = 16L * 1024L * 1024L;

        public IProjectEntrySource EntrySource { get; set; }
        public int MaxEntriesPerArchive { get; set; } = 8192;
        public int MaxEntryNameLength { get; set; } = 255;
        public long MaxEntryBytes { get; set; } = 256L * 1024L * 1024L;
        public long MaxTotalBytes { get; set; } = 1024L * 1024L * 1024L;
        public long MaxManifestBytes { get; set; } = 16L * 1024L * 1024L;
        public long MaxInMemoryBuildBytes { get; set; } = 96L * 1024L * 1024L;
        public int CopyBufferSize { get; set; } = 64 * 1024;
        public bool ExtractEntriesOnLoad { get; set; } = true;

        /// <summary>
        /// Overrides the extracted-entry cache root. The default is
        /// persistentDataPath/NormalMapDraw/ProjectCache.
        /// </summary>
        public string CacheRootDirectory { get; set; }

        /// <summary>
        /// Overrides the single recovery file path. The default is
        /// persistentDataPath/NormalMapDraw/Recovery/recovery.nmdproj.
        /// </summary>
        public string RecoveryFilePath { get; set; }

        /// <summary>
        /// Overrides the temporary-file directory. The default is
        /// persistentDataPath/NormalMapDraw/Temp.
        /// </summary>
        public string TemporaryDirectory { get; set; }

        internal string ResolvedCacheRootDirectory { get; private set; }
        internal string ResolvedRecoveryFilePath { get; private set; }
        internal string ResolvedTemporaryDirectory { get; private set; }

        internal long MaxArchiveBytes
        {
            get
            {
                return checked(MaxTotalBytes + (long)MaxEntriesPerArchive * 4096L + ArchiveOverheadBytes);
            }
        }

        public void Validate()
        {
            if (MaxEntriesPerArchive < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(MaxEntriesPerArchive), "Must be at least 1.");
            }

            if (MaxEntryNameLength < 1 || MaxEntryNameLength > 1024)
            {
                throw new ArgumentOutOfRangeException(nameof(MaxEntryNameLength), "Must be between 1 and 1024.");
            }

            if (MaxEntryBytes < 1L)
            {
                throw new ArgumentOutOfRangeException(nameof(MaxEntryBytes), "Must be positive.");
            }

            if (MaxTotalBytes < MaxEntryBytes)
            {
                throw new ArgumentOutOfRangeException(nameof(MaxTotalBytes), "Must be at least MaxEntryBytes.");
            }

            if (MaxManifestBytes < 1024L || MaxManifestBytes > MaxTotalBytes)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(MaxManifestBytes),
                    "Must be at least 1024 and no more than MaxTotalBytes.");
            }

            if (MaxInMemoryBuildBytes < 0L || MaxInMemoryBuildBytes > MaxTotalBytes)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(MaxInMemoryBuildBytes),
                    "Must be between 0 and MaxTotalBytes.");
            }

            if (CopyBufferSize < 4096 || CopyBufferSize > 1024 * 1024)
            {
                throw new ArgumentOutOfRangeException(nameof(CopyBufferSize), "Must be between 4096 and 1048576.");
            }

            if (MaxTotalBytes > long.MaxValue - (long)MaxEntriesPerArchive * 4096L - ArchiveOverheadBytes)
            {
                throw new ArgumentOutOfRangeException(nameof(MaxTotalBytes), "Value is too large.");
            }
        }

        internal void ResolvePaths()
        {
            ResolvedCacheRootDirectory = string.IsNullOrWhiteSpace(CacheRootDirectory)
                ? Path.Combine(Application.persistentDataPath, "NormalMapDraw", "ProjectCache")
                : Path.GetFullPath(CacheRootDirectory);

            ResolvedTemporaryDirectory = string.IsNullOrWhiteSpace(TemporaryDirectory)
                ? Path.Combine(Application.persistentDataPath, "NormalMapDraw", "Temp")
                : Path.GetFullPath(TemporaryDirectory);

            ResolvedRecoveryFilePath = string.IsNullOrWhiteSpace(RecoveryFilePath)
                ? Path.Combine(Application.persistentDataPath, "NormalMapDraw", "Recovery", NmdProjectFormat.RecoveryFileName)
                : Path.GetFullPath(RecoveryFilePath);

            if (ResolvedRecoveryFilePath.EndsWith(Path.DirectorySeparatorChar.ToString(), StringComparison.Ordinal) ||
                ResolvedRecoveryFilePath.EndsWith(Path.AltDirectorySeparatorChar.ToString(), StringComparison.Ordinal))
            {
                throw new ArgumentException("RecoveryFilePath must point to a file, not a directory.", nameof(RecoveryFilePath));
            }
        }
    }
}
