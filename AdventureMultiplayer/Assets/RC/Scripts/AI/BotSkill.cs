using UnityEngine;

namespace AdventureMultiplayer
{
    /// <summary>
    /// Everything a difficulty tier changes. Every tier has the same KNOWLEDGE (the nav graph and
    /// hazard prediction); lower tiers are worse at USING it — slower hands, sloppier lines,
    /// mistimed jumps, impatience at hazards, and a shorter memory for where they died.
    /// </summary>
    public struct BotSkill
    {
        // Hands
        public float ReactionMin, ReactionMax;   // s before a queued action (power-up) fires
        public float TurnSpeed;                  // AIPlayerInputManager facing smoothing
        public float DirectionJitter;            // ± degrees of Perlin wobble
        public float AccelRate, DecelRate;       // 0..1 speed units per second

        // Line
        public float LaneUse;                    // 0..1 of a waypoint's lane width the bot wanders across
        public float CornerBrakeAngle;           // turn angle above which it slows down
        public float HesitateChance;             // per second, on open ground
        public float HesitateDuration;

        // Hazards
        public bool  UsesPrediction;             // false: only "is it clear right now?"
        public float SafetyMargin;               // extra metres of clearance demanded
        public float ImpatienceChance;           // per wait, chance to go without a clear window
        public float MaxWait;                    // seconds before committing anyway

        // Jumps
        public float JumpTimingError;            // ± metres early/late at a take-off
        public float MissedJumpChance;           // chance a jump is fired at the worst moment (late)

        // Learning
        public float DeathPenalty;               // seconds added to an edge this bot died on
        public int   DeathsBeforeAssist;         // catch-up respawn past a spot after N deaths there

        // Decisions
        public float AbilityUse;                 // 0..1 chance it takes a safe chance to dash / roll
        public float DecisionInterval;           // s between utility evaluations
        public float PowerUpTargetRange;
        public float PowerUpDetourBudget;        // max extra seconds it will spend to grab a box
        public float UseThreshold;               // utility a power-up must beat before it is fired

        public static BotSkill For(BotDifficulty d) => d switch
        {
            BotDifficulty.Easy => new BotSkill
            {
                ReactionMin = 0.25f, ReactionMax = 0.5f, TurnSpeed = 2.5f, DirectionJitter = 6f,
                AccelRate = 0.5f, DecelRate = 1.2f,
                LaneUse = 1f, CornerBrakeAngle = 35f, HesitateChance = 0.25f, HesitateDuration = 0.45f,
                UsesPrediction = false, SafetyMargin = 0.2f, ImpatienceChance = 0.35f, MaxWait = 4f,
                JumpTimingError = 0.6f, MissedJumpChance = 0.08f,
                DeathPenalty = 4f, DeathsBeforeAssist = 2,
                AbilityUse = 0.35f, DecisionInterval = 2.2f, PowerUpTargetRange = 14f, PowerUpDetourBudget = 0.4f, UseThreshold = 0.6f,
            },
            BotDifficulty.Hard => new BotSkill
            {
                ReactionMin = 0.03f, ReactionMax = 0.08f, TurnSpeed = 9f, DirectionJitter = 1f,
                AccelRate = 2.5f, DecelRate = 5f,
                LaneUse = 0.4f, CornerBrakeAngle = 70f, HesitateChance = 0f, HesitateDuration = 0f,
                UsesPrediction = true, SafetyMargin = 0.5f, ImpatienceChance = 0f, MaxWait = 8f,
                JumpTimingError = 0.1f, MissedJumpChance = 0f,
                DeathPenalty = 25f, DeathsBeforeAssist = 4,
                AbilityUse = 1f, DecisionInterval = 0.6f, PowerUpTargetRange = 30f, PowerUpDetourBudget = 1.5f, UseThreshold = 0.35f,
            },
            _ => new BotSkill
            {
                ReactionMin = 0.1f, ReactionMax = 0.2f, TurnSpeed = 4.5f, DirectionJitter = 3f,
                AccelRate = 1f, DecelRate = 2.2f,
                LaneUse = 0.7f, CornerBrakeAngle = 50f, HesitateChance = 0.05f, HesitateDuration = 0.2f,
                UsesPrediction = true, SafetyMargin = 0.35f, ImpatienceChance = 0.1f, MaxWait = 6f,
                JumpTimingError = 0.3f, MissedJumpChance = 0.02f,
                DeathPenalty = 12f, DeathsBeforeAssist = 3,
                AbilityUse = 0.7f, DecisionInterval = 1.2f, PowerUpTargetRange = 20f, PowerUpDetourBudget = 0.8f, UseThreshold = 0.5f,
            },
        };

        /// <summary>Same tier, nudged ±<paramref name="variance"/> so a pack of same-tier bots doesn't move in lockstep.</summary>
        public BotSkill Varied(float variance)
        {
            float J(float v) => v * Random.Range(1f - variance, 1f + variance);
            var s = this;
            s.TurnSpeed        = J(TurnSpeed);
            s.AccelRate        = J(AccelRate);
            s.DecelRate        = J(DecelRate);
            s.CornerBrakeAngle = J(CornerBrakeAngle);
            s.SafetyMargin     = J(SafetyMargin);
            s.JumpTimingError  = J(JumpTimingError);
            s.DecisionInterval = J(DecisionInterval);
            return s;
        }
    }
}
