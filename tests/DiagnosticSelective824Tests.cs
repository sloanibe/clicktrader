// SDK_STUBS

class DiagnosticStudy : RangeBarDiagnostic
{
    static readonly System.Reflection.BindingFlags Flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
    public DiagnosticStudy(Context c) : base(c) { }
    public void Start() {base.Create();base.StartCalc();}
    public void Update() {base.CalcBar();}
    public int Evaluate() {return (int)typeof(RangeBarDiagnostic).GetMethod("EvaluateSelective824",Flags).Invoke(this,new object[]{.25});}
    System.Collections.IDictionary Captured {get{return (System.Collections.IDictionary)typeof(RangeBarDiagnostic).GetField("m_SnapshotsByBar",Flags).GetValue(this);}}
    public int Count {get{return Captured.Count;}}
    public string Csv()
    {
        var method=typeof(RangeBarDiagnostic).GetMethod("BuildAnalysisCsv",Flags);
        var list=(System.Collections.IList)Activator.CreateInstance(method.GetParameters()[0].ParameterType);
        foreach(object snapshot in Captured.Values) list.Add(snapshot);
        return (string)method.Invoke(this,new object[]{list});
    }
    public string Range(DateTime start,DateTime end,bool full)
    {
        var method=typeof(RangeBarDiagnostic).GetMethod("BuildRangeReport",Flags,null,
            new Type[]{typeof(DateTime),typeof(DateTime),typeof(bool),typeof(string).MakeByRefType()},null);
        return (string)method.Invoke(this,new object[]{start,end,full,null});
    }
}
class SignalStudy : RangeBarEMA824SelectiveBounce
{
    public SignalStudy(Context c):base(c){}
    public void Start(){base.Create();base.StartCalc();}
    public void Update(){base.CalcBar();}
}
class DiagnosticProgram
{
    static int checks;
    static void Check(bool ok,string name){if(!ok)throw new Exception(name);checks++;}
    static double[] Line(double v,double step){var a=new double[10];for(int i=0;i<10;i++)a[i]=v-i*step;return a;}
    static Context Sample(int source,bool shortSide)
    {
        var c=new Context();var b=c.Bars;
        b.Fast=Line(source==24?101.25:103,.25);b.Slow=Line(source==24?100.5:100.25,.25);b.Trend=Line(99,.1);
        b.Open=Line(source==24?100.75:102.75,.25);b.Close=Line(source==24?101.75:103.75,.25);
        b.Low=Line(source==24?100.5:102.5,-.25);b.High=Line(source==24?102:104,-.25);
        b.Info.Name="MESZ26";b.Time[0]=new DateTime(2026,11,12,6,45,0);
        if(shortSide)
        {
            for(int i=0;i<10;i++)
            {
                b.Fast[i]=-b.Fast[i];b.Slow[i]=-b.Slow[i];b.Trend[i]=-b.Trend[i];
                b.Open[i]=-b.Open[i];b.Close[i]=-b.Close[i];double l=b.Low[i];b.Low[i]=-b.High[i];b.High[i]=-l;
            }
        }
        return c;
    }
    static Dictionary<string,string> Row(string csv)
    {
        var lines=csv.Trim().Split('\n');var h=lines[0].Trim().Split(',');var v=lines[1].Trim().Split(',');
        Check(h.Length==73 && v.Length==73,"CSV column alignment");
        Check(h[47]=="TargetStopResult","Existing CSV column order retained");
        Check(h[62]=="Selective824DirectionalRsi" && h[63]=="ManualTradeId" && h[72]=="ManualTradeExitMode","Manual trade columns appended");
        var r=new Dictionary<string,string>();for(int i=0;i<h.Length;i++)r[h[i]]=v[i];return r;
    }
    static void Warm(DiagnosticStudy d,Context c,bool falling)
    {
        int bar=c.Bars.CurrentBar;DateTime time=c.Bars.Time[0];double close=c.Bars.Close[0];
        c.Bars.Time[0]=new DateTime(2026,11,12,3,0,0);
        for(int i=1;i<=29;i++){c.Bars.CurrentBar=i;c.Bars.Close[0]=close+(falling?1:-1)*(29-i)*.25;d.Evaluate();d.Evaluate();}
        c.Bars.CurrentBar=bar;c.Bars.Time[0]=time;c.Bars.Close[0]=close;
    }
    static void Tests(string folder)
    {
        foreach(int source in new int[]{8,24}) foreach(bool shortSide in new bool[]{false,true})
        {
            var c=Sample(source,shortSide);var d=new DiagnosticStudy(c);d.Start();Warm(d,c,shortSide);
            int expected=(source==8?1:2)*(shortSide?-1:1);
            Check(d.Evaluate()==expected,"Expected source and direction");d.Update();d.Update();
            Check(d.Count==1,"Repeated callbacks replace snapshot");var r=Row(d.Csv());
            Check(r["Selective824Signal"]==expected.ToString(),"CSV signal");
            Check(r["Selective824Direction"]==(shortSide?"-1":"1"),"CSV direction");
            Check(r["Selective824Sources"]==source.ToString(),"CSV source label");
            Check(r["Selective824Ema8"]==(source==8?"True":"False") && r["Selective824Ema24"]==(source==24?"True":"False"),"CSV source flags");
            Check(r["Selective824StartTime"]=="645" && r["Selective824EndTime"]=="1400" &&
                r["Selective824Minimum8SeparationTicks"]=="11.000000" && r["Selective824Minimum24SlopeDegrees"]=="30.000000","CSV configuration");
            Check(r["Selective824MinimumCurrent8SlopeDegrees"]=="40.000000" && r["Selective824Use8RsiFilter"]=="True" &&
                r["Selective824RsiLength"]=="28" && r["Selective824Minimum8DirectionalRsi"]=="60.000000","New default settings exported");
            Check(r["Selective824DirectionalRsi"]=="100.000000","Aligned RSI exported for long/short");
            d.ExportDirectory=folder;
            string report=d.Range(c.Bars.Time[0],c.Bars.Time[0],true);
            Check(report.Contains("1 unique signal bars") && report.Contains("Selective 824: "+expected),"Full chart signal summary");
            Check(report.Contains("RANGEBAR-8-24 EMA SELECTIVE BOUNCE"),"Per-bar selective section");
            c.Bars.CurrentBar++;d.Update();Check(d.Count==2,"Same timestamp bars remain distinct");
            c.Bars.Time[0]=c.Bars.Time[0].AddMinutes(1);c.Bars.CurrentBar++;d.Update();
            report=d.Range(c.Bars.Time[0],c.Bars.Time[0],false);
            Check(report.Contains("1 unique signal bars"),"Selected-range summary");
            c.Bars.Status=EBarState.Open;c.Bars.CurrentBar++;d.Update();Check(d.Count==3 && d.Evaluate()==0,"Forming bar excluded");
            c.Bars.Status=EBarState.Close;c.Bars.CurrentBar=9;Check(d.Evaluate()==0,"Selective warmup matches indicator");
        }
        var x=Sample(8,false);var study=new DiagnosticStudy(x);study.Start();Warm(study,x,false);
        x.Bars.Time[0]=new DateTime(2026,11,12,6,44,59);study.Update();var row=Row(study.Csv());
        Check(row["Selective824Signal"]=="0" && row["Selective824Sources"]=="NONE" && row["Selective824Direction"]=="0","No pre-window selective signal");
        Check(row["Ema8Bounce"]=="True","Baseline signal retained outside selective window");
        x.Bars.Time[0]=new DateTime(2026,11,12,14,0,0);Check(study.Evaluate()==0,"End time exclusive");
        x.Bars.Time[0]=new DateTime(2026,11,12,6,45,0);study.Selective824Minimum8SeparationTicks=11.1;Check(study.Evaluate()==0,"Custom gap honored");
        study.Selective824Minimum8SeparationTicks=11;study.Selective824StartTime=700;Check(study.Evaluate()==0,"Custom start honored");
        x=Sample(24,false);study=new DiagnosticStudy(x);study.Start();study.Selective824Minimum24SlopeDegrees=45.1;Check(study.Evaluate()==0,"Custom slope honored");
        x=Sample(8,false);study=new DiagnosticStudy(x);study.Selective824StartTime=1260;
        bool rejected=false;try{study.Start();}catch(ArgumentException){rejected=true;}Check(rejected,"Invalid HHmm rejected");
        // Reduced gap allows both sources; one signed bit mask must preserve both.
        x=Sample(24,false);x.Bars.Fast=Line(101.5,.25);x.Bars.Close[0]=102;x.Bars.Low[1]=100.75;x.Bars.Low[2]=101;
        study=new DiagnosticStudy(x);study.Selective824Minimum8SeparationTicks=4;study.Start();Warm(study,x,false);study.Update();row=Row(study.Csv());
        Check(row["Selective824Signal"]=="3" && row["Selective824Sources"]=="8+24" && row["Selective824Ema8"]=="True" && row["Selective824Ema24"]=="True","Both sources exported");
        x=Sample(8,false);study=new DiagnosticStudy(x);study.Start();study.Update();row=Row(study.Csv());
        Check(row["Selective824Signal"]=="0" && row["Selective824Rsi"]=="" && row["Selective824DirectionalRsi"]=="","Warmup RSI exported blank; EMA8 suppressed");
        study.Selective824Use8RsiFilter=false;study.Update();row=Row(study.Csv());
        Check(row["Selective824Signal"]=="1","Diagnostic RSI filter can be disabled");
        x=Sample(24,false);study=new DiagnosticStudy(x);study.Start();study.Update();row=Row(study.Csv());
        Check(row["Selective824Signal"]=="2" && row["Selective824Rsi"]=="","EMA24 unaffected by RSI warmup");
        x=Sample(8,false);study=new DiagnosticStudy(x);study.Start();Warm(study,x,true);study.Update();row=Row(study.Csv());
        Check(row["Selective824Signal"]=="0" && row["Selective824DirectionalRsi"]=="0.000000","Weak aligned RSI blocks EMA8");
        foreach(int source in new int[]{8,24})
        {x=Sample(source,false);study=new DiagnosticStudy(x);study.Selective824MinimumCurrent8SlopeDegrees=46;study.Start();Warm(study,x,false);study.Update();row=Row(study.Csv());
         Check(row["Selective824Signal"]=="0","Current fast slope required for both sources");}
        TestManualTradeOverlay(folder);
        Console.WriteLine("PASS: "+checks+" full diagnostic/export checks");
    }
    static void TestManualTradeOverlay(string folder)
    {
        string manualDir=Path.Combine(folder,"manual_trades_test");
        Directory.CreateDirectory(manualDir);
        var c=Sample(8,false);var d=new DiagnosticStudy(c);
        d.ExportDirectory=folder;
        d.ManualTradeDirectory=manualDir;
        d.Start();
        DateTime t0=new DateTime(2026,12,9,17,45,0,500);
        // Capture 5 bars: bar 10..14; trade 1 enters bar 11 (Short), exits bar 13; trade 2 enters bar 14 (Long, Open)
        for(int k=0;k<5;k++)
        {
            c.Bars.CurrentBar=10+k;
            c.Bars.Time[0]=t0.AddSeconds(k*10);
            c.Bars.Open[0]=7200-k;c.Bars.High[0]=7201-k;c.Bars.Low[0]=7199-k;c.Bars.Close[0]=7199.5-k;
            d.Update();
        }
        string csvFile=Path.Combine(manualDir,"ManualTrades_2026-12-09_174500_test.csv");
        File.WriteAllText(csvFile,
            "Contract,Direction,Status,EntryBarIndex,EntryTime,EntrySessionDate,EntryPrice,EntryOpen,EntryHigh,EntryLow,RangeTicks,TickSize,Contracts,RoundTripCostDollars,ExitMode,ExitBarIndex,ExitTime,ExitSessionDate,ExitPrice,ExitReason,GrossTicks,NetPnlDollars\r\n"+
            "\"MESZ26\",Short,Closed,10,2026-12-09 17:45:10.500,2026-12-09,7198.5,7199,7200,7198,8,0.25,1,0,Profitable opposite-color close,12,2026-12-09 17:45:30.500,2026-12-09,7196,\"profitable opposite-color close\",10,12.50\r\n"+
            "\"MESZ26\",Long,Open,13,2026-12-09 17:45:40.500,2026-12-09,7195.5,7196,7197,7195,8,0.25,1,0,One-range target,,,,,,,\r\n");

        string report=d.Range(t0,t0.AddSeconds(40),true);
        Check(report.Contains("MANUAL TRADES SUMMARY"),"Manual trades summary header");
        Check(report.Contains("Matched in range: 2 trade(s) (1 closed, 1 open/other; 1W/0L; Gross +10t; Net +$12.50)"),"Manual trades summary tally");
        Check(report.Contains("#1 [Short | Closed] Entry bar 11"),"Closed trade matched to bar 11");
        Check(report.Contains("-> Exit bar 13"),"Closed trade exit matched to bar 13");
        Check(report.Contains("#2 [Long | Open] Entry bar 14"),"Open trade matched to bar 14");

        var csvLines=d.Csv().Trim().Split('\n');
        var headers=csvLines[0].Trim().Split(',');
        int idIdx=Array.IndexOf(headers,"ManualTradeId"),evIdx=Array.IndexOf(headers,"ManualTradeEvent"),
            dirIdx=Array.IndexOf(headers,"ManualTradeDirection"),pnlIdx=Array.IndexOf(headers,"ManualTradeNetPnlDollars"),
            barIdx=Array.IndexOf(headers,"BarNumber");
        var eventsByBar=new Dictionary<string,string>();
        for(int i=1;i<csvLines.Length;i++)
        {
            var cols=csvLines[i].Trim().Split(',');
            eventsByBar[cols[barIdx]]=cols[idIdx]+":"+cols[evIdx]+":"+cols[dirIdx]+":"+cols[pnlIdx];
        }
        Check(eventsByBar["10"]==":::","Bar 10 flat");
        Check(eventsByBar["11"]=="1:ENTRY:Short:12.50","Bar 11 trade 1 entry");
        Check(eventsByBar["12"]=="1:IN_TRADE:Short:12.50","Bar 12 trade 1 in_trade");
        Check(eventsByBar["13"]=="1:EXIT:Short:12.50","Bar 13 trade 1 exit");
        Check(eventsByBar["14"]=="2:ENTRY:Long:","Bar 14 trade 2 open entry");

        // Header-only newest CSV (all trades deleted) must NOT fall back to older file
        System.Threading.Thread.Sleep(50);
        string clearedFile=Path.Combine(manualDir,"ManualTrades_2026-12-09_175000_cleared.csv");
        File.WriteAllText(clearedFile,"Contract,Direction,Status,EntryBarIndex,EntryTime,EntrySessionDate,EntryPrice,EntryOpen,EntryHigh,EntryLow,RangeTicks,TickSize,Contracts,RoundTripCostDollars,ExitMode,ExitBarIndex,ExitTime,ExitSessionDate,ExitPrice,ExitReason,GrossTicks,NetPnlDollars\r\n");
        string clearedReport=d.Range(t0,t0.AddSeconds(40),true);
        Check(clearedReport.Contains("Matched in range: 0 trade(s)"),"Cleared newest file suppresses stale runs");
    }
    static void Main(string[] args)
    {
        Tests(args[1]);var c=Sample(8,false);var d=new DiagnosticStudy(c);d.Start();var chart=new SignalStudy(c);chart.Start();var reference=new ReferenceRsi();int count=0,signals=0;
        using(var output=new StreamWriter(args[2]))
        foreach(string line in File.ReadLines(args[0]))
        {
            var v=line.Split(',');var b=c.Bars;b.CurrentBar=Int32.Parse(v[0]);b.Time[0]=DateTime.Parse(v[1],CultureInfo.InvariantCulture);
            var arrays=new double[][]{b.Fast,b.Slow,b.Open,b.Low,b.High,b.Close};
            for(int a=0;a<6;a++)for(int j=0;j<10;j++)arrays[a][j]=Double.Parse(v[2+a*10+j],CultureInfo.InvariantCulture);
            reference.Add(b.Close[0]);
            int actual=d.Evaluate();int before=c.Arrows.Count;chart.Update();chart.Update();int chartSignal=0;
            if(c.Arrows.Count>before){string label=c.Texts[c.Texts.Count-1].Text;int flags=label=="8"?1:label=="24"?2:3;
                chartSignal=(c.Arrows[c.Arrows.Count-1].Down?-1:1)*flags;}
            if(actual!=chartSignal)throw new Exception("Diagnostic/chart arrow mismatch at "+v[0]);
            int expected=RangeBarEMA824SelectiveBounceRules.Evaluate(b.Fast,b.Slow,.25,b.Open[0],b.Low[0],b.High[0],b.Close[0],
                b.Low[1],b.Low[2],b.High[1],b.High[2],b.Time[0],645,1400,11,30);
            int direction=Math.Sign(expected),flagsExpected=Math.Abs(expected);
            double angle=direction*Math.Atan2(b.Fast[0]-b.Fast[3],.75)*180/Math.PI;
            if(angle<40)flagsExpected=0;
            double aligned=direction>0?reference.Value:100-reference.Value;
            if(Double.IsNaN(aligned) || aligned<60-1e-10)flagsExpected&=~1;
            expected=b.CurrentBar<10?0:direction*flagsExpected;
            if(actual!=expected)throw new Exception("Replay mismatch at "+v[0]);
            output.WriteLine(v[0]+","+actual);count++;if(actual!=0)signals++;
        }
        Console.WriteLine("PASS: "+count+" diagnostic/indicator replay comparisons; "+signals+" signal bars");
    }
}
