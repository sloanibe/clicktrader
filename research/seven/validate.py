"""Use validation for selection. Write down choices before any test replay."""
import json
import numpy as np
import pandas as pd
from engine import load, run, OUT, CACHE, log
from signals import Bank
from learned import predict,ml_signals
from search import POLICIES

def read(name):
    return json.loads(name.read_text())

def candidates():
    specs=read(CACHE/'specs.json')
    v=np.load(CACHE/'sweep.npz')['v']
    short=read(OUT/'shortlist.json')+read(OUT/'ml.json')
    already={(s['id'],s['pid']) for s in short}
    for i,j in zip(*np.where(v[:,:,1]==32)):
        if (i,j) not in already:
            short.append(dict(rule=specs[i],policy=POLICIES[j].tolist(),id=int(i),
                              pid=int(j),discovery=v[i,j].tolist()))
    return short

def stream(bank,ml,s):
    return bank.signal(s['rule']) if s['id']>=0 else ml[-1-s['id']]

def stats(df):
    goal=df.goal
    return dict(days=len(df),active=int((df.trades>0).sum()),hits=int((goal>=0).sum()),
             early=int(goal.between(0,28800).sum()),wins=int(df.wins.sum()),first=int((df['first']>0).sum()),
             trades=int(df.trades.sum()),net=int(df.net.sum()),worst=int(df.net.min()),low=int(df.low.min()))

def utility(x):
    # Score day by day. Upside above goal doesn't compensate for many failed days.
    return np.mean(x.net.clip(upper=7)+9*(x.goal>=0)+6*x.goal.between(0,28800)
                   -.25*x.trades+.06*x.low) + .05*x.low.min()

def forecasting(test=False):
    prev=load('discovery','validation') if test else load('discovery')
    target=load('test' if test else 'validation')
    both=load('discovery','validation','test') if test else load('discovery','validation')
    pred=predict(both,[(target.days[0],target.days[-1])])[:,len(prev.data):]
    return target,[s for r,s in ml_signals(pred)]

def validate():
    p,ml=forecasting()
    b=Bank(p)
    short=candidates()
    records=[]
    for idx,s in enumerate(short):
        sig=stream(b,ml,s)
        policy=s['policy']
        base=run(p,sig,policy)[0]
        stress=run(p,sig,policy,through=1)[0]
        delayed=run(p,sig,policy,delay=1)[0]
        # Unchanged target and stop for execution shocks. 1 tick trade-through
        # requires one more tick to fill a limit but credits no extra profit.
        u=.60*utility(base)+.25*utility(stress)+.15*utility(delayed)
        r=s['discovery']
        records.append(dict(index=idx,family=s['rule'][0],id=s['id'],pid=s['pid'],
            discovery_hits=int(r[1]),discovery_net=int(r[0]),**stats(base),
            stress_net=int(stress.net.sum()),delay_net=int(delayed.net.sum()),utility=u))
    table=pd.DataFrame(records).sort_values('utility',ascending=False)
    table.to_csv(OUT/'validation.csv',index=False)
    log('Validation passed',len(table),'candidates.',sum(table.net>0),'net positive.',
        'Median ticks',table.net.median(),'perfect',sum(table.hits==12))
    # Three separate comparisons plus the primary. Each time, take the best
    # robustness-weighted validation score meeting the same coverage floor.
    slots={'primary':table.family!='ML','perfect':table.discovery_hits==32,
           'pullback':table.family.isin(['drive','touch','swing']),
           'model':table.family=='ML'}
    lock={}
    for name,mask in slots.items():
        t=table[mask&(table.active>=9)]
        if t.empty: t=table[mask]
        i=int(t.iloc[0]['index'])
        lock[name]=short[i]
        log('Frozen',name,short[i]['rule'],short[i]['policy'])
    (OUT/'locked.json').write_text(json.dumps(lock,indent=1))
    print(table.head(10).to_string(index=False))
    print(table[table.discovery_hits==32].to_string(index=False))
if __name__=='__main__': validate()
