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
public static class BotDelayedCheckpointRespawnChecks
{
 const BindingFlags F=BindingFlags.Instance|BindingFlags.NonPublic;
 static RaceBotBrain bot;static float start,next;static int jumps,walk,wait;static bool wasJump;
 static List<string> errors;static List<object> landings;
 static List<object> trace;
 static float progressZ,lastProgress;
 static float protectionBefore;static int deathsAtRespawn;
 static object Get(string n)=>typeof(RaceBotBrain).GetField(n,F).GetValue(bot);
 static void Set(string n,object v)=>typeof(RaceBotBrain).GetField(n,F).SetValue(bot,v);
 public static object Begin()
 {return BeginCharacter(true);}
 public static object BeginOther()
 {return BeginCharacter(false);}
 static object BeginCharacter(bool bruno)
 {
  var bots=Object.FindObjectsByType<RaceBotBrain>(FindObjectsInactive.Include,FindObjectsSortMode.None);
  if(!Application.isPlaying||bots.Length==0)throw new Exception("Local race host required");
  var countdown=Object.FindFirstObjectByType<RaceCountdown>();
  if(countdown!=null&&countdown.CountdownValue.Value!=0)return "Wait for the normal countdown GO before starting the ring trial";
  bot=bots.Where(b=>bruno||!b.name.Contains("Bruno")).OrderByDescending(b=>bruno?b.name.Contains("Bruno"):b.name.Contains("Bolt")).ThenByDescending(b=>b.name.Contains("Blaze")).First();
  foreach(var b in bots)b.gameObject.SetActive(false);bot.gameObject.SetActive(true);bot.enabled=true;
  var graph=BotNavGraph.Current;var first=graph.Nodes.Where(n=>n.Wp.GetComponentInParent<BotRoute>().name=="BotRoute_A"&&n.Wp.IsJump).OrderBy(n=>Mathf.Abs(n.Pos.z-3.3f)).First();
  var player=bot.GetComponent<Player>();var input=bot.GetComponent<AIPlayerInputManager>();input.StopImmediately();input.jumpQueued=false;
  var p=RaceManager.Instance.Checkpoints[2].transform.position;
  bot.GetComponent<NetworkRespawner>().SetRespawnPoint(p);
  typeof(RaceBotBrain).GetMethod("ClearPickupTrip",F).Invoke(bot,null);
  Set("m_graph",graph);Set("m_pathIdx",0);Set("m_approach",null);Set("m_nextCpIdx",3);Set("m_checkpoints",RaceManager.Instance.Checkpoints);
  Set("m_replanRequested",false);Set("m_needsEntryAction",false);Set("m_nextRoutineReplan",float.MaxValue);Set("m_lastFramePos",p);Set("m_lastStuckPos",p);
  Set("m_offRouteSince",-1f);Set("m_stallSince",-1f);Set("m_deadUntil",0f);Set("m_backUpUntil",0f);Set("m_raceStartTime",Time.time);
  typeof(RaceBotBrain).GetMethod("ResetStuck",F).Invoke(bot,null);
  Set("m_nextStuckCheck",Time.time+1.5f);
  Set("m_currentSpeed",0f);Set("m_alignStart",-1f);Set("m_waiting",false);Set("m_jumped",false);Set("m_launched",false);
  Set("m_logJumpActive",false);Set("m_logWaiting",false);Set("m_nextLogCheck",0f);Set("m_bounceFlight",null);
  Set("m_deaths",0);Set("m_forcedRespawns",0);Set("m_jumps",0);
  var path=(List<BotNavGraph.Edge>)Get("m_path");path.Clear();
  for(var node=first;node.Pos.z<43;){var edge=node.Out.First(e=>!e.CrossLane);path.Add(edge);node=edge.To;}
  Set("m_jumped",true);Set("m_logJumpActive",true);Set("m_currentSpeed",1f);input.SetMovementImmediately(Vector3.forward);input.jumpQueued=true;
  protectionBefore=(float)typeof(NetworkRespawner).GetField("m_respawnProtectionUntil",F).GetValue(bot.GetComponent<NetworkRespawner>());deathsAtRespawn=-1;
  player.SetRespawn(first.Pos+Vector3.up*1.05f,Quaternion.identity);player.Respawn();player.Die();

