using PLAYERTWO.PlatformerProject;
using UnityEngine;

namespace AdventureMultiplayer
{
    // Racer queries include triggers: some characters have no solid capsule.
    public static class BotCrowdPlanner
    {
        public static Player FindBlocker(Player self, Vector3 root, Vector3 heading)
        {
            Player nearest = null;
            float best = 2.4f;
            foreach (var col in Physics.OverlapCapsule(root + Vector3.up * .25f,
                root + heading * 2.4f + Vector3.up * .25f, .85f,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Collide))
            {
                var racer = col.GetComponentInParent<Player>();
                if (racer == null || racer == self || !racer.isAlive) continue;
                Vector3 delta = BotNavGraph.Flat(racer.transform.position - root);
                float ahead = Vector3.Dot(delta, heading);
                if (ahead < -.15f || ahead >= best || Mathf.Abs(racer.transform.position.y - root.y) > 1.5f ||
                    (delta - heading * ahead).magnitude > .85f) continue;
                best = ahead;
                nearest = racer;
            }
            return nearest;
        }

        public static bool TryPass(Player self, Vector3 root, Vector3 heading, out Vector3 beside, out Vector3 target)
        {
            Vector3 right = Vector3.Cross(Vector3.up, heading);
            // Keep right first, including opposing traffic. Hold the chosen target in the brain.
            foreach (float side in new[] { 1f, -1f })
            {
                beside = root + right * side * 1.4f;
                target = beside + heading * 3.2f;
                if (BotPickupPlanner.CanWalk(root, beside) && BotPickupPlanner.CanWalk(beside, target) &&
                    ClearOfRacers(self, root, beside) && ClearOfRacers(self, beside, target)) return true;
            }
            beside = target = root;
            return false;
        }

        public static bool ClearOfRacers(Player self, Vector3 a, Vector3 b)
        {
            foreach (var col in Physics.OverlapCapsule(a, b, .65f,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Collide))
                if (BotWorld.IsRacer(col, self)) return false;
            return true;
        }

        public static bool CanHop(Player self, Vector3 root, Vector3 heading, float speed,
            float jump, float riseG, float fallG, out float length, float initialSpeed = 0f, float acceleration = 32f)
        {
            length = 0f;
            if (jump <= 0f || speed < 1f) return false;
            float up = jump / Mathf.Max(1f, riseG), peak = .5f * jump * up;
            float flight = up + Mathf.Sqrt(2f * peak / Mathf.Max(1f, fallG));
            float start = Mathf.Clamp(initialSpeed, 0f, speed);
            float accel = Mathf.Max(1f, acceleration), acceleratingFor = (speed - start) / accel;
            float Travel(float time)
            {
                float a = Mathf.Min(time, acceleratingFor);
                return start * a + .5f * accel * a * a + speed * Mathf.Max(0f, time - a);
            }
            length = Travel(flight);
            if (length < 3.2f || !BotPickupPlanner.CanWalk(root, root + heading * length)) return false;
            // Only level, fully supported corridors. Check the whole capsule at short
            // intervals, including other racers and overhead geometry, before take-off.
            Vector3 previous = root;
            for (float time = 0f; time <= flight + .04f; time += .04f)
            {
                float t = Mathf.Min(time, flight);
                float y = t <= up ? jump * t - .5f * riseG * t * t
                    : peak - .5f * fallG * (t - up) * (t - up);
                Vector3 p = root + heading * Travel(t) + Vector3.up * y;
                if (!BotWorld.TryGetGround(root + heading * Travel(t), 2f, out var ground) ||
                    Mathf.Abs(ground.point.y - (root.y - self.height * .5f)) > .4f) return false;
                float radius = self.radius + .02f;
                Vector3 low = p + Vector3.up * (-self.height * .5f + radius + .05f);
                Vector3 high = p + Vector3.up * Mathf.Max(0f, self.height * .5f - radius);
                foreach (var col in Physics.OverlapCapsule(low, high, radius,
                    Physics.DefaultRaycastLayers, QueryTriggerInteraction.Collide))
                {
                    if (col.GetComponentInParent<Player>() == self) continue;
                    if (BotWorld.IsRacer(col, self) || BotWorld.IsHazard(col) || BotWorld.IsKillZone(col) || !col.isTrigger)
                        return false;
                }
                if (t > 0f && !AirSegmentClear(self, previous, p)) return false;
                previous = p;
            }
            return true;
        }

        private static bool AirSegmentClear(Player self, Vector3 a, Vector3 b)
        {
            Vector3 d = b - a;
            foreach (var hit in Physics.SphereCastAll(a, .38f, d.normalized, d.magnitude,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                if (hit.collider.GetComponentInParent<Player>() != self) return false;
            return true;
        }
    }
}
