#!/usr/bin/env python3
"""Compile actual EMA8/diagnostic code and replay the researched pattern change."""
import argparse
import csv
import hashlib
import json
import re
import subprocess
import tempfile
from pathlib import Path

from check_four_tick_pinbar import method
import optimize_ema8_bounce as engine
from optimize_ema8_signal_quality import score

ROOT=Path(__file__).resolve().parents[1]


def block(source, marker):
    start=source.index(marker);body=source.index('{',start);depth=1;end=body+1
    while depth:
        depth+=(source[end]=='{')-(source[end]=='}');end+=1
    return source[start:end]


def fixture_sources(indicator,diagnostic):
    constants=lambda s:'\n'.join(re.findall(r'        private const [^;]+;',s))
    indicator_names=('BuildDiagnostic','GetBestSeparation','GetBestDirectionalSlope',
                     'RoundToIncrement','GetLocalDisplacementTicks','HasRequiredEma8OrderAndGap',
                     'GetAngle','HasTwoBarCounterTrendPullback')
    a='class IndicatorFixture : FixtureBase {\n'+constants(indicator)+'\n'
    a+=block(indicator,'        private class BounceDiagnostic')+'\n'
    a+='\n'.join(method(indicator,n) for n in indicator_names)
    a+='\n public bool Evaluate() { return BuildDiagnostic(.25).SignalPass; }\n}\n'
    diagnostic_names=('GetBestDirectionalSlope','GetTrendDirection','GetAngle','GetLocalDisplacement',
                      'HasRequiredEma8OrderAndGap','HasTwoBarCounterTrendEma8Pullback','AppendEma8Report','Pass')
    start=diagnostic.index('            int emaDirection = GetTrendDirection();',
                           diagnostic.index('        private DiagnosticSnapshot BuildSnapshot'))
    end=diagnostic.index('            double bestSeparation = GetBestDirectionalSeparation',start)
    b='class DiagnosticFixture : FixtureBase {\n'+constants(diagnostic)+'\n'
    b+='class Snapshot { public double FastEma,SlowEma,Separation824; public bool Ema8Bounce; }\n'
    b+='\n'.join(method(diagnostic,n) for n in diagnostic_names)
    b+='''
 public bool Evaluate() {
  double tickSize=.25;
  Snapshot result=new Snapshot { FastEma=m_FastEMA[0],SlowEma=m_SlowEMA[0],
      Separation824=Math.Abs(m_FastEMA[0]-m_SlowEMA[0])/.25 };
'''+diagnostic[start:end]+'''
  return result.Ema8Bounce;
 }
 public bool ReportPass() {
  StringBuilder text=new StringBuilder();
  AppendEma8Report(text,GetTrendDirection(),Math.Abs(m_FastEMA[0]-m_SlowEMA[0])/.25,.25);
  return text.ToString().Contains("8 EMA BOUNCE RESULT: [PASS]");
 }
}
'''
    common='''using System;
using System.IO;
using System.Text;
using System.Globalization;
class XAverage { double[] x; public XAverage(double[] v) {x=v;} public double this[int i] {get{return x[i];}} }
class BarData { public double[] Open,High,Low,Close; public int CurrentBar=100; }
class FixtureBase {
 protected XAverage m_FastEMA,m_SlowEMA; protected BarData Bars;
 static double[] Slice(double[] v,int start) {double[] x=new double[10];Array.Copy(v,start,x,0,10);return x;}
 public void Setup(double[] v) {
  m_FastEMA=new XAverage(Slice(v,0));m_SlowEMA=new XAverage(Slice(v,10));
  Bars=new BarData {Open=Slice(v,20),High=Slice(v,30),Low=Slice(v,40),Close=Slice(v,50)};
 }
}
'''
    main='''class Program {
 static void Main(string[] args) {
  using(var output=new StreamWriter(args[1])) {
   foreach(string line in File.ReadLines(args[0])) {
    string[] x=line.Split(',');double[] v=new double[60];
    for(int i=0;i<60;i++)v[i]=Double.Parse(x[i+1],CultureInfo.InvariantCulture);
    IndicatorFixture a=new IndicatorFixture();DiagnosticFixture b=new DiagnosticFixture();
    a.Setup(v);b.Setup(v);
    output.WriteLine(x[0]+","+(a.Evaluate()?"1":"0")+","+(b.Evaluate()?"1":"0")+","+(b.ReportPass()?"1":"0"));
   }
  }
 }
}
'''
    return common+a+b+main


