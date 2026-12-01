using System.Collections.Generic;
using ithappy.rc;
using UnityEngine;

namespace AdventureMultiplayer
{
    /// <summary>
    /// Answers "how far will this hazard be from point P, t seconds from now?".
    ///
    /// A hazard collider rides on a moving "driver" transform (the object carrying the
    /// RotationScript / OscillateRotation / OscillatePosition). The collider is rigid relative
    /// to that driver, so instead of moving the collider we move the QUERY POINT the opposite
    /// way: express P in the driver's future frame, then map it back through the driver's
    /// current frame, and ask the collider (in its current pose) for the distance. Exact for any
    /// rigid motion, and needs no extra physics objects.
    ///
    /// Drivers implementing <see cref="IPredictableMotion"/> (the RC copies) and the third-party
    /// ithappy.RotationScript (constant spin, public fields) are predicted exactly. Anything else
    /// (ithappy.OscillateRotation, RandomStoneFall, Animator-driven props) is "unpredictable":
    /// only its current pose is known, and callers should add margin.
    /// </summary>
    public static class BotMotionPredictor
    {
        private struct Driver
        {
            public Transform           t;
            public IPredictableMotion  motion;   // exact
            public ithappy.RotationScript spin;  // exact (third-party, constant speed)
            public bool Predictable => motion != null || spin != null;
        }

        private static readonly Dictionary<Collider, Driver> s_cache = new();

        /// <summary>True when the hazard's future pose can be computed exactly.</summary>
        public static bool IsPredictable(Collider hazard) => GetDriver(hazard).Predictable;

        public static bool TrySurface(Collider surface, Vector3 point, float secondsAhead, out RaycastHit hit)
        {
            hit = default;
            if (surface == null || !surface.enabled) return false;
            var driver = GetDriver(surface);
            if (driver.motion == null || driver.t == null) return false;
            driver.motion.PredictPose(secondsAhead, out var position, out var rotation);
            var inverseFuture = Quaternion.Inverse(rotation);
            var origin = driver.t.position + driver.t.rotation * (inverseFuture * (point + Vector3.up * 12f - position));
            var direction = driver.t.rotation * (inverseFuture * Vector3.down);
            if (!surface.Raycast(new Ray(origin, direction), out hit, 24f)) return false;
            var delta = rotation * Quaternion.Inverse(driver.t.rotation);
            hit.point = position + delta * (hit.point - driver.t.position);
            hit.normal = delta * hit.normal;
            return hit.normal.y >= .6f;
        }

        /// <summary>
        /// Distance from <paramref name="point"/> to <paramref name="hazard"/> as it will be
        /// <paramref name="secondsAhead"/> from now (0 when inside). Unpredictable hazards are
        /// evaluated at their current pose.
        /// </summary>
        public static float Clearance(Collider hazard, Vector3 point, float secondsAhead)
        {
            if (hazard == null || !hazard.enabled) return float.MaxValue;

            Vector3 query = point;
            var d = GetDriver(hazard);
            if (d.Predictable && d.t != null && secondsAhead > 0f)
            {
                Vector3 fp; Quaternion fr;
                if (d.motion != null) d.motion.PredictPose(secondsAhead, out fp, out fr);
                else
                {
                    fp = d.t.position;
                    Vector3 axis = d.spin.rotationAxis switch
                    {
                        ithappy.RotationScript.RotationAxis.X => Vector3.right,
                        ithappy.RotationScript.RotationAxis.Z => Vector3.forward,
                        _                                      => Vector3.up,
                    };
                    fr = d.t.rotation * Quaternion.AngleAxis(d.spin.rotationSpeed * secondsAhead, axis);
                }

                // P in the driver's future local frame → back out through its current frame.
                Vector3 local = Quaternion.Inverse(fr) * (point - fp);
                query = d.t.position + d.t.rotation * local;
            }

            var shape = hazard.GetComponent<BotHazardShape>();
            if (shape != null && shape.IsReady) return shape.Clearance(query);
            Vector3 closest = CanClosestPoint(hazard) ? hazard.ClosestPoint(query) : hazard.bounds.ClosestPoint(query);
            return Vector3.Distance(closest, query);
        }

        // Physics.ClosestPoint only supports primitives and convex meshes.
        private static bool CanClosestPoint(Collider c) =>
            c is BoxCollider || c is SphereCollider || c is CapsuleCollider || (c is MeshCollider mc && mc.convex);

        private static Driver GetDriver(Collider c)
        {
            if (s_cache.TryGetValue(c, out var d)) return d;

            d = default;
            var motion = c.GetComponentInParent<IPredictableMotion>();
            if (motion != null)
            {
                d.motion = motion;
                d.t      = ((Component)motion).transform;
            }
            else
            {
                var spin = c.GetComponentInParent<ithappy.RotationScript>();
                if (spin != null) { d.spin = spin; d.t = spin.transform; }
            }
            s_cache[c] = d;
            return d;
        }

        /// <summary>Drop cached drivers (scene change).</summary>
        public static void Clear() => s_cache.Clear();
    }
}
