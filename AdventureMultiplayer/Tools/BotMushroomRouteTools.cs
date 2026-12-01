using System;
using System.Collections.Generic;
using System.Linq;
using AdventureMultiplayer;
using Newtonsoft.Json;
using PLAYERTWO.PlatformerProject;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object=UnityEngine.Object;

public static class BotMushroomRouteTools
{
 private sealed class P
 {
  public BotWaypoint Original;
  public Vector3 Pos;
  public BotWaypoint.Action Action;
  public float Radius=.45f,Lane;
  public Collider Surface;
 }
 public static object Preview()=>Run(false);
 public static object Apply()=>Run(true);
 private static object Run(bool apply)
 {
  if(Application.isPlaying)throw new Exception("Edit Mode required.");
  var scene=SceneManager.GetActiveScene();
  if(scene.path!="Assets/RC/Scenes/DeathRunL1.unity")throw new Exception("Expected DeathRunL1.");
  Physics.SyncTransforms();
  var cols=Object.FindObjectsByType<Collider>(FindObjectsSortMode.None).Where(c=>c.enabled && !c.isTrigger && c.gameObject.scene==scene).ToArray();
  var cap=cols.Single(c=>BotWorld.IsBouncePlatform(c) && c.bounds.min.z< -63 && c.bounds.max.z> -61);
  var approach=cols.Single(c=>c.name=="land_006" && c.bounds.min.z< -104 && c.bounds.max.z> -68);
  var landing=cols.Single(c=>c.name=="land_002" && c.bounds.min.z< -56 && c.bounds.max.z> -36 && c.bounds.max.y>5);
  P On(Collider floor,float x,float z,BotWaypoint.Action action=BotWaypoint.Action.Walk)
  {
   if(!floor.Raycast(new Ray(new Vector3(x,25,z),Vector3.down),out var hit,40) || hit.normal.y<.65f)
    throw new Exception($"No safe {floor.name} surface at {x}, {z}");
   return new P{Pos=hit.point+Vector3.up*.3f,Action=action,Surface=floor};
  }
  P Keep(BotWaypoint w)=>new P{Original=w,Pos=w.transform.position,Action=w.action,Radius=w.radius,Lane=w.laneWidth,Surface=w.bounceSurface};
  var stats=AssetDatabase.FindAssets("t:PlayerStats",new[]{"Assets/RC/Stats"}).Select(g=>AssetDatabase.LoadAssetAtPath<PlayerStats>(AssetDatabase.GUIDToAssetPath(g))).ToArray();
  var routes=Object.FindObjectsByType<BotRoute>(FindObjectsInactive.Include,FindObjectsSortMode.None).Where(r=>r.gameObject.scene==scene).OrderBy(r=>r.name).ToArray();
  if(routes.Length!=3)throw new Exception("Expected three routes.");
  var plans=new Dictionary<BotRoute,List<P>>();var issues=new List<string>();var jumps=new List<object>();
  int samples=0;
  foreach(var route in routes)
  {
   var old=route.GetComponentsInChildren<BotWaypoint>(true);
   int start=Array.FindIndex(old,w=>Mathf.Abs(w.transform.position.z+75.8f)<.1f);
   int join=Array.FindIndex(old,start+1,w=>Mathf.Abs(w.transform.position.z+50.7f)<.1f);
   if(start<0 || join<0)throw new Exception("Missing crossing anchors for "+route.name);
   if(old.Skip(start+1).Take(join-start-1).Any(w=>w.action==BotWaypoint.Action.Wait))throw new Exception("Refusing to remove a wait.");
   // One shared crossing: jump directly from the approach island to the cap.
   var takeoff=On(approach,.4f,-67.75f,BotWaypoint.Action.Jump);
   var capEntry=On(cap,.5f,-64.075f);
   var bounce=On(cap,.54f,-62f,BotWaypoint.Action.Bounce);
   var far=On(landing,.54f,-55.2f);
   var part=new List<P>();
   for(float z=-74.8f;z< -68;z+=1)
   {
    float t=Mathf.InverseLerp(-75.8f,-67.95f,z);t=t*t*(3-2*t);
    part.Add(On(approach,Mathf.Lerp(old[start].transform.position.x,takeoff.Pos.x,t),z));
   }
   part.Add(takeoff);
   part.Add(capEntry);part.Add(bounce);part.Add(far);
   for(float z=-54.4f;z< -51;z+=1.2f)
   {
    float t=Mathf.InverseLerp(far.Pos.z,old[join].transform.position.z,z);t=t*t*(3-2*t);
    part.Add(On(landing,Mathf.Lerp(far.Pos.x,old[join].transform.position.x,t),z));
   }
   var check=new List<P>{Keep(old[start])};check.AddRange(part);check.Add(Keep(old[join]));
   for(int i=0;i+1<check.Count;i++)
   {
    var p=check[i];var q=check[i+1];float distance=BotNavGraph.Flat(q.Pos-p.Pos).magnitude;
    if(p.Action==BotWaypoint.Action.Jump || p.Action==BotWaypoint.Action.Bounce)
    {
     float smallest=float.MaxValue;
     foreach(var s in stats)
     {
      float v=p.Action==BotWaypoint.Action.Bounce?BotWorld.BounceForce(cap):s.maxJumpHeight;
      float peak=v*v/(2*s.gravity),dy=q.Pos.y-p.Pos.y;
      float speed=s.canRun && s.canRunOnAir?Mathf.Max(s.topSpeed,s.runningTopSpeed):s.topSpeed;
      float reach=dy>peak*.9f?0:speed*(v/s.gravity+Mathf.Sqrt(2*(peak-dy)/s.fallGravity))*.9f;
      smallest=Mathf.Min(smallest,reach);
      if(distance>reach)issues.Add($"{route.name} {p.Action}: {distance:F2}m exceeds {s.name} {reach:F2}m");
     }
     jumps.Add(new {route=route.name,action=p.Action.ToString(),distance,minCharacterReach=smallest});
     continue;
    }
    int steps=Mathf.Max(1,Mathf.CeilToInt(distance/.25f));
    for(int k=0;k<=steps;k++)
    {
     samples++;var pos=Vector3.Lerp(p.Pos,q.Pos,k/(float)steps);var floor=p.Surface!=null?p.Surface:q.Surface;
     if(!floor.Raycast(new Ray(pos+Vector3.up*.4f,Vector3.down),out var hit,1.2f) || hit.normal.y<.65f)
     {issues.Add(route.name+" unsupported walk at "+pos);break;}
     foreach(var col in Physics.OverlapCapsule(pos+Vector3.up*.55f,pos+Vector3.up*1.4f,.3f,Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore))
     {
      if(BotWorld.IsHazard(col) || BotWorld.IsRideablePlatform(col))continue;
      if(col.ClosestPoint(pos+Vector3.up*.85f).y<=pos.y+.3f)continue;
      issues.Add($"{route.name} blocked by {col.name} at {pos:F2}");break;
     }
    }
   }
   // The launch detector is a sphere above the cap: the racer's lower capsule must reach it.
   var pad=cap.GetComponent<JumpingPlatform>();
   if(pad!=null)
   {
    float radius=new SerializedObject(pad).FindProperty("detectionRadius").floatValue;
    Vector3 top=cap.bounds.center+Vector3.up*(cap.bounds.extents.y+.1f);
    Vector3 feet=bounce.Pos-Vector3.up*.3f;
    Vector3 capsuleBottom=feet+Vector3.up*.3f;
    if(Vector3.Distance(top,capsuleBottom)>radius+.3f)issues.Add(route.name+" cap target is outside launch detection");
   }
   var plan=old.Take(start+1).Select(Keep).ToList();plan.AddRange(part);plan.AddRange(old.Skip(join).Select(Keep));plans.Add(route,plan);
  }
  var summary=plans.Select(pair=>new {route=pair.Key.name,before=pair.Key.GetComponentsInChildren<BotWaypoint>(true).Length,after=pair.Value.Count}).ToArray();
  System.IO.File.WriteAllText("Temp/BotMushroomPlan.json",JsonConvert.SerializeObject(new {summary,issues,jumps,samples,
   routes=plans.Select(pair=>new {name=pair.Key.name,points=pair.Value.Select(p=>new {x=p.Pos.x,y=p.Pos.y,z=p.Pos.z,action=p.Action.ToString()})})},Formatting.Indented));
  if(!apply || issues.Count>0)return new {applied=false,summary,issues,jumps,samples};
  Undo.IncrementCurrentGroup();int group=Undo.GetCurrentGroup();Undo.SetCurrentGroupName("Prioritize Mushroom Bounce Crossing");
  try
  {
   foreach(var pair in plans)
   {
    var keep=new HashSet<BotWaypoint>(pair.Value.Where(p=>p.Original!=null).Select(p=>p.Original));
    foreach(var w in pair.Key.GetComponentsInChildren<BotWaypoint>(true))if(!keep.Contains(w))Undo.DestroyObjectImmediate(w.gameObject);
    for(int i=0;i<pair.Value.Count;i++)
    {
     var p=pair.Value[i];var w=p.Original!=null?p.Original:BotRouteTools.CreateWaypoint(pair.Key.transform,p.Pos);
     Undo.RecordObject(w.transform,"Place Mushroom Crossing");w.transform.position=p.Pos;w.transform.SetSiblingIndex(i);
     Undo.RecordObject(w,"Set Bounce Target");w.action=p.Action;w.radius=p.Radius;w.laneWidth=p.Lane;
     if(p.Action==BotWaypoint.Action.Bounce)w.bounceSurface=cap;
     Undo.RecordObject(w.gameObject,"Name Crossing Waypoint");w.name=$"WP_{i:00}_{w.action}";
    }
   }
   EditorSceneManager.MarkSceneDirty(scene);
  }
  catch{Undo.RevertAllDownToGroup(group);throw;}
  finally{Undo.CollapseUndoOperations(group);}
  return new {applied=true,summary,issues,jumps,samples};
 }
}





