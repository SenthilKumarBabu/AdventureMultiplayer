using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Reflection;
using AdventureMultiplayer;
using PLAYERTWO.PlatformerProject;
using Unity.Netcode;
using UnityEditor;
using UnityEngine;
using Newtonsoft.Json;
using Object=UnityEngine.Object;
[InitializeOnLoad]
public static class BotAbilityPlayChecks {
 static int setup;
 static BotAbilityPlayChecks(){EditorApplication.update+=Bootstrap;}
 [MenuItem("Tools/RC/Ability Test/Start Physics Course")]
 static void StartCourse(){if(EditorApplication.isPlaying)throw new Exception("Edit mode required");SessionState.SetBool("RC.AbilityChecks.Setup",true);setup=0;EditorApplication.isPlaying=true;}
 static void Bootstrap(){
  if(!SessionState.GetBool("RC.AbilityChecks.Setup",false)||!EditorApplication.isPlaying)return;
  if(setup==0){setup=1;UnityEngine.SceneManagement.SceneManager.LoadScene("Lobby");return;}
  if(setup==1&&UnityEngine.SceneManagement.SceneManager.GetActiveScene().name=="Lobby"&&NetworkManager.Singleton!=null){
   BotSettings.Instance?.SetBotsEnabled(false);var net=NetworkManager.Singleton;net.GetComponent<Unity.Netcode.Transports.UTP.UnityTransport>().SetConnectionData("127.0.0.1",7788);net.NetworkConfig.ConnectionApproval=false;
   if(!net.StartHost())throw new Exception("Host failed");setup=2;net.SceneManager.LoadScene("DeathRunL1",UnityEngine.SceneManagement.LoadSceneMode.Single);return;
  }
  if(setup==2&&UnityEngine.SceneManagement.SceneManager.GetActiveScene().name=="DeathRunL1"&&RaceManager.Instance!=null&&RaceManager.Instance.RaceStarted.Value){SessionState.SetBool("RC.AbilityChecks.Setup",false);Run();}
 }

