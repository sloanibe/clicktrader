from decision import *
from analyze import track
from delay import reconsider
from interrupted import broken
def extra(p):
    ev,days=generate(p)
    b,_=get(p)
    mixed=broken(b,days)
    bytime={(v.time[0:10],v.time[11:]):i for i,v in enumerate(b)}
    adx,di=adx14(*[np.array([getattr(v,f) for v in b],float) for f in ('h','l','c')])
    out=[];tickets=[]
    for kind in ['EMA plus ADX','EMA only','ADX only']:
        def qualify(r):
            if kind!='ADX only' and (r['a8']<40 or r['a24']<45 or r['gap']<12):return False
            if kind!='EMA only' and (r['adx']<35 or r['di']<=0):return False
            return r['bars']<=6
        common=[r for r in ev if qualify(r)]
        basic=[r for r in common if 18<=r['room']<=24 and r['end_slope']>=0]
        present={r['i'] for r in basic}
        def event(i,d,origin):
            v=b[i];room=round(d*(origin*4-v.c))
            row=dict(i=i,day=v.time[:10],time=v.time[11:],room=room,d=d,entry=v.c/4,target=origin,stop=(v.c-room*d)/4)
            for lab,kwargs in [('base',{}),('entry',dict(entry_slip=1)),('both',dict(entry_slip=1,through=1))]:
                row[lab+'_exit'],row[lab+'_net']=settle(b,i,d,room,**kwargs)
            return row
        extra=[]
        for r in common:
            if r['end_slope']>=0 or r['room']<18:continue
            start=dict(r,tip=r['target']-r['d']*r['depth']/4,origin=r['target'],slope3=r['end_slope'])
            why,q=reconsider(b,start,3)
            if q and 18<=q['room']<=24 and q['i'] not in present:extra.append(event(q['i'],r['d'],r['target']))
        legs=[]
        for r in mixed:
            if r['extra_depth']<1 or r['slope3']<0 or r['i'] in present or r['first_i'] in present or not 18<=r['room']<=24:continue
            j=bytime[r['day'],r['anchor']]
            if qualify(dict(a8=r['angle8'],a24=r['angle24'],gap=r['pre_gap'],adx=adx[j],di=di[j]*r['d'],bars=r['bars'])):
                legs.append(event(r['i'],r['d'],r['origin']))
        groups={'standard':basic,'touch24':[r for r in basic if r['touch']=='24'],
            'near8':[r for r in basic if r['touch']=='8'],'delayed additions':extra,
            'interrupted additions':legs,'include delay':sorted(basic+extra,key=lambda r:r['i']),
            'include interruption':sorted(basic+legs,key=lambda r:r['i']),
            'slope1':[r for r in common if 18<=r['room']<=24 and r['end1']>=0],
            'slope5':[r for r in common if 18<=r['room']<=24 and r['end5']>=0]}
        for name,g in groups.items():
            for policy in ['first','all','am']:
                t=list(trades(g,policy));m=metrics(t)
                worse=metrics(list(trades(g,policy,'entry')),'entry')
                out.append(dict(trend=kind,variant=name,policy=policy,**m,entry=worse['net'] if not worse['open'] else None))
                if name=='touch24' and policy=='first':tickets.extend(dict(name=kind+' touch24',**r) for r in t)
    write(OUT/(p+'_variants.csv'),out)
    write(OUT/(p+'_touch.csv'),tickets)
if __name__=='__main__':
    for p in 'ZU':extra(p)
