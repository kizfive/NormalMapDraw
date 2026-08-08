using System;
using System.Collections.Generic;
using UnityEngine;

namespace NormalMapDraw.Platform.Android.Storage
{
    /// <summary>
    /// Low-level ContentResolver + DocumentsContract access through AndroidJavaObject.
    /// Every method guards Java exceptions and translates them into SafBridgeException.
    /// </summary>
    internal static class SafContentResolver
    {
        private static AndroidJavaObject AcquireResolver()
        {
            return SafJavaGuard.Run("Activity.getContentResolver", () =>
            {
                using (var activity = SafPlatform.CurrentActivity)
                {
                    var resolver = activity.Call<AndroidJavaObject>("getContentResolver");
                    if (resolver == null)
                    {
                        throw new SafBridgeException(SafErrorCode.Lifecycle, "ContentResolver is unavailable.");
                    }

                    return resolver;
                }
            });
        }

        public static AndroidJavaObject ParseUri(string uri)
        {
            return SafJavaGuard.Run("Uri.parse", () =>
            {
                using (var uriClass = new AndroidJavaClass("android.net.Uri"))
                {
                    return uriClass.CallStatic<AndroidJavaObject>("parse", uri);
                }
            });
        }

        private static AndroidJavaClass DocumentsContract()
        {
            return new AndroidJavaClass("android.provider.DocumentsContract");
        }

        public static SafCursor QueryDocumentChildren(SafUriRef parent, string parentDocumentId, string[] projection)
        {
            return SafJavaGuard.Run("ContentResolver.query(children)", () =>
            {
                using (var resolver = AcquireResolver())
                using (var queryUri = BuildChildrenUri(parent, parentDocumentId))
                {
                    var cursor = resolver.Call<AndroidJavaObject>("query", queryUri, projection, null, null, null);
                    return cursor == null ? null : new SafCursor(cursor);
                }
            });
        }

        public static SafCursor QueryDocument(SafUriRef document, string[] projection)
        {
            return SafJavaGuard.Run("ContentResolver.query(document)", () =>
            {
                using (var resolver = AcquireResolver())
                using (var uri = ParseUri(document.Uri))
                {
                    var cursor = resolver.Call<AndroidJavaObject>("query", uri, projection, null, null, null);
                    return cursor == null ? null : new SafCursor(cursor);
                }
            });
        }

        public static string GetTreeDocumentId(string treeUri)
        {
            return SafJavaGuard.Run("DocumentsContract.getTreeDocumentId", () =>
            {
                using (var uri = ParseUri(treeUri))
                using (var contract = DocumentsContract())
                {
                    return contract.CallStatic<string>("getTreeDocumentId", uri);
                }
            });
        }

        public static string GetDocumentId(string documentUri)
        {
            return SafJavaGuard.Run("DocumentsContract.getDocumentId", () =>
            {
                using (var uri = ParseUri(documentUri))
                using (var contract = DocumentsContract())
                {
                    return contract.CallStatic<string>("getDocumentId", uri);
                }
            });
        }

        public static string BuildDocumentUriUsingTree(string treeUri, string documentId)
        {
            return SafJavaGuard.Run("DocumentsContract.buildDocumentUriUsingTree", () =>
            {
                using (var uri = ParseUri(treeUri))
                using (var contract = DocumentsContract())
                using (var built = contract.CallStatic<AndroidJavaObject>("buildDocumentUriUsingTree", uri, documentId))
                {
                    return built == null ? null : built.Call<string>("toString");
                }
            });
        }

        public static string BuildDocumentUri(string authority, string documentId)
        {
            return SafJavaGuard.Run("DocumentsContract.buildDocumentUri", () =>
            {
                using (var contract = DocumentsContract())
                using (var built = contract.CallStatic<AndroidJavaObject>("buildDocumentUri", authority, documentId))
                {
                    return built == null ? null : built.Call<string>("toString");
                }
            });
        }

