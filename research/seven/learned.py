"""Learn direction relative to a completed bar using past sessions only."""
import numpy as np
import pandas as pd
from sklearn.pipeline import make_pipeline
from sklearn.preprocessing import StandardScaler
from sklearn.linear_model import Ridge
from sklearn.ensemble import HistGradientBoostingRegressor,ExtraTreesRegressor
from engine import load,labels,OUT,CACHE,log,sweep
from signals import Bank,lag
from search import POLICIES,metrics

def features(b):
    d=b.d
    xs={'body':b.body,'logsec':np.log1p(b.dt),'run':b.run,
        'clock':(b.t-23400)/3600,'fromopen':(b.c-b.base)*d,
        'direction':d,'opening_span':b.oh-b.ol,
        'rangepos':d*(2*b.c-b.oh-b.ol)/np.maximum(1,b.oh-b.ol)}
    for k in (1,2,3,4,6,9):
        xs[f'move{k}']=(b.c-lag(b.c,k))*d
        xs[f'body{k}']=lag(b.body,k)
        xs[f'pace{k}']=np.log1p(lag(b.dt,k))
    for n in (4,8,16,32,64):
        eff,h,l,span,speed,loc,z=b.feat(n)
        e=b.mean(n)
        xs.update({f'eff{n}':eff*d,f'z{n}':z*d,f'span{n}':span,f'loc{n}':loc*d,
                   f'speed{n}':np.log1p(speed),f'ema{n}':d*(b.c-e),
                   f'slope{n}':d*(e-lag(e,4)),f'accel{n}':d*(e-2*lag(e,4)+lag(e,8)),
                   f'break{n}':np.where(d>0,b.c-h,l-b.c)})
    for k in (8,14,21):
        side,size,count,pace,depth,n,velocity=b.pivot(k)
        xs.update({f'dir{k}':side*d,f'imp{k}':size,f'bars{k}':count,f'pace_imp{k}':pace,
                   f'depth{k}':depth,f'rel{k}':depth/(size+1),f'relspeed{k}':velocity/(pace+.1)})
    return pd.DataFrame(xs).to_numpy(dtype='float32')

def predict(panel,blocks):
    b=Bank(panel)
    x=features(b)
    y=np.stack([labels(panel.data,panel.bounds,t,s)[:,:,0] for t,s in [(10,14),(21,21),(35,21)]])
    y=np.mean(y[:,:,1]-y[:,:,0],axis=0)*b.d/2
    # Fit to the relative edge of continuing vs fading, not a hindsight winner label.
    days=panel.df.session.to_numpy()
    out=np.zeros((4,len(days)))
    for train_end,until in blocks:
        train=np.isfinite(y)&(days<train_end)
        test=(days>=train_end)&(days<=until)
        _,ix,counts=np.unique(days[train],return_inverse=True,return_counts=True)
        weights=1/counts[ix]
        weights/=weights.mean()
        models=[make_pipeline(StandardScaler(),Ridge(alpha=1000)),
            HistGradientBoostingRegressor(max_iter=65,max_leaf_nodes=7,min_samples_leaf=120,
                    learning_rate=.055,l2_regularization=25,early_stopping=False,random_state=135),
            ExtraTreesRegressor(n_estimators=80,min_samples_leaf=55,max_features=.5,
                    max_depth=10,random_state=135,n_jobs=4)]
        for i,model in enumerate(models):
            kw={'ridge__sample_weight':weights} if i==0 else {'sample_weight':weights}
            model.fit(x[train],y[train],**kw)
            out[i,test]=model.predict(x[test])
        out[3,test]=out[:3,test].mean(axis=0)
        log('Fitted 3 models on',len(counts),'prior mornings and',int(train.sum()),'rows. Forecast block',train_end,until)
    return out*b.d

def ml_signals(pred):
    for i,name in enumerate(['ridge','boost','trees','average']):
        for thresh in [0,.5,1,1.5,2,2.5,3,4,5,6,8]:
            yield [name,thresh],np.where(np.abs(pred[i])>=thresh,np.sign(pred[i]),0).astype(np.int8)

def develop():
    p=load('discovery')
    blocks=[(p.days[i],p.days[i+3]) for i in range(12,32,4)]
    pred=predict(p,blocks)
    specs,sigs=zip(*ml_signals(pred))
    v=sweep(p.data,p.bounds[12:],np.stack(sigs),POLICIES)
    scores=metrics(v,20)
    import json
    short=[]
    for m in range(4):
        ids=np.arange(m*11,m*11+11)
        ranks=np.where(v[ids,:,5]>=14,scores[ids],-np.inf)
        used=set()
        for pos in np.argsort(-ranks.ravel()):
            j,k=divmod(int(pos),len(POLICIES))
            if j in used or not np.isfinite(ranks[j,k]): continue
            used.add(j)
            i=int(ids[j])
            short.append(dict(rule=['ML',*specs[i]],policy=POLICIES[k].tolist(),id=-1-i,pid=k,
                      discovery=v[i,k].tolist(),score=float(ranks[j,k])))
            if len(used)==3: break
    (OUT/'ml.json').write_text(json.dumps(short,indent=1))
    np.save(CACHE/'walk.npy',pred)
    log('ML walk-forward.',v.shape[0]*v.shape[1],'policies. Shortlist',len(short))
if __name__=='__main__': develop()
