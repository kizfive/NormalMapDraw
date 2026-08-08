using System;
using System.Threading;
using UnityEngine;

namespace NormalMapDraw.Platform.Android.Storage
{
    /// <summary>
    /// Cached raw JNI method IDs for java.io.InputStream / java.io.OutputStream.
    /// Method IDs for system classes remain valid for the lifetime of the process.
    /// </summary>
    internal static class SafJniStreamMethods
    {
        private static readonly object s_lock = new object();
        private static bool s_initialized;
        private static bool s_failed;

        public static IntPtr Read { get; private set; }
        public static IntPtr Write { get; private set; }
        public static IntPtr InputStreamClose { get; private set; }
        public static IntPtr OutputStreamClose { get; private set; }
        public static IntPtr Flush { get; private set; }
        public static IntPtr Skip { get; private set; }
        public static IntPtr Available { get; private set; }

        public static void EnsureInitialized()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            AndroidJNI.AttachCurrentThread();
#endif
            if (Volatile.Read(ref s_initialized))
            {
                return;
            }

            lock (s_lock)
            {
                if (s_initialized)
                {
                    return;
                }

                if (s_failed)
                {
                    throw new SafBridgeException(SafErrorCode.Io,
                        "Android JNI stream method IDs are unavailable because a previous initialization failed.");
                }

                try
                {
                    IntPtr inputStreamClass = AndroidJNI.FindClass("java/io/InputStream");
                    IntPtr outputStreamClass = AndroidJNI.FindClass("java/io/OutputStream");
                    if (inputStreamClass == IntPtr.Zero || outputStreamClass == IntPtr.Zero)
                    {
                        throw new SafBridgeException(SafErrorCode.Io, "Failed to find java.io stream classes.");
                    }

                    try
                    {
                        Read = RequireMethod(inputStreamClass, "read", "([BII)I", "InputStream.read");
                        InputStreamClose = RequireMethod(inputStreamClass, "close", "()V", "InputStream.close");
                        Skip = RequireMethod(inputStreamClass, "skip", "(J)J", "InputStream.skip");
                        Available = RequireMethod(inputStreamClass, "available", "()I", "InputStream.available");
                        Write = RequireMethod(outputStreamClass, "write", "([BII)V", "OutputStream.write");
                        OutputStreamClose = RequireMethod(outputStreamClass, "close", "()V", "OutputStream.close");
                        Flush = RequireMethod(outputStreamClass, "flush", "()V", "OutputStream.flush");
                    }
                    finally
                    {
                        AndroidJNI.DeleteLocalRef(inputStreamClass);
                        AndroidJNI.DeleteLocalRef(outputStreamClass);
                    }

                    Volatile.Write(ref s_initialized, true);
                }
                catch (Exception ex)
                {
                    s_failed = true;
                    throw new SafBridgeException(SafErrorCode.Io,
                        "Failed to initialize Android JNI stream method IDs: " + ex.Message, ex);
                }
            }
        }

        private static IntPtr RequireMethod(IntPtr classRef, string name, string signature, string label)
        {
            IntPtr method = AndroidJNI.GetMethodID(classRef, name, signature);
            if (method == IntPtr.Zero)
            {
                throw new SafBridgeException(SafErrorCode.Io, $"Failed to resolve JNI method {label}.");
            }

            return method;
        }
    }
}
