#if UNITY_EDITOR
using System;
using System.Linq;
using UnityEngine;

namespace AdventureMultiplayer
{
    public partial class RaceBotBrain
    {
        [Serializable]
        public sealed class DebugSnapshot
        {
            public string botId, character, action, reason, controllerState, route;
            public string inputs, nearbyHazards, blocker, lastReplan, spinnerDecision, abilityActivations;
            public int jumpCounter;
            public Vector3 position, velocity, desiredMovement;
            public bool server, grounded;
            public float raceSeconds, mana, waitSeconds;
            public int checkpoint, deaths, recoveries, replans, jumps, waits, stuckLevel;
        }

        // Read raw input fields only: GetJumpDown/GetDashDown consume queued actions.
        public DebugSnapshot GetDebugSnapshot()
        {
            var edge = CurrentEdge;
            var snapshot = new DebugSnapshot
            {
                botId = m_botIdAssigned ? m_botId.ToString() : "unassigned",
                character = name.Replace("(Clone)", ""), server = IsServer,
                position = transform.position, route = RouteStatus,
                controllerState = m_player != null && m_player.states != null && m_player.states.current != null
                    ? m_player.states.current.GetType().Name : "Initializing",
                grounded = m_player != null && m_player.isGrounded,
                velocity = m_player != null ? m_player.lateralVelocity + m_player.verticalVelocity : Vector3.zero,
                desiredMovement = m_input != null ? m_input.desiredMoveDirection : Vector3.zero,
                raceSeconds = m_raceStartTime > 0f ? Mathf.Max(0f, Time.time - m_raceStartTime) : 0f,
                abilityActivations = $"Glide={m_glideUses} Dash={m_dashUses} Roll={m_rollUses} DoubleJump={m_doubleUses} Sprint={m_sprintUses}",
                jumpCounter = m_player != null ? m_player.jumpCounter : 0,
                mana = m_mana != null ? m_mana.CurrentMana : -1f,
                checkpoint = m_nextCpIdx, deaths = m_deaths, recoveries = m_forcedRespawns,
                replans = m_replans, jumps = m_jumps, waits = m_waits, stuckLevel = m_stuckLevel,
                lastReplan = m_replanReason ?? "None", blocker = m_lastBlocker ?? "None reported",
                nearbyHazards = edge?.Hazards == null ? "None" : string.Join(", ",
                    edge.Hazards.Where(h => h != null).Select(h => h.name).Distinct()),
                spinnerDecision = m_logWaiting || m_logJumpActive ? m_logDecision.ToString() : "Not active",
                waitSeconds = m_logWaiting ? Mathf.Max(0f, Time.time - m_logWaitStarted)
                    : m_waiting ? Mathf.Max(0f, Time.time - m_waitStart) : 0f,
                inputs = m_input == null ? "None" : string.Join(", ", new[]
                {
                    m_input.jumpQueued ? "Jump queued" : null, m_input.runHeld ? "Run held" : null,
                    m_input.glideHeld ? "Glide held" : null, m_input.rollHeld ? "Roll held" : null,
                    m_input.dashQueued ? "Dash queued" : null, m_input.spinQueued ? "Spin queued" : null,
                    m_input.stompQueued ? "Stomp queued" : null, m_input.airDiveQueued ? "Air dive queued" : null
                }.Where(s => s != null))
            };

            if (!IsServer) Set("Remote bot", "Decisions run on the host/server; inspect that Editor for the full history.");
            else if (m_player == null || m_input == null) Set("Initializing", "Waiting for player and input components.");
            else if (!m_player.isAlive || Time.time < m_deadUntil) Set("Respawning", "Dead or waiting for the respawn delay.");
            else if (!enabled) Set("Stopped", "The brain is disabled (for example, after finishing the race).");
            else if (m_stun != null && m_stun.IsStunned) Set("Stunned", "A stun effect currently owns movement.");
            else if (m_slip != null && m_slip.IsSlipping) Set("Slipping", "A slip effect currently owns movement.");
            else if (RaceManager.Instance != null && !RaceManager.Instance.RaceStarted.Value) Set("Countdown", "Waiting for the race to start.");
            else if (Time.time < m_backUpUntil) Set("Backing up", "Trying a checked, supported retreat to get unstuck.");
            else if (m_escapeJump) Set("Recovery jump", "Completing a checked escape jump before considering a reset.");
            else if (m_rejoinBlocked) Set("Blocked rejoin", "Walking to this route marker is blocked. Jump check: " + m_escapeRejectReason);
            else if (m_waitingForJumpLanding && m_waiting) Set("Waiting for jump landing", "Waiting for the moving receiving platform to reach the planned landing height.");
            else if (m_crowdAction != null) Set(m_crowdAction, m_crowdReason);
            else if (m_logJumpActive) Set("Jumping over spinner/log", m_logJumpRun
                ? "The predicted flight and landing are clear; using running speed."
                : "The predicted flight and landing are clear; using walking speed for clearance.");
            else if (m_logWaiting) Set("Waiting for spinner/log", m_logDecision == BotRotatingLogPlanner.Decision.Jump
                ? "A jump is planned; lateral movement must align with the jump heading."
                : "No collision-free walking or jumping trajectory at this rotation; rechecking and bounding the wait.");
            else if (m_waiting) Set("Waiting", (edge?.To.IsWait == true ? edge.To.Wp : edge?.From.Wp)?.waitFor == BotWaypoint.WaitFor.Footing
                ? "Waiting for the receiving platform to be supported and reachable."
                : "Waiting for a hazard window. Reported blocker: " + snapshot.blocker);
            else if (m_bounceFlight != null && m_bounceFlight == edge) Set(m_player.isGrounded ? "Completing spring landing" : "Mushroom/spring flight",
                m_player.isGrounded ? "Ground contact restored; completing the bounce route's landing point."
                    : "The launch surface confirmed its impulse; steering toward the landing.");
            else if (edge?.IsBounce == true) Set("Waiting for mushroom/spring", "Moving onto the launch point; waiting for a confirmed spring impulse.");
            else if (m_glideFlight || m_glideActivated) Set(m_input.glideHeld ? "Gliding" : "Jump/glide approach",
                m_input.glideHeld ? "Holding Glide through descent toward the checked landing corridor."
                    : "Gaining jump height, or releasing the glider to land.");
            else if (PickupTripActive) Set("Collecting power-up", m_returningFromPickup ? "Returning to the route after a pickup." : "Taking a checked detour to a power-up.");
            else if (m_approach != null) Set("Rejoining route", "Moving to a reachable route node after planning or displacement.");
            else if (m_jumped || !m_player.isGrounded) Set("Airborne", "Steering toward the current route landing.");
            else Set("Following route", edge == null ? "Moving toward the finish/checkpoint." : "Following the current " + edge.Move + " segment.");
            return snapshot;

            void Set(string action, string reason) { snapshot.action = action; snapshot.reason = reason; }
        }
    }
}
#endif