def main():
    p=argparse.ArgumentParser(description=__doc__)
    p.add_argument('--platform-dir',type=Path,default=Path('/mnt/c/Program Files/TS Support/MultiCharts .NET64 Special Edition'))
    p.add_argument('--output',type=Path,default=Path('analysis_output/ema8_pattern_relaxation_2026_11_11'))
    args=p.parse_args();out=args.output;out.mkdir(parents=True,exist_ok=True)
    indicator=(ROOT/'RangeEMA8Bounce.cs').read_text();diagnostic=(ROOT/'RangeBarDiagnostic.cs').read_text()
    old=json.loads((ROOT/'analysis_output/ema8_optimization_2026_11_11/manifest.json').read_text())
    dataset=Path(old['dataset']);assert hashlib.sha256(dataset.read_bytes()).hexdigest()==old['sha256']
    rows=engine.read_data(dataset);groups,audit=engine.classify_sessions(rows)
    days=old['eligible_sessions'];assert days==[r['session'] for r in audit if r['eligible']]
    fs=engine.make_features(rows,groups,set(days))
    expected={f['bar']:engine.matches(f,engine.Rule(baseline=True,pattern='any')) for f in fs}
    csc=Path('/mnt/c/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe')
    def win(path):return subprocess.check_output(['wslpath','-w',str(path.resolve())],text=True).strip()
    with tempfile.TemporaryDirectory(prefix='ema8-pattern-',dir='/mnt/c/Windows/Temp') as folder:
        folder=Path(folder);code=folder/'Replay.cs';exe=folder/'Replay.exe'
        inputs=folder/'Inputs.csv';outputs=folder/'Outputs.csv'
        code.write_text(fixture_sources(indicator,diagnostic))
        with inputs.open('w',newline='') as f:
            w=csv.writer(f)
            for x in fs:
                i=x['i'];w.writerow([x['bar']]+[rows[i-j][key] for key in ('e8','e24','o','h','l','c') for j in range(10)])
        subprocess.run([str(csc),'/nologo','/warn:0','/out:'+win(exe),win(code)],check=True)
        subprocess.run([str(exe),win(inputs),win(outputs)],check=True)
        compiled={int(x[0]):tuple(v=='1' for v in x[1:]) for x in csv.reader(outputs.open())}
        for bar,actual in compiled.items():
            assert actual==(expected[bar],)*3,(bar,actual,expected[bar])
        refs=['/r:'+win(args.platform_dir/name) for name in
              ('PLTypes.dll','PLStudiesProxy.dll','PLCommon.dll','PLBuiltInFunctions.dll')]
        for name in ('RangeEMA8Bounce','RangeBarDiagnostic'):
            subprocess.run([str(csc),'/nologo','/warn:0','/target:library','/r:System.Drawing.dll',
                            '/r:System.Windows.Forms.dll','/out:'+win(folder/(name+'.dll'))]+
                           refs+[win(ROOT/(name+'.cs'))],check=True)
    new=[f for f in fs if expected[f['bar']]]
    old_signals=[f for f in fs if engine.matches(f,engine.Rule(baseline=True))]
    assert len(old_signals)==469 and len(new)==1531
    totals=[]
    for name,sig in (('before_strict_pattern',old_signals),('after_unrestricted_pattern',new)):
        for part,period in old['partitions'].items():
            totals.append(dict(rule=name,period=part,**score([f for f in sig if f['session'] in period],period)))
    record=dict(dataset=str(dataset),dataset_sha256=old['sha256'],candidate_bars=len(fs),
        compiled_comparisons=len(fs)*3,mismatches=0,
        classifiers=['Indicator BuildDiagnostic','Diagnostic snapshot Ema8Bounce','Diagnostic readable report'],
        sdk_compiled=['RangeEMA8Bounce.cs','RangeBarDiagnostic.cs'],
        indicator_sha256=hashlib.sha256((ROOT/'RangeEMA8Bounce.cs').read_bytes()).hexdigest(),
        diagnostic_sha256=hashlib.sha256((ROOT/'RangeBarDiagnostic.cs').read_bytes()).hexdigest(),
        change='Remove fixed preceding candle pattern, including shallow-touch gate; retain all other entry filters.',
        hours='Research replay 06:30–14:00 chart time; no new indicator time-of-day filter.',
        note='Historical classification results are not a promised future rate or actual profit-taking model.')
    engine.write_csv(out/'summary.csv',totals)
    (out/'verification.json').write_text(json.dumps(record,indent=2)+'\n')
    print(json.dumps(record,indent=2))
    print('PASS: original 469 signals; revised 1531 signals; all three compiled classifiers agree.')


if __name__=='__main__':main()
