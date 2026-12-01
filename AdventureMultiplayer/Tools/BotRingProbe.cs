using System.Linq;
using AdventureMultiplayer;
using UnityEngine;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine.SceneManagement;
using Object=UnityEngine.Object;
public static class BotRingProbe
{
 public static object Detail()
 {
  var cols=Object.FindObjectsByType<Collider>(FindObjectsSortMode.None).Where(c=>c.name.Contains("spinner")).ToArray();
  var floors=new System.Collections.Generic.List<object>();
  for(float z=-18;z< -3;z+=.5f)
   floors.Add(new {z,hits=Physics.RaycastAll(new Vector3(-.55f,12,z),Vector3.down,10,Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore)
    .OrderBy(h=>h.distance).Select(h=>new {h.collider.name,y=h.point.y,normal=h.normal.y}).ToArray()});
  return new {colliders=cols.Select(c=>new {c.name,pos=c.transform.position.ToString(),rotation=c.transform.rotation.eulerAngles.ToString(),bounds=c.bounds.ToString(),
   components=c.GetComponentsInParent<Component>().Select(x=>x.GetType().FullName).ToArray(),shape=c.GetComponent<BotHazardShape>()!=null,
   source=PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(c),type=BotWorld.FindObstacleKnockback(c)?.Type.ToString(),
   motion=c.GetComponentsInParent<Component>().Where(x=>x.GetType().Name.Contains("Rotation")).Select(x=>EditorJsonUtility.ToJson(x)).ToArray()}).ToArray(),floors};
 }
 public static object Run()
 {
  if(!Application.isPlaying&&!SceneManager.GetSceneByPath("Assets/RC/Scenes/DeathRunL1.unity").isLoaded)
   EditorSceneManager.OpenScene("Assets/RC/Scenes/DeathRunL1.unity",OpenSceneMode.Additive);
  var colliders=Object.FindObjectsByType<Collider>(FindObjectsSortMode.None).Where(c=>c.name.Contains("spinner")||
   (c.bounds.center.z> -24&&c.bounds.center.z< -8&&c.bounds.center.x> -8&&c.bounds.center.x<8));
  return new {playing=Application.isPlaying,paused=EditorApplication.isPaused,
   colliders=colliders.Select(c=>new {c.name,c.isTrigger,bounds=c.bounds.ToString("F2"),shape=c.GetType().Name,
    path=AnimationUtility.CalculateTransformPath(c.transform,null),prefab=PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(c),
    type=BotWorld.FindObstacleKnockback(c)?.Type.ToString(),timed=BotWorld.IsTimedHazard(c),ride=BotWorld.IsRideablePlatform(c),
    components=c.GetComponentsInParent<Component>().Select(x=>x.GetType().Name).ToArray()}).ToArray(),
   points=Object.FindObjectsByType<BotRoute>(FindObjectsSortMode.None).Select(r=>new {r.name,points=r.Points.Where(w=>w.transform.position.z> -25&&w.transform.position.z< -5)
    .Select(w=>new {w.name,pos=w.transform.position.ToString("F2"),action=w.action.ToString(),wait=w.waitFor.ToString()}).ToArray()}).ToArray()};
 }
}
