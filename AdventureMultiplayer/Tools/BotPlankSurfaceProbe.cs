using System.Linq;
using AdventureMultiplayer;
using PLAYERTWO.PlatformerProject;
using UnityEngine;
using Object=UnityEngine.Object;
public static class BotPlankSurfaceProbe
{
 public static object Run()
 {
  var b=Object.FindObjectsByType<RaceBotBrain>(FindObjectsSortMode.None).First();var p=b.GetComponent<Player>();var c=p.groundHit.collider;var t=c.transform;
  var rows=new System.Collections.Generic.List<object>();var local=t.InverseTransformPoint(b.transform.position);
  for(float z=local.z-1;z<local.z+2;z+=.1f){var v=new Vector3(local.x,30,z);if(c.Raycast(new Ray(t.TransformPoint(v),-t.up),out var h,50))rows.Add(new {z,point=t.InverseTransformPoint(h.point).ToString("F3"),normal=t.InverseTransformDirection(h.normal).ToString("F3")});}
  return new {local=local.ToString(),mesh=(c as MeshCollider)?.sharedMesh.bounds.ToString(),rows};
 }
}
