// Run against a local test host. Scratch results are written under Temp.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using AdventureMultiplayer;
using Newtonsoft.Json;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

public static class CheckpointPlayChecks
{
    const BindingFlags Flags = BindingFlags.Instance | BindingFlags.NonPublic;
    static object Get(RaceBotBrain b, string field) => typeof(RaceBotBrain).GetField(field, Flags).GetValue(b);
    static void Set(RaceBotBrain b, string field, object value) => typeof(RaceBotBrain).GetField(field, Flags).SetValue(b, value);
    public static object CloseEditTestLevel()
    {
        var scene = UnityEngine.SceneManagement.SceneManager.GetSceneByPath("Assets/RC/Scenes/DeathRunL1.unity");
        return !scene.IsValid() || !scene.isLoaded || UnityEditor.SceneManagement.EditorSceneManager.CloseScene(scene, true);
    }
    public static object Inspect() => RaceManager.Instance.Checkpoints.Select((cp, i) => new {
        order = i + 1, cp.index, cp.name, cp.isFinishLine, position = cp.transform.position.ToString(),
        bounds = cp.GetComponent<Collider>()?.bounds.ToString()
    }).ToArray();
    public static object InspectFailures() => Object.FindObjectsByType<RaceBotBrain>(FindObjectsInactive.Include, FindObjectsSortMode.None).Select(b => {
        var path = (List<BotNavGraph.Edge>)Get(b, "m_path");
        int idx = (int)Get(b, "m_pathIdx");
        var e = idx < path.Count ? path[idx] : null;
        var player = b.GetComponent<PLAYERTWO.PlatformerProject.Player>();
        var input = b.GetComponent<AIPlayerInputManager>();
        return new { b.name, pos = b.transform.position.ToString(), player.isGrounded,
            ground = player.groundHit.collider?.name, state = player.states.current.GetType().Name,
            waiting = Get(b, "m_waiting"), blocker = Get(b, "m_lastBlocker"), align = Get(b, "m_alignStart"),
            blocked = BotRouteProgress.HasSolidObstacle(b.transform.position, input.desiredMoveDirection),
            edges = path.Skip(idx).Take(5).Select(edge => new { from = edge.From.Pos.ToString(), to = edge.To.Pos.ToString(),
                action = edge.Move.ToString(), toAction = edge.To.Wp.action.ToString(), edge.To.Wp.radius,
                hazards = edge.Hazards.Select(h => h == null ? null : h.name).ToArray() }).ToArray() };
    }).ToArray();

    sealed class Racer
    {
        public RaceBotBrain Brain;
        public string Name;
        public bool Passed;
        public int Assists;
        public double? Seconds;
        public float FurthestZ, LastProgress;
    }
    static List<Racer> s_racers;
    static readonly List<string> s_errors = new();
    static float s_start, s_nextSample;
    static int s_target;
    static bool s_running;
    static RaceBotBrain s_traceBot;
    static List<object> s_trace;
    static float s_nextTrace;
    const string Report = "Temp/checkpoint-play-check.json";

