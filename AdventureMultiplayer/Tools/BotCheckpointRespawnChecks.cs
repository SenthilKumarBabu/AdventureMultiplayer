using System.Linq;
using System.Reflection;
using System.Collections.Generic;
using AdventureMultiplayer;
using PLAYERTWO.PlatformerProject;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object=UnityEngine.Object;
public static class BotCheckpointRespawnChecks
{
 public static object Inspect()
 {
  if(!Application.isPlaying&&!UnityEngine.SceneManagement.SceneManager.GetSceneByPath("Assets/RC/Scenes/DeathRunL1.unity").isLoaded)EditorSceneManager.OpenScene("Assets/RC/Scenes/DeathRunL1.unity",OpenSceneMode.Additive);
  return new{checkpoints=Object.FindObjectsByType<RaceCheckpoint>(FindObjectsSortMode.None).OrderBy(c=>c.index).Select(c=>new{c.index,p=c.transform.position.ToString("F3"),bounds=c.GetComponent<Collider>()?.bounds.ToString(),c.isFinishLine}).ToArray(),
   routes=Object.FindObjectsByType<BotRoute>(FindObjectsSortMode.None).Select(r=>new{r.name,points=r.Points.Select((w,i)=>new{i,p=w.transform.position.ToString("F3"),w.action}).Where(x=>r.Points[x.i].transform.position.z> -4&&r.Points[x.i].transform.position.z<8).ToArray()}).ToArray()};
 }
}