  if(!RaceManager.Instance.RaceStarted.Value)RaceManager.Instance.StartRace();
  start=Time.realtimeSinceStartup;next=0;jumps=walk=wait=0;wasJump=false;errors=new List<string>();landings=new List<object>();
  trace=new List<object>();
  progressZ=p.z;lastProgress=start;
  Application.logMessageReceived+=Log;EditorApplication.update+=Tick;EditorApplication.playModeStateChanged+=State;EditorApplication.isPaused=false;
  Save("running");return new {bot.name,position=p.ToString(),seconds=60};
 }
 static void Log(string m,string s,LogType t){if(t==LogType.Error||t==LogType.Exception)errors.Add(m);}
 static void State(PlayModeStateChange state){if(state==PlayModeStateChange.ExitingPlayMode)End("interrupted",false);}
 static void Tick()
 {
  if(EditorApplication.isPaused||Time.realtimeSinceStartup<next)return;next=Time.realtimeSinceStartup+.05f;
  var player=bot.GetComponent<Player>();bool jumping=(bool)Get("m_jumped");
  float protection=(float)typeof(NetworkRespawner).GetField("m_respawnProtectionUntil",F).GetValue(bot.GetComponent<NetworkRespawner>());
  if(deathsAtRespawn<0&&protection>protectionBefore+.01f)deathsAtRespawn=(int)Get("m_deaths");
  if(player.position.z>0&&player.position.z<40)
  {
   var input=bot.GetComponent<AIPlayerInputManager>();
   trace.Add(new {t=Time.realtimeSinceStartup-start,pos=player.position.ToString("F3"),player.isGrounded,ground=player.groundHit.collider?.name,
    state=player.states.current.GetType().Name,velocity=player.lateralVelocity.ToString("F3"),vy=player.verticalVelocity.y,
    input=input.desiredMoveDirection.ToString("F3"),speed=Get("m_currentSpeed"),waiting=Get("m_waiting"),route=bot.RouteStatus,
    pivot=player.platform?.transform.position.ToString("F3"),up=player.transform.up.ToString("F3"),groundPivot=player.groundHit.collider?.transform.position.ToString("F3")});
  }
  if(jumping&&!wasJump)jumps++;
  if(!jumping&&wasJump&&player.isGrounded)landings.Add(new {position=player.position.ToString(),ground=player.groundHit.collider?.name,target=bot.RouteStatus});
  wasJump=jumping;
  if(player.position.z>progressZ+.3f){progressZ=player.position.z;lastProgress=Time.realtimeSinceStartup;}
  var decision=(BotRotatingLogPlanner.Decision)Get("m_logDecision");if(decision==BotRotatingLogPlanner.Decision.Walk)walk++;if(decision==BotRotatingLogPlanner.Decision.Wait)wait++;
  if(errors.Count>0)End("runtime error");else if(deathsAtRespawn>=0&&(int)Get("m_deaths")>deathsAtRespawn)End("fell after respawn");
  else if(deathsAtRespawn>=0&&!(bool)Get("m_waiting")&&Time.realtimeSinceStartup-lastProgress>5)End("stalled for inspection");
  else if((int)Get("m_forcedRespawns")>0)End("required recovery");
  else if(deathsAtRespawn>=0&&player.position.z>8.5f&&player.isGrounded)End("crossed first plank after delayed respawn");
  else if(Time.realtimeSinceStartup-start>=60)End("timeout");else Save("running");
 }
 static void End(string status,bool pause=true)
 {EditorApplication.update-=Tick;EditorApplication.playModeStateChanged-=State;Application.logMessageReceived-=Log;Save(status);System.IO.File.WriteAllText("Temp/delayed-checkpoint-respawn-trace.json",JsonConvert.SerializeObject(trace));if(pause)EditorApplication.isPaused=true;}
 static void Save(string status)=>System.IO.File.WriteAllText("Temp/delayed-checkpoint-respawn-play-check.json",JsonConvert.SerializeObject(new {status,seconds=Time.realtimeSinceStartup-start,bot.name,jumps,walk,wait,landings,errors,
  position=bot.transform.position.ToString(),route=bot.RouteStatus,deaths=Get("m_deaths"),deathsAtRespawn,additionalDeaths=deathsAtRespawn<0?0:(int)Get("m_deaths")-deathsAtRespawn,recoveries=Get("m_forcedRespawns")},Formatting.Indented));
}




