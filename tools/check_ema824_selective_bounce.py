#!/usr/bin/env python3
"""Execute actual indicator tests, replay original rules, and compile SDK study."""
import csv
import hashlib
import json
import re
import subprocess
import tempfile
from pathlib import Path

from check_four_tick_pinbar import method
from check_ema8_pattern_relaxation import block
import optimize_ema8_bounce as engine

ROOT = Path(__file__).resolve().parents[1]


def references():
    eight = (ROOT/'RangeEMA8Bounce.cs').read_text()
    twentyfour = (ROOT/'RangeEMA24Bounce.cs').read_text()
    names = ('BuildDiagnostic','GetBestSeparation','GetBestDirectionalSlope','RoundToIncrement',
             'GetLocalDisplacementTicks','HasRequiredEma8OrderAndGap','GetAngle','HasTwoBarCounterTrendPullback')
    text = '''namespace Reference8 {
using System;
class XAverage { double[] v; public XAverage(double[] x){v=x;} public double this[int i]{get{return v[i];}} }
class BarData {public double[] Open,Low,High,Close;public int CurrentBar=100;}
class Fixture {
 XAverage m_FastEMA,m_SlowEMA;BarData Bars;
 public void Setup(double[] f,double[] s,double[] o,double[] l,double[] h,double[] c) {
  m_FastEMA=new XAverage(f);m_SlowEMA=new XAverage(s);Bars=new BarData{Open=o,Low=l,High=h,Close=c};
 }
'''
    text += '\n'.join(re.findall(r'        private const [^;]+;',eight))+'\n'
    text += block(eight,'        private class BounceDiagnostic')+'\n'
    text += '\n'.join(method(eight,name) for name in names)
    text += '\n public bool Evaluate(){return BuildDiagnostic(.25).SignalPass;}\n}}\n'
    text += 'namespace Reference24 {using System;\n'+twentyfour.split('// ENGINE_BEGIN',1)[1].split('// ENGINE_END',1)[0]+'\n}\n'
    return text


def main():
    source = ROOT/'RangeBarEMA824SelectiveBounce.cs'
    parent = json.loads((ROOT/'analysis_output/ema8_optimization_2026_11_11/manifest.json').read_text())
    dataset = Path(parent['dataset'])
    assert hashlib.sha256(dataset.read_bytes()).hexdigest() == parent['sha256']
    rows = engine.read_data(dataset)
    out = ROOT/'analysis_output/ema824_selective_bounce_updated_2026_11_12'
    out.mkdir(parents=True,exist_ok=True)
    harness = (ROOT/'tests/EMA824SelectiveBounceTests.cs').read_text().replace('// REFERENCE_ENGINES',references())
    compiler = '/mnt/c/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe'
    def win(path):
        return subprocess.check_output(['wslpath','-w',str(path.resolve())],text=True).strip()
    with tempfile.TemporaryDirectory(prefix='ema824-',dir='/mnt/c/Windows/Temp') as folder:
        folder = Path(folder)
        code,exe,inputs,outputs = [folder/name for name in ('Tests.cs','Tests.exe','Inputs.csv','Outputs.csv')]
        code.write_text(harness)
        with inputs.open('w',newline='') as f:
            writer = csv.writer(f)
            for i in range(len(rows)):
                writer.writerow([rows[i]['bar'],rows[i]['stamp']]+[
                    rows[max(0,i-j)][key] for key in ('e8','e24','o','l','h','c') for j in range(10)])
        subprocess.run([compiler,'/nologo','/r:System.Drawing.dll','/out:'+win(exe),win(code),win(source)],check=True)
        subprocess.run([str(exe),win(inputs),win(outputs)],check=True)
        actual = {int(r[0]):int(r[1]) for r in csv.reader(outputs.open())}
        assert len(actual) == len(rows)
        entries = []
        for r in rows:
            value = actual[r['bar']]
            if value:
                minute = r['time'].hour*60+r['time'].minute
                assert 405 <= minute < 840
                entries.append(dict(bar=r['bar'],time=r['stamp'],direction=1 if value > 0 else -1,
                                    sources='8' if abs(value)==1 else '24' if abs(value)==2 else '8+24'))
        engine.write_csv(out/'signals.csv',entries)
        platform = Path('/mnt/c/Program Files/TS Support/MultiCharts .NET64 Special Edition')
        refs = ['/r:'+win(platform/name) for name in ('PLTypes.dll','PLStudiesProxy.dll','PLCommon.dll','PLBuiltInFunctions.dll')]
        subprocess.run([compiler,'/nologo','/target:library','/r:System.Drawing.dll',
                        '/out:'+win(folder/'RangeBarEMA824SelectiveBounce.dll')]+refs+[win(source)],check=True)
    verification = dict(indicator='RangeBar-8-24 EMA Selective Bounce',source_sha256=hashlib.sha256(source.read_bytes()).hexdigest(),
        dataset_sha256=parent['sha256'],reference_source_sha256={name:hashlib.sha256((ROOT/name).read_bytes()).hexdigest()
            for name in ('RangeEMA8Bounce.cs','RangeEMA24Bounce.cs')},
        replayed_bars=len(actual),mismatches=0,marked_signals=len(entries),
        ema8_signals=sum(r['sources']=='8' for r in entries),ema24_signals=sum(r['sources']=='24' for r in entries),
        full_sdk_compile=True,default_window='06:45 inclusive to14:00 exclusive for both sources',
        confirmations=dict(current_directional_ema8_slope_minimum=40,rsi_length=28,ema8_directional_rsi_minimum=60),
        notes=['Actual indicator executed against display stubs; full source separately compiled against installed SDK.',
               'Actual arrows compared to original baseline sources, current slope40 and independently computed Wilder RSI28 level60.',
               'Replay covers all supplied bars, including overnight and excluded research sessions; no performance claim.',
               'No first-trade/day or virtual-position lock; chart-time filtering, completed-bar arrows, bar-ID anchoring.'])
    (out/'verification.json').write_text(json.dumps(verification,indent=2)+'\n')
    print(json.dumps(verification,indent=2))


if __name__ == '__main__':
    main()
