"""Build a standalone interactive review from december.py CSV outputs."""
import csv
import json
from pathlib import Path

HERE=Path(__file__).resolve().parent
OUT=HERE.parents[1]/'analysis_output/mesz26_pinbar_dec03'


def read(name,**keys):
    with (OUT/(name+'.csv')).open() as f:
        return [r for r in csv.DictReader(f) if all(r[k]==v for k,v in keys.items())]


def pack():
    paths={}
    paths['Current pins only']=read('trades',rule='All',mode='Pin',model='Exit2')
    paths['Current EMA only']=read('trades',rule='All',mode='EMA',model='Exit2')
    paths['Combined · current']=read('trades',rule='All',mode='Both',model='Exit2')
    paths['Combined · three entries max']=read('trades',rule='Cap 3',mode='Both',model='Exit2')
    paths['Combined · risk limits only']=read('selected_trades',contract='MESZ26',air='3',slow='45',mode='Both',model='Exit2',policy='Five and 32')
    for mode,air,slow,name in [('Both','4','55','Combined · 4 ticks / 55°'),('Pin','4','55','Pins · 4 ticks / 55°'),
          ('Both','4','60','Combined · 4 ticks / 60°'),('Both','4.25','45','Combined · 4.25 ticks / 45°'),
          ('Both','4','45','Combined · 4 ticks / 45°')]:
        paths[name]=read('selected_trades',contract='MESZ26',air=air,slow=slow,mode=mode,model='Exit2',policy='Five and 32')
    paths['Current pins · one tick through']=read('trades',rule='All',mode='Pin',model='Exit2 through')
    paths['Pins · 4 ticks / 55° · through']=read('selected_trades',contract='MESZ26',air='4',slow='55',mode='Pin',model='Exit2 through',policy='Five and 32')
    paths['Combined · previous costs']=read('trades',rule='All',mode='Both',model='Entry1 only')
    keys='day id side entry_time entry prior needed_move exit_time reason chart_exit fill pnl running'.split()
    paths={k:[[r[key] for key in keys] for r in v] for k,v in paths.items()}
    changes=[]
    for label,display in [('V1','Current V1'),('Max PB1','Body 0–1'),('Only PB2','Body 2 only'),('Max PB3','Body 0–3'),
          ('Max PB4','Body 0–4'),('Prev open hit','Must reach prior open'),('fast 72','8 EMA ≥ 72°'),('fast 74','8 EMA ≥ 74°'),
          ('slow 60','24 EMA ≥ 60°'),('sep 5','EMA separation ≥ 5'),('gap 11','Wick clearance ≥ 4'),('gap 12','Wick clearance ≥ 5')]:
        pin,both=read('filters',filter=label,rule='All')
        u,=read('prior_contract',filter=label,rule='All')
        changes.append([display,pin['net'],pin['dec3'],both['net'],both['dec3'],u['net']])
    results=[]
    for a,s in [('3','45'),('4','45'),('4.25','45'),('4','55'),('4','60')]:
        def series(mode,c='MESZ26',model='Exit2'):
            x,=read('stability',contract=c,air=a,slow=s,mode=mode,model=model,policy='Five and 32')
            return x
        both=series('Both')
        results.append([a+' / '+s+'°',both['goal'],both['net'],both['dec3'],both['worst'],
            series('Pin')['net'],series('Pin','MESU26')['net'],series('Both',model='Exit2 through')['net'],
            series('Both',model='Exit3')['net']])
    nearby=[[x['air'],x['net'],x['dec3']] for x in read('nearby',contract='MESZ26',mode='Both',policy='All')]
    return dict(paths=paths,changes=changes,results=results,nearby=nearby)


if __name__=='__main__':
    page=(HERE/'december_review.html').read_text().replace('/*PAYLOAD*/',json.dumps(pack(),separators=(',',':')))
    (OUT/'index.html').write_text(page)
