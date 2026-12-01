using System.Linq;
using System.Reflection;
using AdventureMultiplayer;
using PLAYERTWO.PlatformerProject;
using UnityEngine;
using Object=UnityEngine.Object;
public static class BotPlankMoveProbe
{
 public static object Run()
 {
  var b=Object.FindObjectsByType<RaceBotBrain>(FindObjectsSortMode.None).First();var c=b.GetComponent<EntityController>();var p=b.transform.position;
  var rows=new System.Collections.Generic.List<object>();
  foreach(float lift in new[]{0f,.02f,.1f,.3f})
  {
   b.transform.position=p+b.transform.up*lift;Physics.SyncTransforms();
   bool gap=(bool)typeof(EntityController).GetMethod("GapCheck",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(c,new object[]{b.transform.position});
   c.Move(Vector3.forward*.025f-b.transform.up*.15f);
   rows.Add(new {lift,gap,delta=(b.transform.position-p-b.transform.up*lift).ToString("F4"),contacts=c.contacts.Select(x=>new{x.collider.name,x.verticalPass,normal=x.normal.ToString("F3"),point=x.point.ToString("F3")}).ToArray()});
  }
  b.transform.position=p;Physics.SyncTransforms();
  var player=b.GetComponent<Player>();
  foreach(var method in new[]{"HandleGround","UpdateGroundRotation","HandleStates","UpdateGravityField","HandleController","HandleContacts","HandleCeiling","HandleWalls"})
  {
   var m=typeof(Player).GetMethod(method,BindingFlags.Instance|BindingFlags.NonPublic);if(m==null)continue;
   var before=b.transform.position;m.Invoke(player,null);rows.Add(new {method,delta=(b.transform.position-before).ToString("F4"),velocity=player.velocity.ToString("F3")});
  }
  b.transform.position=p;Physics.SyncTransforms();
  rows.Add(new {components=b.GetComponents<Component>().Select(x=>x.GetType().Name).ToArray(),player.manualUpdate});return rows;
 }
}
