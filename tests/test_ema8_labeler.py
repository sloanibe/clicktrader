"""Run the platform-independent production engine with the .NET SDK."""
from pathlib import Path
import subprocess
import tempfile
import unittest


class LabelerTests(unittest.TestCase):
    def test_quality(self):
        src = (Path(__file__).parents[1] / "RangeBarEma8Labeler.cs").read_text()
        engine = src[src.index("    internal enum Ema8LabelState"):].rstrip()[:-1]
        with tempfile.TemporaryDirectory() as tmp:
            major = subprocess.check_output(["dotnet", "--version"], text=True).split(".")[0]
            Path(tmp, "Tests.csproj").write_text(f"""<Project Sdk="Microsoft.NET.Sdk">
<PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net{major}.0</TargetFramework>
<NoWarn>0649</NoWarn></PropertyGroup></Project>""")
            Path(tmp, "Tests.cs").write_text(HARNESS + engine)
            subprocess.run(["dotnet", "run"], cwd=tmp, check=True)


HARNESS = r"""
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

class Tests {
    static void Check(bool ok) { if (!ok) throw new Exception("Quality check failed"); }
    static Ema8BarSnap Bar(int d, double open, double high, double low, double close, int ms) {
        return new Ema8BarSnap { Time=new DateTime(2026,11,17,7,0,0).AddMilliseconds(ms),
            Open=d*open, Close=d*close, High=d>0?high:-low, Low=d>0?low:-high };
    }
    static Ema8LabelEntry Entry(int d, string grade) {
        var e=new Ema8LabelEntry { Id=42, Direction=d, Time=Bar(d,0,0,0,0,0).Time };
        e.Review.Rating=grade;
        return e;
    }
    static void Replay(int d) {
        var sim=new Ema8Simulator(500);
        var first=Entry(d,"B");
        sim.Consider(Entry(d,"Marginal"));
        sim.Consider(Entry(d,"Research"));
        sim.Consider(first);
        Check(first.Replay.Status=="Open");
        // First opposite close loses money despite intrabar profit.
        Check(!sim.Advance(Bar(d,1,3,-2,-1,200),1,1100));
        Check(first.Replay.FirstProfitMs==200 && !first.Replay.ProbeMs.HasValue);
        var blocked=Entry(d,"A+");
        sim.Consider(blocked);
        Check(blocked.Replay.BlockedBy==42 && blocked.Replay.Status=="Overlap");
        Check(sim.Advance(Bar(d,2,3,-1,0,700),1,1100));
        Check(first.Replay.Status=="Opposite" && first.Replay.Ticks==0 &&
              first.Replay.ExitMs==700 && first.Replay.ProbeMs==700);
        var second=Entry(d,"A");
        sim.Consider(second);
        Check(sim.Advance(Bar(d,3,8,0,1,900),1,1100));
        Check(second.Replay.Status=="Target" && second.Replay.Ticks==7);
        var third=Entry(d,"B");
        sim.Consider(third);
        Check(sim.Advance(Bar(d,-10,-9,-14,-13,500),1,1100));
        Check(third.Replay.Status=="Stop" && third.Replay.Ticks==-14);
        var fourth=Entry(d,"A");
        sim.Consider(fourth);
        Check(sim.Advance(Bar(d,1,8,-15,0,1000),1,1100));
        Check(fourth.Replay.Status=="Ambiguous" && !fourth.Replay.Ticks.HasValue);
        var extended=new Ema8Simulator(500,21);
        var runner=Entry(d,"B");
        extended.Consider(runner);
        Check(!extended.Advance(Bar(d,1,9,1,8,0),1,1100));
        Check(runner.Replay.TimingFlag=="NonAdvancingTimestamp");
        Check(extended.Advance(Bar(d,9,10,3,3,600),1,1100));
        Check(runner.Replay.Status=="Opposite" && runner.Replay.Ticks==3);
        var last=Entry(d,"A");
        sim.Consider(last);
        Check(sim.Advance(Bar(d,2,3,1,1,500),1,700));
        Check(last.Replay.Status=="Unresolved");
        var sb=new StringBuilder();
        second.Review.AppendCsv(sb);
        second.Replay.AppendCsv(sb);
        Check(sb.ToString().Split(',').Length==1+Ema8Review.Header.Split(',').Length+Ema8Replay.Header.Split(',').Length);
    }
    static void Review(int d) {
        var bars=new List<Ema8BarSnap>();
        for (int k=0;k<=25;k++) {
            var b=Bar(d,0,k==14?5:1,-1,0,k*1000);
            b.Ema8=b.Ema24=100;
            bars.Add(b);
        }
        bars[22]=Bar(d,10,17,8,16,22000);
        bars[25]=Bar(d,10,15,9,14,25000);
        bars[25].Slope8=50*d;
        bars[25].Slope24=50*d;
        bars[25].SepTicks=11;
        var ev=new Ema8CandidateEval { OppBars=2, Box30Ticks=14, Box50Ticks=14, Box100Ticks=14,
            Quality=new Ema8Quality { Min8Step=1, Min24Step=1, Impulse=16 } };
        Func<Ema8Review> measure=()=>Ema8Review.Measure(bars,25,d,1,ev,630);
        var r=measure();
        Check(r.Rating=="A+" && r.Wick==12 && r.Body==11 && r.Prior==5*d);
        Check(r.ImpulseSec==3 && r.SetupSec==3 && r.Speed>5);
        ev.Quality.Min8Step=0.3;
        Check(measure().Rating=="A");
        ev.Quality.Min8Step=0.1;
        Check(measure().Rating=="B");
        ev.Box30Ticks=1;
        Check(measure().Reason=="WeakSwing");
        ev.Box30Ticks=14;
        bars[19].Time=new DateTime(2026,11,17,6,29,59);
        Check(measure().Reason=="PreOpenImpulse");
        bars[19].Time=bars[18].Time;
        for(int k=5;k<16;k++) bars[k].Ema8=bars[k].Ema24=0;
        Check(measure().Reason=="Congestion");
        ev.OppBars=3;
        Check(measure().Rating=="Research");
    }
    static void Displacement(int d) {
        var bars=new List<Ema8BarSnap> {
            Bar(d,18,21,17,20,0), Bar(d,20,21,13,14,100), Bar(d,13,19,10,18,200)
        };
        bars[0].Ema8=d*12;
        var flip=bars[2];
        flip.Slope8=d*40; flip.Slope24=d*45; flip.SepTicks=8;
        var ev=new Ema8CandidateEval {Direction=d, OppBars=1, Run24Bars=5, Box30Ticks=10,
            Quality=new Ema8Quality {Min8Step=.1,Min24Step=.1},
            Review=new Ema8Review {Reason="Pattern"}};
        var m=Ema8Displacement.Measure(bars,2,d,1,1);
        Check(m.Close==6 && m.Wick==7 && m.Full==10 && m.Swing==11 && m.Percent==125);
        Check(m.Classify(flip,ev)=="R1");
        bars[0].Ema8=d*20;
        Check(Ema8Displacement.Measure(bars,2,d,1,1).Classify(flip,ev)==null);
        m.Percent=124.99;
        Check(m.Classify(flip,ev)==null);
        ev.OppBars=3;
        Check(m.Classify(flip,ev)=="R3");
        m.Full=9;
        Check(m.Classify(flip,ev)==null);
        m.Full=10;
        ev.Review.Reason="PreOpenImpulse";
        Check(m.Classify(flip,ev)==null);
        ev.Review.Reason="ThreeBar";
        ev.Quality.Min8Step=0;
        Check(m.Classify(flip,ev)==null);
        var e=Entry(d,"Marginal");
        e.Displacement.Research="R1";
        new Ema8Simulator(500).Consider(e);
        Check(e.Replay.Status=="Open");
    }
    static void Main() {
        string note = "A+ short, then \"recovery\"";
        string[] fields = Ema8Csv.ParseRow("37," + Ema8Csv.QuoteNote(note) + ",A+,");
        Check(fields.Length==4 && fields[1]==note && fields[2]=="A+" && fields[3]=="");
        foreach (int d in new [] {1, -1}) {
            Displacement(d);
            Replay(d);
            Review(d);
            var bars = new List<Ema8BarSnap>();
            for (int i = 0; i <= 6; i++)
                bars.Add(new Ema8BarSnap { Ema8=d*i, Ema24=d*(i-12), SepTicks=12,
                    Close=d*(i < 4 ? i+6 : 12-i), Slope8=d*40, Slope24=d*45 });
            var ev = new Ema8CandidateEval { OppBars=2, Box30Ticks=12, Box50Ticks=11, Box100Ticks=10 };
            Func<Ema8Quality> measure = () => Ema8Quality.Measure(bars,6,d,1,3,ev);
            var q = measure();
            Check(q.Rating=="A+" && q.Min8Step==1 && q.Min24Step==1 && q.Impulse==3);
            Check(q.ApproachSteps==2 && q.SwingAge==3 && q.Compression==0);
            ev.Box100Ticks=9;
            Check(measure().Rating=="B");
            ev.Box100Ticks=10;
            bars[5].Ema8=d*3.5;
            bars[5].SepTicks=10.5;
            Check(measure().Rating=="B" && measure().Compression==1.5);
            bars[5].Ema8=d*3.49;
            Check(measure().Rating=="Marginal");
            bars[5].Ema8=d*5;
            bars[6].SepTicks=7.99;
            Check(measure().Rating=="Marginal");
            bars[6].SepTicks=12;
            ev.OppBars=1;
            Check(measure().Rating=="Marginal");
            var sb = new StringBuilder();
            q.AppendCsv(sb);
            Check(sb.ToString().Split(',').Length==1+Ema8Quality.Header.Split(',').Length);
        }
    }
}
"""

if __name__ == "__main__":
    unittest.main()
