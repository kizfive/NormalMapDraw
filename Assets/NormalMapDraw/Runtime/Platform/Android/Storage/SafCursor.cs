using System;
using UnityEngine;

namespace NormalMapDraw.Platform.Android.Storage
{
    /// <summary>
    /// Thin disposable wrapper around android.database.Cursor. All method calls go
    /// through SafJavaGuard so provider failures become typed SafBridgeExceptions.
    /// </summary>
    internal sealed class SafCursor : IDisposable
    {
        private readonly AndroidJavaObject _cursor;
        private bool _disposed;

        public SafCursor(AndroidJavaObject cursor)
        {
            _cursor = cursor ?? throw new ArgumentNullException(nameof(cursor));
        }

        public int GetColumnIndex(string columnName)
        {
            ThrowIfDisposed();
            return SafJavaGuard.Run("Cursor.getColumnIndex", () => _cursor.Call<int>("getColumnIndex", columnName));
        }

        public bool MoveToNext()
        {
            ThrowIfDisposed();
            return SafJavaGuard.Run("Cursor.moveToNext", () => _cursor.Call<bool>("moveToNext"));
        }

        public string GetString(int columnIndex)
        {
            ThrowIfDisposed();
            if (columnIndex < 0)
            {
                return null;
            }

            return SafJavaGuard.Run("Cursor.getString", () => _cursor.Call<string>("getString", columnIndex));
        }

        public int GetInt(int columnIndex)
        {
            ThrowIfDisposed();
            if (columnIndex < 0)
            {
                return 0;
            }

            return SafJavaGuard.Run("Cursor.getInt", () => _cursor.Call<int>("getInt", columnIndex));
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            try
            {
                SafJavaGuard.Run("Cursor.close", () => _cursor.Call("close"));
            }
            catch (Exception)
            {
                // Closing a cursor must never mask the original operation result.
            }

            _cursor.Dispose();
        }

        private void ThrowIfDisposed()
        {
            if (_disposed)
            {
                throw new ObjectDisposedException(nameof(SafCursor));
            }
        }
    }
}
