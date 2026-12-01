using System;
using System.Reflection;
using System.Collections.Generic;
using AdventureMultiplayer;
using PLAYERTWO.PlatformerProject;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object=UnityEngine.Object;
public static class BotPlankChecks
{
 public static object Run()
 {
  if(Application.isPlaying)throw new Exception("Edit Mode required");
  var previous=UnityEngine.SceneManagement.SceneManager.GetActiveScene();
  var scene=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Additive);var root=new GameObject("Plank test fixtures");
  UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(root,scene);
  var checks=new List<string>();void Check(bool yes,string label){if(!yes)throw new Exception("FAIL: "+label);checks.Add(label);}
  const BindingFlags f=BindingFlags.Instance|BindingFlags.NonPublic;
  GameObject Make(string name){var go=new GameObject(name);go.transform.SetParent(root.transform);return go;}
  float Ratio(float phase){phase=Mathf.Repeat(phase,2);float t=phase<1?phase:phase-1;float e=t<.5f?4*t*t*t:1-Mathf.Pow(-2*t+2,3)*.5f;return phase<=1?e:1-e;}
  var origin=new Vector3(10000,0,10000);
  try
  {
   var floor=Make("ground");floor.transform.position=origin-Vector3.up*.1f;var support=floor.AddComponent<BoxCollider>();support.size=new Vector3(10,.2f,10);
   var plank=Make("moving plank");plank.transform.position=origin+new Vector3(0,1,3);var collider=plank.AddComponent<BoxCollider>();collider.size=new Vector3(4,.2f,4);
   var source=plank.AddComponent<ithappy.OscillateRotation>();source.duration=1.5f;source.rotationAxis=Vector3.forward;
   var adapter=plank.AddComponent<BotPlankMotion>();
   foreach(float angle in new[]{45f,-45f})
   {
    source.rotationAngle=angle;plank.transform.rotation=Quaternion.identity;
    typeof(BotPlankMotion).GetMethod("Initialize",f).Invoke(adapter,null);
    Check(adapter.Ready&&!source.enabled,"one animation owner for "+angle);
    foreach(float phase in new[]{.2f,.8f,1.2f,1.8f})
    {
     typeof(BotPlankMotion).GetField("m_startedAt",f).SetValue(adapter,Time.time-phase*.75f);
     adapter.PredictPose(.35f,out _,out var predicted);
     var expected=Quaternion.AngleAxis(angle*Ratio(phase+.35f/.75f),Vector3.forward);
     Check(Quaternion.Angle(predicted,expected)<.05f,"predict cubic swing and reversal: "+angle+" phase "+phase);
    }
   }
   source.rotationAngle=45;plank.transform.rotation=Quaternion.identity;typeof(BotPlankMotion).GetMethod("Initialize",f).Invoke(adapter,null);
   adapter.PredictPose(0,out _,out var current);plank.transform.rotation=current;
   Physics.SyncTransforms();BotMotionPredictor.Clear();
   Check(adapter.Ready,"startup phase is known before the first movement");
   Check(BotMotionPredictor.TrySurface(collider,origin+new Vector3(0,1.4f,3),.4f,out var future)&&future.normal.y>.6f,"query the predicted receiving surface");
   var wp=Make("landing").AddComponent<BotWaypoint>();var so=new SerializedObject(wp);so.FindProperty("footingSurface").objectReferenceValue=collider;so.ApplyModifiedPropertiesWithoutUndo();
   var target=new BotNavGraph.Node{Wp=wp,Pos=origin+new Vector3(0,1.4f,3)};
   Check(BotMovingFooting.CanLand(origin+Vector3.up*1.05f,support,target,18.75f,5,38,72),"allow a supported future landing within jump reach");
   plank.transform.position+=Vector3.up*10;Physics.SyncTransforms();
   Check(!BotMovingFooting.CanLand(origin+Vector3.up*1.05f,support,target,18.75f,5,38,72),"reject a plank above the jump apex");
   plank.transform.position-=Vector3.up*10;Physics.SyncTransforms();
   Check(!BotMovingFooting.CanLand(origin+Vector3.up*1.05f,null,target,18.75f,5,38,72),"never launch without ground contact");
   target.Pos+=Vector3.right*8;
   Check(!BotMovingFooting.CanLand(origin+Vector3.up*1.05f,support,target,18.75f,5,38,72),"reject a landing outside the moving board");
   // The wait and jump share a position; the first departing edge is a Walk.
   var bot=Make("bot");bot.transform.position=origin+Vector3.up*1.05f;var brain=bot.AddComponent<RaceBotBrain>();var player=bot.AddComponent<Player>();
   typeof(RaceBotBrain).GetField("m_player",f).SetValue(brain,player);
   BotNavGraph.Node Node(string name,Vector3 pos,BotWaypoint.Action action){var w=Make(name).AddComponent<BotWaypoint>();w.action=action;return new BotNavGraph.Node{Wp=w,Pos=pos};}
   var at=Node("wait",origin+Vector3.up*.3f,BotWaypoint.Action.Wait);var jump=Node("jump",at.Pos,BotWaypoint.Action.Jump);
   var land=Node("higher landing",origin+new Vector3(0,2.3f,3),BotWaypoint.Action.Walk);
   var step=Make("higher support");step.transform.position=origin+new Vector3(0,1.9f,3);step.AddComponent<BoxCollider>().size=new Vector3(2,.2f,2);
   var path=(List<BotNavGraph.Edge>)typeof(RaceBotBrain).GetField("m_path",f).GetValue(brain);
   var walk=new BotNavGraph.Edge{From=at,To=jump,Move=BotNavGraph.Move.Walk};path.Add(walk);path.Add(new BotNavGraph.Edge{From=jump,To=land,Move=BotNavGraph.Move.Jump});Physics.SyncTransforms();
   Check((bool)typeof(RaceBotBrain).GetMethod("FootingReady",f).Invoke(brain,new object[]{at,walk}),"Wait -> Jump recognizes the jump before testing its landing");
   var input=bot.AddComponent<AIPlayerInputManager>();typeof(RaceBotBrain).GetField("m_input",f).SetValue(brain,input);
   input.SetMovementImmediately(Vector3.forward);Check(input.GetMovementDirection()==Vector3.forward,"timed take-off input is immediate");
   typeof(Player).GetProperty("isGrounded").SetValue(player,true);player.lateralVelocity=Vector3.forward*3;
   typeof(RaceBotBrain).GetField("m_waiting",f).SetValue(brain,true);
   typeof(RaceBotBrain).GetMethod("Drive",f).Invoke(brain,new object[]{Vector3.zero,0f,false});
   Check(input.GetMovementDirection()==Vector3.zero&&player.lateralVelocity==Vector3.zero,"gate stops residual smoothed input and momentum");
   return new {passed=checks.Count,checks};
  }
  finally{Object.DestroyImmediate(root);BotMotionPredictor.Clear();EditorSceneManager.CloseScene(scene,true);if(previous.IsValid()&&previous.isLoaded)UnityEngine.SceneManagement.SceneManager.SetActiveScene(previous);}
 }
}
