using System;
using System.Linq;
using AdventureMultiplayer;
using UnityEditor;
using UnityEngine;
public static class BotRingSetup
{
 public static object Run()
 {
  if(Application.isPlaying)throw new Exception("Edit mode required");
  const string path="Assets/RC/Prefabs/Obstacles/spinner.prefab";
  string backup="Temp/spinner-before-conditional-ring-"+DateTime.UtcNow.ToString("yyyyMMdd-HHmmss")+".prefab";
  System.IO.File.Copy(path,backup);
  var root=PrefabUtility.LoadPrefabContents(path);int count=0,triangles=0;
  try
  {
   var baseCollider=root.GetComponent<MeshCollider>();if(baseCollider==null)throw new Exception("Missing spinner base");
   foreach(var c in root.GetComponentsInChildren<MeshCollider>().Where(BotWorld.IsTimedHazard))
   {
    var shape=c.GetComponent<BotHazardShape>()??c.gameObject.AddComponent<BotHazardShape>();
    var so=new SerializedObject(shape);so.FindProperty("allowConditionalJump").boolValue=true;
    so.FindProperty("raisedSupport").objectReferenceValue=baseCollider;
    var vertices=c.sharedMesh.vertices;var indices=c.sharedMesh.triangles;
    var v=so.FindProperty("vertices");v.arraySize=vertices.Length;
    for(int i=0;i<vertices.Length;i++)v.GetArrayElementAtIndex(i).vector3Value=vertices[i];
    var t=so.FindProperty("triangles");t.arraySize=indices.Length;
    for(int i=0;i<indices.Length;i++)t.GetArrayElementAtIndex(i).intValue=indices[i];
    so.ApplyModifiedPropertiesWithoutUndo();count++;triangles+=indices.Length/3;
   }
   if(count==0)throw new Exception("No moving ring collider");
   PrefabUtility.SaveAsPrefabAsset(root,path);
   return new {count,triangles,backup};
  }
  finally{PrefabUtility.UnloadPrefabContents(root);}
 }
}
