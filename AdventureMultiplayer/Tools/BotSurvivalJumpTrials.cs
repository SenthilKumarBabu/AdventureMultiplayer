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
public static class BotSurvivalJumpTrials
{
 const BindingFlags F=BindingFlags.Instance|BindingFlags.NonPublic;
 static string[] Names={"Lily","Blaze","Bolt","Bruno","Spike"};
 static RaceBotBrain[] bots;static RaceBotBrain bot;static Player player;static BotNavGraph.Edge jump;
 static int index,lastFrame;static float start,groundSince;static bool tookOff;static List<object> results;static List<string> errors;
 static void Set(string n,object v)=>typeof(RaceBotBrain).GetField(n,F).SetValue(bot,v);
 static object Get(string n)=>typeof(RaceBotBrain).GetField(n,F).GetValue(bot);
 static void Call(string n,params object[] args)=>typeof(RaceBotBrain).GetMethod(n,F).Invoke(bot,args);
 [MenuItem("Tools/RC/Survival/Load Lobby")]public static void Lobby()=>BotLocalPlayHost.LoadLobby();
 [MenuItem("Tools/RC/Survival/Start Host")]public static void Host()=>BotLocalPlayHost.Start();
 [MenuItem("Tools/RC/Survival/Run Jump Trials")]
 public static void Begin()
 {
  if(!Application.isPlaying||!NetworkManager.Singleton.IsServer)throw new Exception("Local host required");
  foreach(var b in UnityEngine.Object.FindObjectsByType<RaceBotBrain>(FindObjectsSortMode.None)){b.enabled=false;b.gameObject.SetActive(false);}
  bots=new RaceBotBrain[5];results=new();errors=new();
  for(int i=0;i<5;i++)
  {
   var prefab=AssetDatabase.LoadAssetAtPath<GameObject>("Assets/RC/Prefabs/"+Names[i]+"Bot.prefab");
   var go=UnityEngine.Object.Instantiate(prefab,new Vector3(0,5,-211),Quaternion.identity);
   var b=go.GetComponent<RaceBotBrain>();b.SetDifficulty(BotDifficulty.Medium);go.GetComponent<NetworkObject>().Spawn(true);
   CharacterPicker.Instance?.RegisterBotSelection(b.BotId,i);b.enabled=false;go.SetActive(false);bots[i]=b;
  }
  index=0;Next();EditorApplication.update+=Tick;Application.logMessageReceived+=Log;
  EditorApplication.isPaused=false;
 }
 static void Next()
 {
  bot=bots[index%5];bot.gameObject.SetActive(true);bot.enabled=false;player=bot.GetComponent<Player>();
  Call("ReadStats");Call("ClearPickupTrip");
  var graph=BotNavGraph.Current;int lane=1;int node=index<5?11:193;
  jump=graph.Nodes.Single(n=>n.Lane==lane&&n.LaneIdx==node).Out.First(e=>e.IsJump&&!e.CrossLane);
  var incoming=jump.From.In.First(e=>!e.CrossLane);
  var pos=incoming.From.Pos+Vector3.up*(player.height*.5f-.3f+.05f);
  player.SetRespawn(pos,Quaternion.LookRotation(BotNavGraph.Flat(jump.To.Pos-jump.From.Pos)));player.Respawn();
  Set("m_skill",BotSkill.For(BotDifficulty.Medium));Set("m_graph",graph);Set("m_pathIdx",0);Set("m_approach",null);
  Set("m_nextCpIdx",index<5?0:3);Set("m_checkpoints",RaceManager.Instance.Checkpoints);
  Set("m_replanRequested",false);Set("m_needsEntryAction",false);Set("m_nextRoutineReplan",float.MaxValue);
  Set("m_lastFramePos",pos);Set("m_lastStuckPos",pos);Set("m_offRouteSince",-1f);Set("m_stallSince",-1f);
  Set("m_deadUntil",0f);Set("m_backUpUntil",0f);Set("m_currentSpeed",0f);Set("m_alignStart",-1f);
  Set("m_waiting",false);Set("m_jumped",false);Set("m_launched",false);Set("m_logJumpActive",false);Set("m_logWaiting",false);
  Set("m_glideFlight",false);Set("m_crowdFlight",false);Set("m_crowdUntil",0f);Set("m_bounceFlight",null);
  Set("m_deaths",0);Set("m_jumps",0);Set("m_raceStartTime",Time.time);
  var path=(List<BotNavGraph.Edge>)Get("m_path");path.Clear();path.Add(incoming);path.Add(jump);
  var next=jump.To.Out.FirstOrDefault(e=>!e.CrossLane);if(next!=null)path.Add(next);
  var input=bot.GetComponent<AIPlayerInputManager>();input.StopImmediately();input.jumpQueued=false;input.directionJitter=3;input.turnSpeed=4.5f;
  start=Time.realtimeSinceStartup;groundSince=-1;lastFrame=-1;tookOff=false;
 }
 static void Tick()
 {
  if(!Application.isPlaying){Finish("interrupted");return;}if(EditorApplication.isPaused||lastFrame==Time.frameCount)return;lastFrame=Time.frameCount;
  float elapsed=Time.realtimeSinceStartup-start;
  if(elapsed<.25f)return;
  Call("Steer");
  if((int)Get("m_jumps")>0&&!player.isGrounded)tookOff=true;
  float distance=BotNavGraph.Flat(bot.transform.position-jump.To.Pos).magnitude;
  var receiving=player.groundHit.collider;bool supported=receiving!=null&&receiving.Raycast(new Ray(jump.To.Pos+Vector3.up*20,Vector3.down),out var contact,40)&&Mathf.Abs(player.position.y-player.height*.5f-contact.point.y)<.8f; if(tookOff&&player.isGrounded&&distance<1f&&supported){if(groundSince<0)groundSince=Time.time;}else groundSince=-1;
  bool passed=groundSince>=0&&Time.time-groundSince>.04f;
  if(passed||(int)Get("m_deaths")>0||elapsed>9)
  {
   results.Add(new{character=Names[index%5],test=index<5?"early lane 1 gap":"raised lane 1 gap",passed,seconds=elapsed,distance,
    position=bot.transform.position.ToString("F3"),target=jump.To.Pos.ToString("F3"),ground=player.groundHit.collider!=null?player.groundHit.collider.name:null,supported,deaths=Get("m_deaths"),jumps=Get("m_jumps"),route=bot.RouteStatus});
   bot.gameObject.SetActive(false);if(++index>=10){Finish("completed");return;}Next();
  }
 }
 static void Log(string m,string stack,LogType t){if((t==LogType.Error||t==LogType.Exception||t==LogType.Assert)&&errors.Count<20&&!errors.Contains(m))errors.Add(m);}
 static void Finish(string status)
 {
  EditorApplication.update-=Tick;Application.logMessageReceived-=Log;
  File.WriteAllText("Logs/Bots/survival-jump-trials.json",JsonConvert.SerializeObject(new{status,results,errors},Formatting.Indented));
  if(Application.isPlaying)EditorApplication.isPaused=true;
 }
}

