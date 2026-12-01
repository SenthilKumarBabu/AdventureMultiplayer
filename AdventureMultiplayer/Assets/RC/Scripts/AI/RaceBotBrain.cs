using System.Collections.Generic;
using PLAYERTWO.PlatformerProject;
using Unity.Netcode;
using UnityEngine;

namespace AdventureMultiplayer
{
    /// <summary>
    /// Race AI, server-only. Drives AIPlayerInputManager exactly like a human's input, in
    /// three layers:
    ///
    ///   PLAN   — A* over the level's <see cref="BotNavGraph"/> (typed moves: walk, careful,
    ///            jump, double jump, wait). Re-plans from wherever the bot actually is whenever
    ///            reality diverges from the plan: knocked off the line, respawned, un-stunned,
    ///            stuck, or periodically to route around crowds and spots that killed it.
    ///   STEER  — follows the current edge every frame: lane spread, careful line-holding,
    ///            take-offs and air control, racer side-stepping, and hazard TIMING — at a wait
    ///            point (designer Wait or any edge with hazards on it) it predicts where each
    ///            hazard will be when the bot arrives (<see cref="BotMotionPredictor"/>) and goes
    ///            on the first safe window.
    ///   DECIDE — utility scoring a few times a second: which held power-up is worth firing
    ///            now, and whether a nearby box is worth a detour.
    ///
    /// Difficulty never changes what the bot knows, only how well it executes (<see cref="BotSkill"/>).
    /// Scenes without a BotRoute fall back to plain checkpoint steering — generate routes with
    /// Tools > RC > Bot Route > Auto Generate Routes.
    /// </summary>
    [RequireComponent(typeof(AIPlayerInputManager))]
    [RequireComponent(typeof(NetworkObject))]
    [AddComponentMenu("Adventure Multiplayer/Race Bot Brain")]
    public partial class RaceBotBrain : NetworkBehaviour
    {
        // ── Inspector ─────────────────────────────────────────────────────────

        [Header("Difficulty")]
        [SerializeField] private BotDifficulty difficulty = BotDifficulty.Medium;
        [Tooltip("Each bot's skill numbers are nudged by up to ± this fraction so same-tier bots differ.")]
        [SerializeField, Range(0f, 0.4f)] private float perBotVariance = 0.15f;

        [Header("Checkpoints")]
        [Tooltip("Slack around an ordinary checkpoint's trigger bounds that counts as reaching it.")]
        [SerializeField] private float arrivalRadius = 3.5f;
        [Tooltip("Used for the finish line only when it has no Collider.")]
        [SerializeField] private float finishArrivalRadius = 1f;

        [Header("Re-planning")]
        [Tooltip("Grounded this far (m, horizontal) from the current edge → re-plan from where the bot is.")]
        [SerializeField] private float offRouteDistance = 4f;
        [Tooltip("Seconds between routine re-plans (crowding, death memory).")]
        [SerializeField] private float replanInterval = 3f;

        [Header("Hazard Timing")]
        [Tooltip("How far ahead along the plan (m) a wait point checks for hazards.")]
        [SerializeField] private float hazardLookAhead = 9f;
        [Tooltip("Clearance (m) the bot's body needs from a hazard, before the skill's safety margin.")]
        [SerializeField] private float bodyRadius = 0.5f;

        [Header("Stuck Recovery")]
        [SerializeField] private float stuckCheckInterval = 0.6f;
        [SerializeField] private float stuckMoveThreshold = 0.25f;

        [Header("Power-ups")]
        [SerializeField] private float powerUpDetectionRadius = 14f;
        [Tooltip("Maximum distance (m) a pickup may sit beside the upcoming safe walking path.")]
        [SerializeField] private float powerUpPathRadius = 3f;

        [Header("Debug")]
        [SerializeField] private float progressLogInterval = 3f;

        // ── Identity ──────────────────────────────────────────────────────────

        private static ulong s_nextBotId = 10000UL;
        private ulong m_botId;
        private bool  m_botIdAssigned;

        /// <summary>
        /// Unique race-participant ID (10000+), the bot equivalent of a human's OwnerClientId —
        /// which bots can't use since they're all server-owned (OwnerClientId 0). Lazily assigned
        /// so it's valid whichever NetworkBehaviour on this object spawns first.
        /// </summary>
        public ulong BotId
        {
            get
            {
                if (!m_botIdAssigned) { m_botId = s_nextBotId++; m_botIdAssigned = true; }
                return m_botId;
            }
        }

        /// <summary>Overrides the Inspector difficulty. Must be called before the NetworkObject spawns (see BotSpawner).</summary>
        public void SetDifficulty(BotDifficulty value) => difficulty = value;

        /// <summary>Debug line for the editor bot cams: "L1 #42→43 Jump (waiting)".</summary>
        public string RouteStatus
        {
            get
            {
                if (m_graph == null) return "no graph (checkpoint steering)";
                if (m_detourBox != null) return "collecting nearby power-up";
                if (m_returningFromPickup) return "rejoining route after pickup";
                if (m_approach != null) return $"→ rejoin L{m_approach.Lane} #{m_approach.LaneIdx}";
                var e = CurrentEdge;
                if (e == null) return "→ finish";
                return $"L{e.To.Lane} #{e.From.LaneIdx}→{e.To.LaneIdx} {e.Move}{(e.CrossLane ? " (merge)" : "")}" +
                       $"{(m_waiting ? " (waiting)" : "")}";
            }
        }

        // Every active bot, for crowd-aware planning.
        private static readonly List<RaceBotBrain> s_active = new();

        // ── References ────────────────────────────────────────────────────────

        private AIPlayerInputManager   m_input;
        private Player                 m_player;
        private NetworkRespawner       m_respawner;
        private PlayerPowerUpInventory m_inventory;
        private StunEffect             m_stun;
        private SlipEffect             m_slip;
        private BotSkill               m_skill;
        private float                  m_runSpeed = BotNavGraph.NominalSpeed;
        private float                  m_airSpeed = 5f;

        // This character's jump, from its PlayerStats: initial upward speed, rise / fall
        // gravity, and whether it has an air jump. Used to refuse gaps it can't clear.
        private float m_jumpV = 15f, m_riseG = 38f, m_fallG = 65f;
        private bool  m_canDoubleJump;
        private bool  m_statsRead;

        // This character's ability, read from its stats flags.
        private enum Ability { None, Glide, Dash, Sprint, Roll, AirJump }
        private Ability    m_ability;
        private float      m_dashDistance;
        private ManaSystem m_mana;
        private float      m_nextAbilityLog;

        // ── Race state ────────────────────────────────────────────────────────

        private RaceCheckpoint[] m_checkpoints;
        private int              m_nextCpIdx;
        private Collider         m_cpCollider;
        private int              m_cpColliderIdx = -1;
        private float            m_raceStartTime;
        private float            m_nextPosReport;
        private const float      k_posReportInterval = 0.05f;

        // ── Plan ──────────────────────────────────────────────────────────────

        private BotNavGraph                  m_graph;
        private readonly List<BotNavGraph.Edge> m_path = new();
        private int                          m_pathIdx;
        private BotNavGraph.Node             m_approach;        // walking back onto the graph
        private float                        m_approachDeadline;
        private bool                         m_rejoinClosest;
        private bool                         m_resetRouteProgress;
        private bool                         m_respawnReplanPending;
        private bool                         m_allowBackwardRejoin;
        private bool                         m_needsEntryAction;
        private bool                         m_replanRequested;
        private string                       m_replanReason;
        private float                        m_nextRoutineReplan;
        private float                        m_offRouteSince = -1f;
        private Vector3                      m_lastFramePos;
        private readonly Dictionary<BotNavGraph.Edge, float> m_edgeDeathCost = new();
        private bool                         m_noGraphLogged;
        // Keep the authored racing lines in use. This is a finite preference: impossible
        // jumps and remembered deaths can still make another route the better choice.
        private const float k_routeAffinityPerMetre = 0.02f;

        private BotNavGraph.Edge CurrentEdge => m_pathIdx < m_path.Count ? m_path[m_pathIdx] : null;
        private BotNavGraph.Edge NextEdge    => m_pathIdx + 1 < m_path.Count ? m_path[m_pathIdx + 1] : null;

        // ── Steer ─────────────────────────────────────────────────────────────

        private float m_currentSpeed;
        private float m_hesitateUntil;

        private bool  m_jumped;          // took off on a jump edge, not landed yet
        private float m_jumpTime;
        private bool  m_wantDouble, m_doubled;
        private bool  m_launched;        // thrown up by a launch pad this airtime
        private BotNavGraph.Edge m_bounceFlight;
        private bool m_logJumpActive, m_logWaiting;
        private Vector3 m_logLanding, m_logHeading;
        private readonly List<Collider> m_logCrossingHazards = new();
        private float m_nextLogCheck;
        private float m_logWaitStarted;
        private Vector3 m_logPlannedHeading;
        private bool m_logJumpRun = true;
        private bool m_logWalkAround;
        private BotRotatingLogPlanner.Decision m_logDecision;

        // Called by the launch surface only after it actually applies the impulse.
        // Contact can launch us before a grounded steering frame registers the cap landing.
        public void OnBounceLaunch(Collider surface)
        {
            if (!enabled || m_graph == null || surface == null) return;
            var bounce = CurrentEdge;
            if (bounce == null) return;
            if (!bounce.IsBounce)
            {
                // The cap can catch an earlier approach jump. Its actual launch
                // supersedes those approach points, including their side hop.
                // Stop at the first bounce or wait so an unrelated pad cannot
                // bypass a later crossing or a mandatory gate.
                int index = m_pathIdx + 1;
                for (; index < m_path.Count; index++)
                {
                    var candidate = m_path[index];
                    if (candidate.From.IsWait) return;
                    if (!candidate.IsBounce) continue;
                    if (candidate.From.Wp.bounceSurface != surface) return;
                    break;
                }
                if (index == m_path.Count) return;
                bounce = m_path[index];
                m_pathIdx = index;
            }
            if (bounce.From.Wp.bounceSurface != surface) return;
            m_bounceFlight = bounce;
            m_logJumpActive = m_logWaiting = false;
            m_launched = true;
            m_jumped = m_wantDouble = false;
            m_needsEntryAction = false;
            m_takeoffLeadRolled = false;
            m_jumpTime = Time.time;
            m_currentSpeed = 1f; // commit immediately; the cap's waiting phase may have stopped us
            m_input.SetMovementImmediately(SegmentDir(bounce));
            m_input.runHeld = m_player.stats.current.canRun && m_player.stats.current.canRunOnAir;
            m_input.jumpQueued = false;
            ResetStuck();
        }
        private float m_alignStart = -1f;
        private float m_takeoffLead;     // per take-off timing error (m): + early, − late
        private bool  m_takeoffLeadRolled;

        private bool  m_waiting;
        private float m_waitStart;
        private bool m_waitingForJumpLanding;
        private BotNavGraph.Edge m_landingWaitEdge;
        private float m_landingWaitSince;
        private float m_clearSince = -1f;
        private bool  m_waitIsDesigned;
        private float m_noImplicitGateUntil;   // committed through a hazard zone: no more implicit stops
        private string m_lastBlocker;
        // (hazard, edge) pairs where the hazard covers the line at every point of its cycle —
        // waiting can never help there, so timing ignores it.
        private readonly Dictionary<(Collider, BotNavGraph.Edge, int), bool> m_alwaysBlocking = new();
        private static readonly Dictionary<Collider, bool> s_isTimed = new();

        // ── Decide ────────────────────────────────────────────────────────────

        private float               m_nextDecision;
        private NetworkedPowerUpBox m_detourBox;
        private float               m_detourUntil;
        private BotPickupPlanner.Trip m_pickupTrip;
        private bool                m_returningFromPickup;
        private bool                m_hasPickupTrip;
        private float               m_nextPickupSafetyCheck;
        private float               m_nextPickupScan;
        private bool                m_powerUpUsePending;
        private bool PickupTripActive => m_hasPickupTrip;

        // ── Stuck / death ─────────────────────────────────────────────────────

        private float   m_nextStuckCheck;
        private Vector3 m_lastStuckPos;
        private int     m_stuckLevel;
        private float   m_backUpUntil;
        private Vector3 m_backUpDirection;
        private float   m_deadUntil;
        private bool    m_wasIncapacitated;
        private readonly List<Vector3> m_deathPositions = new();

        // Pre-race embed watchdog
        private float m_expectedGroundY;
        private bool  m_embedCorrected;
        private bool  m_embedRecoveryPending;
        private float m_embedRecoveryCheckTime;
        private const float k_embedDropThreshold = 1f;

        // Stats
        private int   m_deaths, m_forcedRespawns, m_replans, m_jumps, m_waits;
        private float m_nextProgressLog;

        // ── Lifecycle ─────────────────────────────────────────────────────────

        public override void OnNetworkSpawn()
        {
            if (!IsServer) { enabled = false; return; }

            m_input     = GetComponent<AIPlayerInputManager>();
            m_player    = GetComponent<Player>();
            m_respawner = GetComponent<NetworkRespawner>();
            m_inventory = GetComponent<PlayerPowerUpInventory>();
            m_stun      = GetComponent<StunEffect>();
            m_slip      = GetComponent<SlipEffect>();

            m_skill = BotSkill.For(difficulty).Varied(perBotVariance);
            m_input.reactionTimeMin = m_skill.ReactionMin;
            m_input.reactionTimeMax = m_skill.ReactionMax;
            m_input.turnSpeed       = m_skill.TurnSpeed;
            m_input.directionJitter = m_skill.DirectionJitter;
            ReadStats();

            if (RaceManager.Instance != null)
            {
                m_checkpoints = RaceManager.Instance.Checkpoints;
                RaceManager.Instance.AddBotEntry(BotId);
                RaceManager.Instance.RegisterPlayerTransform(BotId, transform);
            }
            else Debug.LogWarning("[RaceBotBrain] RaceManager not found.");

            if (m_player != null) {
                m_player.playerEvents.OnDie.AddListener(OnDied);
                m_player.playerEvents.OnGlidingStart.AddListener(ObserveGlide);
                m_player.playerEvents.OnDashStarted.AddListener(ObserveDash);
                m_player.playerEvents.OnRollStarted.AddListener(ObserveRoll);
                m_player.playerEvents.OnJump.AddListener(ObserveJump);
            }

            // Build the level graph during the countdown rather than on GO.
            m_graph = BotNavGraph.Current;

            m_lastStuckPos    = transform.position;
            m_lastFramePos    = transform.position;
            m_expectedGroundY = transform.position.y;
            s_active.Add(this);

            Debug.Log($"[RaceBotBrain] Bot {BotId} ('{name}') spawned at {transform.position} ({difficulty}, " +
                      $"prediction={(m_skill.UsesPrediction ? "on" : "off")}).");
        }

