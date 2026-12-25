using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace OpenFight.EditorTools
{
    public static class OpenFightBuild
    {
        public static void BuildSector2()
        {
            OpenFightProjectSetup.CreateSector2Scene();

            string outputPath = Environment.GetEnvironmentVariable("OPEN_FIGHT_APK_PATH");
            if (string.IsNullOrEmpty(outputPath))
            {
                outputPath = Path.GetFullPath(Path.Combine(
                    Application.dataPath, "../../your_files/open-fight-unity/Open-Fight-Unity-Sector2.apk"));
            }

            Directory.CreateDirectory(Path.GetDirectoryName(outputPath));
            EditorUserBuildSettings.exportAsGoogleAndroidProject = false;
            EditorUserBuildSettings.androidBuildSubtarget = MobileTextureSubtarget.ASTC;

            var options = new BuildPlayerOptions
            {
                scenes = new[] { "Assets/Scenes/Sector2_CameraTest.unity" },
                locationPathName = outputPath,
                target = BuildTarget.Android,
                options = BuildOptions.None
            };

            BuildReport report = BuildPipeline.BuildPlayer(options);
            Debug.Log("[OpenFight] Build result: " + report.summary.result +
                      " size=" + report.summary.totalSize +
                      " errors=" + report.summary.totalErrors +
                      " output=" + outputPath);

            if (report.summary.result != BuildResult.Succeeded)
            {
                EditorApplication.Exit(1);
            }
        }

        public static void ExportGradle()
        {
            OpenFightProjectSetup.CreateSector2Scene();
            PlayerSettings.bundleVersion = "3.0";
            PlayerSettings.Android.bundleVersionCode = 21;
            PlayerSettings.Android.targetSdkVersion = AndroidSdkVersions.AndroidApiLevel35;
            EditorUserBuildSettings.exportAsGoogleAndroidProject = true;
            EditorUserBuildSettings.androidBuildSubtarget = MobileTextureSubtarget.ASTC;
            string outputPath = Environment.GetEnvironmentVariable("OPEN_FIGHT_EXPORT_PATH");
            if (string.IsNullOrEmpty(outputPath))
                outputPath = Path.GetFullPath(Path.Combine(Application.dataPath, "../export-gradle"));
            Directory.CreateDirectory(outputPath);
            var options = new BuildPlayerOptions
            {
                scenes = new[] { "Assets/Scenes/Sector2_CameraTest.unity" },
                locationPathName = outputPath,
                target = BuildTarget.Android,
                options = BuildOptions.None
            };
            BuildReport report = BuildPipeline.BuildPlayer(options);
            Debug.Log("[OpenFight] Export result: " + report.summary.result +
                      " errors=" + report.summary.totalErrors + " output=" + outputPath);
            if (report.summary.result != BuildResult.Succeeded)
                EditorApplication.Exit(1);
        }
    }
}
