"""Validate and report the three complete heats containing Spike."""
import json, re, shutil, statistics, sys
from pathlib import Path

root = Path(sys.argv[1])
baseline = Path('Logs/Bots/balance-full-DeathRunL1-20261113-232842Z')
heats = [json.loads(p.read_text(encoding='utf-8-sig')) for p in sorted(root.glob('heat-*-summary.json'))]
assert [h['heat'] for h in heats] == [3, 4, 5], 'Three Spike heats required'
rows, deaths, errors = [], [], []
for h in heats:
    assert h['status'] == 'all bots finished' and h['resultsWindowSeconds'] == 86400, h['status']
    assert not h['loggingError'], h['loggingError']
    errors.extend(h['errors'])
    timeline = (root / f"heat-{h['heat']}-timeline.txt").read_text(encoding='utf-8-sig')
    assert 'marked DNF after timeout' not in timeline and 'Results timeout — showing results' not in timeline
    for b in h['bots']:
        assert b['completionKind'] == 'completed' and b['finishSeconds'] is not None
        assert re.search(r'FINISHED in ([\d.]+)s', b['finishEvent'])
        s = b['snapshot']
        rows.append(dict(heat=h['heat'], character=b['character'], slot=b['slot'], seconds=b['finishSeconds'], deaths=s['deaths'], recoveries=s['recoveries']))
        stats = f"heat-{h['heat']}-{b['character']}-stats.json"
        assert json.loads((root/stats).read_text(encoding='utf-8-sig')) == json.loads((baseline/stats).read_text(encoding='utf-8-sig')), stats
    for line in timeline.splitlines():
        if 'SpikeBot' in line and ' DIED (' in line:
            m = re.search(r'at \(([-\d.]+), ([-\d.]+), ([-\d.]+)\)', line)
            deaths.append(dict(heat=h['heat'], position=[float(v) for v in m.groups()], event=line))
    src = Path(h['diagnosticsPath'])
    dst = root/f"heat-{h['heat']}-actions.jsonl"
    if src.exists(): shutil.copyfile(src, dst)
    assert dst.exists(), 'Action recording missing'
    for line in dst.read_text(encoding='utf-8-sig').splitlines():
        if line.strip(): json.loads(line)
spike = [r for r in rows if r['character'] == 'Spike']
assert sorted(r['slot'] for r in spike) == [1, 2, 3]
assert len(deaths) == sum(r['deaths'] for r in spike)
result = dict(starts=len(rows), finishes=len(rows), spikeStarts=3, spikeFinishes=3,
              spikeDeaths=sum(r['deaths'] for r in spike), spikeRecoveries=sum(r['recoveries'] for r in spike),
              spikeAverage=statistics.mean(r['seconds'] for r in spike),
              spikeDeathsAfterCheckpoint3=sum(d['position'][2] > 0 for d in deaths),
              errors=errors, statSnapshotsMatch=True, timeoutDNFEvents=0, rows=rows, deathEvents=deaths)
(root/'spike-results.json').write_text(json.dumps(result, indent=2), encoding='utf-8')
lines = ['# Spike moving-platform validation', '',
         f"All **{len(rows)}/{len(rows)}** bots finished across heats 3–5. Spike finished **3/3**. The 30-second post-winner DNF rule was disabled in memory; no saved gameplay timeout was changed.", '',
         '| Spike metric | Previous full run | After fix |', '|---|---:|---:|',
         f"| Deaths | 14 | {result['spikeDeaths']} |",
         f"| Deaths after checkpoint 3 (Z > 0) | 13 | {result['spikeDeathsAfterCheckpoint3']} |",
         f"| Forced recoveries | 6 | {result['spikeRecoveries']} |",
         f"| Average actual finish | 193.1 s | {result['spikeAverage']:.1f} s |", '',
         '## Changes', '',
         '- Recheck the receiving moving deck at actual takeoff height, with 0.6 m clearance before descending onto its top.',
         '- Use predicted deck height when controlling short-jump landings, including braking horizontal momentum.',
         '- Do not treat a supporting deck swinging below its authored route height as falling off the route; defer routine replanning while riding a platform.', '',
         'All nine captured stat snapshots match the previous full test. No character stats were changed.', '',
         '## Every full-race start', '', '| Heat | Character | Slot | Finish (s) | Deaths | Recoveries |', '|---|---|---|---:|---:|---:|']
for r in rows:
    lines.append(f"| {r['heat']} | {r['character']} | {r['slot']} | {r['seconds']:.1f} | {r['deaths']} | {r['recoveries']} |")
lines += ['', '## Validation and limits', '',
          f"Runtime errors: {len(errors)}. Logging errors: 0. Timeout DNF events: 0. Action recordings parsed successfully.", '',
          'Three Spike starts, one per bot slot, normal spawning, Medium difficulty, zero skill variance, normal deaths and recovery. Same heat identifiers and seed schedule as the previous full run. Recovery remains enabled: these are assisted race timings. Three runs on one level do not prove death-free traversal or character balance. Other characters have fewer starts in this focused test; their averages should not be ranked as a balance update.', '',
          'Six isolated section checks passed before the additional replan fix: three Spike checkpoint-3 approaches and three Bruno spinner lanes, zero deaths or forced recoveries. The initial development batch was stopped when its full-race logs exposed the separate replan case; it is not a completed balance test.', '',
          '## Spike death events', '']
lines += [d['event'] for d in deaths] or ['None.']
lines += ['', '[Machine-readable results](spike-results.json)', '[Previous full-run baseline](../balance-full-DeathRunL1-20261113-232842Z/full-race-report.md)', '']
(root/'spike-fix-report.md').write_text('\n'.join(lines), encoding='utf-8')
print(json.dumps(result, indent=2))
