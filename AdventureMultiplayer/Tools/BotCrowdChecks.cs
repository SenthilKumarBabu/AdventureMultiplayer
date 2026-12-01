using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AdventureMultiplayer;
using PLAYERTWO.PlatformerProject;
using UnityEditor;
using UnityEngine;
public sealed class CrowdTestRacer : Player
{
 public override bool isAlive => true;
 protected override void Awake() { InitializeController(); }
 public void Init() { if(controller==null) InitializeController(); }
 public override void EntityUpdate() {}
}
public static class BotCrowdChecks
{
 [MenuItem("Tools/RC/Diagnostics Checks/Crowd Safety")]
 public static void Run()
 {
  if(Application.isPlaying)throw new Exception("Edit Mode required");
  var root=new GameObject("Crowd safety fixtures");var checks=new List<string>();
  void Check(bool value,string label){if(!value)throw new Exception(label);checks.Add(label);}
  GameObject Box(string name,Vector3 pos,Vector3 size){var go=new GameObject(name);go.transform.SetParent(root.transform);go.transform.position=pos;go.AddComponent<BoxCollider>().size=size;return go;}
  CrowdTestRacer Racer(string name,Vector3 p){var go=new GameObject(name);go.transform.SetParent(root.transform);go.transform.position=p;var player=go.AddComponent<CrowdTestRacer>();player.Init();var cap=go.GetComponent<CapsuleCollider>();if(cap==null)cap=go.AddComponent<CapsuleCollider>();cap.height=2;cap.radius=.4f;cap.isTrigger=true;return player;}
  try
  {
   var origin=new Vector3(10000,0,10000);var p=origin+Vector3.up*1.05f;
   var floor=Box("floor",origin-Vector3.up*.1f,new Vector3(30,.2f,40));
   var a=Racer("a",p);var b=Racer("b",p+Vector3.forward*1.4f);Physics.SyncTransforms();
   Check(BotCrowdPlanner.FindBlocker(a,p,Vector3.forward)==b,"detect trigger-only racer ahead");
   Check(BotCrowdPlanner.FindBlocker(a,p,Vector3.back)==null,"ignore racer behind");
   Check(BotCrowdPlanner.TryPass(a,p,Vector3.forward,out var beside,out var end),"pass stationary racer on wide floor");
   Check(beside.x>p.x&&end.z>p.z,"keep-right passing route");
   b.transform.position=p+Vector3.forward*1.8f;Physics.SyncTransforms();
   b.transform.position=p+Vector3.forward*2.3f;Physics.SyncTransforms();Check(BotCrowdPlanner.CanHop(a,p,Vector3.forward,9,13.5f,38,78,out _),"Bolt running hop over racer at early approach");b.transform.position=p+Vector3.forward*1.8f;Physics.SyncTransforms();bool hop=BotCrowdPlanner.CanHop(a,p,Vector3.forward,6,18.75f,38,72,out var length);
   Check(hop,"safe hop over racer from rest");
   Box("ceiling",p+new Vector3(0,2,4),new Vector3(10,.3f,14));Physics.SyncTransforms();
   Check(!BotCrowdPlanner.CanHop(a,p,Vector3.forward,6,18.75f,38,72,out _),"reject overhead collision");
   UnityEngine.Object.DestroyImmediate(root.transform.Find("ceiling").gameObject);
   floor.GetComponent<BoxCollider>().size=new Vector3(1,.2f,40);Physics.SyncTransforms();
   Check(!BotCrowdPlanner.TryPass(a,p,Vector3.forward,out _,out _),"reject sidestep off narrow bridge");
   floor.GetComponent<BoxCollider>().size=new Vector3(30,.2f,3);Physics.SyncTransforms();
   Check(!BotCrowdPlanner.CanHop(a,p,Vector3.forward,6,18.75f,38,72,out _),"reject missing landing");
   floor.GetComponent<BoxCollider>().size=new Vector3(30,.2f,40);b.transform.position=p+Vector3.forward*length;Physics.SyncTransforms();
   Check(!BotCrowdPlanner.CanHop(a,p,Vector3.forward,6,18.75f,38,72,out _),"reject occupied landing");
   File.WriteAllText("Temp/bot-crowd-safety-check.json",Newtonsoft.Json.JsonConvert.SerializeObject(new {checks,length},Newtonsoft.Json.Formatting.Indented));
  }
  finally{UnityEngine.Object.DestroyImmediate(root);}
 }
 [MenuItem("Tools/RC/Diagnostics Checks/Reload Recording")]
 public static void Reload()
 {
  var path=Directory.GetFiles("Logs/Bots","*.jsonl").OrderByDescending(File.GetLastWriteTimeUtc).First();
  BotDiagnosticsRecorder.LoadRecording(path);
  if(!BotDiagnosticsRecorder.Entries.Any(e=>e.kind=="Event")||BotDiagnosticsRecorder.Bots.Count()<3)throw new Exception("Recording reload lost bots/events");
  File.WriteAllText("Temp/bot-diagnostics-reload-check.json",Newtonsoft.Json.JsonConvert.SerializeObject(new{entries=BotDiagnosticsRecorder.Entries.Count,bots=BotDiagnosticsRecorder.Bots.Select(b=>b.botId),path}));
  BotDiagnosticsWindow.Open();
 }
}



