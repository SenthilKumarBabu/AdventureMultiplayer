using System.Linq;
using AdventureMultiplayer;
using Newtonsoft.Json;
using UnityEngine;
using UnityEditor;
public static class BotPostMushroomProbe
{
 public static object Run()
 {
  var routes=Object.FindObjectsByType<BotRoute>(FindObjectsSortMode.None).OrderBy(r=>r.name).Select(r=>new {r.name,points=r.Points.Where(w=>w.transform.position.z> -56&&w.transform.position.z< -31).Select(w=>new {w.name,pos=w.transform.position.ToString("F2"),action=w.action.ToString()}).ToArray()}).ToArray();
  var cols=Object.FindObjectsByType<Collider>(FindObjectsSortMode.None).Where(c=>!c.isTrigger&&c.bounds.max.z> -56&&c.bounds.min.z< -31&&c.bounds.max.x> -6&&c.bounds.min.x<6&&c.bounds.max.y>4&&c.bounds.min.y<10)
   .Select(c=>new {c.name,path=AnimationUtility.CalculateTransformPath(c.transform,null),bounds=c.bounds.ToString("F2"),prefab=PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(c),hazard=BotWorld.IsHazard(c)}).ToArray();
  System.IO.File.WriteAllText("Temp/post-mushroom-probe.json",JsonConvert.SerializeObject(new {routes,cols},Formatting.Indented));
  return new {routes,cols};
 }
}
