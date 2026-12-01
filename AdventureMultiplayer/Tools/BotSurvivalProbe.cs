using System;
using System.IO;
using System.Linq;
using AdventureMultiplayer;
using PLAYERTWO.PlatformerProject;
using UnityEditor;
using UnityEngine;
using Newtonsoft.Json;
public static class BotSurvivalProbe
{
 [MenuItem("Tools/RC/Survival/Inspect Geometry")]
 public static void Inspect()
 {
  var g=BotNavGraph.Current;
  var nodes=g.Nodes.Where(n=>n.Pos.z< -175&&n.Pos.z> -190).Select(n=>new{n.Lane,n.LaneIdx,pos=n.Pos.ToString("F3"),action=n.Wp.action.ToString(),n.Wp.radius,footing=n.Wp.FootingSurface!=null?n.Wp.FootingSurface.name:null,edges=n.Out.Where(e=>!e.CrossLane).Select(e=>new{to=e.To.Pos.ToString("F3"),move=e.Move.ToString(),hazards=e.Hazards.Select(h=>h.name)})});
  var area=new Bounds(new Vector3(0,1,-182),new Vector3(22,12,22));
  var cols=UnityEngine.Object.FindObjectsByType<Collider>(FindObjectsSortMode.None).Where(c=>c.bounds.Intersects(area)).Select(c=>new{c.name,c.isTrigger,type=c.GetType().Name,center=c.bounds.center.ToString("F3"),size=c.bounds.size.ToString("F3"),hazard=BotWorld.IsHazard(c),kill=BotWorld.IsKillZone(c)});
  File.WriteAllText("Temp/survival-geometry.json",JsonConvert.SerializeObject(new{nodes,cols},Formatting.Indented));
 }
 static float next;
 public static void Trace()
 {
  if(Time.time<next)return;next=Time.time+.025f;
  foreach(var b in UnityEngine.Object.FindObjectsByType<RaceBotBrain>(FindObjectsSortMode.None))
  {
   var p=b.GetComponent<Player>();var input=b.GetComponent<AIPlayerInputManager>();var pos=b.transform.position;
   if(pos.z< -188||pos.z> -176)continue;
   var s=b.GetDebugSnapshot();
   File.AppendAllText("Temp/survival-early-trace.jsonl",JsonConvert.SerializeObject(new{t=Time.time,b.name,s.route,s.action,pos=pos.ToString("F3"),vel=p.velocity.ToString("F3"),p.isGrounded,ground=p.groundHit.collider?.name,move=input.desiredMoveDirection.ToString("F3"),input.jumpQueued,state=p.states.current.GetType().Name,contacts=p.controller.contacts.Select(c=>c.ToString())})+"\n");
  }
 }
}

