using System;
using System.Linq;
using AdventureMultiplayer;
using PLAYERTWO.PlatformerProject;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object=UnityEngine.Object;
public static class BotSideLogJumps
{
 public static object Preview()=>Run(false);
 public static object Apply()=>Run(true);
 static object Run(bool apply)
 {
  if(Application.isPlaying)throw new Exception("Edit mode required");
  const string path="Assets/RC/Scenes/DeathRunL1.unity";
  var scene=SceneManager.GetSceneByPath(path);
  if(!scene.IsValid()||!scene.isLoaded)throw new Exception("Open DeathRunL1 first");
  var routes=Object.FindObjectsByType<BotRoute>(FindObjectsSortMode.None).Where(r=>r.gameObject.scene==scene).ToArray();
  var middle=routes.Single(r=>r.name=="BotRoute_B");
  string Fingerprint()=>string.Join("|",middle.GetComponentsInChildren<BotWaypoint>().Select(w=>EditorJsonUtility.ToJson(w)+w.transform.position.ToString("F5")));
  var before=Fingerprint();
  var stats=AssetDatabase.FindAssets("t:PlayerStats",new[]{"Assets/RC/Stats"}).Select(g=>AssetDatabase.LoadAssetAtPath<PlayerStats>(AssetDatabase.GUIDToAssetPath(g))).ToArray();
  var checks=new System.Collections.Generic.List<object>();
  var plans=new System.Collections.Generic.List<(BotRoute route,BotWaypoint from,BotWaypoint to,BotWaypoint[] remove)>();
  foreach(var spec in new[]{(name:"BotRoute_A",start:-50.7f,end:-46.95f),(name:"BotRoute_C",start:-41.7f,end:-38.7f)})
  {
   var route=routes.Single(r=>r.name==spec.name);var points=route.GetComponentsInChildren<BotWaypoint>();
   var from=points.Single(w=>Mathf.Abs(w.transform.position.z-spec.start)<.05f);
   var to=points.Single(w=>Mathf.Abs(w.transform.position.z-spec.end)<.05f);
   int a=Array.IndexOf(points,from),b=Array.IndexOf(points,to);
   var remove=points.Skip(a+1).Take(b-a-1).ToArray();
   if(b<=a||remove.Any(w=>w.action!=BotWaypoint.Action.Walk))throw new Exception("Unexpected required action in "+spec.name);
   float distance=BotNavGraph.Flat(to.transform.position-from.transform.position).magnitude;
   foreach(var s in stats)
   {
    float dy=to.transform.position.y-from.transform.position.y,peak=s.maxJumpHeight*s.maxJumpHeight/(2*s.gravity);
    float speed=s.canRun&&s.canRunOnAir?Mathf.Max(s.topSpeed,s.runningTopSpeed):s.topSpeed;
    float reach=dy>peak*.9f?0:speed*(s.maxJumpHeight/s.gravity+Mathf.Sqrt(2*(peak-dy)/s.fallGravity))*.9f;
    if(distance>reach)throw new Exception($"{spec.name} exceeds {s.name} jump reach: {distance:F2} > {reach:F2}");
    checks.Add(new {route=spec.name,character=s.name,distance,reach});
   }
   if(!BotWorld.TryGetGround(from.transform.position,1f,out var floorA)||!BotWorld.TryGetGround(to.transform.position,1f,out var floorB)||
    floorA.normal.y<.65f||floorB.normal.y<.65f||BotWorld.IsHazard(floorA.collider)||BotWorld.IsHazard(floorB.collider))throw new Exception("Unsupported takeoff or landing");
   plans.Add((route,from,to,remove));
  }
  string backup=null;
  if(apply)
  {
   backup="Temp/DeathRunL1-before-side-jumps-"+DateTime.UtcNow.ToString("yyyyMMdd-HHmmss")+".unity";
   System.IO.File.Copy(path,backup);
   foreach(var p in plans)
   {
    foreach(var w in p.remove)Undo.DestroyObjectImmediate(w.gameObject);
    Undo.RecordObject(p.from,"Jump over side log");p.from.action=BotWaypoint.Action.Jump;p.from.radius=.3f;p.from.laneWidth=0f;
    Undo.RecordObject(p.from.gameObject,"Name side log jump");p.from.name="SideLog_Takeoff";
    Undo.RecordObject(p.to,"Land after side log");p.to.radius=.4f;p.to.laneWidth=0f;
    Undo.RecordObject(p.to.gameObject,"Name side log landing");p.to.name="SideLog_Landing";
    typeof(BotRoute).GetField("m_points",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance).SetValue(p.route,null);
   }
   if(before!=Fingerprint())throw new Exception("Middle route changed");
   EditorSceneManager.MarkSceneDirty(scene);if(!EditorSceneManager.SaveScene(scene))throw new Exception("Save failed");
  }
  return new {applied=apply,backup,middleUnchanged=before==Fingerprint(),checks};
 }
}
