using System;
using System.Collections.Generic;
using System.Linq;
using AdventureMultiplayer;
using Newtonsoft.Json;
using PLAYERTWO.PlatformerProject;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object=UnityEngine.Object;

// Explicit DeathRunL1 connector repair. Never regenerates obstacle interiors or saves a scene.
// Run Preview first through Unity Pipeline; Apply repeats all geometric checks before editing.
public static class BotJoinOptimizer
{
    private sealed class Point
    {
        public BotWaypoint Original;
        public Vector3 Pos;
        public BotWaypoint.Action Action;
        public float Radius, Lane;
        public bool Edited;
    }
    private static Collider[] floors;
    private static readonly List<string> issues=new();
    private static readonly List<object> joins=new();
    private static string current;
    public static object Preview()=>Run(false);
    public static object Apply()=>Run(true);

    private static bool IsFloor(Collider c)
    {
        if (!c.enabled || c.isTrigger || BotWorld.IsKillZone(c) || BotWorld.IsHazard(c)) return false;
        string n=c.name;
        return n.StartsWith("land_") || n.StartsWith("log_") || n.StartsWith("Plate") ||
            n.StartsWith("big_log_") || n=="moving_platform_disc" || n=="pendulum" || n=="spinner";
    }
    private static Vector3 Project(Vector3 p)
    {
        float best=float.MaxValue; Vector3 result=p;
        foreach(var c in floors)
        {
            if(p.x<c.bounds.min.x || p.x>c.bounds.max.x || p.z<c.bounds.min.z || p.z>c.bounds.max.z)continue;
            if(!c.Raycast(new Ray(new Vector3(p.x,25,p.z),Vector3.down),out var h,40) || h.normal.y<.65f)continue;
            float distance=Mathf.Abs(h.point.y+.3f-p.y);
            if(distance>=best)continue;
            best=distance;result=h.point+Vector3.up*.3f;
        }
        if(best>2f)throw new Exception($"{current}: no matching floor near {p:F2} (height difference {best:F2})");
        return result;
    }
    private static Point New(Vector3 p) => new Point {Pos=Project(p),Action=BotWaypoint.Action.Walk,Radius=.6f,Lane=0,Edited=true};
    private static int At(List<Point> p,float z)
    {
        int best=-1;float distance=.12f;
        for(int i=0;i<p.Count;i++){float d=Mathf.Abs(p[i].Pos.z-z);if(d<distance){distance=d;best=i;}}
        return best;
    }
    private static void Move(Point p,float x,float z)
    {
        p.Pos=Project(new Vector3(x,p.Pos.y,z));p.Radius=.45f;p.Lane=0;p.Edited=true;
    }
    // A monotonic cubic connector with controlled approach / exit tangents.
    private static void Smooth(List<Point> p,float startZ,float endZ,string label,float startSlope=0,float endSlope=0)
    {
        int a=At(p,startZ),b=At(p,endZ);
        if(a<0 || b<=a)throw new Exception(current+": missing "+label+" anchors");
        for(int i=a+1;i<b;i++)
            if(p[i].Action!=BotWaypoint.Action.Walk && p[i].Action!=BotWaypoint.Action.Careful)
                throw new Exception(current+": would erase required action in "+label);
        Vector3 from=p[a].Pos,to=p[b].Pos;
        int count=Mathf.Max(2,Mathf.CeilToInt((to.z-from.z)/1.25f));
        var added=new List<Point>();
        for(int k=1;k<count;k++)
        {
            float t=k/(float)count,t2=t*t,t3=t2*t,span=to.z-from.z;
            float x=(2*t3-3*t2+1)*from.x+(t3-2*t2+t)*span*startSlope+
                (-2*t3+3*t2)*to.x+(t3-t2)*span*endSlope;
            var pos=Vector3.Lerp(from,to,t);pos.x=x;added.Add(New(pos));
        }
        int removed=b-a-1;
        p.RemoveRange(a+1,removed);p.InsertRange(a+1,added);
        p[a].Lane=0;p[a].Radius=.6f;p[a].Edited=true;
        var end=p[a+1+added.Count];end.Lane=0;end.Radius=end.Action==BotWaypoint.Action.Walk?.6f:.45f;end.Edited=true;
        joins.Add(new {route=current,label,removed,added=added.Count});
    }

