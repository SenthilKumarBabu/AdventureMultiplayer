using System.Linq;
using AdventureMultiplayer;
using UnityEngine;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine.SceneManagement;
using Object=UnityEngine.Object;
public static class BotPlankProbe
{
 public static object Run()
 {
  if(!Application.isPlaying&&!SceneManager.GetSceneByPath("Assets/RC/Scenes/DeathRunL1.unity").isLoaded)EditorSceneManager.OpenScene("Assets/RC/Scenes/DeathRunL1.unity",OpenSceneMode.Additive);
  var cols=Object.FindObjectsByType<Collider>(FindObjectsSortMode.None).Where(c=>!c.isTrigger&&c.bounds.center.z>0&&c.bounds.center.z<42&&c.bounds.center.x> -8&&c.bounds.center.x<8);
  var result=new {playing=Application.isPlaying,
   planks=cols.Select(c=>new {c.name,bounds=c.bounds.ToString("F2"),position=c.transform.position.ToString("F2"),rotation=c.transform.eulerAngles.ToString("F2"),
    ride=BotWorld.IsRideablePlatform(c),timed=BotWorld.IsTimedHazard(c),hazard=BotWorld.IsHazard(c),
    components=c.GetComponentsInParent<Component>().Select(x=>x.GetType().FullName).ToArray(),
    motion=c.GetComponentsInParent<Component>().Where(x=>x.GetType().Name.Contains("Oscillate")).Select(x=>EditorJsonUtility.ToJson(x)).ToArray()}).ToArray(),
   points=Object.FindObjectsByType<BotRoute>(FindObjectsSortMode.None).OrderBy(r=>r.name).Select(r=>new {r.name,points=r.Points.Where(w=>w.transform.position.z>0&&w.transform.position.z<42).Select(w=>new {w.name,pos=w.transform.position.ToString("F2"),action=w.action.ToString(),wait=w.waitFor.ToString()}).ToArray()}).ToArray()};
  System.IO.File.WriteAllText("Temp/plank-probe.json",Newtonsoft.Json.JsonConvert.SerializeObject(result,Newtonsoft.Json.Formatting.Indented));
  return result;
 }
}