    public static object BeginTwoToThree() => Begin(1, 2);
    public static object EnsureBruno()
    {
        var bots = Object.FindObjectsByType<RaceBotBrain>(FindObjectsSortMode.None);
        if (bots.Any(b => b.name.Contains("Bruno"))) return "Bruno already present";
        if (!Unity.Netcode.NetworkManager.Singleton.IsServer) throw new Exception("Local host required");
        var prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>("Assets/RC/Prefabs/BrunoBot.prefab");
        var old = bots.First();
        var p = old.transform.position;
        old.GetComponent<Unity.Netcode.NetworkObject>().Despawn();
        var replacement = Object.Instantiate(prefab, p, Quaternion.identity);
        replacement.GetComponent<Unity.Netcode.NetworkObject>().Spawn();
        return "Replaced one test racer with Bruno for jump validation";
    }
    public static object TraceTwoToThree()
    {
        var result = Begin(1, 2);
        s_traceBot = s_racers.Select(r => r.Brain).FirstOrDefault(b => b.name.Contains("Bruno")) ??
            s_racers.Select(r => r.Brain).FirstOrDefault(b => b.name.Contains("Blaze")) ?? s_racers[0].Brain;
        s_trace = new List<object>(); s_nextTrace = 0f;
        EditorApplication.update += TraceTick;
        return result;
    }
    static void TraceTick()
    {
        if (!s_running || s_traceBot == null || EditorApplication.isPaused || Time.realtimeSinceStartup < s_nextTrace) return;
        s_nextTrace = Time.realtimeSinceStartup + .04f;
        var b = s_traceBot; var p = b.transform.position;
        if (p.z < -66 || p.z > -48) return;
        var player = b.GetComponent<PLAYERTWO.PlatformerProject.Player>();
        var input = b.GetComponent<AIPlayerInputManager>();
        var path = (List<BotNavGraph.Edge>)Get(b, "m_path"); int index = (int)Get(b, "m_pathIdx");
        var e = index < path.Count ? path[index] : null;
        s_trace.Add(new { t = Time.time, p.x, p.y, p.z, vx = player.lateralVelocity.x, vz = player.lateralVelocity.z,
            vy = player.verticalVelocity.y, dx = input.desiredMoveDirection.x, dz = input.desiredMoveDirection.z,
            input.runHeld, player.isGrounded, ground = player.groundHit.collider?.name,
            speed = Get(b, "m_currentSpeed"), airSpeed = Get(b, "m_airSpeed"),
            flight = Get(b, "m_bounceFlight") != null, move = e?.Move.ToString(), ty = e?.To.Pos.y, tz = e?.To.Pos.z,
            gravity = player.stats.current.gravity, fallGravity = player.stats.current.fallGravity, player.gravityMultiplier });
    }
    public static object BeginThreeToFinish() => Begin(2, 3);
    public static object BeginOneToTwo() => Begin(0, 1);
    static object Begin(int start, int target)
    {
        if (!Application.isPlaying || !Unity.Netcode.NetworkManager.Singleton.IsServer)
            throw new InvalidOperationException("Start a local test host first.");
        if (s_running) throw new InvalidOperationException("A section test is already running.");
        var rm = RaceManager.Instance;
        var cp = rm.Checkpoints[start];
        var bots = Object.FindObjectsByType<RaceBotBrain>(FindObjectsInactive.Include, FindObjectsSortMode.None)
            .OrderBy(b => b.BotId).ToArray();
        if (bots.Length == 0) throw new Exception("No test bots spawned.");
        s_racers = new List<Racer>(); s_errors.Clear(); s_target = target;
        for (int i = 0; i < bots.Length; i++)
        {
            var b = bots[i]; b.gameObject.SetActive(true); b.enabled = true;
            Vector3 p = cp.transform.position + Vector3.right * ((i - (bots.Length - 1) * .5f) * 2.2f);
            if (!BotWorld.TryGetGround(p, 12f, out var ground) || BotWorld.IsHazard(ground.collider))
                throw new Exception("Checkpoint spawn has no safe ground: " + p);
            p = ground.point + Vector3.up * 1.05f;
            var player = b.GetComponent<PLAYERTWO.PlatformerProject.Player>();
            var input = b.GetComponent<AIPlayerInputManager>();
            input.StopImmediately(); input.jumpQueued = false; input.runHeld = false;
            var inventory = b.GetComponent<PlayerPowerUpInventory>();
            var slots = (Unity.Netcode.NetworkList<int>)typeof(PlayerPowerUpInventory).GetField("m_Slots", Flags).GetValue(inventory);
            for (int slot = 0; slot < slots.Count; slot++) slots[slot] = -1;
            var respawner = b.GetComponent<NetworkRespawner>();
            // Offset compensation preserves NetworkRespawner's per-racer spacing on retries.
            float angle = (b.BotId % 4) * 90f * Mathf.Deg2Rad;
            respawner.SetRespawnPoint(p - new Vector3(Mathf.Cos(angle), 0, Mathf.Sin(angle)) * 1.5f);
            player.SetRespawn(p, Quaternion.identity); player.Respawn();
            b.GetComponent<NetworkedHealth>()?.SyncRespawnHealthServerRpc();
            Set(b, "m_checkpoints", rm.Checkpoints); Set(b, "m_nextCpIdx", target);
            Set(b, "m_cpColliderIdx", -1); Set(b, "m_approach", null);
            Set(b, "m_deadUntil", 0f); Set(b, "m_backUpUntil", 0f); Set(b, "m_currentSpeed", 0f);
            Set(b, "m_alignStart", -1f); Set(b, "m_stallSince", -1f); Set(b, "m_waiting", false);
            Set(b, "m_raceStartTime", Time.time); Set(b, "m_deaths", 0); Set(b, "m_forcedRespawns", 0);
            Set(b, "m_replans", 0); Set(b, "m_jumps", 0); Set(b, "m_waits", 0);
            ((List<Vector3>)Get(b, "m_deathPositions")).Clear();
            ((Dictionary<BotNavGraph.Edge, float>)Get(b, "m_edgeDeathCost")).Clear();
            ((List<BotNavGraph.Edge>)Get(b, "m_path")).Clear(); Set(b, "m_pathIdx", 0);
            typeof(RaceBotBrain).GetMethod("RequestReplan", Flags).Invoke(b, new object[] { "checkpoint section test", true });
            rm.RegisterCheckpoint(b.BotId, cp.index);
            rm.UpdatePlayerPosition(b.BotId, p);
            s_racers.Add(new Racer { Brain = b, Name = b.name, FurthestZ = p.z, LastProgress = Time.realtimeSinceStartup });
        }
        if (!rm.RaceStarted.Value) rm.StartRace();
        Physics.SyncTransforms(); s_start = Time.realtimeSinceStartup; s_nextSample = 0f; s_running = true;
        Application.logMessageReceived += OnLog;
        EditorApplication.update += Tick;
        EditorApplication.playModeStateChanged += OnState;
        EditorApplication.isPaused = false;
        Debug.Log($"[CheckpointPlayChecks] BEGIN {cp.name} -> {rm.Checkpoints[target].name}, {bots.Length} bots, 60 seconds.");
        Save("running");
        return new { from = cp.name, to = rm.Checkpoints[target].name, bots = bots.Select(b => b.name).ToArray(), seconds = 60, report = Report };
    }

