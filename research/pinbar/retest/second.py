"""Check exactly the next trend-colored candle, including an actual cross back over the slow EMA."""
from analyze import *
from delay import reconsider

def exact(panel):
    b,days=get(panel)
    raw=list(events(b,days))
    supply=[r for r in raw if r['fresh'] and 3<=r['bars']<=6 and r['room']>=14 and r['slope1']<0]
    audit=[];data=[];kept=[]
    for r in supply:
        reason,event=reconsider(b,r,1)
        i=r['i'];d=r['d']
        if event is not None:
            j=event['i']
            if any(d*(v.c-v.o)>0 for v in b[i+1:j]):reason='later than second'
            elif d*(b[j-1].c-b[j-1].slow)>0:reason='already through'
            elif event['room']<14:reason='too close'
            elif event['room']>21:reason='too far'
            else:
                reason='accepted'
                assert d*(b[i].c-b[i].slow)<0 and d*(b[j].c-b[j].slow)>0
                assert d*(b[j].fast-b[j].slow)>0 and d*(b[j].c-b[j].o)>0
                assert event['origin']==r['origin'] and abs(event['stop']-event['entry'])==abs(event['origin']-event['entry'])
                assert d*(b[j].slow-b[j-1].slow)>0
                assert all(d*(b[x].fast-b[x].slow)>0 and extreme(b[x],d)<4*d*r['origin'] for x in range(i+1,j+1))
                if event['pnl'] is not None:
                    k=event['exit_index']
                    assert all(v.l>min(event['origin'],event['stop'])*4 and v.h<max(event['origin'],event['stop'])*4 for v in b[j+1:k])
                    assert (extreme(b[k],d)>=4*d*event['origin'])==(event['status']=='target')
                event.update(initial_time=r['time'],initial_i=i,initial_room=r['room'],initial_price=r['entry'],
                             slow_at_first=b[i].slow/4,slow_at_entry=b[j].slow/4,pre_sep=r['pre_gap'],
                             first_slope3=r['slope3'],second_slope3=sl(b,j,d,3,'slow'),
                             stop_on_first=r['stop'],first_outcome=track(b,r)['pnl'])
                kept.append(event)
        audit.append(dict(day=r['day'],initial_time=r['time'],side=r['side'],bars=r['bars'],origin=r['origin'],
                          price=r['entry'],room=r['room'],status=reason))
    write(OUT/(panel+'_second_candidates.csv'),audit)
    write(OUT/(panel+'_second.csv'),kept)
    for name,q in [('3-4',[r for r in kept if r['bars']<=4]),('5-6',[r for r in kept if r['bars']>=5]),
                   ('3-6',kept),('3-6 with older stop budget',[r for r in kept if r['initial_room']<=30]),
                   ('3-6 same initial band',[r for r in kept if r['initial_room']<=21]),
                   ('3-6 early',[r for r in kept if r['time']<'08:00']),
                   ('3-6 three bar slope also turns',[r for r in kept if r['first_slope3']<0 and r['second_slope3']>0])]:
        print(panel,name,len(q),sum(r['retest'] for r in q),sum(r['status']=='target' for r in q),sum(r['pnl'] or 0 for r in q))
        data.append(dict(setup=name,**stat(q)))
    write(OUT/(panel+'_second_summary.csv'),data)
    print(Counter(r['status'] for r in audit))
if __name__=='__main__':
    for panel in 'ZU':exact(panel)
