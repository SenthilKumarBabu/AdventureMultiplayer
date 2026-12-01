using System.Text;
using PLAYERTWO.PlatformerProject;
using UnityEditor;
using UnityEngine;

namespace AdventureMultiplayer.Editor
{
    /// <summary>
    /// "Why doesn't the route go this way?" Select two GameObjects (start and end of the line
    /// you expected) and run Tools > RC > Bot Route > Probe Line Between Selected. Every 0.5 m
    /// along the straight line it logs what the route generator sees there: the ground (height,
    /// steepness, collider), whether a standing player would be blocked and by what, how far the
    /// nearest drop-off is, and whether the spot counts as a hazard — using the same thresholds
    /// as BotRouteGenerator.
    /// </summary>
    public static class BotRoutePathProbe
    {
        private const float k_minNormalY = 0.65f;   // BotRouteGenerator.ScanCell
        private const float k_cell       = 0.75f;   // BotRouteGenerator default cell size

        [MenuItem("Tools/RC/Bot Route/Probe Line Between Selected")]
        private static void Probe()
        {
            var sel = Selection.gameObjects;
            if (sel.Length != 2)
            {
                EditorUtility.DisplayDialog("Probe Line", "Select exactly two GameObjects: the start and the end of the line.", "OK");
                return;
            }

            ProbeLine(sel[0].transform.position, sel[1].transform.position, sel[0].name, sel[1].name);
        }

        /// <summary>The straight line from the first bot spawn point to the first checkpoint — no selection needed.</summary>
        [MenuItem("Tools/RC/Bot Route/Probe Line Spawn To First Checkpoint")]
        private static void ProbeStart()
        {
            var rm = Object.FindFirstObjectByType<RaceManager>();
            var spawner = Object.FindFirstObjectByType<BotSpawner>();
            if (rm == null || rm.Checkpoints == null || rm.Checkpoints.Length == 0 || spawner == null)
            {
                Debug.LogWarning("[BotRoutePathProbe] Needs a RaceManager with checkpoints and a BotSpawner in the open scene.");
                return;
            }
            var so = new SerializedObject(spawner).FindProperty("spawnPoints");
            Transform sp = so != null && so.arraySize > 0 ? so.GetArrayElementAtIndex(0).objectReferenceValue as Transform : null;
            if (sp == null) { Debug.LogWarning("[BotRoutePathProbe] BotSpawner has no spawn points."); return; }

            var cp  = rm.Checkpoints[0];
            var col = cp.GetComponent<Collider>();
            Vector3 end = col != null ? col.bounds.center : cp.transform.position;
            ProbeLine(sp.position, end, sp.name, cp.name);
        }

        private static void ProbeLine(Vector3 a, Vector3 b, string an, string bn)
        {
            var sb = new StringBuilder($"[BotRoutePathProbe] '{an}' {a:F1} → '{bn}' {b:F1}\n");
            sb.AppendLine("  dist |  ground y | normalY | ground collider            | blocked by            | edge | hazard");

            float len = Vector3.Distance(BotNavGraph.Flat(a), BotNavGraph.Flat(b));
            int steps = Mathf.Max(1, Mathf.CeilToInt(len / 0.5f));
            float lastY = a.y + 2f;
            for (int s = 0; s <= steps; s++)
            {
                Vector3 p = Vector3.Lerp(a, b, s / (float)steps);
                p.y = Mathf.Max(a.y, b.y) + 20f;

                if (!Physics.SphereCast(p, 0.25f, Vector3.down, out RaycastHit hit, 200f,
                                        Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                {
                    sb.AppendLine($"  {len * s / steps,4:F1} |   NO GROUND");
                    continue;
                }

                Vector3 g = hit.point;
                string steep   = hit.normal.y < k_minNormalY ? " TOO STEEP" : "";
                string blocked = BlockedBy(g);
                int    edge    = EdgeRing(g, (b - a).normalized);
                bool   hazard  = BotWorld.IsHazard(hit.collider);
                string step    = g.y - lastY > 0.55f ? $" STEP UP {g.y - lastY:F1}" : "";
                lastY = g.y;

                sb.AppendLine($"  {len * s / steps,4:F1} | {g.y,9:F2} | {hit.normal.y,7:F2} | {Trim(hit.collider.name, 26),-26} | " +
                              $"{Trim(blocked ?? "-", 21),-21} | {(edge == 4 ? "open" : edge.ToString()),4} | {(hazard ? "YES" : "-")}{steep}{step}");
            }
            sb.AppendLine("  edge = cells (0.75 m) to the nearest drop-off sideways; 1 = very narrow (generator cost x3.4 there).");
            Debug.Log(sb.ToString());
        }

        // Same capsule as BotRouteGenerator.Blocked: a standing player at p.
        private static string BlockedBy(Vector3 p)
        {
            var hits = Physics.OverlapCapsule(p + Vector3.up * 0.55f, p + Vector3.up * 1.6f, 0.28f,
                                              Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            foreach (var c in hits)
            {
                if (c.GetComponentInParent<Player>() != null || BotWorld.IsHazard(c)) continue;
                return c.name;
            }
            return null;
        }

        // 1..3 = a drop-off that many cells to the side, 4 = open ground.
        private static int EdgeRing(Vector3 p, Vector3 forward)
        {
            Vector3 side = Vector3.Cross(Vector3.up, BotNavGraph.Flat(forward)).normalized;
            for (int ring = 1; ring <= 3; ring++)
                foreach (float sgn in new[] { -1f, 1f })
                {
                    Vector3 q = p + side * sgn * ring * k_cell + Vector3.up * 1.2f;
                    if (!Physics.Raycast(q, Vector3.down, out RaycastHit h, 2.2f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                        return ring;
                }
            return 4;
        }

        private static string Trim(string s, int n) => s.Length <= n ? s : s.Substring(0, n - 1) + "…";
    }
}
