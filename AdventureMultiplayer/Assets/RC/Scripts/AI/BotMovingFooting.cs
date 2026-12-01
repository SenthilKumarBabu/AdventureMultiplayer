using UnityEngine;

namespace AdventureMultiplayer
{
    public static class BotMovingFooting
    {
        public static bool CanLand(Vector3 root, Collider support, BotNavGraph.Node target,
            float velocity, float speed, float riseGravity, float fallGravity)
        {
            var surface = target.Wp.FootingSurface;
            if (surface == null || !surface.enabled || velocity <= 0 || speed <= 0 || support == null) return false;
            var motion = surface.GetComponentInParent<BotPlankMotion>();
            if (motion != null && !motion.Ready) return false;
            if (!support.Raycast(new Ray(root + Vector3.up * .1f, Vector3.down), out var contact, 1.8f)) return false;
            float rise = velocity / Mathf.Max(1f, riseGravity);
            float peak = velocity * rise * .5f;
            Vector3 direction = BotNavGraph.Flat(target.Pos - root);
            float distance = direction.magnitude; direction /= Mathf.Max(.01f, distance);
            float first = Mathf.Max(rise + .04f, distance / (speed * .9f));
            float last = Mathf.Min(1.6f, rise + Mathf.Sqrt(2f * (peak + 4f) / Mathf.Max(1f, fallGravity)));
            bool wasAbove = false;
            for (float t = first; t <= last; t += .025f)
            {
                if (!BotMotionPredictor.TrySurface(surface, target.Pos, t, out var floor)) { wasAbove = false; continue; }
                float height = contact.point.y + peak - .5f * fallGravity * (t - rise) * (t - rise);
                float clearance = height - floor.point.y;
                if (!wasAbove && clearance < 0f) return false;
                // Merely grazing the top at the apex hits the deck's leading
                // edge/underside. Reserve clearance before descending onto it.
                if (clearance >= .6f) wasAbove = true;
                if (!wasAbove || clearance > .2f) continue;
                // A bot can carry beyond the target before touching down. Require
                // support across that receiving corridor and a timing allowance.
                float overshoot = Mathf.Max(0f, speed * t - distance);
                foreach (float time in new[] { Mathf.Max(0f, t - .06f), t, t + .06f })
                    foreach (float along in new[] { 0f, overshoot })
                    {
                        var p = target.Pos + direction * along;
                        var side = Vector3.Cross(Vector3.up, direction) * .3f;
                        if (!BotMotionPredictor.TrySurface(surface, p - side, time, out _) ||
                            !BotMotionPredictor.TrySurface(surface, p + side, time, out _)) return false;
                    }
                return true;
            }
            return false;
        }
    }
}
