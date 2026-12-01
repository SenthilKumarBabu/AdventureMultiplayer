using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using AdventureMultiplayer;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
public static class BotFullRaceRun
{
 static readonly Dictionary<string,RaceBotBrain.DebugSnapshot> bots=new();
 static readonly Dictionary<string,string> finishes=new();
 static readonly List<string> errors=new();
 static readonly Regex actor=new Regex(@"Bot (\d+) \('([^']+)'\)");
 static string prefix,status;static StreamWriter timeline;static double start,nextSave;static bool watching;
 [MenuItem("Tools/RC/Full Race Run/Load Lobby")]public static void Lobby()=>BotLocalPlayHost.LoadLobby();
 [MenuItem("Tools/RC/Full Race Run/Start Host")]public static void Host()=>BotLocalPlayHost.Start();
 [MenuItem("Tools/RC/Full Race Run/Watch")]
 public static void Watch()
 {
  if(!EditorApplication.isPlaying)throw new Exception("Play Mode required");
  if(watching)return;
  BotDiagnosticsRecorder.SaveToFile=true;bots.Clear();finishes.Clear();errors.Clear();
  Directory.CreateDirectory("Logs/Bots");prefix=Path.GetFullPath("Logs/Bots/full-race-"+DateTime.UtcNow.ToString("yyyyMMdd-HHmmss")+"Z");
  timeline=new StreamWriter(prefix+"-timeline.txt");timeline.AutoFlush=true;
  start=EditorApplication.timeSinceStartup;nextSave=0;status="running";watching=true;
  Application.logMessageReceived+=Log;EditorApplication.update+=Tick;EditorApplication.playModeStateChanged+=State;
  File.WriteAllText("Temp/full-race-latest.txt",prefix);Save();
 }
 static void Log(string text,string stack,LogType kind)
 {
  if(text.StartsWith("[RaceBotBrain]")||text.StartsWith("[BotSpawner]")||
    (text.StartsWith("[RaceManager]")&&(text.Contains("finished")||text.Contains("Finished")||text.Contains("DNF")||text.Contains("Countdown")||text.Contains("Race started")||text.Contains("timeout"))))
   timeline.WriteLine($"{Time.time:F2}s [{kind}] {text}");
  var match=actor.Match(text);if(match.Success&&text.Contains(" FINISHED in "))finishes[match.Groups[1].Value]=text;
  if(kind==LogType.Exception||kind==LogType.Error||kind==LogType.Assert)
  {if(errors.Count<100&&!errors.Contains(text))errors.Add(text);}
 }
 static void Tick()
 {
  if(!watching||EditorApplication.isPaused)return;
  var live=UnityEngine.Object.FindObjectsByType<RaceBotBrain>(FindObjectsSortMode.None);
  foreach(var b in live)if(b.IsSpawned){var s=b.GetDebugSnapshot();bots[s.botId]=s;}
  var rm=RaceManager.Instance;
  if(bots.Count>0&&bots.Keys.All(id=>finishes.ContainsKey(id))){End("all bots crossed finish");return;}
  if(bots.Count>0&&rm!=null&&rm.AllPlayersFinished.Value){End("race ended; check finish events for DNFs");return;}
  if(EditorApplication.timeSinceStartup-start>600){End("observation timeout (10 minutes)");return;}
  if(EditorApplication.timeSinceStartup>=nextSave){nextSave=EditorApplication.timeSinceStartup+2;Save();}
 }
 static void State(PlayModeStateChange state){if(state==PlayModeStateChange.ExitingPlayMode)End("interrupted");}
 static void Save()
 {
  var rm=RaceManager.Instance;
  var records=new List<object>();
  if(rm!=null&&rm.FinishRecords!=null)foreach(var r in rm.FinishRecords)records.Add(new{r.ClientId,r.FinishTimeSeconds,r.FinishOrder});
  File.WriteAllText(prefix+"-summary.json",JsonConvert.SerializeObject(new{status,wallSeconds=EditorApplication.timeSinceStartup-start,playSeconds=Time.time,
   scene=UnityEngine.SceneManagement.SceneManager.GetActiveScene().name,diagnosticsPath=BotDiagnosticsRecorder.LogPath,loggingError=BotDiagnosticsRecorder.FileError,
   bots=bots.Values.OrderBy(b=>b.botId).Select(s=>new{snapshot=JObject.Parse(JsonUtility.ToJson(s)),crossedFinish=finishes.ContainsKey(s.botId),finishEvent=finishes.TryGetValue(s.botId,out var f)?f:null}),records,errors},Formatting.Indented));
 }
 static void End(string result)
 {
  if(!watching)return;watching=false;status=result;Save();timeline.Dispose();timeline=null;
  Application.logMessageReceived-=Log;EditorApplication.update-=Tick;EditorApplication.playModeStateChanged-=State;
  if(EditorApplication.isPlaying)EditorApplication.isPaused=true;
 }
}
