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
public static class BotRingStallPlayChecks
{
 const BindingFlags F=BindingFlags.Instance|BindingFlags.NonPublic;
 static RaceBotBrain bot;static float start,next;static int jumps,walk,wait;static bool wasJump;
 static List<string> errors;static List<object> landings;
 static object Get(string n)=>typeof(RaceBotBrain).GetField(n,F).GetValue(bot);
 static void Set(string n,object v)=>typeof(RaceBotBrain).GetField(n,F).SetValue(bot,v);
 public static object Begin()
 {
  var bots=Object.FindObjectsByType<RaceBotBrain>(FindObjectsInactive.Include,FindObjectsSortMode.None);
  if(!Application.isPlaying||bots.Length==0)throw new Exception("Local race host required");
  var countdown=Object.FindFirstObjectByType<RaceCountdown>();
  if(countdown!=null&&countdown.CountdownValue.Value!=0)return "Wait for the normal countdown GO before starting the ring trial";
  bot=bots.OrderByDescending(b=>b.name.Contains("Bruno")).ThenByDescending(b=>b.name.Contains("Blaze")).First();
  foreach(var b in bots)b.gameObject.SetActive(false);bot.gameObject.SetActive(true);bot.enabled=true;
  var graph=BotNavGraph.Current;var first=graph.Nodes.Where(n=>n.Wp.GetComponentInParent<BotRoute>().name=="BotRoute_A").OrderBy(n=>Mathf.Abs(n.Pos.z+16.2f)).First();
  var player=bot.GetComponent<Player>();var input=bot.GetComponent<AIPlayerInputManager>();input.StopImmediately();input.jumpQueued=false;
  var p=new Vector3(.5399f,6.506f,-16.3924f);player.SetRespawn(p,Quaternion.identity);player.Respawn();
  bot.GetComponent<NetworkRespawner>().SetRespawnPoint(p);
  typeof(RaceBotBrain).GetMethod("ClearPickupTrip",F).Invoke(bot,null);
  Set("m_graph",graph);Set("m_pathIdx",0);Set("m_approach",null);Set("m_nextCpIdx",2);Set("m_checkpoints",RaceManager.Instance.Checkpoints);
  Set("m_replanRequested",false);Set("m_needsEntryAction",false);Set("m_nextRoutineReplan",float.MaxValue);Set("m_lastFramePos",p);Set("m_lastStuckPos",p);
  Set("m_offRouteSince",-1f);Set("m_stallSince",-1f);Set("m_deadUntil",0f);Set("m_backUpUntil",0f);Set("m_raceStartTime",Time.time);
  typeof(RaceBotBrain).GetMethod("ResetStuck",F).Invoke(bot,null);
  Set("m_nextStuckCheck",Time.time+1.5f);
  Set("m_currentSpeed",0f);Set("m_alignStart",-1f);Set("m_waiting",false);Set("m_jumped",false);Set("m_launched",false);
  Set("m_logJumpActive",false);Set("m_logWaiting",false);Set("m_nextLogCheck",0f);Set("m_bounceFlight",null);
  Set("m_deaths",0);Set("m_forcedRespawns",0);Set("m_jumps",0);
  var path=(List<BotNavGraph.Edge>)Get("m_path");path.Clear();
  for(var node=first;node.Pos.z< -3;){var edge=node.Out.First(e=>!e.CrossLane);path.Add(edge);node=edge.To;}
  if(!RaceManager.Instance.RaceStarted.Value)RaceManager.Instance.StartRace();
  start=Time.realtimeSinceStartup;next=0;jumps=walk=wait=0;wasJump=false;errors=new List<string>();landings=new List<object>();
  Application.logMessageReceived+=Log;EditorApplication.update+=Tick;EditorApplication.playModeStateChanged+=State;EditorApplication.isPaused=false;
  Save("running");return new {bot.name,position=p.ToString(),seconds=45};
 }
 static void Log(string m,string s,LogType t){if(t==LogType.Error||t==LogType.Exception)errors.Add(m);}
 static void State(PlayModeStateChange state){if(state==PlayModeStateChange.ExitingPlayMode)End("interrupted",false);}
 static void Tick()
 {
  if(EditorApplication.isPaused||Time.realtimeSinceStartup<next)return;next=Time.realtimeSinceStartup+.05f;
  var player=bot.GetComponent<Player>();bool jumping=(bool)Get("m_logJumpActive");
  if(jumping&&!wasJump)jumps++;
  if(!jumping&&wasJump&&player.isGrounded)landings.Add(new {position=player.position.ToString(),ground=player.groundHit.collider?.name,target=((Vector3)Get("m_logLanding")).ToString()});
  wasJump=jumping;
  var decision=(BotRotatingLogPlanner.Decision)Get("m_logDecision");if(decision==BotRotatingLogPlanner.Decision.Walk)walk++;if(decision==BotRotatingLogPlanner.Decision.Wait)wait++;
  if(errors.Count>0)End("runtime error");else if((int)Get("m_deaths")>0)End("fell");
  else if((int)Get("m_forcedRespawns")>0)End("required recovery");
  else if(player.position.z> -4.8f&&player.isGrounded)End("crossed");
  else if(Time.realtimeSinceStartup-start>=45)End("timeout");else Save("running");
 }
 static void End(string status,bool pause=true)
 {EditorApplication.update-=Tick;EditorApplication.playModeStateChanged-=State;Application.logMessageReceived-=Log;Save(status);if(pause)EditorApplication.isPaused=true;}
 static void Save(string status)=>System.IO.File.WriteAllText("Temp/ring-stall-play-check.json",JsonConvert.SerializeObject(new {status,seconds=Time.realtimeSinceStartup-start,bot.name,jumps,walk,wait,landings,errors,
  position=bot.transform.position.ToString(),route=bot.RouteStatus,deaths=Get("m_deaths"),recoveries=Get("m_forcedRespawns")},Formatting.Indented));
}

