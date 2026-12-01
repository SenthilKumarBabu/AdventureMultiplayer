using UnityEngine;

namespace AdventureMultiplayer
{
    public partial class RaceBotBrain
    {
        private Vector3 m_crowdTarget, m_crowdExit, m_crowdHeading;
        private float m_crowdUntil, m_crowdJumpTime, m_crowdNextHop;
        private bool m_crowdFlight, m_crowdRun;
        private string m_crowdAction, m_crowdReason;

        private bool SteerCrowdFlight(bool grounded)
        {
            m_crowdAction = m_crowdReason = null;
            if (!m_crowdFlight) return false;
            if (grounded && Time.time - m_crowdJumpTime > .25f)
            {
                m_crowdFlight = false;
                RequestReplan("landed after passing racer");
                return false;
            }
            // Do not retain a stale flight after a teleport or interrupted jump.
            if (Time.time - m_crowdJumpTime > 3f) { m_crowdFlight = false; return false; }
            m_crowdAction = "Jumping past racer";
            m_crowdReason = "Holding the checked heading until landing.";
            Drive(m_crowdHeading, 1f, m_crowdRun);
            return true;
        }

        private void SteerAroundRacers(BotNavGraph.Edge edge, Vector3 pos,
            ref Vector3 direction, ref float speed, ref bool run)
        {
            bool open = edge.Move == BotNavGraph.Move.Walk && !edge.To.IsWait &&
                edge.To.Wp.action == BotWaypoint.Action.Walk && !JumpWithin(5f) &&
                !HazardsWithin(5f) && !PickupTripActive;
            if (Time.time < m_crowdUntil && BotNavGraph.Flat(m_crowdTarget - pos).magnitude <= .4f)
                m_crowdTarget = m_crowdExit;
            if (open && Time.time < m_crowdUntil &&
                BotNavGraph.Flat(m_crowdTarget - pos).magnitude > .4f &&
                BotPickupPlanner.CanWalk(pos, m_crowdTarget) &&
                BotCrowdPlanner.ClearOfRacers(m_player, pos, m_crowdTarget))
            {
                direction = BotNavGraph.Flat(m_crowdTarget - pos).normalized;
                speed = .8f; run = false;
                m_crowdAction = "Passing racer";
                m_crowdReason = "Following a supported passing corridor until clear.";
                return;
            }
            m_crowdUntil = 0f;
            var blocker = BotCrowdPlanner.FindBlocker(m_player, pos, direction);
            if (blocker == null) return;
            if (open && BotCrowdPlanner.TryPass(m_player, pos, direction, out var beside, out var target))
            {
                m_crowdTarget = beside; m_crowdExit = target;
                m_crowdUntil = Time.time + 3f;
                direction = BotNavGraph.Flat(beside - pos).normalized;
                speed = .8f; run = false;
                m_crowdAction = "Passing racer";
                m_crowdReason = "Checked room beside " + blocker.name + ".";
                return;
            }
            // Only one bot in a pair may initiate a hop. Humans always have priority.
            var other = blocker.GetComponent<RaceBotBrain>();
            bool priority = other == null || (!other.m_crowdFlight &&
                (other.m_input == null || Vector3.Dot(other.m_input.desiredMoveDirection, direction) >= 0f || BotId < other.BotId));
            if (open && priority && Time.time >= m_crowdNextHop && !m_jumped &&
                m_player.stats.current.canJump && StraightSafeAhead(edge, 12f) &&
                TryCrowdHop(pos, direction))
            {
                m_crowdHeading = direction;
                m_crowdFlight = true; m_crowdJumpTime = Time.time; m_crowdNextHop = Time.time + 3f;
                m_currentSpeed = 1f;
                m_input.SetMovementImmediately(direction);
                m_input.jumpQueued = true; m_jumps++;
                speed = 1f; run = m_crowdRun;
                m_crowdAction = "Jumping past racer";
                m_crowdReason = "The full jump and landing corridor over " + blocker.name + " are clear.";
                Debug.Log($"[RaceBotBrain] Bot {BotId} ('{name}') jumping past racer '{blocker.name}'.");
                return;
            }
            // A short queue is preferable to pushing a racer off a narrow bridge.
            // Do not set m_waiting: the existing bounded stall recovery still applies.
            speed = BotNavGraph.Flat(blocker.transform.position - pos).magnitude < 1.5f ? 0f : .3f;
            run = false;
            if (speed <= 0f)
            {
                m_currentSpeed = 0f;
                m_input.StopImmediately();
                m_player.lateralVelocity = Vector3.zero;
            }
            m_crowdAction = "Following racer";
            m_crowdReason = "No safe passing corridor beside " + blocker.name + "; slowing down and rechecking.";
        }

        private bool TryCrowdHop(Vector3 pos, Vector3 direction)
        {
            m_crowdNextHop = Time.time + .25f;
            var stats = m_player.stats.current;
            foreach (bool running in new[] { true, false })
            {
                if (running && (!stats.canRun || !stats.canRunOnAir || (m_mana != null && m_mana.CurrentMana < 20f))) continue;
                float speed = running ? m_airSpeed : stats.topSpeed;
                if (!BotCrowdPlanner.CanHop(m_player, pos, direction, speed,
                    m_jumpV, m_riseG, m_fallG, out _, Vector3.Dot(m_player.lateralVelocity, direction), stats.airAcceleration)) continue;
                m_crowdRun = running;
                return true;
            }
            return false;
        }
    }
}
