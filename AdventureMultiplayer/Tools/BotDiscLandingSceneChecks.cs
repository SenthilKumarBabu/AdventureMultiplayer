using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using AdventureMultiplayer;
using UnityEngine;
public static class BotDiscLandingSceneChecks
{
 public static object Run()
 {
  if(Application.isPlaying)throw new Exception("Edit Mode required.");
  Physics.SyncTransforms();
  var graph=(BotNavGraph)typeof(BotNavGraph).GetMethod("Build",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,null);
  var checks=new List<object>();
  foreach(var n in graph.Nodes)
  foreach(var e in n.Out.Where(e=>e.IsJump && !e.CrossLane && e.To.Pos.z> -133 && e.To.Pos.z< -105 && e.To.Wp.action==BotWaypoint.Action.Walk))
  {
   var next=e.To.Out.FirstOrDefault(x=>!x.CrossLane && x.Move==BotNavGraph.Move.Walk);
   if(next==null)throw new Exception("No post-landing traversal at lane "+n.Lane);
   var pos=Vector3.Lerp(e.To.Pos,next.To.Pos,.65f);
   var hit=Physics.RaycastAll(pos+Vector3.up*.6f,Vector3.down,1.6f,Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore)
    .OrderBy(h=>h.distance).FirstOrDefault(h=>h.normal.y>.65f && BotWorld.IsRideablePlatform(h.collider));
   if(hit.collider==null || !BotRouteProgress.PassedJumpLanding(e,next,pos,hit.collider,4.2f))
    throw new Exception($"Disc landing correction failed at lane {n.Lane}, point {e.To.LaneIdx}");
   checks.Add(new {lane=n.Lane,landing=e.To.LaneIdx,platform=hit.collider.name});
  }
  if(checks.Count!=15)throw new Exception("Expected fifteen disc landing cases, got "+checks.Count);
  return new {passed=checks.Count,checks};
 }
}
