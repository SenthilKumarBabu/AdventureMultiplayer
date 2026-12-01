using System.IO;
using System.Linq;
using AdventureMultiplayer;
using UnityEditor;
using UnityEngine;
using Newtonsoft.Json;
public static class BotObstacleProbe {
 [MenuItem("Tools/RC/Obstacle Test/Inspect Geometry")]
 static void Run() {
  var g=BotNavGraph.Current;
  var nodes=g.Nodes.Where(n=>n.Pos.z> -82&&n.Pos.z< -20).Select(n=>new{n.Lane,n.LaneIdx,pos=n.Pos,action=n.Wp.action.ToString(),n.Wp.radius,bounce=n.Wp.bounceSurface!=null?n.Wp.bounceSurface.name:null,footing=n.Wp.FootingSurface!=null?n.Wp.FootingSurface.name:null,edges=n.Out.Select(e=>new{to=new{e.To.Lane,e.To.LaneIdx,pos=e.To.Pos},move=e.Move.ToString(),e.CrossLane,hazards=e.Hazards.Select(h=>h.name)})});
  var cols=Object.FindObjectsByType<Collider>(FindObjectsSortMode.None).Where(c=>c.bounds.max.z> -82&&c.bounds.min.z< -20).Select(c=>new{c.name,path=Path(c.transform),c.isTrigger,type=c.GetType().Name,center=c.bounds.center,size=c.bounds.size,hazard=BotWorld.IsHazard(c),bounce=BotWorld.IsBouncePlatform(c)});
  File.WriteAllText("Temp/obstacle-geometry.json",JsonConvert.SerializeObject(new{nodes,cols},Formatting.Indented,new JsonSerializerSettings{ReferenceLoopHandling=ReferenceLoopHandling.Ignore}));
 }
 static string Path(Transform t)=>t.parent!=null?Path(t.parent)+"/"+t.name:t.name;
}
