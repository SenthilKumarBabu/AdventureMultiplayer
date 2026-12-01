using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Reflection;
using System.Text.RegularExpressions;
using AdventureMultiplayer;
using PLAYERTWO.PlatformerProject;
using Unity.Netcode;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
[InitializeOnLoad]
public static class BotBalanceLevelRun
{
 const string Active="RC.Balance.Active",Heat="RC.Balance.Heat",Root="RC.Balance.Root";
 const BindingFlags F=BindingFlags.Instance|BindingFlags.NonPublic;
 static readonly string[] Names={"Gale","Blaze","Bolt","Bruno","Spike"};
 static readonly Regex Actor=new Regex(@"Bot (\d+) \('([^']+)'\)");
 static Dictionary<string,RaceBotBrain.DebugSnapshot> snapshots=new();
 static Dictionary<string,string> finishes=new();static Dictionary<string,int> chars=new(),slots=new();
 static List<string> errors=new();static StreamWriter timeline;
 static bool started,ended,spawned;static int stage;static double since,nextSave,nextEdit;static string prefix;
 static BotBalanceLevelRun(){EditorApplication.playModeStateChanged+=State;EditorApplication.update+=Tick;Application.logMessageReceived+=Log;}
 [MenuItem("Tools/RC/Balance Test/Run Five Full Heats")]
 public static void Run() => RunFromHeat(0);
 [MenuItem("Tools/RC/Balance Test/Run Three Spike Full Heats")]
 public static void RunSpike() => RunFromHeat(2);
 static void RunFromHeat(int firstHeat)
 {
  if(EditorApplication.isPlaying)throw new Exception("Start in Edit Mode");
  string root=Path.GetFullPath("Logs/Bots/"+(firstHeat==0?"balance-full":"spike-full")+"-DeathRunL1-"+DateTime.UtcNow.ToString("yyyyMMdd-HHmmss")+"Z");Directory.CreateDirectory(root);
  SessionState.SetString(Root,root);SessionState.SetInt(Heat,firstHeat);SessionState.SetBool(Active,true);
  File.WriteAllText("Temp/balance-latest.txt",root);BotDiagnosticsRecorder.SaveToFile=true;
  File.WriteAllText(Path.Combine(root,"protocol.txt"),$"DeathRunL1, heats {firstHeat+1} through 5, Medium, three bots plus idle host. Character indices (heat+slotIndex)%5; Spike uses all three bot slots once. Per-bot skill variance=0. Shared Unity random seed 1100+heat at GO. No 30-second post-winner DNF: results window overridden in memory to 86400 seconds, beyond the 900-wall-second per-heat safety watchdog. Wait for all three bots to actually finish. A watchdog stop is INCOMPLETE, never a completed race or normal results DNF. Normal recovery/assist remains enabled. Uses the current saved prefab stats without runtime stat overrides. Gameplay assets are unchanged during this test. A small sample on one level is not proof of balance.");
  EditorApplication.isPlaying=true;
 }
 static void State(PlayModeStateChange state)
 {
  if(!SessionState.GetBool(Active,false))return;
  if(state==PlayModeStateChange.EnteredPlayMode){stage=0;since=EditorApplication.timeSinceStartup;started=true;ended=false;spawned=false;}
  if(state==PlayModeStateChange.ExitingPlayMode&&started&&!ended){End("interrupted",false);SessionState.SetBool(Active,false);}
  if(state==PlayModeStateChange.EnteredEditMode)
  {
   int heat=SessionState.GetInt(Heat,0)+1;SessionState.SetInt(Heat,heat);
   if(heat>=5){SessionState.SetBool(Active,false);return;}nextEdit=EditorApplication.timeSinceStartup+3;
  }
 }
 static void Tick()
 {
  if(!SessionState.GetBool(Active,false))return;
  if(!EditorApplication.isPlaying)
  {if(!EditorApplication.isPlayingOrWillChangePlaymode&&nextEdit>0&&EditorApplication.timeSinceStartup>nextEdit){nextEdit=0;EditorApplication.isPlaying=true;}return;}
  if(!started||ended||EditorApplication.isPaused)return;
  double elapsed=EditorApplication.timeSinceStartup-since;
  if(stage==0&&elapsed>1)
  {
   snapshots.Clear();finishes.Clear();chars.Clear();slots.Clear();errors.Clear();
   prefix=Path.Combine(SessionState.GetString(Root,""),"heat-"+(SessionState.GetInt(Heat,0)+1));
   timeline=new StreamWriter(prefix+"-timeline.txt"){AutoFlush=true};
   stage=1;SceneManager.LoadScene("Lobby",LoadSceneMode.Single);return;
  }
  if(stage==1&&SceneManager.GetActiveScene().name=="Lobby"&&NetworkManager.Singleton!=null)
  {
   BotSettings.Instance?.SetBotsEnabled(false);BotSettings.Instance?.SetDifficulty(BotDifficulty.Medium);
   var net=NetworkManager.Singleton;net.GetComponent<Unity.Netcode.Transports.UTP.UnityTransport>().SetConnectionData("127.0.0.1",7788);net.NetworkConfig.ConnectionApproval=false;
   if(!net.StartHost()){End("host failed");return;}
   net.SceneManager.OnLoadEventCompleted+=Loaded;stage=2;net.SceneManager.LoadScene("DeathRunL1",LoadSceneMode.Single);return;
  }
  if(stage<2)return;
  foreach(var b in UnityEngine.Object.FindObjectsByType<RaceBotBrain>(FindObjectsSortMode.None))if(b.IsSpawned){var s=b.GetDebugSnapshot();if(!finishes.ContainsKey(s.botId))snapshots[s.botId]=s;}
  if(spawned&&snapshots.Count==3&&snapshots.Keys.All(id=>finishes.ContainsKey(id))){End("all bots finished");return;}
  var rm=RaceManager.Instance;
  if(spawned&&rm!=null&&rm.AllPlayersFinished.Value){End("INCOMPLETE: unexpected race results end");return;}
  if(elapsed>900){End("INCOMPLETE: safety watchdog (900 wall seconds), no race DNF");return;}
  if(EditorApplication.timeSinceStartup>nextSave){nextSave=EditorApplication.timeSinceStartup+2;Save("running");}
 }
 static void Loaded(string scene,LoadSceneMode mode,List<ulong> completed,List<ulong> timedout)
 {
  if(scene!="DeathRunL1"||spawned)return;
  typeof(RaceManager).GetField("resultsTimeoutSeconds",F).SetValue(RaceManager.Instance,86400f);
  var spawner=BotSpawner.Instance;if(spawner==null)throw new Exception("No bot spawner");
  var prefabs=(GameObject[])typeof(BotSpawner).GetField("botPrefabs",F).GetValue(spawner);
  int heat=SessionState.GetInt(Heat,0);
  UnityEngine.Random.InitState(1100+heat);
  var holder=new GameObject("Temporary balance spawn setup");holder.SetActive(false);
  for(int slot=1;slot<=3;slot++)
  {
   int character=(heat+slot-1)%5;
   var position=(Vector3)typeof(BotSpawner).GetMethod("GetSpawnPos",F).Invoke(spawner,new object[]{slot});
   var go=UnityEngine.Object.Instantiate(prefabs[character],position,Quaternion.identity,holder.transform);
   var brain=go.GetComponent<RaceBotBrain>();
   typeof(RaceBotBrain).GetField("perBotVariance",F).SetValue(brain,0f);brain.SetDifficulty(BotDifficulty.Medium);
   var stats=go.GetComponent<PlayerStatsManager>().stats;
   File.WriteAllText(Path.Combine(SessionState.GetString(Root,""),$"heat-{heat+1}-{Names[character]}-stats.json"),JsonConvert.SerializeObject(stats.Select(s=>new{name=s.name,values=JObject.Parse(JsonUtility.ToJson(s))}),Formatting.Indented));
   go.transform.SetParent(null,true);go.GetComponent<NetworkObject>().Spawn(true);
   CharacterPicker.Instance?.RegisterBotSelection(brain.BotId,character);
   chars[brain.BotId.ToString()]=character;slots[brain.BotId.ToString()]=slot;
   timeline.WriteLine($"SETUP {Names[character]} Bot {brain.BotId} slot {slot}, Medium, variance 0");
  }
  UnityEngine.Object.Destroy(holder);spawned=true;
  RaceCountdown.OnRaceStart+=SeedAtGo;
 }
 static void SeedAtGo(){UnityEngine.Random.InitState(1100+SessionState.GetInt(Heat,0));RaceCountdown.OnRaceStart-=SeedAtGo;}
 static void Log(string message,string stack,LogType type)
 {
  if(!started||ended||timeline==null)return;
  if(message.StartsWith("[RaceBotBrain]")||message.StartsWith("[BrunoRollingState]")||
   (message.StartsWith("[RaceManager]")&&(message.Contains("Finished")||message.Contains("DNF")||message.Contains("timeout")||message.Contains("Countdown"))))
   timeline.WriteLine($"{Time.time:F2}s [{type}] {message}");
  var m=Actor.Match(message);if(m.Success&&message.Contains(" FINISHED in ")){
   string id=m.Groups[1].Value;finishes[id]=message;
   var actor=UnityEngine.Object.FindObjectsByType<RaceBotBrain>(FindObjectsInactive.Include,FindObjectsSortMode.None).FirstOrDefault(b=>b.BotId.ToString()==id);
   if(actor!=null)snapshots[id]=actor.GetDebugSnapshot();
  }
  if((type==LogType.Error||type==LogType.Exception||type==LogType.Assert)&&errors.Count<30&&!errors.Contains(message))errors.Add(message);
 }
 static void Save(string status)
 {
  if(prefix==null)return;
  File.WriteAllText(prefix+"-summary.json",JsonConvert.SerializeObject(new{heat=SessionState.GetInt(Heat,0)+1,status,wallSeconds=EditorApplication.timeSinceStartup-since,
   playSeconds=Time.time,resultsWindowSeconds=86400,safetyWatchdogWallSeconds=900,diagnosticsPath=BotDiagnosticsRecorder.LogPath,loggingError=BotDiagnosticsRecorder.FileError,
   bots=snapshots.Values.OrderBy(s=>s.botId).Select(s=>new{character=chars.TryGetValue(s.botId,out int c)?Names[c]:s.character,slot=slots.TryGetValue(s.botId,out int sl)?sl:0,
    snapshot=JObject.Parse(JsonUtility.ToJson(s)),completionKind=finishes.ContainsKey(s.botId)?"completed":status=="running"?"running":"incomplete",
    finishSeconds=finishes.TryGetValue(s.botId,out string finishLog)?(float?)float.Parse(Regex.Match(finishLog,@"FINISHED in ([\d.]+)s").Groups[1].Value,System.Globalization.CultureInfo.InvariantCulture):null,
    finished=finishes.ContainsKey(s.botId),finishEvent=finishes.TryGetValue(s.botId,out string f)?f:null}),errors},Formatting.Indented));
 }
 static void End(string status,bool stop=true)
 {
  if(ended)return;ended=true;Save(status);timeline?.Dispose();timeline=null;
  if(stop)EditorApplication.isPlaying=false;
 }
}
