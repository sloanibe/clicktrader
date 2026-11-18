#!/usr/bin/env python3
"""Verify EMA24 research slope values in C# and reconcile saved outcomes."""
import argparse
import csv
import hashlib
import json
import subprocess
import tempfile
from collections import Counter
from pathlib import Path

import optimize_ema8_bounce as engine
import optimize_ema24_signal_quality as ema24


def run(args):
    out = args.study
    m = json.loads((out/'manifest.json').read_text())
    data,source = Path(m['dataset']),Path('RangeEMA24Bounce.cs')
    assert m['target_ticks'] == 6 and m['failure_ticks'] == 12
    assert m['script_sha256'] == hashlib.sha256(Path('tools/study_ema24_slopes.py').read_bytes()).hexdigest()
    assert m['indicator_sha256'] == hashlib.sha256(source.read_bytes()).hexdigest()
    assert m['dataset_sha256'] == hashlib.sha256(data.read_bytes()).hexdigest()
    rows = engine.read_data(data)
    groups,audit = engine.classify_sessions(rows)
    assert m['partitions']['all_clean'] == [r['session'] for r in audit if r['eligible']]
    broad = ema24.make_features(rows,groups,m['partitions']['all_clean'])
    text = source.read_text().split('// ENGINE_BEGIN',1)[1].split('// ENGINE_END',1)[0]
    assert text.count('slowAverage >= 20') == text.count('slowAverage <= -20') == 1
    # Research fixture only: remove the one slow-average condition, leaving
    # all other production gates intact. Never write this back to the source.
    text = text.replace('slowAverage >= 20','slowAverage >= -999').replace('slowAverage <= -20','slowAverage <= 999')
    code = '''using System;
using System.IO;
using System.Globalization;
'''+text+'''
class Program {
 static double Angle(double[] slow,int back,int bars) {
  return Math.Atan2(slow[back]-slow[back+bars],bars*.25)*180/Math.PI;
 }
 static void Main(string[] args) {
  using(var output=new StreamWriter(args[1])) {
   foreach(string line in File.ReadLines(args[0])) {
    string[] x=line.Split(',');double[] fast=new double[10],slow=new double[10];
    for(int j=0;j<10;j++) {fast[j]=Double.Parse(x[5+j],CultureInfo.InvariantCulture);
                         slow[j]=Double.Parse(x[15+j],CultureInfo.InvariantCulture);}
    int d=Range24BounceRules.Evaluate(fast,slow,.25,
      Double.Parse(x[1],CultureInfo.InvariantCulture),Double.Parse(x[2],CultureInfo.InvariantCulture),
      Double.Parse(x[3],CultureInfo.InvariantCulture),Double.Parse(x[4],CultureInfo.InvariantCulture));
    double average=0,minimum=999;
    for(int b=0;b<5;b++) {double a=d*Angle(slow,b,3);average+=a;minimum=Math.Min(minimum,a);}
    double[] values={average/5,d*Angle(slow,0,3),d*Angle(slow,0,1),minimum};
    output.Write(x[0]+","+d);
    foreach(double v in values)output.Write(","+v.ToString("R",CultureInfo.InvariantCulture));
    output.WriteLine();
   }
  }
 }
}
'''
    def win(path):
        return subprocess.check_output(['wslpath','-w',str(path.resolve())],text=True).strip()
    with tempfile.TemporaryDirectory(prefix='ema24-slopes-',dir='/mnt/c/Windows/Temp') as folder:
        folder = Path(folder)
        codepath,exe,inputs,outputs = [folder/name for name in ('Parity.cs','Parity.exe','Inputs.csv','Outputs.csv')]
        codepath.write_text(code)
        with inputs.open('w',newline='') as f:
            w = csv.writer(f)
            for feature in broad:
                i = feature['i']
                r = rows[i]
                w.writerow([r['bar'],r['o'],r['l'],r['h'],r['c']]+
                    [rows[i-j]['e8'] for j in range(10)]+[rows[i-j]['e24'] for j in range(10)])
        subprocess.run(['/mnt/c/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe','/nologo',
                        '/out:'+win(exe),win(codepath)],check=True)
        subprocess.run([str(exe),win(inputs),win(outputs)],check=True)
        compiled = {r[0]:(int(r[1]),*[float(v) for v in r[2:]]) for r in csv.reader(outputs.open())}
    with (out/'features.csv').open() as f:
        features = list(csv.DictReader(f))
    expected = {r['bar']:r for r in features}
    maxerror = 0
    for bar,(direction,*values) in compiled.items():
        assert (bar in expected) == (direction != 0),(bar,direction)
        if not direction:
            continue
        f = expected[bar]
        assert direction == int(f['direction'])
        for key,value in zip(('average24','current24_3bar','current24_1bar','minimum_recent_3bar'),values):
            maxerror = max(maxerror,abs(float(f[key])-value))
    assert maxerror < 1e-9
    by_bar = {str(r['bar']):i for i,r in enumerate(rows)}
    paths = {}
    for f in features:
        i,d = by_bar[f['bar']],int(f['direction'])
        entry,end = rows[i]['c'],groups[f['session']][-1]
        result,exit_index = 'SESSION_CLOSE',end
        for j in range(i+1,end+1):
            a,b = sorted((d*(rows[j]['l']-entry),d*(rows[j]['h']-entry)))
            assert not (a <= -3 and b >= 1.5)
            if a <= -3 or b >= 1.5:
                result,exit_index = ('STOP' if a <= -3 else 'TARGET'),j
                break
        paths[f['bar']] = (result,str(rows[exit_index]['bar']))
    with (out/'signals.csv').open() as f:
        ledger = list(csv.DictReader(f))
    with (out/'summary.csv').open() as f:
        summary = list(csv.DictReader(f))
    for r in ledger:
        assert int(r['target_ticks']) == 6 and int(r['failure_ticks']) == 12
        assert '06:30' <= r['time'][11:16] < '14:00'
        assert float(r['reference_entry']) == rows[by_bar[r['bar']]]['c']
        actual = 'STOP' if r['classification'] in ('STOP_GAP','AMBIGUOUS_STOP_FIRST') else r['classification']
        assert paths[r['bar']] == (actual,r['classified_bar'])
    sets = {name:{r['bar'] for r in ledger if r['profile'] == name} for name in m['profile_rules']}
    for name,p in m['profile_rules'].items():
        chosen = set()
        for bar,(direction,average,c3,c1,recent) in compiled.items():
            if direction and average >= p['average_min'] and all(
                    bound is None or value >= bound for bound,value in
                    ((p['current3_min'],c3),(p['current1_min'],c1),(p['recent_min'],recent))):
                chosen.add(bar)
        assert chosen == sets[name],name
    for s in summary:
        sub = [r for r in ledger if r['profile'] == s['profile'] and r['session'] in m['partitions'][s['period']]]
        counts = Counter(r['classification'] for r in sub)
        assert len(sub) == int(s['signals'])
        assert counts['TARGET'] == int(s['successes']) and counts['SESSION_CLOSE'] == int(s['unresolved'])
        assert len({(r['bar'],r['direction']) for r in sub}) == len(sub)
    with (out/'threshold_curves.csv').open() as f:
        curves = list(csv.DictReader(f))
    for r in curves:
        threshold = int(r['threshold_degrees'])
        family = r['family']
        sub = []
        for bar,(direction,average,c3,c1,recent) in compiled.items():
            if not direction or expected[bar]['session'] not in m['partitions'][r['period']]:
                continue
            value = {'average':average,'current3':c3,'current1':c1,'sustained':recent}[family]
            if value >= threshold and (family == 'average' or average >= 20):
                sub.append(bar)
        assert len(sub) == int(r['signals'])
        assert sum(paths[bar][0] == 'TARGET' for bar in sub) == int(r['successes'])
    result = dict(target_ticks=6,failure_ticks=12,compiled_broad_bars=len(compiled),
        compiled_relaxed_slope_universe=len(features),compiled_vs_python_slope_max_error=maxerror,
        profile_memberships_checked=len(sets)*len(compiled),source_paths_checked=len(paths),
        ledger_records_checked=len(ledger),summary_rows_checked=len(summary),threshold_curve_rows_checked=len(curves),mismatches=0,
        dataset_sha256=m['dataset_sha256'],indicator_sha256=m['indicator_sha256'],
        study_script_sha256=m['script_sha256'],script_sha256=hashlib.sha256(Path(__file__).read_bytes()).hexdigest(),
        fixture='C# source copied in memory with only slow-average gate removed; every other production gate retained. Slope metrics and every saved profile membership checked with compiled doubles. Production files unchanged.')
    (out/'verification.json').write_text(json.dumps(result,indent=2)+'\n')
    print(json.dumps(result,indent=2))


if __name__ == '__main__':
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument('--study',type=Path,default=Path('analysis_output/ema24_slopes_2026_11_11'))
    run(p.parse_args())
