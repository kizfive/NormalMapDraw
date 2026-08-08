using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace NormalMapDraw.Projects.Repository
{
    /// <summary>
    /// Provides the binary payload for a project data entry while saving.
    /// Sources must be re-openable by entry name; a save may open the same
    /// entry more than once when the repository decides between an in-memory
    /// and a temporary-file archive build.
    /// </summary>
    public interface IProjectEntrySource
    {
        /// <summary>
        /// Opens the payload for an entry, or returns null when the entry is missing.
        /// </summary>
        Task<Stream> OpenAsync(string entryName, CancellationToken cancellationToken);
    }

    /// <summary>
    /// Entry source that maps validated entry names to files below a root directory.
    /// </summary>
    public sealed class FileSystemProjectEntrySource : IProjectEntrySource
    {
        private readonly string _rootDirectory;
        private readonly int _maxEntryNameLength;

        public FileSystemProjectEntrySource(string rootDirectory, int maxEntryNameLength = 255)
        {
            if (string.IsNullOrWhiteSpace(rootDirectory))
            {
                throw new ArgumentException("Root directory is required.", nameof(rootDirectory));
            }

            _rootDirectory = Path.GetFullPath(rootDirectory);
            _maxEntryNameLength = maxEntryNameLength;
        }

        public Task<Stream> OpenAsync(string entryName, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!ProjectEntryPath.IsValidEntryName(entryName, _maxEntryNameLength, out string error))
            {
                throw new ProjectRepositoryException(
                    ProjectRepositoryError.InvalidEntryPath,
                    "Entry name '" + entryName + "' is invalid: " + error);
            }

            string path = ProjectEntryPath.ResolveWithinRoot(_rootDirectory, entryName);
            if (!File.Exists(path))
            {
                return Task.FromResult<Stream>(null);
            }

            return Task.FromResult<Stream>(
                new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read));
        }
    }
}