        public static string CreateDocument(string parentTreeUri, string mimeType, string displayName)
        {
            return SafJavaGuard.Run("DocumentsContract.createDocument", () =>
            {
                using (var resolver = AcquireResolver())
                using (var parentUri = ParseUri(parentTreeUri))
                using (var contract = DocumentsContract())
                using (var created = contract.CallStatic<AndroidJavaObject>("createDocument", resolver, parentUri, mimeType, displayName))
                {
                    return created == null ? null : created.Call<string>("toString");
                }
            });
        }

        public static void DeleteDocument(string documentUri)
        {
            SafJavaGuard.Run("DocumentsContract.deleteDocument", () =>
            {
                using (var resolver = AcquireResolver())
                using (var uri = ParseUri(documentUri))
                using (var contract = DocumentsContract())
                {
                    bool deleted = contract.CallStatic<bool>("deleteDocument", resolver, uri);
                    if (!deleted)
                    {
                        throw new SafBridgeException(SafErrorCode.Io,
                            $"The document provider refused to delete {documentUri}.");
                    }
                }
            });
        }

        public static AndroidJavaObject OpenInputStream(string documentUri)
        {
            return SafJavaGuard.Run("ContentResolver.openInputStream", () =>
            {
                using (var resolver = AcquireResolver())
                using (var uri = ParseUri(documentUri))
                {
                    return resolver.Call<AndroidJavaObject>("openInputStream", uri);
                }
            });
        }

        public static AndroidJavaObject OpenOutputStream(string documentUri, string mode)
        {
            return SafJavaGuard.Run("ContentResolver.openOutputStream", () =>
            {
                using (var resolver = AcquireResolver())
                using (var uri = ParseUri(documentUri))
                {
                    return resolver.Call<AndroidJavaObject>("openOutputStream", uri, mode);
                }
            });
        }

        public static void TakePersistableUriPermission(string uri, int flags)
        {
            SafJavaGuard.Run("ContentResolver.takePersistableUriPermission", () =>
            {
                using (var resolver = AcquireResolver())
                using (var parsed = ParseUri(uri))
                {
                    resolver.Call("takePersistableUriPermission", parsed, flags);
                }
            });
        }

        public static void ReleasePersistableUriPermission(string uri, int flags)
        {
            SafJavaGuard.Run("ContentResolver.releasePersistableUriPermission", () =>
            {
                using (var resolver = AcquireResolver())
                using (var parsed = ParseUri(uri))
                {
                    resolver.Call("releasePersistableUriPermission", parsed, flags);
                }
            });
        }

        public static List<SafPersistedPermission> GetPersistedUriPermissions()
        {
            return SafJavaGuard.Run("ContentResolver.getPersistedUriPermissions", () =>
            {
                var result = new List<SafPersistedPermission>();
                using (var resolver = AcquireResolver())
                using (var permissions = resolver.Call<AndroidJavaObject>("getPersistedUriPermissions"))
                {
                    if (permissions == null)
                    {
                        return result;
                    }

                    int count = permissions.Call<int>("size");
                    for (int i = 0; i < count; i++)
                    {
                        using (var permission = permissions.Call<AndroidJavaObject>("get", i))
                        {
                            if (permission == null)
                            {
                                continue;
                            }

                            using (var uri = permission.Call<AndroidJavaObject>("getUri"))
                            {
                                if (uri == null)
                                {
                                    continue;
                                }

                                string uriString = uri.Call<string>("toString");
                                bool read = permission.Call<bool>("isReadPermission");
                                bool write = permission.Call<bool>("isWritePermission");
                                result.Add(new SafPersistedPermission(uriString, read, write));
                            }
                        }
                    }
                }

                return result;
            });
        }

        private static AndroidJavaObject BuildChildrenUri(SafUriRef parent, string parentDocumentId)
        {
            if (parent.IsTree)
            {
                using (var treeUri = ParseUri(parent.Uri))
                using (var contract = DocumentsContract())
                {
                    return contract.CallStatic<AndroidJavaObject>("buildChildDocumentsUriUsingTree", treeUri, parentDocumentId);
                }
            }

            using (var contract = DocumentsContract())
            {
                return contract.CallStatic<AndroidJavaObject>("buildChildDocumentsUri", parent.Authority, parentDocumentId);
            }
        }
    }
}
