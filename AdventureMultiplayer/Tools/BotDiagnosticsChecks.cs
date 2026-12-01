using System;
using System.Linq;
using System.Reflection;
using AdventureMultiplayer;
using UnityEditor;
using UnityEngine;
public static class BotDiagnosticsChecks
{
 [MenuItem("Tools/RC/Diagnostics Checks/Read Only Snapshot")]
 public static void Snapshot()
 {
  if(Application.isPlaying)throw new Exception("Edit Mode required");
  var root=new GameObject("Diagnostics read-only fixture");root.SetActive(false);
  try
  {
   var brain=root.AddComponent<RaceBotBrain>();var input=root.GetComponent<AIPlayerInputManager>();
   const BindingFlags flags=BindingFlags.Instance|BindingFlags.NonPublic;
   typeof(RaceBotBrain).GetField("m_input",flags).SetValue(brain,input);
   input.jumpQueued=input.dashQueued=input.glideHeld=true;input.desiredMoveDirection=Vector3.forward;
   var before=EditorJsonUtility.ToJson(input);
   var snapshot=brain.GetDebugSnapshot();var serialized=JsonUtility.ToJson(snapshot);
   if(before!=EditorJsonUtility.ToJson(input)||!input.jumpQueued||!input.dashQueued||!input.glideHeld)throw new Exception("Diagnostics changed an input");
   if((bool)typeof(RaceBotBrain).GetField("m_botIdAssigned",flags).GetValue(brain))throw new Exception("Diagnostics assigned an ID");
   if(!serialized.Contains("Jump queued")||!serialized.Contains("Glide held"))throw new Exception("Held/queued input missing");
   var roundtrip=JsonUtility.FromJson<RaceBotBrain.DebugSnapshot>(serialized);
   if(roundtrip.botId!="unassigned"||roundtrip.action!="Remote bot")throw new Exception("Invalid snapshot roundtrip");
   System.IO.File.WriteAllText("Temp/bot-diagnostics-snapshot-check.json",serialized);
  }
  finally {UnityEngine.Object.DestroyImmediate(root);}
 }
 [MenuItem("Tools/RC/Diagnostics Checks/Load Lobby")] public static void Lobby(){Debug.Log(BotLocalPlayHost.LoadLobby());}
 [MenuItem("Tools/RC/Diagnostics Checks/Start Host")] public static void Host(){Debug.Log(BotLocalPlayHost.Start());}
 [MenuItem("Tools/RC/Diagnostics Checks/Report Live Recording")]
 public static void Report()
 {
  var bots=BotDiagnosticsRecorder.Bots.ToArray();var events=BotDiagnosticsRecorder.Entries;
  if(bots.Length==0||events.Count==0)throw new Exception("No live bot data");
  if(bots.Any(b=>!events.Any(e=>e.botId==b.botId&&e.snapshot!=null)))throw new Exception("A bot has no snapshots");
  if(!events.Any(e=>e.kind=="Event"))throw new Exception("Existing action events were not captured");
  System.IO.File.WriteAllText("Temp/bot-diagnostics-live-check.json",Newtonsoft.Json.JsonConvert.SerializeObject(new {bots=bots.Select(b=>new{b.botId,b.character,b.action,b.reason,b.inputs}),events=events.Count,kinds=events.GroupBy(e=>e.kind).Select(g=>new{kind=g.Key,count=g.Count()}),path=BotDiagnosticsRecorder.LogPath,error=BotDiagnosticsRecorder.FileError},Newtonsoft.Json.Formatting.Indented));
 }
}
