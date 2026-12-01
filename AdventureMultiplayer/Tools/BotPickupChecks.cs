// Run without importing into Assets:
// unity command script run --file Tools/BotPickupChecks.cs --entry BotPickupChecks.Run
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using AdventureMultiplayer;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

public static class BotPickupChecks
{
    public static object InspectScene()
    {
        var results = new List<object>();
        foreach (var route in Object.FindObjectsByType<BotRoute>(FindObjectsSortMode.None))
        {
            var points = route.Points;
            var nodes = points.Select(wp => new BotNavGraph.Node { Pos = wp.transform.position, Wp = wp }).ToArray();
            var path = new List<BotNavGraph.Edge>();
            for (int i = 0; i + 1 < nodes.Length; i++)
                path.Add(new BotNavGraph.Edge { From = nodes[i], To = nodes[i + 1],
                    Move = points[i].action switch { BotWaypoint.Action.Careful => BotNavGraph.Move.Careful,
                        BotWaypoint.Action.Jump => BotNavGraph.Move.Jump,
                        BotWaypoint.Action.DoubleJump => BotNavGraph.Move.DoubleJump, _ => BotNavGraph.Move.Walk },
                    Hazards = Array.Empty<Collider>(), Length = Vector3.Distance(nodes[i].Pos, nodes[i + 1].Pos) });
            foreach (var box in Object.FindObjectsByType<NetworkedPowerUpBox>(FindObjectsSortMode.None))
            {
                for (int i = 0; i < Mathf.Min(40, path.Count); i++)
                    if (BotPickupPlanner.TryPlan(path, i, nodes[i].Pos, box.CollectionPoint, 14, 3, 7, 0.8f, out var trip))
                    {
                        results.Add(new { route = route.name, pickup = box.name, fromWaypoint = i,
                            rejoinEdge = trip.EdgeIndex, extraSeconds = trip.ExtraSeconds });
                        break;
                    }
            }
        }
        return new { scene = SceneManager.GetActiveScene().path, eligiblePickups = results };
    }