        // PlayerStats may not be resolved yet at spawn — retried at GO.
        private void ReadStats()
        {
            var stats = m_player != null && m_player.stats != null ? m_player.stats.current : null;
            if (stats == null) return;
            m_statsRead     = true;
            m_runSpeed      = stats.canRun ? Mathf.Max(stats.runningTopSpeed, stats.topSpeed) : stats.topSpeed;
            m_airSpeed      = stats.canRun && stats.canRunOnAir ? m_runSpeed : stats.topSpeed;
            m_jumpV         = stats.maxJumpHeight;   // an initial VELOCITY in PLAYER TWO, despite the name
            m_riseG         = Mathf.Max(1f, stats.gravity);
            m_fallG         = Mathf.Max(1f, stats.fallGravity);
            m_canDoubleJump = stats.multiJumps > 1;
            m_dashDistance  = stats.dashForce * stats.dashDuration;
            m_ability = stats.canGlide ? Ability.Glide
                      : stats.canGroundDash || stats.canAirDash ? Ability.Dash
                      : stats.canRun ? Ability.Sprint
                      : stats.canRoll ? Ability.Roll
                      : m_canDoubleJump ? Ability.AirJump
                      : Ability.None;
            m_mana = GetComponent<ManaSystem>();
            Debug.Log($"[RaceBotBrain] Bot {BotId} ('{name}') stats: run {m_runSpeed:F1} m/s, jump reach " +
                      $"{JumpReach(0f, false):F1} m{(m_canDoubleJump ? $" ({JumpReach(0f, true):F1} m double)" : "")}, " +
                      $"ability {m_ability}{(m_ability == Ability.Dash ? $" ({m_dashDistance:F1} m)" : "")}.");
        }

        /// <summary>
        /// Horizontal distance this character can carry a running jump that lands
        /// <paramref name="dy"/> metres higher (negative = lower). Rise under gravity, fall under
        /// fallGravity, 10% margin for imperfect take-offs. 0 when the height is out of reach.
        /// </summary>
        private float JumpReach(float dy, bool doubleJump)
        {
            float tUp  = m_jumpV / m_riseG;
            float peak = m_jumpV * m_jumpV / (2f * m_riseG);
            if (doubleJump) { tUp *= 2f; peak *= 2f; }   // second jump at the apex ≈ a second rise
            if (dy > peak * 0.9f) return 0f;
            float tDown = Mathf.Sqrt(2f * (peak - dy) / m_fallG);
            return m_airSpeed * (tUp + tDown) * 0.9f;
        }

        private bool CanClear(BotNavGraph.Edge e, bool doubleJump) =>
            BotNavGraph.Flat(e.To.Pos - e.From.Pos).magnitude <= JumpReach(e.To.Pos.y - e.From.Pos.y, doubleJump);

        public override void OnNetworkDespawn()
        {
            s_active.Remove(this);
            if (!IsServer) return;
            RaceManager.Instance?.UnregisterPlayerTransform(m_botId);
            if (m_player != null) {
                m_player.playerEvents.OnDie.RemoveListener(OnDied);
                m_player.playerEvents.OnGlidingStart.RemoveListener(ObserveGlide);
                m_player.playerEvents.OnDashStarted.RemoveListener(ObserveDash);
                m_player.playerEvents.OnRollStarted.RemoveListener(ObserveRoll);
                m_player.playerEvents.OnJump.RemoveListener(ObserveJump);
            }
        }

        private void Update()
        {
            if (!IsServer || m_input == null || m_player == null) return;

            if (RaceManager.Instance != null && RaceManager.Instance.AllPlayersFinished.Value)
            {
                StopBot();
                enabled = false;
                return;
            }

            if (Time.time >= m_nextPosReport)
            {
                m_nextPosReport = Time.time + k_posReportInterval;
                RaceManager.Instance?.UpdatePlayerPosition(m_botId, transform.position);
            }

            // Teleported (respawn, forced respawn, assist): the plan is for somewhere else now.
            if ((transform.position - m_lastFramePos).sqrMagnitude > 64f) RequestReplan("teleported", resetProgress: true);
            m_lastFramePos = transform.position;

            // Stunned / slipping: the effect owns the character. Hands off, then re-plan.
            bool incapacitated = (m_stun != null && m_stun.IsStunned) || (m_slip != null && m_slip.IsSlipping);
            if (incapacitated)
            {
                m_wasIncapacitated = true;
                m_input.glideHeld = false;
                m_glideFlight = m_glideActivated = false;
                return;
            }
            if (m_wasIncapacitated)
            {
                m_wasIncapacitated = false;
                ResetStuck();
                RequestReplan("recovered from stun/slip");
            }

            if (RaceManager.Instance != null && !RaceManager.Instance.RaceStarted.Value)
            {
                m_currentSpeed = 0f;
                m_input.desiredMoveDirection = Vector3.zero;
                m_input.runHeld = false;
                CheckEmbedWhileWaiting();
                return;
            }

            if (m_raceStartTime <= 0f)
            {
                m_raceStartTime = Time.time;
                if (!m_statsRead) ReadStats();
                if (m_graph == null) m_graph = BotNavGraph.Current;
                ResetStuck();
                m_nextStuckCheck = Time.time + 1.5f;   // let it get going before judging "stuck"
                RequestReplan("race start");
                Debug.Log($"[RaceBotBrain] Bot {BotId} ('{name}') GO — {(m_graph != null ? $"{m_graph.Nodes.Count}-node graph" : "no graph")}, " +
                          $"{m_checkpoints?.Length ?? 0} checkpoint(s).");
            }

            // Between death and the respawn teleport: sit still.
            if (Time.time < m_deadUntil)
            {
                Drive(Vector3.zero, 0f, false);
                m_input.jumpQueued = false;
                ResetStuck();
                return;
            }

            CheckCheckpointArrival();
            if (!enabled) return; // finished

            if (SteerRecoveryJump()) { ObserveSprint(); LogProgress(); return; }
            if (SteerBackup()) return;

            if (m_graph == null) m_graph = BotNavGraph.Current;
            if (m_graph != null)
            {
                Plan();
                if (m_respawnReplanPending)
                {
                    // Plan waits for ground contact. An empty path during that
                    // fall is not the end of the course: do not steer at finish.
                    if (m_replanRequested || CurrentEdge == null)
                    {
                        m_input.StopImmediately();
                        m_input.jumpQueued = m_input.runHeld = false;
                        m_player.lateralVelocity = Vector3.zero;
                        return;
                    }
                    m_respawnReplanPending = false;
                }
                ConsiderBoxDetour();
                Steer();
                UseAbility();
                ObserveSprint();
            }
            else
            {
                if (!m_noGraphLogged)
                {
                    m_noGraphLogged = true;
                    Debug.LogWarning($"[RaceBotBrain] No BotRoute in this scene — bot {BotId} falls back to plain " +
                                     "checkpoint steering. Generate routes: Tools > RC > Bot Route > Auto Generate Routes.");
                }
                SteerToCheckpoint();
            }

            CheckStuck();
            Decide();
            LogProgress();
        }

        // ══════════════════════════════════════════════════════════════════════
        //  PLAN
        // ══════════════════════════════════════════════════════════════════════

        public void OnRespawned()
        {
            if (!IsServer || m_player == null || m_input == null) return;
            m_input.StopImmediately();
            m_input.jumpQueued = m_input.runHeld = false;
            m_currentSpeed = 0f;
            m_player.lateralVelocity = Vector3.zero;
            m_escapeJump = m_rejoinBlocked = false;
            m_escapeAttempts = 0;
            m_escapeGraceUntil = m_nextEscapeProbe = m_escapeMoveDelay = 0f;
            m_escapeAnchor = transform.position;
            m_escapeProgressDirection = Vector3.zero;
            m_escapeRejectReason = null;
            m_path.Clear();
            m_pathIdx = 0;
            m_approach = null;
            m_bounceFlight = null;
            m_waiting = m_jumped = m_launched = m_wantDouble = m_doubled = false;
            m_waitingForJumpLanding = false;
            m_landingWaitEdge = null;
            m_logJumpActive = m_logWaiting = m_takeoffLeadRolled = m_needsEntryAction = false;
            m_logDecision = BotRotatingLogPlanner.Decision.Walk;
            m_nextLogCheck = 0f;
            m_alignStart = -1f;
            m_deadUntil = m_backUpUntil = 0f;
            m_glideFlight = m_glideActivated = m_highJumpFlight = false;
            m_crowdFlight = false;
            m_crowdUntil = 0f;
            m_input.glideHeld = false;
            m_lastFramePos = transform.position;
            m_respawnReplanPending = true;
            ResetStuck();
            RequestReplan("checkpoint respawn", resetProgress: true);
        }

        private void RequestReplan(string reason, bool resetProgress = false)
        {
            ClearPickupTrip();
            if (resetProgress) m_stallSince = -1f;
            m_resetRouteProgress |= resetProgress;
            m_replanRequested = true;
            m_replanReason    = reason;
        }

        private void Plan()
        {
            // Finish the committed crossing before comparing its old walk edge
            // with the landing position. Steer consumes crossed points first.
            if (m_logJumpActive && !m_resetRouteProgress) return;
            bool grounded = m_player.isGrounded;
            var  e        = CurrentEdge;

            if (grounded && e != null && !PickupTripActive)
            {
                // A shove can move us past a wait or a rejoin target while both
                // previously suppressed the usual off-route detection.
                bool displacedWait = m_waiting && BotNavGraph.Flat(transform.position - ClosestOnEdge(e, transform.position)).sqrMagnitude > 2.25f;
                bool staleApproach = m_approach != null && Vector3.Dot(BotNavGraph.Flat(m_approach.Pos - transform.position),
                    BotNavGraph.Flat(CurrentCheckpointPos() - transform.position)) < -1f;
                if (displacedWait || staleApproach)
                {
                    m_waiting = false;
                    RequestReplan("pushed past rejoin or wait");
                }
            }

            // Off the line while on the ground (knocked aside, fell to a lower level, wandered).
            // Horizontal distance, plus height only when clearly BELOW the line (fell off) — standing
            // above it is normal at the top of a drop. Not right after a landing: jumps land wide.
            if (grounded && e != null && m_approach == null && !m_waiting && !PickupTripActive && Time.time - m_jumpTime > 1f)
            {
                Vector3 on    = ClosestOnEdge(e, transform.position);
                // Authored heights describe a single pose of the swinging deck.
                // Being carried below that pose is not falling off the route.
                var support = m_player.groundHit.collider;
                bool ridingEdge = support != null &&
                    (support == e.From.Wp.FootingSurface || support == e.To.Wp.FootingSurface ||
                     BotRouteProgress.HasMovingSupport(support, on));
                float   below = ridingEdge
                    ? 0f : on.y - transform.position.y;
                float   off   = BotNavGraph.Flat(transform.position - on).magnitude + (below > 2.5f ? below : 0f);
                float allowed = Mathf.Max(offRouteDistance, e.To.Wp.laneWidth * 0.5f + 2.5f);
                if (off > allowed)
                {
                    if (m_offRouteSince < 0f) m_offRouteSince = Time.time;
                    else if (Time.time - m_offRouteSince > 0.6f) RequestReplan($"off route by {off:F1} m");
                }
                else m_offRouteSince = -1f;
            }

            // Routine re-plan, only at calm moments: never mid-air, mid-jump, mid-wait or on narrow ground.
            if (!m_replanRequested && Time.time >= m_nextRoutineReplan && grounded && !m_jumped && !m_waiting
                && e != null && e.Move == BotNavGraph.Move.Walk && m_approach == null && !PickupTripActive
                && !BotWorld.IsRideablePlatform(m_player.groundHit.collider))
            {
                m_nextRoutineReplan = Time.time + replanInterval;
                Replan(e.To, routine: true);
                return;
            }

            // Walking back onto the line is taking far too long (blocked, or the node is up a ledge).
            if (m_approach != null && Time.time > m_approachDeadline)
            {
                m_rejoinClosest = true;
                RequestReplan("rejoin failed");
            }

            if (!m_replanRequested || !grounded) return;   // wait to land before re-planning
            m_replanRequested = false;

            bool closest = m_rejoinClosest;
            m_rejoinClosest = false;
            bool preserveProgress = !m_resetRouteProgress && !m_allowBackwardRejoin && e != null;
            BotNavGraph.Node stopAt = null;
            // Rejoin the nearby route before considering a checkpoint shortcut.
            // A long chord can skip the timed approach to a ring or bounce pad.
            var start = preserveProgress ? FindForwardRejoin(transform.position, out stopAt) : null;
            if (start == null && preserveProgress && stopAt == null)
                start = m_graph.FindCheckpointResumeNode(transform.position, CurrentCheckpointPos(), e);
            if (start == null) start = m_graph.FindResumeNode(transform.position, closest, preserveProgress ? e : null, stopAt);
            if (start == null) return;
            m_resetRouteProgress = m_allowBackwardRejoin = false;
            float dist = BotNavGraph.WeightedDist(transform.position, start.Pos);
            m_approach = dist > start.Wp.radius ? start : null;
            m_approachDeadline = Time.time + dist / Mathf.Max(2f, m_runSpeed * 0.6f) + 3f;
            Replan(start, routine: false);
        }

