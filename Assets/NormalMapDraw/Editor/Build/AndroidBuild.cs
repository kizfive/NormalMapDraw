using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using NormalMapDraw.App;
using NormalMapDraw.Composition;
using NormalMapDraw.Painting.Input;
using NormalMapDraw.UI;
using UnityEngine.UIElements;

namespace NormalMapDraw.Editor.Build
{
    public static class AndroidBuild
    {
        private const string ScenePath = "Assets/NormalMapDraw/Generated/Main.unity";
        private const string PipelinePath = "Assets/NormalMapDraw/Generated/NormalMapDrawURP.asset";
        private const string PanelSettingsPath = "Assets/NormalMapDraw/Generated/NormalMapDrawPanelSettings.asset";
        private const string ShellUxmlPath = "Assets/NormalMapDraw/UI/NormalMapDrawShell.uxml";
        private const string HeightCompositorPath = "Assets/NormalMapDraw/Shaders/Painting/HeightCompositor.compute";
        private const string ProjectedHeightPath = "Assets/NormalMapDraw/Shaders/Painting/Projection/ProjectedHeight.compute";
        private const string PmxPreviewPath = "Assets/NormalMapDraw/Shaders/Rendering/PmxPreview.shader";
        private const string UvSurfaceBakePath = "Assets/NormalMapDraw/Shaders/Painting/Projection/UvSurfaceBake.shader";
        private const string OutputPath = "Builds/Android/NormalMapDraw.apk";

        [MenuItem("NormalMapDraw/Build Android APK")]
        public static void ConfigureAndBuild()
        {
            ConfigurePlayer();
            EnsureGeneratedAssets();

            Directory.CreateDirectory(Path.GetDirectoryName(OutputPath) ?? "Builds/Android");
            var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = new[] { ScenePath },
                locationPathName = OutputPath,
                target = BuildTarget.Android,
                options = BuildOptions.CleanBuildCache,
            });

            if (report.summary.result != BuildResult.Succeeded)
            {
                throw new InvalidOperationException(
                    $"Android build failed: {report.summary.result}, errors={report.summary.totalErrors}");
            }

