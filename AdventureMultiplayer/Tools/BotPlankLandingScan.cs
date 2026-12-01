using System;
using System.Linq;
using AdventureMultiplayer;
using UnityEngine;
using Object=UnityEngine.Object;
public static class BotPlankLandingScan
{
 public static object Run()
 {
  var boards=Object.FindObjectsByType<Collider>(FindObjectsSortMode.None).Where(c=>c.name=="pendulum_ball").OrderBy(c=>c.transform.position.z).ToArray();
  var route=Object.FindObjectsByType<BotRoute>(FindObjectsSortMode.None).Single(r=>r.name=="BotRoute_A");
  var points=route.Points.Where(w=>w.transform.position.z>3&&w.transform.position.z<39).ToArray();
  var rows=new System.Collections.Generic.List<object>();
  foreach(var c in boards)
  {
   var motion=c.GetComponent<ithappy.OscillateRotation>();var saved=c.transform.rotation;
   if(motion==null)continue;
   try
   {
    foreach(var wp in points.Where(w=>Mathf.Abs(w.transform.position.z-c.transform.position.z)<3.7f))
    {
     int support=0;float low=float.MaxValue,high=float.MinValue;
     for(int i=0;i<=24;i++)
     {
      c.transform.rotation=saved*Quaternion.AngleAxis(motion.rotationAngle*i/24,motion.rotationAxis);Physics.SyncTransforms();
      if(c.Raycast(new Ray(wp.transform.position+Vector3.up*12,Vector3.down),out var hit,24)&&hit.normal.y>=.6f)
      {support++;low=Mathf.Min(low,hit.point.y);high=Mathf.Max(high,hit.point.y);}
     }
     rows.Add(new {wp.name,position=wp.transform.position.ToString(),board=c.transform.position.ToString(),supportPoses=support,low,high});
    }
   }
   finally{c.transform.rotation=saved;Physics.SyncTransforms();}
  }
  return rows;
 }
}
