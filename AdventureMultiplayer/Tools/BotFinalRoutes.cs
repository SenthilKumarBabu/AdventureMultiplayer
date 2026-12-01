using System.Linq;
using AdventureMultiplayer;
using UnityEngine;
using UnityEditor;
using Object=UnityEngine.Object;
public static class BotFinalRoutes
{
 public static object Apply()
 {
  if(Application.isPlaying)throw new System.Exception("Edit Mode required");
  var routes=Object.FindObjectsByType<BotRoute>(FindObjectsSortMode.None).OrderBy(r=>r.name).ToArray();
  if(routes.Length!=3)throw new System.Exception("Expected three routes");
  var ground=Object.FindObjectsByType<Collider>(FindObjectsSortMode.None).Single(c=>c.name=="land_006"&&c.bounds.center.z>50&&c.bounds.center.z<65);
  var edits=new System.Collections.Generic.List<(BotWaypoint w,Vector3 p,BotWaypoint.Action action)>();
  var lanes=new[]{-6.25f,.95f,8.25f};
  foreach(var pair in routes.Select((r,i)=>(r,i)))
  {
   var points=pair.r.Points.Where(w=>w.transform.position.z>=40.79f&&w.transform.position.z<=74.56f).ToArray();
   float exitX=points.Last().transform.position.x;
   foreach(var w in points)
   {
    var p=w.transform.position;float z=p.z;
    float x=z<45.3f?Mathf.Lerp(.95f,lanes[pair.i],Mathf.SmoothStep(0,1,(z-40.8f)/4.5f)):
     z>67.05f?Mathf.Lerp(lanes[pair.i],exitX,Mathf.SmoothStep(0,1,(z-67.05f)/7.5f)):lanes[pair.i];
    p=new Vector3(x,0,z);
    if(!ground.Raycast(new Ray(p+Vector3.up*30,Vector3.down),out var hit,40)||hit.normal.y<.6f)throw new System.Exception("Missing safe island ground at "+p);
    p.y=hit.point.y+.3f;
    var action=BotWaypoint.Action.Walk;
    if(pair.i==1?(Mathf.Abs(z-44.55f)<.05f||Mathf.Abs(z-59.55f)<.05f):w.action==BotWaypoint.Action.Wait)action=BotWaypoint.Action.Wait;
    edits.Add((w,p,action));
   }
  }
  // Check every connecting chord before touching the scene.
  foreach(var pair in routes.Select((r,i)=>(r,i)))
  {
   var points=edits.Where(e=>e.w.GetComponentInParent<BotRoute>()==pair.r).ToArray();
   for(int i=1;i<points.Length;i++)
   {
    var a=points[i-1].p;var b=points[i].p;int n=Mathf.CeilToInt(Vector3.Distance(a,b)/.3f);
    for(int j=0;j<=n;j++)foreach(float side in new[]{-.45f,0f,.45f})
    {
     var p=Vector3.Lerp(a,b,j/(float)n)+Vector3.right*side;
     if(!ground.Raycast(new Ray(p+Vector3.up*3,Vector3.down),out var h,6)||h.normal.y<.6f||Mathf.Abs(h.point.y+.3f-p.y)>.6f)throw new System.Exception("Unsupported route corridor "+p);
    }
   }
  }
  var scene=routes[0].gameObject.scene;string backup="Temp/before-three-final-routes-"+System.DateTime.UtcNow.ToString("yyyyMMdd-HHmmss")+".unity";
  UnityEditor.SceneManagement.EditorSceneManager.SaveScene(scene,backup,true);
  foreach(var e in edits)
  {
   Undo.RecordObject(e.w.transform,"Separate final island routes");Undo.RecordObject(e.w,"Separate final island routes");
   e.w.transform.position=e.p;e.w.action=e.action;e.w.laneWidth=.4f;
   if(e.action==BotWaypoint.Action.Wait)e.w.waitFor=BotWaypoint.WaitFor.HazardClear;
   EditorUtility.SetDirty(e.w);EditorUtility.SetDirty(e.w.transform);
  }
  UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(scene);
  if(!UnityEditor.SceneManagement.EditorSceneManager.SaveScene(scene))throw new System.Exception("Scene save failed");
  return new{changed=edits.Count,lanes,backup};
 }
 public static object Inspect()
 {
  var result=new {
   routes=Object.FindObjectsByType<BotRoute>(FindObjectsSortMode.None).OrderBy(r=>r.name).Select(r=>new {r.name,points=r.Points.Select((w,i)=>new {i,w.name,p=w.transform.position.ToString("F2"),action=w.action.ToString()}).Where(w=>r.Points[w.i].transform.position.z>40&&r.Points[w.i].transform.position.z<90).ToArray()}).ToArray(),
   colliders=Object.FindObjectsByType<Collider>(FindObjectsSortMode.None).Where(c=>!c.isTrigger&&c.bounds.center.z>41&&c.bounds.center.z<90).Select(c=>new {c.name,pos=c.transform.position.ToString("F2"),bounds=c.bounds.ToString("F2"),hazard=BotWorld.IsHazard(c),components=c.GetComponents<Component>().Select(x=>x.GetType().Name).ToArray()}).ToArray()};
  System.IO.File.WriteAllText("Temp/final-route-inspection.json",Newtonsoft.Json.JsonConvert.SerializeObject(result,Newtonsoft.Json.Formatting.Indented));return result;
 }
}
