using System;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace AdventureMultiplayer.Editor
{
    /// <summary>
    /// Batch-mode route generation for Tools/unity.ps1 routes:
    ///
    ///   Unity.exe -batchmode -projectPath . -executeMethod AdventureMultiplayer.Editor.BotRouteBatch.Generate
    ///     [-rcScenes Assets/RC/Scenes/DeathRunL2.unity;Assets/RC/Scenes/DeathRunL3.unity] [-rcForce]
    ///
    /// Without -rcScenes: every enabled Build Settings scene that has a RaceManager. Scenes that
    /// already have a BotRoute are skipped unless -rcForce (which replaces the auto-generated
    /// ones). Each scene is saved afterwards. Exits 0 when every scene got routes.
    /// </summary>
    public static class BotRouteBatch
    {
        public static void Generate()
        {
            string scenesArg = GetArg("-rcScenes");
            bool   force     = Environment.GetCommandLineArgs().Any(a => a.Equals("-rcForce", StringComparison.OrdinalIgnoreCase));

            string[] scenes = scenesArg != null
                ? scenesArg.Split(';', StringSplitOptions.RemoveEmptyEntries)
                : EditorBuildSettings.scenes.Where(s => s.enabled).Select(s => s.path).ToArray();

            int failed = 0, done = 0;
            foreach (var path in scenes)
            {
                var scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
                if (UnityEngine.Object.FindFirstObjectByType<RaceManager>() == null) continue;

                if (!force && UnityEngine.Object.FindFirstObjectByType<BotRoute>() != null)
                {
                    Debug.Log($"[BotRouteBatch] {path}: already has routes — skipped (pass -rcForce to regenerate).");
                    continue;
                }

                string result = BotRouteGenerator.GenerateInScene();
                if (result == null || UnityEngine.Object.FindFirstObjectByType<BotRoute>() == null)
                {
                    Debug.LogError($"[BotRouteBatch] {path}: generation FAILED — see the [BotRouteGenerator] lines above.");
                    failed++;
                    continue;
                }

                EditorSceneManager.MarkSceneDirty(scene);
                EditorSceneManager.SaveScene(scene);
                done++;
                Debug.Log($"[BotRouteBatch] {path}: {result.Replace('\n', ' ')}");
            }

            Debug.Log($"[BotRouteBatch] Done — {done} scene(s) generated, {failed} failed.");
            EditorApplication.Exit(failed == 0 ? 0 : 1);
        }

        private static string GetArg(string name)
        {
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
                if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase))
                    return args[i + 1];
            return null;
        }
    }
}