        private BotNavGraph.Node FindForwardRejoin(Vector3 pos, out BotNavGraph.Node stopAt)
        {
            stopAt = null;
            float ahead = 0f;
            for (int i = m_pathIdx; i < m_path.Count && ahead < 15f; i++)
            {
                var edge = m_path[i];
                var node = edge.To;
                if (BotRouteProgress.CanResumeAt(node, pos, CurrentEdge) &&
                    (BotNavGraph.WeightedDist(pos, node.Pos) <= node.Wp.radius || BotNavGraph.WalkableBetween(pos, node.Pos)))
                    return node;
                // Never search beyond an uncompleted jump, bridge or designed action.
                if (edge.Move != BotNavGraph.Move.Walk || node.Wp.action != BotWaypoint.Action.Walk)
                { stopAt = node; break; }
                ahead += edge.Length;
            }
            return null;
        }

        // Re-plan from node `from`. A routine re-plan keeps the edge being walked and only
        // changes what comes after it; a full one starts over from `from`.
        private void Replan(BotNavGraph.Node from, bool routine)
        {
            var path = new List<BotNavGraph.Edge>();
            if (!m_graph.FindPath(from, ExtraCost, path))
            {
                if (!routine) Debug.LogWarning($"[RaceBotBrain] Bot {BotId} ('{name}') no path to the finish from " +
                                               $"L{from.Lane}#{from.LaneIdx} ({m_replanReason}).");
                return;
            }

            if (routine)
            {
                var cur = CurrentEdge;
                if (cur == null) return;
                bool changed = path.Count == 0 || NextEdge != path[0];
                m_path.RemoveRange(m_pathIdx + 1, m_path.Count - m_pathIdx - 1);
                m_path.AddRange(path);
                if (changed && path.Count > 0 && path[0].CrossLane)
                    Debug.Log($"[RaceBotBrain] Bot {BotId} ('{name}') switching lane L{cur.To.Lane}→L{path[0].To.Lane} at {transform.position:F1}.");
                return;
            }

            m_path.Clear();
            m_path.AddRange(path);
            m_pathIdx = 0;
            m_waiting = false;
            m_jumped  = false;
            m_alignStart = -1f;
            m_takeoffLeadRolled = false;
            m_needsEntryAction = true;
            m_bounceFlight = null;
            m_logJumpActive = m_logWaiting = false;
            m_nextLogCheck = 0f;
            m_offRouteSince = -1f;
            m_nextRoutineReplan = Time.time + replanInterval;
            m_replans++;
            Debug.Log($"[RaceBotBrain] Bot {BotId} ('{name}') PLAN ({m_replanReason}) from L{from.Lane}#{from.LaneIdx}: " +
                      $"{path.Count} edges, {from.CostToGoal:F0}s to finish{(m_approach != null ? ", walking back onto the line" : "")}.");
        }

        // Per-bot cost on top of the graph's base cost: spots this bot died on, and other bots
        // already on that edge (spread out instead of queueing).
        private float ExtraCost(BotNavGraph.Edge e)
        {
            float c = m_edgeDeathCost.TryGetValue(e, out var d) ? d : 0f;
            if (m_graph != null && m_graph.LaneCount > 1 &&
                e.To.Lane != (int)(BotId % (ulong)m_graph.LaneCount))
                c += e.Length * k_routeAffinityPerMetre;
            // A gap this character can't clear: only if there is truly no other way.
            if (e.IsJump && !JumpFeasible(e)) c += 200f;
            else if (e.IsJump)
            {
                // Favor a straight, comfortably reachable take-off over lane
                // affinity. Narrow diagonal approaches were repeatedly fatal.
                var incoming = e.From.In.Find(edge => !edge.CrossLane && !edge.IsJump);
                if (incoming != null)
                    c += Vector3.Angle(SegmentDir(incoming), SegmentDir(e)) / 30f;
                float reach = JumpReach(e.To.Pos.y - e.From.Pos.y, e.Move == BotNavGraph.Move.DoubleJump);
                if (reach > .01f) c += 8f * Mathf.Max(0f, e.Length / reach - .65f);
            }
            if (e.IsBounce && !BounceFeasible(e)) c += 200f;
            foreach (var other in s_active)
                if (other != this && other.CurrentEdge == e) c += 0.3f;
            if (!m_skill.UsesPrediction && e.Hazards.Length > 0) c += 0.3f;
            return c;
        }

        // ══════════════════════════════════════════════════════════════════════
        //  STEER
        // ══════════════════════════════════════════════════════════════════════

        private void Steer()
        {
            m_rejoinBlocked = false;
            Vector3 pos      = transform.position;
            bool    grounded = m_player.isGrounded;

            if (SteerCrowdFlight(grounded)) return;

            if (m_glideFlight)
            {
                if (!grounded || Time.time - m_glideLaunchTime < .2f)
                {
                    // Tiny walking waypoints must not brake a deliberate jump/glide
                    // in mid-air. Follow the clear corridor checked at take-off.
                    Drive(m_glideHeading, 1f, true);
                    return;
                }
                m_glideFlight = m_glideActivated = false;
                m_input.glideHeld = false;
                RequestReplan("landed after glide");
                Plan();
            }

            if (grounded && m_jumped && Time.time - m_jumpTime > 0.2f) m_jumped = false;
            if (grounded) m_launched = false;
            else if (m_player.verticalVelocity.y > 22f) m_launched = true;

            if (m_logJumpActive)
            {
                if (!grounded || m_player.verticalVelocity.y > 1f || Time.time - m_jumpTime < .2f)
                {
                    Drive(m_logHeading, 1f, m_logJumpRun);
                    m_input.SetMovementImmediately(m_logHeading);
                    return;
                }
                m_logJumpActive = false;
                m_jumped = false;
                AdvanceAfterRotatingJump(pos);
            }

            // Second jump near the top of the arc.
            if (m_jumped && m_wantDouble && !m_doubled && !grounded
                && Time.time - m_jumpTime > 0.25f && m_player.verticalVelocity.y < 1f)
            {
                m_input.jumpQueued = true;
                m_doubled = true;
            }

            if (SteerHighJump(grounded)) return;

            // Walking back onto the graph after a re-plan.
            if (m_approach != null)
            {
                Vector3 to = BotNavGraph.Flat(m_approach.Pos - pos);
                bool passedApproach = CurrentEdge != null && !CurrentEdge.IsJump &&
                    m_approach.Wp.action == BotWaypoint.Action.Walk &&
                    BotRouteProgress.HasPassedPoint(pos, m_approach.Pos, SegmentDir(CurrentEdge),
                        Mathf.Max(1f, m_approach.Wp.radius), Mathf.Max(3f, m_runSpeed * 0.5f)) &&
                    BotNavGraph.WalkableBetween(pos, CurrentEdge.To.Pos);
                if (passedApproach || to.magnitude <= m_approach.Wp.radius || BotNavGraph.WeightedDist(pos, m_approach.Pos) <= m_approach.Wp.radius)
                    m_approach = null;
                else
                {
                    if (grounded && CurrentEdge != null && TrySteerRotatingLog(CurrentEdge, pos)) return;
                    // Follow slopes a short step at a time. A capsule swept straight
                    // to a distant downhill marker cuts through the intervening ground.
                    Vector3 rejoinStep = pos + to.normalized * Mathf.Min(.75f, to.magnitude);
                    if (grounded && !BotPickupPlanner.CanWalk(pos, rejoinStep))
                    {
                        // A rejoin marker above a rock is not a walking target.
                        // Stop before pushing into the seam and try a real jump.
                        if (TryRecoveryJump() && m_escapeJump) return;
                        m_rejoinBlocked = true;
                        m_currentSpeed = 0f;
                        m_input.StopImmediately();
                        m_input.runHeld = false;
                        return;
                    }
                    Drive(to.normalized, grounded ? 0.85f : 1f, true);
                    return;
                }
            }

            var e = CurrentEdge;
            if (e == null)
            {
                // Past the end of the graph: straight for the finish line.
                Vector3 toCp = BotNavGraph.Flat(CurrentCheckpointPos() - pos);
                Drive(toCp.sqrMagnitude > 0.01f ? toCp.normalized : transform.forward, 1f, true);
                return;
            }

            if (!grounded || (e == m_bounceFlight && m_player.verticalVelocity.y > 1f))
            { SteerInAir(e, pos); return; }

            // A full replan may start directly at a wait or take-off. Execute its action
            // once, just as if the bot had arrived through the preceding edge.
            if (m_needsEntryAction)
            {
                if (e.From.IsWait && !GateClear(e.From, e)) { Drive(Vector3.zero, 0f, false); return; }
                if (e.IsJump && !TakeOff(e, pos))
                {
                    Drive(Vector3.zero, 0f, false);
                    m_input.StopImmediately();
                    return;
                }
                m_needsEntryAction = false;
            }

            // Freeze waypoint arrivals during a pickup trip: never skip a take-off or gate
            // just because the bot passed it sideways while collecting something.
            if (SteerPickupTrip(pos)) return;
            if (TrySteerRotatingLog(e, pos)) return;

            // ── Arrivals (a few per frame for tightly packed points) ─────────
            // Catch up after a dash/slow frame before steering; special actions still gate each step.
            for (int guard = 0; guard < 16 && (e = CurrentEdge) != null; guard++)
            {
                var     t      = e.To;
                Vector3 segDir = SegmentDir(e);
                Vector3 toT    = BotNavGraph.Flat(t.Pos - pos);
                float   dy     = t.Pos.y - pos.y;
                bool heightMatches = Mathf.Abs(dy) < 3f ||
                    (t.Wp.FootingSurface != null && t.Wp.FootingSurface == m_player.groundHit.collider) ||
                    BotRouteProgress.HasMovingSupport(m_player.groundHit.collider, t.Pos);
                bool    within = toT.magnitude <= t.Wp.radius && heightMatches;
                if (t.IsWait && t.Wp.waitFor == BotWaypoint.WaitFor.Footing)
                    within = toT.magnitude <= Mathf.Min(.12f, t.Wp.radius) && heightMatches;
                bool    passed = Vector3.Dot(-toT, segDir) > 0f && toT.magnitude < t.Wp.radius * 3f && heightMatches;

                var next = NextEdge;
                passed |= BotRouteProgress.PassedOrdinaryWaypoint(e, next, pos, Mathf.Max(3f, m_runSpeed * 0.5f));
                passed |= BotRouteProgress.PassedCarefulWaypoint(e, next, pos);
                passed |= BotRouteProgress.PassedJumpLanding(e, next, pos, m_player.groundHit.collider,
                    Mathf.Max(3f, m_runSpeed * 0.6f));
                if (t.IsWait && t.Wp.waitFor == BotWaypoint.WaitFor.Footing)
                {
                    float along = Vector3.Dot(-toT, segDir);
                    float side = (toT + segDir * along).magnitude;
                    passed = heightMatches && along >= 0f && toT.magnitude < t.Wp.radius * 3f && side <= .15f;
                }
                bool takeoffNext = next != null && next.IsJump;
                bool arrived = within || passed;

                // Take-off: fire with this bot's timing error instead of exactly on the mark —
                // a positive lead jumps early, a negative one runs past the mark first.
                if (takeoffNext)
                {
                    if (!m_takeoffLeadRolled) RollTakeoffLead();
                    float along = Vector3.Dot(toT, segDir);               // metres before the mark
                    float side  = (toT - segDir * along).magnitude;
                    arrived = heightMatches && along <= m_takeoffLead && side < t.Wp.radius * 1.5f;
                    // A footing window is approved at this exact take-off, not at
                    // an earlier authored height or a randomly delayed lead point.
                    if (e.From.IsWait && e.From.Wp.waitFor == BotWaypoint.WaitFor.Footing &&
                        BotNavGraph.Flat(e.To.Pos - e.From.Pos).sqrMagnitude < .09f)
                    {
                        arrived = heightMatches && along <= t.Wp.radius && side < t.Wp.radius * 1.5f;
                        if (arrived && !GateClear(e.From, next)) { Drive(Vector3.zero, 0f, false); return; }
                    }
                }
                if (t.Wp.action == BotWaypoint.Action.Bounce)
                    arrived &= m_player.groundHit.collider == t.Wp.bounceSurface;
                if (!arrived) break;

                // Arrived at t. Gate the edge that leaves it.
                if (next != null && !GateClear(t, next)) { Drive(Vector3.zero, 0f, false); return; }

                if (takeoffNext && !TakeOff(next, pos))
                {
                    // A zero target still leaves the old smoothed stick active.
                    // Stop that input while aligning at a ledge; otherwise a
                    // diagonal checkpoint rejoin walks off before TakeOff fires.
                    Drive(Vector3.zero, 0f, false);
                    m_input.StopImmediately();
                    return;
                }

                m_pathIdx++;
                m_takeoffLeadRolled = false;
            }

            e = CurrentEdge;
            if (e == null) return;
            FollowEdge(e, pos);
        }

