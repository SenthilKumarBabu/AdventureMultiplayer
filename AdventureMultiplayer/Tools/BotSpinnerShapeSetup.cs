using System;
using AdventureMultiplayer;
using UnityEditor;
using UnityEngine;
public static class BotSpinnerShapeSetup
{
 [MenuItem("Tools/RC/Bot Route/Bake Sweeper Jump Shape")]
 public static void Run()
 {
  if(Application.isPlaying)throw new Exception("Edit Mode required");
  const string path="Assets/RC/Prefabs/Obstacles/dumbbell.prefab";
  System.IO.File.Copy(path,"Temp/dumbbell-before-jump-shape.prefab",true);
  var root=PrefabUtility.LoadPrefabContents(path);
  try
  {
   foreach(var c in root.GetComponentsInChildren<MeshCollider>())
   {
    var shape=c.GetComponent<BotHazardShape>()??c.gameObject.AddComponent<BotHazardShape>();
    var so=new SerializedObject(shape);so.FindProperty("allowConditionalJump").boolValue=true;
    var vertices=c.sharedMesh.vertices;var indices=c.sharedMesh.triangles;
    var v=so.FindProperty("vertices");v.arraySize=vertices.Length;
    for(int i=0;i<vertices.Length;i++)v.GetArrayElementAtIndex(i).vector3Value=vertices[i];
    var t=so.FindProperty("triangles");t.arraySize=indices.Length;
    for(int i=0;i<indices.Length;i++)t.GetArrayElementAtIndex(i).intValue=indices[i];
    so.ApplyModifiedPropertiesWithoutUndo();
   }
   PrefabUtility.SaveAsPrefabAsset(root,path);
  }
  finally{PrefabUtility.UnloadPrefabContents(root);}
 }
}
