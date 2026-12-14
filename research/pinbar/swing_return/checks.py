"""Robustness checks. Compare identical signals before applying daily constraints."""
from replay import *

def check(panel):
    b,days=get(panel)
    pool=[r for r in signals(b,days) if r['bars'] in (3,4) and r['room']>=9]
    samples=[]
    for r in pool:
        row=dict(**r)
        for mode in ['chart','net','fixed','structure']:
            reward,stop=bracket(r,mode)
            j,pnl,why=resolve(b,r,reward,stop)
            row.update({mode+'_pnl':pnl,mode+'_result':why})
        samples.append(row)
    write(OUT/(panel+'_independent.csv'),samples)
    stats=[]
    for n in (3,4):
        group=[s for s in samples if s['bars']==n]
        print(panel,n,len(group),Counter(s['retraced'] for s in group),
              '24holds',sum(s['clear24'] for s in group),'8holds',sum(s['end_fast']>0 for s in group))
        for mode in ['net','chart','fixed','structure']:
            p=[s[mode+'_pnl'] for s in group if s[mode+'_pnl'] is not None]
            print(mode,len(p),sum(x>0 for x in p),sum(p),round(sum(p)/len(p),2))
        for name,f in [('standard',lambda r:True),('max16',lambda r:r['room']<=18),
                       ('outside',lambda r:r['room']-4>r['retraced']),
                       ('24 holds',lambda r:r['clear24']),
                       ('24 slope',lambda r:r['end_slow']>=45 and r['end_sep']>=10),
                       ('8 and 24 slope',lambda r:r['end_fast']>0 and r['end_slow']>=45 and r['end_sep']>=10),
                       ('minimum depth',lambda r:r['depth']>=18),
                       ('close above/below 8',lambda r:r['closes8']),
                       ('24 holds and 8 reclaimed',lambda r:r['clear24'] and r['closes8']),
                       ('clearance',lambda r:r['clearance']>=10)]:
            rule=lambda r:r['bars']==n and f(r)
            m,tr,daily=run(b,days,pool,rule)
            risks=[t['stop_move']+2 for t in tr]
            stress=run(b,days,pool,rule,cost=3)[0]
            v=dict(bars=n,rule=name,**m,last=m['net']-m['early'],risk=median(risks) if risks else '',
                   beyond=sum(t['stop_move']>t['retraced'] for t in tr),extra=stress['net'],unresolved_extra=stress['unknown'])
            print(*v.values())
            stats.append(v)
    write(OUT/(panel+'_checks.csv'),stats)
if __name__=='__main__':
    for p in 'ZU':check(p)
