using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using PowerLanguage;
using PowerLanguage.Indicator;

// Minimal SDK surface for executing the actual indicator's display lifecycle.
// The separate SDK compile checks these calls against the installed platform.
namespace PowerLanguage
{
    public class InputAttribute : Attribute { }
    public class SameAsSymbolAttribute : Attribute { public SameAsSymbolAttribute(bool x) { } }
    public class RecoverDrawingsAttribute : Attribute { public RecoverDrawingsAttribute(bool x) { } }
    public class UpdateOnEveryTickAttribute : Attribute { public UpdateOnEveryTickAttribute(bool x) { } }
    public enum EBarState { Open, Close }
    public enum EPlotShapes { Line }
    public enum ETextStyleH { Center }
    public enum ETextStyleV { Below, Above }
    public class ChartPoint { public int Bar; public double Price; public ChartPoint(int b,double p) { Bar=b;Price=p; } }
    public class IDrawObject { public bool Deleted; public void Delete() { Deleted=true; } }
    public class IArrowObject : IDrawObject { public Color Color; public int Size; public bool Down; public ChartPoint Point; }
    public class ITextObject : IDrawObject { public Color Color; public int Size; public ETextStyleH HStyle; public ETextStyleV VStyle; public string Text; public ChartPoint Point; }
    public class PlotAttributes { public string Name; public PlotAttributes(string n,EPlotShapes s,Color c,Color b,int w,int x,bool y) {Name=n;} }
    public class IPlotObject { public double Value; public void Set(double x) { Value=x; } }
    public class InfoData { public int MinMove=1,PriceScale=4; }
    public class BarData
    {
        public int CurrentBar=100; public EBarState Status=EBarState.Close;
        public InfoData Info=new InfoData(); public double[] Open,Low,High,Close,Fast,Slow;
        public DateTime[] Time=new DateTime[1];
    }
    public class Context
    {
        public BarData Bars=new BarData();
        public List<IPlotObject> Plots=new List<IPlotObject>();
        public List<IArrowObject> Arrows=new List<IArrowObject>();
        public List<ITextObject> Texts=new List<ITextObject>();
    }
    public class Arrows
    {
        Context c; public Arrows(Context x) {c=x;}
        public IArrowObject Create(ChartPoint p,bool down) {var x=new IArrowObject {Point=p,Down=down};c.Arrows.Add(x);return x;}
    }
    public class Texts
    {
        Context c; public Texts(Context x) {c=x;}
        public ITextObject Create(ChartPoint p,string t) {var x=new ITextObject {Point=p,Text=t};c.Texts.Add(x);return x;}
    }
    public class IndicatorObject
    {
        public Context TestContext; protected BarData Bars; protected Arrows DrwArrow; protected Texts DrwText;
        public IndicatorObject(object c) {TestContext=(Context)c;Bars=TestContext.Bars;DrwArrow=new Arrows(TestContext);DrwText=new Texts(TestContext);}
        protected IPlotObject AddPlot(PlotAttributes a) {var p=new IPlotObject();TestContext.Plots.Add(p);return p;}
        protected virtual void Create() { } protected virtual void StartCalc() { }
        protected virtual void CalcBar() { } protected virtual void Destroy() { }
    }
}
namespace PowerLanguage.Function
{
    public class XAverage
    {
        IndicatorObject owner; public int Length; public double[] Price;
        public XAverage(IndicatorObject x) {owner=x;}
        public double this[int i] {get {return (Length==8?owner.TestContext.Bars.Fast:owner.TestContext.Bars.Slow)[i];}}
    }
}

// Independent RSI reference: smoothed net change / smoothed absolute change.
class ReferenceRsi
{
    int count;bool ready;double previous,net,total;
    public double Value=Double.NaN;
    public void Add(double close)
    {
        if(!ready){previous=close;ready=true;return;}
        double delta=close-previous;previous=close;
        if(count<28){net+=delta/28;total+=Math.Abs(delta)/28;count++;if(count<28)return;}
        else{net=(net*27+delta)/28;total=(total*27+Math.Abs(delta))/28;}
        Value=total>0?50*(1+net/total):50;
    }
}

// REFERENCE_ENGINES

