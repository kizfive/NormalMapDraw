using System;
using UnityEngine;

namespace NormalMapDraw.App
{
    [DisallowMultipleComponent]
    public sealed class AppBootstrap : MonoBehaviour
    {
        public static AppBootstrap Instance { get; private set; }

        public DeviceCapabilityReport Capabilities { get; private set; }

        public event Action<bool> ApplicationPauseChanged;
        public event Action ApplicationQuitRequested;

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }

            Instance = this;
            DontDestroyOnLoad(gameObject);
            Application.targetFrameRate = 60;
            Screen.sleepTimeout = SleepTimeout.NeverSleep;
            Capabilities = DeviceCapabilities.Evaluate();
            EnsureSceneCameraAndLight();

            Debug.Log(
                $"NormalMapDraw device: {Capabilities.GraphicsDevice}; "
                + $"compute={Capabilities.SupportsCompute}; r16f={Capabilities.SupportsR16Float}; "
                + $"maxCanvas={Capabilities.MaxCanvasDimension}");
        }

        private void OnApplicationPause(bool paused)
        {
            ApplicationPauseChanged?.Invoke(paused);
        }

        private void OnApplicationQuit()
        {
            ApplicationQuitRequested?.Invoke();
        }

        private static void EnsureSceneCameraAndLight()
        {
            if (Camera.main == null)
            {
                var cameraObject = new GameObject("Main Camera");
                cameraObject.tag = "MainCamera";
                var camera = cameraObject.AddComponent<Camera>();
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = new Color(0.045f, 0.05f, 0.06f, 1f);
                camera.transform.SetPositionAndRotation(new Vector3(0f, 1.2f, -4f), Quaternion.identity);
            }

            if (FindFirstObjectByType<Light>() == null)
            {
                var lightObject = new GameObject("Key Light");
                var light = lightObject.AddComponent<Light>();
                light.type = LightType.Directional;
                light.intensity = 1f;
                lightObject.transform.rotation = Quaternion.Euler(45f, -35f, 0f);
            }
        }
    }
}

