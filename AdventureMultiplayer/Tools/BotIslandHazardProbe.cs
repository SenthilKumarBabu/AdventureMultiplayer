using System;
using System.Collections.Generic;
using System.Linq;
using AdventureMultiplayer;
using Newtonsoft.Json.Linq;
using UnityEngine;
using Object=UnityEngine.Object;
public static class BotIslandHazardProbe
{
 public static object Run()
 {
  BotMotionPredictor.Clear();
  var hazards=Object.FindObjectsByType<Collider>(FindObjectsSortMode.None).Where(c=>c.enabled && !c.isTrigger &&
    BotWorld.IsHazard(c) && c.bounds.min.z> -103 && c.bounds.max.z< -70).ToArray();
  var details=hazards.Select(c=>{var spin=c.GetComponentInParent<ithappy.RotationScript>();return new {
   name=c.name,x=c.transform.position.x,y=c.transform.position.y,z=c.transform.position.z,
   axis=spin==null?"unknown":spin.rotationAxis.ToString(),speed=spin==null?0:spin.rotationSpeed,
   predictable=BotMotionPredictor.IsPredictable(c),type=c.GetType().Name};}).ToArray();
  var plan=JObject.Parse(System.IO.File.ReadAllText("Temp/BotIslandWidthPlan.json"));
  var blocked=new List<object>();
  foreach(var r in plan["routes"])
  foreach(var p in r["points"].Where(p=>(float)p["z"]> -100 && (float)p["z"]< -74))
  {
   var pos=new Vector3((float)p["x"],(float)p["y"]+.6f,(float)p["z"]);
   foreach(var h in hazards)
   {
    if(!BotMotionPredictor.IsPredictable(h))continue;
    var spin=h.GetComponentInParent<ithappy.RotationScript>();
    var rcSpin=h.GetComponentInParent<ithappy.rc.RotationScript>();
    float speed=spin!=null?spin.rotationSpeed:rcSpin!=null?rcSpin.rotationSpeed:60f;
    float period=360f/Mathf.Max(1,Mathf.Abs(speed));
    float best=0;
    for(int k=0;k<72;k++)best=Mathf.Max(best,BotMotionPredictor.Clearance(h,pos,k*period/72f));
    if(best<.7f)blocked.Add(new {route=(string)r["name"],x=pos.x,z=pos.z,maxClearance=best});
   }
  }
  return new {details,alwaysBlocked=blocked};
 }
}
