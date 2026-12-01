using System.Collections.Generic;
using PLAYERTWO.PlatformerProject;
using UnityEngine;

namespace AdventureMultiplayer
{
    public partial class RaceBotBrain
    {
        private bool m_escapeJump;
        private Vector3 m_escapeHeading, m_escapeAnchor;
        private Vector3 m_escapeProgressDirection;
        private float m_escapeStarted, m_escapeGraceUntil;
        private float m_escapeMoveDelay;
        private float m_nextEscapeProbe;
        private int m_escapeAttempts;
        private string m_escapeRejectReason;
        private bool RejectRecovery(string reason) { m_escapeRejectReason = reason; return false; }

        private bool TryRecoveryJump()
        {
            if (Time.time < m_escapeGraceUntil) return true;
            // Keep a fixed route direction throughout this recovery episode. Sideways
            // movement and returning to an earlier landing must not replenish retries.
            if (m_escapeProgressDirection.sqrMagnitude < .5f && CurrentEdge != null)
                m_escapeProgressDirection = SegmentDir(CurrentEdge);
            if (Vector3.Dot(BotNavGraph.Flat(transform.position - m_escapeAnchor),
                    m_escapeProgressDirection) > 2f)
            {
                m_escapeAnchor = transform.position;
                m_escapeAttempts = 0;
                if (CurrentEdge != null) m_escapeProgressDirection = SegmentDir(CurrentEdge);
            }
            if (m_escapeAttempts >= 2) return RejectRecovery("escape attempts exhausted without forward route progress");
            if (!m_player.isAlive || !m_player.isGrounded ||
                !m_player.stats.current.canJump || m_waiting || m_logJumpActive ||
                m_input.jumpQueued || m_glideFlight || m_highJumpFlight || PickupTripActive || m_crowdAction != null ||
                CurrentEdge == null || (m_approach == null && CurrentEdge.Move != BotNavGraph.Move.Walk && CurrentEdge.Move != BotNavGraph.Move.Careful) ||
                BotWorld.IsRideablePlatform(m_player.groundHit.collider)) return RejectRecovery($"recovery gated: grounded={m_player.isGrounded}, waiting={m_waiting}, edge={CurrentEdge?.Move}, approach={m_approach != null}, queued={m_input.jumpQueued}, glide={m_glideFlight}");
            Vector3 target = m_approach != null ? m_approach.Pos : CurrentEdge.To.Pos;
            if (Time.time < m_nextEscapeProbe) return RejectRecovery("waiting for next escape probe");
            m_nextEscapeProbe = Time.time + .25f;
            m_escapeRejectReason = null;
            // Prefer escaping along the race route, rather than jumping back toward
            // the blocked approach marker that caused this recovery.
            Vector3 forward = SegmentDir(CurrentEdge);
            if (forward.sqrMagnitude < .5f)
                forward = BotNavGraph.Flat(target - transform.position).normalized;
            foreach (float delay in new[] { 0f, .15f, .3f })
            foreach (float angle in new[] { 0f, 30f, -30f, 60f, -60f, 90f, -90f, 135f, -135f, 180f })
            {
                if (delay > 0f && m_player.lateralVelocity.magnitude > .5f) continue;
                m_escapeMoveDelay = delay;
                Vector3 heading = Quaternion.Euler(0, angle, 0) * forward;
                var stats = m_player.stats.current;
                float speed = stats.canRun && stats.canRunOnAir ? stats.runningTopSpeed : stats.topSpeed;
                if (!RecoveryJumpClear(heading, speed, out float flight)) continue;
                m_escapeAttempts++;
                m_escapeHeading = heading;
                m_escapeStarted = Time.time;
                m_escapeGraceUntil = Time.time + flight + 2f;
                m_escapeJump = true;
                ResetStuck();
                m_input.jumpQueued = true;
                m_jumps++;
                DriveRecoveryJump();
                Debug.Log($"[RaceBotBrain] Bot {BotId} ('{name}') RECOVERY JUMP {m_escapeAttempts}/2 at {transform.position:F1}: checked flight and landing; deferring reset.");
                return true;
            }
            return false;
        }

        private bool TryRecoveryStep(Vector3 forward)
        {
            foreach (float turn in new[] { 180f, 90f, -90f, 135f, -135f })
            {
                Vector3 direction = Quaternion.Euler(0, turn, 0) * forward;
                Vector3 end = transform.position + direction * .75f;
                if (!BotPickupPlanner.CanWalk(transform.position, end) ||
                    !BotCrowdPlanner.ClearOfRacers(m_player, transform.position, end)) continue;
                m_backUpDirection = direction;
                m_backUpUntil = Time.time + .2f;
                Debug.Log($"[RaceBotBrain] Bot {BotId} ('{name}') RECOVERY STEP at {transform.position:F1}: making room for a rejoin jump.");
                return true;
            }
            return false;
        }

