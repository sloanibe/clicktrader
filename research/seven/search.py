import json
import numpy as np
import pandas as pd
from engine import load, sweep, OUT, CACHE, log
from signals import Bank,rules

FIELDS='net hits early n first active worst low wins losses squares'.split()
# Brackets in chart ticks. Limit risk by restricting entry before each new trade.
POLICIES=np.array([(take,stop,cap,risk,cool,bars,mins)
    for take,stop in [(10,7),(10,10),(10,14),(10,21),(10,28),(14,10),(14,14),(14,21),
                      (21,10),(21,14),(21,21),(28,14),(28,21),(35,21),(0,10),(0,14),(0,21)]
    for cap,risk,cool,bars,mins in [(1,35,0,0,90),(1,35,0,0,270),(3,48,3,0,270),
        (5,63,10,0,270),(4,56,0,10,90),(4,56,0,0,90)]],dtype=np.int64)

def metrics(v,n):
    # Early completion and eventual completion are separate objectives.
    # Penalize risk, inactivity and trade count, reward positive expectancy.
    net,hits,early,num,first,active,worst,low,wins,losses,squares=np.moveaxis(v,-1,0)
    se=np.sqrt(np.maximum(0,squares/n-(net/n)**2)/n)
    return (net/n-.6*se+7*hits/n+5*early/n+2*active/n+.08*low+.04*worst-.35*num/n)

def explore():
    p=load('discovery')
    b=Bank(p)
    batch=[]
    specs=[]
    allv=[]
    seen=set()
    candidates=list(rules())
    log('Discovery.',len(candidates),'sampled signal specs x',len(POLICIES),'exit/time policies before deduplication')
    for idx,r in enumerate(candidates):
        s=b.signal(r)
        key=s.tobytes()
        if key not in seen and np.count_nonzero(s)>=12:
            batch.append(s)
            specs.append(r)
            seen.add(key)
        if len(batch)>=256 or idx==len(candidates)-1:
            if batch:
                v=sweep(p.data,p.bounds,np.stack(batch),POLICIES)
                allv.append(v.astype(np.float32))
            batch.clear()
        if (idx+1)%1800==0:
            log('Processed',r[0],idx+1,'specs.',len(specs),'unique non-sparse streams so far.')
    v=np.concatenate(allv)
    score=metrics(v,len(p.days))
    log('Replayed',score.size,'configurations on',len(p.days),'discovery sessions.')
    np.savez_compressed(CACHE/'sweep.npz',v=v,score=score)
    (CACHE/'specs.json').write_text(json.dumps(specs))
    # Selection before validation. Require sufficient breadth and shortlist diverse
    # daily behaviors instead of every tiny variation of the winning entry.
    shortlist=[]
    summary=[]
    families=np.array([r[0] for r in specs])
    for f in np.unique(families):
        ids=np.where(families==f)[0]
        z=v[ids]
        ok=z[:,:,5]>=22
        scores=np.where(ok,score[ids],-np.inf)
        found=set()
        for pos in np.argsort(-scores.ravel())[:4000]:
            ii,j=divmod(int(pos),len(POLICIES))
            if not np.isfinite(scores[ii,j]): break
            i=int(ids[ii])
            sig=b.signal(specs[i])
            # Reject lookalikes with the same first-trade sequence.
            first=tuple(next((int(t)*int(sig[t]) for t in range(st,cut) if sig[t]),0) for st,cut,end in p.bounds)
            if first in found: continue
            found.add(first)
            shortlist.append(dict(rule=specs[i],policy=POLICIES[j].tolist(),id=i,pid=j,
                                  discovery=v[i,j].tolist(),score=float(score[i,j])))
            if len(found)>=12: break
        summary.append(dict(family=f,replays=int(ok.size),active22=int(ok.sum()),
            positive=int(((z[:,:,0]>0)&ok).sum()),max_hits=int(z[:,:,1].max()),
            max_profitable_hits=int(np.where(z[:,:,0]>0,z[:,:,1],0).max())))
    pd.DataFrame(summary).to_csv(OUT/'families.csv',index=False)
    (OUT/'shortlist.json').write_text(json.dumps(shortlist,indent=1))
    log('Shortlisted',len(shortlist),'pairs. Best daily completion',int(v[:,:,1].max()),'of',len(p.days))
if __name__=='__main__': explore()
