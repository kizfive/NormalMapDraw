using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

namespace NormalMapDraw.Platform.Android.Storage
{
    /// <summary>
    /// Android Storage Access Framework bridge.
    ///
    /// Scope:
    ///  - ACTION_OPEN_DOCUMENT_TREE / ACTION_OPEN_DOCUMENT picks (needs the tiny
    ///    native SafResultActivity for result delivery; see SafNativeContract).
    ///  - Persisted read/write URI permissions.
    ///  - Directory listing, per-segment relative resolution, create/delete and
    ///    Stream wrappers over ContentResolver input/output streams.
    ///
    /// Paths reject '..', absolute paths, drive letters/URI schemes and control
    /// characters; Japanese/Unicode names pass through untouched. All entry points
    /// throw PlatformNotSupportedException on non-Android platforms (including the
    /// Unity Editor). No network permission is required or requested.
    /// </summary>
    public static class SafStorageBridge
    {
        private const string LogTag = "[NormalMapDraw SAF]";
        private const int MaxLateResults = 64;

        private static readonly object s_pendingLock = new object();
        private static readonly object s_pumpLock = new object();
        private static readonly Dictionary<int, PendingEntry> s_pending = new Dictionary<int, PendingEntry>();
        private static readonly List<SafActivityResult> s_lateResults = new List<SafActivityResult>();
        private static int s_nextRequestCode = 10000;
        private static SafResultPump s_pump;

        private sealed class PendingEntry
        {
            public TaskCompletionSource<SafPickResult> Tcs;
            public CancellationTokenRegistration Registration;
        }

        /// <summary>
        /// How long a pick may stay open before the request is cancelled.
        /// Zero disables the timeout. Defaults to 30 minutes.
        /// </summary>
        public static TimeSpan PickTimeout { get; set; } = TimeSpan.FromMinutes(30);

        // ---------------------------------------------------------------- picks

        public static Task<SafPickResult> RequestDirectoryAsync(CancellationToken cancellationToken = default)
        {
            return RequestPickAsync(SafNativeContract.ActionDocumentTree, null, null, cancellationToken);
        }

        public static Task<SafPickResult> RequestFileAsync(string mimeType = null, string[] mimeTypes = null,
            CancellationToken cancellationToken = default)
        {
            return RequestPickAsync(SafNativeContract.ActionDocument, mimeType, mimeTypes, cancellationToken);
        }

        private static async Task<SafPickResult> RequestPickAsync(string action, string mimeType, string[] mimeTypes,
            CancellationToken cancellationToken)
        {
            SafPlatform.EnsureAndroidRuntime();
            EnsureResultPump();

            int requestCode = Interlocked.Increment(ref s_nextRequestCode);
            using (CancellationTokenSource lifetime = CreateLifetime(cancellationToken, out CancellationToken effectiveToken))
            {
                PendingEntry entry = RegisterPending(requestCode, effectiveToken);
                try
                {
                    if (action == SafNativeContract.ActionDocumentTree)
                    {
                        SafNativeLauncher.LaunchDocumentTree(requestCode);
                    }
                    else
                    {
                        SafNativeLauncher.LaunchDocument(requestCode, mimeType, mimeTypes);
                    }
                }
                catch
                {
                    RemovePending(requestCode, entry);
                    throw;
                }

                return await entry.Tcs.Task.ConfigureAwait(false);
            }
        }

        private static CancellationTokenSource CreateLifetime(CancellationToken external, out CancellationToken effective)
        {
            if (PickTimeout > TimeSpan.Zero)
            {
                var linked = CancellationTokenSource.CreateLinkedTokenSource(external);
                linked.CancelAfter(PickTimeout);
                effective = linked.Token;
                return linked;
            }

            effective = external;
            return null;
        }

        // ------------------------------------------------- listing and resolution

        public static IReadOnlyList<SafDocumentInfo> ListChildren(string uri)
        {
            SafPlatform.EnsureAndroidRuntime();
            SafAndroidConstants.EnsureLoaded();
            var parent = SafUriRef.ParseOrThrow(uri, nameof(uri));
            string parentDocumentId = parent.IsTree
                ? SafContentResolver.GetTreeDocumentId(parent.Uri)
                : SafContentResolver.GetDocumentId(parent.Uri);
            return QueryChildren(parent, parentDocumentId);
        }