        private void FollowEdge(BotNavGraph.Edge e, Vector3 pos)
        {
            if (e.To.Wp.action == BotWaypoint.Action.Bounce)
            {
                // Arrive on the cap instead of carrying running momentum over it.
                // Reducing forward input alone does not brake Entity.Accelerate().
                Vector3 desired = Vector3.ClampMagnitude(BotNavGraph.Flat(e.To.Pos - pos) * 3f,
                    m_player.stats.current.topSpeed * .6f);
                Vector3 correction = desired - m_player.lateralVelocity;
                m_currentSpeed = correction.magnitude > .2f ? 1f : 0f;
                m_input.SetMovementImmediately(m_currentSpeed > 0f ? correction.normalized : Vector3.zero);
                m_input.runHeld = false;
                return;
            }
            if (e.IsBounce)
            {
                if (m_bounceFlight == e && pos.y < e.From.Pos.y - 1f)
                {
                    // A slightly short landing on the far island may need a few running steps.
                    Vector3 toLanding = BotNavGraph.Flat(e.To.Pos - pos);
                    Drive(toLanding.sqrMagnitude > 0.01f ? toLanding.normalized : Vector3.zero, 1f, true);
                    return;
                }
                // Hold the cap until the pad reports its launch. Never substitute a normal jump.
                m_input.jumpQueued = false;
                Vector3 toCap = BotNavGraph.Flat(e.From.Pos - pos);
                Drive(toCap.magnitude > 0.15f ? toCap.normalized : Vector3.zero,
                    toCap.magnitude > 0.15f ? 0.35f : 0f, false);
                return;
            }
            m_waiting = false;   // moving on (or shoved off the wait point) — no longer holding
            var     t      = e.To;
            Vector3 segDir = SegmentDir(e);
            bool    careful = e.Move == BotNavGraph.Move.Careful;
            bool    jumpAhead = NextEdge != null && NextEdge.IsJump;
            bool    ontoBounce = jumpAhead && NextEdge.To.Wp.action == BotWaypoint.Action.Bounce;

            // Lane spread — not where precision matters.
            float lane = (careful || e.IsJump || jumpAhead || t.Wp.action == BotWaypoint.Action.Careful)
                ? 0f : t.Wp.laneWidth * m_skill.LaneUse;
            float laneFrac = Mathf.PerlinNoise((BotId % 97) * 0.731f, Time.time * 0.12f) - 0.5f;
            Vector3 tp = t.Pos + Vector3.Cross(Vector3.up, segDir) * (laneFrac * lane);
            if (lane > 0f && !BotPickupPlanner.CanWalk(t.Pos, tp)) tp = t.Pos;
            Vector3 toT = BotNavGraph.Flat(tp - pos);
            float   hd  = toT.magnitude;

            Vector3 dir;
            if (careful)
            {
                // Hold the segment line itself (pure pursuit), so a bot that stepped on
                // off-centre is pulled back to the middle of the plank.
                Vector3 a = BotNavGraph.Flat(e.From.Pos), b = BotNavGraph.Flat(t.Pos), p = BotNavGraph.Flat(pos);
                Vector3 ab = b - a;
                float len = ab.magnitude;
                float along = len > 0.01f ? Vector3.Dot(p - a, ab / len) : len;
                Vector3 carrot = a + ab / Mathf.Max(len, 0.01f) * Mathf.Min(along + 1.5f, len);
                Vector3 toC = carrot - p;
                dir = toC.sqrMagnitude > 0.01f ? toC.normalized : segDir;
            }
            else
            {
                dir = hd > 0.1f ? toT / hd : segDir;

                // Swing onto the jump heading before the take-off.
                if (jumpAhead && !ontoBounce && hd < 2.5f)
                {
                    Vector3 jd = SegmentDir(NextEdge);
                    dir = m_alignStart >= 0f ? jd : Vector3.Slerp(dir, jd, 1f - hd / 2.5f).normalized;
                }
                // Round corners on plain running ground.
                else if (!jumpAhead && !t.IsWait && e.Move == BotNavGraph.Move.Walk && NextEdge != null && hd < 2.5f)
                {
                    Vector3 nd = SegmentDir(NextEdge);
                    Vector3 rounded = Vector3.Slerp(dir, nd, 0.5f * (1f - hd / 2.5f)).normalized;
                    if (BotPickupPlanner.CanWalk(pos, pos + rounded * .8f)) dir = rounded;
                }

            }

            // ── Speed ────────────────────────────────────────────────────────
            float speed; bool run;
            if (careful)                                                   { speed = 0.6f; run = false; }
            else if (jumpAhead)                                            { speed = m_alignStart >= 0f ? 0.5f : 1f; run = m_alignStart < 0f; }
            else if (t.Wp.action == BotWaypoint.Action.Careful && hd < 3f) { speed = 0.7f; run = false; }
            else if (IsGatedNode(t) && hd < 3f)                            { speed = Mathf.Lerp(0.3f, 0.8f, hd / 3f); run = false; }
            else
            {
                float turn = Vector3.Angle(transform.forward, dir);
                speed = turn >= m_skill.CornerBrakeAngle ? 0.6f : 1f;
                run   = speed >= 1f;

                if (m_skill.HesitateChance > 0f)
                {
                    if (Time.time < m_hesitateUntil) { speed = Mathf.Min(speed, 0.55f); run = false; }
                    else if (Random.value < m_skill.HesitateChance * Time.deltaTime)
                        m_hesitateUntil = Time.time + m_skill.HesitateDuration * Random.Range(0.7f, 1.3f);
                }
            }

            if (careful) m_input.jumpQueued = false;
            SteerAroundRacers(e, pos, ref dir, ref speed, ref run);
            Drive(dir, speed, run);
            if (careful) m_input.SetMovementImmediately(dir * m_currentSpeed);
        }

        private bool TrySteerRotatingLog(BotNavGraph.Edge edge, Vector3 pos)
        {
            if (edge.Move != BotNavGraph.Move.Walk && edge.Move != BotNavGraph.Move.Careful) return false;
            bool hasLog = false;
            if (edge.Hazards != null)
                foreach (var h in edge.Hazards) if (BotRotatingLogPlanner.Handles(h)) { hasLog = true; break; }
            if (!hasLog)
            {
                m_logDecision = BotRotatingLogPlanner.Decision.Walk;
                if (m_logWaiting) { m_logWaiting = false; m_waiting = false; }
                return false;
            }
            // A jump lasts across several short walk edges. Aim down that route,
            // not along the tiny diagonal into the next corner waypoint.
            Vector3 aim = edge.To.Pos;
            float lookAhead = Mathf.Max(3f, m_airSpeed * .85f);
            Vector3 previous = pos;
            for (int i = m_pathIdx; i < m_path.Count; i++)
            {
                var leg = m_path[i];
                if (leg.IsJump || leg.IsBounce || leg.From.IsWait) break;
                Vector3 delta = BotNavGraph.Flat(leg.To.Pos - previous);
                if (delta.magnitude >= lookAhead)
                {
                    aim = previous + delta.normalized * lookAhead;
                    break;
                }
                lookAhead -= delta.magnitude;
                aim = previous = leg.To.Pos;
                if (leg.To.IsWait) break;
            }
            Vector3 heading = BotNavGraph.Flat(aim - pos);
            if (heading.sqrMagnitude < .04f || Vector3.Dot(heading, SegmentDir(edge)) < 0f) heading = SegmentDir(edge);
            heading.Normalize();
            if (Time.time >= m_nextLogCheck)
            {
                // The body can reach hazards on later short edges during one jump.
                var crossingHazards = m_logCrossingHazards;
                crossingHazards.Clear();
                float crossingDistance = 0f;
                for (int i = m_pathIdx; i < m_path.Count && crossingDistance < lookAhead + m_airSpeed + 2f; i++)
                {
                    foreach (var hazard in m_path[i].Hazards)
                        if (hazard != null && !crossingHazards.Contains(hazard)) crossingHazards.Add(hazard);
                    crossingDistance += m_path[i].Length;
                    if (m_path[i].IsJump || m_path[i].IsBounce) break;
                }
                m_nextLogCheck = Time.time + .08f;
                m_logWalkAround = false;
                m_logDecision = BotRotatingLogPlanner.Evaluate(pos, heading, m_airSpeed, m_jumpV,
                    m_riseG, m_fallG, crossingHazards, out m_logLanding,
                    Vector3.Dot(m_player.lateralVelocity, heading),
                    m_player.stats != null && m_player.stats.current != null ? m_player.stats.current.airAcceleration : 32f);
                m_logPlannedHeading = heading;
                m_logJumpRun = true;
                // A cross-lane merge can point straight into the ring's hub. Check
                // nearby headings with the same complete flight/landing validation.
                if (m_logDecision == BotRotatingLogPlanner.Decision.Wait)
                    foreach (float turn in new[] { -30f, 30f, -45f, 45f, -60f, 60f })
                    {
                        Vector3 alternative = Quaternion.Euler(0f, turn, 0f) * heading;
                        var decision = BotRotatingLogPlanner.Evaluate(pos, alternative, m_airSpeed, m_jumpV,
                            m_riseG, m_fallG, crossingHazards, out var landing,
                            Vector3.Dot(m_player.lateralVelocity, alternative),
                            m_player.stats != null && m_player.stats.current != null ? m_player.stats.current.airAcceleration : 32f);
                        if (decision != BotRotatingLogPlanner.Decision.Jump ||
                            !RotatingJumpLandingOnRoute(landing, pos, heading)) continue;
                        m_logDecision = decision;
                        m_logLanding = landing;
                        m_logPlannedHeading = alternative;
                        break;
                    }
                // Sprint speed is not always the best jump on an uphill approach.
                // Try the character's real walking air speed, and use that input
                // throughout the flight so prediction and movement agree.
                var stats = m_player.stats != null ? m_player.stats.current : null;
                if (m_logDecision == BotRotatingLogPlanner.Decision.Wait && stats != null &&
                    stats.topSpeed < m_airSpeed && m_player.lateralVelocity.magnitude <= stats.topSpeed)
                {
                    var decision = BotRotatingLogPlanner.Evaluate(pos, heading, stats.topSpeed, m_jumpV,
                        m_riseG, m_fallG, crossingHazards, out var landing,
                        Vector3.Dot(m_player.lateralVelocity, heading), stats.airAcceleration);
                    if (decision == BotRotatingLogPlanner.Decision.Jump)
                    {
                        m_logDecision = decision;
                        m_logLanding = landing;
                        m_logPlannedHeading = heading;
                        m_logJumpRun = false;
                    }
                }
                // The fixed hub/arch can block every jump from this point.
                // A short supported forward sidestep can reach a usable takeoff
                // instead of waiting for a rotation that cannot clear the hub.
                if (m_logDecision == BotRotatingLogPlanner.Decision.Wait)
                    foreach (float turn in new[] { -30f, 30f, -45f, 45f, -60f, 60f, -75f, 75f })
                    {
                        Vector3 alternative = Quaternion.Euler(0f, turn, 0f) * heading;
                        Vector3 step = pos + alternative * 1.5f;
                        if (!RotatingJumpLandingOnRoute(step, pos, heading) || !BotPickupPlanner.CanWalk(pos, step)) continue;
                        var decision = BotRotatingLogPlanner.Evaluate(pos, alternative, m_airSpeed, m_jumpV,
                            m_riseG, m_fallG, crossingHazards, out _,
                            Vector3.Dot(m_player.lateralVelocity, alternative), stats != null ? stats.airAcceleration : 32f);
                        if (decision != BotRotatingLogPlanner.Decision.Walk) continue;
                        m_logDecision = decision;
                        m_logPlannedHeading = alternative;
                        m_logWalkAround = true;
                        break;
                    }
            }
            heading = m_logPlannedHeading;
            if (m_logDecision == BotRotatingLogPlanner.Decision.Walk)
            {
                if (m_logWaiting) { m_logWaiting = false; m_waiting = false; }
                if (m_logWalkAround)
                {
                    Drive(heading, 1f, true);
                    m_input.SetMovementImmediately(heading);
                    return true;
                }
                return false;
            }
            if (m_logDecision == BotRotatingLogPlanner.Decision.Jump &&
                (m_player.lateralVelocity.sqrMagnitude < 1f || Vector3.Angle(m_player.lateralVelocity, heading) < 20f))
            {
                m_logWaiting = m_waiting = false;
                m_logJumpActive = true;
                m_logHeading = heading;
                m_jumped = true; m_jumpTime = Time.time;
                m_wantDouble = m_doubled = false;
                m_input.jumpQueued = true; m_jumps++;
                m_currentSpeed = 1f;
                Drive(heading, 1f, m_logJumpRun);
                m_input.SetMovementImmediately(heading);
                Debug.Log($"[RaceBotBrain] Bot {BotId} ('{name}') CONDITIONAL JUMP toward {m_logLanding:F1} (predicted rotation and landing height).");
                return true;
            }
            if (!m_logWaiting) m_logWaitStarted = Time.time;
            m_logWaiting = m_waiting = true;
            if (Time.time - m_logWaitStarted >= 6f)
            {
                m_edgeDeathCost[edge] = (m_edgeDeathCost.TryGetValue(edge, out var cost) ? cost : 0f) + 4f;
                m_rejoinClosest = true;
                RequestReplan("rotating hazard has no usable window");
            }
            m_input.StopImmediately();
            Drive(Vector3.zero, 0f, false);
            return true;
        }

        private void AdvanceAfterRotatingJump(Vector3 pos)
        {
            m_approach = null;
            int previous = m_pathIdx;
            while (CurrentEdge != null)
            {
                var edge = CurrentEdge;
                var node = edge.To;
                // A crossing does not complete an unrelated authored jump,
                // bounce or moving-footing transfer.
                if (edge.IsJump || edge.IsBounce ||
                    node.Wp.action == BotWaypoint.Action.Bounce ||
                    (node.IsWait && node.Wp.waitFor == BotWaypoint.WaitFor.Footing)) break;
                Vector3 delta = BotNavGraph.Flat(pos - node.Pos);
                float along = Vector3.Dot(delta, m_logHeading);
                float side = (delta - m_logHeading * along).magnitude;
                if (along < -.15f || side > Mathf.Max(1.5f, node.Wp.laneWidth * .5f + node.Wp.radius) ||
                    Mathf.Abs(pos.y - node.Pos.y) > 3f) break;
                m_pathIdx++;
            }
            m_needsEntryAction = true;
            m_takeoffLeadRolled = false;
            m_offRouteSince = -1f;
            m_nextRoutineReplan = Time.time + replanInterval;
            if (m_pathIdx != previous)
                Debug.Log($"[RaceBotBrain] Bot {BotId} ('{name}') LANDED rotating jump: advanced {m_pathIdx - previous} crossed route edges at {pos:F1}.");
        }

        private bool RotatingJumpLandingOnRoute(Vector3 landing, Vector3 pos, Vector3 heading)
        {
            if (Vector3.Dot(BotNavGraph.Flat(landing - pos), heading) <= 0f) return false;
            float distance = 0f;
            for (int i = m_pathIdx; i < m_path.Count && distance < m_airSpeed * 2f + 2f; i++)
            {
                var leg = m_path[i];
                if (leg.IsJump || leg.IsBounce ||
                    (leg.From.IsWait && leg.From.Wp.waitFor == BotWaypoint.WaitFor.Footing)) break;
                var nearest = ClosestOnEdge(leg, landing);
                if (BotNavGraph.Flat(landing - nearest).magnitude <= 1.5f &&
                    Mathf.Abs(landing.y - nearest.y) <= 3f) return true;
                distance += leg.Length;
            }
            return false;
        }

