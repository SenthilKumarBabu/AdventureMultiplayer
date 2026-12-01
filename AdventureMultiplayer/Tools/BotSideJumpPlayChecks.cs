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
public static class BotSideJumpPlayChecks
{
 const BindingFlags F=BindingFlags.Instance|BindingFlags.NonPublic;
 static void Set(RaceBotBrain b,string n,object v)=>typeof(RaceBotBrain).GetField(n,F).SetValue(b,v);
 sealed class Trial {public RaceBotBrain brain;public string lane;public Vector3 landing;public bool airborne,passed;public float maxY;}
 static List<Trial> trials;static float start;static List<string> errors;
 public static object Begin()
 {
  if(!Application.isPlaying||!Unity.Netcode.NetworkManager.Singleton.IsServer)throw new Exception("Local host required");
  errors=new List<string>();trials=new List<Trial>();
  var bots=Object.FindObjectsByType<RaceBotBrain>(FindObjectsInactive.Include,FindObjectsSortMode.None).OrderBy(b=>b.name).ToArray();
  foreach(var b in bots)b.gameObject.SetActive(false);
  var graph=BotNavGraph.Current;
  for(int i=0;i<2;i++)
  {
   string lane=i==0?"BotRoute_A":"BotRoute_C";
   var jump=graph.Nodes.Single(n=>n.Wp.name=="SideLog_Takeoff"&&n.Wp.GetComponentInParent<BotRoute>().name==lane);
   var edge=jump.Out.Single(e=>!e.CrossLane&&e.IsJump);
   var incoming=jump.In.Single(e=>!e.CrossLane);
   var b=bots[i];b.gameObject.SetActive(true);b.enabled=true;
   var player=b.GetComponent<Player>();var input=b.GetComponent<AIPlayerInputManager>();input.StopImmediately();input.jumpQueued=false;
   player.SetRespawn(incoming.From.Pos+Vector3.up*.75f,Quaternion.identity);player.Respawn();
   Set(b,"m_lastFramePos",b.transform.position);Set(b,"m_lastStuckPos",b.transform.position);
   Set(b,"m_jumps",0);Set(b,"m_offRouteSince",-1f);Set(b,"m_wasIncapacitated",false);
   Set(b,"m_graph",graph);Set(b,"m_nextCpIdx",2);Set(b,"m_approach",null);Set(b,"m_deadUntil",0f);Set(b,"m_backUpUntil",0f);
   Set(b,"m_raceStartTime",Time.time);Set(b,"m_currentSpeed",0f);Set(b,"m_alignStart",-1f);Set(b,"m_stallSince",-1f);
   Set(b,"m_waiting",false);Set(b,"m_jumped",false);Set(b,"m_launched",false);Set(b,"m_bounceFlight",null);
   Set(b,"m_replanRequested",false);Set(b,"m_needsEntryAction",false);Set(b,"m_nextRoutineReplan",float.MaxValue);Set(b,"m_pathIdx",0);
   var path=(List<BotNavGraph.Edge>)typeof(RaceBotBrain).GetField("m_path",F).GetValue(b);path.Clear();path.Add(incoming);path.Add(edge);
   var next=edge.To.Out.First(e=>!e.CrossLane);path.Add(next);
   trials.Add(new Trial{brain=b,lane=lane,landing=edge.To.Pos,maxY=player.position.y});
  }
  if(!RaceManager.Instance.RaceStarted.Value)RaceManager.Instance.StartRace();
  start=Time.realtimeSinceStartup;Application.logMessageReceived+=Log;EditorApplication.update+=Tick;EditorApplication.isPaused=false;
  return trials.Select(t=>new {t.lane,t.brain.name,landing=t.landing.ToString()}).ToArray();
 }
 static void Log(string m,string stack,LogType type){if(type==LogType.Error||type==LogType.Exception)errors.Add(m);}
 static void Tick()
 {
  if(!Application.isPlaying){End("interrupted",false);return;}
  if(EditorApplication.isPaused)return;
  foreach(var t in trials.Where(t=>!t.passed))
  {
   var p=t.brain.GetComponent<Player>();t.maxY=Mathf.Max(t.maxY,p.position.y);
   if(!p.isGrounded&&p.verticalVelocity.y>1&&(int)typeof(RaceBotBrain).GetField("m_jumps",F).GetValue(t.brain)>0)t.airborne=true;
   if(t.airborne&&p.isGrounded&&p.position.z>=t.landing.z-.3f&&Mathf.Abs(p.position.y-t.landing.y)<2f)
   {t.passed=true;t.brain.gameObject.SetActive(false);}
  }
  if(errors.Count>0)End("runtime error");
  else if(trials.All(t=>t.passed))End("passed");
  else if(Time.realtimeSinceStartup-start>=15)End("timeout");
 }
 static void End(string status,bool pause=true)
 {
  EditorApplication.update-=Tick;Application.logMessageReceived-=Log;
  System.IO.File.WriteAllText("Temp/side-jump-play-check.json",JsonConvert.SerializeObject(new {status,seconds=Time.realtimeSinceStartup-start,errors,trials=trials.Select(t=>new {t.lane,t.brain.name,t.airborne,t.passed,t.maxY,position=t.brain.transform.position.ToString()})},Formatting.Indented));
  if(pause)EditorApplication.isPaused=true;
 }
}
