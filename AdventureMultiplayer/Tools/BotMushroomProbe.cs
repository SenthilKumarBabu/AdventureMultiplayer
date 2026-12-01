using System.Linq;
using AdventureMultiplayer;
using Newtonsoft.Json;
using UnityEditor;
using UnityEngine;
using Object=UnityEngine.Object;
public static class BotMushroomProbe
{
 public static object Inspect()
 {
  var pads=Object.FindObjectsByType<Collider>(FindObjectsSortMode.None).Where(c=>c.enabled && BotWorld.IsBouncePlatform(c)).Select(c=>{
   var launch=c.GetComponentInParent<JumpingPlatform>();var mushroom=c.GetComponentInParent<MushroomBounce>();
   var so=new SerializedObject((Object)launch??mushroom);return new {name=c.name,id=c.GetInstanceID(),
    x0=c.bounds.min.x,x1=c.bounds.max.x,y0=c.bounds.min.y,y1=c.bounds.max.y,z0=c.bounds.min.z,z1=c.bounds.max.z,
    launch=launch!=null,mushroom=mushroom!=null,force=so.FindProperty("bounceForce").floatValue,
    detection=so.FindProperty("detectionRadius")?.floatValue};}).ToArray();
  var rows=new System.Collections.Generic.List<object>();
  for(float z=-64;z<=-61.5f;z+=.25f)
  for(float x=-.5f;x<=1.5f;x+=.5f)
   foreach(var h in Physics.RaycastAll(new Vector3(x,20,z),Vector3.down,15,Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore)
    .Where(h=>BotWorld.IsBouncePlatform(h.collider)))rows.Add(new {x,z,y=h.point.y,normal=h.normal.y});
  System.IO.File.WriteAllText("Temp/BotMushroomProbe.json",JsonConvert.SerializeObject(new {pads,rows},Formatting.Indented));
  return new {pads,report="Temp/BotMushroomProbe.json"};
 }
}
