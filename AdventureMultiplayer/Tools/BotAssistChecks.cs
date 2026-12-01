// unity command script run --file Tools/BotAssistChecks.cs --entry BotAssistChecks.Run
using System;
using System.Collections.Generic;
using System.Reflection;
using AdventureMultiplayer;
using UnityEngine;
using Object = UnityEngine.Object;

public static class BotAssistChecks
{
    public static object Run()
    {
        if (Application.isPlaying) throw new InvalidOperationException("Run in Edit Mode.");
        var root = new GameObject("Assist fixtures");
        var origin = new Vector3(10000, 0, 10000);
        GameObject Make(string name) { var go = new GameObject(name); go.transform.SetParent(root.transform); return go; }
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        try
        {
            var floor = Make("safe island"); floor.transform.position = origin + new Vector3(0, -.1f, 65);
            floor.AddComponent<BoxCollider>().size = new Vector3(10, .2f, 20);
            var bot = Make("assist bot"); var brain = bot.AddComponent<RaceBotBrain>();
            var respawner = bot.AddComponent<NetworkRespawner>();
            void Set(string name, object value) => typeof(RaceBotBrain).GetField(name, flags).SetValue(brain, value);
            Set("m_respawner", respawner); Set("m_skill", BotSkill.For(BotDifficulty.Medium));
            var cpObject = Make("next checkpoint"); cpObject.transform.position = origin + new Vector3(0, 1, 80);
            cpObject.AddComponent<BoxCollider>().size = new Vector3(4, 4, 4);
            Set("m_checkpoints", new[] { cpObject.AddComponent<RaceCheckpoint>() });
            var deaths = (List<Vector3>)typeof(RaceBotBrain).GetField("m_deathPositions", flags).GetValue(brain);
            var path = (List<BotNavGraph.Edge>)typeof(RaceBotBrain).GetField("m_path", flags).GetValue(brain);
            BotNavGraph.Node previous = null;
            for (int z = 0; z <= 70; z += 10)
            {
                var go = Make("route point"); go.transform.position = origin + new Vector3(0, .3f, z);
                var wp = go.AddComponent<BotWaypoint>(); wp.laneWidth = z >= 60 ? 2f : 0f;
                var node = new BotNavGraph.Node { Pos = go.transform.position, Wp = wp };
                if (previous != null) path.Add(new BotNavGraph.Edge { From = previous, To = node, Move = BotNavGraph.Move.Walk, Length = 10 });
                previous = node;
            }
            void Assist() { deaths.AddRange(new[] { origin, origin, origin }); typeof(RaceBotBrain).GetMethod("TryCatchUpAssist", flags).Invoke(brain, new object[] { origin }); }
            Vector3 Respawn() => (Vector3)typeof(NetworkRespawner).GetField("m_respawnPoint", flags).GetValue(respawner);
            Physics.SyncTransforms(); Assist();
            if (Mathf.Abs(Respawn().z - (origin.z + 60)) > .01f) throw new Exception("Assist failed to reach the safe island beyond a long narrow section.");
            respawner.SetRespawnPoint(origin);
            cpObject.transform.position = origin + new Vector3(0, 1, 40); Physics.SyncTransforms(); Assist();
            if (Respawn() != origin) throw new Exception("Assist skipped the next checkpoint.");
            cpObject.transform.position = origin + new Vector3(0, 1, 80); Physics.SyncTransforms();
            bot.transform.position = origin; deaths.Clear(); deaths.AddRange(new[] { origin, origin });
            typeof(RaceBotBrain).GetMethod("RecoverFromStall", flags).Invoke(brain, null);
            if (Mathf.Abs(Respawn().z - (origin.z + 60)) > .01f) throw new Exception("Repeated forced recoveries never triggered assist.");
            return new { passed = 3, checks = new[] { "find safe island beyond 45 metres", "stop before the next checkpoint", "repeated forced recoveries count as failed attempts" } };
        }
        finally { Object.DestroyImmediate(root); }
    }
}
