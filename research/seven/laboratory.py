"""Post-test, explicitly in-sample ceiling experiment. Does any simple rule fit every morning?"""
import json
import numpy as np
import pandas as pd
from engine import load,sweep,run,OUT,CACHE,log
from signals import Bank
from validate import read
from search import POLICIES
from alternative import alternative_signals

def extend():
    # More choices for risk after one or two losses, without ever changing size.
    # Cap planned loss at 63. Recovery target is the remaining deficit, max 42 gross.
    return np.array([[0,sl,6,budget,pause,0,270]
                     for sl in [7,9,11,12,13,14,15,16,17,18,19,20,21,22,23,24,25,26,27,28]
                     for budget in [min(63,2*(sl+3)),63]
                     for pause in [0,1,3,6,12,24,48] if budget>0])
def matrices(p,specs,policies):
    b=Bank(p)
    other={tuple(k):s for k,s in alternative_signals(p)}
    for offset in range(0,len(specs),256):
        signals=[other[tuple(s)] if s[0] in ('range','vote','regime') else b.signal(s)
                 for s in specs[offset:offset+256]]
        yield offset, sweep(p.data,p.bounds,np.stack(signals),policies)

def experiment():
    log('Post-test exploration only. No selection here counts as independent evidence.')
    p=load('discovery','validation','test')
    specs=read(CACHE/'specs.json')+[k for k,v in alternative_signals(p)]
    policies=np.unique(np.vstack([POLICIES,extend()]),axis=0)
    total=len(specs)*len(policies)
    log('Full-sample search.',total,'cases on all 58 sessions.')
    hist=np.zeros((len(policies),59),dtype=int)
    best=[]
    for offset,v in matrices(p,specs,policies):
        hits=v[:,:,1]
        np.add.at(hist,(np.arange(len(policies))[None,:],hits.astype(int)),1)
        # By construction count only profitable variants. Rank by hits, then time and risk.
        score=np.where(v[:,:,0]>0,10000*hits+100*v[:,:,2]+v[:,:,7]-.01*v[:,:,3],-np.inf)
        for i,j in zip(*np.where((hits>=56)&(v[:,:,0]>0))):
            best.append((score[i,j],int(i+offset),int(j),v[i,j].tolist()))
        if offset%4096==0:
            log('Post-test batch',offset,'highest completions so far',int(np.where(hist)[1].max()))
    best.sort(reverse=True)
    top=[dict(rule=specs[i],policy=policies[j].tolist(),hits=int(v[1]),early=int(v[2]),net=int(v[0]),low=int(v[7]),trades=int(v[3]))
         for score,i,j,v in best]
    (OUT/'in_sample.json').write_text(json.dumps(top[:100],indent=1))
    pd.DataFrame(np.column_stack([policies,hist]),columns='tp sl cap risk cool exitbars mins'.split()+[str(i) for i in range(59)]).to_csv(OUT/'in_sample_counts.csv',index=False)
    log('In sample only.',total,'configs.',hist.sum(axis=0)[56:].tolist(),'at 56, 57 and 58 days.')
    print(top[:4])
if __name__=='__main__': experiment()