        public static Task<IReadOnlyList<SafDocumentInfo>> ListChildrenAsync(string uri,
            CancellationToken cancellationToken = default)
        {
            SafPlatform.EnsureAndroidRuntime();
            return Task.Run(() => ListChildren(uri), cancellationToken);
        }

        public static SafDocumentInfo? FindChild(string parentUri, string displayName)
        {
            SafPlatform.EnsureAndroidRuntime();
            SafPath.ValidateSegment(displayName, nameof(displayName));
            var parent = SafUriRef.ParseOrThrow(parentUri, nameof(parentUri));
            string parentDocumentId = parent.IsTree
                ? SafContentResolver.GetTreeDocumentId(parent.Uri)
                : SafContentResolver.GetDocumentId(parent.Uri);
            return FindChildByName(parent, parentDocumentId, displayName);
        }

        public static Task<SafDocumentInfo?> FindChildAsync(string parentUri, string displayName,
            CancellationToken cancellationToken = default)
        {
            SafPlatform.EnsureAndroidRuntime();
            return Task.Run(() => FindChild(parentUri, displayName), cancellationToken);
        }

        public static SafDocumentInfo? ResolveRelative(string baseTreeUri, string relativePath)
        {
            SafPlatform.EnsureAndroidRuntime();
            SafAndroidConstants.EnsureLoaded();
            var tree = SafUriRef.ParseOrThrow(baseTreeUri, nameof(baseTreeUri));
            tree.RequireTree();
            IReadOnlyList<string> segments = SafPath.Normalize(relativePath);
            if (segments.Count == 0)
            {
                return QueryDocumentInfo(tree.Uri);
            }

            string treeUri = tree.Uri;
            string parentDocumentId = SafContentResolver.GetTreeDocumentId(treeUri);
            SafDocumentInfo? current = null;
            for (int i = 0; i < segments.Count; i++)
            {
                string segment = segments[i];
                var parent = SafUriRef.ParseOrThrow(treeUri, nameof(baseTreeUri));
                current = FindChildByName(parent, parentDocumentId, segment);
                if (!current.HasValue)
                {
                    throw new SafDocumentNotFoundException(treeUri, relativePath, segment);
                }

                if (i < segments.Count - 1)
                {
                    if (!current.Value.IsDirectory)
                    {
                        throw new SafDocumentNotFoundException(treeUri, relativePath,
                            segment + " is not a directory");
                    }

                    parentDocumentId = current.Value.DocumentId;
                }
            }

            return current;
        }

        public static Task<SafDocumentInfo?> ResolveRelativeAsync(string baseTreeUri, string relativePath,
            CancellationToken cancellationToken = default)
        {
            SafPlatform.EnsureAndroidRuntime();
            return Task.Run(() => ResolveRelative(baseTreeUri, relativePath), cancellationToken);
        }

        public static SafDocumentInfo? GetDocumentInfo(string documentUri)
        {
            SafPlatform.EnsureAndroidRuntime();
            return QueryDocumentInfo(SafUriRef.ParseOrThrow(documentUri, nameof(documentUri)));
        }

        public static Task<SafDocumentInfo?> GetDocumentInfoAsync(string documentUri,
            CancellationToken cancellationToken = default)
        {
            SafPlatform.EnsureAndroidRuntime();
            return Task.Run(() => GetDocumentInfo(documentUri), cancellationToken);
        }

        public static SafDocumentInfo CreateDirectory(string parentTreeUri, string displayName)
        {
            SafPlatform.EnsureAndroidRuntime();
            SafAndroidConstants.EnsureLoaded();
            var parent = SafUriRef.ParseOrThrow(parentTreeUri, nameof(parentTreeUri));
            parent.RequireTree();
            SafPath.ValidateSegment(displayName, nameof(displayName));

            string treeUri = parent.Uri;
            string parentDocumentId = SafContentResolver.GetTreeDocumentId(treeUri);
            var existing = FindChildByName(parent, parentDocumentId, displayName);
            if (existing.HasValue)
            {
                if (!existing.Value.IsDirectory)
                {
                    throw new SafBridgeException(SafErrorCode.InvalidDocument,
                        $"A document named '{displayName}' already exists and is not a directory.");
                }

                return existing.Value;
            }

            string created = SafContentResolver.CreateDocument(treeUri, SafAndroidConstants.MimeTypeDirectory, displayName);
            if (string.IsNullOrEmpty(created))
            {
                throw new SafBridgeException(SafErrorCode.Io,
                    $"The document provider refused to create directory '{displayName}'.");
            }

            return QueryDocumentInfo(SafUriRef.ParseOrThrow(created, "created")) ??
                   new SafDocumentInfo(created, SafContentResolver.GetDocumentId(created), displayName,
                       SafAndroidConstants.MimeTypeDirectory, SafDocumentFlags.Directory);
        }

