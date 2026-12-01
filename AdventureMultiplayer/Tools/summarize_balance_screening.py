"""Summarize a completed slot-rotated balance screening without prescribing buffs."""
import argparse,json,re,statistics,shutil
from pathlib import Path
from collections import defaultdict

def summarize(root):
 heats=[json.loads(f.read_text(encoding='utf-8-sig')) for f in sorted(root.glob('heat-*-summary.json'))]
 if len(heats)!=5 or any(h['status'] in ('running','interrupted') for h in heats):raise ValueError('Five completed heats required')
 rows=defaultdict(list)
 for h in heats:
  ordered=[]
  for b in h['bots']:
   s=b['snapshot']; match=re.search(r'FINISHED in ([\d.]+)s',b.get('finishEvent') or '')
   r=dict(heat=h['heat'],slot=b['slot'],finished=b['finished'],seconds=float(match[1]) if match else None,deaths=s['deaths'],recoveries=s['recoveries'],abilities=s.get('abilityActivations',''),win=False,status=h['status'])
   rows[b['character']].append(r)
   if r['seconds'] is not None:ordered.append(r)
  if ordered:min(ordered,key=lambda r:r['seconds'])['win']=True
  src=Path(h['diagnosticsPath']); dst=root/f"heat-{h['heat']}-actions.jsonl"
  if src.exists() and src.resolve()!=dst.resolve():shutil.copyfile(src,dst)
  if dst.exists():
   with dst.open(encoding='utf-8-sig') as f:
    for line in f:
     if line.strip():json.loads(line)
 totals={}
 for name,runs in rows.items():
  if sorted(r['slot'] for r in runs)!=[1,2,3]:raise ValueError('Every slot required for '+name)
  times=[r['seconds'] for r in runs if r['seconds'] is not None]
  clean=[r['seconds'] for r in runs if r['seconds'] is not None and not r['deaths'] and not r['recoveries']]
  totals[name]=dict(finishes=len(times),wins=sum(r['win'] for r in runs),average=statistics.mean(times) if times else None,fastest=min(times) if times else None,slowest=max(times) if times else None,median=statistics.median(times) if times else None,cleanMedian=statistics.median(clean) if clean else None,cleanFinishes=len(clean),deaths=sum(r['deaths'] for r in runs),recoveries=sum(r['recoveries'] for r in runs))
 result=dict(root=str(root),characters=totals,runs=dict(rows),errors=sum(len(h['errors']) for h in heats),loggingErrors=[h['loggingError'] for h in heats if h['loggingError']])
 (root/'screening-results.json').write_text(json.dumps(result,indent=2),encoding='utf-8')
 return result
if __name__=='__main__':
 p=argparse.ArgumentParser();p.add_argument('root',type=Path);args=p.parse_args();r=summarize(args.root);print(json.dumps(r['characters'],indent=2));print('Runtime errors:',r['errors'])
