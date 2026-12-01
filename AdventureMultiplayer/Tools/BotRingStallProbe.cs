using System.Linq;
using System.Reflection;
using AdventureMultiplayer;
using PLAYERTWO.PlatformerProject;
using UnityEngine;
using UnityEditor;
using Object=UnityEngine.Object;
public static class BotRingStallProbe
{
 public static object Run()
 {
  EditorApplication.isPaused=true;
  const BindingFlags f=BindingFlags.Instance|BindingFlags.NonPublic;
  var bot=Object.FindObjectsByType<RaceBotBrain>(FindObjectsSortMode.None).First(b=>b.name.Contains("Bruno"));var p=bot.GetComponent<Player>();
  var path=(System.Collections.Generic.List<BotNavGraph.Edge>)typeof(RaceBotBrain).GetField("m_path",f).GetValue(bot);int idx=(int)typeof(RaceBotBrain).GetField("m_pathIdx",f).GetValue(bot);
  var edge=path[idx];var ring=edge.Hazards.First(BotRotatingLogPlanner.Handles);var saved=ring.transform.rotation;var stats=p.stats.current;
  float speed=(float)typeof(RaceBotBrain).GetField("m_airSpeed",f).GetValue(bot);var heading=BotNavGraph.Flat(edge.To.Pos-bot.transform.position).normalized;
  var rows=new System.Collections.Generic.List<object>();
  foreach(var direction in new[]{heading,Vector3.forward})
  foreach(float offset in new[]{0f,-.5f,-1f,.5f})
  {
   var root=p.position+Vector3.forward*offset;var counts=new int[3];
   for(int angle=0;angle<360;angle+=15){ring.transform.rotation=Quaternion.Euler(0,angle,0);Physics.SyncTransforms();var d=BotRotatingLogPlanner.Evaluate(root,direction,speed,stats.maxJumpHeight,stats.gravity,stats.fallGravity,edge.Hazards,out _,0,stats.airAcceleration);counts[(int)d]++;}
   rows.Add(new{direction=direction.ToString("F3"),offset,walk=counts[0],jump=counts[1],wait=counts[2]});
  }
  ring.transform.rotation=saved;Physics.SyncTransforms();
  var feet=p.groundHit.point;var support=ring.GetComponent<BotHazardShape>().RaisedSupport;
  bool lip=support.Raycast(new Ray(feet+Vector3.up*.1f,heading),out var lipHit,speed*1.2f+.3f);
  return new{position=p.position.ToString("F4"),bot.RouteStatus,speed,stats.maxJumpHeight,feet=feet.ToString("F4"),lip,lipHit.distance,rows};
 }
}
