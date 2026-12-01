# Checkpoint 2 to 3 audit — 2026-10-31

## Ring and raised yellow base — 2026-11-02

Extended conditional movement to the spinner ring through an explicit BotHazardShape.AllowConditionalJump profile on the moving spinner_blade inside the RC spinner prefab. The third-party source prefab was not edited. Baked 856 triangles and assigned the stationary yellow base as RaisedSupport. Backup: Temp/spinner-before-conditional-ring-20261101-203940.prefab. The yellow surface is approximately .23 m higher than the surrounding ground (up to .28 m above sampled takeoff points).

The planner detects the raised base's lip, selects static support independently of the moving ring's current pose, and solves flight duration using the actual landing height. It tests the entire body against future ring poses and static colliders, including the base edge; landing/support colliders are no longer exempt from flight collision checks. A selected ring profile uses the same runtime walk/jump/wait decision as rotating logs, rather than waiting solely for ring alignment. No unconditional jump waypoint was added.

Validation: 51 conditional checks (including raised landing heights), 47 progress checks, 48 bounce checks and 21 pickup checks passed. Actual ring geometry: 320 character/lane/position/rotation samples, with 26 Jump, 10 Walk and 284 Wait decisions. Every character had at least one safe jump sample. Existing log sampling remains 40 Walk, 16 Jump, 16 Wait over 72 samples.

Targeted Unity Play Mode crossings after the normal countdown GO: Bolt crossed in 3.93 s and Bruno in 7.63 s. Each made two conditional jumps; each first landed on spinner (yellow base), then on land_001 beyond the ring. Both had zero deaths, zero forced recoveries and zero runtime errors. Bruno's report is Temp/ring-play-bruno.json. These are ring-local tests, not full checkpoint/race passes. An initial harness attempt before countdown GO was invalid because the normal input lock was still active; the harness now waits for GO and resets stuck counters before positioning the racer.

## Conditional rotating-log behavior (latest; supersedes fixed side jumps)

Removed SideLog_Takeoff fixed Jump actions from A and C and restored intermediate Walk points. Middle-route serialized waypoints were fingerprinted unchanged. Scene/prefab backup: Temp/before-conditional-log-20261031-142736.*.

BotRotatingLogPlanner now evaluates the log's predicted rotation while approaching. A clear walking window keeps normal walking. An imminent conflict can trigger a jump only when the full body trajectory, static clearance, landing support, and immediate post-landing window are clear. Unsafe approaches wait and recheck every .08 seconds without the ordinary gate's impatient timeout. Actual lateral speed and air acceleration are included, allowing jumps from rest. Jump steering keeps its committed heading; landing immediately requests a forward replan. Abilities are suppressed during these waits/jumps so they cannot invalidate the flight prediction.

BotHazardShape stores editor-baked collider vertices/triangles on the RC rotating_log prefab, so runtime code never reads a non-readable imported mesh. A spatial tree accelerates surface-distance and inside tests; BotMotionPredictor uses this geometry instead of the log's large world bounding box. Handled rotating logs bypass the old AlwaysBlocking gate heuristic and use the conditional planner. Other hazard types retain existing gate behavior.

Final verification: compile succeeded; 20 conditional checks, 47 progress checks, 48 bounce checks and 21 pickup checks passed. The conditional checks verify clear/unsafe/jumpable phases, angular direction changes at identical positions, acceleration from rest, missing landing ground, insufficient jump height, and baked shape agreement with an analytic collider. Actual level geometry was sampled at 72 position/rotation combinations: 40 Walk, 16 Jump, 16 Wait. Spatial-tree version averaged approximately 2.4–2.9 ms per decision in Editor measurements.

Play test of the post-mushroom region completed after 47.58 seconds with zero runtime errors. A/Blaze waited, made one LOG JUMP and crossed without deaths/recoveries. C/Lily crossed without jumping or recovery at its observed rotation. B/Bolt crossed after one forced recovery. Therefore this is evidence of conditional behavior and local traversal, not a clean full checkpoint/race pass. Report: Temp/conditional-log-play-check.json. Final follow-up changes tightened full-body sampling, guarded missing stats/no-log fixtures, suppressed abilities during the maneuver, and requested an immediate landing replan; these passed the final checks above.

## Recovery toward the next checkpoint (latest update)

Full replans that preserve progress now check all route lanes for a supported, capsule-clear approach toward the next checkpoint before falling back to the existing route recovery. Candidate points must be closer to that checkpoint, within the 15 m resume radius, no later than each lane's closest checkpoint approach, and no earlier in estimated route progress than the current edge's source. The score balances remaining checkpoint distance and approach distance. No unchecked nearest-node fallback was added to this selection. The new plan still executes its selected node's entry jump or wait. Respawn/reset replans retain their existing behavior.

Displacement while waiting, and being pushed past a stale rejoin target, now request recovery rather than suppressing off-route detection indefinitely. Existing jump, narrow-ground and missing-footing protections remain.

