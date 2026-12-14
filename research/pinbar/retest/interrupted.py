"""Keep a fresh extreme fixed across a single failed bounce. Evaluate only at a closed bar."""
from analyze import *
def broken(b,days):
    candidates=[]
    for start in events(b,days):
        # This is the first bounce. Work forward only if there can still be another leg.
        i=start['i'];d=start['d'];pivot=int(4*d*start['origin'])
        if not start['fresh'] or start['bars']>=6:continue
        first_tip=int(4*d*start['tip'])
        # A reversal bar may extend the first leg. Require a second leg in the pullback direction.
        tip=10**9
        for k in range(i+1,i+2+6-start['bars']):
            if k>=len(b):break
            z=b[k]
            if z.time[:10]!=start['day'] or not regular(z) or not valid(z) or not 0<=z.ms-b[k-1].ms<=900000:break
            if d*(z.fast-z.slow)<=0 or extreme(z,d)>=pivot:break
            tip=min(tip,-extreme(z,-d))
            if z.c==z.o:break
            if (z.c-z.o)*d<0:continue
            total=start['bars']+k-i-1
            if k==i+1 or not 3<=total<=6:break
            room=pivot-d*z.c
            if room<4:break
            event=dict(day=start['day'],time=z.time[11:],side=start['side'],d=d,i=k,bars=total,
                leg1=start['bars'],leg2=k-i-1,first_i=i,first_time=start['time'],first_entry=start['entry'],
                first_room=start['room'],first_slope1=start['slope1'],first_slope3=start['slope3'],
                origin=start['origin'],entry=z.c/4,room=room,stop=(z.c-room*d)/4,depth=pivot-min(tip,first_tip),
                first_tip=first_tip*d/4,last_tip=tip*d/4,extra_depth=first_tip-tip,anchor=start['anchor'],
                angle8=start['angle8'],angle24=start['angle24'],pre_gap=start['pre_gap'],margin=start['margin'],
                slope1=sl(b,k,d,1,'slow'),slope3=sl(b,k,d,3,'slow'),slope5=sl(b,k,d,5,'slow'),
                gap=d*(z.fast-z.slow),ema24=z.slow/4,ema8=z.fast/4,
                touch24=any(-extreme(v,-d)<=d*v.slow for v in b[i-start['bars']:k+1]))
            event.update(track(b,event))
            candidates.append(event)
            break
    return candidates

def main_broken(panel):
    b,days=get(panel)
    other=broken(b,days)
    straight=[r for r in events(b,days) if r['fresh'] and 3<=r['bars']<=6]
    for r in straight:r.update(track(b,r))
    report=[]
    for slope in (3,1,5):
        for cap in (21,30):
            asc=lambda r:r['slope'+str(slope)]>=0
            initial=[r for r in straight if asc(r) and 14<=r['room']<=cap]
            existing={r['i'] for r in initial}
            extras=[r for r in other if asc(r) and 14<=r['room']<=cap and r['first_i'] not in existing and r['i'] not in existing]
            assert len(extras)==len({r['i'] for r in extras})
            deeper=[r for r in extras if r['extra_depth']>=1]
            if slope==3 and cap==21:
                for v in deeper:
                    j=v['i'];i=v['first_i'];h=i-v['leg1']
                    assert v['origin']==(max(b[h-1].h,b[h].h) if v['d']==1 else min(b[h-1].l,b[h].l))/4
                    assert v['d']*(b[j].slow-b[j-3].slow)>=0 and abs(v['entry']-v['stop'])==abs(v['entry']-v['origin'])
                    assert (v['d']*(v['first_tip']-v['last_tip']))>0
                    assert all(v['d']*(q.fast-q.slow)>0 for q in b[h-1:j+1])
                write(OUT/(panel+'_interrupted.csv'),deeper)
            combined=sorted(initial+deeper,key=lambda r:r['i'])
            for name,g in [('straight',initial),('interrupted',extras),('deeper',deeper),
                    ('second leg shallower or equal',[r for r in extras if r['extra_depth']<=0]),
                    ('deeper with 24 touch',[r for r in deeper if r['touch24']]),
                    ('deeper with 3-4 counter bars',[r for r in deeper if r['bars']<=4]),
                    ('deeper with 5-6 counter bars',[r for r in deeper if r['bars']>=5]),
                    ('deeper morning',[r for r in deeper if r['time']<'08:00']),
                    ('deeper first',[*{r['day']:r for r in reversed(deeper)}.values()]),
                    ('combined',sequential(combined)),('combined first',[*{r['day']:r for r in reversed(combined)}.values()]),
                    ('combined limits',sequential(combined,True))]:
                m=stat(g)
                report.append(dict(slope=slope,cap=cap,rule=name,**m))
                if (slope==3 and cap==21) or name=='deeper':
                    print(panel,slope,cap,name,*[m[k] for k in ['n','touched','after_stop','wins','losses','open','win_pct','ticks']])
    write(OUT/(panel+'_legs.csv'),report)
if __name__=='__main__':
    for panel in 'ZU':main_broken(panel)
