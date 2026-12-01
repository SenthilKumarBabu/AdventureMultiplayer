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
using Newtonsoft.Json;
using Object=UnityEngine.Object;
[InitializeOnLoad] public static class BotBrunoRecoveryReplays {
 const BindingFlags F=BindingFlags.Instance|BindingFlags.NonPublic; const string Active="RC.BrunoRecoveryReplays.Active";
 static float startZ;static bool spinnerSweep;static float landedZ,maxBackward;static bool wasCrossing;static int crossingJumps;static int Total=>3;static int Lane=>round<3?round:(spinnerSweep?(round-3)/5:round%3);static int stage,round;static double since;static float began,next;static RaceBotBrain bot;static List<object> results=new();static List<string> errors=new();static StreamWriter trace;static string root;
 static object Get(string n)=>typeof(RaceBotBrain).GetField(n,F).GetValue(bot);static void Set(string n,object v)=>typeof(RaceBotBrain).GetField(n,F).SetValue(bot,v);
 static BotBrunoRecoveryReplays(){EditorApplication.update+=Tick;EditorApplication.playModeStateChanged+=State;Application.logMessageReceived+=Log;}
 [MenuItem("Tools/RC/Recovery Test/Run Bruno Recovery Replays")] static void RunSweep(){SessionState.SetBool("RC.BrunoRecoveryReplays.Sweep",true);Run();}
 [MenuItem("Tools/RC/Recovery Test/Run Bruno Recovery Replays Basic")] static void Run(){if(EditorApplication.isPlaying)throw new Exception("Edit mode required");SessionState.SetBool(Active,true);SessionState.SetString("RC.BrunoRecoveryReplays.Root",Path.GetFullPath("Logs/Bots/recovery-replay-"+DateTime.UtcNow.ToString("yyyyMMdd-HHmmss")+"Z"));EditorApplication.isPlaying=true;}
 static void State(PlayModeStateChange s){if(!SessionState.GetBool(Active,false))return;if(s==PlayModeStateChange.EnteredPlayMode){spinnerSweep=SessionState.GetBool("RC.BrunoRecoveryReplays.Sweep",false);SessionState.SetBool("RC.BrunoRecoveryReplays.Sweep",false);stage=round=0;since=EditorApplication.timeSinceStartup;results.Clear();errors.Clear();root=SessionState.GetString("RC.BrunoRecoveryReplays.Root","");Directory.CreateDirectory(root);File.WriteAllText("Temp/recovery-replay-latest.txt",root);}if(s==PlayModeStateChange.ExitingPlayMode){trace?.Dispose();SessionState.SetBool(Active,false);}}
 static void Tick(){if(!SessionState.GetBool(Active,false)||!EditorApplication.isPlaying||EditorApplication.isPaused)return;
 if(stage==0&&EditorApplication.timeSinceStartup-since>1){stage=1;UnityEngine.SceneManagement.SceneManager.LoadScene("Lobby");return;}
 if(stage==1&&NetworkManager.Singleton!=null){BotSettings.Instance?.SetBotsEnabled(false);var n=NetworkManager.Singleton;n.GetComponent<Unity.Netcode.Transports.UTP.UnityTransport>().SetConnectionData("127.0.0.1",7788);n.NetworkConfig.ConnectionApproval=false;n.StartHost();stage=2;n.SceneManager.LoadScene("DeathRunL1",UnityEngine.SceneManagement.LoadSceneMode.Single);return;}
 if(stage==2&&RaceManager.Instance!=null&&RaceManager.Instance.RaceStarted.Value){typeof(RaceManager).GetField("resultsTimeoutSeconds",F).SetValue(RaceManager.Instance,86400f);stage=3;Begin();}
 if(stage!=3||Time.time<next||bot==null)return;next=Time.time+.04f;
 var p=bot.GetComponent<Player>();
 if(p.stats.current==null)return;
 if(!(bool)Get("m_statsRead"))typeof(RaceBotBrain).GetMethod("ReadStats",F).Invoke(bot,null);
 if(Mathf.Abs((float)Get("m_jumpV")-p.stats.current.maxJumpHeight)>.01f)throw new Exception("Prediction stats mismatch");
 var s=bot.GetDebugSnapshot();var path=(List<BotNavGraph.Edge>)Get("m_path");int idx=(int)Get("m_pathIdx");var edge=idx<path.Count?path[idx]:null;
 trace.WriteLine(JsonConvert.SerializeObject(new{rejection=BotRotatingLogPlanner.LastRejection,t=Time.time-began,jumpVelocity=Get("m_jumpV"),airSpeed=Get("m_airSpeed"),snapshot=Newtonsoft.Json.Linq.JObject.Parse(JsonUtility.ToJson(s)),ground=p.groundHit.collider?.name,from=edge?.From.Pos.ToString("F3"),to=edge?.To.Pos.ToString("F3"),move=edge?.Move.ToString(),surface=edge!=null&&edge.To.Wp.FootingSurface!=null?edge.To.Wp.FootingSurface.name:null,footing=ProbeFooting(edge,path,idx,p),entry=Get("m_needsEntryAction"),jumped=Get("m_jumped"),escapeJump=Get("m_escapeJump"),escapeAttempts=Get("m_escapeAttempts"),escapeReason=Get("m_escapeRejectReason"),approach=Get("m_approach")!=null}));
 bool crossing=(bool)Get("m_logJumpActive");if(crossing&&!wasCrossing)crossingJumps++;if(wasCrossing&&!crossing&&p.isGrounded)landedZ=p.position.z;wasCrossing=crossing;if(!float.IsNegativeInfinity(landedZ)&&p.isGrounded)maxBackward=Mathf.Max(maxBackward,landedZ-p.position.z);
 string outcome=s.deaths>0?"died":s.recoveries>0?"recovery":maxBackward>.75f?"backtracked after crossing":p.position.z>startZ+6f&&p.isGrounded&&p.verticalVelocity.y<=1f&&!(bool)Get("m_escapeJump")&&!(bool)Get("m_glideFlight")?"passed":Time.time-began>30?"timeout":null;
 if(outcome!=null){results.Add(new{section="Bruno start recovery",character=bot.name,round,lane=Lane,outcome,crossingJumps,maxBackward,seconds=Time.time-began,snapshot=Newtonsoft.Json.Linq.JObject.Parse(JsonUtility.ToJson(s))});trace.Dispose();bot.GetComponent<NetworkObject>().Despawn();bot=null;round++;Save();if(round==Total){SessionState.SetBool(Active,false);EditorApplication.isPlaying=false;}else Begin();}
 }
 static void Begin(){UnityEngine.Random.InitState(4200+round);landedZ=float.NegativeInfinity;maxBackward=0;wasCrossing=false;crossingJumps=0;int character=3;var prefabs=(GameObject[])typeof(BotSpawner).GetField("botPrefabs",F).GetValue(BotSpawner.Instance);
 Vector3 pos=new Vector3(1.2f+(round-1)*.15f,5.8f,-211.7f);
 var go=Object.Instantiate(prefabs[character],pos,Quaternion.identity);bot=go.GetComponent<RaceBotBrain>();Set("perBotVariance",0f);bot.SetDifficulty(BotDifficulty.Medium);go.GetComponent<NetworkObject>().Spawn();CharacterPicker.Instance?.RegisterBotSelection(bot.BotId,character);
 Set("m_nextCpIdx",0);Set("m_checkpoints",RaceManager.Instance.Checkpoints);Set("m_raceStartTime",Time.time);Set("m_deaths",0);Set("m_forcedRespawns",0);go.GetComponent<NetworkRespawner>().SetRespawnPoint(pos-new Vector3(Mathf.Cos((bot.BotId%4)*90f*Mathf.Deg2Rad),0f,Mathf.Sin((bot.BotId%4)*90f*Mathf.Deg2Rad))*1.5f);go.GetComponent<NetworkRespawner>().RespawnNow();startZ=pos.z;began=Time.time;next=0;trace=new StreamWriter(Path.Combine(root,$"round-{round+1}.jsonl")){AutoFlush=true};
 File.WriteAllText(Path.Combine(root,$"round-{round+1}-nodes.json"),JsonConvert.SerializeObject(BotNavGraph.Current.Nodes.Where(n=>n.Pos.z> -31&&n.Pos.z<42).Select(n=>new{n.Lane,n.LaneIdx,position=n.Pos.ToString("F3"),n.Wp.radius,n.Wp.action,edges=n.Out.Select(e=>new{to=e.To.LaneIdx,lane=e.To.Lane,e.CrossLane,move=e.Move.ToString()})}),Formatting.Indented));Save();}
 static object ProbeFooting(BotNavGraph.Edge edge,List<BotNavGraph.Edge> path,int idx,Player p){
 if(edge==null||(!edge.From.IsWait&&!edge.To.IsWait))return null;var at=edge.From.IsWait?edge.From:edge.To;var target=path.Skip(idx).Select(e=>e.To).FirstOrDefault(n=>BotNavGraph.Flat(n.Pos-at.Pos).sqrMagnitude>.09f);if(target==null)return null;
 var sf=target.Wp.FootingSurface;return new{target=target.Pos.ToString("F3"),surface=sf!=null?sf.name:null,canLand=BotMovingFooting.CanLand(p.position,p.groundHit.collider,target,(float)Get("m_jumpV"),(float)Get("m_airSpeed"),(float)Get("m_riseG"),(float)Get("m_fallG")),predictions=new[]{.6f,.8f,1f,1.2f}.Select(t=>new{t,floor=BotMotionPredictor.TrySurface(sf,target.Pos,t,out var hit)?hit.point.ToString("F3"):null})};
 }
 static void Log(string m,string st,LogType t){if(SessionState.GetBool(Active,false)&&(t==LogType.Error||t==LogType.Exception))errors.Add(m);}
 static void Save()=>File.WriteAllText(Path.Combine(root,"results.json"),JsonConvert.SerializeObject(new{status=round==Total?"completed":"running",results,errors},Formatting.Indented));
}
