using System;
using System.Linq;
using AdventureMultiplayer;
using Newtonsoft.Json;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

public static class BotJoinAudit
{
    public static string Path(Transform t) => t.parent == null ? t.name : Path(t.parent) + "/" + t.name;
    public static Collider Ground(Vector3 p)
    {
        return Physics.RaycastAll(p + Vector3.up * .6f, Vector3.down, 1.8f,
            Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)
            .OrderBy(h => h.distance).Where(h => h.normal.y > .65f && !BotWorld.IsKillZone(h.collider) && !BotWorld.IsHazard(h.collider) &&
                !BotRouteBridgeTools.IsBridgeRope(h.collider)).Select(h => h.collider).FirstOrDefault();
    }
    public static object Inspect()
    {
        Physics.SyncTransforms();
        var scene = SceneManager.GetActiveScene();
        var routes = Object.FindObjectsByType<BotRoute>(FindObjectsInactive.Include, FindObjectsSortMode.None)
            .Where(r => r.gameObject.scene == scene).OrderBy(r => r.name).Select(r => new {
                name = r.name, active = r.gameObject.activeInHierarchy, points = r.GetComponentsInChildren<BotWaypoint>(true)
                .Select((w,i) => { var p = w.transform.position; var g = Ground(p); return new {
                    i, x=p.x, y=p.y, z=p.z, action=w.action.ToString(), radius=w.radius, lane=w.laneWidth,
                    ground=g == null ? null : Path(g.transform), watch=w.watchPoint == null ? null : Path(w.watchPoint),
                    wait=w.waitFor.ToString() }; }).ToArray() }).ToArray();
        var hints = Object.FindObjectsByType<BotObstacleHint>(FindObjectsInactive.Include, FindObjectsSortMode.None)
            .Select(h => new { name=Path(h.transform), behavior=h.behavior.ToString(), x=h.transform.position.x,
                y=h.transform.position.y, z=h.transform.position.z }).ToArray();
        var geometry = Object.FindObjectsByType<Collider>(FindObjectsSortMode.None).Where(c => c.enabled && !c.isTrigger &&
            c.gameObject.scene == scene && c.bounds.min.y < 20 && c.bounds.max.y > -3).Select(c => new {
                id=c.GetInstanceID(), name=Path(c.transform), type=c.GetType().Name,
                x0=c.bounds.min.x,x1=c.bounds.max.x,y0=c.bounds.min.y,y1=c.bounds.max.y,z0=c.bounds.min.z,z1=c.bounds.max.z,
                motion=c.GetComponentsInParent<MonoBehaviour>().Where(m=>m!=null).Select(m=>m.GetType().Name).ToArray()
            }).ToArray();
        System.IO.File.WriteAllText("Temp/BotJoinAudit.json",JsonConvert.SerializeObject(new {routes,hints,geometry},Formatting.Indented));
        return new { scene=scene.path, dirty=scene.isDirty, routes=routes.Select(r=>new {r.name,r.active,count=r.points.Length}),
            hints, report="Temp/BotJoinAudit.json" };
    }
}