Validation: compilation succeeded; 47 progress checks and 21 pickup checks passed. Added coverage for elevated roots, alternate forward lanes around a wall, another floor, missing ground, and nodes beyond the unregistered checkpoint. Targeted Play Mode test set an old waypoint at (0.95,5.75,-48.45); after displacement the actual grounded racer was at (-5.40,6.22,-45.24). The real Plan method selected (0.20,4.52,-33.45), toward checkpoint 3, with CanWalk=true and checkpoint index unchanged at 2. Report: Temp/checkpoint-rejoin-play-check.json. This validates recovery selection, not a full checkpoint/race completion.

## Post-mushroom side jumps (latest update)

BotRoute_A now jumps from z=-50.70 to -46.95 over its rotating-log crossing. BotRoute_C jumps from (2.45,-41.70) to (0.20,-38.70) in x/z. Intermediate walking points inside these two jump spans were removed. Both takeoff points use radius .3 and laneWidth 0; landing points use radius .4 and laneWidth 0. BotRoute_B was verified unchanged by a serialized waypoint fingerprint before and after saving. Backup: Temp/DeathRunL1-before-side-jumps-20261031-141154.unity.

Both spans are 3.75 metres. All ten character/span reach checks passed with a 10% flight margin; takeoff and landing ground were checked. Targeted live trials confirmed the actual JUMP action and a grounded position beyond each landing z: Bruno on A and Lily on C. No runtime errors; report Temp/side-jump-play-check.json. The result covers one observed obstacle pose, not every rotation phase or a full checkpoint pass. Sideways displacement occurred during the A trial, so the test does not claim contact-free traversal.

The first targeted harness trial was invalid: teleport detection replanned away from the intended edges, and the initial airborne check could count knockback. The harness was corrected to synchronize last-frame position and require the brain's jump counter to increment before recording a flight. The subsequent trial used the actual authored side-jump edges (L0#120 and L2#142).

## Direct mushroom route and Bruno jump tuning (later update)

The three routes now share a direct jump from the approach island onto the near mushroom rim, followed by a walk across the cap to its automatic launch trigger. The intermediate platform landing and side hop were removed. The mushroom and supporting platform were not moved.

Bruno alone fell short of the direct jump's conservative reach check. Increased BrunoStats.maxJumpHeight (initial jump velocity) from 15.5 to 18.75. This is the shared character stat, affecting human Bruno as well as his bot. Rechecked all five character stats: the 3.676 m direct jump has at least 3.977 m estimated reach with a 10% flight margin, without a capsule-radius allowance. All 48 bounce checks passed.

Runtime trace confirmed Bruno landed directly on trampoline_002 twice, launched with force 30, and reached land_002 both times. On the first attempt he reached z=-16.62 with no deaths, forced recoveries or catch-up assists before a later stall. The observation was stopped after 53.67 seconds; no runtime errors occurred. The full checkpoint section is still unpassed. Trace: Temp/checkpoint-bounce-trace.json.

Latest bounded run: stopped after 43.41 seconds because one racer had no new forward progress for 30 seconds. No runtime errors. No racer reached checkpoint 3. Spike used one catch-up assist; this does not count as a clean pass. Detailed report: `Temp/checkpoint-2-to-3-after-early-launch.json`.

Fixed in this iteration: the mushroom can launch a racer while its route still points at an earlier approach jump. `OnBounceLaunch` previously recognized only the current or immediately following bounce edge. It now recognizes the first matching bounce ahead, stopping at waits or an unrelated bounce. The recorded flight now changes directly to the Bounce edge with its launch flag set. All 48 bounce checks passed, including early contact and rejection of unrelated pads and mandatory gate bypasses.

Remaining gameplay failure: repeated falls and lost progress near the rotating logs; the segment has not passed. The latest racers reached maximum z positions -33.99, -26.99, and -19.01 (the last with assist).

Further identified prediction limitation: both rotating logs use nonconvex MeshColliders (744 triangles each). `BotMotionPredictor.Clearance` falls back to their axis-aligned bounds. In the observed pose these bounds span about 25 metres in both horizontal axes. `AlwaysBlocking` then excludes samples judged permanently covered. This cannot distinguish a rotating arm from empty space within its swept bounds and is a likely contributor to poor timing. No fix to that geometry/prediction behavior was made in this iteration. Meshes report isReadable=false; any runtime mesh-distance solution must account for built-player access, rather than relying on the Editor allowing triangle reads.

Next validation: address precise rotating-log hazard geometry, retry checkpoint 2 to 3, require every racer to cross without assists, and only then advance to checkpoint 3 to finish.

## Swinging plank section (2026-11-02)

Fixed the checkpoint 3 swinging-plank traversal (z=2.55 through the exit island). The footing gate now detects the Jump beyond a coincident Wait/Jump pair, evaluates the actual receiving collider at the predicted landing time, and rejects missing or unreachable support. Arrival on a bound moving deck uses current support rather than its authored height. Footing gates require a precise takeoff position, recheck the window at departure, stop residual smoothed input/momentum, and commit full steering input when jumping.

