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

// Spread the dumbbell island across its usable width. Preview and Apply run the same checks.
public static class BotIslandWidthTools
{
    private sealed class P
    {
        public BotWaypoint Original;
        public Vector3 Pos;
        public BotWaypoint.Action Action;
        public float Radius=.6f, Lane=.6f;
        public Vector3? Watch;
    }
    private static Collider land;
    private static Vector3 On(Vector3 p)
    {
        if(!land.Raycast(new Ray(new Vector3(p.x,25,p.z),Vector3.down),out var h,40) || h.normal.y<.65f)
            throw new Exception("No safe island ground at "+p);
        return h.point+Vector3.up*.3f;
    }
    private static Vector3 On(float x,float z)=>On(new Vector3(x,0,z));
    private static Vector3 Curve(Vector2[] keys,float z)
    {
        int i=0;while(i+2<keys.Length && z>keys[i+1].y)i++;
        float t=Mathf.InverseLerp(keys[i].y,keys[i+1].y,z);t=t*t*(3-2*t);
        return On(Mathf.Lerp(keys[i].x,keys[i+1].x,t),z);
    }
    private static P Copy(BotWaypoint w,bool retain=true)=>new P{Original=retain?w:null,Pos=w.transform.position,
        Action=w.action,Radius=w.radius,Lane=w.laneWidth,Watch=w.watchPoint!=null?w.watchPoint.position:(Vector3?)null};
    public static object Preview()=>Run(false);
    public static object Apply()=>Run(true);
    private static object Run(bool apply)
    {
        if(Application.isPlaying)throw new Exception("Edit Mode required.");
        var scene=SceneManager.GetActiveScene();
        if(scene.path!="Assets/RC/Scenes/DeathRunL1.unity")throw new Exception("Expected DeathRunL1.");
        Physics.SyncTransforms();
        var routes=Object.FindObjectsByType<BotRoute>(FindObjectsInactive.Include,FindObjectsSortMode.None)
            .Where(r=>r.gameObject.scene==scene).OrderBy(r=>r.name).ToArray();
        if(routes.Length!=3)throw new Exception("Expected three routes.");
        land=Object.FindObjectsByType<Collider>(FindObjectsSortMode.None).Single(c=>c.name=="land_006" &&
            c.gameObject.scene==scene && c.bounds.min.z< -104 && c.bounds.max.z> -68);
        var old=routes.ToDictionary(r=>r.name,r=>r.GetComponentsInChildren<BotWaypoint>(true));
        var plans=new Dictionary<BotRoute,List<P>>();var issues=new List<string>();
        foreach(var route in routes)
        {
            bool a=route.name=="BotRoute_A",b=route.name=="BotRoute_B";
            var source=old[route.name];
            int entry=Array.FindIndex(source,w=>Mathf.Abs(w.transform.position.z+103.8f)<.1f);
            int jump=Array.FindIndex(source,entry+1,w=>w.IsJump && w.transform.position.z> -70);
            int rejoin=Array.FindIndex(source,jump+1,w=>Mathf.Abs(w.transform.position.z+38.7f)<.1f);
            if(entry<0 || jump<0 || rejoin<0)throw new Exception("Missing section anchors for "+route.name);
            var keys=a?new[]{new Vector2(-1.4f,-103.8f),new Vector2(-5.7f,-98.5f),new Vector2(-5.7f,-79),
                new Vector2(-5.2f,-75),new Vector2(-1.7f,-67.95f)}:
                b?new[]{new Vector2(3.2f,-103.8f),new Vector2(7.8f,-99.5f),new Vector2(7.8f,-78),
                    new Vector2(3.95f,-67.95f)}:
                new[]{new Vector2(0,-103.8f),new Vector2(-1.2f,-99.8f),new Vector2(-1.2f,-93.8f),
                    new Vector2(3.5f,-91.8f),new Vector2(3.5f,-87),
                    new Vector2(1.2f,-84.7f),new Vector2(-1.2f,-81.5f),new Vector2(-1.2f,-75),new Vector2(.5f,-67.95f)};
            var plan=source.Take(entry).Select(w=>Copy(w)).ToList();
            var zValues=new SortedSet<float>{-103.8f,-67.95f};
            for(float z=-102.8f;z< -68;z+=1f)zValues.Add(z);
            foreach(var key in keys)zValues.Add(key.y);
            float gate=a||b?-92.7f:-99.8f;zValues.Add(gate);
            if(!a && !b){zValues.Add(-84.7f);zValues.Add(-92.7f);}
            var originalWait=source.Skip(entry).Take(jump-entry).Single(w=>w.action==BotWaypoint.Action.Wait);
            foreach(float z in zValues)
            {
                if(Mathf.Abs(z+67.95f)<.01f)continue; // use the paired island section's takeoff below
                var p=new P{Pos=Curve(keys,z)};
                if(z<=-101)p.Lane=0;
                if(Mathf.Abs(z-gate)<.01f || (!a && !b && (Mathf.Abs(z+84.7f)<.01f || Mathf.Abs(z+92.7f)<.01f)))
                {
                    p.Action=BotWaypoint.Action.Wait;p.Radius=.45f;p.Lane=0;
                    p.Watch=Curve(keys,z+4.5f)+Vector3.up*.6f;
                    if(Mathf.Abs(z-gate)<.01f)p.Original=originalWait;
                }
                plan.Add(p);
            }
            // Preserve lane order through the next bottleneck: left approaches take its left
            // corridor and the right approach takes its right corridor. Reuse proven jump geometry.
            var paired=old[a?"BotRoute_B":b?"BotRoute_A":"BotRoute_C"];
            int pairedJump=Array.FindIndex(paired,w=>w.IsJump && w.transform.position.z> -70 && w.transform.position.z< -66);
            int pairedEnd=Array.FindIndex(paired,pairedJump+1,w=>Mathf.Abs(w.transform.position.z+38.7f)<.1f);
            plan.AddRange(paired.Skip(pairedJump).Take(pairedEnd-pairedJump).Select(w=>Copy(w,!a&&!b)));
            if(!a&&!b)plan[plan.Count-(pairedEnd-pairedJump)].Pos=On(.5f,-67.95f);
            plan.AddRange(source.Skip(rejoin).Select(w=>Copy(w)));
            plans.Add(route,plan);
            // Validate the widened region plus its entry and departure jumps.
            int first=entry-1;
            int last=plan.FindIndex(first+1,p=>p.Pos.z> -63);
            for(int i=first;i<last;i++)
            {
                var x=plan[i];var y=plan[i+1];
                if(x.Action==BotWaypoint.Action.Jump)continue;
                float length=BotNavGraph.Flat(y.Pos-x.Pos).magnitude;
                for(int k=0,steps=Mathf.Max(1,Mathf.CeilToInt(length/.25f));k<=steps;k++)
                {
                    var p=Vector3.Lerp(x.Pos,y.Pos,k/(float)steps);
                    if(p.z> -67.96f)continue;
                    var dir=BotNavGraph.Flat(y.Pos-x.Pos).normalized;
                    var side=Vector3.Cross(Vector3.up,dir);
                    foreach(float offset in new[]{-y.Lane*.5f,0,y.Lane*.5f})
                    {
                        Vector3 q=p+side*offset;
                        if(!land.Raycast(new Ray(q+Vector3.up*.45f,Vector3.down),out var hit,1.2f) || hit.normal.y<.65f)
                        {issues.Add($"{route.name} segment {i}: unsupported {q:F2}");break;}
                        foreach(var c in Physics.OverlapCapsule(q+Vector3.up*.55f,q+Vector3.up*1.4f,.3f,
                            Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore))
                        {
                            if(BotWorld.IsHazard(c) || BotWorld.IsRideablePlatform(c))continue;
                            if(c.ClosestPoint(q+Vector3.up*.85f).y<=q.y+.3f)continue;
                            issues.Add($"{route.name} segment {i}: blocked by {c.name} at {q:F2}");break;
                        }
                    }
                }
            }
        }
        var stats=AssetDatabase.FindAssets("t:PlayerStats",new[]{"Assets/RC/Stats"}).Select(g=>AssetDatabase.LoadAssetAtPath<PlayerStats>(AssetDatabase.GUIDToAssetPath(g))).ToArray();
        foreach(var pair in plans)
            for(int i=0;i+1<pair.Value.Count;i++)
            {
                var a=pair.Value[i];var b=pair.Value[i+1];if(a.Action!=BotWaypoint.Action.Jump || a.Pos.z< -105 || a.Pos.z> -38)continue;
                foreach(var s in stats)
                {
                    float peak=s.maxJumpHeight*s.maxJumpHeight/(2*s.gravity),dy=b.Pos.y-a.Pos.y;
                    float reach=dy>peak*.9f?0:Mathf.Max(s.topSpeed,s.runningTopSpeed)*(s.maxJumpHeight/s.gravity+Mathf.Sqrt(2*(peak-dy)/s.fallGravity))*.9f;
                    if(BotNavGraph.Flat(b.Pos-a.Pos).magnitude>reach)issues.Add(pair.Key.name+" jump "+i+" exceeds "+s.name);
                }
            }
        System.IO.File.WriteAllText("Temp/BotIslandWidthPlan.json",JsonConvert.SerializeObject(new {issues,
            routes=plans.Select(pair=>new {name=pair.Key.name,points=pair.Value.Select(p=>new {x=p.Pos.x,y=p.Pos.y,z=p.Pos.z,action=p.Action.ToString()})})},Formatting.Indented));
        var summary=plans.Select(pair=>new {route=pair.Key.name,before=old[pair.Key.name].Length,after=pair.Value.Count,
            xMin=pair.Value.Where(p=>p.Pos.z>-99&&p.Pos.z< -75).Min(p=>p.Pos.x),
            xMax=pair.Value.Where(p=>p.Pos.z>-99&&p.Pos.z< -75).Max(p=>p.Pos.x)}).ToArray();
        if(!apply || issues.Count>0)return new {applied=false,summary,issues,report="Temp/BotIslandWidthPlan.json"};
        Undo.IncrementCurrentGroup();int group=Undo.GetCurrentGroup();Undo.SetCurrentGroupName("Spread Bot Routes Across Dumbbell Island");
        try
        {
            foreach(var pair in plans)
            {
                var keep=new HashSet<BotWaypoint>(pair.Value.Where(p=>p.Original!=null).Select(p=>p.Original));
                foreach(var w in old[pair.Key.name])if(!keep.Contains(w))Undo.DestroyObjectImmediate(w.gameObject);
                for(int i=0;i<pair.Value.Count;i++)
                {
                    var p=pair.Value[i];var w=p.Original!=null?p.Original:BotRouteTools.CreateWaypoint(pair.Key.transform,p.Pos);
                    Undo.RecordObject(w.transform,"Place Island Route");w.transform.position=p.Pos;w.transform.SetSiblingIndex(i);
                    Undo.RecordObject(w,"Set Island Route Clearance");w.action=p.Action;w.radius=p.Radius;w.laneWidth=p.Lane;
                    if(p.Watch.HasValue)
                    {
                        if(w.watchPoint==null)
                        {var go=new GameObject("Watch");Undo.RegisterCreatedObjectUndo(go,"Create Hazard Watch");go.transform.SetParent(w.transform);w.watchPoint=go.transform;}
                        Undo.RecordObject(w.watchPoint,"Watch Own Lane");w.watchPoint.position=p.Watch.Value;
                    }
                    Undo.RecordObject(w.gameObject,"Name Route Point");w.name=$"WP_{i:00}_{w.action}";
                }
            }
            EditorSceneManager.MarkSceneDirty(scene);
        }
        catch{Undo.RevertAllDownToGroup(group);throw;}
        finally{Undo.CollapseUndoOperations(group);}
        return new {applied=true,summary,issues};
    }
}
