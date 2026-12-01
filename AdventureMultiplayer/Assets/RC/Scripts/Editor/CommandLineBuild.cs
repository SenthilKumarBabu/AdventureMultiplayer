using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace AdventureMultiplayer.Editor
{
    /// <summary>
    /// Batch-mode build entry point for Tools/unity.ps1. Not meant to be called from the Editor UI.
    ///
    ///   Unity.exe -batchmode -nographics -projectPath . -executeMethod
    ///     AdventureMultiplayer.Editor.CommandLineBuild.Build -rcTarget Win64 -rcOutput Builds/Win64
    ///
    /// Builds every scene enabled in Build Settings. Exits 0 on success, 1 on failure.
    /// </summary>
    public static class CommandLineBuild
    {
        public static void Build()
        {
            string targetArg = GetArg("-rcTarget") ?? "Win64";
            string output    = GetArg("-rcOutput") ?? Path.Combine("Builds", targetArg);
            bool   dev       = HasArg("-rcDevelopment");

            if (!TryParseTarget(targetArg, out BuildTarget target, out BuildTargetGroup group, out string fileName))
            {
                Fail($"Unknown -rcTarget '{targetArg}'. Use Win64, Android or WebGL.");
                return;
            }

            if (!BuildPipeline.IsBuildTargetSupported(group, target))
            {
                Fail($"Build target {target} is not installed for this Editor. Add the module via Unity Hub.");
                return;
            }

            string[] scenes = EditorBuildSettings.scenes.Where(s => s.enabled).Select(s => s.path).ToArray();
            if (scenes.Length == 0)
            {
                Fail("No scenes are enabled in Build Settings.");
                return;
            }

            var options = new BuildPlayerOptions
            {
                scenes           = scenes,
                target           = target,
                targetGroup      = group,
                locationPathName = fileName == null ? output : Path.Combine(output, fileName),
                options          = dev ? BuildOptions.Development : BuildOptions.None,
            };

            Debug.Log($"[CommandLineBuild] Building {target} ({(dev ? "development" : "release")}) → " +
                      $"{options.locationPathName}\n  Scenes: {string.Join(", ", scenes)}");

            BuildReport report = BuildPipeline.BuildPlayer(options);
            BuildSummary sum   = report.summary;

            if (sum.result == BuildResult.Succeeded)
            {
                Debug.Log($"[CommandLineBuild] SUCCEEDED in {sum.totalTime:hh\\:mm\\:ss} — " +
                          $"{sum.totalSize / (1024f * 1024f):F1} MB at {sum.outputPath}");
                EditorApplication.Exit(0);
            }
            else
            {
                Fail($"Build {sum.result} with {sum.totalErrors} error(s).");
            }
        }

        private static bool TryParseTarget(string arg, out BuildTarget target, out BuildTargetGroup group, out string fileName)
        {
            switch (arg.ToLowerInvariant())
            {
                case "win64":
                case "windows":
                    target = BuildTarget.StandaloneWindows64; group = BuildTargetGroup.Standalone;
                    fileName = $"{PlayerSettings.productName}.exe";
                    return true;
                case "android":
                    target = BuildTarget.Android; group = BuildTargetGroup.Android;
                    fileName = $"{PlayerSettings.productName}.apk";
                    return true;
                case "webgl":
                    target = BuildTarget.WebGL; group = BuildTargetGroup.WebGL;
                    fileName = null; // WebGL builds into a folder
                    return true;
                default:
                    target = default; group = default; fileName = null;
                    return false;
            }
        }

        private static void Fail(string message)
        {
            Debug.LogError($"[CommandLineBuild] FAILED: {message}");
            EditorApplication.Exit(1);
        }

        private static string GetArg(string name)
        {
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
                if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase))
                    return args[i + 1];
            return null;
        }

        private static bool HasArg(string name) =>
            Environment.GetCommandLineArgs().Any(a => string.Equals(a, name, StringComparison.OrdinalIgnoreCase));
    }
}