 const BindingFlags F=BindingFlags.Instance|BindingFlags.NonPublic;
 static readonly string[] Names={"Gale","Blaze","Bolt","Bruno","Spike"};
 static readonly string[] Counters={"m_glideUses","m_dashUses","m_sprintUses","m_rollUses","m_doubleUses"};
 sealed class Trial {public RaceBotBrain b;public int character;public bool airborne,done;public string result;public float began;}
 static List<Trial> trials;static List<string> checks,errors;static GameObject root;static double next;static string output;
 static object Get(RaceBotBrain b,string n)=>typeof(RaceBotBrain).GetField(n,F).GetValue(b);
 static void Set(RaceBotBrain b,string n,object v)=>typeof(RaceBotBrain).GetField(n,F).SetValue(b,v);
 static object Call(RaceBotBrain b,string n,params object[] args)=>typeof(RaceBotBrain).GetMethod(n,F).Invoke(b,args);
 [MenuItem("Tools/RC/Ability Test/Run Physics Checks")]
 public static void Run(){
  if(!Application.isPlaying||NetworkManager.Singleton==null||!NetworkManager.Singleton.IsServer)throw new Exception("Local race host required");
  foreach(var b in Object.FindObjectsByType<RaceBotBrain>(FindObjectsSortMode.None))b.gameObject.SetActive(false);
  root=new GameObject("Temporary ability physics checks");var origin=new Vector3(10000,100,10000);
  var floor=new GameObject("Ability floor");floor.transform.SetParent(root.transform);floor.transform.position=origin+new Vector3(0,-.1f,160);floor.AddComponent<BoxCollider>().size=new Vector3(110,.2f,360);
  var distant=new GameObject("Listed hazard above corridor");distant.transform.SetParent(root.transform);distant.transform.position=origin+new Vector3(0,40,30);var far=distant.AddComponent<BoxCollider>();far.size=Vector3.one*3;
  trials=new();checks=new();errors=new();
  var prefabs=(GameObject[])typeof(BotSpawner).GetField("botPrefabs",F).GetValue(BotSpawner.Instance);
  for(int i=0;i<5;i++){
   Vector3 start=origin+new Vector3((i-2)*20,1.05f,0);var go=Object.Instantiate(prefabs[i],start,Quaternion.identity);go.GetComponent<NetworkObject>().Spawn();var b=go.GetComponent<RaceBotBrain>();b.enabled=false;
   Set(b,"m_approach",null);Set(b,"m_waiting",false);Set(b,"m_currentSpeed",1f);Set(b,"m_nextAbilityCheck",0f);Set(b,"m_nextGlideJump",0f);Set(b,"m_nextHighJump",0f);Set(b,"m_raceStartTime",Time.time);Set(b,"m_pathIdx",0);Set(b,"m_needsEntryAction",false);
   var lane=new GameObject("Ability lane");lane.transform.SetParent(root.transform);var route=lane.AddComponent<BotRoute>();
   var path=(List<BotNavGraph.Edge>)Get(b,"m_path");path.Clear();BotNavGraph.Node previous=null;
   for(int z=0;z<=320;z++){
    var wp=new GameObject("Ability waypoint");wp.transform.SetParent(lane.transform);wp.transform.position=start+new Vector3(0,-.75f,z);var w=wp.AddComponent<BotWaypoint>();
    var node=new BotNavGraph.Node{Wp=w,Pos=wp.transform.position};
    if(previous!=null)path.Add(new BotNavGraph.Edge{From=previous,To=node,Move=BotNavGraph.Move.Walk,Length=1,Hazards=new Collider[]{far}});previous=node;
   }
   var graph=(BotNavGraph)typeof(BotNavGraph).GetConstructor(F,null,new[]{typeof(List<BotRoute>)},null).Invoke(new object[]{new List<BotRoute>{route}});
   typeof(BotNavGraph).GetMethod("BuildLanes",F).Invoke(graph,null);
   typeof(BotNavGraph).GetMethod("ComputeCostToGoal",F).Invoke(graph,null);
   foreach(var node in graph.Nodes)foreach(var edge in node.Out)edge.Hazards=new Collider[]{far};
   path.Clear();path.AddRange(graph.Nodes.SelectMany(n=>n.Out));Set(b,"m_graph",graph);
   trials.Add(new Trial{b=b,character=i,began=Time.time});
  }
  Physics.SyncTransforms();output=Path.GetFullPath("Logs/Bots/ability-physics-"+DateTime.UtcNow.ToString("yyyyMMdd-HHmmss")+"Z.json");File.WriteAllText("Temp/ability-physics-latest.txt",output);
  Application.logMessageReceived+=Log;EditorApplication.update+=Tick;EditorApplication.playModeStateChanged+=State;EditorApplication.isPaused=false;
 }
 static bool prepared;
 static void Tick(){
  if(EditorApplication.isPaused||EditorApplication.timeSinceStartup<next)return;next=EditorApplication.timeSinceStartup+.02;
  if(!prepared){
   if(trials.Any(t=>t.b.GetComponent<Player>().stats.current==null))return;
   foreach(var t in trials)Call(t.b,"ReadStats");
   var b=trials[0].b;var path=(List<BotNavGraph.Edge>)Get(b,"m_path");
   object[] args={path[0],10f,5.5f,null,null};
   if(!(bool)Call(b,"AbilityCorridorSafe",args))throw new Exception("Far listed hazard should not block clear corridor");checks.Add("clear corridor accepts a distant listed hazard");
   path[2].Move=BotNavGraph.Move.Careful;
   if((bool)Call(b,"AbilityCorridorSafe",args))throw new Exception("Ability must stop before careful crossing");checks.Add("reject a careful crossing inside the committed distance");path[2].Move=BotNavGraph.Move.Walk;
   var wall=new GameObject("Blocked corridor");wall.transform.position=b.transform.position+Vector3.forward*5;wall.AddComponent<BoxCollider>().size=new Vector3(4,4,1);Physics.SyncTransforms();
   bool blocked=!(bool)Call(b,"AbilityCorridorSafe",args);Object.DestroyImmediate(wall);if(!blocked)throw new Exception("Wall should block ability corridor");checks.Add("reject a wall in the corridor");
   var overhead=new GameObject("Airborne obstruction");overhead.transform.position=b.transform.position+Vector3.forward*4+Vector3.up*4;var obstacle=overhead.AddComponent<BoxCollider>();obstacle.size=Vector3.one*3;Physics.SyncTransforms();
   bool airBlocked=!(bool)Call(b,"GlideFlightClear",Vector3.forward,12f,new List<Collider>{obstacle});Object.DestroyImmediate(overhead);if(!airBlocked)throw new Exception("Airborne obstruction must block glide");checks.Add("reject an airborne obstruction along the glide arc");prepared=true;
  }
  foreach(var t in trials.Where(t=>!t.done)){
   var b=t.b;var p=b.GetComponent<Player>();bool used=(int)Get(b,Counters[t.character]) >= (t.character==2?1:3);t.airborne|=!p.isGrounded;
   bool complete=used&&(t.character==0||t.character==4?t.airborne&&p.isGrounded:t.character==3?!p.states.IsCurrentOfType(typeof(BrunoRollingState))&&p.isGrounded:t.character==1?!p.states.IsCurrentOfType(typeof(DashPlayerState))&&p.isGrounded:Time.time-t.began>1.5f);
   if(complete||!p.isAlive||Time.time-t.began>30){t.done=true;t.result=complete?"passed":!p.isAlive?"died":"no confirmed activation";b.GetComponent<AIPlayerInputManager>().StopImmediately();continue;}
   Call(b,"Steer");Call(b,"UseAbility");Call(b,"ObserveSprint");
  }
  Save("running");if(trials.All(t=>t.done)){Save("completed");End();EditorApplication.isPaused=true;}
 }
 static void Save(string status)=>File.WriteAllText(output,JsonConvert.SerializeObject(new{status,checks,errors,trials=trials.Select(t=>new{character=Names[t.character],t.result,activations=Get(t.b,Counters[t.character]),snapshot=JsonConvert.DeserializeObject(JsonUtility.ToJson(t.b.GetDebugSnapshot()))})},Formatting.Indented));
 static void Log(string m,string s,LogType type){if(type==LogType.Error||type==LogType.Exception)errors.Add(m);}
 static void State(PlayModeStateChange s){if(s==PlayModeStateChange.ExitingPlayMode)End();}
 static void End(){EditorApplication.update-=Tick;EditorApplication.playModeStateChanged-=State;Application.logMessageReceived-=Log;prepared=false;}
}