    public static object Run()
    {
        if (Application.isPlaying) throw new InvalidOperationException("Run these checks in Edit Mode.");
        var active = SceneManager.GetActiveScene();
        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
        var root = new GameObject("Pickup test fixtures");
        SceneManager.MoveGameObjectToScene(root, scene);
        var origin = new Vector3(10000f, 0f, 10000f);
        var checks = new List<string>();
        var raceInstance = typeof(RaceManager).GetField("<Instance>k__BackingField", BindingFlags.Static | BindingFlags.NonPublic);
        var originalRaceManager = RaceManager.Instance;
        void Check(bool condition, string name)
        {
            if (!condition) throw new Exception("FAIL: " + name);
            checks.Add(name);
        }
        GameObject Box(string name, Vector3 p, Vector3 size)
        {
            var go = new GameObject(name);
            go.transform.SetParent(root.transform);
            go.transform.position = origin + p;
            go.AddComponent<BoxCollider>().size = size;
            return go;
        }
        try
        {
            var floor = Box("floor", new Vector3(0, -0.1f, 6), new Vector3(30, 0.2f, 30));
            var nodes = new List<BotNavGraph.Node>();
            foreach (float z in new[] { 0f, 2f, 5f, 9f, 13f })
            {
                var go = new GameObject("test waypoint");
                go.transform.SetParent(root.transform);
                go.transform.position = origin + new Vector3(0, 0.3f, z);
                nodes.Add(new BotNavGraph.Node { Pos = go.transform.position, Wp = go.AddComponent<BotWaypoint>() });
            }
            var path = new List<BotNavGraph.Edge>();
            for (int i = 0; i + 1 < nodes.Count; i++)
                path.Add(new BotNavGraph.Edge { From = nodes[i], To = nodes[i + 1],
                    Move = BotNavGraph.Move.Walk, Hazards = Array.Empty<Collider>(),
                    Length = Vector3.Distance(nodes[i].Pos, nodes[i + 1].Pos) });
            var positions = nodes.Select(n => n.Wp.transform.position).ToArray();
            bool Plan(float x, float z, out BotPickupPlanner.Trip trip) =>
                BotPickupPlanner.TryPlan(path, 0, nodes[0].Pos, origin + new Vector3(x, 1.3f, z),
                    14f, 3f, 7f, 0.8f, out trip);
            Physics.SyncTransforms();
            Check(Plan(1, 6, out var good), "find pickup beyond the next short waypoint");
            var raisedRoot = origin + new Vector3(0, 1.05f, 0);
            Check(BotPickupPlanner.TryPlan(path, 0, raisedRoot, origin + new Vector3(1, 1.3f, 6),
                14f, 3f, 7f, 0.8f, out var raisedTrip), "plan pickups from the actual elevated bot root");
            Check(BotPickupPlanner.CanWalk(raisedRoot, raisedTrip.Pickup),
                "keep the pickup trip valid when safety checks use the bot root");
            Check(good.EdgeIndex >= 2 && good.Rejoin.z > good.Pickup.z,
                "rejoin the forward path after the pickup");
            Check(!Plan(1, -2, out _), "ignore pickups behind the bot");
            Check(!Plan(6, 6, out _), "ignore pickups far beside the path");
            Check(!BotPickupPlanner.TryPlan(path, 0, nodes[0].Pos, origin + new Vector3(2, 1.3f, 6),
                14, 3, 7, 0, out _), "respect the extra travel budget");
            path[1].Move = BotNavGraph.Move.Jump;
            Check(!Plan(1, 6, out _), "do not shortcut across a jump");
            path[1].Move = BotNavGraph.Move.Walk;
            nodes[3].Wp.action = BotWaypoint.Action.Careful;
            Check(!Plan(1, 8, out _), "rejoin before narrow bridge ground");
            nodes[3].Wp.action = BotWaypoint.Action.Wait;
            Check(!Plan(1, 8, out _), "do not bypass a designed wait");
            nodes[3].Wp.action = BotWaypoint.Action.Walk;
            var wall = Box("return path blocker", Vector3.Lerp(good.Pickup, good.Rejoin, 0.6f) - origin + Vector3.up * 0.7f,
                new Vector3(0.4f, 2f, 0.25f));
            Physics.SyncTransforms();
            Check(BotPickupPlanner.CanWalk(nodes[0].Pos, good.Pickup), "outbound leg remains clear in return-path test");
            Check(!Plan(1, 6, out _), "reject a pickup whose return path is blocked");
            Object.DestroyImmediate(wall);
            floor.SetActive(false);
            Box("near bank", new Vector3(0, -0.1f, 0), new Vector3(30, 0.2f, 4));
            Box("far bank", new Vector3(0, -0.1f, 10), new Vector3(30, 0.2f, 12));
            Physics.SyncTransforms();
            Check(!Plan(1, 6, out _), "reject a pickup across unsupported ground");
            floor.SetActive(true);
            Physics.SyncTransforms();
            var botObject = new GameObject("test bot");
            botObject.transform.SetParent(root.transform);
            botObject.transform.position = nodes[0].Pos;
            var brain = botObject.AddComponent<RaceBotBrain>();
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            void Set(string name, object value) => typeof(RaceBotBrain).GetField(name, flags).SetValue(brain, value);
            object Get(string name) => typeof(RaceBotBrain).GetField(name, flags).GetValue(brain);
            object Call(string name, params object[] args) => typeof(RaceBotBrain).GetMethod(name, flags).Invoke(brain, args);
            Set("m_input", botObject.GetComponent<AIPlayerInputManager>());
            Set("m_skill", BotSkill.For(BotDifficulty.Medium));
            Set("m_runSpeed", 5f);
            ((List<BotNavGraph.Edge>)Get("m_path")).AddRange(path);
            Set("m_pickupTrip", good);
            Set("m_hasPickupTrip", true);
            Set("m_detourUntil", Time.time + 5f);
            Check((bool)Call("SteerPickupTrip", good.Pickup) && (bool)Get("m_returningFromPickup"),
                "return to the route when another racer takes the pickup");
            Call("SteerPickupTrip", good.Rejoin);
            Check(!(bool)Get("m_hasPickupTrip") && (int)Get("m_pathIdx") == good.EdgeIndex,
                "complete the trip on the selected forward edge");
            Set("m_hasPickupTrip", true);
            Call("RequestReplan", "test teleport", false);
            Check(!(bool)Get("m_hasPickupTrip"), "cancel pickup steering when the bot teleports or replans");
            Set("m_pathIdx", 0);
            var player = botObject.AddComponent<PLAYERTWO.PlatformerProject.Player>();
            Set("m_player", player);
            var raceObject = new GameObject("test race manager");
            raceObject.transform.SetParent(root.transform);
            raceInstance.SetValue(null, raceObject.AddComponent<RaceManager>());
            float Utility(PowerUpType type) => (float)Call("PowerUpUtility", type);
            Check(Utility(PowerUpType.SpeedBoost) > 0.5f, "use speed boost on a clear straight stretch");
            path[1].Move = BotNavGraph.Move.Careful;
            Check(Utility(PowerUpType.SpeedBoost) == 0f, "hold speed boost before a bridge");
            path[1].Move = BotNavGraph.Move.Walk;
            Set("m_hasPickupTrip", true);
            Check(Utility(PowerUpType.SpeedBoost) == 0f, "hold speed boost during pickup steering");
            Set("m_hasPickupTrip", false);
            path[0].Hazards = new[] { floor.GetComponent<Collider>() };
            Check(Utility(PowerUpType.Shield) > 0.5f && Utility(PowerUpType.Invisible) > 0.5f,
                "use defensive items when a hazard is approaching");
            Check(nodes.Select((n, i) => n.Wp.transform.position == positions[i]).All(v => v),
                "authored waypoint positions stay unchanged");
            return new { passed = checks.Count, checks };
        }
        finally
        {
            raceInstance.SetValue(null, originalRaceManager);
            Object.DestroyImmediate(root);
            EditorSceneManager.CloseScene(scene, true);
            if (active.IsValid() && active.isLoaded) SceneManager.SetActiveScene(active);
        }
    }
}
