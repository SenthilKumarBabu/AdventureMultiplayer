using PLAYERTWO.PlatformerProject;
using UnityEngine;

namespace AdventureMultiplayer
{
    /// <summary>
    /// Static "what is this collider?" queries shared by the bot runtime (RaceBotBrain,
    /// BotNavGraph, BotMotionPredictor) and the editor route tools (BotRouteGenerator,
    /// BotRouteLevelProbe). Pure lookups on the components present — no state.
    /// </summary>
    public static class BotWorld
    {
        // Every component in this project that makes an obstacle move on its own. Both the
        // ithappy and the RC copies exist in the levels; MovingPlatform is deliberately absent —
        // it's a ride (IsRideablePlatform), not something to time.
        private static readonly System.Type[] k_motionTypes =
        {
            typeof(ithappy.RotationScript),
            typeof(ithappy.rc.RotationScript),
            typeof(ithappy.OscillateRotation),
            typeof(ithappy.rc.OscillateRotation),
            typeof(ithappy.rc.OscillatePosition),
            typeof(RandomStoneFall),
        };

        /// <summary>A log you walk along (RotatingLogObstacle) rather than avoid.</summary>
        public static bool IsWalkableLog(Collider col) =>
            col != null && (col.GetComponentInParent<RotatingLogObstacle>() != null
                            || col.GetComponentInChildren<RotatingLogObstacle>() != null);

        /// <summary>A PLAYER TWO Platform (DynamicPlatform, MovingPlatform): step on and be carried.</summary>
        public static bool IsRideablePlatform(Collider col) =>
            col != null && (col.GetComponentInParent<Platform>() != null
                            || col.GetComponentInChildren<Platform>() != null);

        /// <summary>A trampoline (JumpingPlatform) or MushroomBounce that launches whoever stands on it.</summary>
        public static bool IsBouncePlatform(Collider col) =>
            col != null && (col.GetComponentInParent<JumpingPlatform>() != null
                            || col.GetComponentInChildren<JumpingPlatform>() != null
                            || col.GetComponentInParent<MushroomBounce>() != null
                            || col.GetComponentInChildren<MushroomBounce>() != null);

        public static float BounceForce(Collider col)
        {
            if (col == null || !col.enabled || !col.gameObject.activeInHierarchy) return 0f;
            var pad = col.GetComponentInParent<JumpingPlatform>() ?? col.GetComponentInChildren<JumpingPlatform>();
            if (pad != null && pad.isActiveAndEnabled) return pad.BounceForce;
            var mushroom = col.GetComponentInParent<MushroomBounce>() ?? col.GetComponentInChildren<MushroomBounce>();
            return mushroom != null && mushroom.isActiveAndEnabled ? mushroom.BounceForce : 0f;
        }

        /// <summary>The ObstacleKnockback on the collider, an ancestor or a descendant (hammer heads sit on children).</summary>
        public static ObstacleKnockback FindObstacleKnockback(Collider col)
        {
            if (col == null) return null;
            var ok = col.GetComponent<ObstacleKnockback>();
            if (ok != null) return ok;
            ok = col.GetComponentInParent<ObstacleKnockback>();
            return ok != null ? ok : col.GetComponentInChildren<ObstacleKnockback>();
        }

        /// <summary>
        /// A swinging / spinning / falling obstacle — something to time, not detour or jump.
        /// A moving CHILD only counts when it has no collider of its own: otherwise the child is
        /// detected separately and this collider is just the static mount it hangs from (the
        /// DeathRunL1 pendulum board).
        /// </summary>
        public static bool IsTimedHazard(Collider col)
        {
            if (col == null || IsRideablePlatform(col)) return false;

            foreach (var t in k_motionTypes)
                if (col.GetComponentInParent(t) != null) return true;

            foreach (var t in k_motionTypes)
            {
                var moving = col.GetComponentInChildren(t);
                if (moving != null && ((Component)moving).GetComponentInChildren<Collider>() == null) return true;
            }
            return false;
        }

        /// <summary>Anything that can hurt or shove a racer standing in it.</summary>
        public static bool IsHazard(Collider col) =>
            col != null && !IsRideablePlatform(col) && !IsWalkableLog(col)
            && (IsTimedHazard(col) || FindObstacleKnockback(col) != null);

        /// <summary>Another racer's collider (human or bot), never <paramref name="self"/>.</summary>
        public static bool IsRacer(Collider col, Player self)
        {
            if (col == null) return false;
            var p = col.GetComponentInParent<Player>();
            return p != null && p != self;
        }

        /// <summary>A lethal trigger volume (water, lava, pit).</summary>
        public static bool IsKillZone(Collider col) => col != null && col.GetComponentInParent<KillZone>() != null;

        private static readonly RaycastHit[] s_hits = new RaycastHit[8];
        private static readonly Collider[]   s_overlap = new Collider[8];

        /// <summary>
        /// The top solid surface under <paramref name="p"/> within <paramref name="depth"/> metres,
        /// ignoring racers. False when there is nothing to stand on, or a kill zone sits on it.
        /// </summary>
        public static bool TryGetGround(Vector3 p, float depth, out RaycastHit ground)
        {
            ground = default;
            Vector3 origin = p + Vector3.up * 1.2f;
            int n = Physics.RaycastNonAlloc(origin, Vector3.down, s_hits, depth + 1.2f,
                                            Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            float best = float.MaxValue;
            bool found = false;
            for (int i = 0; i < n; i++)
            {
                var h = s_hits[i];
                if (h.collider == null || h.collider.GetComponentInParent<Player>() != null) continue;
                if (h.distance < best) { best = h.distance; ground = h; found = true; }
            }
            if (!found) return false;

            int k = Physics.OverlapSphereNonAlloc(ground.point + Vector3.up * 0.3f, 0.4f, s_overlap,
                                                  Physics.DefaultRaycastLayers, QueryTriggerInteraction.Collide);
            for (int i = 0; i < k; i++)
                if (IsKillZone(s_overlap[i])) return false;
            return true;
        }

        /// <summary>Static, walkable ground under p — not a moving plank, disc or hazard. Safe to respawn onto.</summary>
        public static bool IsSolidStaticGround(Vector3 p)
        {
            if (!TryGetGround(p, 3f, out var g)) return false;
            var c = g.collider;
            return !IsTimedHazard(c) && !IsRideablePlatform(c) && FindObstacleKnockback(c) == null;
        }
    }
}
