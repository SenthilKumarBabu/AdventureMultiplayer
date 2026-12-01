using System.Linq;
using AdventureMultiplayer;
using UnityEngine;
public static class BotSectionHazardProbe
{
    public static object Run() => Object.FindObjectsByType<ObstacleKnockback>(FindObjectsSortMode.None)
        .Where(h => h.transform.position.z > -60 && h.transform.position.z < -15)
        .Select(h => new { h.name, type = h.Type.ToString(), pos = h.transform.position.ToString(),
            colliders = h.GetComponentsInChildren<Collider>().Select(c => new {
                c.name, shape = c.GetType().Name, c.isTrigger, bounds = c.bounds.ToString(),
                predictable = BotMotionPredictor.IsPredictable(c),
                mesh = c is MeshCollider mc ? new { mc.convex, mc.sharedMesh.isReadable, triangles = mc.sharedMesh.triangles.Length / 3 } : null,
                components = c.GetComponentsInParent<Component>().Select(x => x.GetType().Name).ToArray()
            }).ToArray() }).ToArray();
}
