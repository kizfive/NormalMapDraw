using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using NormalMapDraw.Core;
using UnityEngine;

namespace NormalMapDraw.Projects.Repository
{
    /// <summary>
    /// Validates a .nmdproj ZIP and extracts its entries into the project cache.
    /// Extraction is complete-marked so a failed extraction is re-run on the next
    /// load instead of being mistaken for valid cache data.
    /// </summary>
    internal sealed class ProjectArchiveReader
    {
        private readonly ProjectRepositoryOptions _options;

        public ProjectArchiveReader(ProjectRepositoryOptions options)
        {
            _options = options;
        }

        public async Task<PaintProjectV1> ReadAsync(Stream projectStream, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (projectStream == null)
            {
                throw new ArgumentNullException(nameof(projectStream));
            }

            if (!projectStream.CanRead)
            {
                throw new ArgumentException("Project stream must be readable.", nameof(projectStream));
            }

            if (projectStream.CanSeek)
            {
                projectStream.Position = 0L;
            }

            Stream source = projectStream;
            string spoolPath = null;
            try
            {
                if (!projectStream.CanSeek)
                {
                    spoolPath = AtomicFileIO.CreateTempFilePath(
                        _options.ResolvedTemporaryDirectory,
                        "load",
                        ".nmdproj");
                    using (var spool = new FileStream(
                        spoolPath,
                        FileMode.CreateNew,
                        FileAccess.Write,
                        FileShare.None,
                        _options.CopyBufferSize,
                        FileOptions.Asynchronous))
                    {
                        await AsyncStreamCopy.CopyAsync(
                            projectStream,
                            spool,
                            _options.MaxArchiveBytes,
                            ProjectRepositoryError.TotalSizeExceeded,
                            cancellationToken,
                            _options.CopyBufferSize).ConfigureAwait(false);
                    }

                    source = new FileStream(
                        spoolPath,
                        FileMode.Open,
                        FileAccess.Read,
                        FileShare.Read,
                        _options.CopyBufferSize,
                        FileOptions.Asynchronous);
                }

                return await ReadCoreAsync(source, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                if (!ReferenceEquals(source, projectStream))
                {
                    source.Dispose();
                }

                if (spoolPath != null)
                {
                    AtomicFileIO.DeleteFileIfPresent(spoolPath);
                }
            }
        }

        private async Task<PaintProjectV1> ReadCoreAsync(Stream source, CancellationToken cancellationToken)
        {
            ZipArchive archive = null;
            try
            {
                archive = new ZipArchive(source, ZipArchiveMode.Read, leaveOpen: true);
                IReadOnlyList<ZipArchiveEntry> entries = archive.Entries;
                if (entries.Count > _options.MaxEntriesPerArchive)
                {
                    throw new ProjectRepositoryException(
                        ProjectRepositoryError.TooManyEntries,
                        "Archive contains " + entries.Count + " entries; maximum is " +
                        _options.MaxEntriesPerArchive + ".");
                }

                var seenNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                ZipArchiveEntry manifestEntry = null;
                foreach (ZipArchiveEntry entry in entries)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (!seenNames.Add(entry.FullName))
                    {
                        throw new ProjectRepositoryException(
                            ProjectRepositoryError.DuplicateEntry,
                            "Archive contains duplicate entry '" + entry.FullName + "'.");
                    }

                    if (!ProjectEntryPath.IsValidEntryName(entry.FullName, _options.MaxEntryNameLength, out string nameError))
                    {
                        throw new ProjectRepositoryException(
                            ProjectRepositoryError.InvalidEntryPath,
                            "Archive entry '" + entry.FullName + "' is invalid: " + nameError);
                    }

                    if (string.Equals(entry.FullName, NmdProjectFormat.ManifestEntryName, StringComparison.Ordinal))
                    {
                        manifestEntry = entry;
                    }
                }

                if (manifestEntry == null)
                {
                    throw new ProjectRepositoryException(
                        ProjectRepositoryError.CorruptArchive,
                        "Archive is missing '" + NmdProjectFormat.ManifestEntryName + "'.");
                }

                byte[] manifestBytes = await ReadEntryBytesAsync(manifestEntry, _options.MaxManifestBytes, cancellationToken)
                    .ConfigureAwait(false);
                long totalUncompressed = manifestBytes.Length;
                if (totalUncompressed > _options.MaxTotalBytes)
                {
                    throw new ProjectRepositoryException(
                        ProjectRepositoryError.TotalSizeExceeded,
                        "Archive manifest exceeds the " + _options.MaxTotalBytes + " byte total limit.");
                }

                NmdProjectManifest manifest = ParseManifest(manifestBytes);
                PaintProjectV1 project = manifest.project;
                var expectedEntries = new HashSet<string>(
                    ProjectEntryCollector.Collect(project, _options.MaxEntryNameLength),
                    StringComparer.OrdinalIgnoreCase);

                string projectDirectory = null;
                if (_options.ExtractEntriesOnLoad)
                {
                    projectDirectory = PrepareProjectDirectory(project);
                    AtomicFileIO.DeleteFileIfPresent(
                        Path.Combine(projectDirectory, NmdProjectFormat.CacheCompleteFileName));
                }

                try
                {
                    foreach (ZipArchiveEntry entry in entries)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        if (ReferenceEquals(entry, manifestEntry))
                        {
                            continue;
                        }

                        if (!expectedEntries.Remove(entry.FullName))
                        {
                            throw new ProjectRepositoryException(
                                ProjectRepositoryError.CorruptArchive,
                                "Archive contains unreferenced data entry '" + entry.FullName + "'.");
                        }

                        string extractTarget = null;
                        string extractTempPath = null;
                        if (projectDirectory != null)
                        {
                            extractTarget = ProjectEntryPath.ResolveWithinRoot(projectDirectory, entry.FullName);
                            extractTempPath = extractTarget + ".tmp-" + Guid.NewGuid().ToString("N");
                            Directory.CreateDirectory(Path.GetDirectoryName(extractTarget));
                        }

                        try
                        {
                            using (Stream entryStream = entry.Open())
                            using (Stream extractStream = extractTempPath != null
                                       ? new FileStream(
                                           extractTempPath,
                                           FileMode.CreateNew,
                                           FileAccess.Write,
                                           FileShare.None,
                                           _options.CopyBufferSize,
                                           FileOptions.Asynchronous)
                                       : null)
                            {
                                long copied = await AsyncStreamCopy.CopyAsync(
                                    entryStream,
                                    extractStream,
                                    _options.MaxEntryBytes,
                                    ProjectRepositoryError.EntryTooLarge,
                                    cancellationToken,
                                    _options.CopyBufferSize).ConfigureAwait(false);

                                totalUncompressed += copied;
                                if (totalUncompressed > _options.MaxTotalBytes)
                                {
                                    throw new ProjectRepositoryException(
                                        ProjectRepositoryError.TotalSizeExceeded,
                                        "Archive data exceeds the " + _options.MaxTotalBytes + " byte total limit.");
                                }
                            }

                            if (extractTempPath != null)
                            {
                                AtomicFileIO.ReplaceFileAtomically(extractTempPath, extractTarget);
                                extractTempPath = null;
                            }
                        }
                        finally
                        {
                            if (extractTempPath != null) AtomicFileIO.DeleteFileIfPresent(extractTempPath);
                        }
                    }

                    if (expectedEntries.Count != 0)
                    {
                        throw new ProjectRepositoryException(
                            ProjectRepositoryError.CorruptArchive,
                            "Archive is missing one or more data entries referenced by manifest.json.");
                    }

                    if (projectDirectory != null)
                    {
                        AtomicFileIO.WriteTextAtomic(
                            Path.Combine(projectDirectory, NmdProjectFormat.CacheCompleteFileName),
                            project.projectId + Environment.NewLine);
                    }

                    return project;
                }
                catch
                {
                    if (projectDirectory != null)
                    {
                        AtomicFileIO.DeleteFileIfPresent(
                            Path.Combine(projectDirectory, NmdProjectFormat.CacheCompleteFileName));
                    }

                    throw;
                }
            }
            catch (ProjectRepositoryException)
            {
                throw;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception e) when (e is InvalidDataException || e is EndOfStreamException ||
                                      e is ArgumentException || e is NotSupportedException ||
                                      e is DecoderFallbackException)
            {
                throw new ProjectRepositoryException(
                    ProjectRepositoryError.CorruptArchive,
                    "Project archive is corrupt or not a valid .nmdproj ZIP: " + e.Message,
                    e);
            }
            catch (IOException e)
            {
                throw new ProjectRepositoryException(
                    ProjectRepositoryError.IoError,
                    "Failed to read the project archive: " + e.Message,
                    e);
            }
            finally
            {
                if (archive != null)
                {
                    archive.Dispose();
                }
            }
        }

