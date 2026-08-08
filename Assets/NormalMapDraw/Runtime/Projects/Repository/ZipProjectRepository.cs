using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using NormalMapDraw.Core;
using UnityEngine;

namespace NormalMapDraw.Projects.Repository
{
    /// <summary>
    /// Versioned .nmdproj ZIP persistence implementing IProjectRepository.
    /// Saves build the archive completely before a single copy pass reaches the
    /// destination stream; recovery writes one atomic file under
    /// Application.persistentDataPath.
    /// </summary>
    public sealed class ZipProjectRepository : IProjectRepository
    {
        private readonly ProjectRepositoryOptions _options;
        private readonly ProjectArchiveReader _reader;
        private readonly SemaphoreSlim _operationGate = new SemaphoreSlim(1, 1);

        public ZipProjectRepository(ProjectRepositoryOptions options = null)
        {
            _options = options ?? new ProjectRepositoryOptions();
            _options.Validate();
            _options.ResolvePaths();
            _reader = new ProjectArchiveReader(_options);
        }

        public async Task<PaintProjectV1> LoadAsync(Stream projectStream, CancellationToken cancellationToken)
        {
            await _operationGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                return await _reader.ReadAsync(projectStream, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                _operationGate.Release();
            }
        }

        public async Task SaveAsync(PaintProjectV1 project, Stream destination, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (destination == null)
            {
                throw new ArgumentNullException(nameof(destination));
            }

            if (!destination.CanWrite)
            {
                throw new ArgumentException("Destination stream must be writable.", nameof(destination));
            }

            ValidateProject(project);
            await _operationGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                using (ArchiveBuildResult build = await ProjectArchiveBuilder.BuildAsync(
                    project,
                    _options,
                    cancellationToken).ConfigureAwait(false))
                {
                    await AsyncStreamCopy.CopyAsync(
                        build.Stream,
                        destination,
                        long.MaxValue,
                        ProjectRepositoryError.TotalSizeExceeded,
                        cancellationToken,
                        _options.CopyBufferSize).ConfigureAwait(false);
                }
            }
            finally
            {
                _operationGate.Release();
            }
        }

        public async Task SaveRecoveryAsync(PaintProjectV1 project, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ValidateProject(project);
            await _operationGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            string tempPath = null;
            try
            {
                string recoveryDirectory = Path.GetDirectoryName(_options.ResolvedRecoveryFilePath);
                Directory.CreateDirectory(recoveryDirectory);
                using (ArchiveBuildResult build = await ProjectArchiveBuilder.BuildAsync(
                    project,
                    _options,
                    cancellationToken).ConfigureAwait(false))
                {
                    tempPath = AtomicFileIO.CreateTempFilePath(recoveryDirectory, "recovery", ".tmp");
                    using (var file = new FileStream(
                        tempPath,
                        FileMode.CreateNew,
                        FileAccess.Write,
                        FileShare.None,
                        _options.CopyBufferSize,
                        FileOptions.Asynchronous))
                    {
                        await AsyncStreamCopy.CopyAsync(
                            build.Stream,
                            file,
                            long.MaxValue,
                            ProjectRepositoryError.TotalSizeExceeded,
                            cancellationToken,
                            _options.CopyBufferSize).ConfigureAwait(false);
                    }
                }

                AtomicFileIO.ReplaceFileAtomically(tempPath, _options.ResolvedRecoveryFilePath);
                tempPath = null;
            }
            finally
            {
                if (tempPath != null)
                {
                    AtomicFileIO.DeleteFileIfPresent(tempPath);
                }

                _operationGate.Release();
            }
        }