    private static object Run(bool apply)
    {
        if(Application.isPlaying)throw new Exception("Edit Mode required.");
        var scene=SceneManager.GetActiveScene();
        if(scene.path!="Assets/RC/Scenes/DeathRunL1.unity")throw new Exception("Expected DeathRunL1.");
        Physics.SyncTransforms();issues.Clear();joins.Clear();
        floors=Object.FindObjectsByType<Collider>(FindObjectsSortMode.None).Where(c=>c.gameObject.scene==scene && IsFloor(c)).ToArray();
        var routes=Object.FindObjectsByType<BotRoute>(FindObjectsInactive.Include,FindObjectsSortMode.None)
            .Where(r=>r.gameObject.scene==scene).OrderBy(r=>r.name).ToArray();
        if(routes.Length!=3)throw new Exception("Expected three routes.");
        var plans=new Dictionary<BotRoute,List<Point>>();
        foreach(var r in routes)
        {
            current=r.name;bool a=r.name=="BotRoute_A",b=r.name=="BotRoute_B";
            var p=r.GetComponentsInChildren<BotWaypoint>(true).Select(w=>new Point{Original=w,Pos=w.transform.position,
                Action=w.action,Radius=w.radius,Lane=w.laneWidth}).ToList();

            // Merge onto the bridge along its entry direction instead of turning at the lip.
            int take=p.FindIndex(q=>q.Action==BotWaypoint.Action.Jump && q.Pos.z< -180);
            if(!b)Move(p[take],a?1.7f:1f,p[take].Pos.z);
            var target=p[take+1].Pos;
            var heading=BotNavGraph.Flat(target-p[take].Pos).normalized;
            var approach=New(p[take].Pos-heading*2f);
            p.RemoveAt(take-1);p.Insert(take-1,approach);
            p[take].Lane=0;p[take].Radius=.4f;p[take].Edited=true;
            Smooth(p,a?-188.7f:b?-187.2f:-187.95f,approach.Pos.z,"start slope to bridge",0,heading.x/heading.z);

            if(!a && !b)
            {
                Move(p[At(p,-170.7f)],1.776f,-170.2f);
                Move(p[At(p,-166.95f)],-.55f,-166.5f);
            }
            Smooth(p,b?-169.7f:-170.2f,b?-166.95f:-166.5f,"bridge exit to hammers");

            // Keep left/middle/right order up to the disc lip. A and C previously swapped sides.
            int launch=p.FindIndex(q=>q.Action==BotWaypoint.Action.Jump && q.Pos.z>-138 && q.Pos.z< -133);
            Move(p[launch],a?-2.05f:b?3.2f:-1.35f,-135f);
            var disc=floors.Where(c=>c.name=="moving_platform_disc")
                .OrderBy(c=>Vector2.Distance(new Vector2(c.transform.position.x,c.transform.position.z),
                    new Vector2(b?4.67f:-2.94f,-129.48f))).First();
            var landing=disc.transform.position+BotNavGraph.Flat(p[launch].Pos-disc.transform.position).normalized*1.75f;
            Move(p[launch+1],landing.x,landing.z);
            var jumpDir=BotNavGraph.Flat(p[launch+1].Pos-p[launch].Pos).normalized;
            if(b)Smooth(p,-142.2f,-135f,"hammers to spinning discs",0,jumpDir.x/jumpDir.z);
            else
            {
                // The solid grass mesh occupies the direct cubic. Round its front corner
                // using the supported approach corridor, with A always to C's left.
                int from=At(p,-142.2f),to=At(p,-135f);
                p.RemoveRange(from+1,to-from-1);
                var approachKeys=new[]{p[from].Pos,new Vector3(a?-.6f:.35f,1,-138.45f),
                    new Vector3(a?-1.3f:.1f,.9f,-136.2f),p[from+1].Pos};
                var insert=new List<Point>();
                for(int s=0;s<approachKeys.Length-1;s++)
                {
                    int count=Mathf.CeilToInt(Vector3.Distance(approachKeys[s],approachKeys[s+1])/1.25f);
                    for(int k=1;k<=count;k++)
                        if(s<approachKeys.Length-2 || k<count)insert.Add(New(Vector3.Lerp(approachKeys[s],approachKeys[s+1],k/(float)count)));
                }
                p.InsertRange(from+1,insert);
                joins.Add(new {route=current,label="hammers to spinning discs",added=insert.Count});
            }

            // All lanes must reach the same safe ramp side; nest their merge curves.
            Smooth(p,-103.8f,-92.7f,"spinning discs to uphill ramp");

            // Repair the false high landing and lateral step on the small middle island.
            int small=p.FindIndex(q=>q.Action==BotWaypoint.Action.Jump && q.Pos.z>-70 && q.Pos.z< -66);
            Move(p[small+1],a?3.5f:-2.15f,-63.8f);
            if(!a)Move(p[small],-1.7f,p[small].Pos.z);
            int leave=p.FindIndex(small+2,q=>q.Action==BotWaypoint.Action.Jump && q.Pos.z< -57);
            Move(p[leave],a?3.4f:-2.15f,a?-60.4f:-59.9f);
            if(!b)Move(p[leave+1],1f,-55.6f);
            float nextLandingZ=p[leave+1].Pos.z;
            Smooth(p,p[small+1].Pos.z,p[leave].Pos.z,"middle island landing to next takeoff");
            // The following landing keeps its lane until the log approach.
            Smooth(p,nextLandingZ,-50.7f,"middle island exit to rotating logs");
            Smooth(p,a?-76.95f:-76.2f,-67.95f,"uphill ramp to middle island jump");

            Smooth(p,-38.7f,-35.7f,"rotating logs to narrow log crossing");
            Smooth(p,-27.45f,-17.7f,"narrow log crossing to spinner");

            // Preserve the duplicated Wait then Jump pair: it deliberately gates the launch.
            Smooth(p,-4.95f,2.55f,"spinner exit to pendulum approach");
            Smooth(p,40.8f,a?51.3f:52.05f,"pendulum exit to downhill ramp");
            Smooth(p,a?67.05f:b?67.05f:63.3f,74.55f,"downhill ramp to final logs");
            Smooth(p,82.8f,p.Last().Pos.z,"final logs to finish");
            plans.Add(r,p);
        }
        Validate(plans);
        var result=plans.Select(pair=>new {route=pair.Key.name,before=pair.Key.GetComponentsInChildren<BotWaypoint>(true).Length,
            after=pair.Value.Count,moved=pair.Value.Count(p=>p.Original!=null && Vector3.Distance(p.Pos,p.Original.transform.position)>.001f),
            added=pair.Value.Count(p=>p.Original==null)}).ToArray();
        System.IO.File.WriteAllText("Temp/BotJoinPlan.json",JsonConvert.SerializeObject(new {result,joins,issues,
            routes=plans.Select(pair=>new {name=pair.Key.name,points=pair.Value.Select(p=>new {x=p.Pos.x,y=p.Pos.y,z=p.Pos.z,action=p.Action.ToString(),p.Edited})})},Formatting.Indented));
        if(!apply || issues.Count>0)return new {applied=false,result,joins,issues,report="Temp/BotJoinPlan.json"};
        Undo.IncrementCurrentGroup();int group=Undo.GetCurrentGroup();Undo.SetCurrentGroupName("Smooth Bot Obstacle Joins");
        try
        {
            foreach(var pair in plans)
            {
                var keep=new HashSet<BotWaypoint>(pair.Value.Where(p=>p.Original!=null).Select(p=>p.Original));
                foreach(var w in pair.Key.GetComponentsInChildren<BotWaypoint>(true))if(!keep.Contains(w))Undo.DestroyObjectImmediate(w.gameObject);
                for(int i=0;i<pair.Value.Count;i++)
                {
                    var p=pair.Value[i];var w=p.Original!=null?p.Original:BotRouteTools.CreateWaypoint(pair.Key.transform,p.Pos);
                    Undo.RecordObject(w.transform,"Smooth Bot Connector");w.transform.SetSiblingIndex(i);w.transform.position=p.Pos;
                    Undo.RecordObject(w,"Set Connector Clearance");w.action=p.Action;w.radius=p.Radius;w.laneWidth=p.Lane;
                    string name=$"WP_{i:00}_{w.action}";if(w.name!=name){Undo.RecordObject(w.gameObject,"Name Route Waypoint");w.name=name;}
                }
            }
            EditorSceneManager.MarkSceneDirty(scene);
        }
        catch{Undo.RevertAllDownToGroup(group);throw;}
        finally{Undo.CollapseUndoOperations(group);}
        return new {applied=true,result,joins,issues};
    }