            Debug.Log($"Built {OutputPath} ({report.summary.totalSize} bytes)");
        }

        [MenuItem("NormalMapDraw/Configure Project")]
        public static void ConfigureProjectOnly()
        {
            ConfigurePlayer();
            EnsureGeneratedAssets();
            AssetDatabase.SaveAssets();
        }

        private static void ConfigurePlayer()
        {
            PlayerSettings.companyName = "NormalMapDraw Contributors";
            PlayerSettings.productName = "NormalMapDraw";
            PlayerSettings.SetApplicationIdentifier(BuildTargetGroup.Android, "com.normalmapdraw.app");
            PlayerSettings.defaultInterfaceOrientation = UIOrientation.LandscapeLeft;
            PlayerSettings.allowedAutorotateToPortrait = false;
            PlayerSettings.allowedAutorotateToPortraitUpsideDown = false;
            PlayerSettings.allowedAutorotateToLandscapeLeft = true;
            PlayerSettings.allowedAutorotateToLandscapeRight = true;
            PlayerSettings.SetScriptingBackend(NamedBuildTarget.Android, ScriptingImplementation.IL2CPP);
            SetActiveInputHandling();
            PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
            PlayerSettings.Android.minSdkVersion = AndroidSdkVersions.AndroidApiLevel29;
            PlayerSettings.Android.targetSdkVersion = AndroidSdkVersions.AndroidApiLevelAuto;
            PlayerSettings.Android.forceInternetPermission = false;
            PlayerSettings.stripEngineCode = true;
            PlayerSettings.colorSpace = ColorSpace.Linear;
            PlayerSettings.SetGraphicsAPIs(
                BuildTarget.Android,
                new[] { GraphicsDeviceType.Vulkan, GraphicsDeviceType.OpenGLES3 });
            ConfigureSigning();
        }

        private static void ConfigureSigning()
        {
            string keystore = Environment.GetEnvironmentVariable("NMD_KEYSTORE_PATH");
            string keystorePassword = Environment.GetEnvironmentVariable("NMD_KEYSTORE_PASSWORD");
            string alias = Environment.GetEnvironmentVariable("NMD_KEY_ALIAS");
            string aliasPassword = Environment.GetEnvironmentVariable("NMD_KEY_ALIAS_PASSWORD");
            bool releaseTag = (Environment.GetEnvironmentVariable("GITHUB_REF") ?? string.Empty)
                .StartsWith("refs/tags/v", StringComparison.Ordinal);
            bool complete = !string.IsNullOrWhiteSpace(keystore)
                && File.Exists(keystore)
                && !string.IsNullOrWhiteSpace(keystorePassword)
                && !string.IsNullOrWhiteSpace(alias)
                && !string.IsNullOrWhiteSpace(aliasPassword);
            if (releaseTag && !complete)
            {
                throw new InvalidOperationException("Tagged Android releases require all NMD_KEYSTORE_* signing variables.");
            }
            PlayerSettings.Android.useCustomKeystore = complete;
            if (!complete) return;
            PlayerSettings.Android.keystoreName = Path.GetFullPath(keystore);
            PlayerSettings.Android.keystorePass = keystorePassword;
            PlayerSettings.Android.keyaliasName = alias;
            PlayerSettings.Android.keyaliasPass = aliasPassword;
        }

        private static void SetActiveInputHandling()
        {
            UnityEngine.Object[] assets = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/ProjectSettings.asset");
            if (assets == null || assets.Length == 0)
                throw new InvalidOperationException("Could not load ProjectSettings.asset to enable the Input System.");
            var serialized = new SerializedObject(assets[0]);
            SerializedProperty property = serialized.FindProperty("activeInputHandler")
                ?? throw new InvalidOperationException("ProjectSettings.asset has no activeInputHandler property.");
            property.intValue = 1; // Input System Package (New)
            serialized.ApplyModifiedPropertiesWithoutUndo();
        }

        private static void EnsureGeneratedAssets()
        {
            const string generatedFolder = "Assets/NormalMapDraw/Generated";
            if (!AssetDatabase.IsValidFolder(generatedFolder))
            {
                AssetDatabase.CreateFolder("Assets/NormalMapDraw", "Generated");
            }

            var pipeline = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(PipelinePath);
            if (pipeline == null)
            {
                pipeline = ScriptableObject.CreateInstance<UniversalRenderPipelineAsset>();
                AssetDatabase.CreateAsset(pipeline, PipelinePath);
                pipeline.LoadBuiltinRendererData(RendererType.UniversalRenderer);
                EditorUtility.SetDirty(pipeline);
            }

            GraphicsSettings.defaultRenderPipeline = pipeline;
            QualitySettings.renderPipeline = pipeline;

            var panelSettings = AssetDatabase.LoadAssetAtPath<PanelSettings>(PanelSettingsPath);
            if (panelSettings == null)
            {
                panelSettings = ScriptableObject.CreateInstance<PanelSettings>();
                panelSettings.scaleMode = PanelScaleMode.ScaleWithScreenSize;
                panelSettings.referenceResolution = new Vector2Int(1920, 1080);
                panelSettings.screenMatchMode = PanelScreenMatchMode.MatchWidthOrHeight;
                panelSettings.match = 0.5f;
                AssetDatabase.CreateAsset(panelSettings, PanelSettingsPath);
            }

            var scene = File.Exists(ScenePath)
                ? EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single)
                : EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            GameObject root = GameObject.Find("NormalMapDraw") ?? new GameObject("NormalMapDraw");
            if (root.GetComponent<AppBootstrap>() == null) root.AddComponent<AppBootstrap>();
            if (root.GetComponent<PaintingInputRouter>() == null) root.AddComponent<PaintingInputRouter>();
            var document = root.GetComponent<UIDocument>() ?? root.AddComponent<UIDocument>();
            document.panelSettings = panelSettings;
            document.visualTreeAsset = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>(ShellUxmlPath)
                ?? throw new FileNotFoundException($"UI shell not found at {ShellUxmlPath}.");
            if (root.GetComponent<NormalMapDrawShellController>() == null) root.AddComponent<NormalMapDrawShellController>();
            if (root.GetComponent<ShellProjectPresenter>() == null) root.AddComponent<ShellProjectPresenter>();
            var application = root.GetComponent<NormalMapDrawApplicationController>()
                ?? root.AddComponent<NormalMapDrawApplicationController>();
            application.ConfigureShaders(
                AssetDatabase.LoadAssetAtPath<ComputeShader>(HeightCompositorPath)
                    ?? throw new FileNotFoundException($"Shader not found: {HeightCompositorPath}"),
                AssetDatabase.LoadAssetAtPath<ComputeShader>(ProjectedHeightPath)
                    ?? throw new FileNotFoundException($"Shader not found: {ProjectedHeightPath}"),
                AssetDatabase.LoadAssetAtPath<Shader>(PmxPreviewPath)
                    ?? throw new FileNotFoundException($"Shader not found: {PmxPreviewPath}"),
                AssetDatabase.LoadAssetAtPath<Shader>(UvSurfaceBakePath)
                    ?? throw new FileNotFoundException($"Shader not found: {UvSurfaceBakePath}"));
            EditorUtility.SetDirty(application);
            EditorSceneManager.SaveScene(scene, ScenePath);

            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };
            AssetDatabase.SaveAssets();
        }
    }

}
