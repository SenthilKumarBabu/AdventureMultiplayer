using System;
using System.Linq;
using System.Reflection;
using System.Collections.Generic;
using AdventureMultiplayer;
using PLAYERTWO.PlatformerProject;
using Newtonsoft.Json;
using UnityEngine;
using UnityEditor;
using Object=UnityEngine.Object;
public static class BotConditionalLogPlayChecks
{
 const BindingFlags F=BindingFlags.Instance|BindingFlags.NonPublic;
 static void Set(RaceBotBrain b,string key,object value)=>typeof(RaceBotBrain).GetField(key,F).SetValue(b,value);
 static object Get(RaceBotBrain b,string key)=>typeof(RaceBotBrain).GetField(key,F).GetValue(b);
 sealed class Trial {public RaceBotBrain brain;public string lane;public bool passed;public int walk,wait,jump;public bool wasJump;public float furthest;}
 static List<Trial> trials;static List<string> errors;static float start,next;
 public static object Begin()
 {
  if(!Application.isPlaying||!Unity.Netcode.NetworkManager.Singleton.IsServer)throw new Exception("Local host required");
  var bots=Object.FindObjectsByType<RaceBotBrain>(FindObjectsInactive.Include,FindObjectsSortMode.None).OrderBy(b=>b.name).ToArray();
  var graph=BotNavGraph.Current;trials=new List<Trial>();errors=new List<string>();
  var land=Object.FindObjectsByType<Collider>(FindObjectsSortMode.None).Single(c=>c.name=="land_002"&&c.bounds.min.z< -56&&c.bounds.max.z> -36&&c.bounds.max.y>5);
  for(int i=0;i<bots.Length;i++)
  {
   var b=bots[i];b.gameObject.SetActive(true);b.enabled=true;
   string lane="BotRoute_"+(char)('A'+i);
   var first=graph.Nodes.Where(n=>n.Wp.GetComponentInParent<BotRoute>().name==lane).OrderBy(n=>Mathf.Abs(n.Pos.z+53.2f)).First();
   if(!land.Raycast(new Ray(first.Pos+Vector3.up*3,Vector3.down),out var floor,6))throw new Exception("No floor");
   var p=floor.point+Vector3.up*1.05f;var player=b.GetComponent<Player>();b.GetComponent<AIPlayerInputManager>().StopImmediately();
   player.SetRespawn(p,Quaternion.identity);player.Respawn();
   typeof(RaceBotBrain).GetMethod("ClearPickupTrip",F).Invoke(b,null);
   Set(b,"m_graph",graph);Set(b,"m_nextCpIdx",2);Set(b,"m_checkpoints",RaceManager.Instance.Checkpoints);
   Set(b,"m_approach",null);Set(b,"m_deadUntil",0f);Set(b,"m_backUpUntil",0f);Set(b,"m_raceStartTime",Time.time);
   Set(b,"m_lastFramePos",p);Set(b,"m_lastStuckPos",p);Set(b,"m_offRouteSince",-1f);Set(b,"m_stallSince",-1f);
   Set(b,"m_currentSpeed",0f);Set(b,"m_alignStart",-1f);Set(b,"m_jumped",false);Set(b,"m_launched",false);
   Set(b,"m_bounceFlight",null);Set(b,"m_logJumpActive",false);Set(b,"m_logWaiting",false);Set(b,"m_nextLogCheck",0f);Set(b,"m_waiting",false);
   Set(b,"m_replanRequested",false);Set(b,"m_needsEntryAction",false);Set(b,"m_nextRoutineReplan",float.MaxValue);Set(b,"m_pathIdx",0);
   Set(b,"m_deaths",0);Set(b,"m_forcedRespawns",0);Set(b,"m_jumps",0);
   var path=(List<BotNavGraph.Edge>)Get(b,"m_path");path.Clear();
   for(var node=first;node.Pos.z< -36;)
   {var edge=node.Out.First(e=>!e.CrossLane);path.Add(edge);node=edge.To;}
   trials.Add(new Trial{brain=b,lane=lane,furthest=p.z});
  }
  if(!RaceManager.Instance.RaceStarted.Value)RaceManager.Instance.StartRace();
  start=Time.realtimeSinceStartup;next=0;
  Application.logMessageReceived+=Log;EditorApplication.update+=Tick;EditorApplication.playModeStateChanged+=State;
  EditorApplication.isPaused=false;Save("running");return "Testing three post-mushroom lanes, maximum 60 seconds";
 }
 static void Log(string m,string stack,LogType type){if(type==LogType.Error||type==LogType.Exception||type==LogType.Assert)errors.Add(m);}
 static void State(PlayModeStateChange state){if(state==PlayModeStateChange.ExitingPlayMode)End("interrupted",false);}
 static void Tick()
 {
  if(EditorApplication.isPaused||Time.realtimeSinceStartup<next)return;next=Time.realtimeSinceStartup+.1f;
  foreach(var t in trials.Where(t=>!t.passed))
  {
   t.furthest=Mathf.Max(t.furthest,t.brain.transform.position.z);
   var d=(BotRotatingLogPlanner.Decision)Get(t.brain,"m_logDecision");
   if(d==BotRotatingLogPlanner.Decision.Walk)t.walk++;else if(d==BotRotatingLogPlanner.Decision.Wait)t.wait++;
   bool jumping=(bool)Get(t.brain,"m_logJumpActive");if(jumping&&!t.wasJump)t.jump++;t.wasJump=jumping;
   if(t.brain.transform.position.z> -36.5f&&t.brain.GetComponent<Player>().isGrounded)
   {t.passed=true;t.brain.gameObject.SetActive(false);}
  }
  if(errors.Count>0)End("runtime error");else if(trials.All(t=>t.passed))End("completed");
  else if(Time.realtimeSinceStartup-start>=60)End("timeout");else Save("running");
 }
 static void End(string status,bool pause=true)
 {
  Application.logMessageReceived-=Log;EditorApplication.update-=Tick;EditorApplication.playModeStateChanged-=State;Save(status);
  if(pause)EditorApplication.isPaused=true;
 }
 static void Save(string status)=>System.IO.File.WriteAllText("Temp/conditional-log-play-check.json",JsonConvert.SerializeObject(new {status,seconds=Time.realtimeSinceStartup-start,errors,
  trials=trials.Select(t=>new {t.lane,t.brain.name,t.passed,t.walk,t.wait,t.jump,t.furthest,position=t.brain.transform.position.ToString(),route=t.brain.RouteStatus,deaths=Get(t.brain,"m_deaths"),recoveries=Get(t.brain,"m_forcedRespawns")})},Formatting.Indented));
}
