using System;
using System.Collections.Generic;
using System.Reflection;
using AdventureMultiplayer;
using PLAYERTWO.PlatformerProject;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object=UnityEngine.Object;

public static class BotLandingSpeedChecks
{
 public static object Run()
 {
  if(Application.isPlaying)throw new Exception("Edit Mode required.");
  var active=SceneManager.GetActiveScene();var scene=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Additive);
  var root=new GameObject("Landing and speed checks");SceneManager.MoveGameObjectToScene(root,scene);
  var origin=new Vector3(10000,.3f,10000);var checks=new List<string>();
  GameObject Make(string name){var go=new GameObject(name);go.transform.SetParent(root.transform);return go;}
  void Check(bool pass,string label){if(!pass)throw new Exception("FAIL: "+label);checks.Add(label);}
  try
  {
   var disc=Make("receiving platform");disc.AddComponent<DynamicPlatform>();
   var ground=disc.AddComponent<BoxCollider>();disc.transform.position=origin+new Vector3(0,-.4f,5);ground.size=new Vector3(6,.2f,6);
   BotNavGraph.Node Node(string name,float z,BotWaypoint.Action action)
   {
    var w=Make(name).AddComponent<BotWaypoint>();w.transform.position=origin+Vector3.forward*z;w.action=action;w.radius=.45f;w.laneWidth=0;
    return new BotNavGraph.Node{Wp=w,Pos=w.transform.position};
   }
   BotNavGraph.Edge Edge(BotNavGraph.Node from,BotNavGraph.Node to,BotNavGraph.Move move)=>new BotNavGraph.Edge{
    From=from,To=to,Move=move,Length=Vector3.Distance(from.Pos,to.Pos),Hazards=Array.Empty<Collider>()};
   var takeoff=Node("prior takeoff",-1,BotWaypoint.Action.Jump);
   var landing=Node("disc landing",2.4f,BotWaypoint.Action.Walk);
   var exit=Node("next takeoff",7.2f,BotWaypoint.Action.Jump);
   var further=Node("next disc",12,BotWaypoint.Action.Walk);
   var incoming=Edge(takeoff,landing,BotNavGraph.Move.Jump);var across=Edge(landing,exit,BotNavGraph.Move.Walk);
   var hop=Edge(exit,further,BotNavGraph.Move.Jump);var pos=origin+Vector3.forward*4.5f;
   Physics.SyncTransforms();
   Check(!BotNavGraph.WalkableBetween(pos,exit.Pos),"ordinary ground check intentionally rejects a moving disc");
   Check(BotRouteProgress.PassedJumpLanding(incoming,across,pos,ground,4),"accept overshot landing on the receiving platform");
   Check(BotRouteProgress.PassedJumpLanding(incoming,across,pos+Vector3.up*.75f,ground,4),
    "complete a grounded landing using the elevated racer root");
   var carrier=Make("fan collider parent");disc.transform.SetParent(carrier.transform);
   var fan=carrier.AddComponent<BoxCollider>();fan.center=disc.transform.position;fan.size=ground.size;
   Physics.SyncTransforms();
   Check(BotRouteProgress.PassedJumpLanding(incoming,across,pos,fan,4),"parent fan collider and mesh child share receiving platform identity");
   Object.DestroyImmediate(fan);disc.transform.SetParent(root.transform);Object.DestroyImmediate(carrier);
   Check(!BotRouteProgress.PassedJumpLanding(incoming,across,origin+Vector3.forward,ground,4),"do not complete a landing before reaching it");
   Check(!BotRouteProgress.PassedJumpLanding(incoming,across,pos+Vector3.right*2,ground,4),"reject a landing far to the side");
   Check(!BotRouteProgress.PassedJumpLanding(incoming,across,pos+Vector3.up*2,ground,4),"reject a landing on another height");
   Check(!BotRouteProgress.PassedJumpLanding(incoming,across,pos,null,4),"ground contact is required");
   landing.Wp.action=BotWaypoint.Action.Wait;
   Check(!BotRouteProgress.PassedJumpLanding(incoming,across,pos,ground,4),"do not bypass a landing wait");
   landing.Wp.action=BotWaypoint.Action.Jump;
   Check(!BotRouteProgress.PassedJumpLanding(incoming,across,pos,ground,4),"do not bypass a takeoff");
   landing.Wp.action=BotWaypoint.Action.Bounce;
   Check(!BotRouteProgress.PassedJumpLanding(incoming,across,pos,ground,4),"do not bypass mushroom contact");
   landing.Wp.action=BotWaypoint.Action.Walk;
   incoming.Move=BotNavGraph.Move.DoubleJump;
   Check(BotRouteProgress.PassedJumpLanding(incoming,across,pos,ground,4),"double jump landing can continue forward");
   incoming.Move=BotNavGraph.Move.Bounce;
   Check(BotRouteProgress.PassedJumpLanding(incoming,across,pos,ground,4),"bounce landing can continue forward on confirmed ground");
   incoming.Move=BotNavGraph.Move.Jump;
   var wrong=Make("lower platform");wrong.transform.position=disc.transform.position-Vector3.up*.5f;
   wrong.AddComponent<DynamicPlatform>();var lower=wrong.AddComponent<BoxCollider>();lower.size=ground.size;Physics.SyncTransforms();
   Check(!BotRouteProgress.PassedJumpLanding(incoming,across,pos-Vector3.up*.5f,lower,4),"do not mistake a platform below the target for the receiving platform");
   Object.DestroyImmediate(wrong);
   var wall=Make("obstructed continuation");wall.transform.position=origin+new Vector3(0,.8f,6);
   wall.AddComponent<BoxCollider>().size=new Vector3(2,2,.2f);Physics.SyncTransforms();
   Check(!BotRouteProgress.PassedJumpLanding(incoming,across,pos,ground,4),"do not shortcut through a wall after landing");Object.DestroyImmediate(wall);
   ground.enabled=false;
   var first=Make("first platform section");first.transform.SetParent(disc.transform);first.transform.position=origin+new Vector3(0,-.4f,3.4f);
   var firstCol=first.AddComponent<BoxCollider>();firstCol.size=new Vector3(6,.2f,2.8f);
   var last=Make("last platform section");last.transform.SetParent(disc.transform);last.transform.position=origin+new Vector3(0,-.4f,7);
   last.AddComponent<BoxCollider>().size=new Vector3(6,.2f,2);Physics.SyncTransforms();
   Check(!BotRouteProgress.PassedJumpLanding(incoming,across,pos,firstCol,4),"do not continue across an unsupported gap within one platform");
   Object.DestroyImmediate(first);Object.DestroyImmediate(last);ground.enabled=true;Physics.SyncTransforms();

   var bot=Make("test bot");bot.transform.position=pos;var brain=bot.AddComponent<RaceBotBrain>();var player=bot.AddComponent<Player>();
   var input=bot.GetComponent<AIPlayerInputManager>();const BindingFlags f=BindingFlags.Instance|BindingFlags.NonPublic;
   void Set(string key,object value)=>typeof(RaceBotBrain).GetField(key,f).SetValue(brain,value);
   object Get(string key)=>typeof(RaceBotBrain).GetField(key,f).GetValue(brain);
   object Call(string key,params object[] args)=>typeof(RaceBotBrain).GetMethod(key,f).Invoke(brain,args);
   Set("m_player",player);Set("m_input",input);Set("m_skill",BotSkill.For(BotDifficulty.Hard));Set("m_currentSpeed",1f);
   Set("m_needsEntryAction",false);
   var path=(List<BotNavGraph.Edge>)Get("m_path");path.Add(incoming);path.Add(across);path.Add(hop);
   Physics.Raycast(pos+Vector3.up,Vector3.down,out var hit,3,Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore);player.groundHit=hit;
   typeof(Entity).GetProperty("isGrounded").SetValue(player,false);Call("Steer");
   Check((int)Get("m_pathIdx")==0,"flying past the landing does not advance the path in midair");
   typeof(Entity).GetProperty("isGrounded").SetValue(player,true);Call("Steer");
   Check((int)Get("m_pathIdx")==1 && input.desiredMoveDirection.z>0,"grounded overshoot advances once and steers forward toward next takeoff");
   Check(!input.jumpQueued,"landing correction does not fire the next jump early");

   // Dense waypoints near a broadly tagged hazard should retain running speed when clear.
   var n0=Node("running start",0,BotWaypoint.Action.Walk);var n1=Node("running point",4,BotWaypoint.Action.Walk);
   var n2=Node("hazard exit",8,BotWaypoint.Action.Walk);var run=Edge(n0,n1,BotNavGraph.Move.Walk);var next=Edge(n1,n2,BotNavGraph.Move.Walk);
   var hazard=Make("timed hazard");hazard.transform.position=origin+new Vector3(100,.9f,6.5f);
   var hc=hazard.AddComponent<BoxCollider>();hc.size=new Vector3(2,2,2);hazard.AddComponent<ithappy.OscillateRotation>();
   next.Hazards=new Collider[]{hc};path.Clear();path.Add(run);path.Add(next);Set("m_pathIdx",0);
   Set("m_noImplicitGateUntil",Time.time-1);Set("m_currentSpeed",1f);bot.transform.position=origin+Vector3.forward*2;Physics.SyncTransforms();
   Check(!(bool)Call("IsGatedNode",n1),"broad hazard tag alone does not trigger braking on a clear path");
   Call("FollowEdge",run,bot.transform.position);Check(input.runHeld,"clear hazard approach keeps running");
   hazard.transform.position=origin+new Vector3(0,.9f,6.5f);Physics.SyncTransforms();
   Check((bool)Call("IsGatedNode",n1),"blocked hazard window still triggers braking");
   Set("m_waiting",false);Check(!(bool)Call("GateClear",n1,next),"blocked hazard still makes the bot wait");
   Set("m_noImplicitGateUntil",Time.time+5);Set("m_waiting",false);
   Check(!(bool)Call("IsGatedNode",n1),"approved crossing window does not brake again at the next dense waypoint");
   Call("FollowEdge",run,bot.transform.position);Check(input.runHeld,"committed crossing retains running speed");
   n1.Wp.action=BotWaypoint.Action.Wait;
   Check((bool)Call("IsGatedNode",n1),"designed wait still brakes during an approved window");
   Set("m_waiting",false);Check(!(bool)Call("GateClear",n1,next),"designed wait is not bypassed by the commitment timer");
   n1.Wp.action=BotWaypoint.Action.Walk;run.Move=BotNavGraph.Move.Careful;
   Call("FollowEdge",run,bot.transform.position);Check(!input.runHeld,"narrow bridge still follows its intentional careful speed");
   return new {passed=checks.Count,checks};
  }
  finally{Object.DestroyImmediate(root);EditorSceneManager.CloseScene(scene,true);if(active.IsValid()&&active.isLoaded)SceneManager.SetActiveScene(active);}
 }
}
