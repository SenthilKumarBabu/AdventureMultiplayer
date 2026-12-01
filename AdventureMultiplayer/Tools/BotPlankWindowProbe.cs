using System.Linq;
using System.Reflection;
using AdventureMultiplayer;
using UnityEngine;
using Object=UnityEngine.Object;
public static class BotPlankWindowProbe
{
 public static object Run()
 {
  var g=BotNavGraph.Current;var n=g.Nodes.Where(x=>x.Wp.GetComponentInParent<BotRoute>().name=="BotRoute_A").OrderBy(x=>Mathf.Abs(x.Pos.z-23.55f)).First();
  var root=new Vector3(.949f,8.809f,20.120f);var support=Physics.RaycastAll(root,Vector3.down,2,Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore).Where(x=>x.collider.GetComponentInParent<PLAYERTWO.PlatformerProject.Player>()==null).OrderBy(x=>x.distance).First().collider;
  var surface=n.Wp.FootingSurface;var motion=surface.GetComponent<BotPlankMotion>();var f=typeof(BotPlankMotion).GetField("m_startedAt",BindingFlags.Instance|BindingFlags.NonPublic);float old=(float)f.GetValue(motion);var rows=new System.Collections.Generic.List<object>();
  for(float phase=0;phase<1.5f;phase+=.1f){f.SetValue(motion,old-phase);var hits=new System.Collections.Generic.List<object>();foreach(float t in new[]{.8f,.9f,1f,1.1f}){bool yes=BotMotionPredictor.TrySurface(surface,n.Pos,t,out var h);hits.Add(new{t,yes,y=h.point.y});}rows.Add(new{phase,ready=BotMovingFooting.CanLand(root,support,n,18.75f,5,38,72),hits});}f.SetValue(motion,old);
  return new{target=n.Pos.ToString(),surface=surface.name,pivot=surface.transform.position.ToString(),rows};
 }
}