        public static Task<SafDocumentInfo> CreateDirectoryAsync(string parentTreeUri, string displayName,
            CancellationToken cancellationToken = default)
        {
            SafPlatform.EnsureAndroidRuntime();
            return Task.Run(() => CreateDirectory(parentTreeUri, displayName), cancellationToken);
        }

        // ---------------------------------------------------------------- streams

        public static Stream OpenRead(string uri)
        {
            SafPlatform.EnsureAndroidRuntime();
            var doc = SafUriRef.ParseOrThrow(uri, nameof(uri));
            AndroidJavaObject inputStream = SafContentResolver.OpenInputStream(doc.Uri);
            if (inputStream == null)
            {
                throw new SafBridgeException(SafErrorCode.Io,
                    $"ContentResolver.openInputStream returned null for {doc.Uri}.");
            }

            return new SafReadStream(inputStream, doc.Uri);
        }

        public static Task<Stream> OpenReadAsync(string uri, CancellationToken cancellationToken = default)
        {
            SafPlatform.EnsureAndroidRuntime();
            return Task.Run(() => OpenRead(uri), cancellationToken);
        }

        /// <summary>
        /// Creates a document under a tree and opens it for writing.
        /// When overwriteExisting is true an existing file with the same display name
        /// is deleted first; deletion and creation are two separate provider calls.
        /// </summary>
        public static Stream CreateWrite(string parentTreeUri, string displayName,
            string mimeType = "application/octet-stream", bool overwriteExisting = false)
        {
            SafPlatform.EnsureAndroidRuntime();
            SafAndroidConstants.EnsureLoaded();
            var parent = SafUriRef.ParseOrThrow(parentTreeUri, nameof(parentTreeUri));
            parent.RequireTree();
            SafPath.ValidateSegment(displayName, nameof(displayName));

            string treeUri = parent.Uri;
            string parentDocumentId = SafContentResolver.GetTreeDocumentId(treeUri);
            if (overwriteExisting)
            {
                var existing = FindChildByName(parent, parentDocumentId, displayName);
                if (existing.HasValue && existing.Value.IsFile)
                {
                    SafContentResolver.DeleteDocument(existing.Value.Uri);
                }
            }

            string effectiveMime = string.IsNullOrWhiteSpace(mimeType) ? "application/octet-stream" : mimeType;
            string created = SafContentResolver.CreateDocument(treeUri, effectiveMime, displayName);
            if (string.IsNullOrEmpty(created))
            {
                throw new SafBridgeException(SafErrorCode.Io,
                    $"The document provider refused to create document '{displayName}'.");
            }

            AndroidJavaObject outputStream = SafContentResolver.OpenOutputStream(created, "w");
            if (outputStream == null)
            {
                throw new SafBridgeException(SafErrorCode.Io,
                    $"ContentResolver.openOutputStream returned null for {created}.");
            }

            return new SafWriteStream(outputStream, created);
        }

        public static Task<Stream> CreateWriteAsync(string parentTreeUri, string displayName,
            string mimeType = "application/octet-stream", bool overwriteExisting = false,
            CancellationToken cancellationToken = default)
        {
            SafPlatform.EnsureAndroidRuntime();
            return Task.Run(() => CreateWrite(parentTreeUri, displayName, mimeType, overwriteExisting), cancellationToken);
        }

        // ------------------------------------------------------------ permissions