The RC pendulum prefab now uses a continuous box collider matching the moving deck's mesh bounds, avoiding decorative slat bevel normals that tilted the controller backward. BotPlankMotion drives the existing configured one-sided cubic swing with its angle, duration and random startup delay; movement and rider pose are synchronized before character collision sweeps. DynamicPlatform rider rotation is opt-in on these rocking decks; other platforms retain their default orientation behavior. Third-party source files were not edited. All three routes bind 36 moving-support references in total and jump from the final plank at z=37.5 over the raised exit-island lip.

Final targeted local-host Play Mode results: Bruno crossed in 14.55 seconds and Spike in 16.93 seconds, five jumps each, zero deaths, zero forced recoveries and zero runtime errors. Reports: Temp/plank-pass-bruno-final.json and Temp/plank-pass-spike-final.json. These trials test this section with one active bot at a time, not the full race, all characters, all phases, or multiplayer crowd interactions. Earlier failed trials exposed the bevel, carry, gate drift and exit-lip problems and were not counted as passes.

Final Edit Mode checks: 19 plank, 5 platform lifecycle, 47 progress, 48 bounce, 21 pickup and 51 conditional-hazard checks passed (191 total). Unity compilation succeeded. Tools/BotPlankSetup.cs applies the prefab setup and waypoint bindings; Tools/BotPlankPlayChecks.cs reproduces the isolated trial after starting a local host via Tools/BotLocalPlayHost.cs and waiting for countdown GO. Editor left out of Play Mode with DeathRunL1 restored.

## Three routes on the downhill beam island (2026-11-02)

Separated the previously two-left/one-right waypoint layout into A=left (x=-6.25), B=middle (x=.95), C=right (x=8.25) on land_006 between z=40.8 and 74.55. Outer routes split by z=45.3 to clear the first beam's approach and stay inside the ground edges. Each route blends into its existing exit lane from z=67.05. Changed 99 waypoints in this section only; original heights were resampled against the island collider. Connecting chords were checked every .3m with .45m lateral margins for ground, walkable normal and height continuity. Added middle-route hazard waits before its upper and lower beams. Backups: Temp/before-three-final-routes-20261101-213454.unity (original layout) and Temp/before-three-final-routes-20261101-214107.unity (first iteration).

Initial trials exposed beam knockback and edge falls at some phases. The RC rotating_beam prefab now has a baked 704-triangle BotHazardShape, with existing conditional jump/wait handling enabled. No new runtime planner logic or third-party edits. The outer routes were moved inward and split earlier after the failed trials.

Final targeted Play Mode trials, one active Bruno at a time: left crossed in 12.05s, middle in 17.46s, right in 14.73s; each recorded zero deaths, forced recoveries and runtime errors. Middle geometry was unchanged by the final outer-lane revision. The observed hazard planner decisions were Walk/Wait; no conditional jumps were needed in these passing trials. Normal forward recovery and lane merges remained enabled, so this is not a strict test of remaining on one lane throughout. These results do not guarantee every rotation phase, character or crowd interaction. Reports and traces: Temp/final-island-left-pass.json, Temp/final-island-middle-pass.json, Temp/final-island-right-pass.json and corresponding *-trace.json. All 51 existing conditional-hazard checks passed. Editor left out of Play Mode.

Reproduce route edit: Tools/BotFinalRoutes.cs / BotFinalRoutes.Apply. Beam geometry bake: Tools/BotFinalBeamSetup.cs / BotFinalBeamSetup.Run. After starting the local Play Mode host and waiting for GO, Tools/BotFinalIslandPlayChecks.cs exposes Begin (left), BeginOther (middle), BeginRight (right).

## Ring lip waiting deadlock (2026-11-02)

Observed live Bruno stationary for minutes at (0.5399,6.5060,-16.3924), grounded on land_001 and waiting on L0 #163->164. The raised yellow base was .3349m ahead along his current diagonal heading. Before the fix, all 24 sampled ring angles returned Wait from that position, while stepping back .5m admitted safe jumps. The planner merged the static lip distance with the moving ring strike time, then rejected every jump if that merged time was under .15s.

BotRotatingLogPlanner now keeps the first moving strike time separate. A nearby fixed lip may proceed through the existing complete flight/body/landing validation, while imminent moving strikes still return Wait. No scene, route, obstacle geometry or character stats changed in this fix. Added regressions for a stopped bot .33m from a raised lip and for rejection when jump height is insufficient. All 53 conditional-hazard checks passed. The ring phase scan passed 320 samples: 10 Walk, 44 Jump, 266 Wait, with landing step height up to .2811m.

Targeted local-host Play Mode tests: Bruno started at the exact captured stalled position and crossed in 10.10s with two conditional jumps, zero deaths, forced recoveries or runtime errors (Temp/ring-stall-pass-1.json). A normal approach trial crossed in 6.84s with one conditional jump and the same zero-failure counts (Temp/ring-lip-fix-approach-pass.json). These are isolated one-bot tests, not a full race or crowd validation. Compilation succeeded; Editor left out of Play Mode, restoring its original edit scene. Tools/BotRingStallProbe.cs reproduces the paused phase diagnosis; Tools/BotRingStallPlayChecks.cs reproduces the exact-position trial.
