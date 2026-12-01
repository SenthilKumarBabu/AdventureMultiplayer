using System;
using System.Linq;
using AdventureMultiplayer;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object=UnityEngine.Object;
public static class BotPlankSetup
{
 public static object Run()
 {
  if(Application.isPlaying)throw new Exception("Edit Mode required");
  const string prefab="Assets/RC/Prefabs/Obstacles/pendulum.prefab",path="Assets/RC/Scenes/DeathRunL1.unity";
  var scene=SceneManager.GetSceneByPath(path);if(!scene.IsValid()||!scene.isLoaded)throw new Exception("Load DeathRunL1 first");
  string backup="Temp/before-plank-footing-"+DateTime.UtcNow.ToString("yyyyMMdd-HHmmss");
  System.IO.File.Copy(prefab,backup+".prefab");System.IO.File.Copy(path,backup+".unity");
  EditorSceneManager.SaveScene(scene,backup+".working.unity",true);
  var root=PrefabUtility.LoadPrefabContents(prefab);int added=0;
  try
  {
   foreach(var source in root.GetComponentsInChildren<ithappy.OscillateRotation>())
   {
    var adapter=source.GetComponent<BotPlankMotion>()??source.gameObject.AddComponent<BotPlankMotion>();
    var so=new SerializedObject(adapter);so.FindProperty("source").objectReferenceValue=source;so.ApplyModifiedPropertiesWithoutUndo();added++;
    var platform=new SerializedObject(source.GetComponent<DynamicPlatform>());platform.FindProperty("rotateRiders").boolValue=true;platform.ApplyModifiedPropertiesWithoutUndo();
    // Decorative slat bevels are unsuitable ground normals for the controller.
    // Keep the visible mesh and give the whole deck a continuous surface.
    var mesh=source.GetComponent<MeshCollider>();
    if(mesh!=null)
    {
     var bounds=mesh.sharedMesh.bounds;var deck=source.GetComponent<BoxCollider>();if(deck==null)deck=source.gameObject.AddComponent<BoxCollider>();
     deck.center=bounds.center;deck.size=bounds.size;deck.sharedMaterial=mesh.sharedMaterial;
     Object.DestroyImmediate(mesh);
    }
   }
   PrefabUtility.SaveAsPrefabAsset(root,prefab);
  }
  finally{PrefabUtility.UnloadPrefabContents(root);}
  var boards=Object.FindObjectsByType<Collider>(FindObjectsSortMode.None).Where(c=>c.gameObject.scene==scene&&c.name=="pendulum_ball").ToArray();
  int bindings=0;
  foreach(var r in Object.FindObjectsByType<BotRoute>(FindObjectsSortMode.None).Where(r=>r.gameObject.scene==scene))
  foreach(var w in r.Points.Where(w=>w.transform.position.z>3.3f&&w.transform.position.z<38))
  {
   var board=boards.Where(c=>c.Raycast(new Ray(w.transform.position+Vector3.up*12,Vector3.down),out var hit,24)&&hit.normal.y>=.6f)
    .OrderBy(c=>Mathf.Abs(c.transform.position.x-w.transform.position.x)).FirstOrDefault();
   if(board==null)throw new Exception("No plank under "+w.name);
   Undo.RecordObject(w,"Bind moving footing");var so=new SerializedObject(w);so.FindProperty("footingSurface").objectReferenceValue=board;so.ApplyModifiedProperties();bindings++;
   if(Mathf.Abs(w.transform.position.z-37.5f)<.05f){w.action=BotWaypoint.Action.Jump;EditorUtility.SetDirty(w);}
  }
  BotMotionPredictor.Clear();EditorSceneManager.MarkSceneDirty(scene);
  if(!EditorSceneManager.SaveScene(scene))throw new Exception("Save failed");
  return new {added,boards=boards.Length,bindings,backup};
 }
}
