using System;
using System.Collections.Generic;
using System.Reflection;
using AdventureMultiplayer;
using PLAYERTWO.PlatformerProject;
using UnityEditor;
using UnityEngine;
using Unity.Netcode;
using Newtonsoft.Json;
using Object = UnityEngine.Object;

// Import into an Editor folder and run on a local race host after the countdown.
public static class BotGlidePlayChecks
{
    const BindingFlags F = BindingFlags.Instance | BindingFlags.NonPublic;
    static RaceBotBrain brain;
    static Player player;
    static AIPlayerInputManager input;
    static float started, peak, minOpenHeight, heldSeconds, last;
    static bool leftGround;
    static List<object> trace;
    static List<string> checks;
    static GameObject root;
    static Vector3 origin;
    static object Get(string n) => typeof(RaceBotBrain).GetField(n, F).GetValue(brain);
    static void Set(string n, object v) => typeof(RaceBotBrain).GetField(n, F).SetValue(brain, v);
    static object Call(string n, params object[] args) => typeof(RaceBotBrain).GetMethod(n, F).Invoke(brain, args);
    static void Check(bool ok, string label) { if (!ok) throw new Exception(label); checks.Add(label); }

    [MenuItem("Tools/RC/Bot Route/Test Glide")]
    public static void Begin()
    {
        if (!Application.isPlaying || NetworkManager.Singleton == null || !NetworkManager.Singleton.IsServer)
            throw new Exception("Local race host required.");
        foreach (var b in Object.FindObjectsByType<RaceBotBrain>(FindObjectsSortMode.None)) b.gameObject.SetActive(false);
        root = new GameObject("Glide test fixture"); origin = new Vector3(10000, 100, 10000);
        var floor = new GameObject("Glide floor"); floor.transform.SetParent(root.transform);
        floor.transform.position = origin + new Vector3(0, -.1f, 35);
        floor.AddComponent<BoxCollider>().size = new Vector3(12, .2f, 90);
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/RC/Prefabs/LilyBot.prefab");
        var bot = Object.Instantiate(prefab, origin + Vector3.up * 1.05f, Quaternion.identity);
        bot.GetComponent<NetworkObject>().Spawn();
        brain = bot.GetComponent<RaceBotBrain>(); brain.enabled = false;
        player = bot.GetComponent<Player>(); input = bot.GetComponent<AIPlayerInputManager>();
        input.turnSpeed = 9999; input.directionJitter = 0;
        EditorApplication.update += AwaitReady;
    }
    static void AwaitReady()
    {
        if (player.stats == null || player.stats.current == null) return;
        EditorApplication.update -= AwaitReady;
        Prepare();
    }
    static void Prepare()
    {
        var bot = brain.gameObject;
        Call("ReadStats"); Set("m_mana", null); // deterministic ability test; normal mana remains on the player
        Set("m_approach", null); Set("m_waiting", false); Set("m_currentSpeed", 1f);
        Set("m_nextGlideJump", 0f); Set("m_jumped", false);
        var path = (List<BotNavGraph.Edge>)Get("m_path"); path.Clear(); Set("m_pathIdx", 0);
        BotNavGraph.Node previous = null;
        for (int z = 0; z <= 70; z += 2)
        {
            var go = new GameObject("Glide waypoint"); go.transform.SetParent(root.transform); go.transform.position = origin + new Vector3(0, .3f, z);
            var w = go.AddComponent<BotWaypoint>(); w.laneWidth = 0;
            var n = new BotNavGraph.Node { Wp = w, Pos = go.transform.position };
            if (previous != null) path.Add(new BotNavGraph.Edge { From = previous, To = n, Move = BotNavGraph.Move.Walk, Length = 2f, Hazards = Array.Empty<Collider>() });
            previous = n;
        }
        checks = new List<string>(); var edge = path[0]; float jumpPeak = player.stats.current.maxJumpHeight * player.stats.current.maxJumpHeight / (2 * player.stats.current.gravity);
        Physics.SyncTransforms();
        Check(!(bool)Call("HasGlideHeight"), "ground level cannot activate glide");
        bot.transform.position = origin + Vector3.up * (player.height * .5f + jumpPeak);
        Physics.SyncTransforms(); Check((bool)Call("HasGlideHeight"), "full jump height permits glide");
        Set("m_glideFlight", true); Set("m_glideEnd", origin + Vector3.forward * 30); Set("m_glideHeading", Vector3.forward);
        player.verticalVelocity = Vector3.up * 1; Call("UseGlide", edge, false);
        Check(!input.GetGlide(), "do not open during ascent");
        player.verticalVelocity = Vector3.down; Call("UseGlide", edge, false);
        Check(input.GetGlide(), "hold glide at apex");
        bot.transform.position = origin + Vector3.up * (player.height * .5f + .8f); Physics.SyncTransforms();
        Call("UseGlide", edge, false); Check(input.GetGlide(), "keep holding below activation height");
        Call("UseGlide", edge, true); Check(!input.GetGlide(), "release upon landing");
        Set("m_glideFlight", false); Set("m_glideActivated", true);
        bot.transform.position = origin + new Vector3(0, 12, 10); Physics.SyncTransforms();
        Call("UseGlide", edge, false);
        Check(!input.GetGlide(), "release unplanned glide after passing its route landing over void");
        Set("m_glideFlight", false); Set("m_glideActivated", false);
        bot.transform.position = origin + Vector3.up * 1.05f; Physics.SyncTransforms();
        edge.Move = BotNavGraph.Move.Careful; Call("UseGlide", edge, true);
        Check(!input.jumpQueued, "never launch on a narrow crossing"); edge.Move = BotNavGraph.Move.Walk;
        var roof = new GameObject("Low ceiling"); roof.transform.SetParent(root.transform); roof.transform.position = origin + Vector3.up * 3;
        roof.AddComponent<BoxCollider>().size = new Vector3(10, .2f, 10); Physics.SyncTransforms();
        Call("UseGlide", edge, true); Check(!input.jumpQueued, "never launch under a low ceiling");
        Object.DestroyImmediate(roof); Physics.SyncTransforms();
        player.SetRespawn(origin + Vector3.up * 1.05f, Quaternion.identity); player.Respawn();
        Set("m_glideFlight", false); Set("m_glideActivated", false); Set("m_currentSpeed", 1f); Set("m_nextGlideJump", 0f); Set("m_jumped", false);
        input.jumpQueued = false; input.SetMovementImmediately(Vector3.forward); player.lateralVelocity = Vector3.forward * player.stats.current.topSpeed;
        started = last = Time.realtimeSinceStartup; peak = heldSeconds = 0; minOpenHeight = float.MaxValue; leftGround = false; trace = new List<object>();
        EditorApplication.update += Tick; EditorApplication.playModeStateChanged += State; EditorApplication.isPaused = false;
    }
    static void Tick()
    {
        float now = Time.realtimeSinceStartup;
        float height = player.position.y - origin.y - player.height * .5f;
        peak = Mathf.Max(peak, height);
        if (!player.isGrounded) leftGround = true;
        bool opened = player.states.current is GlidingPlayerState;
        if (opened) { heldSeconds += now - last; if (minOpenHeight == float.MaxValue) minOpenHeight = height; }
        trace.Add(new { t = now - started, height, player.isGrounded, state = player.states.current.GetType().Name, held = input.GetGlide(), pos = player.position.ToString("F2") });
        last = now;
        if (leftGround && player.isGrounded) { End(heldSeconds > .2f ? "passed" : "failed to glide"); return; }
        if (now - started > 12) { End("timeout"); return; }
        Call("Steer"); Call("UseAbility");
    }
    static void State(PlayModeStateChange state) { if (state == PlayModeStateChange.ExitingPlayMode) End("interrupted"); }
    static void End(string status)
    {
        EditorApplication.update -= Tick; EditorApplication.playModeStateChanged -= State;
        System.IO.File.WriteAllText("Temp/bot-glide-check.json", JsonConvert.SerializeObject(new { status, checks, seconds = Time.realtimeSinceStartup - started, peak, minOpenHeight, heldSeconds, trace }, Formatting.Indented));
        EditorApplication.isPaused = true;
    }
}
