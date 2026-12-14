// Compile with the production engine via study.py. Signal time is always a completed bar.
using System;
using System.IO;
using System.Linq;
using System.Globalization;
using System.Collections.Generic;
using V3;

class Extract {
    static double Num(string s) => double.Parse(s, CultureInfo.InvariantCulture);
    static int Color(Ema8BarSnap b) => RangeBarEma8LabelerEngine.BarColor(b);
    static void Main(string[] args) {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        var cfg = new Ema8CandidateConfig { StartTime=630, EndTime=1100, Min8SlopeDegrees=25,
            Min24SlopeDegrees=25, MinSepTicks=5, MinBox50Ticks=0, MinRun24Bars=5 };
        var bars = new List<Ema8BarSnap>();
        foreach (var line in File.ReadLines(args[0]).Skip(1)) {
            var x=line.Split(',');
            int i=bars.Count;
            var b=new Ema8BarSnap {BarIndex=int.Parse(x[0]), Time=DateTime.Parse(x[1]), Open=Num(x[2]),
                High=Num(x[3]),Low=Num(x[4]),Close=Num(x[5]),Ema8=Num(x[6]),Ema24=Num(x[7])};
            if (i>0 && (b.BarIndex!=bars[i-1].BarIndex+1 || b.Time<bars[i-1].Time))
                throw new Exception("Discontinuous chart at "+x[1]);
            b.SepTicks=Math.Abs(b.Ema8-b.Ema24)*4;
            if (i>=3) {
                b.Slope8=RangeBarEma8LabelerEngine.Angle(b.Ema8,bars[i-3].Ema8,3,.25);
                b.Slope24=RangeBarEma8LabelerEngine.Angle(b.Ema24,bars[i-3].Ema24,3,.25);
            }
            bars.Add(b);
        }
        using var w = new StreamWriter(args[1]);
        w.WriteLine("index,time,side,entry,count,close_ticks,wick_ticks,full_ticks,swing_ticks,gap_retraced,fast,slow,sep,pen,step8,step24,compression,impulse,box30,box50,box100,run24,prior_close_clear,touch24,v3,reason,end_index,end_time,exit,ticks,elapsed_ms,heat_before_exit_bar");
        for(int i=120;i<bars.Count;i++) {
            var b=bars[i];
            var e=RangeBarEma8LabelerEngine.Evaluate(bars,i,.25,cfg);
            // Evaluate returns measured features after the direction/time/slope/separation checks.
            if(e.OppBars<1) continue;
            int d=e.Direction;
            int start=i-1;
            while(start>0 && Color(bars[start])==-d) start--;
            int n=i-start-1;
            if(start<3 || bars[start-3].Time < b.Time.Date.AddHours(6.5) ||
                e.Gap8Ticks>1 || e.Pen8Ticks>5.5 || d*(b.Close-b.Ema8)<0 || e.Run24Bars<5) continue;
            if(n!=e.OppBars) throw new Exception("History cap exceeded");
            var prior=bars[start];
            double extreme(Ema8BarSnap z) => d>0?z.Low:z.High;
            double distance(Ema8BarSnap z) => 4*d*(prior.Close-extreme(z));
            double close=double.NegativeInfinity, wick=double.NegativeInfinity;
            double swing=double.NegativeInfinity, trough=double.PositiveInfinity;
            for(int j=start+1;j<i;j++){
                var z=bars[j];
                close=Math.Max(close,4*d*(prior.Close-z.Close));
                wick=Math.Max(wick,distance(z));
                // Largest countertrend excursion from a trend extreme on an EARLIER bar.
                swing=Math.Max(swing,(d>0?-z.Low:z.High)-trough);
                trough=Math.Min(trough,d>0?-z.High:z.Low);
            }
            swing=Math.Max(swing,(d>0?-b.Low:b.High)-trough);
            var full=Math.Max(wick,distance(b));
            double gap=4*d*(prior.Close-prior.Ema8);
            var q=e.Quality;
            var r=e.Review;
            var a=new Ema8LabelEntry {Id=i,Time=b.Time,Direction=d,Close=b.Close,Review=new Ema8Review{Rating="B"}};
            var sim=new Ema8Simulator(500);
            sim.Consider(a);
            double heat=0;
            int k=i+1;
            for(;k<bars.Count;k++){
                var z=bars[k];
                if(sim.Advance(z,.25,1100)) break;
                heat=Math.Max(heat,4*d*(b.Close-extreme(z)));
            }
            var v=a.Replay;
            w.WriteLine(string.Join(",",new object[]{b.BarIndex,b.Time.ToString("yyyy-MM-dd HH:mm:ss.fff"),d>0?"Long":"Short",b.Close,n,close,wick,full,4*swing,gap>0?full/gap:null,
                d*b.Slope8,d*b.Slope24,b.SepTicks,e.Pen8Ticks,q.Min8Step,q.Min24Step,q.Compression,q.Impulse,e.Box30Ticks,e.Box50Ticks,e.Box100Ticks,e.Run24Bars,r.Body,r.Touch24,
                e.IsCandidate?r.Rating:e.IsResearch?"Research":"",r.Reason,k<bars.Count?bars[k].BarIndex:int.MaxValue,
                v.ExitTime?.ToString("yyyy-MM-dd HH:mm:ss.fff"),v.Status,v.Ticks,v.ExitMs,heat}));
        }
    }
}
