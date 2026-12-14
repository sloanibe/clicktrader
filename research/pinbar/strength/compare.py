"""Predefined simple trend rules and target bands. Compare whole-date replays."""
from universe import *
from collections import defaultdict
import json
def rules(r):
    a,s,g=r['a8'],r['a24'],r['gap']
    ref=a>=40 and s>=45 and g>=8
    adx=r['adx'];fwd=r['di']>0
    return {
        'order only':True,
        'EMA reference':ref,
        'EMA loose':a>=30 and s>=30 and g>=6,
        'EMA steep':a>=50 and s>=55 and g>=10,
        'EMA wide':ref and g>=12,
        'EMA24 rising':s>=45,
        'EMA16 rising':r['a16']>=45,
        'EMA50 rising':r['a50']>=30,
        'ADX20':fwd and adx>=20,
        'ADX25':fwd and adx>=25,
        'ADX30':fwd and adx>=30,
        'ADX35':fwd and adx>=35,
        'ADX25 rising':fwd and adx>=25 and r['adx_rising'],
        'EMA + ADX25':ref and fwd and adx>=25,
        'EMA + ADX35':ref and fwd and adx>=35,
        'EMA + 50':ref and r['a50']>=30,
        'Efficiency8':r['eff8']>=0.5,
        'Efficiency12':r['eff12']>=0.4,
        'Efficiency20':r['eff20']>=0.3,
        'EMA + efficiency':ref and r['eff12']>=0.4,
        'EMA + breakout':ref and r['new_by']>=8,
    }
BANDS=[(9,13),(10,16),(12,18),(14,18),(14,21),(16,21),(18,24),(22,30),(12,24)]
BARS={'3-4':(3,4),'2-6':(2,6)}
DEFAULT=('EMA reference',14,21,'3-4')
def key(c):return '%s | %d-%d | %s'%c
def pool(events):
    candidates=defaultdict(list)
    for r in events:
        if r['end_slope']<0:continue
        compatible=[(lo,hi,k) for lo,hi in BANDS if lo<=r['room']<=hi for k,(a,b) in BARS.items() if a<=r['bars']<=b]
        for name,yes in rules(r).items():
            if yes:
                for t in compatible:candidates[(name,*t)].append(r)
    return {c:candidates[c] for c in [(name,lo,hi,k) for name in rules(events[0]) for lo,hi in BANDS for k in BARS]}
def trades(candidates,policy='first',fill='base'):
    day=None
    for r in candidates:
        if policy in ('am','am_plan') and r['time']>='08:00':continue
        if day!=r['day']:day=r['day'];n=net=0;busy=-1
        if r['i']<busy:continue
        if policy in ('first','am') and n:continue
        if policy in ('plan','am_plan') and (n>=3 or net>=7 or net-r['room']-2< -32):continue
        busy=r[fill+'_exit'] or 1e10
        n+=1
        pnl=r[fill+'_net']
        net+=pnl or 0
        yield r
def metrics(rows,fill='base'):
    a=[r[fill+'_net'] for r in rows if r[fill+'_net']!=None]
    equity=np.cumsum([0]+a)
    day=defaultdict(int)
    for r in rows:day[r['day']]+=r[fill+'_net'] or 0
    wins=sum(v>0 for v in a);losses=len(a)-wins
    return dict(active=len(day),n=len(rows),open=len(rows)-len(a),wins=wins,losses=losses,
                wr=round(wins*100/len(a),2) if a else None,net=sum(a),extra=sum(a)-len(a),
                avg=round(sum(a)/len(a),3) if a else None,goal=sum(x>=7 for x in day.values()),worst=min(day.values(),default=0),
                dd=int(max(np.maximum.accumulate(equity)-equity)))
def pairs(g,days):
    # First qualifying setup per calendar day. On a partially observed entry, apply a stop for the ranking only.
    raw={r['day']:r for r in trades(g)}
    a=[]
    for d in days:
        r=raw.get(d)
        if not r:a.append([0]*6);continue
        def net(f):
            v=r[f+'_net']
            return v if v!=None else -r['room']-2
        a.append([1,int(net('base')>0),net('base'),net('entry'),net('through'),net('both')-1])
    return np.array(a)
def ranking(matrix,slots):
    active,w,normal,late,thr,stress=matrix[:,slots,:].sum(axis=1).T
    # Prefer frequent, profitable entries after a one tick cost reserve. Reward wins modestly.
    score=(normal*2+late+thr)/4 - active + 4*(2*w-active) - 2*(len(slots)-active)
    return np.where(active>=.70*len(slots),score,-np.inf)
def compare(p):
    ev,days=generate(p)
    grid=pool(ev)
    n=20 if p=='Z' else 16
    a=np.array([pairs(g,days) for g in grid.values()])
    score=ranking(a,np.arange(n))
    rows=[]
    for j,(c,g) in enumerate(grid.items()):
        for policy in ['first','am','plan','am_plan','all']:
            t=list(trades(g,policy));m=metrics(t)
            alternate={}
            for f in ['entry','through','both']:
                h=metrics(list(trades(g,policy,f)),f)
                alternate[f]=h['net']-(h['n']-h['open'] if f=='both' else 0)
                alternate[f+'_open']=h['open']
            cut=days[n]
            train=metrics([r for r in t if r['day']<cut])
            test=metrics([r for r in t if r['day']>=cut])
            rows.append(dict(name=key(c),trend=c[0],lo=c[1],hi=c[2],bars=c[3],policy=policy,
                 **m,**alternate,train=train['net'],test=test['net'],train_n=train['n'],test_n=test['n'],
                 early_score=score[j] if policy=='first' else ''))
    write(OUT/(p+'_comparison.csv'),rows)
    options=list(grid)
    folds=[]
    for end in range(10,len(days),5):
        trained=ranking(a,np.arange(end))
        chosen=int(np.argmax(trained))
        for label,k in [('selected',chosen),('reference',options.index(DEFAULT))]:
            stats=metrics([r for r in trades(grid[options[k]]) if r['day'] in days[end:end+5]])
            folds.append(dict(start=days[end],until=days[end:end+5][-1],kind=label,rule=key(options[k]),**stats))
    write(OUT/(p+'_walk.csv'),folds)
    print(p,'training choice',key(options[int(np.argmax(score))]),'distinct first-trade paths',len(set(tuple(v[:,2]) for v in a)))
    return rows,grid,days
if __name__=='__main__':
    for panel in 'ZU':compare(panel)