        // Airborne: never advance waypoints mid-air (flying over the landing point used to count
        // as passing it and the bot turned in the air). Steer at the landing point; once over or
        // past it, hold the edge heading and ease off so it drops onto the spot.
        private void SteerInAir(BotNavGraph.Edge e, Vector3 pos)
        {
            if (e.To.Wp.action == BotWaypoint.Action.Bounce ||
                (e.IsJump && m_jumped && !m_launched && (!m_wantDouble || m_doubled) &&
                BotNavGraph.Flat(e.To.Pos - e.From.Pos).magnitude <= 4.5f))
            {
                SteerJumpLanding(e, pos);
                return;
            }
            Vector3 seg, toL; float dist; bool over;
            for (int guard = 0; ; guard++)
            {
                e    = CurrentEdge;
                seg  = SegmentDir(e);
                toL  = BotNavGraph.Flat(e.To.Pos - pos);
                dist = toL.magnitude;
                // Bounce landings can sit just inside an island's edge. Braking .8 m
                // before that point leaves the racer over the water instead of the bank.
                over = dist < (e.IsBounce ? 0.15f : 0.8f) || Vector3.Dot(toL, seg) < 0f;

                // Launched high over it by a pad: that point is behind in all but height. Move on.
                if (e.IsBounce || !m_launched || !over || pos.y - e.To.Pos.y < 2.5f || NextEdge == null || guard >= 6) break;
                m_pathIdx++;
            }

            Vector3 airDir = over ? seg : toL / Mathf.Max(dist, 0.01f);
            if (Vector3.Angle(seg, airDir) > 60f)
                airDir = Vector3.RotateTowards(seg, airDir, 60f * Mathf.Deg2Rad, 0f);
            Drive(airDir, over ? 0.25f : 1f, !over);
        }

        private void SteerJumpLanding(BotNavGraph.Edge edge, Vector3 pos)
        {
            // Route markers sit .3m above the floor; the character root is at
            // half-height. Estimate time until its feet reach that surface.
            Vector3 landing = edge.To.Pos;
            Collider cap = edge.To.Wp.bounceSurface;
            if (edge.IsJump && NextEdge != null && NextEdge.From == edge.To &&
                NextEdge.To.Wp.action == BotWaypoint.Action.Bounce)
            {
                // The authored landing is on the rounded rim. Aim for the cap's
                // launch area; shorter jumps can still land on the near cap and
                // walk the remaining distance instead of braking outside it.
                landing = NextEdge.To.Pos;
                cap = NextEdge.To.Wp.bounceSurface;
            }
            float targetY = landing.y - .3f + m_player.height * .5f;
            if (cap != null && cap.Raycast(new Ray(landing + Vector3.up * 5f, Vector3.down), out var top, 10f))
                targetY = top.point.y + m_player.height * .5f;
            float vertical = m_player.verticalVelocity.y;
            float ascent = vertical > 0f ? vertical / m_riseG : 0f;
            float peakY = pos.y + (vertical > 0f ? vertical * vertical / (2f * m_riseG) : 0f);
            float remaining = vertical > 0f
                ? ascent + Mathf.Sqrt(2f * Mathf.Max(0f, peakY - targetY) / m_fallG)
                : (vertical + Mathf.Sqrt(Mathf.Max(0f, vertical * vertical + 2f * m_fallG * (pos.y - targetY)))) / m_fallG;
            remaining = Mathf.Max(.12f, remaining);
            // A swinging deck can be metres below its authored waypoint. Solve
            // against its future surface instead of braking for that old height.
            var footing = edge.To.Wp.FootingSurface;
            if (footing != null)
                for (int i = 0; i < 3; i++)
                {
                    if (!BotMotionPredictor.TrySurface(footing, landing, remaining, out var floor)) break;
                    targetY = floor.point.y + m_player.height * .5f;
                    remaining = vertical > 0f
                        ? ascent + Mathf.Sqrt(2f * Mathf.Max(0f, peakY - targetY) / m_fallG)
                        : (vertical + Mathf.Sqrt(Mathf.Max(0f, vertical * vertical + 2f * m_fallG * (pos.y - targetY)))) / m_fallG;
                    remaining = Mathf.Max(.12f, remaining);
                }
            Vector3 offset = BotNavGraph.Flat(landing - pos);
            float availableSpeed = m_player.stats.current.canRun && m_player.stats.current.canRunOnAir
                ? m_airSpeed : m_player.stats.current.topSpeed;
            Vector3 wanted = Vector3.ClampMagnitude(offset / remaining, availableSpeed);
            if (cap != null && wanted.magnitude >= availableSpeed * .95f)
            {
                // Keep the full approach speed while the cap is barely in reach.
                // Chasing tiny velocity errors here alternates acceleration and
                // turning drag, losing the range needed by the shorter jumper.
                m_currentSpeed = 1f;
                m_input.SetMovementImmediately(offset.normalized);
                m_input.runHeld = m_player.stats.current.canRun && m_player.stats.current.canRunOnAir;
                return;
            }
            Vector3 correction = wanted - m_player.lateralVelocity;
            // Accelerate() never decelerates an existing forward velocity just
            // because input magnitude gets smaller. Opposite stick input does.
            Vector3 input = correction.magnitude > .2f ? correction.normalized : Vector3.zero;
            m_currentSpeed = input.sqrMagnitude > 0f ? 1f : 0f;
            m_input.SetMovementImmediately(input);
            m_input.runHeld = m_player.stats.current.canRun && m_player.stats.current.canRunOnAir &&
                wanted.magnitude > m_player.stats.current.topSpeed;
        }

        private bool JumpFeasible(BotNavGraph.Edge e) =>
            e.Move == BotNavGraph.Move.Jump && CanClear(e, false)
            || m_canDoubleJump && CanClear(e, true);

        private bool BounceFeasible(BotNavGraph.Edge e)
        {
            float force = BotWorld.BounceForce(e.From.Wp.bounceSurface);
            if (force <= 0f) return false;
            float peak = force * force / (2f * m_riseG);
            float dy = e.To.Pos.y - e.From.Pos.y;
            if (dy > peak * 0.9f) return false;
            float flight = force / m_riseG + Mathf.Sqrt(2f * (peak - dy) / m_fallG);
            return BotNavGraph.Flat(e.To.Pos - e.From.Pos).magnitude <= m_airSpeed * flight * 0.9f;
        }

        private void RollTakeoffLead()
        {
            m_takeoffLeadRolled = true;
            // Keep variation on the supported side of the take-off. A deliberate
            // late miss can run off a ledge before the jump input is accepted.
            m_takeoffLead = .05f + Random.value * Mathf.Min(.1f, m_skill.JumpTimingError);
        }

        // Fires the jump once the bot faces along it (up to 0.5 s to line up). False while lining up.
        private bool TakeOff(BotNavGraph.Edge jump, Vector3 pos)
        {
            m_waitingForJumpLanding = false;
            if (!JumpLandingReady(jump, pos))
            {
                m_waitingForJumpLanding = true;
                m_waiting = true;
                if (m_landingWaitEdge != jump) { m_landingWaitEdge = jump; m_landingWaitSince = Time.time; m_waits++; }
                if (Time.time - m_landingWaitSince > 12f)
                {
                    m_edgeDeathCost[jump] = (m_edgeDeathCost.TryGetValue(jump, out var cost) ? cost : 0f) + 8f;
                    m_rejoinClosest = true;
                    RequestReplan("receiving platform not at landing height");
                    m_landingWaitSince = Time.time;
                }
                return false;
            }
            m_landingWaitEdge = null;
            m_waiting = false;
            Vector3 jd = SegmentDir(jump);
            Vector3 lv = BotNavGraph.Flat(m_player.lateralVelocity);
            bool aligned = lv.magnitude < 1.5f || Vector3.Angle(lv, jd) < 30f;
            if (!aligned && jump.To.Wp.action != BotWaypoint.Action.Bounce)
            {
                if (m_alignStart < 0f) m_alignStart = Time.time;
                if (Time.time - m_alignStart < 0.5f) return false;
            }
            m_alignStart       = -1f;
            if (jump.From.Wp.FootingSurface != null)
            {
                m_currentSpeed = 1f;
                m_input.SetMovementImmediately(jd);
                m_input.runHeld = true;
            }
            m_input.jumpQueued = true;
            m_jumped           = true;
            m_jumpTime         = Time.time;
            // Use the air jump when the waypoint asks for it, or when a single jump falls short.
            m_wantDouble       = jump.Move == BotNavGraph.Move.DoubleJump || (m_canDoubleJump && !CanClear(jump, false));
            m_doubled          = false;
            m_jumps++;
            float len = BotNavGraph.Flat(jump.To.Pos - jump.From.Pos).magnitude, dy = jump.To.Pos.y - jump.From.Pos.y;
            Debug.Log($"[RaceBotBrain] Bot {BotId} ('{name}') JUMP L{jump.From.Lane}#{jump.From.LaneIdx} at {pos:F1}: " +
                      $"{len:F1} m, dy {dy:+0.0;-0.0}, reach {JumpReach(dy, m_wantDouble):F1} m{(m_wantDouble ? " (double)" : "")}" +
                      $"{(JumpFeasible(jump) ? "" : " — TOO FAR for this character, no other way")} " +
                      $"(lead {m_takeoffLead:+0.0;-0.0} m, speed {m_currentSpeed:F2}).");
            return true;
        }

        private bool JumpLandingReady(BotNavGraph.Edge jump, Vector3 pos)
        {
            // The deck keeps moving after its wait gate was approved. Recheck
            // from the actual support and height on the frame of take-off.
            if (jump.To.Wp.FootingSurface != null)
                return m_player.isGrounded && BotMovingFooting.CanLand(pos, m_player.groundHit.collider,
                    jump.To, m_jumpV, m_airSpeed, m_riseG, m_fallG);
            if (jump.IsBounce) return true;
            if (!BotWorld.TryGetGround(jump.To.Pos + Vector3.up * 6f, 14f, out var ground)) return true;
            if (!BotWorld.IsRideablePlatform(ground.collider)) return true;
            float targetFloor = jump.To.Pos.y - .3f;
            if (Mathf.Abs(ground.point.y - targetFloor) > .8f) return false;
            float peak = m_jumpV * m_jumpV / (2f * m_riseG);
            float dy = targetFloor - (pos.y - m_player.height * .5f);
            if (dy > peak * .9f) return false;
            float flight = m_jumpV / m_riseG + Mathf.Sqrt(2f * Mathf.Max(0f, peak - dy) / m_fallG);
            if (BotMotionPredictor.TrySurface(ground.collider, jump.To.Pos, flight, out var landing))
                return Mathf.Abs(landing.point.y - targetFloor) <= .8f;
            return true;
        }

        // ── Hazard timing ─────────────────────────────────────────────────────

        // A node the bot must clear before leaving: a designer Wait, or (for predicting bots) any
        // node whose outgoing edge has hazards on it.
        private bool IsGatedNode(BotNavGraph.Node n)
        {
            if (n.IsWait) return true;
            var e = CurrentEdge;
            var next = e != null && e.To == n ? NextEdge : null;
            // The route's hazard sphere is deliberately broad. Brake only for a blocked window,
            // and keep running through a window already approved by GateClear.
            return m_skill.UsesPrediction && Time.time >= m_noImplicitGateUntil &&
                next != null && next.Hazards.Length > 0 && !WindowClear(next, out _);
        }

        // True when it is safe to start along `next` from node `at`.
        private bool GateClear(BotNavGraph.Node at, BotNavGraph.Edge next)
        {
            bool designed = at.IsWait;
            // Walking-window prediction assumes feet stay on the ground. For
            // a supported spinner crossing its dedicated planner checks the
            // complete jump instead; do not block access to that planner here.
            if ((!designed || at.Wp.waitFor != BotWaypoint.WaitFor.Footing) &&
                !next.IsJump && !next.IsBounce && next.Hazards.Length > 0 &&
                System.Array.TrueForAll(next.Hazards, h => BotRotatingLogPlanner.Handles(h)))
            {
                m_waiting = false;
                return true;
            }
            if (!designed && (!m_skill.UsesPrediction || next.Hazards.Length == 0 || Time.time < m_noImplicitGateUntil)) return true;

            if (!m_waiting)
            {
                m_waiting        = true;
                m_waitIsDesigned = designed;
                m_waitStart      = Time.time;
                m_clearSince     = -1f;
                m_waits++;
            }

            Collider blocker = null;
            bool clear = designed && at.Wp.waitFor == BotWaypoint.WaitFor.Footing
                ? FootingReady(at, next)
                : WindowClear(next, out blocker);
            if (blocker != null) m_lastBlocker = blocker.name;

            if (clear) { if (m_clearSince < 0f) m_clearSince = Time.time; }
            else m_clearSince = -1f;

            float waited  = Time.time - m_waitStart;
            float maxWait = designed ? Mathf.Min(at.Wp.maxWait, m_skill.MaxWait) : Mathf.Min(3f, m_skill.MaxWait);
            // Predictions are trusted at once; a clear-right-now reading must hold for a beat.
            float hold    = m_skill.UsesPrediction ? 0f : 0.15f;

            // A missing landing is not a hazard window that can be taken impatiently.
            if (designed && at.Wp.waitFor == BotWaypoint.WaitFor.Footing && !clear)
            {
                if (waited >= Mathf.Max(10f, at.Wp.maxWait)) RecoverFromStall();
                return false;
            }

            string why = null;
            if (m_clearSince >= 0f && Time.time - m_clearSince >= hold) why = m_skill.UsesPrediction ? "predicted clear" : "clear";
            else if (waited >= Mathf.Max(10f, maxWait))
            {
                // A timeout is a reason to choose another approach, not proof
                // that a hazard has become safe to walk into.
                m_edgeDeathCost[next] = (m_edgeDeathCost.TryGetValue(next, out var cost) ? cost : 0f) + 8f;
                m_waiting = false;
                m_rejoinClosest = true;
                RequestReplan("no safe hazard window");
                return false;
            }
            if (why == null) return false;

            if (waited > 0.3f || why != "predicted clear")
                Debug.Log($"[RaceBotBrain] Bot {BotId} ('{name}') GO from L{at.Lane}#{at.LaneIdx} after {waited:F1}s ({why}" +
                          $"{(m_waitIsDesigned ? ", designed wait" : "")}" +
                          $"{(why != "predicted clear" && why != "clear" && m_lastBlocker != null ? $", blocked by '{m_lastBlocker}'" : "")}).");
            m_waiting     = false;
            m_lastBlocker = null;
            // Committed: run the window just checked without stopping again at every node in it.
            m_noImplicitGateUntil = Time.time + hazardLookAhead / Mathf.Max(2f, m_runSpeed * 0.85f) + 0.5f;
            return true;
        }

