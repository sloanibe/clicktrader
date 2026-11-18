#!/usr/bin/env python3
"""Independently compile selected gates/RSI and check the saved pre-Nov12 signals."""
import csv
import hashlib
import json
import subprocess
import tempfile
from pathlib import Path
import recalibrate_selective824 as study

ROOT=Path(__file__).resolve().parents[1]
OUT=ROOT/'analysis_output/selective824_recalibration_2026_11_12'


def main():
    lock=json.loads((OUT/'selection_lock.json').read_text())
    assert study.Leg(**lock['selected8'])==study.Leg(1,fast=40,confirmation='r28_60_level')
    assert study.Leg(**lock['selected24'])==study.Leg(2,fast=40)
    dataset=Path(lock['dataset'])
    assert hashlib.sha256(dataset.read_bytes()).hexdigest()==lock['dataset_sha256']
    source=OUT/'baseline_indicator.cs'
    assert hashlib.sha256(source.read_bytes()).hexdigest()==lock['indicator_sha256']
    rows=study.calibration_rows(study.engine.read_data(dataset),lock['exclude_from'])
    production=source.read_text().split('// ENGINE_BEGIN',1)[1].split('// ENGINE_END',1)[0]
    code='''using System;using System.IO;using System.Globalization;
'''+production+'''
class Program {static void Main(string[] args){var lines=File.ReadAllLines(args[0]);int n=lines.Length;
var values=new double[n][];var times=new DateTime[n];var rsi=new double[n];
for(int i=0;i<n;i++){var x=lines[i].Split(',');times[i]=DateTime.Parse(x[1],CultureInfo.InvariantCulture);
values[i]=new double[6];for(int j=0;j<6;j++)values[i][j]=Double.Parse(x[2+j],CultureInfo.InvariantCulture);rsi[i]=Double.NaN;}
// Independent Wilder RSI: smoothed net change / smoothed absolute change.
double net=0,total=0;for(int i=1;i<=28;i++){double delta=values[i][3]-values[i-1][3];net+=delta/28;total+=Math.Abs(delta)/28;}
rsi[28]=total>0?50*(1+net/total):50;
for(int i=29;i<n;i++){double delta=values[i][3]-values[i-1][3];net=(net*27+delta)/28;total=(total*27+Math.Abs(delta))/28;rsi[i]=total>0?50*(1+net/total):50;}
using(var output=new StreamWriter(args[1]))for(int i=9;i<n;i++){
var fast=new double[10];var slow=new double[10];for(int j=0;j<10;j++){fast[j]=values[i-j][4];slow[j]=values[i-j][5];}
var v=values[i];int b=RangeBarEMA824SelectiveBounceRules.Evaluate(fast,slow,.25,v[0],v[1],v[2],v[3],
values[i-1][1],values[i-2][1],values[i-1][2],values[i-2][2],times[i],645,1400,11,30);
int d=Math.Sign(b),mask=Math.Abs(b);double angle=d*Math.Atan2(fast[0]-fast[3],.75)*180/Math.PI;
if(angle<40)mask=0;
if((mask&1)!=0 && (Double.IsNaN(rsi[i]) || (d>0?rsi[i]:100-rsi[i])<60-1e-10))mask&=~1;
output.WriteLine(i+","+(d*mask)+","+rsi[i].ToString("R",CultureInfo.InvariantCulture));
}}}
'''
    def win(p):return subprocess.check_output(['wslpath','-w',str(p.resolve())],text=True).strip()
    with tempfile.TemporaryDirectory(prefix='selected824-check-',dir='/mnt/c/Windows/Temp') as folder:
        folder=Path(folder);input_path=folder/'Inputs.csv';output_path=folder/'Outputs.csv';cs=folder/'Check.cs';exe=folder/'Check.exe'
        cs.write_text(code)
        with input_path.open('w',newline='') as f:
            w=csv.writer(f)
            for i,r in enumerate(rows):w.writerow([i,r['stamp']]+[r[k] for k in ('o','l','h','c','e8','e24')])
        subprocess.run(['/mnt/c/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe','/nologo','/out:'+win(exe),win(cs)],check=True)
        subprocess.run([str(exe),win(input_path),win(output_path)],check=True)
        actual={int(i):(int(mask),float(rsi)) for i,mask,rsi in csv.reader(output_path.open())}
    events=list(csv.DictReader((OUT/'prior_events.csv').open()));event_map={int(e['i']):e for e in events}
    series=study.rsi.wilder_rsi([r['c'] for r in rows],28)
    max_error=0
    for i,(signal,value) in actual.items():
        if i>=28:
            max_error=max(max_error,abs(series[i]-value))
            assert abs(series[i]-value)<1e-10
        e=event_map.get(i)
        if e:
            expected=int(e['d'])*int(e['sources']) if e['recalibrated']=='True' else 0
            assert signal==expected,(i,signal,expected)
        elif rows[i]['time'].date().isoformat() in lock['calibration_days']:
            # Every selected six-tick daytime signal must be represented in the saved event universe.
            assert not signal,(i,'missing candidate event')
    chosen=[e for e in events if e['recalibrated']=='True']
    counts={day:sum(e['session']==day for e in chosen) for day in lock['calibration_days']}
    assert min(counts.values())>=1
    result=dict(checked_prior_bars=len(actual),candidate_events_checked=len(events),selected_signal_bars=len(chosen),
        mismatches=0,independent_rsi_max_error=max_error,active_days=len(counts),minimum_daily_signals=min(counts.values()),
        today_rows_used=0,cutoff=lock['exclude_from'],selected_rule_lock_sha256=hashlib.sha256((OUT/'selection_lock.json').read_bytes()).hexdigest())
    (OUT/'verification.json').write_text(json.dumps(result,indent=2)+'\n')
    print(json.dumps(result,indent=2))


if __name__=='__main__':main()
