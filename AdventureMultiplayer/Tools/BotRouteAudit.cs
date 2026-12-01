using System;
using System.Collections.Generic;
using System.Linq;
using AdventureMultiplayer;
using Newtonsoft.Json;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

public static class BotRouteAudit
{
    public static object Geometry()
    {
        var records = new List<object>();
        foreach (var c in Object.FindObjectsByType<Collider>(FindObjectsSortMode.None))
        {
            if (!c.enabled || c.isTrigger || c.bounds.max.z < -173 || c.bounds.min.z > -132 ||
                c.bounds.max.x < -9 || c.bounds.min.x > 10 || c.bounds.min.y > 4 || c.bounds.max.y < -1) continue;
            var b = c.bounds;
            records.Add(new { path = Path(c.transform), type = c.GetType().Name,
                x0 = b.min.x, x1 = b.max.x, y0 = b.min.y, y1 = b.max.y, z0 = b.min.z, z1 = b.max.z,
                hazard = BotWorld.IsHazard(c), motion = c.GetComponentsInParent<MonoBehaviour>()
                    .Where(m => m != null).Select(m => m.GetType().Name).ToArray() });
        }
        System.IO.File.WriteAllText("Temp/BotRouteGeometry.json", JsonConvert.SerializeObject(records, Formatting.Indented));
        return new { colliders = records.Count, report = "Temp/BotRouteGeometry.json" };
    }

    public static object Inspect()
    {
        Physics.SyncTransforms();
        var records = new List<object>();
        var summaries = new List<object>();
        foreach (var route in Object.FindObjectsByType<BotRoute>(FindObjectsSortMode.None).OrderBy(r => r.name))
        {
            var pts = route.Points;
            int suspect = 0, nearby = 0;
            for (int i = 0; i < pts.Length; i++)
            {
                var wp = pts[i]; Vector3 p = wp.transform.position;
                var issues = new List<string>();
                string ground = Ground(p, out float groundY);
                if (ground == null) issues.Add("waypoint unsupported");
                if (i + 1 < pts.Length && !wp.IsJump)
                {
                    Vector3 q = pts[i + 1].transform.position;
                    int samples = Mathf.Max(1, Mathf.CeilToInt(Vector3.Distance(p, q) / 0.35f));
                    for (int s = 0; s <= samples; s++)
                    {
                        var at = Vector3.Lerp(p, q, s / (float)samples);
                        if (Ground(at, out _) == null) { issues.Add($"unsupported walk at {at:F2}"); break; }
                    }
                    if (Physics.Linecast(p + Vector3.up * 0.6f, q + Vector3.up * 0.6f, out var hit,
                        Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore) && !BotWorld.IsHazard(hit.collider))
                        issues.Add("walk blocked by " + Path(hit.collider.transform));
                }
                if (issues.Count > 0) { suspect++; if (p.z > -190 && p.z < -130) nearby++; }
                records.Add(new { route = route.name, index = i, name = wp.name,
                    x = p.x, y = p.y, z = p.z, action = wp.action.ToString(), wp.radius, wp.laneWidth,
                    ground, groundY, issues });
            }
            summaries.Add(new { route = route.name, points = pts.Length, suspectSegments = suspect,
                suspectsNearBridge = nearby });
        }
        System.IO.File.WriteAllText("Temp/BotRouteAudit.json", JsonConvert.SerializeObject(records, Formatting.Indented));
        return new { scene = SceneManager.GetActiveScene().path, summaries, report = "Temp/BotRouteAudit.json" };
    }

    private static string Ground(Vector3 p, out float y)
    {
        y = 0;
        foreach (var h in Physics.RaycastAll(p + Vector3.up * 0.35f, Vector3.down, 1.2f,
            Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore).OrderBy(h => h.distance))
        {
            if (h.normal.y < 0.65f || BotRouteBridgeTools.IsBridgeRope(h.collider)) continue;
            if (BotWorld.IsKillZone(h.collider)) continue;
            y = h.point.y;
            return Path(h.collider.transform);
        }
        return null;
    }

    private static string Path(Transform t) => t.parent == null ? t.name : Path(t.parent) + "/" + t.name;
}