        /// <summary>
        /// Walks the plan forward from the start of `first` for hazardLookAhead metres and checks
        /// every hazard on those edges at the moment the bot would be at each point. Bots without
        /// prediction (and unpredictable hazards) are checked at their current pose only.
        /// </summary>
        private bool WindowClear(BotNavGraph.Edge first, out Collider blocker)
        {
            blocker = null;
            float need     = Mathf.Max(bodyRadius, m_player.radius) + m_skill.SafetyMargin;
            float speed    = Mathf.Max(2f, m_runSpeed * 0.85f);
            float react    = (m_skill.ReactionMin + m_skill.ReactionMax) * 0.5f;
            float travelled = 0f;

            int startIdx = m_path.IndexOf(first);
            if (startIdx < 0) return true;

            for (int i = startIdx; i < m_path.Count && travelled < hazardLookAhead; i++)
            {
                var e = m_path[i];
                if (e.Hazards.Length == 0) { travelled += e.Length; continue; }

                int steps = Mathf.Max(1, Mathf.CeilToInt(e.Length / 0.75f));
                for (int s = 0; s <= steps; s++)
                {
                    float   d = travelled + e.Length * s / steps;
                    if (d > hazardLookAhead) break;
                    Vector3 p = Vector3.Lerp(e.From.Pos, e.To.Pos, s / (float)steps) + Vector3.up * 0.9f;
                    float   eta = react + d / speed;

                    foreach (var h in e.Hazards)
                    {
                        // A knockback prop that never moves is part of the course — timing it is pointless.
                        if (h == null || !IsTimed(h) || BotRotatingLogPlanner.Handles(h)) continue;
                        if (AlwaysBlocking(h, e, s, p, need)) continue;
                        bool predict = m_skill.UsesPrediction && BotMotionPredictor.IsPredictable(h);
                        if (predict)
                        {
                            // Check a little either side of the ETA — arrival time is never exact.
                            if (BotMotionPredictor.Clearance(h, p, eta)         < need
                             || BotMotionPredictor.Clearance(h, p, eta + 0.2f)  < need
                             || BotMotionPredictor.Clearance(h, p, Mathf.Max(0f, eta - 0.2f)) < need)
                            { blocker = h; return false; }
                        }
                        else if (BotMotionPredictor.Clearance(h, p, 0f) < need + 0.3f)
                        { blocker = h; return false; }
                    }
                }
                travelled += e.Length;
            }
            return true;
        }

        private static bool IsTimed(Collider h)
        {
            if (!s_isTimed.TryGetValue(h, out bool timed)) s_isTimed[h] = timed = BotWorld.IsTimedHazard(h);
            return timed;
        }

        // True when a predictable hazard is within `need` of p at every sampled moment of the next
        // 4 s — a spinner hub or a sweeper whose arc always covers the line. Cached per edge.
        private bool AlwaysBlocking(Collider h, BotNavGraph.Edge e, int sample, Vector3 p, float need)
        {
            if (m_alwaysBlocking.TryGetValue((h, e, sample), out bool always)) return always;
            if (!BotMotionPredictor.IsPredictable(h)) return false;   // unknown future: don't cache

            always = true;
            for (float t = 0f; t <= 4f; t += 0.25f)
                if (BotMotionPredictor.Clearance(h, p, t) >= need) { always = false; break; }
            m_alwaysBlocking[(h, e, sample)] = always;
            if (always)
                Debug.Log($"[RaceBotBrain] Bot {BotId} ('{name}') ignores '{h.name}' on L{e.From.Lane}#{e.From.LaneIdx}: " +
                          "it covers the line at every point of its cycle, waiting can't help.");
            return always;
        }

        // Swinging planks: go once the landing point has ground under it at its own height
        // (the plank there has swung into line) and it is within reach above the bot.
        private bool FootingReady(BotNavGraph.Node at, BotNavGraph.Edge next)
        {
            // The first point after this that isn't at the same spot (a take-off often shares it).
            BotNavGraph.Node land = null;
            bool jumpAfter = next.IsJump;
            int idx = m_path.IndexOf(next);
            for (int i = Mathf.Max(0, idx); i < m_path.Count; i++)
            {
                jumpAfter |= m_path[i].IsJump;
                if (BotNavGraph.Flat(m_path[i].To.Pos - at.Pos).sqrMagnitude > 0.09f) { land = m_path[i].To; break; }
            }
            if (land == null) return true;

            if (jumpAfter && land.Wp.FootingSurface != null)
                return m_player.isGrounded && BotMovingFooting.CanLand(transform.position, m_player.groundHit.collider,
                    land, m_jumpV, m_airSpeed, m_riseG, m_fallG);

            float wantY = land.Pos.y - 0.3f;   // waypoints sit 0.3 m above the surface they were generated on
            bool footing = BotWorld.TryGetGround(land.Pos + Vector3.up * 0.3f, 2.5f, out var g)
                           && g.normal.y >= 0.6f && Mathf.Abs(g.point.y - wantY) <= 0.6f;
            float reach = jumpAfter ? 1.6f : 0.6f;
            return footing && wantY - transform.position.y <= reach && m_player.isGrounded;
        }

        // ── Fallback: no graph in this scene ─────────────────────────────────

