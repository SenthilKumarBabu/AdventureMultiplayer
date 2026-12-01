// unity command script run --file Tools/BotProgressChecks.cs --entry BotProgressChecks.Run
using System;
using System.Collections.Generic;
using System.Reflection;
using AdventureMultiplayer;
using PLAYERTWO.PlatformerProject;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

public static class BotProgressChecks
{
    public static object Run()
    {
        if (Application.isPlaying) throw new Exception("Run in Edit Mode.");
        var active = SceneManager.GetActiveScene();
        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
        var root = new GameObject("Progress check fixtures");
        SceneManager.MoveGameObjectToScene(root, scene);
        var origin = new Vector3(10000, 0.3f, 10000);
        var checks = new List<string>();
        void Check(bool value, string name) { if (!value) throw new Exception("FAIL: " + name); checks.Add(name); }
        GameObject Make(string name) { var go = new GameObject(name); go.transform.SetParent(root.transform); return go; }
        var floor = Make("floor"); floor.transform.position = origin + new Vector3(0, -0.4f, 10);
        floor.AddComponent<BoxCollider>().size = new Vector3(30, 0.2f, 50);
        try
        {
            Vector3 stallAnchor = origin;
            float stallSince = -1f;
            Check(!BotRouteProgress.IsStalled(origin, 0f, ref stallAnchor, ref stallSince), "start a stall observation");
            Check(!BotRouteProgress.IsStalled(origin + new Vector3(.3f, 2f, .2f), 5f, ref stallAnchor, ref stallSince),
                "allow a brief recovery hop");
            Check(BotRouteProgress.IsStalled(origin + new Vector3(.2f, 0f, .3f), 11f, ref stallAnchor, ref stallSince),
                "hops and local jitter cannot hide a ten-second stall");
            Check(!BotRouteProgress.IsStalled(origin + Vector3.forward * 2f, 12f, ref stallAnchor, ref stallSince),
                "real travel restarts the stall observation");
            var nodes = new List<BotNavGraph.Node>();
            for (int i = 0; i < 5; i++)
            {
                var wp = Make("waypoint").AddComponent<BotWaypoint>(); wp.radius = 0.45f; wp.laneWidth = 0;
                wp.transform.position = origin + Vector3.forward * i * 4;
                nodes.Add(new BotNavGraph.Node { Id = i, Lane = 0, LaneIdx = i, Wp = wp, Pos = wp.transform.position,
                    CostToGoal = (16f - i * 4) / 7f, IsGoal = i == 4 });
            }
            var edges = new List<BotNavGraph.Edge>();
            for (int i = 0; i < 4; i++)
            {
                var edge = new BotNavGraph.Edge { From = nodes[i], To = nodes[i + 1], Move = BotNavGraph.Move.Walk,
                    Length = 4, BaseCost = 4f / 7f, Hazards = Array.Empty<Collider>() };
                edges.Add(edge); nodes[i].Out.Add(edge); nodes[i + 1].In.Add(edge);
            }
            Physics.SyncTransforms();
            var movingSupport = Make("moving support fixture");
            movingSupport.transform.position = origin + new Vector3(20, -4, 0);
            var supportCollider = movingSupport.AddComponent<BoxCollider>(); supportCollider.size = new Vector3(3, .2f, 3);
            movingSupport.AddComponent<DynamicPlatform>(); Physics.SyncTransforms();
            Check(BotRouteProgress.HasMovingSupport(supportCollider, origin + Vector3.right * 20),
                "recognize an authored point on the same board after it swings down four metres");
            Check(!BotRouteProgress.HasMovingSupport(supportCollider, origin + Vector3.right * 25),
                "do not accept a waypoint beyond the moving board");
            Check(BotRouteProgress.PassedOrdinaryWaypoint(edges[0], edges[1], origin + Vector3.forward * 6, 4),
                "advance after overshooting a small ordinary waypoint by two metres");
            Check(!BotRouteProgress.PassedOrdinaryWaypoint(edges[0], edges[1], origin + new Vector3(4, 0, 6), 4),
                "do not skip waypoints when far beside the route");
            Check(!BotRouteProgress.PassedOrdinaryWaypoint(edges[0], edges[1], origin + new Vector3(0, 4, 6), 4),
                "do not confuse a different floor with forward progress");
            nodes[1].Wp.action = BotWaypoint.Action.Wait;
            Check(!BotRouteProgress.PassedOrdinaryWaypoint(edges[0], edges[1], origin + Vector3.forward * 6, 4), "keep designed waits precise");
            nodes[1].Wp.action = BotWaypoint.Action.Walk;
            edges[1].Move = BotNavGraph.Move.Jump;
            Check(!BotRouteProgress.PassedOrdinaryWaypoint(edges[0], edges[1], origin + Vector3.forward * 6, 4), "keep take-offs precise");
            edges[1].Move = BotNavGraph.Move.Walk; edges[0].Move = BotNavGraph.Move.Jump;
            Check(!BotRouteProgress.PassedOrdinaryWaypoint(edges[0], edges[1], origin + Vector3.forward * 6, 4), "keep jump landings precise");
            edges[0].Move = BotNavGraph.Move.Careful;
            Check(!BotRouteProgress.PassedOrdinaryWaypoint(edges[0], edges[1], origin + Vector3.forward * 6, 4), "keep narrow crossings precise");
            Check(BotRouteProgress.PassedCarefulWaypoint(edges[0], edges[1], origin + Vector3.forward * 6),
                "continue forward after a small overshoot on a supported narrow crossing");
            Check(!BotRouteProgress.PassedCarefulWaypoint(edges[0], edges[1], origin + new Vector3(2, 0, 6)),
                "keep narrow overshoot recovery inside its small corridor");
            edges[1].Move = BotNavGraph.Move.Jump;
            Check(!BotRouteProgress.PassedCarefulWaypoint(edges[0], edges[1], origin + Vector3.forward * 6),
                "narrow overshoot recovery cannot bypass a takeoff");
            edges[1].Move = BotNavGraph.Move.Walk;
            nodes[1].Wp.action = BotWaypoint.Action.Wait;
            Check(!BotRouteProgress.PassedCarefulWaypoint(edges[0], edges[1], origin + Vector3.forward * 6),
                "narrow overshoot recovery cannot bypass a wait");
            nodes[1].Wp.action = BotWaypoint.Action.Walk;
            floor.SetActive(false); Physics.SyncTransforms();
            Check(!BotRouteProgress.PassedCarefulWaypoint(edges[0], edges[1], origin + Vector3.forward * 6),
                "reject narrow overshoot recovery over unsupported ground");
            floor.SetActive(true); Physics.SyncTransforms();
            edges[0].Move = BotNavGraph.Move.Walk;
            var route = Make("test route").AddComponent<BotRoute>();
            var ctor = typeof(BotNavGraph).GetConstructor(BindingFlags.Instance | BindingFlags.NonPublic, null,
                new[] { typeof(List<BotRoute>) }, null);
            var graph = (BotNavGraph)ctor.Invoke(new object[] { new List<BotRoute> { route } });
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            ((List<BotNavGraph.Node>)typeof(BotNavGraph).GetField("m_nodes", flags).GetValue(graph)).AddRange(nodes);
            Vector3 overshoot = origin + Vector3.forward * 9.8f;
            Check(graph.FindCheckpointResumeNode(overshoot + Vector3.up*.75f, nodes[4].Pos, edges[1]) == nodes[4],
                "pushed racer chooses checkpoint-facing progress instead of its old waypoint");
            var laterWp = Make("beyond checkpoint").AddComponent<BotWaypoint>();
            var later = new BotNavGraph.Node {Wp=laterWp,Pos=origin+Vector3.forward*20,Lane=0,LaneIdx=5,CostToGoal=0};
            var graphNodes=(List<BotNavGraph.Node>)typeof(BotNavGraph).GetField("m_nodes",flags).GetValue(graph);
            graphNodes.Add(later);
            Check(graph.FindCheckpointResumeNode(overshoot, nodes[4].Pos, edges[1]) == nodes[4],
                "recovery cannot select a node past the next checkpoint");
            var alternateWp=Make("alternate forward lane").AddComponent<BotWaypoint>();
            var alternate=new BotNavGraph.Node {Wp=alternateWp,Pos=origin+new Vector3(2,0,15),Lane=1,LaneIdx=1,CostToGoal=.2f};
            graphNodes.Add(alternate);
            var recoveryWall=Make("rejoin wall");recoveryWall.transform.position=origin+new Vector3(0,.7f,13);
            recoveryWall.AddComponent<BoxCollider>().size=new Vector3(1,2,.2f);Physics.SyncTransforms();
            Check(graph.FindCheckpointResumeNode(overshoot,nodes[4].Pos,edges[1])==alternate,
                "recovery changes lanes toward checkpoint when old lane is blocked");
            alternate.Pos=origin+new Vector3(2,4,15);
            Check(graph.FindCheckpointResumeNode(overshoot,nodes[4].Pos,edges[1])==nodes[3],
                "recovery rejects a nearby route on another floor");
            floor.SetActive(false);Physics.SyncTransforms();
            Check(graph.FindCheckpointResumeNode(overshoot,nodes[4].Pos,edges[1])==null,
                "no checkpoint-facing rejoin across missing ground");
            floor.SetActive(true);Object.DestroyImmediate(recoveryWall);graphNodes.Remove(alternate);graphNodes.Remove(later);Physics.SyncTransforms();
            Check(graph.FindResumeNode(overshoot, true) == nodes[2], "fixture reproduces nearest-node backward recovery");
            Check(graph.FindResumeNode(overshoot, true, edges[1]) == nodes[3], "rejoin ahead instead of returning to a passed node");
            Check(graph.FindResumeNode(origin + Vector3.forward * 20, true, edges[1]) == null,
                "forward recovery has no fallback to a node behind the bot");
            Check(graph.FindResumeNode(origin + Vector3.forward * 0.2f, true) == nodes[0], "respawn can reset progress to an earlier checkpoint");
            nodes[2].Wp.action = BotWaypoint.Action.Wait;
            Check(graph.FindResumeNode(origin + Vector3.forward * 6, false, edges[1], nodes[2]) == nodes[2],
                "rejoin does not bypass the next required gate");
            nodes[2].Wp.action = BotWaypoint.Action.Walk;
            var otherLaneBehind = new BotNavGraph.Node { Lane = 1, LaneIdx = 100, Pos = origin + new Vector3(0.5f, 0, 9) };
            Check(!BotRouteProgress.CanResumeAt(otherLaneBehind, overshoot, edges[1]), "changing lanes does not bypass forward progress checks");
            var bot = Make("test bot"); bot.transform.position = overshoot;
            var brain = bot.AddComponent<RaceBotBrain>(); var player = bot.AddComponent<Player>();
            var input = bot.GetComponent<AIPlayerInputManager>();
            void Set(string name, object value) => typeof(RaceBotBrain).GetField(name, flags).SetValue(brain, value);
            object Get(string name) => typeof(RaceBotBrain).GetField(name, flags).GetValue(brain);
            object Call(string name, params object[] args) => typeof(RaceBotBrain).GetMethod(name, flags).Invoke(brain, args);
            Set("m_player", player); Set("m_input", input); Set("m_skill", BotSkill.For(BotDifficulty.Medium));
            Set("m_currentSpeed", 1f);
            var path = (List<BotNavGraph.Edge>)Get("m_path"); path.AddRange(edges.GetRange(1, 3));
            object[] rejoinArgs = { overshoot, null };
            Check(typeof(RaceBotBrain).GetMethod("FindForwardRejoin", flags).Invoke(brain, rejoinArgs) == nodes[3],
                "brain resumes on the next reachable point of its existing plan");
            bot.transform.position = origin + Vector3.forward * 6;
            Set("m_approach", nodes[1]);
            Call("Steer");
            Check(Get("m_approach") == null && input.desiredMoveDirection.z >= 0,
                "overshooting a rejoin target continues forward without turning back");
            Set("m_hasPickupTrip", true); Set("m_returningFromPickup", true);
            Set("m_pickupTrip", new BotPickupPlanner.Trip { Rejoin = origin + Vector3.forward * 6, EdgeIndex = 0 });
            Set("m_detourUntil", Time.time + 10); Set("m_nextPickupSafetyCheck", Time.time + 10);
            bot.transform.position = origin + Vector3.forward * 8;
            Call("SteerPickupTrip", bot.transform.position);
            Check(!(bool)Get("m_hasPickupTrip"), "overshooting a pickup rejoin target does not send the bot back");
            bot.transform.position = origin;
            Check(!BotRouteProgress.TryGetSafeBackup(origin, Vector3.forward, out _), "slow progress on clear ground never starts a backup");
            var wall = Make("solid blockage"); wall.transform.position = origin + new Vector3(0, 0.7f, 0.9f);
            wall.AddComponent<BoxCollider>().size = new Vector3(2, 2, 0.2f); Physics.SyncTransforms();
            Check(BotRouteProgress.TryGetSafeBackup(origin, Vector3.forward, out var backward) && backward == Vector3.back,
                "a confirmed solid blockage and clear retreat permit a backup");
            input.desiredMoveDirection = Vector3.forward; Set("m_stuckLevel", 1); Set("m_lastStuckPos", origin);
            Set("m_nextStuckCheck", Time.time - 1); Set("m_currentSpeed", 1f);
            Call("CheckStuck");
            Check((float)Get("m_backUpUntil") > Time.time && (Vector3)Get("m_backUpDirection") == Vector3.back,
                "stuck recovery caches a safe world-space retreat direction");
            bot.transform.rotation = Quaternion.Euler(0, 180, 0); Physics.SyncTransforms();
            Call("SteerBackup");
            Check(input.desiredMoveDirection.z < 0, "turning the bot during backup cannot flip the retreat direction");
            var rearWall = Make("rear blockage"); rearWall.transform.position = origin + new Vector3(0, 0.7f, -0.9f);
            rearWall.AddComponent<BoxCollider>().size = new Vector3(2, 2, 0.2f); Physics.SyncTransforms();
            Check(!BotRouteProgress.TryGetSafeBackup(origin, Vector3.forward, out _), "do not back into another obstacle");
            Call("SteerBackup"); Check((float)Get("m_backUpUntil") == 0, "cancel an active backup if the retreat becomes blocked");
            Object.DestroyImmediate(rearWall);
            floor.transform.position = origin + new Vector3(0, -0.4f, 25.1f); Physics.SyncTransforms();
            Check(!BotRouteProgress.TryGetSafeBackup(origin + Vector3.forward * 0.5f, Vector3.forward, out _), "do not back off a ledge");
            floor.transform.position = origin + new Vector3(0, -0.4f, 10); Object.DestroyImmediate(wall); Physics.SyncTransforms();
            // A replan that starts exactly at a take-off must still fire the jump once.
            bot.transform.rotation = Quaternion.identity; bot.transform.position = nodes[1].Pos;
            path.Clear(); path.AddRange(edges.GetRange(1, 3)); Set("m_pathIdx", 0); Set("m_approach", null);
            edges[1].Move = BotNavGraph.Move.Jump; nodes[1].Wp.action = BotWaypoint.Action.Jump;
            Set("m_needsEntryAction", true); Set("m_jumped", false); input.jumpQueued = false;
            Call("Steer"); Check(input.jumpQueued, "a replan starting at a take-off fires the required jump");
            input.jumpQueued = false; Call("Steer"); Check(!input.jumpQueued, "do not queue the entry jump repeatedly");
            bot.transform.position = nodes[2].Pos; Set("m_jumpTime", Time.time - 1); input.jumpQueued = false;
            Call("Steer"); Check(!input.jumpQueued && (int)Get("m_pathIdx") == 1, "landing completes the jump without another take-off");
            edges[1].Move = BotNavGraph.Move.Walk; nodes[1].Wp.action = BotWaypoint.Action.Wait;
            bot.transform.position = nodes[1].Pos; Set("m_pathIdx", 0); Set("m_needsEntryAction", true);
            int waits = (int)Get("m_waits"); Call("Steer");
            Check((int)Get("m_waits") == waits + 1, "a replan starting at a wait still checks its gate");
            nodes[1].Wp.waitFor = BotWaypoint.WaitFor.Footing;
            floor.SetActive(false); Physics.SyncTransforms();
            Set("m_waiting", true); Set("m_waitStart", Time.time - 5f); Set("m_impatientAt", Time.time - .1f);
            Check(!(bool)Call("GateClear", nodes[1], path[0]),
                "impatience and a hazard timeout cannot commit to a missing landing");
            floor.SetActive(true); Physics.SyncTransforms();
            nodes[1].Wp.waitFor = BotWaypoint.WaitFor.HazardClear; Set("m_waiting", false);
            nodes[1].Wp.action = BotWaypoint.Action.Walk;
            var lanes = new List<BotNavGraph.Node>[2];
            var laneGraph = (BotNavGraph)ctor.Invoke(new object[] { new List<BotRoute> { route, route } });
            var all = (List<BotNavGraph.Node>)typeof(BotNavGraph).GetField("m_nodes", flags).GetValue(laneGraph);
            var targetLanes = (List<BotNavGraph.Node>[])typeof(BotNavGraph).GetField("m_lanes", flags).GetValue(laneGraph);
            for (int l = 0; l < 2; l++)
            {
                lanes[l] = new List<BotNavGraph.Node>();
                for (int i = 0; i < 4; i++)
                {
                    var wp = Make("lane waypoint").AddComponent<BotWaypoint>();
                    wp.transform.position = origin + new Vector3(l, 0, i * 4 - l);
                    var n = new BotNavGraph.Node { Wp = wp, Pos = wp.transform.position, Lane = l, LaneIdx = i, Id = all.Count };
                    all.Add(n); lanes[l].Add(n);
                }
                targetLanes[l] = lanes[l];
            }
            typeof(BotNavGraph).GetMethod("BuildCrossLinks", flags).Invoke(laneGraph, null);
            Check(lanes[0][1].Out.Exists(e => e.CrossLane && e.To == lanes[1][2]),
                "lane changes select a forward node instead of the closer node behind");
            Check(!lanes[0][1].Out.Exists(e => e.CrossLane && e.To == lanes[1][1]),
                "cross-lane graph links cannot introduce a backward step");
            path.Clear();
            BotNavGraph.Node prior = null;
            for (int i = 0; i <= 10; i++)
            {
                var wp = Make("dense waypoint").AddComponent<BotWaypoint>(); wp.radius = 0.1f; wp.laneWidth = 0;
                wp.transform.position = origin + Vector3.forward * i * 0.5f;
                var n = new BotNavGraph.Node { Wp = wp, Pos = wp.transform.position };
                if (prior != null) path.Add(new BotNavGraph.Edge { From = prior, To = n,
                    Move = BotNavGraph.Move.Walk, Hazards = Array.Empty<Collider>(), Length = 0.5f });
                prior = n;
            }
            bot.transform.position = origin + Vector3.forward * 3.2f;
            Set("m_pathIdx", 0); Set("m_approach", null); Set("m_needsEntryAction", false);
            Set("m_currentSpeed", 1f); Call("Steer");
            Check((int)Get("m_pathIdx") >= 6 && input.desiredMoveDirection.z > 0,
                "catch up several dense waypoints in one frame without a backward steering pulse");
            return new { passed = checks.Count, checks };
        }
        finally
        {
            Object.DestroyImmediate(root); EditorSceneManager.CloseScene(scene, true);
            if (active.IsValid() && active.isLoaded) SceneManager.SetActiveScene(active);
        }
    }

