using System;

namespace NormalMapDraw.Platform.Android.Storage
{
    /// <summary>
    /// Parsed, validated content:// URI reference used by the SAF bridge.
    /// </summary>
    public readonly struct SafUriRef
    {
        private const string ContentScheme = "content";
        private const string ContentSchemePrefix = ContentScheme + "://";
        private const int MaxUriLength = 4096;

        public SafUriRef(string uri)
        {
            if (string.IsNullOrWhiteSpace(uri))
            {
                throw new SafBridgeException(SafErrorCode.InvalidUri, "SAF URI is null, empty or whitespace-only.");
            }

            if (uri.Length > MaxUriLength)
            {
                throw new SafBridgeException(SafErrorCode.InvalidUri, "SAF URI exceeds the allowed length.");
            }

            if (!uri.StartsWith(ContentSchemePrefix, StringComparison.OrdinalIgnoreCase))
            {
                throw new SafBridgeException(SafErrorCode.InvalidUri,
                    $"SAF URI must use the '{ContentScheme}:' scheme and be absolute: {uri}");
            }

            int pathStart = uri.IndexOf('/', ContentSchemePrefix.Length);
            if (pathStart < 0)
            {
                throw new SafBridgeException(SafErrorCode.InvalidUri, $"SAF URI has no path: {uri}");
            }

            string authority = uri.Substring(ContentSchemePrefix.Length, pathStart - ContentSchemePrefix.Length);
            string path = uri.Substring(pathStart);
            ValidateNoControlChars(authority, "authority", uri);
            ValidateNoControlChars(path, "path", uri);

            if (path.IndexOf('?') >= 0 || path.IndexOf('#') >= 0)
            {
                throw new SafBridgeException(SafErrorCode.InvalidUri,
                    $"SAF URI must not contain query or fragment parts: {uri}");
            }

            Uri = uri;
            Scheme = ContentScheme;
            Authority = authority;
            Path = path;
            IsTree = path.StartsWith("/tree/", StringComparison.Ordinal);
        }

        public string Uri { get; }
        public string Scheme { get; }
        public string Authority { get; }
        public string Path { get; }
        public bool IsTree { get; }

        public string LastPathSegment
        {
            get
            {
                int index = Path.LastIndexOf('/');
                return index >= 0 ? Path.Substring(index + 1) : string.Empty;
            }
        }

        public void RequireTree()
        {
            if (!IsTree)
            {
                throw new SafBridgeException(SafErrorCode.InvalidUri,
                    $"Expected an ACTION_OPEN_DOCUMENT_TREE URI ('/tree/' path segment) but got: {Uri}");
            }
        }

        public static SafUriRef ParseOrThrow(string uri, string parameterName)
        {
            try
            {
                return new SafUriRef(uri);
            }
            catch (SafBridgeException ex)
            {
                throw new SafBridgeException(ex.Code, $"{parameterName} is not a valid SAF URI: {ex.Message}", ex);
            }
        }

        private static void ValidateNoControlChars(string part, string label, string fullUri)
        {
            foreach (char c in part)
            {
                if (char.IsControl(c))
                {
                    throw new SafBridgeException(SafErrorCode.InvalidUri,
                        $"SAF URI {label} contains a control character U+{(int)c:X4}: {fullUri}");
                }
            }
        }
    }

    /// <summary>
    /// URI validation helpers used by the bridge and by hosts that receive picked URIs.
    /// </summary>
    public static class SafUri
    {
        public static SafUriRef ParseOrThrow(string uri, string parameterName)
        {
            return SafUriRef.ParseOrThrow(uri, parameterName);
        }

        public static bool IsValid(string uri)
        {
            try
            {
                new SafUriRef(uri);
                return true;
            }
            catch (SafBridgeException)
            {
                return false;
            }
        }

        public static bool IsTreeUri(string uri)
        {
            try
            {
                return new SafUriRef(uri).IsTree;
            }
            catch (SafBridgeException)
            {
                return false;
            }
        }
    }
}