    static void OnLog(string message, string stack, LogType type)
    {
        if (message.Contains(" ASSIST "))
            foreach (var r in s_racers) if (message.Contains("'" + r.Name + "'")) r.Assists++;
        if (type == LogType.Error || type == LogType.Exception || type == LogType.Assert)
            s_errors.Add(message + "\n" + stack);
    }
    static void OnState(PlayModeStateChange state)
    {
        if (state == PlayModeStateChange.ExitingPlayMode && s_running) Finish("interrupted", false);
    }
    static void Tick()
    {
        if (!s_running || !Application.isPlaying || EditorApplication.isPaused) return;
        float now = Time.realtimeSinceStartup;
        if (now < s_nextSample) return;
        s_nextSample = now + .5f;
        foreach (var r in s_racers.Where(r => !r.Passed))
        {
            if (r.Brain == null) { Finish("racer disappeared"); return; }
            bool finished = false;
            var finishes = RaceManager.Instance.FinishRecords;
            for (int i = 0; i < finishes.Count; i++) if (finishes[i].ClientId == r.Brain.BotId) finished = true;
            if ((int)Get(r.Brain, "m_nextCpIdx") > s_target || finished)
            {
                r.Passed = true; r.Seconds = Math.Round(now - s_start, 2);
                r.Brain.GetComponent<AIPlayerInputManager>().StopImmediately();
                r.Brain.gameObject.SetActive(false);
                Debug.Log($"[CheckpointPlayChecks] PASS {r.Name} in {r.Seconds}s.");
            }
            else if (r.Brain.transform.position.z > r.FurthestZ + .75f)
            {
                r.FurthestZ = r.Brain.transform.position.z; r.LastProgress = now;
            }
        }
        if (s_errors.Count > 0) { Finish("runtime error"); return; }
        if (s_racers.All(r => r.Passed)) { Finish(s_racers.Any(r => r.Assists > 0) ? "completed with assist" : "passed"); return; }
        if (now - s_start >= 60f) { Finish("timeout"); return; }
        if (s_racers.Any(r => !r.Passed && now - r.LastProgress >= 30f)) { Finish("no forward progress for 30 seconds"); return; }
        Save("running");
    }
    static void Finish(string status, bool pause = true)
    {
        s_running = false;
        Application.logMessageReceived -= OnLog;
        EditorApplication.update -= Tick;
        EditorApplication.update -= TraceTick;
        EditorApplication.playModeStateChanged -= OnState;
        Save(status);
        if (s_trace != null) System.IO.File.WriteAllText("Temp/checkpoint-bounce-trace.json", JsonConvert.SerializeObject(s_trace));
        if (pause) EditorApplication.isPaused = true;
        Debug.Log("[CheckpointPlayChecks] END: " + status + ". Report: " + Report);
    }
    static void Save(string status)
    {
        var result = new { status, seconds = Math.Round(Time.realtimeSinceStartup - s_start, 2),
            errors = s_errors.ToArray(), racers = s_racers.Select(r => new {
                r.Name, r.Passed, r.Seconds, r.FurthestZ, r.Assists,
                position = r.Brain == null ? null : r.Brain.transform.position.ToString(),
                route = r.Brain == null ? null : r.Brain.RouteStatus,
                deaths = r.Brain == null ? null : Get(r.Brain, "m_deaths"),
                recoveries = r.Brain == null ? null : Get(r.Brain, "m_forcedRespawns")
            }).ToArray() };
        System.IO.File.WriteAllText(Report, JsonConvert.SerializeObject(result, Formatting.Indented));
    }
}