        /// <summary>
        /// Persists the granted read/write URI permission. If the provider granted
        /// only one direction, the denied direction is silently skipped.
        /// </summary>
        public static void TakePersistablePermission(string uri, bool read = true, bool write = true)
        {
            SafPlatform.EnsureAndroidRuntime();
            var doc = SafUriRef.ParseOrThrow(uri, nameof(uri));
            int flags = PermissionFlags(read, write);
            if (flags == 0)
            {
                return;
            }

            try
            {
                SafContentResolver.TakePersistableUriPermission(doc.Uri, flags);
                return;
            }
            catch (SafPermissionDeniedException) when (read && write)
            {
                // Some providers grant only one direction; fall back below.
            }

            if (read)
            {
                TryTakePersistable(doc.Uri, SafAndroidConstants.FlagGrantReadUriPermission);
            }

            if (write)
            {
                TryTakePersistable(doc.Uri, SafAndroidConstants.FlagGrantWriteUriPermission);
            }
        }

        public static Task TakePersistablePermissionAsync(string uri, bool read = true, bool write = true,
            CancellationToken cancellationToken = default)
        {
            SafPlatform.EnsureAndroidRuntime();
            return Task.Run(() => TakePersistablePermission(uri, read, write), cancellationToken);
        }

        public static void ReleasePersistablePermission(string uri, bool read = true, bool write = true)
        {
            SafPlatform.EnsureAndroidRuntime();
            var doc = SafUriRef.ParseOrThrow(uri, nameof(uri));
            int flags = PermissionFlags(read, write);
            if (flags == 0)
            {
                return;
            }

            SafContentResolver.ReleasePersistableUriPermission(doc.Uri, flags);
        }

        public static Task ReleasePersistablePermissionAsync(string uri, bool read = true, bool write = true,
            CancellationToken cancellationToken = default)
        {
            SafPlatform.EnsureAndroidRuntime();
            return Task.Run(() => ReleasePersistablePermission(uri, read, write), cancellationToken);
        }

        public static IReadOnlyList<SafPersistedPermission> GetPersistedPermissions()
        {
            SafPlatform.EnsureAndroidRuntime();
            return SafContentResolver.GetPersistedUriPermissions();
        }

        public static Task<IReadOnlyList<SafPersistedPermission>> GetPersistedPermissionsAsync(
            CancellationToken cancellationToken = default)
        {
            SafPlatform.EnsureAndroidRuntime();
            return Task.Run(
                () => (IReadOnlyList<SafPersistedPermission>)SafContentResolver.GetPersistedUriPermissions(),
                cancellationToken);
        }

        public static bool HasPersistedPermission(string uri, bool read = false, bool write = false)
        {
            SafPlatform.EnsureAndroidRuntime();
            var doc = SafUriRef.ParseOrThrow(uri, nameof(uri));
            foreach (var permission in GetPersistedPermissions())
            {
                if (string.Equals(permission.Uri, doc.Uri, StringComparison.Ordinal))
                {
                    if (read && !permission.Read)
                    {
                        return false;
                    }

                    if (write && !permission.Write)
                    {
                        return false;
                    }

                    return true;
                }
            }

            return false;
        }

        // ----------------------------------------------------------- result flow

        /// <summary>
        /// Delivers a pick result from any host-provided delivery path (for example a
        /// custom UnitySendMessage receiver). The bridge also auto-persists the URI
        /// permission for successful picks.
        /// </summary>
        public static void SubmitActivityResult(SafActivityResult result)
        {
            bool validUri = SafUri.IsValid(result.Uri);
            if (result.IsOk && validUri)
            {
                try
                {
                    TakePersistablePermission(result.Uri, true, true);
                }
                catch (Exception ex)
                {
                    Debug.LogWarning(LogTag + " Failed to persist URI permission for " + result.Uri + ": " + ex.Message);
                }
            }

            SafPickResult pick = result.IsOk && validUri
                ? new SafPickResult(result.Uri, result.DisplayName, result.MimeType, SafUri.IsTreeUri(result.Uri), false)
                : SafPickResult.Cancelled();

            PendingEntry entry = null;
            lock (s_pendingLock)
            {
                if (s_pending.TryGetValue(result.RequestCode, out entry))
                {
                    s_pending.Remove(result.RequestCode);
                }
                else
                {
                    entry = null;
                    if (s_lateResults.Count >= MaxLateResults)
                    {
                        s_lateResults.RemoveAt(0);
                    }

                    s_lateResults.Add(result);
                }
            }

            if (entry != null)
            {
                entry.Registration.Dispose();
                entry.Tcs.TrySetResult(pick);
            }
        }

