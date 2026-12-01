using System;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
public static class BotDirectMushroom
{
    public static object Preview() => Run(false);
    public static object Apply() => Run(true);
    static object Run(bool apply)
    {
        if (Application.isPlaying) throw new Exception("Edit mode required");
        UnityEditor.AssetDatabase.ImportAsset("Assets/RC/Stats/BrunoStats.asset", UnityEditor.ImportAssetOptions.ForceUpdate);
        const string path = "Assets/RC/Scenes/DeathRunL1.unity";
        var previous = SceneManager.GetActiveScene();
        var scene = SceneManager.GetSceneByPath(path);
        bool opened = !scene.IsValid() || !scene.isLoaded;
        if (opened) scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);
        try
        {
            SceneManager.SetActiveScene(scene);
            string backup = null;
            if (apply)
            {
                backup = "Temp/DeathRunL1-before-direct-mushroom-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss") + ".unity";
                System.IO.File.Copy(path, backup);
            }
            var result = apply ? BotMushroomRouteTools.Apply() : BotMushroomRouteTools.Preview();
            if (apply && scene.isDirty && !EditorSceneManager.SaveScene(scene)) throw new Exception("Scene save failed");
            return new { result, backup };
        }
        finally
        {
            if (previous.IsValid() && previous.isLoaded) SceneManager.SetActiveScene(previous);
            if (opened) EditorSceneManager.CloseScene(scene, true);
        }
    }
}
