using System;
using System.Linq;
using System.Collections.Generic;
using AdventureMultiplayer;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object=UnityEngine.Object;
public static class BotConditionalLogChecks
{
 public static object Run()
 {
  if(Application.isPlaying)throw new Exception("Edit Mode required");
  var previous=UnityEngine.SceneManagement.SceneManager.GetActiveScene();
  var scene=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Additive);
  var root=new GameObject("Conditional log fixtures");UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(root,scene);
  var checks=new List<string>();void Check(bool ok,string label){if(!ok)throw new Exception(label);checks.Add(label);}
  try
  {
   var origin=new Vector3(10000,0,10000);
   var floor=new GameObject("floor");floor.transform.SetParent(root.transform);floor.transform.position=origin-Vector3.up*.1f;
   floor.AddComponent<BoxCollider>().size=new Vector3(30,.2f,30);
   var log=GameObject.CreatePrimitive(PrimitiveType.Cube);log.transform.SetParent(root.transform);
   log.transform.position=origin+new Vector3(-2,.65f,2);log.transform.localScale=new Vector3(5,.4f,.4f);
   var collider=log.GetComponent<BoxCollider>();var knockback=log.AddComponent<ObstacleKnockback>();
   var so=new SerializedObject(knockback);so.FindProperty("obstacleType").enumValueIndex=(int)ObstacleType.RotatingLog;so.ApplyModifiedPropertiesWithoutUndo();
   var spin=log.AddComponent<ithappy.rc.RotationScript>();spin.rotationSpeed=20;
   var shape=log.AddComponent<BotHazardShape>();var mesh=log.GetComponent<MeshFilter>().sharedMesh;
   so=new SerializedObject(shape);var v=so.FindProperty("vertices");v.arraySize=mesh.vertexCount;
   for(int i=0;i<mesh.vertexCount;i++)v.GetArrayElementAtIndex(i).vector3Value=mesh.vertices[i];
   var t=so.FindProperty("triangles");t.arraySize=mesh.triangles.Length;
   for(int i=0;i<mesh.triangles.Length;i++)t.GetArrayElementAtIndex(i).intValue=mesh.triangles[i];so.ApplyModifiedPropertiesWithoutUndo();
   Physics.SyncTransforms();
   var clear=typeof(BotRotatingLogPlanner).GetMethod("Clear",System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic);
   foreach(float x in new[]{.95f,1.06f})
   {
    var feet=origin+new Vector3(x,0,2);
    bool physicalOverlap=Physics.OverlapCapsule(feet+Vector3.up*.5f,feet+Vector3.up*1.5f,.5f).Contains(collider);
    bool predictedClear=(bool)clear.Invoke(null,new object[]{feet,0f,new Collider[]{collider}});
    Check(predictedClear==!physicalOverlap,"predicted clearance matches actual player capsule at side gap "+(x-.5f));
   }
   foreach(float angle in new[]{0f,37f,90f})
   {
    log.transform.rotation=Quaternion.Euler(0,angle,0);Physics.SyncTransforms();
    foreach(var p in new[]{origin+Vector3.up*.65f,log.transform.position,origin+new Vector3(0,2,2),origin+new Vector3(3,.6f,4)})
     Check(Mathf.Abs(shape.Clearance(p)-Vector3.Distance(p,collider.ClosestPoint(p)))<.002f,"baked shape matches collider at "+angle+" / "+p);
   }
   var decisions=new List<object>();var counts=new int[3];int jumpAngle=-1,changedByDirection=0,jumpsFromRest=0;
   for(int angle=0;angle<360;angle+=10)
   {
    log.transform.rotation=Quaternion.Euler(0,angle,0);Physics.SyncTransforms();
    var decision=BotRotatingLogPlanner.Evaluate(origin+Vector3.up*1.05f,Vector3.forward,5,18.75f,38,72,new Collider[]{collider},out var landing);
    counts[(int)decision]++;decisions.Add(new {angle,decision=decision.ToString(),landing=landing.ToString()});
    if(decision==BotRotatingLogPlanner.Decision.Jump)jumpAngle=angle;
    spin.rotationSpeed=-20;
    if(BotRotatingLogPlanner.Evaluate(origin+Vector3.up*1.05f,Vector3.forward,5,18.75f,38,72,new Collider[]{collider},out _)!=decision)changedByDirection++;
    spin.rotationSpeed=20;
    if(BotRotatingLogPlanner.Evaluate(origin+Vector3.up*1.05f,Vector3.forward,5,18.75f,38,72,new Collider[]{collider},out _,0,32)==BotRotatingLogPlanner.Decision.Jump)jumpsFromRest++;
   }
   Check(counts[0]>0,"walk without jumping during clear rotations");
   Check(counts[1]>0,"jump during safely clearable rotating-log approaches");
   Check(counts[2]>0,"wait during unsafe rotating-log approaches");
   Check(changedByDirection>0,"rotation direction changes the decision at the same position");
   Check(jumpsFromRest>0,"safe jumps can be planned from rest using air acceleration");
   log.transform.rotation=Quaternion.Euler(0,jumpAngle,0);floor.GetComponent<BoxCollider>().size=new Vector3(30,.2f,3);Physics.SyncTransforms();
   Check(BotRotatingLogPlanner.Evaluate(origin+Vector3.up*1.05f,Vector3.forward,5,18.75f,38,72,new Collider[]{collider},out _)!=BotRotatingLogPlanner.Decision.Jump,"reject a jump whose landing has no ground");
   floor.GetComponent<BoxCollider>().size=new Vector3(30,.2f,30);Physics.SyncTransforms();
   log.transform.rotation=Quaternion.Euler(0,jumpAngle,0);Physics.SyncTransforms();
   Check(BotRotatingLogPlanner.Evaluate(origin+Vector3.up*1.05f,Vector3.forward,5,18.75f,38,72,new Collider[]{collider},out var safeLanding)==BotRotatingLogPlanner.Decision.Jump,"runout fixture starts with a safe jump");
   float edgeZ=safeLanding.z-origin.z+.1f;
   floor.transform.position=origin+new Vector3(0,-.1f,(edgeZ-5f)*.5f);floor.GetComponent<BoxCollider>().size=new Vector3(30,.2f,edgeZ+5f);Physics.SyncTransforms();
   Check(floor.GetComponent<Collider>().Raycast(new Ray(safeLanding+Vector3.up,Vector3.down),out _,3f),"landing itself still has ground before the runout edge");
   Check(BotRotatingLogPlanner.Evaluate(origin+Vector3.up*1.05f,Vector3.forward,5,18.75f,38,72,new Collider[]{collider},out _)!=BotRotatingLogPlanner.Decision.Jump,"reject a grounded landing whose next step runs into water");
   floor.transform.position=origin-Vector3.up*.1f;floor.GetComponent<BoxCollider>().size=new Vector3(30,.2f,30);Physics.SyncTransforms();
   var sample=decisions.Count;
   Check(BotRotatingLogPlanner.Evaluate(origin+Vector3.up*1.05f,Vector3.forward,5,18.75f,38,72,Array.Empty<Collider>(),out _)==BotRotatingLogPlanner.Decision.Walk,"no log never triggers a jump");
   int unsafeJumps=0;
   for(int angle=0;angle<360;angle+=20)
   {
    log.transform.rotation=Quaternion.Euler(0,angle,0);Physics.SyncTransforms();
    if(BotRotatingLogPlanner.Evaluate(origin+Vector3.up*1.05f,Vector3.forward,5,1,38,72,new Collider[]{collider},out _)==BotRotatingLogPlanner.Decision.Jump)unsafeJumps++;
   }
   Check(unsafeJumps==0,"insufficient jump height cannot trigger a jump into the log");
   var ledge=new GameObject("raised yellow base");ledge.transform.SetParent(root.transform);ledge.transform.position=origin+new Vector3(0,.12f,5);
   var ledgeCollider=ledge.AddComponent<BoxCollider>();ledgeCollider.size=new Vector3(10,.24f,6);
   so=new SerializedObject(shape);so.FindProperty("allowConditionalJump").boolValue=true;so.FindProperty("raisedSupport").objectReferenceValue=ledgeCollider;so.ApplyModifiedPropertiesWithoutUndo();
   int raisedJumps=0;
   for(int angle=0;angle<360;angle+=10)
   {
    log.transform.rotation=Quaternion.Euler(0,angle,0);Physics.SyncTransforms();
    if(BotRotatingLogPlanner.Evaluate(origin+Vector3.up*1.05f,Vector3.forward,5,18.75f,38,72,new Collider[]{collider},out var target)==BotRotatingLogPlanner.Decision.Jump)
    {Check(Mathf.Abs(target.y-(origin.y+1.29f))<.01f,"jump landing follows the raised base height at phase "+angle);raisedJumps++;}
   }
   Check(raisedJumps>0,"jump onto a raised base instead of waiting for alignment");
   log.transform.position=origin+new Vector3(-12,.65f,8);spin.rotationSpeed=0;
   ledge.transform.position=origin+new Vector3(0,.12f,3.33f);Physics.SyncTransforms();
   Check(BotRotatingLogPlanner.Evaluate(origin+Vector3.up*1.05f,Vector3.forward,5,18.75f,38,72,new Collider[]{collider},out _,0,32)==BotRotatingLogPlanner.Decision.Jump,
    "a bot stopped .33m before the fixed lip can jump instead of waiting forever");
   Check(BotRotatingLogPlanner.Evaluate(origin+Vector3.up*1.05f,Vector3.forward,5,1,38,72,new Collider[]{collider},out _,0,32)==BotRotatingLogPlanner.Decision.Wait,
    "a nearby lip still rejects insufficient jump height");
   Object.DestroyImmediate(ledge);so.FindProperty("raisedSupport").objectReferenceValue=null;so.ApplyModifiedPropertiesWithoutUndo();Physics.SyncTransforms();
   Object.DestroyImmediate(ledge);
   collider.enabled=false;
   var sweeper=GameObject.CreatePrimitive(PrimitiveType.Cube);sweeper.transform.SetParent(root.transform);
   sweeper.transform.position=origin+new Vector3(-2,.65f,2);sweeper.transform.localScale=new Vector3(5,.4f,.4f);
   var sweeperCollider=sweeper.GetComponent<BoxCollider>();sweeper.AddComponent<ithappy.rc.RotationScript>().rotationSpeed=20;
   Check(BotRotatingLogPlanner.Handles(sweeperCollider),"unprofiled spinning sweeper uses jump-first planning");
   int sweeperJumps=0;
   for(int angle=0;angle<360;angle+=10)
   {
    sweeper.transform.rotation=Quaternion.Euler(0,angle,0);Physics.SyncTransforms();
    if(BotRotatingLogPlanner.Evaluate(origin+Vector3.up*1.05f,Vector3.forward,5,18.75f,38,72,new Collider[]{sweeperCollider},out _,0,32)==BotRotatingLogPlanner.Decision.Jump)sweeperJumps++;
   }
   Check(sweeperJumps>0,"jump over a small spinning sweeper from rest without waiting for a walking gap");
   Object.DestroyImmediate(sweeper);collider.enabled=true;Physics.SyncTransforms();
   var watch=System.Diagnostics.Stopwatch.StartNew();
   for(int i=0;i<20;i++)BotRotatingLogPlanner.Evaluate(origin+Vector3.up*1.05f,Vector3.forward,5,18.75f,38,72,new Collider[]{collider},out _);
   watch.Stop();
   System.IO.File.WriteAllText("Temp/conditional-log-rotation-check.json",Newtonsoft.Json.JsonConvert.SerializeObject(new {checks,counts,decisions,millisecondsPerCheck=watch.Elapsed.TotalMilliseconds/20},Newtonsoft.Json.Formatting.Indented));
   return new {passed=checks.Count,walk=counts[0],jump=counts[1],wait=counts[2],millisecondsPerCheck=watch.Elapsed.TotalMilliseconds/20};
  }
  finally{Object.DestroyImmediate(root);EditorSceneManager.CloseScene(scene,true);if(previous.IsValid()&&previous.isLoaded)UnityEngine.SceneManagement.SceneManager.SetActiveScene(previous);}
 }
}