        private bool SteerRecoveryJump()
        {
            if (!m_escapeJump) return false;
            if (!m_player.isAlive || Time.time - m_escapeStarted > 4f)
            { m_escapeJump = false; return false; }
            if (m_player.isGrounded && Time.time - m_escapeStarted > .25f)
            {
                m_escapeJump = false;
                ResetStuck();
                RequestReplan("landed after recovery jump");
                Debug.Log($"[RaceBotBrain] Bot {BotId} ('{name}') RECOVERY LANDED at {transform.position:F1} without resetting.");
                return false;
            }
            DriveRecoveryJump();
            return true;
        }

        private void DriveRecoveryJump()
        {
            if (Time.time - m_escapeStarted < m_escapeMoveDelay)
            {
                m_input.StopImmediately();
                m_input.runHeld = false;
                return;
            }
            Drive(m_escapeHeading, 1f, true);
            m_input.SetMovementImmediately(m_escapeHeading);
        }

        private bool RecoveryJumpClear(Vector3 heading, float speed, out float flight)
        {
            flight = 0f;
            if (m_player.groundHit.collider == null) return RejectRecovery("no supporting collider");
            if (!m_player.groundHit.collider.Raycast(new Ray(transform.position + Vector3.up * .1f,
                    Vector3.down), out var support, 1.8f)) return RejectRecovery("support ray misses ground");
            float velocity = m_player.stats.current.maxJumpHeight;
            float up = velocity / m_riseG, peak = velocity * up * .5f;
            if (velocity <= 0f || speed <= 0f) return RejectRecovery("no jump velocity");
            flight = up + Mathf.Sqrt(2f * peak / m_fallG);
            float initial = Mathf.Clamp(Vector3.Dot(m_player.lateralVelocity, heading), 0f, speed);
            float acceleration = Mathf.Max(1f, m_player.stats.current.airAcceleration);
            float Travel(float t)
            {
                t = Mathf.Max(0f, t - m_escapeMoveDelay);
                float a = Mathf.Min(t, (speed - initial) / acceleration);
                return initial * a + .5f * acceleration * a * a + speed * Mathf.Max(0f, t - a);
            }
            RaycastHit landing = default;
            for (int i = 0; i < 5; i++)
            {
                Vector3 end = support.point + heading * Travel(flight);
                if (!BotWorld.TryGetGround(end + Vector3.up * (peak + 2f), peak + 4f, out landing) ||
                    landing.normal.y < .7f || BotWorld.IsHazard(landing.collider) ||
                    BotWorld.IsKillZone(landing.collider) || BotWorld.IsRideablePlatform(landing.collider)) return RejectRecovery("no suitable landing ground");
                float dy = landing.point.y - support.point.y;
                if (dy > peak - .4f || dy < -1f) return RejectRecovery($"landing height difference {dy:F2}");
                flight = up + Mathf.Sqrt(2f * (peak - dy) / m_fallG);
            }
            var hazards = new List<Collider>();
            foreach (var c in Physics.OverlapSphere(transform.position, Travel(flight) + peak + 3f))
                if (BotWorld.IsHazard(c)) hazards.Add(c);
            int steps = Mathf.CeilToInt(flight / .025f);
            for (int i = 1; i < steps; i++)
            {
                float t = flight * i / steps;
                float y = t < up ? velocity * t - .5f * m_riseG * t * t
                    : peak - .5f * m_fallG * (t - up) * (t - up);
                Vector3 feet = support.point + heading * Travel(t) + Vector3.up * y;
                foreach (var h in hazards)
                    for (float height = m_player.radius; height <= m_player.height - m_player.radius + .01f; height += .25f)
                        if (BotMotionPredictor.Clearance(h, feet + Vector3.up * height, t) < m_player.radius + .1f) return RejectRecovery($"hazard {h.name} blocks flight at {t:F2}s");
                foreach (var c in Physics.OverlapCapsule(feet + Vector3.up * (m_player.radius + .03f),
                    feet + Vector3.up * (m_player.height - m_player.radius + .03f), m_player.radius,
                    Physics.DefaultRaycastLayers, QueryTriggerInteraction.Collide))
                {
                    var racer = c.GetComponentInParent<Player>();
                    if (racer == m_player || c.isTrigger && racer == null ||
                        hazards.Contains(c) && BotMotionPredictor.IsPredictable(c)) continue;
                    return RejectRecovery($"solid {c.name} blocks flight at {t:F2}s");
                }
            }
            // Include a short supported runout so landing at an edge is not an escape.
            if (!BeforeAirborneCheckpoint(heading, Travel(flight))) return RejectRecovery("jump would skip checkpoint");
            return BotPickupPlanner.CanWalk(landing.point + Vector3.up, landing.point + Vector3.up + heading * (speed * .2f + .5f)) || RejectRecovery("landing runout blocked");
        }
    }
}
