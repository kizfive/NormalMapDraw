using System;
using System.IO;

namespace NormalMapDraw.Projects.Repository
{
    internal static class AtomicFileIO
    {
        public static string CreateTempFilePath(string directory, string prefix, string extension)
        {
            Directory.CreateDirectory(directory);
            for (int attempt = 0; attempt < 64; attempt++)
            {
                string path = Path.Combine(directory, prefix + "-" + Guid.NewGuid().ToString("N") + extension);
                if (!File.Exists(path))
                {
                    return path;
                }
            }

            throw new ProjectRepositoryException(
                ProjectRepositoryError.IoError,
                "Could not allocate a unique temporary file name.");
        }

        public static void DeleteFileIfPresent(string path)
        {
            try
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            catch (FileNotFoundException)
            {
            }
        }

        /// <summary>
        /// Replaces the destination with the temp file in one rename operation.
        /// The temp file must live on the same volume as the destination.
        /// </summary>
        public static void ReplaceFileAtomically(string tempPath, string destinationPath)
        {
            try
            {
                File.Move(tempPath, destinationPath, true);
            }
            catch (NotSupportedException)
            {
                ReplaceWithDeleteFallback(tempPath, destinationPath);
            }
        }

        public static void WriteTextAtomic(string path, string content)
        {
            string directory = Path.GetDirectoryName(path);
            if (string.IsNullOrEmpty(directory))
            {
                directory = Directory.GetCurrentDirectory();
            }

            string tempPath = CreateTempFilePath(directory, Path.GetFileNameWithoutExtension(path), ".tmp");
            try
            {
                File.WriteAllText(tempPath, content);
                ReplaceFileAtomically(tempPath, path);
            }
            catch
            {
                DeleteFileIfPresent(tempPath);
                throw;
            }
        }

        private static void ReplaceWithDeleteFallback(string tempPath, string destinationPath)
        {
            if (File.Exists(destinationPath))
            {
                File.Delete(destinationPath);
            }

            File.Move(tempPath, destinationPath);
        }
    }
}
