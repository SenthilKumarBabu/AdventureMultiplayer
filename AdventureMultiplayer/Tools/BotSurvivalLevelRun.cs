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
public static class BotSurvivalLevelRun
{
 const string Active="RC.Survival.Active",Heat="RC.Survival.Heat",Root="RC.Survival.Root";
 const BindingFlags F=BindingFlags.Instance|BindingFlags.NonPublic;
 static readonly string[] Names={"Gale","Blaze","Bolt","Bruno","Spike"};
 static readonly Regex Actor=new Regex(@"Bot (\d+) \('([^']+)'\)");
 static Dictionary<string,RaceBotBrain.DebugSnapshot> snapshots=new();
 static Dictionary<string,string> finishes=new();static Dictionary<string,int> chars=new(),slots=new();
 static List<string> errors=new();static StreamWriter timeline;
 static bool started,ended,spawned;static int stage;static double since,nextSave,nextEdit;static string prefix;
 static BotSurvivalLevelRun(){EditorApplication.playModeStateChanged+=State;EditorApplication.update+=Tick;Application.logMessageReceived+=Log;}
 [MenuItem("Tools/RC/Survival/Run Two Full Heats")]
 public static void Run()
 {
  if(EditorApplication.isPlaying)throw new Exception("Start in Edit Mode");
  string root=Path.GetFullPath("Logs/Bots/survival-DeathRunL1-"+DateTime.UtcNow.ToString("yyyyMMdd-HHmmss")+"Z");Directory.CreateDirectory(root);
  SessionState.SetString(Root,root);SessionState.SetInt(Heat,0);SessionState.SetBool(Active,true);
  File.WriteAllText("Temp/survival-latest.txt",root);BotDiagnosticsRecorder.SaveToFile=true;
  File.WriteAllText(Path.Combine(root,"protocol.txt"),"DeathRunL1 survival validation: two heats, Gale/Blaze/Bolt then Bruno/Spike/Gale. Medium, variance 0, normal spawn positions and countdown. Temporary 300s results window and 300 wall-second observation cap. Regular recovery logged. No god mode or manual progress teleports.");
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
   if(heat>=2){SessionState.SetBool(Active,false);return;}nextEdit=EditorApplication.timeSinceStartup+3;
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
  foreach(var b in UnityEngine.Object.FindObjectsByType<RaceBotBrain>(FindObjectsSortMode.None))if(b.IsSpawned){var s=b.GetDebugSnapshot();snapshots[s.botId]=s;}
  if(spawned&&snapshots.Count==3&&snapshots.Keys.All(id=>finishes.ContainsKey(id))){End("all bots finished");return;}
  var rm=RaceManager.Instance;
  if(spawned&&rm!=null&&rm.AllPlayersFinished.Value){End("normal results timeout");return;}
  if(elapsed>300){End("test timeout (300 wall seconds)");return;}
  if(EditorApplication.timeSinceStartup>nextSave){nextSave=EditorApplication.timeSinceStartup+2;Save("running");}
 }
 static void Loaded(string scene,LoadSceneMode mode,List<ulong> completed,List<ulong> timedout)
 {
  if(scene!="DeathRunL1"||spawned)return;
  typeof(RaceManager).GetField("resultsTimeoutSeconds",F).SetValue(RaceManager.Instance,300f); var spawner=BotSpawner.Instance;if(spawner==null)throw new Exception("No bot spawner");
  var prefabs=(GameObject[])typeof(BotSpawner).GetField("botPrefabs",F).GetValue(spawner);
  int heat=SessionState.GetInt(Heat,0);
  UnityEngine.Random.InitState(1100+heat);
  var holder=new GameObject("Temporary balance spawn setup");holder.SetActive(false);
  for(int slot=1;slot<=3;slot++)
  {
   int character=((heat==0?0:3)+slot-1)%5;
   var position=(Vector3)typeof(BotSpawner).GetMethod("GetSpawnPos",F).Invoke(spawner,new object[]{slot});
   var go=UnityEngine.Object.Instantiate(prefabs[character],position,Quaternion.identity,holder.transform);
   var brain=go.GetComponent<RaceBotBrain>();
   typeof(RaceBotBrain).GetField("perBotVariance",F).SetValue(brain,0f);brain.SetDifficulty(BotDifficulty.Medium);
   if(character==0)go.GetComponent<PlayerStatsManager>().stats=new[]{AssetDatabase.LoadAssetAtPath<PlayerStats>("Assets/RC/Stats/GaleStats.asset")};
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
  var m=Actor.Match(message);if(m.Success&&message.Contains(" FINISHED in "))finishes[m.Groups[1].Value]=message;
  if((type==LogType.Error||type==LogType.Exception||type==LogType.Assert)&&errors.Count<30&&!errors.Contains(message))errors.Add(message);
 }
 static void Save(string status)
 {
  if(prefix==null)return;
  File.WriteAllText(prefix+"-summary.json",JsonConvert.SerializeObject(new{heat=SessionState.GetInt(Heat,0)+1,status,wallSeconds=EditorApplication.timeSinceStartup-since,
   playSeconds=Time.time,diagnosticsPath=BotDiagnosticsRecorder.LogPath,loggingError=BotDiagnosticsRecorder.FileError,
   bots=snapshots.Values.OrderBy(s=>s.botId).Select(s=>new{character=chars.TryGetValue(s.botId,out int c)?Names[c]:s.character,slot=slots.TryGetValue(s.botId,out int sl)?sl:0,
    snapshot=JObject.Parse(JsonUtility.ToJson(s)),finished=finishes.ContainsKey(s.botId),finishEvent=finishes.TryGetValue(s.botId,out string f)?f:null}),errors},Formatting.Indented));
 }
 static void End(string status,bool stop=true)
 {
  if(ended)return;ended=true;Save(status);timeline?.Dispose();timeline=null;
  if(stop)EditorApplication.isPlaying=false;
 }
}


