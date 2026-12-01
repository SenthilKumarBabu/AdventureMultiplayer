using System;
using System.Collections.Generic;
using System.Linq;
using AdventureMultiplayer;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

public static class BotBridgeIslandRepair
{
    private sealed class Point
    {
        public BotWaypoint Original;
        public Vector3 Pos;
        public BotWaypoint.Action Action;
        public float Radius, Lane;
    }

    private static Collider Land;
    private static BotObstacleHint Bridge;

    public static object Preview() => Run(false);
    public static object Apply() => Run(true);

    private static object Run(bool apply)
    {
        if (Application.isPlaying) throw new InvalidOperationException("Repair in Edit Mode.");
        var scene = SceneManager.GetActiveScene();
        if (scene.path != "Assets/RC/Scenes/DeathRunL1.unity") throw new InvalidOperationException("This repair targets DeathRunL1.");
        Land = Object.FindObjectsByType<Collider>(FindObjectsSortMode.None).Single(c => c.name == "land_001" &&
            c.gameObject.scene == scene && c.bounds.min.z < -171 && c.bounds.max.z > -134);
        Bridge = Object.FindObjectsByType<BotObstacleHint>(FindObjectsSortMode.None).First(h =>
            h.gameObject.scene == scene && h.behavior == BotObstacleHint.Behavior.Bridge && h.HasCrossingLine);
        Physics.SyncTransforms();
        var plans = new Dictionary<BotRoute, List<Point>>();
        var issues = new List<string>();
        var summaries = new List<object>();
        foreach (var route in Object.FindObjectsByType<BotRoute>(FindObjectsSortMode.None).Where(r => r.gameObject.scene == scene))
        {
            var original = route.Points;
            var points = original.Select(w => new Point { Original = w, Pos = w.transform.position,
                Action = w.action, Radius = w.radius, Lane = w.laneWidth }).ToList();
            int bridgeEnd = points.FindLastIndex(p => p.Pos.z > -172 && p.Pos.z < -171 && Mathf.Abs(p.Pos.x - 1.776f) < 0.2f);
            int takeoff = points.FindIndex(bridgeEnd + 1, p => p.Action == BotWaypoint.Action.Jump && p.Pos.z > -138 && p.Pos.z < -131);
            if (bridgeEnd < 0 || takeoff < 0) throw new Exception("Cannot locate island section in " + route.name);
            if (route.name == "BotRoute_A")
            {
                var replacement = new List<Point>();
                replacement.Add(Island(1.776f, -170.2f));
                replacement.Add(Island(0f, -169.5f));
                replacement.Add(Island(-1.6f, -168.5f));
                for (float z = -167.5f; z <= -143.5f; z += 1f) replacement.Add(Island(-1.6f, z));
                replacement.Add(Island(-0.6f, -142.2f));
                replacement.Add(Island(-0.6f, -139.95f));
                replacement.Add(Island(-0.6f, -138.45f));
                replacement.Add(Island(-1.3f, -136.2f));
                replacement.Add(Island(-2.05f, -135f, BotWaypoint.Action.Jump));
                var previous = points.GetRange(bridgeEnd + 1, takeoff - bridgeEnd);
                if (previous.Count == replacement.Count)
                    for (int j = 0; j < replacement.Count; j++)
                        if (Vector3.Distance(previous[j].Pos, replacement[j].Pos) < 0.001f && previous[j].Action == replacement[j].Action)
                            replacement[j].Original = previous[j].Original;
                points.RemoveRange(bridgeEnd + 1, takeoff - bridgeEnd);
                points.InsertRange(bridgeEnd + 1, replacement);
            }
            else if (route.name == "BotRoute_B")
            {
                Move(points[bridgeEnd + 1], 1.776f, -170.2f);
                Move(points[bridgeEnd + 2], 3.2f, -169.7f);
                Move(points[bridgeEnd + 3], 4.7f, -169.2f);
                Move(points[bridgeEnd + 4], 4.7f, -168.7f);
                Move(points[takeoff], 3.2f, -135f);
            }
            else if (route.name == "BotRoute_C")
            {
                Move(points[takeoff - 1], -0.55f, -135.7f);
                Move(points[takeoff], -2.4f, -135f);
                // Match the sagging deck instead of leaving a nine-metre floating segment.
                for (int i = points.Count - 2; i >= 0; i--)
                {
                    var a = points[i]; var b = points[i + 1];
                    if (a.Pos.z < -183 || b.Pos.z > -171 || a.Action != BotWaypoint.Action.Careful) continue;
                    int steps = Mathf.CeilToInt(Vector3.Distance(a.Pos, b.Pos) / 0.75f);
                    for (int s = steps - 1; s > 0; s--)
                    {
                        Vector3 p = Deck(Vector3.Lerp(a.Pos, b.Pos, s / (float)steps));
                        points.Insert(i + 1, new Point { Pos = p, Action = BotWaypoint.Action.Careful, Radius = 0.45f });
                    }
                }
            }
            Validate(route.name, points, issues);
            plans.Add(route, points);
            summaries.Add(new { route = route.name, before = original.Length, after = points.Count,
                moved = points.Count(p => p.Original != null && Vector3.Distance(p.Original.transform.position, p.Pos) > 0.001f),
                added = points.Count(p => p.Original == null), removed = original.Count(w => !points.Any(p => p.Original == w)) });
        }
        if (issues.Count > 0 || !apply) return new { applied = false, summaries, issues };
        Undo.IncrementCurrentGroup();
        int group = Undo.GetCurrentGroup();
        Undo.SetCurrentGroupName("Repair Bridge And First Island Bot Routes");
        try
        {
            foreach (var plan in plans)
            {
                var keep = new HashSet<BotWaypoint>(plan.Value.Where(p => p.Original != null).Select(p => p.Original));
                foreach (var wp in plan.Key.Points) if (!keep.Contains(wp)) Undo.DestroyObjectImmediate(wp.gameObject);
                for (int i = 0; i < plan.Value.Count; i++)
                {
                    var p = plan.Value[i];
                    var wp = p.Original != null ? p.Original : BotRouteTools.CreateWaypoint(plan.Key.transform, p.Pos);
                    if (wp.transform.GetSiblingIndex() != i)
                    {
                        Undo.RecordObject(wp.transform, "Order Route Waypoint");
                        wp.transform.SetSiblingIndex(i);
                    }
                    if (wp.transform.position != p.Pos || wp.action != p.Action || wp.radius != p.Radius || wp.laneWidth != p.Lane)
                    {
                        Undo.RecordObject(wp.transform, "Move Route Onto Supported Ground");
                        Undo.RecordObject(wp, "Set Safe Route Clearance");
                        wp.transform.position = p.Pos;
                        wp.action = p.Action; wp.radius = p.Radius; wp.laneWidth = p.Lane;
                    }
                }
                BotRouteTools.Rename(plan.Key.transform);
            }
            EditorSceneManager.MarkSceneDirty(scene);
        }
        catch { Undo.RevertAllDownToGroup(group); throw; }
        finally { Undo.CollapseUndoOperations(group); }
        return new { applied = true, summaries, issues };
    }

