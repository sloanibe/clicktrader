"""Compile the actual C# marker engine and compare its two morning ledgers."""
import csv
from pathlib import Path
import subprocess
import tempfile
import unittest

ROOT = Path(__file__).resolve().parents[1]
BARS = Path('/mnt/c/rangebar_diagnostics/ema8_feedback/MESZ26_7tick_displacement_bars.csv')
OUT = ROOT / 'analysis_output/mesz26_acceleration'
SOURCE = ROOT / 'RangeBarEma8PinBarLabeler.cs'

HARNESS = r"""
using System;
using System.Collections.Generic;
using System.IO;
using System.Globalization;

class CheckPlan {
    static void Check(bool value, string what) { if (!value) throw new Exception(what); }
    static CombinedBarSnap Bar(int i, double o, double hi, double lo, double c) {
        return new CombinedBarSnap { Time=new DateTime(2026,11,2,7,0,0).AddSeconds(i),
            Open=o, High=hi, Low=lo, Close=c, Ema8=100, Ema24=90, BarIndex=i };
    }
    static void Cases() {
        var p=new MorningReplay(new CombinedConfig(),1,false);
        var b=Bar(0,97,100,93,100);
        p.Advance(b,true,false);
        var m=new CombinedMark { Bar=b, Direction=1, SetupType="PIN", SubType="PB1" };
        Check(p.Consider(m).Reason=="WaitEMA","pins cannot open");
        m.SetupType="EMA8"; m.SubType="R1";
        Check(p.Consider(m).Reason=="Research","research only");
        m.SubType="A"; m.Box30Ticks=m.Box50Ticks=10; m.Box100Ticks=9;
        Check(p.Consider(m).Reason=="Breakout","all windows");
        m.Box100Ticks=10;
        var a=p.Consider(m);
        Check(a.Target==12 && p.Consider(m).Reason=="Overlap","open and overlap");
        Check(!p.Advance(Bar(1,106,108,101,101),true,false),"exit would lose");
        Check(!p.Advance(Bar(2,102,109,102,102),true,false),"neutral doji");
        Check(p.Advance(Bar(3,108,109,102,102),true,false) && a.Pnl==0,"net breakeven");
        m.SetupType="PIN"; m.SubType="PB2"; b.Ema24=90.001;
        Check(p.Consider(m).Reason=="Separation","no rounding");
        b.Ema24=90;
        var second=p.Consider(m);
        Check(second.Number==2 && second.Target==7,"pin after scratch");
        p.Advance(Bar(4,86,87,80,80),true,false);
        Check(second.Pnl==-16 && p.Consider(m).Target==23,"budget equality");
        p.Advance(Bar(5,106,107,100,100),true,false);
        p.Advance(Bar(6,108,109,102,102),true,false);
        Check(p.Consider(m).Reason=="TradeLimit","cap");
        p.Advance(Bar(86400,97,100,93,100),true,false);
        Check(p.Consider(m).Reason=="WaitEMA","next day");
        m.SetupType="EMA8";m.SubType="A+";
        var loss=p.Consider(m);
        p.Advance(Bar(86401,80,87,80,80),true,false);
        Check(loss.Pnl==-22 && p.Consider(m).Reason=="RiskLimit","gap fill and risk cap");
        p.Advance(Bar(172800,97,100,93,100),true,false);
        var last=p.Consider(m);
        p.Advance(Bar(172802,100,107,100,107),true,true);
        Check(last.Status=="Unresolved" && last.Pnl==null && p.Consider(m).Reason=="Unresolved","data gap");
        var test=new MorningReplay(new CombinedConfig(),1,true);
        test.Advance(b,true,false);
        m.PrevSec=m.TriggerSec=2;
        Check(test.Consider(m).Target==12,"unusable duration fallback");
        test.Advance(Bar(86400,97,100,93,100),true,false);
        m.TimingUsable=true;
        Check(test.Consider(m).Target==14,"equal durations");
    }
    public static void Main(string[] args) {
        CultureInfo.CurrentCulture=CultureInfo.InvariantCulture;
        Cases();
        if(args.Length==0)return;
        var engine=new CombinedEngine(new CombinedConfig(),0.25);
        var bars=new List<CombinedBarSnap>();
        var marks=new List<CombinedMark>();
        int e=0,p=0;
        foreach(string line in File.ReadLines(args[0])){
            if(line.StartsWith("Index,")) continue;
            string[] x=line.Split(',');
            var b=new CombinedBarSnap { BarIndex=int.Parse(x[0]),Time=DateTime.Parse(x[1]),
                Open=double.Parse(x[2]),High=double.Parse(x[3]),Low=double.Parse(x[4]),Close=double.Parse(x[5]),
                Ema8=double.Parse(x[6]),Ema24=double.Parse(x[7]) };
            b.SepTicks=Math.Abs(b.Ema8-b.Ema24)*4;
            b.RangeTicks=(b.High-b.Low)*4;
            if(bars.Count>=3) {
                var past=bars[bars.Count-3];
                b.Slope8=CombinedEngine.Angle(b.Ema8,past.Ema8,3,0.25);
                b.Slope24=CombinedEngine.Angle(b.Ema24,past.Ema24,3,0.25);
            }
            b.YellowEma8=CombinedEngine.IsYellowEma8(b.Ema8,b.Ema24,b.Slope8,0.25);
            bars.Add(b);
            bool resolved;
            var m=engine.Push(b,out resolved);
            if(m==null)continue;
            m.Id=m.SetupType=="EMA8"?"E"+(++e):"P"+(++p);
            marks.Add(m);
        }
        using(var f=new StreamWriter(args[1])) {
            f.WriteLine(MorningLog.Header);
            foreach(var m in marks) f.WriteLine(MorningLog.Row(m));
        }
        foreach(var q in new[]{engine.Plan,engine.Comparison})
            Console.WriteLine("{0} signals  {1} entries  {2}/{3} goals  {4} ticks  {5} unresolved",
                marks.Count,q.Entries,q.Goals,q.Days,q.Total,q.Unresolved);
    }
}
"""