        private void SteerToCheckpoint()
        {
            Vector3 pos = transform.position;
            Vector3 to  = BotNavGraph.Flat(CurrentCheckpointPos() - pos);
            Vector3 dir = to.sqrMagnitude > 0.01f ? to.normalized : transform.forward;

            // Don't walk off into a kill zone / void: try turning either way.
            if (!BotWorld.TryGetGround(pos + dir * 2f, 4f, out _))
            {
                Vector3 l = Quaternion.Euler(0f, -45f, 0f) * dir, r = Quaternion.Euler(0f, 45f, 0f) * dir;
                if (BotWorld.TryGetGround(pos + l * 2f, 4f, out _)) dir = l;
                else if (BotWorld.TryGetGround(pos + r * 2f, 4f, out _)) dir = r;
                else { Drive(Vector3.zero, 0f, false); return; }
            }

            // Low obstacle ahead: hop it.
            if (m_player.isGrounded && Physics.Raycast(pos + Vector3.up * 0.4f, dir, out RaycastHit hit, 1.2f,
                    Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)
                && !BotWorld.IsRacer(hit.collider, m_player)
                && !Physics.Raycast(pos + Vector3.up * 1.6f, dir, 1.4f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                m_input.jumpQueued = true;

            Drive(dir, 1f, true);
        }

        // ══════════════════════════════════════════════════════════════════════
        //  DECIDE
        // ══════════════════════════════════════════════════════════════════════

        private void Decide()
        {
            if (Time.time < m_nextDecision || m_inventory == null) return;
            m_nextDecision = Time.time + m_skill.DecisionInterval;

            ConsiderPowerUpUse();
        }

        private void ConsiderPowerUpUse()
        {
            if (m_powerUpUsePending) return;
            int bestSlot = -1; float best = m_skill.UseThreshold;
            for (int i = 0; i < 3; i++)
            {
                int slot = m_inventory.GetSlot(i);
                if (slot == -1) continue;
                float u = PowerUpUtility((PowerUpType)slot);
                if (u > best) { best = u; bestSlot = i; }
            }
            if (bestSlot < 0) return;

            int slotIndex = bestSlot, slotType = m_inventory.GetSlot(bestSlot);
            var type = (PowerUpType)slotType;
            m_powerUpUsePending = true;
            Debug.Log($"[RaceBotBrain] Bot {BotId} ('{name}') will use {type} (utility {best:F2}).");
            m_input.QueueDelayedAction(() =>
            {
                m_powerUpUsePending = false;
                // Recheck the situation too: a rival may have left range, or a bridge
                // may now be ahead. Do not fire a stale decision after the reaction delay.
                if (!enabled || !IsServer || !IsSpawned || m_inventory == null ||
                    m_inventory.GetSlot(slotIndex) != slotType || Time.time < m_deadUntil ||
                    (m_stun != null && m_stun.IsStunned) || (m_slip != null && m_slip.IsSlipping) ||
                    (RaceManager.Instance != null && (!RaceManager.Instance.RaceStarted.Value || RaceManager.Instance.AllPlayersFinished.Value)) ||
                    PowerUpUtility(type) <= m_skill.UseThreshold) return;
                m_inventory.UseSlotServerRpc(slotIndex);
            });
        }

        // 0..1: how much firing this power-up right now is worth.
        private float PowerUpUtility(PowerUpType type)
        {
            var rm = RaceManager.Instance;
            if (rm == null) return 0f;
            var e = CurrentEdge;
            bool openGround  = e != null && e.Move == BotNavGraph.Move.Walk && (NextEdge == null || NextEdge.Move == BotNavGraph.Move.Walk);
            bool hazardsNear = HazardsWithin(15f);

            switch (type)
            {
                case PowerUpType.SpeedBoost:
                    // Never boost onto a plank or into a take-off.
                    return openGround && !hazardsNear && !PickupTripActive && !m_waiting &&
                        m_approach == null && m_player.isGrounded &&
                        StraightSafeAhead(e, Mathf.Max(12f, m_runSpeed * 2f)) ? 0.8f : 0f;
                case PowerUpType.Shield:
                    if (GetComponent<NetworkedHealth>() is { IsShielded: true }) return 0f;
                    return hazardsNear || RivalWithin(rm.GetPlayerBehind(BotId)) ? 0.85f : 0.3f;
                case PowerUpType.Invisible:
                    if (GetComponent<NetworkedHealth>() is { IsInvisible: true }) return 0f;
                    return hazardsNear || RivalWithin(rm.GetPlayerBehind(BotId)) || RivalWithin(rm.GetPlayerAhead(BotId)) ? 0.8f : 0f;
                case PowerUpType.SuperCharge:
                    return 0.6f;
                case PowerUpType.Rocket:
                {
                    ulong first = rm.GetPlayerInFirst();
                    return first != ulong.MaxValue && first != BotId ? 0.8f : 0f;
                }
                case PowerUpType.StunBolt:
                case PowerUpType.Swap:
                    return RivalWithin(rm.GetPlayerAhead(BotId)) ? 0.75f : 0f;
                case PowerUpType.Freeze:
                {
                    int behind = rm.GetPlayersBehind(BotId).Count;
                    return behind > 0 ? Mathf.Min(0.9f, 0.4f + 0.2f * behind) : 0f;
                }
                case PowerUpType.Banana:
                case PowerUpType.DecoyBox:
                    // Nastier on narrow ground, where the one behind can't go round it.
                    return RivalWithin(rm.GetPlayerBehind(BotId)) ? (openGround ? 0.65f : 0.8f) : 0f;
                default:
                    return 0f;
            }
        }

        // ── Character ability ─────────────────────────────────────────────────
        // The ability is the bot's main speed tool: use it whenever it moves the bot forward
        // AND the stretch it covers is safe for it. Runs every frame — glide, sprint and roll
        // are held inputs. Spike's ability (the air jump) is fired by TakeOff on long gaps.

        private float m_nextAbilityCheck;
        private bool  m_abilityOk;
        private bool m_glideFlight, m_glideActivated;
        private float m_glideLaunchTime, m_nextGlideJump;
        private Vector3 m_glideHeading, m_glideEnd;

        private void UseAbility()
        {
            if (PickupTripActive || CurrentEdge?.IsBounce == true || m_logJumpActive || m_logWaiting || m_crowdAction != null)
            {
                m_input.rollHeld = m_input.glideHeld = false;
                m_glideFlight = m_glideActivated = false;
                m_abilityOk = false;
                return;
            }
            if (m_ability == Ability.None || m_approach != null)
            {
                m_input.glideHeld = false;
                m_glideFlight = m_glideActivated = false;
                return;
            }
            var  e        = CurrentEdge;
            bool grounded = m_player.isGrounded;

            switch (m_ability)
            {
                case Ability.AirJump:
                    UseHighJump(e, grounded);
                    return;

                case Ability.Glide:
                    UseGlide(e, grounded);
                    return;

                case Ability.Sprint:
                    // Drive already asked to run; keep mana for jump run-ups when it's low.
                    if (m_input.runHeld && m_mana != null && m_mana.CurrentMana < 30f && !JumpWithin(15f))
                        m_input.runHeld = false;
                    return;

                case Ability.Dash:
                case Ability.Roll:
                    if (Time.time >= m_nextAbilityCheck)
                    {
                        m_nextAbilityCheck = Time.time + 0.1f;
                        float need = m_ability == Ability.Dash ? m_dashDistance + 2f : 10f;
                        m_abilityOk = grounded && e != null && !m_waiting && m_currentSpeed > 0.8f
                                      && (m_ability == Ability.Dash
                                          ? m_player.stats.current.canGroundDash && Time.time-m_player.lastDashTime > m_player.stats.current.groundDashCoolDown
                                          : m_player.stats.current.canRoll && !(GetComponent<BrunoCooldown>() is { IsOnCooldown: true }))
                                      && AbilityCorridorSafe(e, need, m_ability == Ability.Dash ? m_player.stats.current.dashForce : 12f, out var abilityHeading, out _)
                                      && Vector3.Angle(m_player.lateralVelocity, abilityHeading) < 12f;
                    }
                    if (m_ability == Ability.Roll)
                        m_input.rollHeld = m_abilityOk && grounded;
                    else if (m_abilityOk && grounded)
                    {
                        m_input.dashQueued = true;   // the dash cooldown simply ignores it until ready
                        m_abilityOk = false;
                        if (Time.time >= m_nextAbilityLog)
                        {
                            m_nextAbilityLog = Time.time + 2f;
                            Debug.Log($"[RaceBotBrain] Bot {BotId} ('{name}') DASH at {transform.position:F1}.");
                        }
                    }
                    return;
            }
        }

        private void UseGlide(BotNavGraph.Edge edge, bool grounded)
        {
            m_input.glideHeld = false;
            var stats = m_player.stats.current;
            if (!stats.canGlide || (m_mana != null && m_mana.CurrentMana <= 0f))
            {
                m_glideActivated = false;
                return;
            }

            if (grounded)
            {
                m_glideActivated = false;
                if (m_glideFlight || Time.time < m_nextGlideJump || edge == null || m_waiting ||
                    m_jumped || m_input.jumpQueued || !stats.canJump || m_currentSpeed < .8f ||
                    edge.Move != BotNavGraph.Move.Walk || edge.To.IsWait) return;
                if (Time.time < m_nextAbilityCheck) return;
                m_nextAbilityCheck = Time.time + .1f;

                // Reserve enough straight ground for the ascent, useful glide time,
                // and descent. Never launch across a gate, bend, narrow deck or hazard.
                float peak = m_jumpV * m_jumpV / (2f * m_riseG);
                // A useful held glide need not consume the entire available fall
                // time. Reserve ascent, a short glide, and a normal landing instead
                // of requiring 22 m of perfectly straight ground for Gale.
                float length = Mathf.Clamp(m_airSpeed * (m_jumpV / m_riseG + .65f +
                    Mathf.Sqrt(2f * peak / m_fallG)), 8f, 12f);
                float corridor = length + Mathf.Max(1f, m_airSpeed * .2f);
                if (!AbilityCorridorSafe(edge, corridor, m_airSpeed, out var heading, out var flightHazards) ||
                    !BeforeAirborneCheckpoint(heading, corridor) || !GlideFlightClear(heading, length, flightHazards)) return;
                Vector3 high = transform.position + Vector3.up * peak;
                if (!GlideAirspaceClear(transform.position, high) ||
                    !GlideAirspaceClear(high, high + heading * length)) return;

                m_glideHeading = heading;
                m_glideEnd = transform.position + heading * length;
                m_glideFlight = true;
                m_glideLaunchTime = Time.time;
                m_nextGlideJump = Time.time + .15f;
                m_nextRoutineReplan = Mathf.Max(m_nextRoutineReplan, Time.time + 5f);
                m_input.jumpQueued = true;
                m_jumped = true;
                m_jumpTime = Time.time;
                m_wantDouble = m_doubled = false;
                m_jumps++;
                return;
            }

            bool useful = m_glideFlight
                ? Vector3.Dot(BotNavGraph.Flat(m_glideEnd - transform.position), m_glideHeading) > 3f
                : edge != null && ((edge.IsJump && !PastLanding(edge) &&
                    BotNavGraph.Flat(edge.To.Pos - transform.position).magnitude > 3f) ||
                    (edge.Move == BotNavGraph.Move.Walk && !PastLanding(edge) &&
                     !BotWorld.TryGetGround(transform.position, 6f, out _)));
            if (!useful) { m_glideActivated = false; return; }

            // Open near the apex of a full jump, not beside the ground. Once open,
            // keep HOLDING the input during descent, even below the activation height.
            if (!m_glideActivated && m_player.verticalVelocity.y <= 0f && HasGlideHeight())
                m_glideActivated = true;
            m_input.glideHeld = m_glideActivated;
        }

        private bool HasGlideHeight()
        {
            float height = Mathf.Max(1f, .9f * m_jumpV * m_jumpV / (2f * m_riseG));
            Vector3 feet = transform.position - Vector3.up * (m_player.height * .5f);
            foreach (var hit in Physics.RaycastAll(feet + Vector3.up * .05f, Vector3.down,
                height + .05f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                if (hit.collider.GetComponentInParent<Player>() == null) return false;
            return true;
        }

        private bool GlideAirspaceClear(Vector3 from, Vector3 to)
        {
            Vector3 delta = to - from;
            for (float y = -.5f; y <= .501f; y += .5f)
                foreach (var hit in Physics.SphereCastAll(from + Vector3.up * y, m_player.radius,
                    delta.normalized, delta.magnitude, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                    if (hit.collider.GetComponentInParent<Player>() == null) return false;
            return true;
        }

        // Open, hazard-free, straight running ground for `metres` ahead along the plan, and
        // nothing solid in the way: safe to dash or roll into.
        private bool StraightSafeAhead(BotNavGraph.Edge e, float metres)
        {
            Vector3 heading = SegmentDir(e);
            if (Vector3.Angle(BotNavGraph.Flat(transform.forward), heading) > 15f) return false;

            float straight = BotNavGraph.Flat(e.To.Pos - transform.position).magnitude;
            for (int i = m_pathIdx; i < m_path.Count && straight < metres + 1f; i++)
            {
                var p = m_path[i];
                if (p.Move != BotNavGraph.Move.Walk || p.Hazards.Length > 0 || p.To.IsWait) return false;
                if (i > m_pathIdx)
                {
                    if (Vector3.Angle(SegmentDir(p), heading) > 15f) break;
                    straight += p.Length;
                }
                var after = i + 1 < m_path.Count ? m_path[i + 1] : null;
                if (after != null && (after.IsJump || after.IsBounce) && straight < metres + 2f) return false;
            }
            return straight >= metres
                   && BotNavGraph.WalkableBetween(transform.position, transform.position + heading * metres);
        }

        private bool PastLanding(BotNavGraph.Edge e)
        {
            Vector3 toL = BotNavGraph.Flat(e.To.Pos - transform.position);
            return toL.magnitude < 0.8f || Vector3.Dot(toL, SegmentDir(e)) < 0f;
        }

        private bool JumpWithin(float metres)
        {
            float d = 0f;
            for (int i = m_pathIdx; i < m_path.Count && d < metres; i++)
            {
                if (m_path[i].IsJump) return true;
                d += m_path[i].Length;
            }
            return false;
        }

        // Grab a box when the detour is cheap enough for how much a free slot is worth.
        private void ConsiderBoxDetour()
        {
            if (PickupTripActive || Time.time < m_nextPickupScan || m_inventory == null) return;
            m_nextPickupScan = Time.time + Mathf.Clamp(m_skill.DecisionInterval * 0.25f, 0.15f, 0.5f);
            var e = CurrentEdge;
            if (e == null || e.Move != BotNavGraph.Move.Walk || !m_player.isGrounded ||
                m_approach != null || m_waiting || m_jumped || m_replanRequested) return;

            int free = FreePowerUpSlots();
            if (free == 0) return;
            float worth  = free == 3 ? 1f : 0.5f;
            float budget = m_skill.PowerUpDetourBudget * worth;

            Vector3 pos = transform.position;
            float lookAhead = powerUpDetectionRadius;
            // A shortcut to a pickup must not skip the next checkpoint trigger.
            if (m_checkpoints != null && m_nextCpIdx < m_checkpoints.Length && m_checkpoints[m_nextCpIdx] != null)
            {
                var cp = m_checkpoints[m_nextCpIdx];
                var col = cp.GetComponent<Collider>();
                Vector3 gate = col != null ? col.ClosestPoint(pos) : cp.transform.position;
                lookAhead = Mathf.Min(lookAhead, BotNavGraph.Flat(gate - pos).magnitude - 2f);
            }
            NetworkedPowerUpBox pick = null; float pickCost = budget;
            foreach (var box in NetworkedPowerUpBox.All)
            {
                if (box == null || !box.IsActive) continue;
                if (!BotPickupPlanner.TryPlan(m_path, m_pathIdx, pos, box.CollectionPoint,
                    lookAhead, powerUpPathRadius, m_runSpeed, pickCost, out var trip)) continue;
                pickCost = trip.ExtraSeconds;
                pick = box;
                m_pickupTrip = trip;
            }
            if (pick == null) return;

            m_detourBox   = pick;
            m_hasPickupTrip = true;
            m_returningFromPickup = false;
            m_nextPickupSafetyCheck = Time.time + 0.25f;
            m_detourUntil = Time.time + PickupTravelTime(pos, m_pickupTrip.Pickup);
            Debug.Log($"[RaceBotBrain] Bot {BotId} ('{name}') detouring to power-up box (+{pickCost:F1}s).");
        }

        private int FreePowerUpSlots()
        {
            if (m_inventory == null) return 0;
            int free = 0;
            for (int i = 0; i < 3; i++) if (m_inventory.GetSlot(i) == -1) free++;
            return free;
        }

        private float PickupTravelTime(Vector3 a, Vector3 b) =>
            Mathf.Clamp(BotNavGraph.Flat(b - a).magnitude / Mathf.Max(2f, m_runSpeed * 0.6f) + 2f, 3f, 8f);

        private void ClearPickupTrip()
        {
            m_detourBox = null;
            m_hasPickupTrip = false;
            m_returningFromPickup = false;
        }

        private bool SteerPickupTrip(Vector3 pos)
        {
            if (!PickupTripActive) return false;
            if (!m_returningFromPickup && (m_detourBox == null || !m_detourBox.IsActive ||
                FreePowerUpSlots() == 0 || Time.time >= m_detourUntil))
            {
                m_returningFromPickup = true;
                m_detourBox = null;
                m_detourUntil = Time.time + PickupTravelTime(pos, m_pickupTrip.Rejoin);
            }
            Vector3 target = m_returningFromPickup ? m_pickupTrip.Rejoin : m_pickupTrip.Pickup;
            if (Time.time >= m_nextPickupSafetyCheck)
            {
                m_nextPickupSafetyCheck = Time.time + 0.25f;
                if (!BotPickupPlanner.CanWalk(pos, target) || (!m_returningFromPickup &&
                    !BotPickupPlanner.CanWalk(target, m_pickupTrip.Rejoin)))
                {
                    RequestReplan("pickup path blocked");
                    Drive(Vector3.zero, 0f, false);
                    return true;
                }
            }
            if (Time.time >= m_detourUntil)
            {
                RequestReplan("pickup rejoin timed out");
                Drive(Vector3.zero, 0f, false);
                return true;
            }
            Vector3 to = BotNavGraph.Flat(target - pos);
            bool passedRejoin = m_returningFromPickup && m_pickupTrip.EdgeIndex >= 0 && m_pickupTrip.EdgeIndex < m_path.Count &&
                BotRouteProgress.HasPassedPoint(pos, target, SegmentDir(m_path[m_pickupTrip.EdgeIndex]), 1f,
                    Mathf.Max(3f, m_runSpeed * 0.5f)) &&
                BotNavGraph.WalkableBetween(pos, m_path[m_pickupTrip.EdgeIndex].To.Pos);
            if (m_returningFromPickup && (to.magnitude < 0.65f || passedRejoin))
            {
                m_pathIdx = m_pickupTrip.EdgeIndex;
                ClearPickupTrip();
                m_nextPickupScan = Time.time + 0.5f;
                ResetStuck();
                return false;
            }
            // Continue into the trigger until the box actually disappears. Stopping just
            // short of it can leave the pickup active forever.
            Drive(to.sqrMagnitude > 0.0001f ? to.normalized : Vector3.zero,
                !m_returningFromPickup && to.magnitude < 1f ? 0.4f : 0.85f, false);
            return true;
        }

        private bool RivalWithin(ulong id)
        {
            if (id == ulong.MaxValue) return false;
            var t = RaceManager.Instance?.GetPlayerTransform(id);
            return t != null && Vector3.Distance(transform.position, t.position) <= m_skill.PowerUpTargetRange;
        }

        private bool HazardsWithin(float metres)
        {
            float d = 0f;
            for (int i = m_pathIdx; i < m_path.Count && d < metres; i++)
            {
                if (m_path[i].Hazards.Length > 0) return true;
                d += m_path[i].Length;
            }
            return false;
        }

        // ══════════════════════════════════════════════════════════════════════
        //  Death, stuck, checkpoints
        // ══════════════════════════════════════════════════════════════════════

        private void OnDied()
        {
            m_escapeJump = false;
            m_escapeGraceUntil = 0f;
            m_glideFlight = m_glideActivated = false;
            m_input.glideHeld = false;
            m_deaths++;
            Vector3 at = transform.position;

            // Remember the edge it died on: re-plans now see it as that much more expensive,
            // so the bot takes another lane or waits longer next time.
            var e = CurrentEdge;
            if (e != null)
            {
                m_edgeDeathCost[e] = (m_edgeDeathCost.TryGetValue(e, out var c) ? c : 0f) + m_skill.DeathPenalty;
                if (m_pathIdx > 0 && m_path[m_pathIdx - 1].IsJump)   // a short jump's landing counts against the jump
                {
                    var j = m_path[m_pathIdx - 1];
                    m_edgeDeathCost[j] = (m_edgeDeathCost.TryGetValue(j, out var cj) ? cj : 0f) + m_skill.DeathPenalty * 0.5f;
                }
            }

            Debug.Log($"[RaceBotBrain] Bot {BotId} ('{name}') DIED (#{m_deaths}) at {at:F1} on " +
                      $"{(e != null ? $"L{e.From.Lane}#{e.From.LaneIdx}→{e.To.LaneIdx} {e.Move}" : "no edge")}.");

            RecordFailedAttempt(at);

            // NetworkRespawner teleports ~2 s after death; the teleport check re-plans after that.
            m_deadUntil = Time.time + 2.4f;
            m_waiting   = false;
            m_jumped    = false;
            m_detourBox = null;
            m_approach  = null;
            RequestReplan("respawned", resetProgress: true);
        }

        private void RecordFailedAttempt(Vector3 position)
        {
            m_deathPositions.Add(position);
            if (m_deathPositions.Count > 20) m_deathPositions.RemoveAt(0);
            TryCatchUpAssist(position);
        }

        // Racing-game rubber band: after N failed attempts at the same spot, respawn just past it (open,
        // static ground, never past the next checkpoint) so every bot can finish.
        private void TryCatchUpAssist(Vector3 deathPos)
        {
            if (m_respawner == null || m_checkpoints == null || m_nextCpIdx >= m_checkpoints.Length) return;

            int near = 0;
            foreach (var d in m_deathPositions)
                if (BotNavGraph.Flat(d - deathPos).magnitude < 6f) near++;
            if (near < m_skill.DeathsBeforeAssist) return;

            var cp = m_checkpoints[m_nextCpIdx];
            bool cpIsLast = m_nextCpIdx == m_checkpoints.Length - 1;
            Collider cpCol = cp != null ? cp.GetComponent<Collider>() : null;
            Bounds cpBounds = cpCol != null ? cpCol.bounds : new Bounds(cp != null ? cp.transform.position : deathPos, Vector3.one * 3f);
            cpBounds.Expand(2f);

            Vector3? spot = null;
            float travelled = 0f;
            // A long narrow obstacle sequence can have no safe island within 45 metres.
            // Keep looking for solid ground, still stopping at the next checkpoint.
            for (int i = m_pathIdx; i < m_path.Count && travelled < 90f; i++)
            {
                var e = m_path[i];
                travelled += e.Length;
                Vector3 p = e.To.Pos;
                if (cpBounds.Contains(p))
                {
                    if (!cpIsLast && cp != null) spot = cp.transform.position;
                    break;
                }
                if (travelled < 10f || e.Move != BotNavGraph.Move.Walk || e.To.Wp.laneWidth < 1.5f) continue;
                if (NextEdgeAfter(i) is { } n && n.Move != BotNavGraph.Move.Walk) continue;
                if (!BotWorld.IsSolidStaticGround(p)) continue;
                spot = p + Vector3.up * 0.5f;
                break;
            }
            if (spot == null) return;

            m_respawner.SetRespawnPoint(spot.Value);
            m_deathPositions.RemoveAll(d => BotNavGraph.Flat(d - deathPos).magnitude < 6f);
            Debug.Log($"[RaceBotBrain] Bot {BotId} ('{name}') ASSIST — {near} failed attempts at {deathPos:F1}, respawning past it at {spot.Value:F1}.");
        }

        private BotNavGraph.Edge NextEdgeAfter(int i) => i + 1 < m_path.Count ? m_path[i + 1] : null;

        private bool SteerBackup()
        {
            if (Time.time >= m_backUpUntil) return false;
            if (BotPickupPlanner.CanWalk(transform.position, transform.position + m_backUpDirection * 0.75f))
                Drive(m_backUpDirection, 0.7f, false);
            else
            {
                m_backUpUntil = 0f;
                m_currentSpeed = 0f;
                m_input.StopImmediately();
                Drive(Vector3.zero, 0f, false);
            }
            return true;
        }

        private void ResetStuck()
        {
            m_stuckLevel     = 0;
            m_lastStuckPos   = transform.position;
            m_nextStuckCheck = Time.time + stuckCheckInterval;
        }

        private Vector3 m_stallAnchor;
        private bool m_rejoinBlocked;
        private float m_stallSince = -1f;

        private void RecoverFromStall()
        {
            if (TryRecoveryJump()) return;
            m_stallSince = -1f;
            ResetStuck();
            m_forcedRespawns++;
            Debug.LogWarning($"[RaceBotBrain] Bot {BotId} ('{name}') couldn't free itself at {transform.position:F1} " +
                             $"— forced respawn #{m_forcedRespawns}.");
            RecordFailedAttempt(transform.position);
            m_respawner?.RespawnNow();
            RequestReplan("forced respawn", resetProgress: true);
        }

        private void CheckStuck()
        {
            if (Time.time < m_nextStuckCheck) return;
            m_nextStuckCheck = Time.time + stuckCheckInterval;

            // Deliberately still, or carried: not stuck.
            bool riding = m_player.isGrounded && BotWorld.IsRideablePlatform(m_player.groundHit.collider);
            bool aligning = m_alignStart >= 0f && Time.time - m_alignStart < 0.75f;
            bool awaitingBounce = CurrentEdge != null && CurrentEdge.IsBounce && m_bounceFlight != CurrentEdge;
            bool crowdBlocked = m_crowdAction == "Following racer";
            if ((m_waiting && !m_logWaiting) || aligning || (!m_rejoinBlocked && !awaitingBounce && !m_logWaiting && !crowdBlocked && (m_currentSpeed < 0.25f ||
                m_input.desiredMoveDirection.sqrMagnitude < 0.01f)))
            {
                m_stallSince = -1f;
                ResetStuck();
                return;
            }
            // A hop or a short retreat is not recovery if the bot stays beside the same rock.
            // Waiting for a spring is also bounded, even when cap steering eases to zero.
            if (BotRouteProgress.IsStalled(transform.position, Time.time, ref m_stallAnchor, ref m_stallSince))
            {
                RecoverFromStall();
                return;
            }
            // Keep the predicted hazard window in charge of jumping. The bounded
            // watchdog above handles a wait that never produces a usable window.
            if (m_logWaiting) { ResetStuck(); return; }
            if (!m_player.isGrounded || riding) { ResetStuck(); return; }

            // Horizontal only — a bot jittering in a terrain seam bounces vertically without progress.
            Vector3 delta = transform.position - m_lastStuckPos;
            m_lastStuckPos = transform.position;
            if (new Vector2(delta.x, delta.z).magnitude >= stuckMoveThreshold) { m_stuckLevel = 0; return; }

            m_stuckLevel++;
            bool careful = CurrentEdge != null && CurrentEdge.Move == BotNavGraph.Move.Careful;
            Vector3 intent = m_input.desiredMoveDirection.sqrMagnitude > 0.01f
                ? m_input.desiredMoveDirection.normalized : transform.forward;
            bool blocked = BotRouteProgress.HasSolidObstacle(transform.position, intent);
            Debug.Log($"[RaceBotBrain] Bot {BotId} ('{name}') stuck level {m_stuckLevel} at {transform.position:F1}.");

            switch (m_stuckLevel)
            {
                case 1:
                    TryRecoveryJump();
                    break;
                case 2:
                    if (m_rejoinBlocked && TryRecoveryStep(intent))
                    {
                        RequestReplan("making room for recovery jump");
                        break;
                    }
                    if (!careful && CurrentEdge != null && CurrentEdge.Move == BotNavGraph.Move.Walk &&
                        !PickupTripActive && BotRouteProgress.TryGetSafeBackup(transform.position, intent, out var backward))
                    {
                        m_backUpDirection = backward; // fixed world direction, independent of turning
                        m_backUpUntil = Time.time + 0.35f;
                    }
                    RequestReplan("stuck");
                    break;
                case 3:
                    m_rejoinClosest = true;
                    m_allowBackwardRejoin = blocked;
                    RequestReplan("still stuck");
                    break;
                default:
                    if (m_stuckLevel < (m_rejoinBlocked ? 16 : 6)) RequestReplan("retrying minor stall before reset");
                    else RecoverFromStall();
                    break;
            }
        }

        private void CheckCheckpointArrival()
        {
            if (m_checkpoints == null || m_nextCpIdx >= m_checkpoints.Length) return;
            var cp = m_checkpoints[m_nextCpIdx];
            if (cp == null) { m_nextCpIdx++; return; }

            if (cp.isFinishLine)
            {
                if (!HasReachedFinishLine(cp)) return;
                RaceManager.Instance?.PlayerFinished(m_botId);
                StopBot();
                enabled = false;
                Debug.Log($"[RaceBotBrain] Bot {m_botId} ('{name}') FINISHED in {Time.time - m_raceStartTime:F1}s — " +
                          $"deaths={m_deaths} forcedRespawns={m_forcedRespawns} replans={m_replans} jumps={m_jumps} waits={m_waits}.");
                return;
            }

            if (!HasReachedCheckpoint(cp)) return;
            RaceManager.Instance?.RegisterCheckpoint(m_botId, cp.index);
            m_respawner?.SetRespawnPoint(cp.transform.position);
            Debug.Log($"[RaceBotBrain] Bot {m_botId} ('{name}') → checkpoint {cp.index} at t={Time.time - m_raceStartTime:F1}s.");
            m_nextCpIdx++;
        }

        // Gates are wide trigger volumes whose origin can float metres above the track, so
        // arrival is judged against the (loosely expanded) trigger bounds, like a human's.
        private bool HasReachedCheckpoint(RaceCheckpoint cp)
        {
            if (m_cpColliderIdx != m_nextCpIdx)
            {
                m_cpCollider    = cp.GetComponent<Collider>();
                m_cpColliderIdx = m_nextCpIdx;
            }
            if (m_cpCollider != null)
            {
                Bounds b = m_cpCollider.bounds;
                b.Expand(2f);
                if (b.Contains(transform.position)) return true;
                if (Vector3.Distance(transform.position, m_cpCollider.ClosestPoint(transform.position)) <= arrivalRadius + 1.5f)
                    return true;
            }
            return Vector3.Distance(transform.position, cp.transform.position) <= arrivalRadius;
        }

        // The finish needs a human's precision: actually inside its trigger.
        private bool HasReachedFinishLine(RaceCheckpoint cp)
        {
            var col = cp.GetComponent<Collider>();
            if (col != null) return col.bounds.Contains(transform.position);
            return Vector3.Distance(transform.position, cp.transform.position) <= finishArrivalRadius;
        }

        private Vector3 CurrentCheckpointPos()
        {
            if (m_checkpoints == null || m_nextCpIdx >= m_checkpoints.Length) return transform.position;
            var cp = m_checkpoints[m_nextCpIdx];
            if (cp == null) return transform.position;
            var col = cp.GetComponent<Collider>();
            return col != null ? col.bounds.center : cp.transform.position;
        }

        // ── Pre-race embed watchdog ──────────────────────────────────────────
        // A bot can sink through a collider seam while standing still before GO (Physics still
        // reports grounded). Snap it back; if that spot sinks again, nudge to re-verified
        // ground near its OWN marker — never a shared slot other bots could pile onto.
        private void CheckEmbedWhileWaiting()
        {
            if (m_embedRecoveryPending)
            {
                if (Time.time < m_embedRecoveryCheckTime) return;
                m_embedRecoveryPending = false;
                if (transform.position.y >= m_expectedGroundY - k_embedDropThreshold) return;

                float angle = (BotId % 4) * 90f * Mathf.Deg2Rad;
                Vector3 basePos  = new Vector3(transform.position.x, m_expectedGroundY, transform.position.z);
                Vector3 nudgedXZ = basePos + new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * 2f;
                var safe = BotSpawner.Instance?.ResolveGroundedPositionAt(nudgedXZ);
                if (safe.HasValue)
                {
                    Debug.LogWarning($"[RaceBotBrain] Bot {BotId} ('{name}') still embedded — nudging to {safe.Value}.");
                    m_player.SetRespawn(safe.Value, Quaternion.identity);
                    m_player.Respawn();
                    m_expectedGroundY = safe.Value.y;
                }
                else Debug.LogWarning($"[RaceBotBrain] Bot {BotId} ('{name}') still embedded at {transform.position} — " +
                                      "fix the ground collider near its spawn marker.");
                return;
            }

            if (m_embedCorrected || transform.position.y >= m_expectedGroundY - k_embedDropThreshold) return;
            m_embedCorrected = true;
            Debug.LogWarning($"[RaceBotBrain] Bot {BotId} ('{name}') sank to {transform.position} before the start — snapping back.");
            m_respawner?.RespawnNow();
            m_embedRecoveryPending   = true;
            m_embedRecoveryCheckTime = Time.time + 1f;
        }

        // ══════════════════════════════════════════════════════════════════════
        //  Helpers
        // ══════════════════════════════════════════════════════════════════════

        private void Drive(Vector3 dir, float speed, bool run)
        {
            // Smoothed residual input still produces the character's minimum
            // walking speed. A footing gate must hold on its current platform.
            if (m_waiting && speed <= 0f && dir.sqrMagnitude < .0001f && m_player.isGrounded)
            {
                m_currentSpeed = 0f;
                m_input.StopImmediately();
                m_input.runHeld = false;
                m_player.lateralVelocity = Vector3.zero;
                return;
            }
            float rate = speed > m_currentSpeed ? m_skill.AccelRate : m_skill.DecelRate;
            m_currentSpeed = Mathf.MoveTowards(m_currentSpeed, speed, rate * Time.deltaTime);
            m_input.desiredMoveDirection = dir * m_currentSpeed;
            m_input.runHeld = run && m_currentSpeed > 0.75f;
        }

        /// <summary>Stops on the spot (finish / results screen): no coasting, no leftover momentum.</summary>
        private void StopBot()
        {
            m_currentSpeed = 0f;
            m_glideFlight = m_glideActivated = false;
            if (m_input != null)
            {
                m_input.StopImmediately();
                m_input.runHeld    = false;
                m_input.jumpQueued = false;
                m_input.glideHeld  = false;
                m_input.enabled    = false;
            }
            if (m_player != null)
            {
                m_player.lateralVelocity = Vector3.zero;
                m_player.states.Change<IdlePlayerState>();
            }
        }

        private static Vector3 SegmentDir(BotNavGraph.Edge e)
        {
            Vector3 d = BotNavGraph.Flat(e.To.Pos - e.From.Pos);
            return d.sqrMagnitude > 0.0001f ? d.normalized : Vector3.forward;
        }

        private static Vector3 ClosestOnEdge(BotNavGraph.Edge e, Vector3 p) =>
            Vector3.Lerp(e.From.Pos, e.To.Pos, BotNavGraph.Progress(e, p));

        private void LogProgress()
        {
            if (Time.time < m_nextProgressLog) return;
            m_nextProgressLog = Time.time + progressLogInterval;
            Debug.Log($"[RaceBotBrain] Bot {BotId} ('{name}') PROGRESS t={Time.time - m_raceStartTime:F1}s pos={transform.position:F1} " +
                      $"speed={m_currentSpeed:F2} cp{m_nextCpIdx} {RouteStatus} stuck={m_stuckLevel} deaths={m_deaths} replans={m_replans}.");
        }

#if UNITY_EDITOR
        private void OnDrawGizmosSelected()
        {
            if (m_approach != null)
            {
                Gizmos.color = Color.white;
                Gizmos.DrawLine(transform.position, m_approach.Pos);
            }
            for (int i = m_pathIdx; i < m_path.Count; i++)
            {
                var e = m_path[i];
                Gizmos.color = e.IsJump ? Color.red : e.Move == BotNavGraph.Move.Careful ? Color.yellow
                             : e.CrossLane ? Color.magenta : Color.cyan;
                Gizmos.DrawLine(e.From.Pos + Vector3.up * 0.2f, e.To.Pos + Vector3.up * 0.2f);
                if (e.From.IsWait) Gizmos.DrawWireSphere(e.From.Pos, 0.5f);
            }
        }
#endif
    }
}
