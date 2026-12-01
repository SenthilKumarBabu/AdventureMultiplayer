using System;
using System.Linq;
using AdventureMultiplayer;
using PLAYERTWO.PlatformerProject;
using UnityEditor;
using UnityEngine;
using Object=UnityEngine.Object;
public static class BotRingRotationChecks
{
 public static object Run()
 {
  var previous=UnityEngine.SceneManagement.SceneManager.GetActiveScene();
  const string scenePath="Assets/RC/Scenes/DeathRunL1.unity";
  bool opened=!Application.isPlaying&&!UnityEngine.SceneManagement.SceneManager.GetSceneByPath(scenePath).isLoaded;
  if(opened)UnityEditor.SceneManagement.EditorSceneManager.OpenScene(scenePath,UnityEditor.SceneManagement.OpenSceneMode.Additive);
  var ring=Object.FindObjectsByType<Collider>(FindObjectsSortMode.None).Single(c=>c.name=="spinner_blade");
  if(!BotRotatingLogPlanner.Handles(ring))throw new Exception("Ring profile is not active");
  var ground=Object.FindObjectsByType<Collider>(FindObjectsSortMode.None).Single(c=>c.name=="land_001"&&c.bounds.min.z< -26&&c.bounds.max.z>3);
  var platform=ring.GetComponent<BotHazardShape>().RaisedSupport;
  var stats=AssetDatabase.FindAssets("t:PlayerStats",new[]{"Assets/RC/Stats"}).Select(g=>AssetDatabase.LoadAssetAtPath<PlayerStats>(AssetDatabase.GUIDToAssetPath(g))).ToArray();
  var saved=ring.transform.rotation;var rows=new System.Collections.Generic.List<object>();
  var counts=new int[3];float maxStep=0;
  var watch=System.Diagnostics.Stopwatch.StartNew();
  try
  {
   foreach(var s in stats)
   foreach(float x in new[]{-.55f,1.7f})
   foreach(float z in new[]{-18f,-17.2f,-16.4f,-15.6f})
   for(int angle=0;angle<360;angle+=45)
   {
    ring.transform.rotation=Quaternion.Euler(0,angle,0);Physics.SyncTransforms();
    var ray=new Ray(new Vector3(x,12,z),Vector3.down);
    if(!ground.Raycast(ray,out var a,12))throw new Exception("No ground");
    float y=a.point.y;
    if(platform.Raycast(ray,out var b,12)&&b.normal.y>=.65f)y=Mathf.Max(y,b.point.y);
    float speed=s.canRun&&s.canRunOnAir?Mathf.Max(s.topSpeed,s.runningTopSpeed):s.topSpeed;
    var decision=BotRotatingLogPlanner.Evaluate(new Vector3(x,y+1.05f,z),Vector3.forward,speed,s.maxJumpHeight,s.gravity,s.fallGravity,new Collider[]{ring},out var landing,0,s.airAcceleration);
    counts[(int)decision]++;
    if(decision==BotRotatingLogPlanner.Decision.Jump)maxStep=Mathf.Max(maxStep,landing.y-1.05f-y);
    rows.Add(new {character=s.name,x,z,angle,decision=decision.ToString(),landing=landing.ToString()});
   }
   watch.Stop();
   System.IO.File.WriteAllText("Temp/ring-rotation-check.json",Newtonsoft.Json.JsonConvert.SerializeObject(new {counts,maxStep,rows},Newtonsoft.Json.Formatting.Indented));
   if(counts[1]==0)throw new Exception("No safe ring jump was found");
   return new {samples=rows.Count,walk=counts[0],jump=counts[1],wait=counts[2],maxStep,millisecondsPerCheck=watch.Elapsed.TotalMilliseconds/rows.Count};
  }
  finally
  {
   ring.transform.rotation=saved;Physics.SyncTransforms();
   if(opened)UnityEditor.SceneManagement.EditorSceneManager.CloseScene(UnityEngine.SceneManagement.SceneManager.GetSceneByPath(scenePath),true);
   if(previous.IsValid()&&previous.isLoaded)UnityEngine.SceneManagement.SceneManager.SetActiveScene(previous);
  }
 }
}