def read(path):
    with path.open(encoding='utf-8-sig') as f:
        return list(csv.DictReader(f))

def run_engine(folder, *args):
    text = SOURCE.read_text()
    engine = text[text.index('    internal sealed class CombinedConfig'):].rstrip()[:-1]
    (folder/'Check.cs').write_text(HARNESS + engine)
    sdk = subprocess.check_output(['dotnet', '--version'], text=True).split('.')[0]
    (folder/'Check.csproj').write_text(f'<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net{sdk}.0</TargetFramework><NoWarn>0649</NoWarn></PropertyGroup></Project>')
    subprocess.run(['dotnet','run','--',*args],cwd=folder,check=True)

class CombinedTest(unittest.TestCase):
    def test_boundaries_and_replay(self):
        with tempfile.TemporaryDirectory() as folder:
            tmp=Path(folder)
            export=tmp/'audit.csv'
            if not BARS.exists() or not (OUT/'Z_ledger.csv').exists():
                run_engine(tmp)
                self.skipTest('Boundary checks passed. Local MESZ26 fixtures unavailable.')
            run_engine(tmp,BARS,export)
            rows=read(export)
            self.assertEqual(len(rows),489)
            self.assertEqual([(r['Id'],r['Time'],r['Grade'],r['TimingUsable']) for r in rows],
                             [(r['id'],r['day']+' '+r['time'],r['grade'],r['usable']) for r in read(OUT/'Z_signals.csv')])
            reasons={'Open':'Taken', 'Recovery':'Taken', 'Breakout':'Breakout below 10',
                     'Separation':'EMA gap below 10', 'WaitEMA':'EMA must open',
                     'TradeLimit':'Entry limit', 'Goal':'Goal reached'}
            self.assertEqual([(r['Id'],reasons[r['Decision']]) for r in rows],
                             [(r['id'],r['decision']) for r in read(OUT.parent/'mesz26_balance/decisions.csv')])
            ledger=read(OUT/'Z_ledger.csv')
            for prefix,rule in [('', 'baseline / none'),('Test','at_entry / faster_than_last / 12:14')]:
                actual=[(r['Id'],r[prefix+'Number'],r[prefix+'Target'],r[prefix+'Status'].lower(),r[prefix+'ExitTime'],
                         r[prefix+'NetTicks'],r[prefix+'DayNet']) for r in rows if r[prefix+'Number']]
                expected=[tuple(r[k] for k in ('id','n','target','reason','end','pnl','net')) for r in ledger if r['name']==rule]
                self.assertEqual(actual,expected)
            self.assertEqual(sum(int(r['NetTicks'] or 0) for r in rows),242)
            self.assertEqual(sum(int(r['TestNetTicks'] or 0) for r in rows),254)

if __name__=='__main__':
    unittest.main()