        public async Task<PaintProjectV1> TryLoadRecoveryAsync(CancellationToken cancellationToken)
        {
            await _operationGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                string recoveryPath = _options.ResolvedRecoveryFilePath;
                if (!File.Exists(recoveryPath))
                {
                    return null;
                }

                try
                {
                    using (var file = new FileStream(recoveryPath, FileMode.Open, FileAccess.Read, FileShare.Read))
                    {
                        return await _reader.ReadAsync(file, cancellationToken).ConfigureAwait(false);
                    }
                }
                catch (ProjectRepositoryException e)
                {
                    Debug.LogWarning("NormalMapDraw: discarding corrupt recovery file: " + e.Message);
                    QuarantineCorruptRecoveryFile(recoveryPath);
                    return null;
                }
            }
            finally
            {
                _operationGate.Release();
            }
        }

        public async Task DeleteRecoveryAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await _operationGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                AtomicFileIO.DeleteFileIfPresent(_options.ResolvedRecoveryFilePath);
            }
            finally
            {
                _operationGate.Release();
            }
        }

        public async Task ClearProjectCacheAsync(string projectId, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ProjectEntryPath.ThrowIfInvalidProjectId(projectId);
            await _operationGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                string cacheRoot = Path.GetFullPath(_options.ResolvedCacheRootDirectory);
                string target = Path.GetFullPath(Path.Combine(cacheRoot, projectId));
                string prefix = cacheRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) +
                                Path.DirectorySeparatorChar;
                if (!target.StartsWith(prefix, StringComparison.Ordinal))
                {
                    throw new ProjectRepositoryException(
                        ProjectRepositoryError.InvalidProject,
                        "Project ID resolves outside the cache directory.");
                }

                if (Directory.Exists(target))
                {
                    Directory.Delete(target, true);
                }
            }
            finally
            {
                _operationGate.Release();
            }
        }

        public string GetExtractedEntryPath(string projectId, string entryName)
        {
            ProjectEntryPath.ThrowIfInvalidProjectId(projectId);
            ProjectEntryPath.ThrowIfInvalidEntryName(entryName, _options.MaxEntryNameLength, "entryName");
            string cacheRoot = Path.GetFullPath(_options.ResolvedCacheRootDirectory);
            string projectDirectory = Path.Combine(cacheRoot, projectId);
            return ProjectEntryPath.ResolveWithinRoot(projectDirectory, entryName);
        }

        public async Task<Stream> OpenExtractedEntryAsync(
            string projectId,
            string entryName,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string path = GetExtractedEntryPath(projectId, entryName);
            await _operationGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                if (!File.Exists(path))
                {
                    throw new FileNotFoundException("Project entry has not been extracted: " + entryName, path);
                }

                return new FileStream(
                    path,
                    FileMode.Open,
                    FileAccess.Read,
                    FileShare.Read,
                    _options.CopyBufferSize,
                    FileOptions.Asynchronous);
            }
            finally
            {
                _operationGate.Release();
            }
        }

        public async Task<bool> HasExtractedEntryAsync(
            string projectId,
            string entryName,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string path = GetExtractedEntryPath(projectId, entryName);
            await _operationGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                return File.Exists(path);
            }
            finally
            {
                _operationGate.Release();
            }
        }

        private static void ValidateProject(PaintProjectV1 project)
        {
            if (project == null)
            {
                throw new ArgumentNullException(nameof(project));
            }

            try
            {
                ProjectSchemaValidator.ThrowIfInvalid(project);
            }
            catch (InvalidOperationException e)
            {
                throw new ProjectRepositoryException(
                    ProjectRepositoryError.InvalidProject,
                    "Project validation failed: " + e.Message,
                    e);
            }
        }

        private static void QuarantineCorruptRecoveryFile(string recoveryPath)
        {
            string quarantinePath = recoveryPath + ".corrupt-" + DateTime.UtcNow.Ticks;
            try
            {
                if (File.Exists(quarantinePath))
                {
                    File.Delete(quarantinePath);
                }

                File.Move(recoveryPath, quarantinePath);
            }
            catch (Exception e)
            {
                Debug.LogWarning("NormalMapDraw: could not quarantine corrupt recovery file: " + e.Message);
            }
        }
    }
}
