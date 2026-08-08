using System;
using System.Threading;
using UnityEngine;

namespace NormalMapDraw.Platform.Android.Storage
{
    /// <summary>
    /// Platform guard and Unity activity access.
    /// Every bridge entry point validates the platform before touching Java.
    /// </summary>
    internal static class SafPlatform
    {
        private static int s_mainThreadId;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void CaptureMainThread() => s_mainThreadId = Thread.CurrentThread.ManagedThreadId;

        public static bool AttachWorkerJniThread()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            if (Thread.CurrentThread.ManagedThreadId == s_mainThreadId) return false;
            if (AndroidJNI.AttachCurrentThread() != 0)
                throw new SafBridgeException(SafErrorCode.Lifecycle, "Could not attach worker thread to the Android VM.");
            return true;
#else
            return false;
#endif
        }

        public static void DetachWorkerJniThread(bool attached)
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            if (attached) AndroidJNI.DetachCurrentThread();
#endif
        }
        public static bool IsAndroidRuntime
        {
            get
            {
#if UNITY_ANDROID && !UNITY_EDITOR
                return true;
#else
                return false;
#endif
            }
        }

        public static void EnsureAndroidRuntime()
        {
            if (!IsAndroidRuntime)
            {
                throw new PlatformNotSupportedException(
                    "NormalMapDraw's SAF storage bridge is available only on an Android device. " +
                    "In the Unity Editor or on desktop, use a file-system-backed storage implementation instead.");
            }
        }

        public static AndroidJavaObject CurrentActivity
        {
            get
            {
                EnsureAndroidRuntime();
                AndroidJavaObject activity;
                try
                {
                    using (var unityPlayer = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
                    {
                        activity = unityPlayer.GetStatic<AndroidJavaObject>("currentActivity");
                    }
                }
                catch (Exception ex)
                {
                    throw new SafBridgeException(SafErrorCode.Lifecycle,
                        "Failed to access UnityPlayer.currentActivity: " + ex.Message, ex);
                }

                if (activity == null)
                {
                    throw new SafBridgeException(SafErrorCode.Lifecycle,
                        "UnityPlayer.currentActivity is null; the Activity is not ready or is shutting down.");
                }

                return activity;
            }
        }
    }
}
