using System;

namespace NormalMapDraw.Projects.Repository
{
    public enum ProjectRepositoryError
    {
        InvalidArgument = 1,
        InvalidProject = 2,
        UnsupportedSchemaVersion = 3,
        CorruptArchive = 4,
        DuplicateEntry = 5,
        InvalidEntryPath = 6,
        ReservedEntry = 7,
        EntryTooLarge = 8,
        TotalSizeExceeded = 9,
        TooManyEntries = 10,
        EntrySourceMissing = 11,
        EntrySourceFailed = 12,
        ExtractionFailed = 13,
        IoError = 14,
    }

    public sealed class ProjectRepositoryException : Exception
    {
        public ProjectRepositoryError Error { get; }

        public ProjectRepositoryException(ProjectRepositoryError error, string message)
            : base(message)
        {
            Error = error;
        }

        public ProjectRepositoryException(ProjectRepositoryError error, string message, Exception innerException)
            : base(message, innerException)
        {
            Error = error;
        }
    }
}
