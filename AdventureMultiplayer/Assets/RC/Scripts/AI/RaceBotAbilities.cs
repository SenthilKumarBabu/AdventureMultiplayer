using System.Collections.Generic;
using PLAYERTWO.PlatformerProject;
using UnityEngine;

namespace AdventureMultiplayer
{
    public partial class RaceBotBrain
    {
        private int m_glideUses, m_dashUses, m_rollUses, m_doubleUses, m_sprintUses;
        private bool m_sprinting, m_highJumpFlight;
        private float m_highJumpStarted, m_nextHighJump;
        private Vector3 m_highJumpHeading;

        private void ObserveGlide() { m_glideUses++; AbilityConfirmed("Glide"); }
        private void ObserveDash() { m_dashUses++; AbilityConfirmed("Dash"); }
        private void ObserveRoll() { m_rollUses++; AbilityConfirmed("Roll"); }
        private void ObserveJump()
        {
            if (m_ability == Ability.AirJump && m_player.jumpCounter >= 2)
            { m_doubleUses++; AbilityConfirmed("DoubleJump"); }
        }
        private void AbilityConfirmed(string ability) => Debug.Log(
            $"[RaceBotBrain] Bot {BotId} ('{name}') ABILITY CONFIRMED {ability} at {transform.position:F1}.");
        private void ObserveSprint()
        {
            bool active = m_player.isAlive && m_player.stats.current.canRun && m_input.runHeld &&
                m_player.lateralVelocity.magnitude > m_player.stats.current.topSpeed + .5f;
            if (active && !m_sprinting) { m_sprintUses++; AbilityConfirmed("Sprint"); }
            m_sprinting = active;
        }

