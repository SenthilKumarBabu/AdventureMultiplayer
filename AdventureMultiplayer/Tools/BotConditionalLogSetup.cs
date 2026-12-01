using System;
using System.Linq;
using AdventureMultiplayer;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object=UnityEngine.Object;
public static class BotConditionalLogSetup
{
 public static object Run()
 {
  if(Application.isPlaying)throw new Exception("Edit Mode required");
  const string path="Assets/RC/Scenes/DeathRunL1.unity",prefab="Assets/RC/Prefabs/Obstacles/rotating_log.prefab";
  var scene=SceneManager.GetSceneByPath(path);
  if(!scene.IsValid()||!scene.isLoaded)scene=EditorSceneManager.OpenScene(path,OpenSceneMode.Additive);
  string backup="Temp/before-conditional-log-"+DateTime.UtcNow.ToString("yyyyMMdd-HHmmss");
  System.IO.File.Copy(path,backup+".unity");System.IO.File.Copy(prefab,backup+".prefab");
  var root=PrefabUtility.LoadPrefabContents(prefab);int triangles=0;
  try
  {
   foreach(var c in root.GetComponentsInChildren<MeshCollider>())
   {
    var shape=c.GetComponent<BotHazardShape>()??c.gameObject.AddComponent<BotHazardShape>();
    var so=new SerializedObject(shape);var vertices=c.sharedMesh.vertices;var indices=c.sharedMesh.triangles;
    var v=so.FindProperty("vertices");v.arraySize=vertices.Length;
    for(int i=0;i<vertices.Length;i++)v.GetArrayElementAtIndex(i).vector3Value=vertices[i];
    var t=so.FindProperty("triangles");t.arraySize=indices.Length;
    for(int i=0;i<indices.Length;i++)t.GetArrayElementAtIndex(i).intValue=indices[i];
    so.ApplyModifiedPropertiesWithoutUndo();triangles+=indices.Length/3;
   }
   PrefabUtility.SaveAsPrefabAsset(root,prefab);
  }
  finally{PrefabUtility.UnloadPrefabContents(root);}
  var routes=Object.FindObjectsByType<BotRoute>(FindObjectsSortMode.None).Where(r=>r.gameObject.scene==scene).ToArray();
  var middle=routes.Single(r=>r.name=="BotRoute_B");
  string Fingerprint()=>string.Join("|",middle.GetComponentsInChildren<BotWaypoint>().Select(w=>EditorJsonUtility.ToJson(w)+w.transform.position.ToString("F5")));
  var before=Fingerprint();int changed=0;
  var land=Object.FindObjectsByType<Collider>(FindObjectsSortMode.None).Single(c=>c.name=="land_002"&&c.bounds.min.z< -56&&c.bounds.max.z> -36&&c.bounds.max.y>5);
  foreach(var r in routes.Where(r=>r!=middle))
  {
   var points=r.GetComponentsInChildren<BotWaypoint>();
   var start=points.SingleOrDefault(w=>w.name=="SideLog_Takeoff");
   if(start==null)continue;
   var end=points.Single(w=>w.name=="SideLog_Landing");int index=start.transform.GetSiblingIndex()+1;
   Vector3 a=start.transform.position,b=end.transform.position;
   int steps=Mathf.CeilToInt(Vector3.Distance(a,b)/.75f);
   for(int i=1;i<steps;i++)
   {
    Vector3 p=Vector3.Lerp(a,b,i/(float)steps);
    if(!land.Raycast(new Ray(p+Vector3.up*3,Vector3.down),out var h,6)||h.normal.y<.65f)throw new Exception("Unsupported walk point");
    var go=new GameObject("RotatingLog_Walk");Undo.RegisterCreatedObjectUndo(go,"Conditional log route");
    go.transform.SetParent(r.transform);go.transform.SetSiblingIndex(index++);go.transform.position=h.point+Vector3.up*.3f;
    var w=Undo.AddComponent<BotWaypoint>(go);w.radius=.6f;w.laneWidth=.4f;
   }
   Undo.RecordObject(start,"Remove fixed log jump");start.action=BotWaypoint.Action.Walk;start.radius=.6f;start.laneWidth=.4f;
   Undo.RecordObject(start.gameObject,"Name log approach");start.name="RotatingLog_Approach";
   Undo.RecordObject(end.gameObject,"Name log exit");end.name="RotatingLog_Exit";
   typeof(BotRoute).GetField("m_points",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).SetValue(r,null);changed++;
  }
  if(before!=Fingerprint())throw new Exception("Middle route changed");
  EditorSceneManager.MarkSceneDirty(scene);if(!EditorSceneManager.SaveScene(scene))throw new Exception("Save failed");
  return new {changed,triangles,middleUnchanged=true,backup};
 }
}
