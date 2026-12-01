// unity command script run --file Tools/PlatformLifecycleChecks.cs --entry PlatformLifecycleChecks.Run
using System;
using System.Reflection;
using AdventureMultiplayer;
using PLAYERTWO.PlatformerProject;
using UnityEngine;
using Object = UnityEngine.Object;

public static class PlatformLifecycleChecks
{
    public static object Run()
    {
        if (Application.isPlaying) throw new InvalidOperationException("Run in Edit Mode.");
        var platformObject = new GameObject("Platform lifecycle fixture");
        var rider = new GameObject("Surviving rider");
        var despawned = new GameObject("Despawned rider");
        try
        {
            var platform = platformObject.AddComponent<DynamicPlatform>();
            platformObject.transform.position = new Vector3(10000, 100, 10000);
            rider.transform.position = platformObject.transform.position + Vector3.up;
            rider.transform.rotation = Quaternion.Euler(0, 40, 0);
            var initial = rider.transform.position;
            var rotation = rider.transform.rotation;
            const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
            typeof(Platform).GetMethod("CacheTransform", flags).Invoke(platform, null);
            platform.Attach(rider.transform);
            platform.Attach(despawned.transform);
            Object.DestroyImmediate(despawned);
            platformObject.transform.position += Vector3.right * 2;
            typeof(DynamicPlatform).GetMethod("LateUpdate", flags).Invoke(platform, null);
            if (Vector3.Distance(rider.transform.position, initial + Vector3.right * 2) > .001f)
                throw new Exception("Surviving rider stopped moving when another rider despawned.");
            if (Quaternion.Angle(rider.transform.rotation, rotation) > .001f)
                throw new Exception("Platform changed rider orientation.");
            // A second update must stay stable after removal of the destroyed entry.
            typeof(DynamicPlatform).GetMethod("LateUpdate", flags).Invoke(platform, null);
            if (Vector3.Distance(rider.transform.position, initial + Vector3.right * 2) > .001f)
                throw new Exception("Platform applied its movement twice.");
            typeof(DynamicPlatform).GetField("rotateRiders", flags).SetValue(platform, true);
            var before = rider.transform.position;
            var turn = Quaternion.Euler(0, 0, 20);
            platformObject.transform.rotation = turn;
            platform.SyncRiders();
            var expected = platformObject.transform.position + turn * (before - platformObject.transform.position);
            if (Vector3.Distance(rider.transform.position, expected) > .001f || Quaternion.Angle(rider.transform.rotation, turn * rotation) > .001f)
                throw new Exception("Rocking deck did not carry rider pose together.");
            platform.SyncRiders();
            if (Vector3.Distance(rider.transform.position, expected) > .001f)
                throw new Exception("Early carry was applied twice.");
            return new { passed = 5, checks = new[] { "despawned rider does not break surviving riders", "rider orientation preserved", "next frame remains stable", "rocking deck carries rider pose together", "early carry is not repeated" } };
        }
        finally
        {
            Object.DestroyImmediate(platformObject);
            Object.DestroyImmediate(rider);
            if (despawned != null) Object.DestroyImmediate(despawned);
        }
    }
}
