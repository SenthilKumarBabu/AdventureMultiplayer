using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using AdventureMultiplayer;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object=UnityEngine.Object;

public static class BotLaneChecks
{
 public static object Run()
 {
  if(Application.isPlaying)throw new Exception("Edit Mode required.");
  const BindingFlags flags=BindingFlags.Instance|BindingFlags.NonPublic;
  var live=(BotNavGraph)typeof(BotNavGraph).GetMethod("Build",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,null);
  var active=SceneManager.GetActiveScene();var scene=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Additive);
  var root=new GameObject("Lane routing check fixtures");SceneManager.MoveGameObjectToScene(root,scene);
  var checks=new List<string>();
  void Check(bool pass,string label){if(!pass)throw new Exception("FAIL: "+label);checks.Add(label);}
  GameObject Make(string label){var go=new GameObject(label);go.transform.SetParent(root.transform);return go;}
  try
  {
   var brain=Make("test bot").AddComponent<RaceBotBrain>();
   void Set(string field,object value)=>typeof(RaceBotBrain).GetField(field,flags).SetValue(brain,value);
   Set("m_botIdAssigned",true);Set("m_skill",BotSkill.For(BotDifficulty.Medium));Set("m_graph",live);
   var extra=(Func<BotNavGraph.Edge,float>)Delegate.CreateDelegate(typeof(Func<BotNavGraph.Edge,float>),brain,
       typeof(RaceBotBrain).GetMethod("ExtraCost",flags));
   var shared=live.Nodes.OrderBy(n=>n.Pos.z).First();
   for(ulong id=0;id<6;id++)
   {
    Set("m_botId",id);int preferred=(int)(id%3);
    foreach(bool fromSpawn in new[]{true,false})
    {
     var start=fromSpawn?shared:live.Nodes.Single(n=>n.Lane==preferred && Mathf.Abs(n.Pos.z+103.8f)<.1f);
     var path=new List<BotNavGraph.Edge>();Check(live.FindPath(start,extra,path),$"bot {id} finds a complete plan from {(fromSpawn?"spawn":"island entry")}");
     var through=path.First(e=>e.From.Pos.z< -85 && e.To.Pos.z>=-85);
     Check(through.To.Lane==preferred,$"bot {id} uses its {(preferred==0?"left":preferred==1?"right":"middle")} island line from {(fromSpawn?"spawn":"island entry")}");
    }
   }
   var routes=Enumerable.Range(0,3).Select(i=>Make("fixture route "+i).AddComponent<BotRoute>()).ToList();
   var graph=(BotNavGraph)typeof(BotNavGraph).GetConstructor(flags,null,new[]{typeof(List<BotRoute>)},null).Invoke(new object[]{routes});
   Set("m_graph",graph);Set("m_botId",0UL);
   var nodes=(List<BotNavGraph.Node>)typeof(BotNavGraph).GetField("m_nodes",flags).GetValue(graph);
   var startNode=new BotNavGraph.Node{Id=0,CostToGoal=1};nodes.Add(startNode);
   var options=new List<BotNavGraph.Edge>();
   for(int lane=0;lane<3;lane++)
   {
    var wp=Make("goal "+lane).AddComponent<BotWaypoint>();
    var goal=new BotNavGraph.Node{Id=lane+1,Lane=lane,Wp=wp,IsGoal=true,CostToGoal=0};nodes.Add(goal);
    var edge=new BotNavGraph.Edge{From=startNode,To=goal,Move=BotNavGraph.Move.Walk,Length=10+lane,
      BaseCost=(10+lane)/7f,Hazards=Array.Empty<Collider>()};startNode.Out.Add(edge);options.Add(edge);
   }
   var path2=new List<BotNavGraph.Edge>();
   for(ulong id=0;id<3;id++)
   {
    Set("m_botId",id);graph.FindPath(startNode,extra,path2);
    Check(path2.Single().To.Lane==(int)id,"comparable routes distribute across lane "+id);
   }
   Set("m_botId",0UL);
   options[0].Move=BotNavGraph.Move.Jump;options[0].To.Pos=new Vector3(30,0,0);
   graph.FindPath(startNode,extra,path2);
   Check(path2.Single().To.Lane!=0,"an impossible preferred jump falls back to another route");
   options[0].Move=BotNavGraph.Move.Walk;
   var deaths=(Dictionary<BotNavGraph.Edge,float>)typeof(RaceBotBrain).GetField("m_edgeDeathCost",flags).GetValue(brain);
   deaths[options[0]]=25;graph.FindPath(startNode,extra,path2);
   Check(path2.Single().To.Lane!=0,"remembered danger can outweigh the preferred route");deaths.Clear();
   float full=extra(options[1]);options[1].Length*=.5f;
   Check(Mathf.Abs(full-extra(options[1])*2)<.001f,"route preference does not depend on waypoint density");
   return new {passed=checks.Count,checks};
  }
  finally{Object.DestroyImmediate(root);EditorSceneManager.CloseScene(scene,true);if(active.IsValid()&&active.isLoaded)SceneManager.SetActiveScene(active);}
 }
}
