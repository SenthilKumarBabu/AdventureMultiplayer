using System.Collections.Generic;
using PLAYERTWO.PlatformerProject;
using UnityEngine;

namespace AdventureMultiplayer
{
    public static class BotRotatingLogPlanner
    {
        public enum Decision { Walk, Jump, Wait }
        public static string LastRejection { get; private set; }
        public static bool Handles(Collider c)
        {
            if (c == null || !c.enabled || !BotMotionPredictor.IsPredictable(c)) return false;
            if (c.TryGetComponent<BotHazardShape>(out var shape) && shape.IsReady &&
                (shape.AllowConditionalJump || BotWorld.FindObstacleKnockback(c)?.Type == ObstacleType.RotatingLog)) return true;
            // Small spinning sweepers also use jump-first planning. Their collider
            // (or conservative bounds for an unbaked mesh) still checks the full flight.
            return BotWorld.IsHazard(c) &&
                (c.GetComponentInParent<ithappy.rc.RotationScript>() != null ||
                 c.GetComponentInParent<ithappy.RotationScript>() != null);
        }

        public static Decision Evaluate(Vector3 root, Vector3 direction, float speed, float jumpVelocity,
            float riseGravity, float fallGravity, IReadOnlyList<Collider> hazards, out Vector3 landing,
            float initialSpeed = -1f, float acceleration = 32f)
        {
            LastRejection = null;
            Decision Reject(string reason) { LastRejection = reason; return Decision.Wait; }
            landing = root;
            direction = BotNavGraph.Flat(direction).normalized;
            if (hazards == null || direction.sqrMagnitude < .5f || speed < .1f) return Decision.Walk;
            bool any = false;
            foreach (var h in hazards) if (Handles(h)) { any = true; break; }
            if (!any || !FindGround(root, .15f, 2.2f, out var support)) return Decision.Walk;
            Vector3 feet = support.point;
            float upTime = jumpVelocity / Mathf.Max(1f, riseGravity);
            float peak = jumpVelocity * upTime * .5f;
            float flight = upTime + Mathf.Sqrt(2f * peak / Mathf.Max(1f, fallGravity));
            float startSpeed = initialSpeed < 0 ? speed : Mathf.Clamp(initialSpeed, 0f, speed);
            float accelerateFor = (speed - startSpeed) / Mathf.Max(1f, acceleration);
            float Travel(float t)
            {
                float accelerating = Mathf.Min(t, accelerateFor);
                return startSpeed * accelerating + .5f * Mathf.Max(1f, acceleration) * accelerating * accelerating + speed * Mathf.Max(0f, t - accelerateFor);
            }
            float firstHit = float.MaxValue;
            // A profiled spinner base is a real raised edge, even when its ring
            // has rotated away. Plan a hop onto it rather than walking into its lip.
            foreach (var h in hazards)
            {
                if (!Handles(h)) continue;
                var step = h.GetComponent<BotHazardShape>()?.RaisedSupport;
                if (step != null && step.Raycast(new Ray(feet + Vector3.up * .1f, direction), out var edge, speed * 1.2f + .3f))
                    firstHit = Mathf.Min(firstHit, Mathf.Max(0f, edge.distance - .3f) / speed);
            }
            // Re-evaluate while approaching: do not jump just because a log will
            // eventually reach this part of the course.
            for (float t = 0f; t <= 1.2f; t += .05f)
                if (!Clear(feet + direction * speed * t, t, hazards))
                { firstHit = Mathf.Min(firstHit, t); break; }
            if (firstHit == float.MaxValue || firstHit > .55f) return Decision.Walk;

            // An imminent walking collision can still be avoided by jumping.
            // Let the complete airborne trajectory decide whether there is clearance.
            if (jumpVelocity <= 0) return Reject("jump unavailable");
            RaycastHit floor = default;
            for (int iteration = 0; iteration < 8; iteration++)
            {
                var destination = feet + direction * Travel(flight);
                // Ignore the ring's current pose when selecting the static landing
                // surface; its FUTURE pose is checked against the full flight below.
                if (!FindGround(destination, peak + 2f, 1.5f, out floor)) return Reject("no landing support");
                float dy = floor.point.y - feet.y;
                if (dy < -1.5f) return Reject("landing too low");
                // On an uphill ramp, the flat-ground endpoint can be above the
                // apex even though a nearer landing is reachable. Converge on
                // that earlier ground contact before rejecting the jump.
                float nextFlight = upTime + Mathf.Sqrt(2f * (peak - Mathf.Min(dy, peak * .95f)) / Mathf.Max(1f, fallGravity));
                flight = Mathf.Lerp(flight, nextFlight, .65f);
            }
            if (floor.point.y - feet.y > peak * .95f) return Reject("landing too high");
            // Too early for this jump: approach a little closer and check again,
            // rather than stopping outside the character's useful jumping range.
            if (flight < firstHit + .12f) return firstHit > .3f ? Decision.Walk : Reject("jump ends before crossing");
            landing = floor.point + Vector3.up * 1.05f;

            // Test the complete body and flight against the future rotation, with
            // a small timing allowance either side of every sample.
            int steps = Mathf.CeilToInt(flight / .04f);
            for (int i = 0; i <= steps; i++)
            {
                float t = flight * i / steps;
                float y = t <= upTime ? jumpVelocity * t - .5f * riseGravity * t * t
                    : peak - .5f * fallGravity * (t - upTime) * (t - upTime);
                var p = feet + direction * Travel(t) + Vector3.up * y;
                if (!Clear(p, t, hazards) || !Clear(p, Mathf.Max(0f, t - .06f), hazards) || !Clear(p, t + .06f, hazards)) return Reject($"hazard intersects flight at {t:F2}s");
                foreach (var c in Physics.OverlapCapsule(p + Vector3.up * .35f, p + Vector3.up * 1.6f, .3f,
                    Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                    if (!Handles(c) && c.GetComponentInParent<Player>() == null) return Reject($"solid '{c.name}' intersects flight at {t:F2}s");
            }
            for (float t = flight; t <= flight + .2f; t += .04f)
            {
                Vector3 runout = floor.point + direction * speed * (t - flight);
                // Ground contact does not cancel horizontal momentum. A landing
                // at the very edge is unsafe if the next running step is water.
                if (!FindGround(runout, .6f, .8f, out var runoutFloor) ||
                    Mathf.Abs(runoutFloor.point.y - floor.point.y) > .8f ||
                    !Clear(runoutFloor.point, t, hazards)) return Reject("unsupported or blocked landing runout");
            }
            return Decision.Jump;
        }

        private static bool FindGround(Vector3 point, float rise, float drop, out RaycastHit ground)
        {
            ground = default;
            float distance = float.MaxValue;
            foreach (var hit in Physics.RaycastAll(point + Vector3.up * rise, Vector3.down, rise + drop,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            {
                if (hit.normal.y < .65f || hit.distance >= distance || hit.collider.GetComponentInParent<Player>() != null ||
                    BotWorld.IsHazard(hit.collider) || BotWorld.IsRideablePlatform(hit.collider) || BotWorld.IsKillZone(hit.collider)) continue;
                ground = hit; distance = hit.distance;
            }
            return distance != float.MaxValue;
        }

        private static bool Clear(Vector3 feet, float seconds, IReadOnlyList<Collider> hazards)
        {
            foreach (var h in hazards)
            {
                if (!Handles(h)) continue;
                // Match the player's 2 m capsule with a .5 m radius. Sphere
                // centres start one radius above the feet to keep floor clearance.
                for (float y = .5f; y <= 1.501f; y += .25f)
                    if (BotMotionPredictor.Clearance(h, feet + Vector3.up * y, seconds) < .5f) return false;
            }
            return true;
        }
    }
}