class TestStudy : RangeBarEMA824SelectiveBounce
{
    public TestStudy(Context c) : base(c) { }
    public void Start() {base.Create();base.StartCalc();}
    public void Update() {base.CalcBar();}
    public void Finish() {base.Destroy();}
}
class Program
{
    static int checks;
    static void Check(bool value,string name) {if(!value)throw new Exception(name);checks++;}
    static double[] Line(double current,double step) {var a=new double[10];for(int i=0;i<10;i++)a[i]=current-i*step;return a;}
    static Context Sample(bool twentyfour)
    {
        var c=new Context();var b=c.Bars;
        b.Fast=Line(twentyfour?101.25:103,.25);
        b.Slow=Line(twentyfour?100.5:100.25,.25);
        b.Open=new double[]{twentyfour?100.75:102.75};b.Close=new double[]{twentyfour?101.75:103.75};
        b.Low=new double[]{twentyfour?100.5:102.5,102.75,103};
        b.High=new double[]{twentyfour?102:104,104.25,104.5};
        b.Time[0]=new DateTime(2026,11,12,6,45,0);return c;
    }
    static int Eval(Context c,double gap,double slope)
    {
        var b=c.Bars;
        return RangeBarEMA824SelectiveBounceRules.Evaluate(b.Fast,b.Slow,.25,b.Open[0],b.Low[0],b.High[0],b.Close[0],
            b.Low[1],b.Low[2],b.High[1],b.High[2],b.Time[0],645,1400,gap,slope);
    }
    static Context Mirror(Context c)
    {
        var b=c.Bars;
        for(int i=0;i<10;i++){b.Fast[i]=-b.Fast[i];b.Slow[i]=-b.Slow[i];}
        double[] oldLow=b.Low;b.Low=new double[b.High.Length];b.High=new double[oldLow.Length];
        // Current OHLC and preceding extremes reflect around zero.
        var original=Sample(b.Fast[0]==-101.25).Bars;
        for(int i=0;i<b.Low.Length;i++)b.Low[i]=-original.High[i];
        for(int i=0;i<b.High.Length;i++)b.High[i]=-original.Low[i];
        b.Open[0]=-b.Open[0];b.Close[0]=-b.Close[0];return c;
    }
    static void Tests()
    {
        Check(Eval(Sample(false),11,30)==1,"EMA8 long");
        Check(Eval(Mirror(Sample(false)),11,30)==-1,"EMA8 short");
        Check(Eval(Sample(true),11,30)==2,"EMA24 long");
        Check(Eval(Mirror(Sample(true)),11,30)==-2,"EMA24 short");
        Check(Eval(Sample(false),11.001,30)==0,"EMA8 gap threshold");
        Check(Eval(Sample(true),11,45)==2,"Current EMA24 threshold inclusive");
        Check(Eval(Sample(true),11,45.001)==0,"Current EMA24 threshold fails");
        var c=Sample(false);c.Bars.Open[0]=c.Bars.Close[0];Check(Eval(c,11,30)==1,"EMA8 doji accepted");
        c=Sample(true);c.Bars.Open[0]=c.Bars.Close[0];Check(Eval(c,11,30)==0,"EMA24 doji excluded");
        c=Sample(false);c.Bars.Low[1]=c.Bars.Low[0];Check(Eval(c,11,30)==0,"Both previous lows required");
        c=Sample(false);c.Bars.High[0]-=.25;Check(Eval(c,11,30)==0,"Only six-tick bars");
        c=Sample(false);c.Bars.Time[0]=new DateTime(2026,11,12,6,44,59);Check(Eval(c,11,30)==0,"Before start");
        c.Bars.Time[0]=new DateTime(2026,11,12,13,59,59);Check(Eval(c,11,30)==1,"Before cutoff");
        c.Bars.Time[0]=new DateTime(2026,11,12,14,0,0);Check(Eval(c,11,30)==0,"Cutoff excluded");
        Check(!RangeBarEMA824SelectiveBounceRules.ValidTime(1260),"Invalid HHmm");
        c=Sample(false);var s=new TestStudy(c);s.Use8RsiFilter=false;s.Start();
        c.Bars.Time[0]=new DateTime(2026,11,12,6,0,0);s.Update();
        Check(c.Plots.Count==2 && c.Plots[0].Value==103 && c.Plots[1].Value==100.25,"Both EMA lines outside signal hours");
        Check(c.Arrows.Count==0,"No pre-window signal");
        c.Bars.Time[0]=new DateTime(2026,11,12,6,45,0);c.Bars.Status=EBarState.Open;s.Update();
        Check(c.Arrows.Count==0,"No live-bar arrow");
        c.Bars.Status=EBarState.Close;s.Update();s.Update();
        Check(c.Arrows.Count==1,"Duplicate close suppressed");
        Check(c.Arrows[0].Point.Bar==100 && c.Texts[0].Text=="8","Bar-anchored EMA8 label");
        c.Bars.CurrentBar=101;s.Update();
        Check(c.Arrows.Count==2,"Multiple qualifying signals same day");
        Check(c.Arrows[1].Point.Bar==101,"Equal timestamps retain distinct bars");
        s.ShowEMALines=false;s.Update();Check(Double.IsNaN(c.Plots[0].Value),"Lines can be hidden");
        s.ShowDisplay=false;s.Update();Check(c.Arrows[0].Deleted && c.Arrows[1].Deleted,"Owned drawings cleared");
        s.Finish();
        c=Sample(true);c.Bars.Fast=Line(101.5,.25);c.Bars.Close[0]=102;
        c.Bars.Low[1]=100.75;c.Bars.Low[2]=101;
        Check(Eval(c,4,30)==3,"Both setup flags on one bar");
        s=new TestStudy(c);s.Minimum8SeparationTicks=4;s.Use8RsiFilter=false;s.Start();s.Update();s.Update();
        Check(c.Arrows.Count==1 && c.Texts[0].Text=="8+24","Shared signal drawn once");
        s.Finish();
        c=Sample(true);s=new TestStudy(c);s.Use8RsiFilter=false;s.Start();s.Update();
        Check(c.Texts[0].Text=="24" && c.Arrows[0].Color==Color.DarkViolet,"EMA24 label/color");
        s.Finish();
        Console.WriteLine("PASS: "+checks+" actual indicator/engine checks");
    }
    static void Warm(TestStudy study,Context c,bool falling)
    {
        int bar=c.Bars.CurrentBar;DateTime time=c.Bars.Time[0];double close=c.Bars.Close[0];
        c.Bars.Time[0]=new DateTime(2026,11,12,3,0,0);
        for(int i=1;i<=29;i++)
        {c.Bars.CurrentBar=i;c.Bars.Close[0]=close+(falling?1:-1)*(29-i)*.25;study.Update();study.Update();}
        c.Bars.Close[0]=close;c.Bars.CurrentBar=bar;c.Bars.Time[0]=time;
    }
    static void ConfirmationTests()
    {
        var r=new Selective824WilderRsi();r.Reset(28);
        for(int i=0;i<28;i++)r.Update(i,100+i);
        Check(Double.IsNaN(r.Value),"RSI waits for 28 completed changes");
        r.Update(28,128);Check(r.Value==100,"All gains RSI100");
        r.Update(28,0);Check(r.Value==100,"Repeated close cannot advance RSI");
        r.Reset(28);for(int i=0;i<=28;i++)r.Update(i,100);Check(r.Value==50,"Flat RSI50");
        r.Reset(28);for(int i=0;i<=28;i++)r.Update(i,100-i);Check(r.Value==0,"All losses RSI0");
        var c=Sample(false);var study=new TestStudy(c);study.Start();
        Check(study.MinimumCurrent8SlopeDegrees==40 && study.Use8RsiFilter && study.RsiLength==28 && study.Minimum8DirectionalRsi==60,"New defaults");
        study.Update();Check(c.Arrows.Count==0,"EMA8 waits for RSI readiness");
        c=Sample(false);study=new TestStudy(c);study.Start();study.ShowDisplay=false;Warm(study,c,false);
        study.ShowDisplay=true;study.Update();Check(c.Arrows.Count==1,"Hidden/off-hours bars warm RSI");
        study.Update();Check(c.Arrows.Count==1,"RSI/filter callback idempotence");
        study.Start();study.Update();Check(c.Arrows[0].Deleted && c.Arrows.Count==1,"Recalculation resets RSI and drawings");
        c=Mirror(Sample(false));study=new TestStudy(c);study.Start();Warm(study,c,true);study.Update();
        Check(c.Arrows.Count==1 && c.Arrows[0].Down,"Short RSI <=40 accepted");
        c=Sample(false);study=new TestStudy(c);study.Start();Warm(study,c,true);study.Update();Check(c.Arrows.Count==0,"Long weak RSI rejected");
        c=Mirror(Sample(false));study=new TestStudy(c);study.Start();Warm(study,c,false);study.Update();Check(c.Arrows.Count==0,"Short strong RSI rejected");
        c=Sample(true);study=new TestStudy(c);study.Start();study.Update();Check(c.Arrows.Count==1,"EMA24 independent of RSI readiness");
        c=Sample(true);study=new TestStudy(c);study.MinimumCurrent8SlopeDegrees=46;study.Start();study.Update();Check(c.Arrows.Count==0,"Current slope applies to EMA24");
        c=Sample(false);study=new TestStudy(c);study.MinimumCurrent8SlopeDegrees=46;study.Start();Warm(study,c,false);study.Update();Check(c.Arrows.Count==0,"Current slope applies to EMA8");
        double[] f=Line(103,.25);
        Check(RangeBarEMA824SelectiveBounceRules.ApplyConfirmations(1,f,.25,60,45,true,60)==1,"Slope/long RSI inclusive boundaries");
        Check(RangeBarEMA824SelectiveBounceRules.ApplyConfirmations(-1,Line(-103,-.25),.25,40,45,true,60)==-1,"Short RSI inclusive boundary");
        Check(RangeBarEMA824SelectiveBounceRules.ApplyConfirmations(3,f,.25,50,40,true,60)==2,"Failed EMA8 RSI preserves EMA24 source");
        Check(RangeBarEMA824SelectiveBounceRules.ApplyConfirmations(1,f,.25,Double.NaN,40,false,60)==1,"RSI filter can be disabled");
        c=Sample(false);study=new TestStudy(c);study.RsiLength=0;bool invalid=false;
        try{study.Start();}catch(ArgumentException){invalid=true;}Check(invalid,"Invalid RSI length rejected");
        c=Sample(false);study=new TestStudy(c);study.MinimumCurrent8SlopeDegrees=90;invalid=false;
        try{study.Start();}catch(ArgumentException){invalid=true;}Check(invalid,"Invalid slope rejected");
        c=Sample(false);study=new TestStudy(c);study.Minimum8DirectionalRsi=101;invalid=false;
        try{study.Start();}catch(ArgumentException){invalid=true;}Check(invalid,"Invalid RSI level rejected");
        Console.WriteLine("PASS: "+checks+" total indicator/engine checks including confirmations");
    }
    static void Replay(string input,string output)
    {
        int count=0;var ctx=Sample(false);var study=new TestStudy(ctx);study.Start();var reference=new ReferenceRsi();
        using(var writer=new StreamWriter(output))foreach(string line in File.ReadLines(input))
        {
            string[] x=line.Split(',');double[][] v=new double[6][];
            for(int k=0;k<6;k++){v[k]=new double[10];for(int j=0;j<10;j++)v[k][j]=Double.Parse(x[2+k*10+j],CultureInfo.InvariantCulture);}
            DateTime t=DateTime.Parse(x[1],CultureInfo.InvariantCulture);
            double[] f=v[0],s=v[1],o=v[2],l=v[3],h=v[4],c=v[5];
            ctx.Bars.CurrentBar=Int32.Parse(x[0]);ctx.Bars.Time[0]=t;
            ctx.Bars.Fast=f;ctx.Bars.Slow=s;ctx.Bars.Open=o;ctx.Bars.Low=l;ctx.Bars.High=h;ctx.Bars.Close=c;
            reference.Add(c[0]);int priorCount=ctx.Arrows.Count;study.Update();study.Update();
            int actual=0;
            if(ctx.Arrows.Count>priorCount){int flags=ctx.Texts[ctx.Texts.Count-1].Text=="8"?1:ctx.Texts[ctx.Texts.Count-1].Text=="24"?2:3;
                actual=(ctx.Arrows[ctx.Arrows.Count-1].Down?-1:1)*flags;}
            var old8=new Reference8.Fixture();old8.Setup(f,s,o,l,h,c);
            int d=f[0]>s[0]?1:f[0]<s[0]?-1:0;
            bool window=RangeBarEMA824SelectiveBounceRules.InWindow(t,645,1400) && Math.Abs((h[0]-l[0])/.25-6)<.00001;
            bool a=window && old8.Evaluate() && Math.Abs(f[0]-s[0])/.25>=11;
            bool b=window && Reference24.Range24BounceRules.Evaluate(f,s,.25,o[0],l[0],h[0],c[0])!=0 &&
                d*Math.Atan2(s[0]-s[3],.75)*180/Math.PI>=30;
            double currentFast=d*Math.Atan2(f[0]-f[3],.75)*180/Math.PI;
            bool currentPass=currentFast>=40;
            double aligned=d>0?reference.Value:100-reference.Value;
            a=a && currentPass && !Double.IsNaN(aligned) && aligned>=60-1e-10;
            b=b && currentPass;
            int expected=ctx.Bars.CurrentBar<10?0:d*((a?1:0)|(b?2:0));
            if(actual!=expected)throw new Exception("Replay mismatch bar "+x[0]+": "+actual+" vs "+expected);
            writer.WriteLine(x[0]+","+actual);count++;
        }
        Console.WriteLine("PASS: "+count+" comparisons with original baseline source plus selective filters");
    }
    static void Main(string[] args) {Tests();ConfirmationTests();if(args.Length==2)Replay(args[0],args[1]);}
}
