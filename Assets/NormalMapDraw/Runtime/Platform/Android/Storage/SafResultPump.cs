using System;
using UnityEngine;

namespace NormalMapDraw.Platform.Android.Storage
{
    /// <summary>
    /// Hidden MonoBehaviour that (a) polls the native result queue once per frame and
    /// (b) exposes the UnitySendMessage entry point called by the native
    /// SafResultActivity. Created by SafStorageBridge.EnsureResultPump().
    /// </summary>
    internal sealed class SafResultPump : MonoBehaviour
    {
        private const string LogTag = "[NormalMapDraw SAF]";

        private AndroidJavaClass _nativeBridge;
        private bool _pollEnabled = true;
        private bool _pollFailureLogged;

        public static SafResultPump CreateAndInstall()
        {
            SafPlatform.EnsureAndroidRuntime();
            var gameObject = new GameObject(SafNativeContract.DefaultPumpGameObjectName);
            gameObject.hideFlags = HideFlags.HideAndDontSave;
            Object.DontDestroyOnLoad(gameObject);
            return gameObject.AddComponent<SafResultPump>();
        }

        private void Update()
        {
            if (!_pollEnabled)
            {
                return;
            }

            try
            {
                EnsureNativeBridge();
                string json = _nativeBridge.CallStatic<string>(SafNativeContract.PollResultMethod);
                if (!string.IsNullOrEmpty(json))
                {
                    SafStorageBridge.SubmitNativePayload(json);
                }
            }
            catch (Exception ex)
            {
                _pollEnabled = false;
                if (_pollFailureLogged)
                {
                    return;
                }

                _pollFailureLogged = true;
                Debug.LogWarning(LogTag +
                    " Native result polling is disabled: the SAF result bridge is not installed or failed: " +
                    ex.Message);
            }
        }

        /// <summary>
        /// UnitySendMessage target used by the native SafResultActivity.
        /// </summary>
        public void OnSafNativeResult(string json)
        {
            SafStorageBridge.SubmitNativePayload(json);
        }

        private void EnsureNativeBridge()
        {
            if (_nativeBridge != null)
            {
                return;
            }

            _nativeBridge = new AndroidJavaClass(SafNativeContract.ResultActivityClassName);
        }

        private void OnDestroy()
        {
            SafStorageBridge.NotifyResultPumpDestroyed(this);
            if (_nativeBridge != null)
            {
                _nativeBridge.Dispose();
                _nativeBridge = null;
            }
        }
    }
}
