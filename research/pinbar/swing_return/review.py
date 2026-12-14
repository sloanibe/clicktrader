from replay import *
from collections import defaultdict
from shutil import copy2
import zipfile

def summary(panel):
    b,days=get(panel)
    hits=signals(b,days)
    rules={'Three or four':lambda r:r['bars'] in (3,4),'Three':lambda r:r['bars']==3,
           'Four':lambda r:r['bars']==4,'Depth 18 to 28':lambda r:18<=r['depth']<=28,
           'Three with 16 tick risk cap':lambda r:r['bars']==3 and r['room']<=18,
           'Three with 12 to 18 room':lambda r:r['bars']==3 and 12<=r['room']<=18,
           'Three with both slopes intact':lambda r:r['bars']==3 and r['end_fast']>0 and r['end_slow']>=45 and r['end_sep']>=10}
    out=[];ex=[]
    for name,rule in rules.items():
        for mode,flip in [('chart',False),('net',False),('net',True)]:
            if name.startswith('Three with') and mode=='chart':continue
            m,tr,daily=run(b,days,hits,rule,mode,flip)
            assert len(tr)==sum(v['trades'] for v in daily)
            for x in tr:
                assert x['room']==x['depth']-x['retraced']
                assert x['d']*(x['swing']-x['entry'])*4==x['target_move']
                if mode=='net':
                    assert x['stop_move']+2==x['target_move']-2
                    if x['exit']=='target':assert x['pnl']==x['room']-2
                    if x['exit']=='stop':assert x['pnl']<=-(x['room']-2)
            assert sum(v['net'] for v in daily)==m['net']
            stress=run(b,days,hits,rule,mode,flip,cost=3)[0]
            if m['unknown']:continue
            row=dict(panel=panel,setup=name,distances=mode,early_exit=flip,active=m['active'],
                first_goal=m['one'],days_at_goal=m['goals'],trades=m['trades'],positive_trades=m['winners'],
                ticks=m['net'],worst_day=m['worst'],one_extra_exit_tick=stress['net'] if not stress['unknown'] else 'incomplete')
            out.append(row)
            print(*row.values())
            if name=='Three' and mode=='net' and not flip:
                assert all(abs(t['pnl'])==t['room']-2 for t in tr)
                ex=tr
    write(OUT/(panel+'_three_bar_trades.csv'),ex)
    return out
if __name__=='__main__':
    rows=summary('Z')+summary('U')
    write(OUT/'comparison.csv',rows)
    dest=Path('/mnt/c/rangebar_diagnostics/pinbar_review/swing_return')
    dest.mkdir(exist_ok=True)
    for name in ['comparison.csv','Z_three_bar_trades.csv','U_three_bar_trades.csv']:
        copy2(OUT/name,dest/name)
    source=Path(__file__).parent
    if (source/'README.md').exists():
        copy2(source/'README.md',dest/'README.md')
        with zipfile.ZipFile(dest/'research.zip','w',zipfile.ZIP_DEFLATED) as z:
            for f in [*source.glob('*.py'),source/'README.md',*OUT.glob('*.csv'),source.parent/'balance/prepare.py',source.parent/'study.py']:
                z.write(f,f.relative_to(D.parents[1]))