        internal static void SubmitNativePayload(string json)
        {
            if (!SafNativePayload.TryParse(json, out SafNativePayload payload, out string error))
            {
                Debug.LogWarning(LogTag + " Ignoring malformed native result payload: " + error);
                return;
            }

            SubmitActivityResult(payload.ToActivityResult());
        }

        /// <summary>
        /// Pulls a result that arrived after its request was cancelled or otherwise
        /// no longer pending. Useful for hosts that reinstall the pump after a
        /// process restart.
        /// </summary>
        public static bool TryTakePendingResult(int requestCode, out SafActivityResult result)
        {
            lock (s_pendingLock)
            {
                for (int i = 0; i < s_lateResults.Count; i++)
                {
                    if (s_lateResults[i].RequestCode == requestCode)
                    {
                        result = s_lateResults[i];
                        s_lateResults.RemoveAt(i);
                        return true;
                    }
                }

                result = default(SafActivityResult);
                return false;
            }
        }

        // ------------------------------------------------------ pump and lifecycle

        public static void EnsureResultPump()
        {
            SafPlatform.EnsureAndroidRuntime();
            lock (s_pumpLock)
            {
                if (s_pump != null)
                {
                    return;
                }

                s_pump = SafResultPump.CreateAndInstall();
            }
        }

        internal static void NotifyResultPumpDestroyed(SafResultPump pump)
        {
            lock (s_pumpLock)
            {
                if (ReferenceEquals(s_pump, pump))
                {
                    s_pump = null;
                }
            }
        }

        /// <summary>
        /// Cancels all pending pick requests, clears late results and destroys the
        /// hidden result pump. Safe to call on app shutdown.
        /// </summary>
        public static void Shutdown()
        {
            PendingEntry[] pending;
            lock (s_pendingLock)
            {
                pending = new PendingEntry[s_pending.Count];
                int i = 0;
                foreach (var pair in s_pending)
                {
                    pending[i++] = pair.Value;
                }

                s_pending.Clear();
                s_lateResults.Clear();
            }

            var cancelled = new CancellationToken(true);
            foreach (var entry in pending)
            {
                entry.Registration.Dispose();
                entry.Tcs.TrySetCanceled(cancelled);
            }

            SafResultPump pump;
            lock (s_pumpLock)
            {
                pump = s_pump;
                s_pump = null;
            }

            if (pump != null)
            {
                Object.Destroy(pump.gameObject);
            }
        }

        // ---------------------------------------------------------------- helpers

        private static List<SafDocumentInfo> QueryChildren(SafUriRef parent, string parentDocumentId)
        {
            var result = new List<SafDocumentInfo>();
            string[] projection = BuildProjection();
            using (var cursor = SafContentResolver.QueryDocumentChildren(parent, parentDocumentId, projection))
            {
                if (cursor == null)
                {
                    return result;
                }

                int idIndex = cursor.GetColumnIndex(SafAndroidConstants.ColumnDocumentId);
                int nameIndex = cursor.GetColumnIndex(SafAndroidConstants.ColumnDisplayName);
                int mimeIndex = cursor.GetColumnIndex(SafAndroidConstants.ColumnMimeType);
                int flagsIndex = cursor.GetColumnIndex(SafAndroidConstants.ColumnFlags);
                while (cursor.MoveToNext())
                {
                    string documentId = idIndex >= 0 ? cursor.GetString(idIndex) : null;
                    if (string.IsNullOrEmpty(documentId))
                    {
                        continue;
                    }

                    string childUri = BuildChildUri(parent, documentId);
                    string displayName = nameIndex >= 0 ? cursor.GetString(nameIndex) ?? string.Empty : string.Empty;
                    string mimeType = mimeIndex >= 0 ? cursor.GetString(mimeIndex) ?? string.Empty : string.Empty;
                    int flags = flagsIndex >= 0 ? cursor.GetInt(flagsIndex) : 0;
                    result.Add(new SafDocumentInfo(childUri, documentId, displayName, mimeType, flags));
                }
            }

            return result;
        }

