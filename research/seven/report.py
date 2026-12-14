"""Produce a self-contained HTML review with actual bar windows and trades."""
from pathlib import Path
import json
import pandas as pd
from engine import OUT,load,log
from prepare import native

def make():
    panel=load('discovery','validation','test')
    raw=native()
    examples=[]
    def add(row,window,source):
        idx=int(row['signal'])
        last=int(row['exit'])
        bars=window.iloc[idx-48:last+1]
        assert bars.id.iloc[48]==row['bar_id']
        row['bars']=bars[['o','h','l','c']].astype(int).values.tolist()
        row['source']=source
        examples.append(row)
    for row in pd.read_csv(OUT/'fitted_trades.csv').to_dict('records'):
        add(row,panel.df,'Rebuilt asks' if row['day']<20261001 else 'Native chart')
    for row in pd.read_csv(OUT/'partial_trades.csv').to_dict('records'):
        st=raw.index[(raw.day==row['day'])&(raw.t>=23400)][0]
        add(row,raw.iloc[st-160:],'Holiday' if row['day']==20261126 else 'Incomplete history')
    examples.sort(key=lambda x:(x['day'],x['signal']))
    # One human-readable ledger including the incomplete and holiday examples.
    def clock(sec):
        return str(pd.Timestamp('2026-01-01')+pd.Timedelta(milliseconds=round(sec*1000)))[11:23]
    book=[]
    for r in examples:
        p=r['price']
        d=r['side']
        book.append(dict(day=str(pd.Timestamp(str(r['day'])).date()),source=r['source'],
            in_fit=r['source'] in ('Rebuilt asks','Native chart'),bar_id=int(r['bar_id']),
            signal_PT=clock(r['time']),direction='long' if d==1 else 'short',
            entry=p/4,stop=(p-23*d)/4,target=(p+d*r['target'])/4,
            exit_bar_PT=clock(r['exit_time']),exit=(p+d*(r['pnl']+3))/4,
            net_ticks=int(r['pnl']),day_net_so_far=int(r['net']),lowest_day_so_far=int(r['low'])))
    pd.DataFrame(book).to_csv(OUT/'trade_review.csv',index=False)
    data=dict(trades=examples)
    for name in ['scorecard','fitted_stress','start_time','fitted_days','daily']:
        data[name]=pd.read_csv(OUT/(name+'.csv')).to_dict('records')
    template=Path('review.html').read_text()
    (OUT/'review.html').write_text(template.replace('/*DATA*/',json.dumps(data,separators=(',',':'),allow_nan=False)))
    log('Built standalone chart review with',len(examples),'examples.')
if __name__=='__main__': make()