    private static Point Island(float x, float z, BotWaypoint.Action action = BotWaypoint.Action.Walk)
    {
        var p = new Point { Action = action, Radius = action == BotWaypoint.Action.Jump ? 0.45f : 0.65f, Lane = 0.5f };
        Move(p, x, z);
        return p;
    }

    private static void Move(Point p, float x, float z)
    {
        if (!Land.Raycast(new Ray(new Vector3(x, 5f, z), Vector3.down), out var hit, 10f) || hit.normal.y < 0.65f)
            throw new Exception($"No island ground at {x}, {z}");
        p.Pos = hit.point + Vector3.up * 0.3f;
        p.Radius = p.Action == BotWaypoint.Action.Jump ? 0.45f : 0.65f;
        p.Lane = 0.5f;
    }

    private static Vector3 Deck(Vector3 p)
    {
        float best = float.MaxValue; Vector3 result = default;
        foreach (var c in Bridge.GetComponentsInChildren<Collider>())
            if (c.enabled && !c.isTrigger && !BotRouteBridgeTools.IsBridgeRope(c) &&
                c.Raycast(new Ray(new Vector3(p.x, 5f, p.z), Vector3.down), out var hit, 10f) &&
                hit.normal.y > 0.65f && hit.distance < best)
            { best = hit.distance; result = hit.point + Vector3.up * 0.3f; }
        if (best == float.MaxValue) throw new Exception("No bridge deck at " + p);
        return result;
    }

    private static void Validate(string name, List<Point> pts, List<string> issues)
    {
        for (int i = 0; i + 1 < pts.Count; i++)
        {
            var a = pts[i]; var b = pts[i + 1];
            if (a.Pos.z < -182.8f || a.Pos.z > -134.9f || a.Action == BotWaypoint.Action.Jump) continue;
            int steps = Mathf.Max(1, Mathf.CeilToInt(Vector3.Distance(a.Pos, b.Pos) / 0.3f));
            for (int s = 0; s <= steps; s++)
            {
                Vector3 p = Vector3.Lerp(a.Pos, b.Pos, s / (float)steps);
                bool supported = Physics.RaycastAll(p + Vector3.up * 0.35f, Vector3.down, 1.1f,
                    Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)
                    .Any(h => h.normal.y > 0.65f && !BotRouteBridgeTools.IsBridgeRope(h.collider) && !BotWorld.IsKillZone(h.collider));
                if (!supported) { issues.Add($"{name} segment {i} unsupported at {p:F2}"); break; }
                foreach (var c in Physics.OverlapCapsule(p + Vector3.up * 0.55f, p + Vector3.up * 1.4f,
                    0.3f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                {
                    if (c == Land || BotWorld.IsHazard(c) || c.bounds.max.y <= p.y + 0.25f) continue;
                    // Deck planks support the feet; bridge posts and ropes remain obstacles.
                    if (c.name.StartsWith("Plate", StringComparison.Ordinal)) continue;
                    issues.Add($"{name} segment {i} body blocked by {c.name} at {p:F2}");
                    break;
                }
            }
        }
    }
}
