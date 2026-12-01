using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Collections.Generic;
using AdventureMultiplayer;
using PLAYERTWO.PlatformerProject;
using Unity.Netcode;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using Newtonsoft.Json;
using Object = UnityEngine.Object;

[InitializeOnLoad]
public static class BotObstacleTrials
{
 const BindingFlags F=BindingFlags.Instance|BindingFlags.NonPublic;
 const string Active="RC.ObstacleTrials.Active",Root="RC.ObstacleTrials.Root";
 static readonly string[] Names={"Gale","Blaze","Bolt","Bruno","Spike"};
 sealed class Trial { public RaceBotBrain brain;public int lane;public string result="running";public float began;public float furthest;public bool activated;public Collider[] hazards; }
 static List<Trial> trials=new();static List<object> results=new();static List<string> errors=new();
 static int stage,round;static double since,next;static StreamWriter trace;
 static BotObstacleTrials(){EditorApplication.playModeStateChanged+=State;EditorApplication.update+=Tick;Application.logMessageReceived+=Log;}
 static object Get(RaceBotBrain b,string n)=>typeof(RaceBotBrain).GetField(n,F).GetValue(b);
 static void Set(RaceBotBrain b,string n,object v)=>typeof(RaceBotBrain).GetField(n,F).SetValue(b,v);
 [MenuItem("Tools/RC/Obstacle Test/Run Both Sections")]
 public static void Run(){SessionState.SetBool("RC.ObstacleTrials.Checkpoint",false);StartRun();}
 [MenuItem("Tools/RC/Obstacle Test/Run Checkpoint Approaches")]
 public static void RunCheckpoint(){SessionState.SetBool("RC.ObstacleTrials.Checkpoint",true);StartRun();}
 static void StartRun(){
  if(EditorApplication.isPlaying)throw new Exception("Edit mode required");
  string root=Path.GetFullPath("Logs/Bots/obstacle-trials-"+DateTime.UtcNow.ToString("yyyyMMdd-HHmmss")+"Z");Directory.CreateDirectory(root);
  SessionState.SetString(Root,root);File.WriteAllText("Temp/obstacle-latest.txt",root);SessionState.SetBool(Active,true);EditorApplication.isPlaying=true;
 }
 static void State(PlayModeStateChange s){
  if(!SessionState.GetBool(Active,false))return;
  if(s==PlayModeStateChange.EnteredPlayMode){stage=0;round=0;since=EditorApplication.timeSinceStartup;next=0;results.Clear();errors.Clear();trials.Clear();}
  if(s==PlayModeStateChange.ExitingPlayMode){Save("interrupted");SessionState.SetBool(Active,false);trace?.Dispose();trace=null;}
 }
 static void Tick(){
  if(!SessionState.GetBool(Active,false)||!EditorApplication.isPlaying||EditorApplication.isPaused)return;
  if(stage==0&&EditorApplication.timeSinceStartup-since>1){stage=1;SceneManager.LoadScene("Lobby");return;}
  if(stage==1&&SceneManager.GetActiveScene().name=="Lobby"&&NetworkManager.Singleton!=null){
   BotSettings.Instance?.SetBotsEnabled(false);var net=NetworkManager.Singleton;net.GetComponent<Unity.Netcode.Transports.UTP.UnityTransport>().SetConnectionData("127.0.0.1",7788);net.NetworkConfig.ConnectionApproval=false;
   if(!net.StartHost())throw new Exception("Host failed");stage=2;net.SceneManager.LoadScene("DeathRunL1",LoadSceneMode.Single);return;
  }
  if(stage==2&&SceneManager.GetActiveScene().name=="DeathRunL1"&&RaceManager.Instance!=null&&RaceManager.Instance.RaceStarted.Value){stage=3;BeginRound();return;}
  if(stage!=3||EditorApplication.timeSinceStartup<next)return;next=EditorApplication.timeSinceStartup+.05;
  foreach(var t in trials.Where(t=>t.result=="running")){
   if(Time.time<t.began)continue;
   if(!t.activated&&t.hazards.Any(h=>h!=null&&Enumerable.Range(0,5).Any(i=>BotMotionPredictor.Clearance(h,t.brain.transform.position+Vector3.up*(-.5f+i*.25f),.1f)<.6f))) {if(Time.time-t.began<20)continue;throw new Exception("No collision-free fixture start for "+Names[round%5]+" lane "+t.lane);}
   var b=t.brain;if(!t.activated){b.gameObject.SetActive(true);t.activated=true;t.began=Time.time;Set(b,"m_raceStartTime",Time.time);typeof(RaceBotBrain).GetMethod("ResetStuck",F).Invoke(b,null);Set(b,"m_nextStuckCheck",Time.time+1.5f);typeof(RaceBotBrain).GetMethod("ReadStats",F).Invoke(b,null);}var p=b.GetComponent<Player>();var s=b.GetDebugSnapshot();t.furthest=Mathf.Max(t.furthest,p.position.z);
   trace.WriteLine(JsonConvert.SerializeObject(new{round,character=Names[round%5],t.lane,time=Time.time,snapshot=JsonConvert.DeserializeObject(JsonUtility.ToJson(s)),ground=p.groundHit.collider!=null?p.groundHit.collider.name:null,bounceFlight=Get(b,"m_bounceFlight")!=null}));
   float finish=round<5?-51f:-25f;
   if(s.deaths>0)t.result="died";else if(s.recoveries>0)t.result="required recovery";else if(p.position.z>finish&&p.isGrounded)t.result="passed";else if(Time.time-t.began>35)t.result="timeout";
   if(t.result!="running"){
    results.Add(new{section=round<5?"mushroom":"ring",character=Names[round%5],t.lane,t.result,seconds=Time.time-t.began,t.furthest,snapshot=JsonConvert.DeserializeObject(JsonUtility.ToJson(s))});b.gameObject.SetActive(false);
   }
  }
  Save("running");
  if(trials.All(t=>t.result!="running")){
   foreach(var t in trials){var n=t.brain.GetComponent<NetworkObject>();if(n.IsSpawned)n.Despawn();else Object.Destroy(t.brain.gameObject);}trials.Clear();trace.Dispose();trace=null;round++;
   if(round>=(SessionState.GetBool("RC.ObstacleTrials.Checkpoint",false)?5:10)){Save("completed");SessionState.SetBool(Active,false);EditorApplication.isPlaying=false;}else BeginRound();
  }
 }
 static void BeginRound(){
  UnityEngine.Random.InitState(2600+round);
  trace=new StreamWriter(Path.Combine(SessionState.GetString(Root,""),$"round-{round+1}-trace.jsonl")){AutoFlush=true};
  var spawner=BotSpawner.Instance;var prefabs=(GameObject[])typeof(BotSpawner).GetField("botPrefabs",F).GetValue(spawner);var graph=BotNavGraph.Current;
  for(int lane=0;lane<3;lane++){
   float startZ=round<5?-69.8f:-54f;
   var first=graph.Nodes.Where(n=>n.Lane==lane&&n.Pos.z<=startZ&&n.Wp.action==BotWaypoint.Action.Walk).OrderBy(n=>Mathf.Abs(n.Pos.z-startZ)).First();
   bool checkpoint=SessionState.GetBool("RC.ObstacleTrials.Checkpoint",false);
   if(checkpoint)first=graph.Nodes.Where(n=>n.Lane==lane&&n.Wp.action==BotWaypoint.Action.Jump).OrderBy(n=>Mathf.Abs(n.Pos.z+67.75f)).First();
   var pos=first.Pos+Vector3.up*.75f+(checkpoint?new Vector3(2.2f,0,-3.8f):Vector3.zero);
   var go=Object.Instantiate(prefabs[round%5],pos,Quaternion.identity);var b=go.GetComponent<RaceBotBrain>();Set(b,"perBotVariance",0f);b.SetDifficulty(BotDifficulty.Medium);go.GetComponent<NetworkObject>().Spawn(true);
   var p=go.GetComponent<Player>();p.SetRespawn(pos,Quaternion.identity);p.Respawn();go.GetComponent<NetworkRespawner>().SetRespawnPoint(pos);
   typeof(RaceBotBrain).GetMethod("ClearPickupTrip",F).Invoke(b,null);
   Set(b,"m_graph",graph);Set(b,"m_nextCpIdx",2);Set(b,"m_checkpoints",RaceManager.Instance.Checkpoints);Set(b,"m_approach",null);Set(b,"m_deadUntil",0f);Set(b,"m_backUpUntil",0f);Set(b,"m_raceStartTime",Time.time);
   Set(b,"m_lastFramePos",pos);Set(b,"m_lastStuckPos",pos);Set(b,"m_offRouteSince",-1f);Set(b,"m_stallSince",-1f);Set(b,"m_currentSpeed",0f);Set(b,"m_alignStart",-1f);Set(b,"m_jumped",false);Set(b,"m_launched",false);Set(b,"m_bounceFlight",null);
   Set(b,"m_logJumpActive",false);Set(b,"m_logWaiting",false);Set(b,"m_nextLogCheck",0f);Set(b,"m_waiting",false);Set(b,"m_replanRequested",false);Set(b,"m_needsEntryAction",false);Set(b,"m_nextRoutineReplan",float.MaxValue);Set(b,"m_pathIdx",0);
   Set(b,"m_deaths",0);Set(b,"m_forcedRespawns",0);Set(b,"m_jumps",0);typeof(RaceBotBrain).GetMethod("ResetStuck",F).Invoke(b,null);Set(b,"m_nextStuckCheck",Time.time+1.5f);
   var path=(List<BotNavGraph.Edge>)Get(b,"m_path");path.Clear();
   for(var node=first;node.Pos.z<(round<5?-49f:-24f);){var edge=node.Out.First(e=>!e.CrossLane);path.Add(edge);node=edge.To;}
   if(checkpoint){Set(b,"m_approach",first);Set(b,"m_approachDeadline",Time.time+lane*5f+15f);Set(b,"m_needsEntryAction",true);}
   go.SetActive(false);trials.Add(new Trial{brain=b,lane=lane,began=Time.time+lane*5f,furthest=pos.z,hazards=path[0].Hazards});
  }
  Save("running");
 }
 static void Log(string m,string stack,LogType type){if(SessionState.GetBool(Active,false)&&(type==LogType.Error||type==LogType.Exception||type==LogType.Assert))errors.Add(m);}
 static void Save(string status){if(string.IsNullOrEmpty(SessionState.GetString(Root,"")))return;File.WriteAllText(Path.Combine(SessionState.GetString(Root,""),"results.json"),JsonConvert.SerializeObject(new{status,checkpointApproach=SessionState.GetBool("RC.ObstacleTrials.Checkpoint",false),round=round+1,results,errors},Formatting.Indented));}
}
