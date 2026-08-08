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
    internal sealed class ArchiveBuildResult : IDisposable
    {
        public ArchiveBuildResult(Stream stream, string tempFilePath)
        {
            Stream = stream;
            TempFilePath = tempFilePath;
        }

        public Stream Stream { get; }
        public string TempFilePath { get; }

        public void Dispose()
        {
            Stream.Dispose();
            if (TempFilePath != null)
            {
                AtomicFileIO.DeleteFileIfPresent(TempFilePath);
            }
        }
    }

    /// <summary>
    /// Builds a complete .nmdproj archive in memory when it fits under the
    /// in-memory threshold, otherwise into a temporary file. The caller then
    /// copies the finished archive to its destination in one pass.
    /// </summary>
    internal static class ProjectArchiveBuilder
    {
        public static async Task<ArchiveBuildResult> BuildAsync(
            PaintProjectV1 project,
            ProjectRepositoryOptions options,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            List<string> entries = ProjectEntryCollector.Collect(project, options.MaxEntryNameLength);
            if (entries.Count + 1 > options.MaxEntriesPerArchive)
            {
                throw new ProjectRepositoryException(
                    ProjectRepositoryError.TooManyEntries,
                    "Project references " + entries.Count + " data entries; maximum is " +
                    (options.MaxEntriesPerArchive - 1) + ".");
            }

            if (entries.Count > 0 && options.EntrySource == null)
            {
                throw new ProjectRepositoryException(
                    ProjectRepositoryError.EntrySourceMissing,
                    "The project references data entries but no entry source is configured.");
            }

            bool useMemory = await CanBuildInMemoryAsync(entries, options, cancellationToken).ConfigureAwait(false);
            string tempFilePath = null;
            Stream targetStream;
            if (useMemory)
            {
                targetStream = new MemoryStream();
            }
            else
            {
                tempFilePath = AtomicFileIO.CreateTempFilePath(options.ResolvedTemporaryDirectory, "save", ".nmdproj");
                targetStream = new FileStream(
                    tempFilePath,
                    FileMode.CreateNew,
                    FileAccess.ReadWrite,
                    FileShare.None,
                    options.CopyBufferSize,
                    FileOptions.Asynchronous);
            }

            try
            {
                long totalUncompressed = 0L;
                var guarded = new CancellationGuardStream(targetStream, cancellationToken);
                using (guarded)
                using (var archive = new ZipArchive(guarded, ZipArchiveMode.Create, leaveOpen: false))
                {
                    byte[] manifestBytes = CreateManifestBytes(project, options);
                    totalUncompressed += manifestBytes.Length;
                    if (totalUncompressed > options.MaxTotalBytes)
                    {
                        throw new ProjectRepositoryException(
                            ProjectRepositoryError.TotalSizeExceeded,
                            "Project manifest alone exceeds the " + options.MaxTotalBytes + " byte total limit.");
                    }

                    ZipArchiveEntry manifestEntry = archive.CreateEntry(
                        NmdProjectFormat.ManifestEntryName,
                        CompressionLevel.Optimal);
                    using (Stream manifestStream = manifestEntry.Open())
                    {
                        await manifestStream.WriteAsync(manifestBytes, 0, manifestBytes.Length, cancellationToken)
                            .ConfigureAwait(false);
                    }

                    foreach (string entryName in entries)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        using (Stream source = await options.EntrySource.OpenAsync(entryName, cancellationToken)
                            .ConfigureAwait(false))
                        {
                            if (source == null)
                            {
                                throw new ProjectRepositoryException(
                                    ProjectRepositoryError.EntrySourceFailed,
                                    "Entry source did not provide '" + entryName + "'.");
                            }

                            try
                            {
                                ZipArchiveEntry entry = archive.CreateEntry(entryName, CompressionLevel.Optimal);
                                using (Stream entryStream = entry.Open())
                                {
                                    long copied = await AsyncStreamCopy.CopyAsync(
                                        source,
                                        entryStream,
                                        options.MaxEntryBytes,
                                        ProjectRepositoryError.EntryTooLarge,
                                        cancellationToken,
                                        options.CopyBufferSize).ConfigureAwait(false);
                                    totalUncompressed += copied;
                                    if (totalUncompressed > options.MaxTotalBytes)
                                    {
                                        throw new ProjectRepositoryException(
                                            ProjectRepositoryError.TotalSizeExceeded,
                                            "Project data exceeds the " + options.MaxTotalBytes + " byte total limit.");
                                    }
                                }
                            }
                            finally
                            {
                                source.Dispose();
                            }
                        }
                    }
                }

                targetStream.Position = 0L;
                if (targetStream.Length > options.MaxArchiveBytes)
                {
                    throw new ProjectRepositoryException(
                        ProjectRepositoryError.TotalSizeExceeded,
                        "Built archive exceeds the " + options.MaxArchiveBytes + " byte archive limit.");
                }

                return new ArchiveBuildResult(targetStream, tempFilePath);
            }
            catch (OperationCanceledException)
            {
                targetStream.Dispose();
                if (tempFilePath != null)
                {
                    AtomicFileIO.DeleteFileIfPresent(tempFilePath);
                }

                throw;
            }
            catch (ProjectRepositoryException)
            {
                targetStream.Dispose();
                if (tempFilePath != null)
                {
                    AtomicFileIO.DeleteFileIfPresent(tempFilePath);
                }

                throw;
            }
            catch (IOException e)
            {
                targetStream.Dispose();
                if (tempFilePath != null)
                {
                    AtomicFileIO.DeleteFileIfPresent(tempFilePath);
                }

                throw new ProjectRepositoryException(
                    ProjectRepositoryError.IoError,
                    "Failed to write the project archive: " + e.Message,
                    e);
            }
            catch (Exception e) when (e is InvalidDataException || e is ArgumentException || e is NotSupportedException)
            {
                targetStream.Dispose();
                if (tempFilePath != null)
                {
                    AtomicFileIO.DeleteFileIfPresent(tempFilePath);
                }

                throw new ProjectRepositoryException(
                    ProjectRepositoryError.CorruptArchive,
                    "Failed to build the project archive: " + e.Message,
                    e);
            }
        }

        private static async Task<bool> CanBuildInMemoryAsync(
            IReadOnlyList<string> entries,
            ProjectRepositoryOptions options,
            CancellationToken cancellationToken)
        {
            if (options.MaxInMemoryBuildBytes <= 0L)
            {
                return false;
            }

            long estimate = 4096L * (entries.Count + 1) + 64L * 1024L;
            foreach (string entryName in entries)
            {
                cancellationToken.ThrowIfCancellationRequested();
                using (Stream source = await options.EntrySource.OpenAsync(entryName, cancellationToken)
                    .ConfigureAwait(false))
                {
                    if (source == null)
                    {
                        throw new ProjectRepositoryException(
                            ProjectRepositoryError.EntrySourceFailed,
                            "Entry source did not provide '" + entryName + "'.");
                    }

                    if (!source.CanSeek)
                    {
                        return false;
                    }

                    estimate += Math.Max(0L, source.Length);
                    if (estimate > options.MaxInMemoryBuildBytes)
                    {
                        return false;
                    }
                }
            }

            return estimate <= options.MaxInMemoryBuildBytes;
        }

        private static byte[] CreateManifestBytes(PaintProjectV1 project, ProjectRepositoryOptions options)
        {
            var manifest = new NmdProjectManifest
            {
                schemaVersion = ProjectSchema.CurrentVersion,
                formatId = NmdProjectFormat.FormatId,
                projectId = project.projectId,
                savedBy = "NormalMapDraw",
                savedAtUtcTicks = DateTime.UtcNow.Ticks,
                project = project,
            };

            string json = JsonUtility.ToJson(manifest, true);
            byte[] bytes = Encoding.UTF8.GetBytes(json);
            if (bytes.Length > options.MaxManifestBytes)
            {
                throw new ProjectRepositoryException(
                    ProjectRepositoryError.EntryTooLarge,
                    "Project manifest exceeds the " + options.MaxManifestBytes + " byte manifest limit.");
            }

            return bytes;
        }
    }
}