        private static SafDocumentInfo? QueryDocumentInfo(string documentUri)
        {
            return QueryDocumentInfo(SafUriRef.ParseOrThrow(documentUri, nameof(documentUri)));
        }

        private static SafDocumentInfo? QueryDocumentInfo(SafUriRef document)
        {
            using (var cursor = SafContentResolver.QueryDocument(document, BuildProjection()))
            {
                if (cursor == null || !cursor.MoveToNext())
                {
                    return null;
                }

                int idIndex = cursor.GetColumnIndex(SafAndroidConstants.ColumnDocumentId);
                int nameIndex = cursor.GetColumnIndex(SafAndroidConstants.ColumnDisplayName);
                int mimeIndex = cursor.GetColumnIndex(SafAndroidConstants.ColumnMimeType);
                int flagsIndex = cursor.GetColumnIndex(SafAndroidConstants.ColumnFlags);

                string documentId = idIndex >= 0 ? cursor.GetString(idIndex) : null;
                if (string.IsNullOrEmpty(documentId))
                {
                    documentId = document.IsTree
                        ? SafContentResolver.GetTreeDocumentId(document.Uri)
                        : SafContentResolver.GetDocumentId(document.Uri);
                }

                string displayName = nameIndex >= 0 ? cursor.GetString(nameIndex) ?? string.Empty : string.Empty;
                string mimeType = mimeIndex >= 0 ? cursor.GetString(mimeIndex) ?? string.Empty : string.Empty;
                int flags = flagsIndex >= 0 ? cursor.GetInt(flagsIndex) : 0;
                return new SafDocumentInfo(document.Uri, documentId ?? string.Empty, displayName, mimeType, flags);
            }
        }

        private static SafDocumentInfo? FindChildByName(SafUriRef parent, string parentDocumentId, string displayName)
        {
            foreach (var child in QueryChildren(parent, parentDocumentId))
            {
                if (string.Equals(child.DisplayName, displayName, StringComparison.Ordinal))
                {
                    return child;
                }
            }

            return null;
        }

        private static string BuildChildUri(SafUriRef parent, string documentId)
        {
            return parent.IsTree
                ? SafContentResolver.BuildDocumentUriUsingTree(parent.Uri, documentId)
                : SafContentResolver.BuildDocumentUri(parent.Authority, documentId);
        }

        private static string[] BuildProjection()
        {
            return new[]
            {
                SafAndroidConstants.ColumnDocumentId,
                SafAndroidConstants.ColumnDisplayName,
                SafAndroidConstants.ColumnMimeType,
                SafAndroidConstants.ColumnFlags
            };
        }

        private static PendingEntry RegisterPending(int requestCode, CancellationToken token)
        {
            var entry = new PendingEntry { Tcs = new TaskCompletionSource<SafPickResult>() };
            lock (s_pendingLock)
            {
                s_pending[requestCode] = entry;
            }

            entry.Registration = token.Register(() => CancelPending(requestCode, entry, token));
            return entry;
        }

        private static void CancelPending(int requestCode, PendingEntry entry, CancellationToken token)
        {
            lock (s_pendingLock)
            {
                if (s_pending.TryGetValue(requestCode, out var current) && ReferenceEquals(current, entry))
                {
                    s_pending.Remove(requestCode);
                }
            }

            entry.Tcs.TrySetCanceled(token);
        }

        private static void RemovePending(int requestCode, PendingEntry entry)
        {
            lock (s_pendingLock)
            {
                if (s_pending.TryGetValue(requestCode, out var current) && ReferenceEquals(current, entry))
                {
                    s_pending.Remove(requestCode);
                }
            }

            entry.Registration.Dispose();
        }

        private static void TryTakePersistable(string uri, int flag)
        {
            try
            {
                SafContentResolver.TakePersistableUriPermission(uri, flag);
            }
            catch (SafPermissionDeniedException)
            {
                // The flag was not granted by the provider; expected for read-only providers.
            }
        }

        private static int PermissionFlags(bool read, bool write)
        {
            int flags = 0;
            if (read)
            {
                flags |= SafAndroidConstants.FlagGrantReadUriPermission;
            }

            if (write)
            {
                flags |= SafAndroidConstants.FlagGrantWriteUriPermission;
            }

            return flags;
        }
    }
}