        private async Task<byte[]> ReadEntryBytesAsync(
            ZipArchiveEntry entry,
            long maxBytes,
            CancellationToken cancellationToken)
        {
            using (Stream stream = entry.Open())
            using (var output = new MemoryStream())
            {
                await AsyncStreamCopy.CopyAsync(
                    stream,
                    output,
                    maxBytes,
                    ProjectRepositoryError.EntryTooLarge,
                    cancellationToken,
                    _options.CopyBufferSize).ConfigureAwait(false);
                return output.ToArray();
            }
        }

        private static NmdProjectManifest ParseManifest(byte[] manifestBytes)
        {
            string json = Encoding.UTF8.GetString(manifestBytes);
            NmdProjectManifest manifest;
            try
            {
                manifest = JsonUtility.FromJson<NmdProjectManifest>(json);
            }
            catch (Exception e)
            {
                throw new ProjectRepositoryException(
                    ProjectRepositoryError.CorruptArchive,
                    "manifest.json is not valid JSON: " + e.Message,
                    e);
            }

            if (manifest == null || manifest.project == null)
            {
                throw new ProjectRepositoryException(
                    ProjectRepositoryError.CorruptArchive,
                    "manifest.json does not contain a project payload.");
            }

            if (manifest.schemaVersion != ProjectSchema.CurrentVersion)
            {
                throw new ProjectRepositoryException(
                    ProjectRepositoryError.UnsupportedSchemaVersion,
                    "manifest.json schemaVersion is " + manifest.schemaVersion +
                    "; supported version is " + ProjectSchema.CurrentVersion + ".");
            }

            if (!string.IsNullOrEmpty(manifest.formatId) &&
                !string.Equals(manifest.formatId, NmdProjectFormat.FormatId, StringComparison.Ordinal))
            {
                throw new ProjectRepositoryException(
                    ProjectRepositoryError.UnsupportedSchemaVersion,
                    "manifest.json format '" + manifest.formatId + "' is not supported.");
            }

            if (manifest.project.schemaVersion != ProjectSchema.CurrentVersion)
            {
                throw new ProjectRepositoryException(
                    ProjectRepositoryError.UnsupportedSchemaVersion,
                    "Project schemaVersion is " + manifest.project.schemaVersion +
                    "; supported version is " + ProjectSchema.CurrentVersion + ".");
            }

            if (string.IsNullOrWhiteSpace(manifest.project.projectId) ||
                !string.Equals(manifest.projectId, manifest.project.projectId, StringComparison.Ordinal))
            {
                throw new ProjectRepositoryException(
                    ProjectRepositoryError.InvalidProject,
                    "manifest.json projectId does not match the project payload.");
            }

            ProjectEntryPath.ThrowIfInvalidProjectId(manifest.project.projectId);

            try
            {
                ProjectSchemaValidator.ThrowIfInvalid(manifest.project);
            }
            catch (InvalidOperationException e)
            {
                throw new ProjectRepositoryException(
                    ProjectRepositoryError.InvalidProject,
                    "Project validation failed: " + e.Message,
                    e);
            }

            return manifest;
        }

        private string PrepareProjectDirectory(PaintProjectV1 project)
        {
            string cacheRoot = Path.GetFullPath(_options.ResolvedCacheRootDirectory);
            Directory.CreateDirectory(cacheRoot);
            string projectDirectory = Path.Combine(cacheRoot, project.projectId);
            string fullPath = Path.GetFullPath(projectDirectory);
            string prefix = cacheRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) +
                            Path.DirectorySeparatorChar;
            if (!fullPath.StartsWith(prefix, StringComparison.Ordinal))
            {
                throw new ProjectRepositoryException(
                    ProjectRepositoryError.InvalidProject,
                    "Project ID resolves outside the cache directory.");
            }

            Directory.CreateDirectory(fullPath);
            return fullPath;
        }
    }
}
