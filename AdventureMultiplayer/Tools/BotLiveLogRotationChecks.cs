using System;
using System.Linq;
using AdventureMultiplayer;
using UnityEngine;
using Object=UnityEngine.Object;
public static class BotLiveLogRotationChecks
{
 public static object Run()
 {
  var logs=Object.FindObjectsByType<Collider>(FindObjectsSortMode.None).Where(c=>BotRotatingLogPlanner.Handles(c)&&BotWorld.FindObstacleKnockback(c)?.Type==ObstacleType.RotatingLog).OrderBy(c=>c.transform.position.x).ToArray();
  if(logs.Length!=2)throw new Exception("Expected two baked rotating logs");
  var saved=logs.Select(c=>c.transform.rotation).ToArray();var rows=new System.Collections.Generic.List<object>();var counts=new int[3];
  var watch=System.Diagnostics.Stopwatch.StartNew();
  try
  {
   for(int l=0;l<2;l++)
   for(int angle=0;angle<360;angle+=30)
   {
    logs[l].transform.rotation=Quaternion.Euler(0,angle,0);Physics.SyncTransforms();
    foreach(float offset in new[]{-2.5f,-1.5f,-.5f})
    {
     var root=new Vector3(l==0?-1.3f:2.45f,6.4f,logs[l].transform.position.z+offset);
     var decision=BotRotatingLogPlanner.Evaluate(root,Vector3.forward,5,18.75f,38,72,logs,out var landing);
     counts[(int)decision]++;rows.Add(new {log=l,angle,offset,decision=decision.ToString(),landing=landing.ToString()});
    }
    logs[l].transform.rotation=saved[l];
   }
   watch.Stop();
   System.IO.File.WriteAllText("Temp/live-log-rotations.json",Newtonsoft.Json.JsonConvert.SerializeObject(new {counts,millisecondsPerCheck=watch.Elapsed.TotalMilliseconds/rows.Count,rows},Newtonsoft.Json.Formatting.Indented));
   return new {samples=rows.Count,walk=counts[0],jump=counts[1],wait=counts[2],millisecondsPerCheck=watch.Elapsed.TotalMilliseconds/rows.Count};
  }
  finally{for(int l=0;l<logs.Length;l++)logs[l].transform.rotation=saved[l];Physics.SyncTransforms();}
 }
}
