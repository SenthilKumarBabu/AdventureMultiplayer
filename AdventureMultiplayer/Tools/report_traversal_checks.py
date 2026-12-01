"""Report the complete spinner/Spike section suite without implying full-race results."""
import json, sys
from pathlib import Path

root = Path(sys.argv[1])
r = json.loads((root/'results.json').read_text(encoding='utf-8-sig'))
assert r['status'] == 'completed' and len(r['results']) == 18
assert not r['errors'], r['errors']
for trace in root.glob('round-*.jsonl'):
    for line in trace.read_text(encoding='utf-8-sig').splitlines():
        if line.strip(): json.loads(line)
rows = r['results']
passed = sum(x['outcome'] == 'passed' for x in rows)
lines = ['# Spinner and landing checks', '',
         f'**{passed}/18 section checks passed.** These are obstacle-section tests, not full races.', '',
         '## Changes', '',
         '- Commit a spinner jump through landing before replanning. Advance crossed walking waypoints so the bot continues forward instead of returning to the takeoff route markers.',
         '- Let the dedicated spinner planner handle spinner-only walking gates. Ordinary ground-level window prediction no longer prevents a safe jump from being considered.',
         '- Check alternative jump landings against the upcoming walking route, rather than only the current short edge. Preserve unrelated authored jumps, bounces and moving-footing gates.',
         '- If the fixed hub blocks the jump, try a supported forward detour with body-clearance and predicted-hazard checks. Waiting for rotation cannot clear a fixed hub.',
         '- Retain the Spike moving-platform fixes: recheck actual support at takeoff, require clearance above the receiving deck, use predicted deck height for landing control, and preserve the route while supported below its authored height.', '',
         '## Measured results', '',
         '| Section | Character | Lane / spawn variant | Outcome | Seconds | Committed spinner jumps | Maximum backward distance after landing (m) | Deaths | Recoveries |',
         '|---|---|---:|---|---:|---:|---:|---:|---:|']
for x in rows:
    s = x['snapshot']
    lines.append(f"| {x['section']} | {s['character']} | {x['lane']} | {x['outcome']} | {x['seconds']:.2f} | {x['crossingJumps']} | {x['maxBackward']:.2f} | {s['deaths']} | {s['recoveries']} |")
lines += ['', '## Protocol and limits', '',
          'Real prefabs, normal controller physics, Medium difficulty and zero per-bot variance. Prediction stats are read after PlayerStats is ready and checked against actual jump velocity. Three Spike checkpoint-3 approaches, then all five characters through each of three spinner lanes. Sequential trials vary obstacle phase and seed; this is not an exhaustive phase sweep. No character stats changed.', '',
          'A trial fails on death, forced recovery, more than 0.75 m backward travel after a committed spinner jump lands, or a 60-second section timeout. Small backward motion below that threshold is recorded too. A recovery teleport is reported as recovery, not steering backtracking. The in-memory results deadline is 86400 seconds, so the gameplay 30-second post-winner DNF does not end a trial.', '',
          'Earlier development suites were stopped after exposing additional failures and are not included in this final pass count. The earlier full-race batches were also interrupted. No new full-race death total or character-balance conclusion is claimed here. Normal race recovery remains enabled.', '',
          '[Detailed results](results.json). Per-round action traces are in this folder.', '']
(root/'spinner-landing-report.md').write_text('\n'.join(lines), encoding='utf-8')
print(json.dumps(dict(passed=passed, starts=18, deaths=sum(x['snapshot']['deaths'] for x in rows),
                     recoveries=sum(x['snapshot']['recoveries'] for x in rows),
                     maximumBackward=max(x['maxBackward'] for x in rows), errors=r['errors'])))