    private static void Validate(Dictionary<BotRoute,List<Point>> plans)
    {
        var stats=AssetDatabase.FindAssets("t:PlayerStats",new[]{"Assets/RC/Stats"}).Select(g=>
            AssetDatabase.LoadAssetAtPath<PlayerStats>(AssetDatabase.GUIDToAssetPath(g))).Where(s=>s!=null).ToArray();
        foreach(var pair in plans)
        {
            var p=pair.Value;
            for(int i=0;i+1<p.Count;i++)
            {
                var a=p[i];var b=p[i+1];
                bool Changed(Point q)=>q.Original==null || Vector3.Distance(q.Pos,q.Original.transform.position)>.001f;
                if(!Changed(a) && !Changed(b))continue;
                float distance=BotNavGraph.Flat(b.Pos-a.Pos).magnitude;
                if(a.Action==BotWaypoint.Action.Jump || a.Action==BotWaypoint.Action.DoubleJump)
                {
                    foreach(var s in stats)
                    {
                        float peak=s.maxJumpHeight*s.maxJumpHeight/(2*s.gravity),dy=b.Pos.y-a.Pos.y;
                        float reach=dy>peak*.9f?0:Mathf.Max(s.topSpeed,s.runningTopSpeed)*
                            (s.maxJumpHeight/s.gravity+Mathf.Sqrt(2*(peak-dy)/s.fallGravity))*.9f;
                        if(distance>reach)issues.Add($"{pair.Key.name} jump {i}: {distance:F2}m exceeds {s.name} {reach:F2}m");
                    }
                    continue;
                }
                for(int k=0,steps=Mathf.Max(1,Mathf.CeilToInt(distance/.25f));k<=steps;k++)
                {
                    var pos=Vector3.Lerp(a.Pos,b.Pos,k/(float)steps);
                    var hits=Physics.RaycastAll(pos+Vector3.up*.4f,Vector3.down,1.2f,Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore);
                    bool supported=hits.Any(h=>h.normal.y>.65f && IsFloor(h.collider));
                    // Adjacent rounded logs have narrow seams smaller than the character's foot.
                    if(!supported && pos.z>-36 && pos.z< -26)
                        supported=new[]{-.15f,.15f}.Any(offset=>Physics.RaycastAll(pos+Vector3.up*.4f+Vector3.forward*offset,
                            Vector3.down,1.2f,Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore)
                            .Any(h=>h.normal.y>.65f && IsFloor(h.collider)));
                    if(!supported)
                    {issues.Add($"{pair.Key.name} walk {i}: unsupported at {pos:F2}");break;}
                    foreach(var col in Physics.OverlapCapsule(pos+Vector3.up*.55f,pos+Vector3.up*1.4f,.3f,
                        Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore))
                    {
                        if(BotWorld.IsHazard(col) || BotWorld.IsRideablePlatform(col))continue;
                        // Terrain can slope alongside the capsule; reject body-height surfaces only.
                        if(col.ClosestPoint(pos+Vector3.up*.85f).y<=pos.y+.3f)continue;
                        issues.Add($"{pair.Key.name} walk {i}: blocked by {col.name} at {pos:F2}");break;
                    }
                }
            }
        }
    }
}





