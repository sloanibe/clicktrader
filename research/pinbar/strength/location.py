"""How dependent is the EMA24 result on exact proximity and room?"""
from decision import *
def location(p):
    events,days=generate(p);b,_=get(p)
    rows=[]
    for r in events:
        i=r['i']; d=r['d']
        r['distance']=min(-extreme(z,-d)-d*z.slow for z in b[i-r['bars']:i+1])
        assert (r['distance']<=0)==(r['touch']=='24')
    for lo,hi in [(14,21),(17,24),(18,22),(18,24),(18,25),(19,24)]:
        for adx in (0,30,33,35,37):
            candidates=[r for r in events if lo<=r['room']<=hi and r['end_slope']>=0 and r['bars']<=6 and rules(r)['EMA wide'] and (not adx or (r['adx']>=adx and r['di']>0))]
            for dist in (None,-2,-1,0,1,2):
                raw=[r for r in candidates if dist is None or r['distance']<=dist]
                t=list(trades(raw))
                if lo==18 and hi==24 and adx==35 and dist==0:
                    for r in t:audit(b,r)
                m=metrics(t);h=metrics(t,'both')
                rows.append(dict(lo=lo,hi=hi,adx=adx,maximum_distance=dist,**m,stress=h['net']-h['n'] if not h['open'] else None))
    write(OUT/(p+'_location.csv'),rows)
if __name__=='__main__':
    for p in 'ZU':location(p)
