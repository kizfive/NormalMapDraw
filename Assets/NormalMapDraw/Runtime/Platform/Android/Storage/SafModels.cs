using System;

namespace NormalMapDraw.Platform.Android.Storage
{
    /// <summary>
    /// Document flag bits mirrored from android.provider.DocumentsContract.Document.
    /// Only the bits this bridge consumes are declared.
    /// </summary>
    public static class SafDocumentFlags
    {
        public const int Directory = 1;
        public const int SupportsWrite = 4;
    }

    /// <summary>
    /// Result of an ACTION_OPEN_DOCUMENT_TREE / ACTION_OPEN_DOCUMENT pick.
    /// </summary>
    public readonly struct SafPickResult
    {
        public SafPickResult(string uri, string displayName, string mimeType, bool isDirectory, bool cancelledByUser)
        {
            Uri = uri ?? string.Empty;
            DisplayName = displayName ?? string.Empty;
            MimeType = mimeType ?? string.Empty;
            IsDirectory = isDirectory;
            CancelledByUser = cancelledByUser;
        }

        public string Uri { get; }
        public string DisplayName { get; }
        public string MimeType { get; }
        public bool IsDirectory { get; }
        public bool CancelledByUser { get; }

        public bool IsSuccess => !CancelledByUser && !string.IsNullOrEmpty(Uri);

        public static SafPickResult Cancelled()
        {
            return new SafPickResult(string.Empty, string.Empty, string.Empty, false, true);
        }
    }

    /// <summary>
    /// Metadata for a single document (file or directory) inside a document provider.
    /// </summary>
    public readonly struct SafDocumentInfo
    {
        public SafDocumentInfo(string uri, string documentId, string displayName, string mimeType, int flags)
        {
            Uri = uri ?? string.Empty;
            DocumentId = documentId ?? string.Empty;
            DisplayName = displayName ?? string.Empty;
            MimeType = mimeType ?? string.Empty;
            Flags = flags;
        }

        public string Uri { get; }
        public string DocumentId { get; }
        public string DisplayName { get; }
        public string MimeType { get; }
        public int Flags { get; }

        public bool IsDirectory => (Flags & SafDocumentFlags.Directory) != 0;
        public bool IsFile => !IsDirectory;
        public bool SupportsWrite => (Flags & SafDocumentFlags.SupportsWrite) != 0;
    }

    /// <summary>
    /// A persisted URI permission held by the app
    /// (ContentResolver.getPersistedUriPermissions).
    /// </summary>
    public readonly struct SafPersistedPermission
    {
        public SafPersistedPermission(string uri, bool read, bool write)
        {
            Uri = uri ?? string.Empty;
            Read = read;
            Write = write;
        }

        public string Uri { get; }
        public bool Read { get; }
        public bool Write { get; }
    }

    /// <summary>
    /// Raw onActivityResult payload delivered by the native result bridge.
    /// On Android, RESULT_OK is -1 and RESULT_CANCELED is 0.
    /// </summary>
    public readonly struct SafActivityResult
    {
        public const int ResultOk = -1;
        public const int ResultCancelled = 0;

        public SafActivityResult(int requestCode, int resultCode, string uri, string mimeType, string displayName)
        {
            RequestCode = requestCode;
            ResultCode = resultCode;
            Uri = uri ?? string.Empty;
            MimeType = mimeType ?? string.Empty;
            DisplayName = displayName ?? string.Empty;
        }

        public int RequestCode { get; }
        public int ResultCode { get; }
        public string Uri { get; }
        public string MimeType { get; }
        public string DisplayName { get; }

        public bool IsOk => ResultCode == ResultOk && !string.IsNullOrEmpty(Uri);
    }
}
