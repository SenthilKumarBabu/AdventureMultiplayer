using System;
using System.Linq;
using System.Reflection;
using System.Collections.Generic;
using AdventureMultiplayer;
using PLAYERTWO.PlatformerProject;
using UnityEngine;
using UnityEditor;
using Newtonsoft.Json;
using Object=UnityEngine.Object;
public static class BotCheckpointRejoinPlayChecks
{
 const BindingFlags F=BindingFlags.Instance|BindingFlags.NonPublic;
 static RaceBotBrain bot;static Vector3 oldTarget,pushed;static int frames;
 static void Set(string key,object value)=>typeof(RaceBotBrain).GetField(key,F).SetValue(bot,value);
 static object Get(string key)=>typeof(RaceBotBrain).GetField(key,F).GetValue(bot);
 public static object Begin()
 {
  if(!Application.isPlaying)throw new Exception("Local Play host required");
  var bots=Object.FindObjectsByType<RaceBotBrain>(FindObjectsInactive.Include,FindObjectsSortMode.None);
  foreach(var b in bots){b.gameObject.SetActive(false);}
  bot=bots[0];bot.gameObject.SetActive(true);bot.enabled=false;
  var graph=BotNavGraph.Current;
  var node=graph.Nodes.Where(n=>n.Wp.GetComponentInParent<BotRoute>().name=="BotRoute_B").OrderBy(n=>Mathf.Abs(n.Pos.z+49.2f)).First();
  var edge=node.Out.First(e=>!e.CrossLane);oldTarget=edge.To.Pos;
  pushed=new Vector3(.95f,7f,-43.2f);
  if(!BotWorld.TryGetGround(pushed,3f,out var g)||BotWorld.IsHazard(g.collider))throw new Exception("Unsafe test floor");
  pushed=g.point+Vector3.up*1.05f;
  var player=bot.GetComponent<Player>();player.SetRespawn(pushed,Quaternion.identity);player.Respawn();
  var path=(List<BotNavGraph.Edge>)Get("m_path");path.Clear();path.Add(edge);
  Set("m_graph",graph);Set("m_pathIdx",0);Set("m_nextCpIdx",2);Set("m_checkpoints",RaceManager.Instance.Checkpoints);
  Set("m_approach",null);Set("m_replanRequested",true);Set("m_resetRouteProgress",false);Set("m_allowBackwardRejoin",false);
  Set("m_rejoinClosest",false);Set("m_waiting",false);Set("m_nextRoutineReplan",float.MaxValue);
  typeof(RaceBotBrain).GetMethod("ClearPickupTrip",F).Invoke(bot,null);
  if(!RaceManager.Instance.RaceStarted.Value)RaceManager.Instance.StartRace();
  frames=0;EditorApplication.update+=Tick;EditorApplication.isPaused=false;
  return new {bot.name,oldTarget=oldTarget.ToString(),pushed=pushed.ToString()};
 }
 static void Tick()
 {
  if(!Application.isPlaying){EditorApplication.update-=Tick;return;}
  if(EditorApplication.isPaused||++frames<15)return;
  var player=bot.GetComponent<Player>();
  if(!player.isGrounded&&frames<90)return;
  EditorApplication.update-=Tick;
  typeof(RaceBotBrain).GetMethod("Plan",F).Invoke(bot,null);
  var path=(List<BotNavGraph.Edge>)Get("m_path");var approach=(BotNavGraph.Node)Get("m_approach");
  var target=approach??(path.Count>0?path[0].From:null);
  var cp=RaceManager.Instance.Checkpoints[2].transform.position;
  bool forward=target!=null&&BotNavGraph.Flat(cp-target.Pos).magnitude<BotNavGraph.Flat(cp-player.position).magnitude-.1f;
  var report=new {passed=forward,player.isGrounded,bot.name,oldTarget=oldTarget.ToString(),position=player.position.ToString(),
   newTarget=target?.Pos.ToString(),checkpoint=(int)Get("m_nextCpIdx"),safe=target!=null&&BotPickupPlanner.CanWalk(player.position,target.Pos)};
  System.IO.File.WriteAllText("Temp/checkpoint-rejoin-play-check.json",JsonConvert.SerializeObject(report,Formatting.Indented));
  EditorApplication.isPaused=true;
 }
}
