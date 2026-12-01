using System;
using System.Collections.Generic;
using System.Reflection;
using AdventureMultiplayer;
using PLAYERTWO.PlatformerProject;
using UnityEngine;
using UnityEditor;
using Newtonsoft.Json;

public static class BotMushroomStallChecks
{
 [MenuItem("Tools/RC/Bot Route/Mushroom Stall Checks")]
 public static void Run()
 {
  if (!Application.isPlaying || Time.time < 12f) throw new Exception("Run in Play Mode at least 12 seconds after scene load.");
  var root = new GameObject("Mushroom watchdog fixture"); root.SetActive(false);
  const BindingFlags f = BindingFlags.Instance | BindingFlags.NonPublic;
  var checks = new List<string>();
  try
  {
   var brain = root.AddComponent<RaceBotBrain>(); brain.enabled = false;
   var player = root.AddComponent<Player>(); player.enabled = false;
   var input = root.GetComponent<AIPlayerInputManager>(); input.enabled = false;
   void Set(string n, object v) => typeof(RaceBotBrain).GetField(n,f).SetValue(brain,v);
   int Recoveries() => (int)typeof(RaceBotBrain).GetField("m_forcedRespawns",f).GetValue(brain);
   void Check(bool pass, string label) { if(!pass) throw new Exception(label); checks.Add(label); }
   Set("m_player",player); Set("m_input",input); Set("m_botIdAssigned",true); Set("m_skill",BotSkill.For(BotDifficulty.Medium));
   var from = new GameObject("bounce"); from.transform.SetParent(root.transform); var w = from.AddComponent<BotWaypoint>(); w.action = BotWaypoint.Action.Bounce;
   var to = new GameObject("landing"); to.transform.SetParent(root.transform); var target = to.AddComponent<BotWaypoint>();
   var edge = new BotNavGraph.Edge { From = new BotNavGraph.Node { Wp=w }, To = new BotNavGraph.Node { Wp=target }, Move=BotNavGraph.Move.Bounce, Hazards=Array.Empty<Collider>() };
   var path = (List<BotNavGraph.Edge>)typeof(RaceBotBrain).GetField("m_path",f).GetValue(brain); path.Add(edge);
   void Tick() { Set("m_nextStuckCheck",0f); typeof(RaceBotBrain).GetMethod("CheckStuck",f).Invoke(brain,null); }
   void Stale() { Set("m_stallSince",Time.time-11f); Set("m_stallAnchor",root.transform.position); }
   Set("m_waiting",true); Stale(); Tick(); Check(Recoveries()==0,"preserve designed hazard waits");
   Set("m_waiting",false); edge.Move=BotNavGraph.Move.Walk; Stale(); Tick(); Check(Recoveries()==0,"ordinary stopped movement is not a stall");
   edge.Move=BotNavGraph.Move.Bounce; Set("m_bounceFlight",edge); Stale(); Tick(); Check(Recoveries()==0,"a confirmed spring launch is not waiting for a bounce");
   Set("m_bounceFlight",null); Set("m_stallSince",Time.time); Tick(); Check(Recoveries()==0,"allow normal spring cooldown");
   Stale(); Tick(); Check(Recoveries()==1,"recover a missing launch even with zero movement input");
   System.IO.File.WriteAllText("Temp/mushroom-stall-checks.json",JsonConvert.SerializeObject(new {passed=true,checks},Formatting.Indented));
  }
  finally { UnityEngine.Object.DestroyImmediate(root); }
 }
}
