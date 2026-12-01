// Surgical repair of the L1 swinging walkway handoffs. Run in Edit Mode.
// unity command script run --file Tools/BotPendulumRepair.cs --entry BotPendulumRepair.Run
using System;
using System.Linq;
using AdventureMultiplayer;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

public static class BotPendulumRepair
{
    public static object Run()
    {
        if (Application.isPlaying) throw new InvalidOperationException("Run in Edit Mode.");
        const string path = "Assets/RC/Scenes/DeathRunL1.unity";
        var previous = SceneManager.GetActiveScene();
        var scene = SceneManager.GetSceneByPath(path);
        bool opened = !scene.IsValid() || !scene.isLoaded;
        if (opened) scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);
        string backup = "Temp/DeathRunL1-before-pendulum-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss") + ".unity";
        System.IO.File.Copy(path, backup);
        int platforms = 0, routes = 0;
        try
        {
            SceneManager.SetActiveScene(scene);
            const string platformPath = "Assets/RC/Prefabs/Obstacles/pendulum.prefab";
            System.IO.File.Copy(platformPath, backup + ".platform.prefab");
            var contents = PrefabUtility.LoadPrefabContents(platformPath);
            try
            {
                var boards = contents.GetComponentsInChildren<ithappy.OscillateRotation>(true);
                if (boards.Length == 0) throw new InvalidOperationException("Pendulum prefab has no moving board.");
                foreach (var board in boards)
                {
                    if (board.GetComponent<DynamicPlatform>() == null) { board.gameObject.AddComponent<DynamicPlatform>(); platforms++; }
                }
                PrefabUtility.SaveAsPrefabAsset(contents, platformPath);
            }
            finally { PrefabUtility.UnloadPrefabContents(contents); }
            foreach (var route in Object.FindObjectsByType<BotRoute>(FindObjectsSortMode.None).Where(r => r.gameObject.scene == scene))
            {
                var old = route.Points.Where(w => w.transform.position.z >= 3.29f && w.transform.position.z < 40.79f).ToArray();
                if (old.Length == 0) throw new InvalidOperationException("Missing pendulum section: " + route.name);
                int insert = old[0].transform.GetSiblingIndex();
                foreach (var w in old) Undo.DestroyObjectImmediate(w.gameObject);
                void Add(Vector3 pos, BotWaypoint.Action action)
                {
                    var go = new GameObject("Pendulum " + action);
                    Undo.RegisterCreatedObjectUndo(go, "Repair pendulum route");
                    go.transform.SetParent(route.transform);
                    go.transform.SetSiblingIndex(insert++);
                    go.transform.position = pos;
                    var w = Undo.AddComponent<BotWaypoint>(go);
                    w.action = action; w.radius = .45f; w.laneWidth = 0f;
                    w.waitFor = BotWaypoint.WaitFor.Footing; w.maxWait = 10f;
                }
                void Jump(Vector3 p) { Add(p, BotWaypoint.Action.Wait); Add(p, BotWaypoint.Action.Jump); }
                Jump(new Vector3(-1.3f, 5f, 3.3f));
                Add(new Vector3(-1.3f, 6.8f, 6.3f), BotWaypoint.Action.Walk);
                Add(new Vector3(-1.3f, 7.1f, 9.3f), BotWaypoint.Action.Walk);
                Jump(new Vector3(-.55f, 7.4f, 11.55f));
                Add(new Vector3(.95f, 8.1f, 14.55f), BotWaypoint.Action.Careful);
                Jump(new Vector3(.95f, 8.1f, 20.55f));
                Add(new Vector3(2.45f, 8.83f, 23.55f), BotWaypoint.Action.Walk);
                Jump(new Vector3(2.45f, 12.88f, 28.8f));
                Add(new Vector3(.95f, 14.01f, 31.8f), BotWaypoint.Action.Careful);
                Add(new Vector3(.95f, 14.1f, 37.5f), BotWaypoint.Action.Walk);
                routes++;
            }
            EditorSceneManager.MarkSceneDirty(scene);
            if (!EditorSceneManager.SaveScene(scene)) throw new Exception("Could not save repaired scene.");
            return new { platforms, routes, backup };
        }
        finally
        {
            if (previous.IsValid() && previous.isLoaded) SceneManager.SetActiveScene(previous);
            if (opened) EditorSceneManager.CloseScene(scene, true);
        }
    }
}
