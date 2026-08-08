using System;
using UnityEngine;

namespace NormalMapDraw.Platform.Android.Storage
{
    /// <summary>
    /// Minimal native callback contract.
    ///
    /// Pure C# can launch ACTION_OPEN_DOCUMENT_TREE / ACTION_OPEN_DOCUMENT and can
    /// perform all document listing, resolution, stream and permission operations.
    /// However, onActivityResult is delivered to the Android Activity, not to C#,
    /// so receiving the pick result reliably requires one tiny Java Activity:
    ///
    ///   com.normalmapdraw.platform.SafResultActivity
    ///
    /// declared in the merged manifest (see README.md in this folder). The bridge
    /// launches that Activity with the fully built SAF Intent embedded as the
    /// "nmd.saf.intent" Parcelable extra; the Activity starts it, forwards the
    /// result as JSON to this C# layer (UnitySendMessage + static poll queue) and
    /// finishes. Without that Activity, pick requests fail fast with
    /// SafNativeBridgeMissingException while every other bridge API still works.
    /// </summary>
    public static class SafNativeContract
    {
        public const string ResultActivityClassName = "com.normalmapdraw.platform.SafResultActivity";
        public const string ResultActivityActionExtra = "nmd.saf.action";
        public const string ResultActivityRequestCodeExtra = "nmd.saf.requestCode";
        public const string ResultActivityIntentExtra = "nmd.saf.intent";
        public const string ActionDocumentTree = "document_tree";
        public const string ActionDocument = "document";
        public const string PollResultMethod = "pollResult";
        public const string ClearResultsMethod = "clearResults";
        public const string DefaultPumpGameObjectName = "NormalMapDrawSafPump";
        public const string UnitySendMessageMethodName = "OnSafNativeResult";

        public const string HostIntegrationGuide =
            "Add the documented ~60-line Java Activity 'com.normalmapdraw.platform.SafResultActivity' " +
            "(see Assets/NormalMapDraw/Runtime/Platform/Android/Storage/README.md) and declare it in the " +
            "merged AndroidManifest with android:exported=\"false\". Without it, ACTION_OPEN_DOCUMENT(_TREE) " +
            "results cannot be delivered to C#. Document-tree listing, relative resolution, streams and " +
            "permission persistence work without the native piece.";
    }

    /// <summary>
    /// Flat JSON envelope exchanged with the native result Activity.
    /// Field names are part of the contract and must match the Java side exactly.
    /// </summary>
    [Serializable]
    public sealed class SafNativePayloadDto
    {
        public int requestCode;
        public int resultCode;
        public string uri;
        public string mimeType;
        public string displayName;
    }

    public readonly struct SafNativePayload
    {
        public SafNativePayload(int requestCode, int resultCode, string uri, string mimeType, string displayName)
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

        public static bool TryParse(string json, out SafNativePayload payload, out string error)
        {
            payload = default(SafNativePayload);
            error = null;
            if (string.IsNullOrWhiteSpace(json))
            {
                error = "Native payload is empty.";
                return false;
            }

            try
            {
                SafNativePayloadDto dto = JsonUtility.FromJson<SafNativePayloadDto>(json);
                if (dto == null)
                {
                    error = "Native payload did not deserialize.";
                    return false;
                }

                if (dto.requestCode <= 0)
                {
                    error = "Native payload has an invalid requestCode.";
                    return false;
                }

                payload = new SafNativePayload(dto.requestCode, dto.resultCode,
                    dto.uri ?? string.Empty, dto.mimeType ?? string.Empty, dto.displayName ?? string.Empty);
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        public string ToJson()
        {
            return JsonUtility.ToJson(new SafNativePayloadDto
            {
                requestCode = RequestCode,
                resultCode = ResultCode,
                uri = Uri,
                mimeType = MimeType,
                displayName = DisplayName
            });
        }

        public SafActivityResult ToActivityResult()
        {
            return new SafActivityResult(RequestCode, ResultCode, Uri, MimeType, DisplayName);
        }
    }

    /// <summary>
    /// Builds the ACTION_OPEN_DOCUMENT_TREE / ACTION_OPEN_DOCUMENT Intent in C# and
    /// starts the native result Activity through AndroidJavaObject.
    /// </summary>
    internal static class SafNativeLauncher
    {
        public static void LaunchDocumentTree(int requestCode)
        {
            Launch(requestCode, SafNativeContract.ActionDocumentTree, null, null);
        }

        public static void LaunchDocument(int requestCode, string mimeType, string[] mimeTypes)
        {
            Launch(requestCode, SafNativeContract.ActionDocument, mimeType, mimeTypes);
        }

        private static void Launch(int requestCode, string action, string mimeType, string[] mimeTypes)
        {
            SafPlatform.EnsureAndroidRuntime();
            SafAndroidConstants.EnsureLoaded();

            AndroidJavaObject activityClass;
            try
            {
                using (var classClass = new AndroidJavaClass("java.lang.Class"))
                {
                    activityClass = classClass.CallStatic<AndroidJavaObject>("forName", SafNativeContract.ResultActivityClassName);
                }
            }
            catch (Exception ex)
            {
                throw new SafNativeBridgeMissingException(SafNativeContract.ResultActivityClassName,
                    "The SAF native result Activity is not installed. " + SafNativeContract.HostIntegrationGuide, ex);
            }

            using (activityClass)
            using (var context = SafPlatform.CurrentActivity)
            using (var targetIntent = BuildTargetIntent(action, mimeType, mimeTypes))
            using (var hostIntent = new AndroidJavaObject("android.content.Intent", context, activityClass))
            {
                try
                {
                    hostIntent.Call("putExtra", SafNativeContract.ResultActivityRequestCodeExtra, requestCode);
                    hostIntent.Call("putExtra", SafNativeContract.ResultActivityActionExtra, action);
                    hostIntent.Call("putExtra", SafNativeContract.ResultActivityIntentExtra, targetIntent);
                    context.Call("startActivity", hostIntent);
                }
                catch (Exception ex)
                {
                    throw SafJavaErrors.Classify("Starting SAF result Activity", ex);
                }
            }
        }

        private static AndroidJavaObject BuildTargetIntent(string action, string mimeType, string[] mimeTypes)
        {
            var intent = new AndroidJavaObject("android.content.Intent");
            try
            {
                if (action == SafNativeContract.ActionDocumentTree)
                {
                    intent.Call("setAction", SafAndroidConstants.ActionOpenDocumentTree);
                }
                else
                {
                    intent.Call("setAction", SafAndroidConstants.ActionOpenDocument);
                    intent.Call("addCategory", SafAndroidConstants.CategoryOpenable);
                    string firstMime = mimeType;
                    if (mimeTypes != null && mimeTypes.Length > 0)
                    {
                        if (string.IsNullOrEmpty(firstMime))
                        {
                            firstMime = mimeTypes[0];
                        }

                        intent.Call("putExtra", SafAndroidConstants.ExtraMimeTypes, mimeTypes);
                    }

                    intent.Call("setType", string.IsNullOrEmpty(firstMime) ? "*/*" : firstMime);
                }

                int flags = SafAndroidConstants.FlagGrantReadUriPermission |
                            SafAndroidConstants.FlagGrantWriteUriPermission |
                            SafAndroidConstants.FlagGrantPersistableUriPermission;
                intent.Call("addFlags", flags);
                return intent;
            }
            catch
            {
                intent.Dispose();
                throw;
            }
        }
    }
}
