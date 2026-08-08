using System;
using UnityEngine;

namespace NormalMapDraw.Platform.Android.Storage
{
    /// <summary>
    /// Lazily resolved Android framework constants with stable hardcoded fallbacks.
    /// The fallbacks are required because static field access can fail on some OEM
    /// builds or API levels even though these values are public framework constants.
    /// </summary>
    internal static class SafAndroidConstants
    {
        private static readonly object s_lock = new object();
        private static bool s_loaded;

        public static string ColumnDocumentId { get; private set; } = "document_id";
        public static string ColumnDisplayName { get; private set; } = "display_name";
        public static string ColumnMimeType { get; private set; } = "mime_type";
        public static string ColumnFlags { get; private set; } = "flags";
        public static int FlagDirectory { get; private set; } = 1;
        public static int FlagSupportsWrite { get; private set; } = 4;
        public static string MimeTypeDirectory { get; private set; } = "vnd.android.document/directory";
        public static string ActionOpenDocumentTree { get; private set; } = "android.intent.action.OPEN_DOCUMENT_TREE";
        public static string ActionOpenDocument { get; private set; } = "android.intent.action.OPEN_DOCUMENT";
        public static string CategoryOpenable { get; private set; } = "android.intent.category.OPENABLE";
        public static string ExtraMimeTypes { get; private set; } = "android.intent.extra.MIME_TYPES";
        public static int FlagGrantReadUriPermission { get; private set; } = 1;
        public static int FlagGrantWriteUriPermission { get; private set; } = 2;
        public static int FlagGrantPersistableUriPermission { get; private set; } = 64;

        public static void EnsureLoaded()
        {
            if (s_loaded)
            {
                return;
            }

            lock (s_lock)
            {
                if (s_loaded)
                {
                    return;
                }

                ColumnDocumentId = GetString("android.provider.DocumentsContract$Document", "COLUMN_DOCUMENT_ID", ColumnDocumentId);
                ColumnDisplayName = GetString("android.provider.DocumentsContract$Document", "COLUMN_DISPLAY_NAME", ColumnDisplayName);
                ColumnMimeType = GetString("android.provider.DocumentsContract$Document", "COLUMN_MIME_TYPE", ColumnMimeType);
                ColumnFlags = GetString("android.provider.DocumentsContract$Document", "COLUMN_FLAGS", ColumnFlags);
                FlagDirectory = GetInt("android.provider.DocumentsContract$Document", "FLAG_DIR", FlagDirectory);
                FlagSupportsWrite = GetInt("android.provider.DocumentsContract$Document", "FLAG_SUPPORTS_WRITE", FlagSupportsWrite);
                MimeTypeDirectory = GetString("android.provider.DocumentsContract$Document", "MIME_TYPE_DIR", MimeTypeDirectory);
                ActionOpenDocumentTree = GetString("android.content.Intent", "ACTION_OPEN_DOCUMENT_TREE", ActionOpenDocumentTree);
                ActionOpenDocument = GetString("android.content.Intent", "ACTION_OPEN_DOCUMENT", ActionOpenDocument);
                CategoryOpenable = GetString("android.content.Intent", "CATEGORY_OPENABLE", CategoryOpenable);
                ExtraMimeTypes = GetString("android.content.Intent", "EXTRA_MIME_TYPES", ExtraMimeTypes);
                FlagGrantReadUriPermission = GetInt("android.content.Intent", "FLAG_GRANT_READ_URI_PERMISSION", FlagGrantReadUriPermission);
                FlagGrantWriteUriPermission = GetInt("android.content.Intent", "FLAG_GRANT_WRITE_URI_PERMISSION", FlagGrantWriteUriPermission);
                FlagGrantPersistableUriPermission = GetInt("android.content.Intent", "FLAG_GRANT_PERSISTABLE_URI_PERMISSION", FlagGrantPersistableUriPermission);
                s_loaded = true;
            }
        }

        private static string GetString(string className, string fieldName, string fallback)
        {
            try
            {
                using (var cls = new AndroidJavaClass(className))
                {
                    return cls.GetStatic<string>(fieldName);
                }
            }
            catch (Exception)
            {
                return fallback;
            }
        }

        private static int GetInt(string className, string fieldName, int fallback)
        {
            try
            {
                using (var cls = new AndroidJavaClass(className))
                {
                    return cls.GetStatic<int>(fieldName);
                }
            }
            catch (Exception)
            {
                return fallback;
            }
        }
    }
}
