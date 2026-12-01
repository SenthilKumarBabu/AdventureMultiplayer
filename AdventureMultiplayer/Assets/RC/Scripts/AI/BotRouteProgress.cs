using PLAYERTWO.PlatformerProject;
using UnityEngine;

namespace AdventureMultiplayer
{
    /// <summary>Progress checks shared by route recovery and overshoot handling.</summary>
    public static class BotRouteProgress
    {
        public static bool HasMovingSupport(Collider ground, Vector3 point)
        {
            // Authored heights describe one pose of a swinging board. Arrival on that
            // same board follows its current surface height, not the saved pose.
            return ground != null && BotWorld.IsRideablePlatform(ground) &&
                ground.Raycast(new Ray(point + Vector3.up * 8f, Vector3.down), out var hit, 16f) &&
                hit.normal.y >= 0.6f;
        }

        /// <summary>Detect a stalled walk even when small hops reset the short-term stuck counter.</summary>
        public static bool IsStalled(Vector3 position, float now, ref Vector3 anchor, ref float since)
        {
            if (since < 0f || BotNavGraph.Flat(position - anchor).sqrMagnitude >= 2.25f)
            {
                anchor = position;
                since = now;
                return false;
            }
            return now - since >= 10f;
        }

        public static bool HasSolidObstacle(Vector3 position, Vector3 forward)
        {
            forward = BotNavGraph.Flat(forward).normalized;
            if (forward.sqrMagnitude < 0.001f) return false;
            foreach (var hit in Physics.CapsuleCastAll(position + Vector3.up * 0.55f,
                position + Vector3.up * 1.6f, 0.3f, forward, 1.2f,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                if (hit.normal.y < 0.65f && hit.collider.GetComponentInParent<Player>() == null &&
                    !BotWorld.IsHazard(hit.collider) && !BotWorld.IsRideablePlatform(hit.collider)) return true;
            return false;
        }

        public static bool TryGetSafeBackup(Vector3 position, Vector3 forward, out Vector3 backward)
        {
            backward = -BotNavGraph.Flat(forward).normalized;
            return HasSolidObstacle(position, forward) &&
                BotPickupPlanner.CanWalk(position, position + backward * 1.5f);
        }

        public static bool CanResumeAt(BotNavGraph.Node node, Vector3 position, BotNavGraph.Edge current)
        {
            if (current == null) return true; // race start or an explicit respawn reset
            if (node.Lane == current.From.Lane && node.LaneIdx < current.From.LaneIdx) return false;
            Vector3 forward = BotNavGraph.Flat(current.To.Pos - current.From.Pos).normalized;
            return Vector3.Dot(BotNavGraph.Flat(node.Pos - position), forward) >= -0.25f;
        }

        public static bool HasPassedPoint(Vector3 position, Vector3 point, Vector3 forward,
            float corridor, float maxOvershoot)
        {
            forward = BotNavGraph.Flat(forward);
            if (forward.sqrMagnitude < 0.001f || Mathf.Abs(position.y - point.y) >= 3f) return false;
            forward.Normalize();
            Vector3 delta = BotNavGraph.Flat(position - point);
            float along = Vector3.Dot(delta, forward);
            return along >= 0f && along <= maxOvershoot && (delta - forward * along).magnitude <= corridor;
        }

        public static bool PassedOrdinaryWaypoint(BotNavGraph.Edge edge, BotNavGraph.Edge next,
            Vector3 position, float maxOvershoot)
        {
            // Take-offs, landings, narrow crossings and gates keep their precise arrival rules.
            if (edge.Move != BotNavGraph.Move.Walk || edge.To.Wp.action != BotWaypoint.Action.Walk ||
                (next != null && next.Move != BotNavGraph.Move.Walk)) return false;
            float corridor = Mathf.Max(1f, edge.To.Wp.radius * 1.5f + edge.To.Wp.laneWidth * 0.5f);
            if (!HasPassedPoint(position, edge.To.Pos, edge.To.Pos - edge.From.Pos, corridor, maxOvershoot)) return false;
            // An overshoot may advance along open ground, never cut through a corner obstacle.
            return next == null || BotNavGraph.WalkableBetween(position, next.To.Pos);
        }

        public static bool PassedCarefulWaypoint(BotNavGraph.Edge edge, BotNavGraph.Edge next, Vector3 position)
        {
            if (edge.Move != BotNavGraph.Move.Careful || next == null ||
                (edge.To.Wp.action != BotWaypoint.Action.Careful && edge.To.Wp.action != BotWaypoint.Action.Walk) ||
                (next.Move != BotNavGraph.Move.Careful && next.Move != BotNavGraph.Move.Walk)) return false;
            // Keep a small corridor on narrow ground. Passing a tiny waypoint is safe
            // only when the whole next leg still has support and body clearance.
            return HasPassedPoint(position, edge.To.Pos, edge.To.Pos - edge.From.Pos, .8f, 2f) &&
                BotPickupPlanner.CanWalk(position, next.To.Pos);
        }

        public static bool PassedJumpLanding(BotNavGraph.Edge edge, BotNavGraph.Edge next,
            Vector3 position, Collider ground, float maxOvershoot)
        {
            // Complete the landing only. The following take-off, wait and bounce keep their own rules.
            if ((!edge.IsJump && !edge.IsBounce) || edge.To.Wp.action != BotWaypoint.Action.Walk ||
                next == null || next.Move != BotNavGraph.Move.Walk || ground == null ||
                BotWorld.IsKillZone(ground) || BotWorld.IsHazard(ground)) return false;
            // RaceBotBrain supplies the racer's root, while route positions are .3 m
            // above the floor. Normalize only a nearby, confirmed ground contact.
            if (!ground.Raycast(new Ray(position + Vector3.up * .1f, Vector3.down), out var contact, 1.6f)) return false;
            position = contact.point + Vector3.up * .3f;
            if (Mathf.Abs(position.y - edge.To.Pos.y) > 1f) return false;
            float corridor = Mathf.Max(1.25f, edge.To.Wp.radius * 2f);
            if (!HasPassedPoint(position, edge.To.Pos, edge.To.Pos - edge.From.Pos, corridor, maxOvershoot)) return false;
            if (!HasSurface(edge.To.Pos, ground)) return false;

            // WalkableBetween intentionally rejects rides. Sample this receiving platform instead,
            // so a safe chord across a disc is accepted without accepting water or another disc.
            Vector3 delta = next.To.Pos - position;
            int steps = Mathf.Max(1, Mathf.CeilToInt(delta.magnitude / 0.3f));
            for (int i = 0; i <= steps; i++)
            {
                var p = Vector3.Lerp(position, next.To.Pos, i / (float)steps);
                if (!HasSurface(p, ground)) return false;
                foreach (var c in Physics.OverlapCapsule(p + Vector3.up * 0.55f, p + Vector3.up * 1.4f,
                    0.28f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                {
                    if (c.GetComponentInParent<Player>() != null || BotWorld.IsHazard(c)) continue;
                    if (c.ClosestPoint(p + Vector3.up * 0.85f).y > p.y + 0.3f) return false;
                }
            }
            return true;
        }

        private static bool HasSurface(Vector3 point, Collider ground)
        {
            var platform = SupportPlatform(ground);
            Collider nearest = null;
            float distance = float.MaxValue;
            foreach (var h in Physics.RaycastAll(point + Vector3.up * 0.6f, Vector3.down, 1.6f,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            {
                if (h.normal.y < 0.65f || Mathf.Abs(h.point.y + 0.3f - point.y) > 0.75f ||
                    h.collider.GetComponentInParent<Player>() != null || h.distance >= distance) continue;
                nearest = h.collider;
                distance = h.distance;
            }
            return nearest != null && (nearest == ground ||
                (platform != null && SupportPlatform(nearest) == platform));
        }

        // Some discs put generated fan colliders on the parent and the Platform on the mesh child.
        private static Platform SupportPlatform(Collider c) =>
            c.GetComponentInParent<Platform>() ?? c.GetComponentInChildren<Platform>();
    }
}
