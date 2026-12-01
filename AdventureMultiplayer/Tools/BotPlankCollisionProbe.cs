using System.Linq;
using AdventureMultiplayer;
using PLAYERTWO.PlatformerProject;
using UnityEngine;
using Object=UnityEngine.Object;
public static class BotPlankCollisionProbe
{
 public static object Run()
 {
  var bot=Object.FindObjectsByType<RaceBotBrain>(FindObjectsSortMode.None).First();var p=bot.GetComponent<Player>();
  var foot=p.position-Vector3.up*1.05f;
  var rows=new System.Collections.Generic.List<object>();
  foreach(float y in new[]{.05f,.2f,.4f,.7f,1f,1.4f})
   rows.Add(new {y,hits=Physics.RaycastAll(foot+Vector3.up*y,Vector3.forward,2,Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore)
    .Where(h=>h.collider.GetComponentInParent<Player>()==null).Select(h=>new {h.collider.name,point=h.point.ToString("F3"),normal=h.normal.ToString("F3"),h.distance}).ToArray()});
  var controller=bot.GetComponent<EntityController>();
  return new {bot.name,position=p.position.ToString("F3"),groundPoint=p.groundHit.point.ToString("F3"),groundNormal=p.groundHit.normal.ToString("F3"),rows,
   up=bot.transform.up.ToString("F3"),controller.radius,controller.height,center=controller.center.ToString(),platform=p.platform?.name,
   contacts=controller.contacts.Select(c=>new {c.collider.name,point=c.point.ToString("F3"),normal=c.normal.ToString("F3")}).ToArray(),
   capsule=Physics.CapsuleCastAll(foot+Vector3.up*.35f,foot+Vector3.up*1.6f,.3f,Vector3.forward,2,Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore)
    .Where(h=>h.collider.GetComponentInParent<Player>()==null).Select(h=>new {h.collider.name,point=h.point.ToString("F3"),normal=h.normal.ToString("F3"),h.distance}).ToArray()};
 }
}