    // Exercise the real recovery path against a spawned test racer. This intentionally
    // respawns one bot; run it before beginning a timed smoke observation.
    public static object AirborneRecovery()
    {
        if (!Application.isPlaying || Time.time < 12f) throw new Exception("Requires a running test race for at least 12 seconds.");
        var brain = Object.FindFirstObjectByType<RaceBotBrain>();
        if (brain == null) throw new Exception("No spawned test bot.");
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        void Set(string name, object value) => typeof(RaceBotBrain).GetField(name, flags).SetValue(brain, value);
        int Respawns() => (int)typeof(RaceBotBrain).GetField("m_forcedRespawns", flags).GetValue(brain);
        var player = brain.GetComponent<Player>();
        typeof(Entity<Player>).GetProperty("isGrounded").SetValue(player, false);
        Set("m_waiting", false); Set("m_alignStart", Time.time - 2f); Set("m_currentSpeed", 1f);
        Set("m_nextStuckCheck", Time.time - 1f); Set("m_stallAnchor", brain.transform.position);
        Set("m_stallSince", Time.time - 11f);
        brain.GetComponent<AIPlayerInputManager>().desiredMoveDirection = Vector3.forward;
        int before = Respawns();
        typeof(RaceBotBrain).GetMethod("CheckStuck", flags).Invoke(brain, null);
        if (Respawns() != before + 1) throw new Exception("Airborne stall did not recover.");
        return new { passed = 1, check = "recover an airborne wall hang despite an expired jump alignment" };
    }
}
