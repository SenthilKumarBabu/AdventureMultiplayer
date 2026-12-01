using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AdventureMultiplayer
{
    /// <summary>Keep authored crossings on the deck of bridges with a crossing-line hint.</summary>
    public static class BotRouteBridgeTools
    {
        // The Deathrun bridge has separate solid Rope colliders. They still block players,
        // but their upward faces must never become route-generator ground.
        public static bool IsBridgeRope(Collider collider)
        {
            var hint = collider.GetComponentInParent<BotObstacleHint>();
            if (hint == null || hint.behavior != BotObstacleHint.Behavior.Bridge) return false;
            for (var t = collider.transform; t != null; t = t.parent)
            {
                if (t.name == "Rope" || t.name.StartsWith("Rope (", System.StringComparison.Ordinal)) return true;
                if (t == hint.transform) break;
            }
            return false;
        }

        [MenuItem("Tools/RC/Bot Route/Repair Bridge Crossings")]
        private static void Repair()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Repair Bridge Crossings");
            int changed = 0;
            foreach (var route in Object.FindObjectsByType<BotRoute>(FindObjectsSortMode.None))
                if (route.gameObject.scene == SceneManager.GetActiveScene()) changed += ConstrainToDeck(route);
            Undo.CollapseUndoOperations(group);
            Debug.Log($"[BotRouteBridgeTools] Repaired {changed} bridge waypoints. Scene left unsaved; Undo restores the previous routes.");
            Report();
        }

        public static int ConstrainToDeck(BotRoute route)
        {
            int changed = 0;
            var points = route.Points;
            foreach (var hint in Object.FindObjectsByType<BotObstacleHint>(FindObjectsSortMode.None))
            {
                if (hint.gameObject.scene != route.gameObject.scene ||
                    hint.behavior != BotObstacleHint.Behavior.Bridge || !hint.HasCrossingLine) continue;
                var colliders = hint.GetComponentsInChildren<Collider>();
                for (int i = 0; i < points.Length; i++)
                {
                    var wp = points[i];
                    if (!TryProject(hint, colliders, wp.transform.position, out Vector3 deck)) continue;
                    // Preserve a deliberate take-off from the far end to ground beyond the bridge.
                    bool jumpOff = wp.IsJump && i + 1 < points.Length &&
                        !TryProject(hint, colliders, points[i + 1].transform.position, out _);
                    // A wait at the deck exit may guard a hazard on the next island.
                    var action = jumpOff || wp.action == BotWaypoint.Action.Wait
                        ? wp.action : BotWaypoint.Action.Careful;
                    if (Vector3.Distance(wp.transform.position, deck) < 0.001f &&
                        wp.action == action && wp.laneWidth == 0f && wp.radius == 0.45f) continue;
                    Undo.RecordObject(wp.transform, "Move Waypoint To Bridge Deck");
                    Undo.RecordObject(wp, "Keep Bot On Bridge Deck");
                    wp.transform.position = deck;
                    wp.action = action;
                    wp.laneWidth = 0f;
                    wp.radius = 0.45f;
                    EditorUtility.SetDirty(wp);
                    changed++;
                }
            }
            if (changed > 0)
            {
                BotRouteTools.Rename(route.transform);
                UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(route.gameObject.scene);
            }
            return changed;
        }

        private static bool TryProject(BotObstacleHint hint, Collider[] colliders, Vector3 p, out Vector3 deck)
        {
            deck = default;
            Vector3 a = hint.pathA.position, b = hint.pathB.position;
            Vector3 ab = b - a;
            ab.y = 0f;
            if (ab.sqrMagnitude < 0.01f) return false;
            Vector3 ap = p - a;
            ap.y = 0f;
            float t = Vector3.Dot(ap, ab) / ab.sqrMagnitude;
            if (t < 0f || t > 1f) return false;
            Vector3 line = Vector3.Lerp(a, b, t);
            Vector3 side = p - line;
            side.y = 0f;
            // Limit the repair to this bridge's footprint, including its side ropes.
            if (side.magnitude > 2.5f) return false;
            float top = float.MinValue, bottom = float.MaxValue;
            foreach (var c in colliders)
            {
                if (!c.enabled || c.isTrigger || IsBridgeRope(c)) continue;
                top = Mathf.Max(top, c.bounds.max.y);
                bottom = Mathf.Min(bottom, c.bounds.min.y);
            }
            if (top < bottom || p.y < bottom - 1f || p.y > top + 2f) return false;
            var ray = new Ray(new Vector3(line.x, top + 1f, line.z), Vector3.down);
            float best = float.MaxValue;
            foreach (var c in colliders)
            {
                if (!c.enabled || c.isTrigger || IsBridgeRope(c)) continue;
                if (!c.Raycast(ray, out RaycastHit hit, top - bottom + 2f) || hit.normal.y < 0.65f) continue;
                if (hit.distance >= best) continue;
                best = hit.distance;
                deck = hit.point + Vector3.up * 0.3f;
            }
            return best < float.MaxValue;
        }

        [MenuItem("Tools/RC/Bot Route/Report Bridge Crossings")]
        private static void Report()
        {
            var sb = new StringBuilder();
            var reported = new System.Collections.Generic.HashSet<BotWaypoint>();
            sb.AppendLine($"scene={SceneManager.GetActiveScene().path} playing={EditorApplication.isPlaying}");
            foreach (var route in Object.FindObjectsByType<BotRoute>(FindObjectsSortMode.None))
            foreach (var hint in Object.FindObjectsByType<BotObstacleHint>(FindObjectsSortMode.None))
            {
                if (hint.gameObject.scene != route.gameObject.scene ||
                    hint.behavior != BotObstacleHint.Behavior.Bridge || !hint.HasCrossingLine) continue;
                var colliders = hint.GetComponentsInChildren<Collider>();
                foreach (var wp in route.Points)
                    if (TryProject(hint, colliders, wp.transform.position, out var deck) && reported.Add(wp))
                        sb.AppendLine($"{route.name}/{wp.name} pos={wp.transform.position:F3} deck={deck:F3} error={Vector3.Distance(wp.transform.position, deck):F4} lane={wp.laneWidth} radius={wp.radius}");
            }
            System.IO.File.WriteAllText("Temp/BotBridgeReport.txt", sb.ToString());
            Debug.Log("[BotRouteBridgeTools] Wrote Temp/BotBridgeReport.txt");
        }
    }
}
