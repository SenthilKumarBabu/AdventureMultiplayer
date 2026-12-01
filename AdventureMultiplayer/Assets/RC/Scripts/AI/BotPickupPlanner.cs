using System.Collections.Generic;
using PLAYERTWO.PlatformerProject;
using UnityEngine;

namespace AdventureMultiplayer
{
    /// <summary>Temporary pickup trips alongside a bot's plan; never edits authored waypoints.</summary>
    public static class BotPickupPlanner
    {
        public struct Trip
        {
            public Vector3 Pickup, Rejoin;
            public int EdgeIndex;
            public float ExtraSeconds;
        }

        public static bool TryPlan(IReadOnlyList<BotNavGraph.Edge> path, int pathIndex,
            Vector3 position, Vector3 pickup, float lookAhead, float pathRadius,
            float speed, float budget, out Trip trip)
        {
            trip = default;
            if (pathIndex < 0 || pathIndex >= path.Count || lookAhead <= 0f || budget < 0f) return false;
            if (!TryWalkPosition(position, 2f, out position) ||
                !TryWalkPosition(pickup, 4f, out pickup)) return false;
            if (Mathf.Abs(pickup.y - position.y) > 1.2f ||
                BotNavGraph.Flat(pickup - position).magnitude > lookAhead) return false;

            bool found = false;
            float travelled = 0f, bestCost = float.MaxValue;
            for (int i = pathIndex; i < path.Count && travelled < lookAhead; i++)
            {
                var e = path[i];
                if (e.Move != BotNavGraph.Move.Walk || e.From.IsWait ||
                    (e.Hazards != null && e.Hazards.Length > 0)) break;
                Vector3 a = i == pathIndex
                    ? Vector3.Lerp(e.From.Pos, e.To.Pos, BotNavGraph.Progress(e, position)) : e.From.Pos;
                Vector3 b = e.To.Pos, flat = BotNavGraph.Flat(b - a);
                float length = flat.magnitude;
                if (length < 0.01f) continue;
                bool boundary = e.To.Wp.action != BotWaypoint.Action.Walk ||
                    (i + 1 < path.Count && path[i + 1].Move != BotNavGraph.Move.Walk);
                // Be back on the line before a bridge, take-off or designed wait.
                float available = Mathf.Min(length - (boundary ? 3f : 0f), lookAhead - travelled);
                if (available <= 0f) break;
                Vector3 heading = flat / length;
                float along = Vector3.Dot(BotNavGraph.Flat(pickup - a), heading);
                float nearest = Mathf.Clamp(along, 0f, available);
                Vector3 onLine = Vector3.Lerp(a, b, nearest / length);
                float toRejoin = Mathf.Min(nearest + 1.5f, available);
                Vector3 rejoin = Vector3.Lerp(a, b, toRejoin / length);
                float extra = Mathf.Max(0f, (BotNavGraph.Flat(pickup - position).magnitude +
                    BotNavGraph.Flat(rejoin - pickup).magnitude - travelled - toRejoin) / Mathf.Max(1f, speed));
                if (Vector3.Dot(BotNavGraph.Flat(pickup - position), heading) >= 0f &&
                    along <= available && BotNavGraph.Flat(pickup - onLine).magnitude <= pathRadius &&
                    extra <= budget && extra < bestCost &&
                    CanWalk(position, pickup) && CanWalk(pickup, rejoin))
                {
                    bestCost = extra;
                    trip = new Trip { Pickup = pickup, Rejoin = rejoin, EdgeIndex = i, ExtraSeconds = extra };
                    found = true;
                }
                travelled += length;
                if (boundary) break;
            }
            return found;
        }

        public static bool CanWalk(Vector3 a, Vector3 b)
        {
            // Bot roots and pickup triggers sit above the floor. The drop limit measures
            // missing ground along the walk, not the height of those object origins.
            if (!TryWalkPosition(a, 2f, out a) || !TryWalkPosition(b, 2f, out b)) return false;
            if (!BotNavGraph.WalkableBetween(a, b, 0.7f)) return false;
            Vector3 d = b - a;
            if (d.magnitude < 0.01f) return true;
            // A ray can miss a wall beside the line; the player's body must fit as well.
            foreach (var hit in Physics.CapsuleCastAll(a + Vector3.up * 0.55f,
                a + Vector3.up * 1.6f, 0.28f, d.normalized, d.magnitude,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                if (hit.collider.GetComponentInParent<Player>() == null) return false;
            return true;
        }

        private static bool TryWalkPosition(Vector3 point, float depth, out Vector3 walkPosition)
        {
            walkPosition = point;
            if (!BotWorld.TryGetGround(point, depth, out var ground) || ground.normal.y < 0.65f ||
                BotWorld.IsHazard(ground.collider) || BotWorld.IsRideablePlatform(ground.collider)) return false;
            walkPosition = ground.point + Vector3.up * 0.3f;
            return true;
        }
    }
}
