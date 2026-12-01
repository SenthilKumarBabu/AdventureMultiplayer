using System;
using System.Collections.Generic;
using System.Linq;
using AdventureMultiplayer;
using Newtonsoft.Json;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object=UnityEngine.Object;

public static class BotLogJoinTools
{
 public static object Inspect()
 {
  var view=SceneView.lastActiveSceneView;
  return new {pivot=view==null?"none":view.pivot.ToString("F2"),size=view==null?0:view.size,
    selected=Selection.gameObjects.Select(g=>new {g.name,pos=g.transform.position.ToString("F2")}).ToArray()};
 }
 public static object Probe()
 {
  Physics.SyncTransforms();var rows=new List<object>();
  for(float z=-29;z<=-24;z+=.1f)
  foreach(float x in new[]{-.55f,.2f,.4f,.6f})
  {
   var hits=Physics.RaycastAll(new Vector3(x,10,z),Vector3.down,8,Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore)
      .Where(h=>h.collider.name.StartsWith("log_001") || (h.collider.name=="land_001" && h.collider.bounds.min.z> -28))
      .OrderBy(h=>h.distance).Select(h=>new {name=h.collider.name,y=h.point.y,normal=h.normal.y}).ToArray();
   rows.Add(new {x,z,hits});
  }
  System.IO.File.WriteAllText("Temp/BotLogJoinProbe.json",JsonConvert.SerializeObject(rows));return "Temp/BotLogJoinProbe.json";
 }
 private sealed class P
 {
  public BotWaypoint Original;
  public Vector3 Pos;
  public BotWaypoint.Action Action;
  public float Radius=.4f,Lane;
 }
 public static object Preview()=>Repair(false);
 public static object Apply()=>Repair(true);
 private static object Repair(bool apply)
 {
  if(Application.isPlaying)throw new Exception("Edit Mode required.");
  var scene=SceneManager.GetActiveScene();
  if(scene.path!="Assets/RC/Scenes/DeathRunL1.unity")throw new Exception("Expected DeathRunL1.");
  Physics.SyncTransforms();
  var logs=Object.FindObjectsByType<Collider>(FindObjectsSortMode.None).Where(c=>c.enabled && !c.isTrigger &&
    c.gameObject.scene==scene && c.name.StartsWith("log_001") && c.bounds.min.z> -37 && c.bounds.max.z< -26).ToArray();
  var land=Object.FindObjectsByType<Collider>(FindObjectsSortMode.None).Single(c=>c.enabled && c.gameObject.scene==scene &&
    c.name=="land_001" && c.bounds.min.z> -28 && c.bounds.min.z< -26 && c.bounds.max.z>3);
  var floors=logs.Concat(new[]{land}).ToArray();
  Vector3 On(float x,float z)
  {
   float top=float.MinValue;
   foreach(var c in floors)
    if(c.Raycast(new Ray(new Vector3(x,10,z),Vector3.down),out var hit,8) && hit.normal.y>.65f)
     top=Mathf.Max(top,hit.point.y);
   if(top==float.MinValue)throw new Exception($"No level footing at {x}, {z}");
   return new Vector3(x,top+.3f,z);
  }
  P Keep(BotWaypoint w)=>new P{Original=w,Pos=w.transform.position,Action=w.action,Radius=w.radius,Lane=w.laneWidth};
  var routes=Object.FindObjectsByType<BotRoute>(FindObjectsInactive.Include,FindObjectsSortMode.None).Where(r=>r.gameObject.scene==scene).OrderBy(r=>r.name).ToArray();
  if(routes.Length!=3)throw new Exception("Expected three routes.");
  var plans=new Dictionary<BotRoute,List<P>>();var issues=new List<string>();int samples=0;
  foreach(var route in routes)
  {
   var old=route.GetComponentsInChildren<BotWaypoint>(true);
   int start=Array.FindIndex(old,w=>Mathf.Abs(w.transform.position.z+31.95f)<.1f);
   int gate=Array.FindIndex(old,start+1,w=>w.action==BotWaypoint.Action.Wait && Mathf.Abs(w.transform.position.z+17.7f)<.1f);
   if(start<1 || gate<0)throw new Exception("Missing log exit anchors in "+route.name);
   if(old.Skip(start).Take(gate-start).Any(w=>w.action!=BotWaypoint.Action.Walk && w.action!=BotWaypoint.Action.Careful))
    throw new Exception("Required action within log join.");
   var part=new List<P>();
   // Each log crest is a supported target; the old scan put targets on steep round faces.
   var crests=logs.Select(c=>c.bounds.center.z).Where(z=>z> -31.8f && z< -26.4f).OrderBy(z=>z).ToArray();
   foreach(float z in new[]{-31.95f}.Concat(crests).Concat(new[]{-26.2f,-25.4f,-24.5f}))
    part.Add(new P{Pos=On(.4f,z),Action=z< -24.6f?BotWaypoint.Action.Careful:BotWaypoint.Action.Walk});
   for(float z=-23.4f;z< -18;z+=1.1f)
   {
    float t=Mathf.InverseLerp(-24.5f,old[gate].transform.position.z,z);t=t*t*(3-2*t);
    part.Add(new P{Pos=On(Mathf.Lerp(.4f,old[gate].transform.position.x,t),z),Action=BotWaypoint.Action.Walk,Radius=.6f,Lane=.4f});
   }
   var prefix=old.Take(start).Select(Keep).ToList();
   // Tighten the approach to the precise exit so arrival radii cannot cut the corner.
   prefix.Last().Radius=.45f;prefix.Last().Lane=0;
   var check=new List<P>{prefix.Last()};check.AddRange(part);check.Add(Keep(old[gate]));
   for(int i=0;i+1<check.Count;i++)
   {
    var a=check[i];var b=check[i+1];Vector3 delta=BotNavGraph.Flat(b.Pos-a.Pos);
    int steps=Mathf.Max(1,Mathf.CeilToInt(delta.magnitude/.15f));
    for(int k=0;k<=steps;k++)
    {
     Vector3 p=Vector3.Lerp(a.Pos,b.Pos,k/(float)steps);Vector3 side=Vector3.Cross(Vector3.up,delta.normalized);
     foreach(float offset in new[]{-b.Lane*.5f,0,b.Lane*.5f})
     {
      samples++;Vector3 q=p+side*offset;
      bool Supported(Vector3 at)=>Physics.RaycastAll(at+Vector3.up*.45f,Vector3.down,1.2f,
        Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore).Any(h=>h.normal.y>.65f && floors.Contains(h.collider));
      bool support=Supported(q);
      // The player's foot spans the short, steep seams between neighbouring round logs.
      if(!support && q.z< -26.3f) support=Supported(q+Vector3.forward*.26f) || Supported(q-Vector3.forward*.26f);
      if(!support){issues.Add($"{route.name}: unsupported join at {q:F2}");break;}
      foreach(var c in Physics.OverlapCapsule(q+Vector3.up*.55f,q+Vector3.up*1.4f,.3f,
        Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore))
      {
       if(BotWorld.IsHazard(c) || BotWorld.IsRideablePlatform(c))continue;
       if(c.ClosestPoint(q+Vector3.up*.85f).y<=q.y+.3f)continue;
       issues.Add($"{route.name}: blocked by {c.name} at {q:F2}");break;
      }
     }
    }
   }
   prefix.AddRange(part);prefix.AddRange(old.Skip(gate).Select(Keep));plans.Add(route,prefix);
  }
  var summary=plans.Select(pair=>new {route=pair.Key.name,before=pair.Key.GetComponentsInChildren<BotWaypoint>(true).Length,
    after=pair.Value.Count,straightExitX=.4f,fanOutStartsAtZ=-24.5f}).ToArray();
  System.IO.File.WriteAllText("Temp/BotLogJoinPlan.json",JsonConvert.SerializeObject(new {summary,issues,samples,
   routes=plans.Select(pair=>new {name=pair.Key.name,points=pair.Value.Select(p=>new{x=p.Pos.x,y=p.Pos.y,z=p.Pos.z,action=p.Action.ToString(),p.Radius,p.Lane})})},Formatting.Indented));
  if(!apply || issues.Count>0)return new {applied=false,summary,issues,samples};
  Undo.IncrementCurrentGroup();int group=Undo.GetCurrentGroup();Undo.SetCurrentGroupName("Straighten Log Bridge Landing");
  try
  {
   foreach(var pair in plans)
   {
    var keep=new HashSet<BotWaypoint>(pair.Value.Where(p=>p.Original!=null).Select(p=>p.Original));
    foreach(var w in pair.Key.GetComponentsInChildren<BotWaypoint>(true))if(!keep.Contains(w))Undo.DestroyObjectImmediate(w.gameObject);
    for(int i=0;i<pair.Value.Count;i++)
    {
     var p=pair.Value[i];var w=p.Original!=null?p.Original:BotRouteTools.CreateWaypoint(pair.Key.transform,p.Pos);
     Undo.RecordObject(w.transform,"Straighten Log Landing");w.transform.position=p.Pos;w.transform.SetSiblingIndex(i);
     Undo.RecordObject(w,"Hold Narrow Log Exit");w.action=p.Action;w.radius=p.Radius;w.laneWidth=p.Lane;
     Undo.RecordObject(w.gameObject,"Name Route Waypoint");w.name=$"WP_{i:00}_{w.action}";
    }
   }
   EditorSceneManager.MarkSceneDirty(scene);
  }
  catch{Undo.RevertAllDownToGroup(group);throw;}
  finally{Undo.CollapseUndoOperations(group);}
  return new {applied=true,summary,issues,samples};
 }
}