        // Hazard lists contain the entire sweep bounds, including obstacles well
        // above/beside this path. Validate the actual body corridor at its ETA.
        private bool AbilityCorridorSafe(BotNavGraph.Edge edge, float metres, float speed,
            out Vector3 heading, out List<Collider> hazards)
        {
            heading = SegmentDir(edge);
            hazards = new List<Collider>();
            // Tiny route segments can zigzag across otherwise open ground.
            // Aim along the committed corridor, then validate that actual chord.
            float ahead = 0f;
            Vector3 previous = transform.position;
            for (int i = m_pathIdx; i < m_path.Count; i++)
            {
                Vector3 delta = BotNavGraph.Flat(m_path[i].To.Pos - previous);
                if (ahead + delta.magnitude >= metres)
                {
                    Vector3 corridorEnd = previous + delta.normalized * (metres - ahead);
                    heading = BotNavGraph.Flat(corridorEnd - transform.position).normalized;
                    break;
                }
                ahead += delta.magnitude;
                previous = m_path[i].To.Pos;
            }
            if (Vector3.Angle(BotNavGraph.Flat(transform.forward), heading) > 35f) return false;
            float length = 0f;
            for (int i = m_pathIdx; i < m_path.Count && length < metres; i++)
            {
                var leg = m_path[i];
                if (leg.Move != BotNavGraph.Move.Walk || leg.From.IsWait || leg.To.IsWait ||
                    leg.To.Wp.action != BotWaypoint.Action.Walk ||
                    Vector3.Angle(SegmentDir(leg), heading) > 75f) return false;
                length += i == m_pathIdx ? BotNavGraph.Flat(leg.To.Pos - transform.position).magnitude
                    : BotNavGraph.Flat(leg.To.Pos - leg.From.Pos).magnitude;
                foreach (var h in leg.Hazards) if (h != null && !hazards.Contains(h)) hazards.Add(h);
            }
            if (length < metres) return false;
            Vector3 end = transform.position + heading * metres;
            Vector3 side = Vector3.Cross(Vector3.up, heading) * (m_player.radius * .8f);
            if (!BotCrowdPlanner.ClearOfRacers(m_player, transform.position, end)) return false;
            float previousFloor = transform.position.y - m_player.height * .5f;
            for (float d = 0f; d <= metres; d += .5f)
            {
                var at = transform.position + heading * d;
                at.y = previousFloor + 2f;
                if (!BotWorld.TryGetGround(at, 3f, out var floor) || floor.normal.y < .7f ||
                    BotWorld.IsHazard(floor.collider) || BotWorld.IsRideablePlatform(floor.collider) ||
                    Mathf.Abs(floor.point.y - previousFloor) > .6f) return false;
                for (int sign = -1; sign <= 1; sign += 2)
                    if (!BotWorld.TryGetGround(at + side * sign, 3f, out var flank) ||
                        flank.normal.y < .7f || Mathf.Abs(flank.point.y - floor.point.y) > .3f ||
                        BotWorld.IsHazard(flank.collider) || BotWorld.IsRideablePlatform(flank.collider)) return false;
                previousFloor = floor.point.y;
                foreach (var c in Physics.OverlapCapsule(floor.point + Vector3.up * (m_player.radius + .03f),
                    floor.point + Vector3.up * (m_player.height - m_player.radius + .03f), m_player.radius,
                    Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                    if (c != floor.collider && c.GetComponentInParent<Player>() == null && !hazards.Contains(c)) return false;
                foreach (var h in hazards)
                    for (float y = m_player.radius; y <= m_player.height - m_player.radius + .01f; y += .25f)
                        if (BotMotionPredictor.Clearance(h, floor.point + Vector3.up * y,
                            d / Mathf.Max(1f, speed)) < m_player.radius + .1f) return false;
            }
            return true;
        }

        private bool BeforeAirborneCheckpoint(Vector3 heading, float metres)
        {
            float ahead = Vector3.Dot(BotNavGraph.Flat(CurrentCheckpointPos() - transform.position), heading);
            return ahead <= 0f || ahead > metres + 2f;
        }

        // Check the body throughout ascent, held glide and released descent at
        // each obstacle's predicted rotation, rather than only at ground height.
        private bool GlideFlightClear(Vector3 heading, float length, List<Collider> hazards)
        {
            var stats = m_player.stats.current;
            float up = m_jumpV / m_riseG, peak = m_jumpV * m_jumpV / (2f * m_riseG);
            float gravity = Mathf.Max(.01f, stats.glidingGravity);
            float cap = Mathf.Max(.01f, stats.glidingMaxFallSpeed);
            float release = Mathf.Max(up + .25f, (length - 3f) / m_airSpeed);
            float held = release - up, accelerating = Mathf.Min(held, cap / gravity);
            float releaseY = peak - .5f * gravity * accelerating * accelerating - cap * Mathf.Max(0f, held - accelerating);
            float velocity = Mathf.Min(cap, gravity * held);
            float end = release + (-velocity + Mathf.Sqrt(velocity * velocity + 2f * m_fallG * Mathf.Max(0f, releaseY))) / m_fallG;
            for (float t = .05f; t <= end; t += .05f)
            {
                float elapsed = Mathf.Max(0f, t - up), a = Mathf.Min(elapsed, cap / gravity);
                float y = t < up ? m_jumpV * t - .5f * m_riseG * t * t
                    : t <= release ? peak - .5f * gravity * a * a - cap * Mathf.Max(0f, elapsed - a)
                    : releaseY - velocity * (t - release) - .5f * m_fallG * (t - release) * (t - release);
                Vector3 root = transform.position + heading * m_airSpeed * t + Vector3.up * y;
                foreach (var h in hazards)
                    for (float offset = -.5f; offset <= .501f; offset += .25f)
                        for (float margin = -.1f; margin <= .101f; margin += .1f)
                            if (BotMotionPredictor.Clearance(h, root + Vector3.up * offset, Mathf.Max(0f, t + margin)) < m_player.radius + .1f) return false;
                foreach (var c in Physics.OverlapCapsule(root + Vector3.down * .5f, root + Vector3.up * .5f,
                    m_player.radius, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                {
                    if (c.GetComponentInParent<Player>() != null || hazards.Contains(c)) continue;
                    // A rising slope may end the descent earlier than flat ground.
                    if (t > release && BotWorld.TryGetGround(root + Vector3.up * .1f,
                        m_player.height * .5f + .25f, out var floor) && floor.collider == c && floor.normal.y >= .7f) return true;
                    return false;
                }
            }
            return true;
        }

        private bool HighJumpAirspaceClear(Vector3 heading, List<Collider> hazards, float flight)
        {
            float up = m_jumpV / m_riseG, peak = m_jumpV * m_jumpV / (2f * m_riseG);
            for (float t = 0f; t <= flight; t += .05f)
            {
                float y = t < up * 2f
                    ? (t < up ? m_jumpV * t - .5f * m_riseG * t * t
                        : peak + m_jumpV * (t - up) - .5f * m_riseG * (t - up) * (t - up))
                    : peak * 2f - .5f * m_fallG * (t - up * 2f) * (t - up * 2f);
                Vector3 root = transform.position + heading * m_airSpeed * t + Vector3.up * y;
                foreach (var h in hazards)
                    for (float offset = -.5f; offset <= .501f; offset += .25f)
                        if (BotMotionPredictor.Clearance(h, root + Vector3.up * offset, t) < m_player.radius + .1f) return false;
                foreach (var c in Physics.OverlapCapsule(root + Vector3.down * .5f, root + Vector3.up * .5f,
                    m_player.radius, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                    if (c.GetComponentInParent<Player>() == null && !hazards.Contains(c)) return false;
            }
            return true;
        }

        private void UseHighJump(BotNavGraph.Edge edge, bool grounded)
        {
            if (!grounded || m_highJumpFlight || Time.time < m_nextHighJump || m_jumped ||
                m_waiting || m_input.jumpQueued || edge == null || m_currentSpeed < .8f ||
                m_player.stats.current.multiJumps < 2 ||
                (GetComponent<SpikeCooldown>() is { IsOnCooldown: true })) return;
            if (Time.time < m_nextAbilityCheck) return;
            m_nextAbilityCheck = Time.time + .1f;
            float up = m_jumpV / m_riseG, peak = m_jumpV * m_jumpV / (2f * m_riseG);
            float flight = up * 2f + Mathf.Sqrt(4f * peak / m_fallG);
            float distance = m_airSpeed * flight + Mathf.Max(1f, m_airSpeed * .2f);
            if (!AbilityCorridorSafe(edge, distance, m_airSpeed,
                out var heading, out var hazards) || !BeforeAirborneCheckpoint(heading, distance) || !HighJumpAirspaceClear(heading, hazards, flight)) return;
            m_highJumpFlight = true; m_highJumpStarted = Time.time; m_nextHighJump = Time.time + .15f;
            m_highJumpHeading = heading;
            m_jumped = m_wantDouble = true; m_doubled = false; m_jumpTime = Time.time;
            m_input.jumpQueued = true; m_jumps++;
            m_input.SetMovementImmediately(heading);
            m_nextRoutineReplan = Mathf.Max(m_nextRoutineReplan, Time.time + flight + .5f);
        }

        private bool SteerHighJump(bool grounded)
        {
            if (!m_highJumpFlight) return false;
            if (grounded && Time.time - m_highJumpStarted > .25f)
            {
                m_highJumpFlight = m_jumped = m_wantDouble = false;
                RequestReplan("landed after high jump"); Plan(); return false;
            }
            Drive(m_highJumpHeading, 1f, true);
            m_input.SetMovementImmediately(m_highJumpHeading);
            return true;
        }
    }
}
