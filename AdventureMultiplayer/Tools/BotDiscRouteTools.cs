using System;
using System.Collections.Generic;
using System.Linq;
using AdventureMultiplayer;
using Newtonsoft.Json;
using PLAYERTWO.PlatformerProject;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

public static class BotDiscRouteTools
{
    private sealed class Key
    {
        public BotWaypoint Original;
        public Vector3 Pos;
        public BotWaypoint.Action Action;
        public Collider Surface;
    }

    public static object Preview() => Repair(false);
    public static object Apply() => Repair(true);

    private static object Repair(bool apply)
    {
        if (Application.isPlaying) throw new InvalidOperationException("Edit Mode required.");
        var scene = SceneManager.GetActiveScene();
        if (scene.path != "Assets/RC/Scenes/DeathRunL1.unity") throw new Exception("Expected DeathRunL1.");
        Physics.SyncTransforms();
        var discs = Object.FindObjectsByType<Collider>(FindObjectsSortMode.None).Where(c => c.enabled &&
            c.name == "moving_platform_disc" && c.transform.position.z > -134 && c.transform.position.z < -106).ToArray();
        if (discs.Length != 12) throw new Exception("Expected twelve discs, found " + discs.Length);
        Collider At(float x, float z) => discs.OrderBy(d => Vector2.Distance(new Vector2(d.transform.position.x, d.transform.position.z), new Vector2(x, z))).First();
        var land = Object.FindObjectsByType<Collider>(FindObjectsSortMode.None).Single(c => c.name == "land_006" &&
            c.gameObject.scene == scene && c.bounds.min.z < -104 && c.bounds.max.z > -90);
        Key On(Collider surface, Vector3 p, BotWaypoint.Action action)
        {
            if (!surface.Raycast(new Ray(new Vector3(p.x, 20f, p.z), Vector3.down), out var hit, 30f) || hit.normal.y < 0.65f)
                throw new Exception("No suitable surface at " + p);
            return new Key { Pos = hit.point + Vector3.up * 0.3f, Action = action, Surface = surface };
        }
        Vector3 Inset(Collider disc, Vector3 toward)
        {
            var d = BotNavGraph.Flat(toward - disc.transform.position).normalized;
            return disc.transform.position + d * 1.75f;
        }
        var stats = AssetDatabase.FindAssets("t:PlayerStats", new[] { "Assets/RC/Stats" })
            .Select(g => AssetDatabase.LoadAssetAtPath<PlayerStats>(AssetDatabase.GUIDToAssetPath(g))).Where(s => s != null).ToArray();
        var plans = new Dictionary<BotRoute, List<Key>>();
        var summaries = new List<object>(); var issues = new List<string>(); var used = new HashSet<Collider>();
        var routes = Object.FindObjectsByType<BotRoute>(FindObjectsInactive.Include, FindObjectsSortMode.None)
            .Where(r => r.gameObject.scene == scene).OrderBy(r => r.name).ToArray();
        if (routes.Length != 3) throw new Exception("Expected three authored routes; found " + routes.Length);
        foreach (var route in routes)
        {
            var old = route.GetComponentsInChildren<BotWaypoint>(true);
            int start = Array.FindIndex(old, w => w.IsJump && w.transform.position.z > -138 && w.transform.position.z < -133);
            int join = Array.FindIndex(old, start + 1, w => w.transform.position.z >= -98.8f && w.transform.position.z < -97f);
            if (start < 1 || join < start) throw new Exception("Cannot locate disc section in " + route.name);
            bool right = route.name == "BotRoute_B", middle = route.name == "BotRoute_C";
            var line = new[] {
                At(right ? 4.67f : -2.94f, -129.48f),
                At(right ? 7.86f : middle ? 0.88f : -5.99f, -124.08f),
                At(right ? 4.67f : -2.94f, -118.93f),
                At(right ? 7.86f : middle ? 0.88f : -5.99f, -113.53f),
                At(right ? 4.67f : -2.94f, -108.37f)
            };
            foreach (var disc in line) used.Add(disc);
            var exit = On(land, new Vector3(right ? 3.2f : middle ? 0f : -1.4f, 0, -103.8f), BotWaypoint.Action.Walk);
            var section = new List<Key>();
            for (int i = 0; i < line.Length; i++)
            {
                Vector3 previous = i == 0 ? old[start].transform.position : line[i - 1].transform.position;
                Vector3 next = i + 1 < line.Length ? line[i + 1].transform.position : exit.Pos;
                section.Add(On(line[i], Inset(line[i], previous), BotWaypoint.Action.Walk));
                section.Add(On(line[i], Inset(line[i], next), BotWaypoint.Action.Jump));
            }
            section.Add(exit);
            foreach (var pos in right ? new[] { new Vector3(2.2f, 0, -102f), new Vector3(0, 0, -100.5f), new Vector3(-2.7f, 0, -99f) }
                : middle ? new[] { new Vector3(-1, 0, -102f), new Vector3(-3, 0, -100.2f) }
                : new[] { new Vector3(-2, 0, -102f), new Vector3(-3.5f, 0, -100.5f) })
                section.Add(On(land, pos, BotWaypoint.Action.Walk));
            var prefix = old.Take(start + 1).Select(w => new Key { Original = w, Pos = w.transform.position, Action = w.action }).ToList();
            // A previous take-off repair moved the jump back but left a forward waypoint before it.
            while (prefix.Count >= 2 && prefix[prefix.Count - 2].Pos.z > prefix.Last().Pos.z)
                prefix.RemoveAt(prefix.Count - 2);
            var suffix = old.Skip(join).Select(w => new Key { Original = w, Pos = w.transform.position, Action = w.action }).ToList();
            var check = new List<Key> { prefix.Last() }; check.AddRange(section); check.Add(suffix.First());
            float longest = 0;
            for (int i = 0; i + 1 < check.Count; i++)
            {
                var a = check[i]; var b = check[i + 1];
                float length = BotNavGraph.Flat(b.Pos - a.Pos).magnitude;
                if (a.Action == BotWaypoint.Action.Jump)
                {
                    longest = Mathf.Max(longest, length);
                    foreach (var s in stats)
                    {
                        float peak = s.maxJumpHeight * s.maxJumpHeight / (2f * s.gravity);
                        float dy = b.Pos.y - a.Pos.y;
                        float reach = dy > peak * 0.9f ? 0f : Mathf.Max(s.topSpeed, s.runningTopSpeed) *
                            (s.maxJumpHeight / s.gravity + Mathf.Sqrt(2f * (peak - dy) / s.fallGravity)) * 0.9f;
                        if (length > reach) issues.Add($"{route.name}: jump {i} ({length:F2}m) exceeds {s.name} reach ({reach:F2}m)");
                    }
                }
                else
                {
                    int steps = Mathf.Max(1, Mathf.CeilToInt(length / 0.3f));
                    for (int k = 0; k <= steps; k++)
                    {
                        Vector3 p = Vector3.Lerp(a.Pos, b.Pos, k / (float)steps);
                        var hits = Physics.RaycastAll(p + Vector3.up * 0.35f, Vector3.down, 1.1f,
                            Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
                        if (!hits.Any(h => h.normal.y > 0.65f && !BotWorld.IsKillZone(h.collider)))
                        { issues.Add($"{route.name}: unsupported walk {i} at {p:F2}"); break; }
                        foreach (var c in Physics.OverlapCapsule(p + Vector3.up * 0.55f, p + Vector3.up * 1.4f,
                            0.3f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                        {
                            if (c == land || c == a.Surface || c == b.Surface || BotWorld.IsHazard(c) || c.bounds.max.y <= p.y + 0.25f) continue;
                            issues.Add($"{route.name}: walk {i} blocked by {c.name} at {p:F2}"); break;
                        }
                    }
                }
            }
            prefix.AddRange(section); prefix.AddRange(suffix); plans.Add(route, prefix);
            summaries.Add(new { route = route.name, lane = right ? "right" : middle ? "middle" : "left",
                discs = line.Select(d => new { x = d.transform.position.x, z = d.transform.position.z }).ToArray(),
                longestJump = longest, before = old.Length, after = prefix.Count });
        }
        if (!apply || issues.Count > 0) return new { applied = false, usedDiscs = used.Count, summaries, issues };
        Undo.IncrementCurrentGroup(); int group = Undo.GetCurrentGroup();
        Undo.SetCurrentGroupName("Distribute Bot Routes Across All Spinning Discs");
        try
        {
            foreach (var plan in plans)
            {
                var retained = new HashSet<BotWaypoint>(plan.Value.Where(k => k.Original != null).Select(k => k.Original));
                foreach (var wp in plan.Key.GetComponentsInChildren<BotWaypoint>(true)) if (!retained.Contains(wp)) Undo.DestroyObjectImmediate(wp.gameObject);
                for (int i = 0; i < plan.Value.Count; i++)
                {
                    var key = plan.Value[i];
                    var wp = key.Original != null ? key.Original : BotRouteTools.CreateWaypoint(plan.Key.transform, key.Pos);
                    if (wp.transform.GetSiblingIndex() != i)
                    { Undo.RecordObject(wp.transform, "Order Disc Waypoints"); wp.transform.SetSiblingIndex(i); }
                    if (key.Original == null)
                    { wp.action = key.Action; wp.radius = 0.45f; wp.laneWidth = 0f; }
                }
                var named = plan.Key.GetComponentsInChildren<BotWaypoint>(true);
                for (int i = 0; i < named.Length; i++)
                {
                    string name = $"WP_{i:00}_{named[i].action}";
                    if (named[i].name == name) continue;
                    Undo.RecordObject(named[i].gameObject, "Name Disc Route Waypoints");
                    named[i].name = name;
                }
            }
            EditorSceneManager.MarkSceneDirty(scene);
        }
        catch { Undo.RevertAllDownToGroup(group); throw; }
        finally { Undo.CollapseUndoOperations(group); }
        return new { applied = true, usedDiscs = used.Count, summaries, issues };
    }

    public static object Inspect()
    {
        var colliders = Object.FindObjectsByType<Collider>(FindObjectsSortMode.None)
            .Where(c => c.enabled && !c.isTrigger && c.bounds.max.z > -136 && c.bounds.min.z < -104 &&
                c.bounds.max.x > -15 && c.bounds.min.x < 15).Select(c => new {
                    id = c.GetInstanceID(), name = Path(c.transform), type = c.GetType().Name,
                    pos = c.transform.position, min = c.bounds.min, max = c.bounds.max,
                    mesh = c is MeshCollider m ? (m.sharedMesh == null ? "EMPTY" : m.sharedMesh.name) : "",
                    scripts = c.GetComponentsInParent<MonoBehaviour>().Where(mb => mb != null)
                        .Select(mb => new { name = mb.GetType().FullName, pos = mb.transform.position,
                            scale = mb.transform.lossyScale }).ToArray()
                }).ToArray();
        var routes = Object.FindObjectsByType<BotRoute>(FindObjectsInactive.Include, FindObjectsSortMode.None).Select(r => new {
            name = r.name, active = r.gameObject.activeInHierarchy, enabled = r.enabled, points = r.GetComponentsInChildren<BotWaypoint>(true).Select((p, i) => new { i, pos = p.transform.position,
                action = p.action.ToString() }).Where(p => p.pos.z > -140 && p.pos.z < -103).ToArray() }).ToArray();
        System.IO.File.WriteAllText("Temp/BotDiscs.json", JsonConvert.SerializeObject(new { colliders, routes }, Formatting.Indented,
            new JsonSerializerSettings { ReferenceLoopHandling = ReferenceLoopHandling.Ignore }));
        return new { scene = SceneManager.GetActiveScene().path, colliders = colliders.Length, report = "Temp/BotDiscs.json" };
    }

    private static string Path(Transform t) => t.parent == null ? t.name : Path(t.parent) + "/" + t.name;
}
