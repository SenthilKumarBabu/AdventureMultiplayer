using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using AdventureMultiplayer;
using PLAYERTWO.PlatformerProject;
using UnityEditor;
using UnityEngine;
using Object=UnityEngine.Object;
public static class BotCrowdPlayChecks
{
 const BindingFlags F=BindingFlags.Instance|BindingFlags.NonPublic;
 static RaceBotBrain a,b;static Player pa,pb;static GameObject floor,waypoint;
 static BotNavGraph.Edge edgeA,edgeB;static int phase;static float start,next;static Vector3 origin;
 static readonly List<object> results=new List<object>();static readonly HashSet<string> actions=new HashSet<string>();
 static void Set(RaceBotBrain brain,string key,object val)=>typeof(RaceBotBrain).GetField(key,F).SetValue(brain,val);
 static object Get(RaceBotBrain brain,string key)=>typeof(RaceBotBrain).GetField(key,F).GetValue(brain);
 static void Call(RaceBotBrain brain,string method,params object[] args)=>typeof(RaceBotBrain).GetMethod(method,F).Invoke(brain,args);
 [MenuItem("Tools/RC/Diagnostics Checks/Crowd Play")]
 public static void Begin()
 {
  if(!Application.isPlaying)throw new Exception("Host Play Mode required");
  var bots=Object.FindObjectsByType<RaceBotBrain>(FindObjectsSortMode.None).OrderBy(x=>x.BotId).ToArray();
  if(bots.Length<2)throw new Exception("Need two bots");
  foreach(var bot in bots){bot.enabled=false;bot.GetComponent<AIPlayerInputManager>().StopImmediately();}
  a=bots[0];b=bots[1];pa=a.GetComponent<Player>();pb=b.GetComponent<Player>();origin=new Vector3(10000,10,10000);
  floor=new GameObject("Temporary crowd play floor");floor.transform.position=origin-Vector3.up*.1f;floor.AddComponent<BoxCollider>().size=new Vector3(30,.2f,60);
  waypoint=new GameObject("Temporary crowd play waypoint");var wp=waypoint.AddComponent<BotWaypoint>();wp.action=BotWaypoint.Action.Walk;wp.laneWidth=0;
  results.Clear();phase=0;StartPhase();EditorApplication.update+=Tick;EditorApplication.playModeStateChanged+=State;EditorApplication.isPaused=false;
 }
 static void StartPhase()
 {
  actions.Clear();floor.GetComponent<BoxCollider>().size=new Vector3(phase==2?2:30,.2f,60);
  Vector3 p=origin+Vector3.up*(pa.height*.5f+.05f);Vector3 q=p+Vector3.forward*(phase==2?2.3f:1.4f);
  if(phase==1)q=p+Vector3.forward*4;
  pa.SetRespawn(p,Quaternion.identity);pa.Respawn();pb.SetRespawn(q,phase==1?Quaternion.Euler(0,180,0):Quaternion.identity);pb.Respawn();
  foreach(var brain in new[]{a,b})
  {
   Call(brain,"ReadStats");Call(brain,"ClearPickupTrip");Set(brain,"m_crowdFlight",false);Set(brain,"m_crowdUntil",0f);Set(brain,"m_crowdNextHop",0f);Set(brain,"m_jumped",false);
   Set(brain,"m_currentSpeed",0f);Set(brain,"m_alignStart",-1f);Set(brain,"m_hesitateUntil",0f);Set(brain,"m_deaths",0);Set(brain,"m_jumps",0);
   brain.GetComponent<AIPlayerInputManager>().StopImmediately();brain.GetComponent<AIPlayerInputManager>().directionJitter=0;brain.GetComponent<AIPlayerInputManager>().turnSpeed=9999;
  }
  edgeA=Edge(p,p+Vector3.forward*25);edgeB=Edge(q,q+Vector3.back*25);Assign(a,edgeA);Assign(b,edgeB);
  Physics.SyncTransforms();start=Time.realtimeSinceStartup;next=0;
 }
 static BotNavGraph.Edge Edge(Vector3 from,Vector3 to)=>new BotNavGraph.Edge{From=new BotNavGraph.Node{Pos=from,Wp=waypoint.GetComponent<BotWaypoint>()},To=new BotNavGraph.Node{Pos=to,Wp=waypoint.GetComponent<BotWaypoint>()},Move=BotNavGraph.Move.Walk,Hazards=Array.Empty<Collider>()};
 static void Assign(RaceBotBrain brain,BotNavGraph.Edge edge){var path=(List<BotNavGraph.Edge>)Get(brain,"m_path");path.Clear();path.Add(edge);Set(brain,"m_pathIdx",0);}
 static void Move(RaceBotBrain brain,Player player,BotNavGraph.Edge edge)
 {
  if(!(bool)typeof(RaceBotBrain).GetMethod("SteerCrowdFlight",F).Invoke(brain,new object[]{player.isGrounded}))Call(brain,"FollowEdge",edge,brain.transform.position);
  var action=(string)Get(brain,"m_crowdAction");if(!string.IsNullOrEmpty(action))actions.Add(action);
 }
 static void Tick()
 {
  if(!Application.isPlaying||EditorApplication.isPaused)return;
  Move(a,pa,edgeA);
  if(phase==1)Move(b,pb,edgeB);else{b.GetComponent<AIPlayerInputManager>().StopImmediately();pb.lateralVelocity=Vector3.zero;}
  float seconds=Time.realtimeSinceStartup-start;
  bool passed=phase==1?a.transform.position.z>b.transform.position.z+1:a.transform.position.z>origin.z+5;
  if((passed&&pa.isGrounded)||seconds>10)
  {
   results.Add(new{phase,passed,seconds,actions=actions.ToArray(),a=a.name,b=b.name,positionA=a.transform.position.ToString(),positionB=b.transform.position.ToString(),jumps=Get(a,"m_jumps"),deaths=Get(a,"m_deaths"),stats=new {pa.stats.current.topSpeed,pa.stats.current.maxJumpHeight,pa.height,pa.radius},safe=(bool)typeof(RaceBotBrain).GetMethod("StraightSafeAhead",F).Invoke(a,new object[]{edgeA,12f}),hop=BotCrowdPlanner.CanHop(pa,a.transform.position,Vector3.forward,pa.stats.current.topSpeed,pa.stats.current.maxJumpHeight,pa.stats.current.gravity,pa.stats.current.fallGravity,out _)});
   if(!passed||++phase>=3){End(passed?"completed":"failed");return;}StartPhase();
  }
 }
 static void State(PlayModeStateChange state){if(state==PlayModeStateChange.ExitingPlayMode)End("interrupted");}
 static void End(string status)
 {
  EditorApplication.update-=Tick;EditorApplication.playModeStateChanged-=State;
  File.WriteAllText("Temp/bot-crowd-play-check.json",Newtonsoft.Json.JsonConvert.SerializeObject(new{status,results},Newtonsoft.Json.Formatting.Indented));
  if(Application.isPlaying){a.GetComponent<AIPlayerInputManager>().StopImmediately();b.GetComponent<AIPlayerInputManager>().StopImmediately();EditorApplication.isPaused=true;}
 }
}


