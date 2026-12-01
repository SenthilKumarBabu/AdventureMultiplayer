using System.Linq;
using AdventureMultiplayer;
using Newtonsoft.Json;
using UnityEngine;
using Object=UnityEngine.Object;
public static class BotJoinProbe
{
    public static object Run()
    {
        Physics.SyncTransforms();
        var rows=Object.FindObjectsByType<BotRoute>(FindObjectsInactive.Include,FindObjectsSortMode.None)
            .OrderBy(r=>r.name).SelectMany(r=>r.GetComponentsInChildren<BotWaypoint>(true).Select((w,i)=>new {r,w,i}))
            .Where(q=>q.w.transform.position.z > -78 && q.w.transform.position.z < 42)
            .Select(q=>new {route=q.r.name,q.i,x=q.w.transform.position.x,y=q.w.transform.position.y,z=q.w.transform.position.z,
                hits=Physics.RaycastAll(new Vector3(q.w.transform.position.x,25,q.w.transform.position.z),Vector3.down,40,
                    Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore).OrderBy(h=>h.distance).Where(h=>h.normal.y>.4f)
                    .Select(h=>new {name=h.collider.name,y=h.point.y,ny=h.normal.y,hazard=BotWorld.IsHazard(h.collider),
                        ride=BotWorld.IsRideablePlatform(h.collider),bounce=BotWorld.IsBouncePlatform(h.collider)}).ToArray()}).ToArray();
        System.IO.File.WriteAllText("Temp/BotJoinProbe.json",JsonConvert.SerializeObject(rows));
        return new {report="Temp/BotJoinProbe.json",count=rows.Length};
    }
    public static object IslandGrid()
    {
        var rows=new System.Collections.Generic.List<object>();
        for(float z=-64;z<=-58;z+=.5f)
        for(float x=-3;x<=4.5f;x+=.5f)
        {
            var hits=Physics.RaycastAll(new Vector3(x,20,z),Vector3.down,15,Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore);
            foreach(var h in hits.Where(h=>h.collider.name=="land_005"))
                rows.Add(new {x,z,y=h.point.y,normal=h.normal.y});
        }
        System.IO.File.WriteAllText("Temp/BotIslandGrid.json",JsonConvert.SerializeObject(rows));
        return "Temp/BotIslandGrid.json";
    }
}
