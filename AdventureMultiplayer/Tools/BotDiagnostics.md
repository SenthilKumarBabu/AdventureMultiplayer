# Watching bot decisions

Open **Tools > RC > Bot Diagnostics**, then start a host race in Play Mode.
Choose a bot on the left to see its current action, reason, controller state,
queued/held inputs, route, position, and recovery counters. **All bots** shows
the combined timeline. Search filters the history; **Heartbeats** includes
periodic samples when a decision has not changed. Turn off **Follow latest**
to inspect earlier entries. Click an event to copy its JSON details.

**Save full log** is on by default. Each Play Mode session writes a separate
JSONL recording under `Logs/Bots/`; **Show log file** locates it. The window
keeps a bounded recent history, while the disk recording retains the complete
session. **Clear view** only clears the displayed events. In Edit Mode,
**Open saved recording...** loads a previous session. Inspect the host Editor:
remote clients do not run the server's bot decisions.

For a visual view alongside the timeline, use **Tools > RC > Bot Cams > Show
All Bots** (Ctrl+Alt+B), or the selected bot's **Select / frame** button.

Crowd decisions appear as **Passing racer**, **Jumping past racer**, or
**Following racer**. Bots check both sides before committing to a passing
corridor. They can hop if the full trajectory, body clearance, ground and
landing are safe. Careful edges, take-offs and nearby hazards restrict passing
and hopping. When blocked, they slow/stop; the normal bounded stall recovery
still applies. These diagnostics are Editor-only and do not consume inputs.

Developer regression checks are kept in `Tools/BotDiagnosticsChecks.cs`,
`Tools/BotCrowdChecks.cs` and `Tools/BotCrowdPlayChecks.cs`. Copy the required
check scripts plus `Tools/BotLocalPlayHost.cs` into an Editor folder to run
their **Tools > RC > Diagnostics Checks** menus, and remove the temporary
copies afterward. Crowd Play uses a disposable floor and actual host-spawned
characters, then pauses; stop Play Mode to restore the scene.
