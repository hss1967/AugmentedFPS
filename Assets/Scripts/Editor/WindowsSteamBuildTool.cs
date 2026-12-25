#if UNITY_EDITOR
using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace AugmentedFPS.Editor
{
    /// <summary>
    /// Automatically ensures required runtime shaders before any build and copies steam_appid.txt (480)
    /// beside the output .exe even when building manually via File -> Build Settings.
    /// </summary>
    public class SteamBuildPostprocessor : IPreprocessBuildWithReport, IPostprocessBuildWithReport
    {
        public int callbackOrder => 0;

        public void OnPreprocessBuild(BuildReport report)
        {
            WindowsSteamBuildTool.EnsureAlwaysIncludedShaders();
        }

        public void OnPostprocessBuild(BuildReport report)
        {
            if (report.summary.platform != BuildTarget.StandaloneWindows &&
                report.summary.platform != BuildTarget.StandaloneWindows64)
                return;

            string outDir = Path.GetDirectoryName(report.summary.outputPath);
            if (string.IsNullOrEmpty(outDir) || !Directory.Exists(outDir)) return;

            string rootAppId = Path.Combine(Directory.GetCurrentDirectory(), "steam_appid.txt");
            string destAppId = Path.Combine(outDir, "steam_appid.txt");
            if (File.Exists(rootAppId))
                File.Copy(rootAppId, destAppId, overwrite: true);
            else
                File.WriteAllText(destAppId, "480\n");

            Debug.Log($"[AugmentedFPS] Auto-copied steam_appid.txt (480) to build output: {destAppId}");
        }
    }

    /// <summary>
    /// One-click Windows x64 build tool for AugmentedFPS that automatically:
    /// 1) Registers SampleScene.unity in Build Settings
    /// 2) Enables runInBackground (required for multiplayer ticks & Steam Overlay)
    /// 3) Builds Builds/Windows/AugmentedFPS.exe
    /// 4) Copies steam_appid.txt (480 / Spacewar) beside the .exe
    /// 5) Opens the output folder in Explorer.
    /// </summary>
    public static class WindowsSteamBuildTool
    {
        private const string ScenePath = "Assets/Scenes/SampleScene.unity";
        private const string BuildDir = "Builds/Windows";
        private const string ExeName = "AugmentedFPS.exe";

        private static readonly string[] RequiredRuntimeShaders =
        {
            "Standard",
            "Unlit/Color",
            "Sprites/Default",
            "UI/Default",
            "Skybox/Panoramic"
        };

        [InitializeOnLoadMethod]
        private static void EnsureAlwaysIncludedShadersOnLoad()
        {
            EditorApplication.delayCall += EnsureAlwaysIncludedShaders;
        }

        public static void EnsureAlwaysIncludedShaders()
        {
            Object[] gsAssets = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/GraphicsSettings.asset");
            if (gsAssets == null || gsAssets.Length == 0) return;

            SerializedObject so = new SerializedObject(gsAssets[0]);
            SerializedProperty prop = so.FindProperty("m_AlwaysIncludedShaders");
            if (prop == null) return;

            bool changed = false;
            for (int i = 0; i < RequiredRuntimeShaders.Length; i++)
            {
                Shader sh = Shader.Find(RequiredRuntimeShaders[i]);
                if (sh == null) continue;

                bool exists = false;
                for (int j = 0; j < prop.arraySize; j++)
                {
                    if (prop.GetArrayElementAtIndex(j).objectReferenceValue == sh)
                    {
                        exists = true;
                        break;
                    }
                }

                if (!exists)
                {
                    int idx = prop.arraySize;
                    prop.InsertArrayElementAtIndex(idx);
                    prop.GetArrayElementAtIndex(idx).objectReferenceValue = sh;
                    changed = true;
                }
            }

            if (changed)
            {
                so.ApplyModifiedPropertiesWithoutUndo();
                AssetDatabase.SaveAssets();
                Debug.Log("[AugmentedFPS] Registered required runtime shaders in Always Included Shaders so standalone builds never strip them!");
            }
        }

        [MenuItem("AugmentedFPS/Build Windows x64 (Steam AppID 480 포함)")]
        public static void BuildWindowsSteamBorderless()
        {
            RunBuild(FullScreenMode.FullScreenWindow, 1920, 1080, BuildDir);
        }

        [MenuItem("AugmentedFPS/Build Windows x64 — 창모드 테스트용 (1280x720)")]
        public static void BuildWindowsSteamWindowed()
        {
            RunBuild(FullScreenMode.Windowed, 1280, 720, BuildDir);
        }

        private static void RunBuild(FullScreenMode screenMode, int width, int height, string outputDir)
        {
            EnsureAlwaysIncludedShaders();

            if (!File.Exists(ScenePath))
            {
                EditorUtility.DisplayDialog(
                    "Build Error",
                    $"씬 파일을 찾을 수 없습니다: {ScenePath}\n먼저 AugmentedFPS -> Build Complete 1v1 Prototype Scene을 실행해 주세요.",
                    "확인");
                return;
            }

            // Ensure SampleScene is active in Build Settings
            EditorBuildSettings.scenes = new[]
            {
                new EditorBuildSettingsScene(ScenePath, true)
            };

            // Multiplayer & Steam Overlay friendly player settings
            PlayerSettings.productName = "AugmentedFPS";
            PlayerSettings.runInBackground = true;
            PlayerSettings.fullScreenMode = screenMode;
            PlayerSettings.defaultScreenWidth = width;
            PlayerSettings.defaultScreenHeight = height;
            PlayerSettings.resizableWindow = true;

            if (!Directory.Exists(outputDir))
                Directory.CreateDirectory(outputDir);

            string exePath = Path.Combine(outputDir, ExeName);
            BuildPlayerOptions opts = new BuildPlayerOptions
            {
                scenes = new[] { ScenePath },
                locationPathName = exePath,
                target = BuildTarget.StandaloneWindows64,
                options = BuildOptions.None
            };

            Debug.Log($"[AugmentedFPS] Starting Windows x64 build ({screenMode} {width}x{height}) -> {exePath}");
            BuildReport report = BuildPipeline.BuildPlayer(opts);
            BuildSummary summary = report.summary;

            if (summary.result == BuildResult.Succeeded)
            {
                // Copy steam_appid.txt (480) directly beside AugmentedFPS.exe
                string rootAppId = Path.Combine(Directory.GetCurrentDirectory(), "steam_appid.txt");
                string destAppId = Path.Combine(outputDir, "steam_appid.txt");
                if (File.Exists(rootAppId))
                    File.Copy(rootAppId, destAppId, overwrite: true);
                else
                    File.WriteAllText(destAppId, "480\n");

                double mb = summary.totalSize / (1024.0 * 1024.0);
                Debug.Log($"[AugmentedFPS] Build SUCCEEDED! ({mb:0.1} MB) Output: {Path.GetFullPath(exePath)} (+ steam_appid.txt copied)");
                EditorUtility.RevealInFinder(Path.GetFullPath(exePath));
            }
            else
            {
                Debug.LogError($"[AugmentedFPS] Build FAILED ({summary.result}) — errors: {summary.totalErrors}");
            }
        }
    }
}
#endif
