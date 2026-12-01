using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using AdventureMultiplayer;
using PLAYERTWO.PlatformerProject;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object=UnityEngine.Object;

public static class BotBounceChecks
{
 public static object Run()
 {
  if(Application.isPlaying)throw new Exception("Edit Mode required.");
  const BindingFlags f=BindingFlags.Instance|BindingFlags.NonPublic;
  var active=SceneManager.GetActiveScene();
  var live=(BotNavGraph)typeof(BotNavGraph).GetMethod("Build",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,null);
  var scene=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Additive);
  var root=new GameObject("Bounce routing checks");SceneManager.MoveGameObjectToScene(root,scene);
  var checks=new List<string>();
  void Check(bool pass,string label){if(!pass)throw new Exception("FAIL: "+label);checks.Add(label);}
  GameObject Make(string label){var go=new GameObject(label);go.transform.SetParent(root.transform);return go;}
  try
  {
   var brain=Make("test bot").AddComponent<RaceBotBrain>();var bot=brain.gameObject;
   var player=bot.AddComponent<Player>();var input=bot.GetComponent<AIPlayerInputManager>();
   void Set(string field,object value)=>typeof(RaceBotBrain).GetField(field,f).SetValue(brain,value);
   object Get(string field)=>typeof(RaceBotBrain).GetField(field,f).GetValue(brain);
   object Call(string method,params object[] args)=>typeof(RaceBotBrain).GetMethod(method,f).Invoke(brain,args);
   Set("m_player",player);Set("m_input",input);Set("m_skill",BotSkill.For(BotDifficulty.Medium));Set("m_graph",live);
   Set("m_botIdAssigned",true);
   var extra=(Func<BotNavGraph.Edge,float>)Delegate.CreateDelegate(typeof(Func<BotNavGraph.Edge,float>),brain,typeof(RaceBotBrain).GetMethod("ExtraCost",f));
   for(ulong id=0;id<6;id++)
   {
    Set("m_botId",id);
    var planned=new List<BotNavGraph.Edge>();
    Check(live.FindPath(live.Nodes.OrderBy(n=>n.Pos.z).First(),extra,planned),"bot "+id+" finds full route");
    Check(planned.Count(e=>e.IsBounce)==1,"bot "+id+" chooses the mushroom crossing");
    var b=planned.Single(e=>e.IsBounce);
    Check((bool)Call("BounceFeasible",b),"bot "+id+" uses the mushroom force for reach");
    int k=planned.IndexOf(b);
    Check(k>1 && planned[k-1].Move==BotNavGraph.Move.Walk && planned[k-2].IsJump &&
     b.From.Wp.bounceSurface.Raycast(new Ray(planned[k-2].To.Pos+Vector3.up,Vector3.down),out var capHit,2f),
     "bot "+id+" jumps directly onto cap then walks to bounce trigger");
   }
   var origin=new Vector3(10000,.3f,10000);bot.transform.position=origin;
   var padGo=Make("test launch pad");padGo.transform.position=origin-Vector3.up*.4f;
   var surface=padGo.AddComponent<BoxCollider>();surface.size=new Vector3(3,.2f,3);
   var pad=padGo.AddComponent<JumpingPlatform>();
   var serialized=new SerializedObject(pad);serialized.FindProperty("bounceForce").floatValue=18;serialized.ApplyModifiedPropertiesWithoutUndo();
   BotNavGraph.Node Node(string name,Vector3 p,BotWaypoint.Action action)
   {
    var w=Make(name).AddComponent<BotWaypoint>();w.transform.position=p;w.action=action;w.radius=.45f;w.laneWidth=0;
    return new BotNavGraph.Node{Wp=w,Pos=p};
   }
   var before=Node("takeoff",origin-Vector3.forward*4,BotWaypoint.Action.Jump);
   var cap=Node("bounce",origin,BotWaypoint.Action.Bounce);cap.Wp.bounceSurface=surface;
   var far=Node("landing",origin+new Vector3(0,-5,6),BotWaypoint.Action.Walk);
   var onward=Node("next",origin+new Vector3(0,-5,9),BotWaypoint.Action.Walk);
   BotNavGraph.Edge Edge(BotNavGraph.Node a,BotNavGraph.Node b,BotNavGraph.Move move)=>new BotNavGraph.Edge{
    From=a,To=b,Move=move,Length=Vector3.Distance(a.Pos,b.Pos),Hazards=Array.Empty<Collider>()};
   var incoming=Edge(before,cap,BotNavGraph.Move.Jump);var bounce=Edge(cap,far,BotNavGraph.Move.Bounce);
   var walk=Edge(far,onward,BotNavGraph.Move.Walk);
   var path=(List<BotNavGraph.Edge>)Get("m_path");path.Clear();path.Add(incoming);path.Add(bounce);path.Add(walk);
   var hop=Node("side hop",origin+Vector3.left*2,BotWaypoint.Action.Jump);
   var runup=Node("side run-up",hop.Pos-Vector3.forward,BotWaypoint.Action.Walk);
   var intoHop=Edge(runup,hop,BotNavGraph.Move.Walk);var ontoCap=Edge(hop,cap,BotNavGraph.Move.Jump);
   path.Clear();path.Add(intoHop);path.Add(ontoCap);path.Add(bounce);path.Add(walk);Set("m_pathIdx",0);
   bot.transform.position=runup.Pos;Set("m_currentSpeed",1f);Call("FollowEdge",intoHop,bot.transform.position);
   Check(input.desiredMoveDirection.z>0 && Mathf.Abs(input.desiredMoveDirection.x)<.01f,"stay beside mushroom during run-up instead of cutting into its stem");
   player.lateralVelocity=Vector3.forward*5;input.jumpQueued=false;
   Check((bool)Call("TakeOff",ontoCap,hop.Pos) && input.jumpQueued,"hop onto mushroom immediately without walking into it during alignment");
   player.lateralVelocity=Vector3.zero;input.jumpQueued=false;bot.transform.position=origin;
   path.Clear();path.Add(incoming);path.Add(bounce);path.Add(walk);Set("m_pathIdx",0);Set("m_needsEntryAction",false);
   Set("m_jumped",false);Call("Steer");
   Check((int)Get("m_pathIdx")==0,"passing below the mushroom cannot count as landing on its cap");
   Set("m_pathIdx",1);Set("m_bounceFlight",null);Set("m_approach",null);Set("m_needsEntryAction",true);
   input.jumpQueued=false;Call("Steer");
   Check(!input.jumpQueued && input.desiredMoveDirection.sqrMagnitude<.001f,"hold on mushroom without firing a manual jump");
   var other=Make("unrelated launch pad").AddComponent<BoxCollider>();
   brain.OnBounceLaunch(other);Check(Get("m_bounceFlight")==null,"ignore an unrelated launch surface");
   path.Clear();path.Add(intoHop);path.Add(ontoCap);path.Add(bounce);path.Add(walk);Set("m_pathIdx",0);
   brain.OnBounceLaunch(other);
   Check((int)Get("m_pathIdx")==0,"early contact on unrelated pad cannot skip approach");
   brain.OnBounceLaunch(surface);
   Check((int)Get("m_pathIdx")==2 && Get("m_bounceFlight")==bounce,"early cap launch skips remaining approach and commits to bounce");
   Set("m_pathIdx",0);Set("m_bounceFlight",null);hop.Wp.action=BotWaypoint.Action.Wait;
   brain.OnBounceLaunch(surface);
   Check((int)Get("m_pathIdx")==0 && Get("m_bounceFlight")==null,"early launch cannot bypass mandatory approach gate");
   hop.Wp.action=BotWaypoint.Action.Jump;
   path.Clear();path.Add(incoming);path.Add(bounce);path.Add(walk);
   Set("m_pathIdx",0);Set("m_jumped",true);Set("m_wantDouble",true);input.jumpQueued=true;
   player.verticalVelocity=Vector3.up*18;brain.OnBounceLaunch(surface);
   Check((int)Get("m_pathIdx")==1 && Get("m_bounceFlight")==bounce,"launch event advances incoming jump even without a grounded frame");
   Check(!(bool)Get("m_jumped") && !(bool)Get("m_wantDouble") && !input.jumpQueued,"bounce cancels pending normal and double jumps");
   Check((bool)Get("m_launched"),"launch below the old speed threshold is recognized");
   Check((float)Get("m_currentSpeed")==1f,"commit to air steering immediately after waiting on the cap");
   brain.OnBounceLaunch(surface);Check((int)Get("m_pathIdx")==1,"repeated launch report does not advance twice");
   bot.transform.position=origin+Vector3.forward;Set("m_currentSpeed",1f);Call("Steer");
   Check(input.desiredMoveDirection.z>0,"steer toward far landing immediately after launch while grounded flag lags");
   bot.transform.position=far.Pos+new Vector3(0,5,1);Call("SteerInAir",bounce,bot.transform.position);
   Check((int)Get("m_pathIdx")==1,"do not skip the mushroom landing while high above it");
   bot.transform.position=far.Pos+Vector3.up*3-Vector3.forward*.6f;Set("m_currentSpeed",1f);
   Call("SteerInAir",bounce,bot.transform.position);
   Check(input.runHeld,"carry bounce air speed through the last .6 metres before the landing bank");
   bot.transform.position=far.Pos+Vector3.up*3+Vector3.forward*.2f;
   Call("SteerInAir",bounce,bot.transform.position);
   Check(!input.runHeld,"ease off a bounce only once over the landing point");
   player.verticalVelocity=Vector3.zero;bot.transform.position=far.Pos-Vector3.forward*1.5f;
   Call("FollowEdge",bounce,bot.transform.position);
   Check(input.desiredMoveDirection.z>0,"short landing on the far island continues forward instead of returning to cap");
   bot.transform.position=far.Pos;Set("m_needsEntryAction",false);Call("Steer");
   Check((int)Get("m_pathIdx")==2,"grounded landing completes the bounce exactly once");
   var jumpSurface=serialized.FindProperty("bounceForce");jumpSurface.floatValue=30;serialized.ApplyModifiedPropertiesWithoutUndo();
   Check((bool)Call("BounceFeasible",bounce),"strong mushroom clears a gap beyond a regular jump");
   Set("m_airSpeed",3f);Set("m_runSpeed",20f);
   Check(!(bool)Call("BounceFeasible",bounce),"ground running speed cannot overestimate bounce reach in the air");
   Set("m_airSpeed",5f);Set("m_runSpeed",7f);
   jumpSurface.floatValue=2;serialized.ApplyModifiedPropertiesWithoutUndo();
   Check(!(bool)Call("BounceFeasible",bounce),"reject a mushroom whose launch force cannot clear the gap");
   surface.enabled=false;Check(!(bool)Call("BounceFeasible",bounce),"disabled launch surface is not feasible");
   surface.enabled=true;cap.Wp.bounceSurface=null;Check(!(bool)Call("BounceFeasible",bounce),"missing launch surface is not feasible");
   return new {passed=checks.Count,checks};
  }
  finally{Object.DestroyImmediate(root);EditorSceneManager.CloseScene(scene,true);if(active.IsValid()&&active.isLoaded)SceneManager.SetActiveScene(active);}
 }
}
