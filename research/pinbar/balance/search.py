"""Choose from a fixed menu on the current sample. Walk-forward runs never use later outcomes for selection."""
from engine import *
from itertools import product
from math import ceil
import json

CANDIDATES=list(product(OPEN, EXITS, LATER, ('2x32','3x32','5x32')))
WEIGHTS=np.array([3,1,1,1])/6
NAMES=['opening','exit','recovery','limit']
def rates(a,bonus=7,fee=1):
    # Completed daily results, one clustered unit per session.
    return ((a[:,:,:,0]-fee*a[:,:,:,1]+bonus*(a[:,:,:,0]>=7))*WEIGHTS[None,:,None]).sum(axis=1)

def complexity(cfg):
    op,ex,la,lim=cfg
    return int(op!='all')+int('_or_' in op)+int(not ex.isdigit() and ex!='runner')+int(la!='all')+int('_or_' in la)

def select(a,ix,bonus=7,fee=1,penalty=3,save=False):
    z=a[:,:,ix,:]
    samples=z[:,0]
    base=samples[:,:,0]
    active=(samples[:,:,1]>0).sum(axis=1)
    eligible=active>=ceil(len(ix)*.90)
    score=rates(z,bonus,fee).sum(axis=-1)
    size=np.array([complexity(c) for c in CANDIDATES])
    adj=score-size*penalty*len(ix)/30
    # Prefer shorter rules, then lower count limits in ties, then enumeration order.
    order=np.lexsort((np.arange(len(CANDIDATES)),[int(c[3][0]) for c in CANDIDATES],size,-np.round(adj,7),~eligible))
    if save:
        report=[]
        for i in order:
            r=stats(a[i,0])
            report.append(dict(**dict(zip(NAMES,CANDIDATES[i])),eligible=bool(eligible[i]),score=float(adj[i]),**r,
                f20=int(a[i,0,:20,0].sum()),l10=int(a[i,0,20:,0].sum()),
                through=int(a[i,1,:,0].sum()),entry1=int(a[i,2,:,0].sum()),exit3=int(a[i,3,:,0].sum())))
        write(D/'search.csv',report)
        print('eligible',eligible.sum(),'distinct base daily nets',len(set(r.tobytes() for r in base)))
        print('top',report[0])
    return int(order[0])
def main():
    p=Study('Z')
    a=np.array([[p.run(c,m) for m in TESTS.values()] for c in CANDIDATES],dtype=np.int16)
    np.save(HERE/'cache.npy',a)
    idx=np.arange(30)
    winner=select(a,idx,save=True)
    cfg=CANDIDATES[winner]
    (D/'choice.json').write_text(json.dumps(dict(zip(NAMES,cfg)),indent=2))
    records=[]
    for n in (10,15,20,25):
        i=select(a,idx[:n])
        row=dict(train=n,test_start=p.days[n],test_end=p.days[n+4],**dict(zip(NAMES,CANDIDATES[i])),
             **stats(a[i,0,n:n+5]),fixed7=int(a[CANDIDATES.index(('all','7','all','5x32')),0,n:n+5,0].sum()))
        records.append(row)
    write(D/'walk_forward.csv',records)
    sensitivity=[]
    for bonus,fee,penalty in product([0,3.5,7,14,28],[0,1],[0,3,7]):
        i=select(a,idx,bonus,fee,penalty)
        sensitivity.append(dict(goal_weight=bonus,fee=fee,penalty=penalty,**dict(zip(NAMES,CANDIDATES[i])),**stats(a[i,0])))
    write(D/'preferences.csv',sensitivity)
if __name__=='__main__':main()
