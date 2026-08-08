using System;
using UnityEngine;

namespace NormalMapDraw.Platform.Android.Storage
{
    public enum SafErrorCode
    {
        Unknown = 0,
        UnsupportedPlatform,
        InvalidUri,
        UnauthorizedPath,
        DocumentNotFound,
        PathNotFound,
        PermissionDenied,
        NativeBridgeMissing,
        ActivityLaunchFailed,
        InvalidDocument,
        Io,
        Lifecycle,
        Cancelled
    }

    public class SafBridgeException : Exception
    {
        public SafBridgeException(SafErrorCode code, string message)
            : base(message)
        {
            Code = code;
        }

        public SafBridgeException(SafErrorCode code, string message, Exception innerException)
            : base(message, innerException)
        {
            Code = code;
        }

        public SafErrorCode Code { get; }
    }

    public sealed class SafNativeBridgeMissingException : SafBridgeException
    {
        public SafNativeBridgeMissingException(string className, string message)
            : base(SafErrorCode.NativeBridgeMissing, message)
        {
            ClassName = className;
        }

        public SafNativeBridgeMissingException(string className, string message, Exception innerException)
            : base(SafErrorCode.NativeBridgeMissing, message, innerException)
        {
            ClassName = className;
        }

        public string ClassName { get; }
    }

    public sealed class SafDocumentNotFoundException : SafBridgeException
    {
        public SafDocumentNotFoundException(string documentUri, string displayName)
            : base(SafErrorCode.DocumentNotFound,
                $"Document '{displayName}' was not found under {documentUri}.")
        {
        }

        public SafDocumentNotFoundException(string documentUri, string relativePath, string displayName)
            : base(SafErrorCode.PathNotFound,
                $"Document '{displayName}' was not found while resolving '{relativePath}' under {documentUri}.")
        {
        }

        public SafDocumentNotFoundException(string documentUri, string message, Exception innerException)
            : base(SafErrorCode.DocumentNotFound, message, innerException)
        {
        }
    }

    public sealed class SafUnauthorizedPathException : SafBridgeException
    {
        public SafUnauthorizedPathException(string message)
            : base(SafErrorCode.UnauthorizedPath, message)
        {
        }
    }

    public sealed class SafPermissionDeniedException : SafBridgeException
    {
        public SafPermissionDeniedException(string operation, Exception innerException)
            : base(SafErrorCode.PermissionDenied,
                $"{operation} was denied by the Android document provider: {innerException.Message}", innerException)
        {
        }
    }

    /// <summary>
    /// Translates AndroidJavaException messages into typed SafBridgeException instances.
    /// Message matching is intentionally defensive because Unity does not expose
    /// the Java exception class directly.
    /// </summary>
    internal static class SafJavaErrors
    {
        public static SafBridgeException Classify(string operation, Exception exception)
        {
            if (exception is SafBridgeException saf)
            {
                return saf;
            }

            if (exception is OperationCanceledException)
            {
                return new SafBridgeException(SafErrorCode.Cancelled, operation + " was cancelled.", exception);
            }

            string message = exception.Message ?? string.Empty;
            if (Contains(message, "SecurityException") || Contains(message, "Permission Denial"))
            {
                return new SafPermissionDeniedException(operation, exception);
            }

            if (Contains(message, "FileNotFoundException") || Contains(message, "NoSuchFileException"))
            {
                return new SafDocumentNotFoundException(operation, message, exception);
            }

            if (Contains(message, "ClassNotFoundException") || Contains(message, "NoClassDefFoundError"))
            {
                return new SafNativeBridgeMissingException(SafNativeContract.ResultActivityClassName,
                    operation + " failed because the SAF result Activity is not installed: " + message, exception);
            }

            if (Contains(message, "ActivityNotFoundException"))
            {
                return new SafBridgeException(SafErrorCode.ActivityLaunchFailed,
                    operation + " failed because the SAF result Activity is not declared in the Android manifest: " + message,
                    exception);
            }

            if (Contains(message, "IllegalArgumentException"))
            {
                return new SafBridgeException(SafErrorCode.InvalidUri, operation + " failed: " + message, exception);
            }

            return new SafBridgeException(SafErrorCode.Io, operation + " failed: " + message, exception);
        }

        private static bool Contains(string haystack, string needle)
        {
            return haystack.IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0;
        }
    }

    /// <summary>
    /// Runs Java interop calls and converts any unexpected exception into typed errors.
    /// </summary>
    internal static class SafJavaGuard
    {
        public static T Run<T>(string operation, Func<T> action)
        {
            bool attached = false;
            try
            {
                attached = SafPlatform.AttachWorkerJniThread();
                return action();
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (PlatformNotSupportedException)
            {
                throw;
            }
            catch (SafBridgeException)
            {
                throw;
            }
            catch (Exception ex)
            {
                throw SafJavaErrors.Classify(operation, ex);
            }
            finally
            {
                SafPlatform.DetachWorkerJniThread(attached);
            }
        }

        public static void Run(string operation, Action action)
        {
            Run(operation, () =>
            {
                action();
                return true;
            });
        }
    }
}
