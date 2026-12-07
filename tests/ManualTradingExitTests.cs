using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows.Forms;

class ManualTradingExitTests
{
    int RangeSizeTicks, Contracts = 1, SessionStartHour = 6, SessionStartMinute = 30;
    string TradeExportDirectory;
    string m_TradeExportContract = "Test,Contract";
    string m_TradeExportPath;
    // SPREAD_CONSTANT
    void PublishDrawings() { }
    double RoundTripCostDollars, m_TickSize = .25, m_BigPointValue = 5;
    enum EBarState { Open, Inside, Close }
    class BarValue { public int Number; public DateTime Time; public double Open, High, Low, Close; }
    class ManualTrade {
        public int EntryBar = 10, Direction, RangeTicks, LastClosedBarProcessed = 10, ExitBar;
        public double EntryPrice = 100, EntryOpen, EntryHigh = 100.75, EntryLow = 99.25, TargetPrice, BestExitQuote, StopPrice, ExitPrice;
        public DateTime EntryTime, ExitTime, SessionDate;
        public string ExitReason;
        public bool UseProfitTarget, IsClosed;
        public int LiveBarProcessed = -1;
    }
    class Cursor { public int Current = 12; }
    class BarData {
        public Cursor FullSymbolData = new Cursor();
        public EBarState Status = EBarState.Inside;
        public double[] Open = {100}, High = {100}, Low = {100}, Close = {100};
        public DateTime[] Time = {new DateTime(2026, 10, 18, 8, 0, 0)};
    }
    readonly BarData Bars = new BarData();
    readonly Dictionary<int, BarValue> m_CompletedBars = new Dictionary<int, BarValue>();
    readonly List<ManualTrade> m_Trades = new List<ManualTrade>();
    int m_FirstCompletedBar = Int32.MaxValue, m_LastCompletedBar = -1;
    ManualTrade m_ActiveTrade;
    int m_ArrowCleanupGeneration;
    int drawingClears;
    static class ExecInfo { public const int BaseDataNumber = 1; }
    static class Output { public static void WriteLine(string text) { } }
    struct MouseClickArgs {
        public MouseButtons buttons;
        public Keys keys;
        public ChartPoint point;
        public int bar_number, data_number;
    }
    bool leftMouseDown;
    bool IsHeld(Keys keys, Keys key) { return keys == key || (key == Keys.LButton && leftMouseDown); }
    void ShowStatus(ChartPoint point, string message) { }
    void ClearStatus() { }
    void ClearTradeDrawings() { drawingClears++; }

    sealed class Timer : IDisposable {
        public static Timer Active;
        public int Interval { get; set; }
        public event EventHandler Tick;
        public void Start() { Active = this; }
        public void Stop() { if (Active == this) Active = null; }
        public void Dispose() { }
        public void Fire() { Tick(this, EventArgs.Empty); }
    }
    sealed class Toolbar {
        readonly Queue<Action<ToolStrip>> callbacks = new Queue<Action<ToolStrip>>();
        public void AccessToolBarAsync(Action<ToolStrip> action) { callbacks.Enqueue(action); }
        public void Dispatch() { callbacks.Dequeue()(null); }
    }
    readonly Toolbar ChartToolBar = new Toolbar();

    enum EDrawingSource { CurrentTech, AnyTechOrManual }
    enum ETLStyle { ToolDashed }
    enum ETextStyleH { Right }
    enum ETextStyleV { Above }
    class DrawingObjectException : Exception { }
    interface IDrawObject { bool Exist { get; } bool Delete(); }
    class Drawing : IDrawObject {
        readonly List<IDrawObject> collection;
        public Drawing(List<IDrawObject> collection) { this.collection = collection; }
        public bool Exist { get { return collection.Contains(this); } }
        public bool FailOnDelete;
        public bool Delete() {
            if (FailOnDelete) throw new DrawingObjectException();
            return collection.Remove(this);
        }
    }
    class ITrendLineObject : Drawing {
        public ITrendLineObject(List<IDrawObject> collection, DateTime time) : base(collection) {
            Begin = new ChartPoint(time, 99);
            End = new ChartPoint(time, 101);
        }
        public ChartPoint Begin, End;
        public ETLStyle Style = ETLStyle.ToolDashed;
        public int Size = 1;
        public bool ExtLeft = true, ExtRight = true, AnchorToBars = true;
        public Color Color = Color.FromArgb(70, 70, 70);
    }
    class ITextObject : Drawing {
        public ITextObject(List<IDrawObject> collection, DateTime time, string text) : base(collection) {
            Location = new ChartPoint(time, 100);
            Text = text;
        }
        public ChartPoint Location;
        public string Text;
        public int Size = 10;
        public ETextStyleH HStyle = ETextStyleH.Right;
        public ETextStyleV VStyle = ETextStyleV.Above;
        public Color Color = Color.DarkViolet;
    }
    class IArrowObject : Drawing {
        public IArrowObject(List<IDrawObject> collection, ChartPoint location) : base(collection) { Location = location; }
        public ChartPoint Location;
    }
    class IRectangleObject : Drawing {
        public IRectangleObject(List<IDrawObject> collection, ChartPoint begin, ChartPoint end) : base(collection) {
            Begin = begin;
            End = end;
        }
        public ChartPoint Begin, End;
    }
    class DrawingContainer {
        public readonly List<IDrawObject> Drawings = new List<IDrawObject>();
        IEnumerable<IDrawObject> GetObjects(EDrawingSource source) {
            Check(source == EDrawingSource.AnyTechOrManual, "F12 includes manual and study drawings");
            return Drawings;
        }
        public IEnumerable<IDrawObject> GetTrendLineObjects(EDrawingSource source) { return GetObjects(source); }
        public IEnumerable<IDrawObject> GetTextObjects(EDrawingSource source) { return GetObjects(source); }
        public IEnumerable<IDrawObject> GetArrowObjects(EDrawingSource source) { return GetObjects(source); }
        public IEnumerable<IDrawObject> GetRectangleObjects(EDrawingSource source) { return GetObjects(source); }
    }
    readonly DrawingContainer DrwTrendLine = new DrawingContainer(), DrwText = new DrawingContainer(),
        DrwArrow = new DrawingContainer(), DrwRectangle = new DrawingContainer();
    // MANUAL_METHODS

    // Lightweight chart-coordinate facade lets the actual custom renderer draw
    // on a bitmap, without activating a trading platform or broker connection.
    class TradeMark {
        public int EntryBar, ExitBar, Direction;
        public double EntryPrice, ExitPrice, StopPrice, Dollars, TotalDollars;
        public bool Closed;
    }
    interface IChartCustomDrawer { void Draw(DrawContext context, EDrawPhases phase); }
    enum EDrawPhases { Final }
    struct ChartPoint {
        public DateTime Time;
        public double Price;
        public int BarNumber;
        public ChartPoint(DateTime time, double price) { Time = time; Price = price; BarNumber = -1; }
        public ChartPoint(int bar, double price) { Time = DateTime.MinValue; Price = price; BarNumber = bar; }
    }
    class Bar { public DateTime Time = new DateTime(2026, 10, 18); public double High = 104, Low = 96; }
    class ChartBars {
        public uint Count { get { return 4; } }
        public void Get(uint from, uint to, out Bar[] bars) { bars = new[] { new Bar() }; }
    }
    interface IDrawDataEnviroment {
        PointF ChartPoint2Point(ChartPoint point);
        uint PointX2BarIndex(int x);
    }
    class ChartEnvironment : IDrawDataEnviroment {
        public ChartBars Bars = new ChartBars(); public float Spacing = 20;
        public readonly Dictionary<DateTime, uint> TimeAnchors = new Dictionary<DateTime, uint>();
        public float BarIndex2PointX(uint index) { return 40 + index * Spacing; }
        public uint PointX2BarIndex(int x) { return (uint)Math.Round((x - 40) / Spacing); }
        public PointF ChartPoint2Point(ChartPoint point) {
            uint index;
            if (point.BarNumber >= 0) index = (uint)point.BarNumber;
            else TimeAnchors.TryGetValue(point.Time, out index);
            return new PointF(BarIndex2PointX(index), 200 - (float)point.Price);
        }
    }
    class ChartDraw { public readonly ChartEnvironment Environment = new ChartEnvironment(); }
    readonly ChartDraw ChartCustomDraw = new ChartDraw();
    class DrawContext {
        public Graphics graphics;
        public Rectangle DrawRect = new Rectangle(0, 0, 400, 300);
        public ChartEnvironment Environment = new ChartEnvironment();
    }
    // PRODUCTION_RENDERER

    ManualTrade Trade(int side, double pnl, int range) {
        var trade = new ManualTrade {Direction = side, RangeTicks = range};
        ConfigureTradeExits(trade, pnl);
        return trade;
    }
    static BarValue MakeBar(int number, double open, double high, double low, double close) {
        return new BarValue { Number = number, Time = new DateTime(2026, 10, 18, 8, 0, number),
            Open = open, High = high, Low = low, Close = close };
    }
    static int checks;
    static void Check(bool condition, string name) { checks++; if (!condition) throw new Exception(name); }
    static void Near(double a, double b, string name) { Check(Math.Abs(a - b) < 1e-8, name + ": " + a + " vs " + b); }

    static void RangeExitRules()
    {
        foreach (int side in new[] {1, -1})
        foreach (int range in new[] {4, 7, 8})
        foreach (double pnl in new[] {-10.0, -.001, 0, .01, range * 1.25, range * 1.25 + .01})
        {
            var sim = new ManualTradingExitTests();
            var trade = sim.Trade(side, pnl, range);
            Near(trade.StopPrice, 100 - side * (2 * range + 2) * .25, "initial stop is two ranges from the opening exit quote");
            bool expectTarget = pnl >= 0 && pnl < range * 1.25;
            Check(trade.UseProfitTarget == expectTarget, "a full range banked switches the next trade to let it run");
            Near(trade.TargetPrice, 100 + side * range * .25, "limit earns one full range");
            double chartTarget = 100 + side * (range + 2) * .25;
            double before = chartTarget - side * .25;
            var beforeBar = MakeBar(11, 100, Math.Max(100, before), Math.Min(100, before), before);
            sim.ProcessPrice(trade, beforeBar, before);
            Check(!trade.IsClosed, "one tick short of spread-adjusted target keeps the trade open");
            Near(trade.StopPrice, 100 - side * (range + 1) * .25, "stop trails the best quote before the target");
            var touch = MakeBar(11, 100, Math.Max(100, chartTarget), Math.Min(100, chartTarget), chartTarget);
            sim.ProcessPrice(trade, touch, chartTarget);
            if (expectTarget)
            {
                Check(trade.IsClosed, "exit quote reaches the one-range limit");
                Near(trade.ExitPrice, trade.TargetPrice, "target fills at limit with no second spread deduction");
            }
            else
            {
                Check(!trade.IsClosed, "let-it-run mode can move a full range into profit");
                Near(trade.StopPrice, 100 - side * range * .25, "the trail allows two ranges of giveback after one range of profit");
            }

            var gap = sim.Trade(side, pnl, range);
            double gapPrice = gap.StopPrice;
            sim.ProcessCompletedBar(gap, MakeBar(11, gapPrice, Math.Max(100, gapPrice), Math.Min(100, gapPrice), 100));
            Near(gap.ExitPrice, gapPrice - side * .5, "gap fills at worse estimated exit quote");
        }
    }

    static void TwoRangeDrawdownStop()
    {
        foreach (int side in new[] {1, -1})
        {
            var sim = new ManualTradingExitTests();
            const int range = 7;
            double bestChartPrice = 100 + side * 7 * .25;
            double drawdownChartPrice = 100 - side * 7 * .25;
            double expectedFill = 100 - side * 9 * .25;
            var noProfit = sim.Trade(side, -10, range);
            double initialStopChartPrice = 100 - side * 14 * .25;
            var initialMove = MakeBar(11, 100, Math.Max(100, initialStopChartPrice),
                Math.Min(100, initialStopChartPrice), initialStopChartPrice);
            sim.ProcessPrice(noProfit, initialMove, initialStopChartPrice + side * .25);
            Check(!noProfit.IsClosed, "the initial stop allows two full ranges of adverse chart movement");
            sim.ProcessPrice(noProfit, initialMove, initialStopChartPrice);
            Check(noProfit.IsClosed, "the initial stop triggers at two full ranges of adverse chart movement");
            Near(noProfit.ExitPrice, 100 - side * 16 * .25, "the initial stop fill includes the spread");

            var live = sim.Trade(side, -10, range);
            sim.m_ActiveTrade = live;
            sim.Bars.Close[0] = bestChartPrice;
            sim.CalcBar();
            Near(live.BestExitQuote, 100 + side * 5 * .25, "one chart range is five realizable ticks after spread");
            Near(live.StopPrice, expectedFill, "the stop trails two ranges from the realizable peak");

            sim.Bars.FullSymbolData.Current = 13;
            sim.Bars.Close[0] = drawdownChartPrice + side * .25;
            sim.CalcBar();
            Check(!live.IsClosed, "one tick short of two ranges of giveback keeps the trade open");
            Near(live.StopPrice, expectedFill, "the stop does not loosen as price retraces");
            sim.Bars.Close[0] = drawdownChartPrice;
            sim.CalcBar();
            Check(live.IsClosed && live.ExitBar == 12, "the two-range stop can close intrabar");
            Near(live.ExitPrice, expectedFill, "the live fill uses the spread-adjusted exit quote");

            var replay = sim.Trade(side, -10, range);
            sim.ProcessCompletedBar(replay, MakeBar(11, 100,
                Math.Max(100, bestChartPrice), Math.Min(100, bestChartPrice), 100));
            Near(replay.StopPrice, expectedFill, "historical replay tracks the favorable wick");
            double followingOpen = 100 - side * .25;
            sim.ProcessCompletedBar(replay, MakeBar(12, followingOpen,
                Math.Max(followingOpen, drawdownChartPrice), Math.Min(followingOpen, drawdownChartPrice),
                drawdownChartPrice));
            Check(replay.IsClosed && replay.ExitBar == 12, "historical replay triggers on the adverse wick");
            Near(replay.ExitPrice, expectedFill, "the historical stop matches the live fill on a touch");

            var unordered = sim.Trade(side, -10, range);
            sim.ProcessCompletedBar(unordered, MakeBar(11, 100,
                Math.Max(bestChartPrice, drawdownChartPrice), Math.Min(bestChartPrice, drawdownChartPrice), 100));
            Check(!unordered.IsClosed, "an unordered adverse wick cannot trigger a stop set by the same snapshot");
            Near(unordered.StopPrice, expectedFill, "the tightened stop stays available on subsequent quotes");

            var runner = sim.Trade(side, -10, range);
            double largePeak = 100 + side * 20 * .25;
            sim.ProcessPrice(runner, MakeBar(11, largePeak, largePeak, largePeak, largePeak), largePeak);
            Near(runner.StopPrice, 100, "the loss stop is capped at break-even");
            double profitableClose = 100 + side * .75;
            double reversalOpen = profitableClose + side * .25;
            var reversal = MakeBar(12, reversalOpen,
                Math.Max(reversalOpen, profitableClose), Math.Min(reversalOpen, profitableClose), profitableClose);
            sim.ProcessCompletedBar(runner, reversal);
            Check(runner.IsClosed && runner.ExitReason == "profitable opposite-color close",
                "a profitable reversal uses the color exit even after giving back more than two ranges");
        }
    }

    static void ProfitableOppositeColorClose()
    {
        foreach (int side in new[] {1, -1})
        {
            var sim = new ManualTradingExitTests();
            var trade = sim.Trade(side, -10, 7);
            double favorable = 100 + side * 4;
            double trendOpen = favorable - side * 1.75;
            sim.ProcessCompletedBar(trade, MakeBar(11, trendOpen,
                Math.Max(trendOpen, favorable), Math.Min(trendOpen, favorable), favorable));
            Check(!trade.IsClosed, "profitable trend-color bar can run past the one-range target");

            double reversalOpen = favorable - side * .25;
            double reversalClose = reversalOpen - side * 1.75;
            var reversal = MakeBar(12, reversalOpen,
                Math.Max(reversalOpen, reversalClose), Math.Min(reversalOpen, reversalClose), reversalClose);
            sim.ProcessCompletedBar(trade, reversal);
            Check(trade.IsClosed && trade.ExitBar == 12 && trade.ExitTime == reversal.Time &&
                trade.ExitReason == "profitable opposite-color close", "replay exits on the first profitable opposite close");
            Near(trade.ExitPrice, reversalClose - side * .5, "close fill applies the spread once");

            var live = sim.Trade(side, -10, 7);
            sim.m_ActiveTrade = live;
            sim.Bars.Status = EBarState.Inside;
            sim.Bars.Open[0] = trendOpen;
            sim.Bars.High[0] = Math.Max(trendOpen, favorable);
            sim.Bars.Low[0] = Math.Min(trendOpen, favorable);
            sim.Bars.Close[0] = favorable;
            sim.CalcBar();
            sim.Bars.Status = EBarState.Close;
            sim.CalcBar();
            Check(!live.IsClosed, "live trend-color close lets profits run");
            sim.Bars.FullSymbolData.Current = 13;
            sim.Bars.Status = EBarState.Inside;
            sim.Bars.Open[0] = reversal.Open;
            sim.Bars.High[0] = reversal.High;
            sim.Bars.Low[0] = reversal.Low;
            sim.Bars.Close[0] = reversal.Close;
            sim.CalcBar();
            Check(!live.IsClosed, "an opposite-color forming bar does not exit intrabar");
            sim.Bars.Status = EBarState.Close;
            sim.CalcBar();
            Check(live.IsClosed && live.ExitBar == 12, "live exits on the first profitable opposite close");
            Near(live.ExitPrice, trade.ExitPrice, "live and replay agree on the fill");

            var unprofitable = sim.Trade(side, -10, 7);
            double open = 100 + side * .75;
            double breakEven = 100 + side * .5;
            sim.ProcessCompletedBar(unprofitable,
                MakeBar(11, open, Math.Max(open, breakEven), Math.Min(open, breakEven), breakEven));
            Check(!unprofitable.IsClosed, "opposite close at spread-adjusted break-even keeps the trade open");
            sim.ProcessCompletedBar(unprofitable, MakeBar(12, open, open, open, open));
            Check(!unprofitable.IsClosed, "profitable doji keeps the trade open");

            var stopped = sim.Trade(side, -10, 7);
            double stopTouch = stopped.StopPrice + side * .5;
            var stopBar = MakeBar(11, reversalOpen, Math.Max(reversalOpen, stopTouch),
                Math.Min(reversalOpen, stopTouch), reversalClose);
            sim.ProcessCompletedBar(stopped, stopBar);
            Check(stopped.IsClosed && stopped.ExitReason == "protective stop",
                "protective stop takes priority over a profitable opposite close");
        }
    }

    static void AccountingAndAnchors()
    {
        var sim = new ManualTradingExitTests();
        DateTime day = new DateTime(2026, 10, 18);
        var a = sim.Trade(1, -10, 4); a.IsClosed = true; a.ExitBar = 12; a.ExitTime = day.AddHours(6).AddMinutes(29); a.ExitPrice = 101;
        var b = sim.Trade(-1, -10, 4); b.EntryBar = 13; b.IsClosed = true; b.ExitBar = 15; b.ExitTime = day.AddHours(6).AddMinutes(30); b.ExitPrice = 100.5;
        sim.m_Trades.Add(b); sim.m_Trades.Add(a); sim.m_Trades.Add(sim.Trade(1, 0, 4));
        var marks = sim.BuildTradeMarks();
        Check(marks[0].EntryBar == 10 && marks[1].EntryBar == 13, "labels follow exit order despite insertion order");
        Near(marks[0].Dollars, 5, "trade label carries individual dollar result");
        Near(marks[0].TotalDollars, 5, "previous session realized total");
        Near(marks[1].TotalDollars, -2.5, "06:30 boundary resets exit-session total");
        Check(!marks[2].Closed && Double.IsNaN(marks[2].Dollars), "open mark has no realized profit label");
        Near(sim.GetDailyNet(day), -2.5, "current session includes realized exits only");
        Near(sim.GetDailyNetAtEntry(MakeBar(14, 100, 101, 99, 100)), 0, "future exit cannot affect historical entry mode");
        Near(sim.GetDailyNetAtEntry(MakeBar(16, 100, 101, 99, 100)), -2.5, "realized exit available at later entry");
        // Entry day deliberately differs: allocation must use exit day.
        b.EntryTime = day.AddDays(-1); b.SessionDate = day.AddDays(-1);
        Near(sim.BuildTradeMarks()[1].TotalDollars, -2.5, "cross-session trade tallies to its exit session");
        sim.Contracts = 2; sim.RoundTripCostDollars = 1.5;
        Near(sim.TradeDollars(a), 8.5, "net annotations scale contracts and deduct cost once per whole trade");
        Check(DollarText(-1.25) == "-$1.25" && DollarText(5) == "+$5.00" && DollarText(0) == "$0.00", "signed cents in Trade/Total labels");
        sim.m_BigPointValue = 0; Check(Double.IsNaN(sim.TradeDollars(a)), "unavailable point value is never guessed");
        var first = MakeBar(20, 100, 101, 100, 101); var second = MakeBar(21, 101, 102, 101, 102);
        first.Time = second.Time; sim.m_CompletedBars[20] = first; sim.m_CompletedBars[21] = second;
        sim.m_FirstCompletedBar = 20; sim.m_LastCompletedBar = 21;
        BarValue found;
        Check(sim.TryFindClickedBar(20, first.Time, 101.5, out found) && found.Number == 20, "entry index stays exact on shared timestamps");
        Check(sim.TryFindClickedBar(-1, first.Time, 101.5, out found) && found.Number == 21, "click fallback selects bar by time and price");
        Near(sim.InferRangeTicks(20), 4, "entry range uses ordinary completed-bar OHLC only");
        first.High = 102; Near(sim.InferRangeTicks(20), 8, "range size adapts to clicked chart instead of fixed target ticks");
        sim.RangeSizeTicks = 7;
        Near(sim.InferRangeTicks(20), 7, "explicit range overrides completed-bar measurement");
    }

    static void ResetClearsTradesAndBalance()
    {
        var sim = new ManualTradingExitTests();
        var containers = new[] { sim.DrwTrendLine, sim.DrwText, sim.DrwArrow, sim.DrwRectangle };
        foreach (DrawingContainer container in containers)
        {
            container.Drawings.Add(new Drawing(container.Drawings));
            container.Drawings.Add(new Drawing(container.Drawings));
        }
        var entry = MakeBar(11, 100, 101, 99, 100);
        sim.m_CompletedBars[entry.Number] = entry;
        sim.m_FirstCompletedBar = sim.m_LastCompletedBar = entry.Number;
        var closed = sim.Trade(1, 0, 4);
        closed.IsClosed = true;
        closed.ExitBar = 11;
        closed.ExitTime = entry.Time;
        closed.ExitPrice = 99;
        var open = sim.Trade(1, -5, 4);
        open.EntryBar = entry.Number;
        sim.m_Trades.Add(closed);
        sim.m_Trades.Add(open);
        sim.m_ActiveTrade = open;
        Near(sim.GetDailyNetAtEntry(entry), -5, "prior loss affects entry before reset");

        sim.ResetTrades();

        Check(sim.BuildTradeMarks().Length == 0 && sim.drawingClears == 1, "reset clears all marks and requests a redraw");
        foreach (DrawingContainer container in containers)
            Check(container.Drawings.Count == 2, "ordinary reset preserves chart drawings");
        Near(sim.GetDailyNet(entry.Time.Date), 0, "reset clears realized session P&L");
        Near(sim.GetDailyNetAtEntry(entry), 0, "next entry starts with a zero balance");
        BarValue found;
        Check(sim.TryFindClickedBar(entry.Number, entry.Time, entry.Close, out found) && found == entry,
            "historical bars remain available immediately after reset");
        sim.Bars.FullSymbolData.Current = 13;
        sim.Bars.Close[0] = 90;
        sim.CalcBar();
        Check(sim.m_ActiveTrade == null && !open.IsClosed, "discarded trade cannot fill on a later tick");

        var failing = new Drawing(sim.DrwTrendLine.Drawings) { FailOnDelete = true };
        sim.DrwTrendLine.Drawings.Insert(0, failing);
        sim.HandleClick(new MouseClickArgs { buttons = MouseButtons.Right, keys = Keys.F12 });
        Check(sim.DrwTrendLine.Drawings.Count == 3 && sim.drawingClears == 1, "F12 right-click leaves drawings intact");

        DateTime session = new DateTime(2026, 10, 19, 6, 30, 0);
        var dayLine = new ITrendLineObject(sim.DrwTrendLine.Drawings, session);
        var dayLabel = new ITextObject(sim.DrwText.Drawings, session, "MON: " + session.ToString("M/d/yy"));
        var slopedLine = new ITrendLineObject(sim.DrwTrendLine.Drawings, session) {
            End = new ChartPoint(session.AddMinutes(1), 101)
        };
        var ordinaryLabel = new ITextObject(sim.DrwText.Drawings, session, "MY NOTE");
        sim.DrwTrendLine.Drawings.Add(dayLine);
        sim.DrwTrendLine.Drawings.Add(slopedLine);
        sim.DrwText.Drawings.Add(dayLabel);
        sim.DrwText.Drawings.Add(ordinaryLabel);

        sim.HandleClick(new MouseClickArgs { buttons = MouseButtons.Left, keys = Keys.F12 });
        Check(sim.DrwTrendLine.Drawings.Count == 2 && failing.Exist &&
              sim.DrwText.Drawings.Count == 1 && sim.DrwArrow.Drawings.Count == 0 &&
              sim.DrwRectangle.Drawings.Count == 0,
            "F12 left-click clears every supported collection even when one drawing fails to delete");
        Check(dayLine.Exist && dayLabel.Exist && !slopedLine.Exist && !ordinaryLabel.Exist,
            "F12 preserves the Session Navigator markers and removes other drawings with similar styles");
    }

    static void TradeExport()
    {
        string directory = Path.Combine(Path.GetTempPath(), "manual-trades-" + Guid.NewGuid().ToString("N"));
        try
        {
            var sim = new ManualTradingExitTests();
            sim.TradeExportDirectory = directory;
            sim.RangeSizeTicks = 4;
            sim.RoundTripCostDollars = 1.5;
            var first = MakeBar(10, 99.75, 101, 99, 100);
            sim.m_CompletedBars[10] = first;
            sim.m_FirstCompletedBar = sim.m_LastCompletedBar = 10;
            sim.Bars.FullSymbolData.Current = 11;
            var click = new MouseClickArgs { buttons = MouseButtons.Left, keys = Keys.Up,
                point = new ChartPoint(first.Time, first.Close), bar_number = 10, data_number = 1 };
            sim.HandleClick(click);
            string path = Directory.GetFiles(directory, "*.csv")[0];
            string[] rows = File.ReadAllLines(path);
            Check(rows.Length == 2 && rows[1].StartsWith("\"Test,Contract\",Long,Open,10,2026-10-18 08:00:10.000,"),
                "accepted click exports the symbol, exact entry bar, side and open status");
            Check(rows[1].Contains(",100,99.75,101,99,4,0.25,1,1.5,One-range target,"),
                "trade export records entry OHLC and simulation inputs");

            click.buttons = MouseButtons.Right;
            sim.HandleClick(click);
            Check(File.ReadAllLines(path).Length == 2, "right-click on a marked bar leaves the export unchanged");
            click.buttons = MouseButtons.Left;
            sim.Bars.FullSymbolData.Current = 12;
            sim.Bars.Close[0] = 102;
            sim.Bars.Time[0] = first.Time.AddSeconds(1);
            sim.CalcBar();
            rows = File.ReadAllLines(path);
            Check(rows.Length == 2 && rows[1].Contains(",Long,Closed,"), "live fill updates the existing trade row");
            Check(rows[1].EndsWith(",11,2026-10-18 08:00:11.000,2026-10-18,101,\"one-range target\",4,3.50"),
                "closed row includes exact exit, reason, gross ticks and net dollars");

            var second = MakeBar(12, 100, 101, 99, 100);
            sim.m_CompletedBars[12] = second;
            sim.m_LastCompletedBar = 12;
            sim.Bars.FullSymbolData.Current = 13;
            click.keys = Keys.Down;
            click.bar_number = 12;
            click.point = new ChartPoint(second.Time, second.Close);
            sim.HandleClick(click);
            Check(sim.m_ActiveTrade != null && !sim.m_ActiveTrade.UseProfitTarget,
                "the next entry lets profits run after the first target banks a gain net of fees");
            sim.Bars.FullSymbolData.Current = 14;
            sim.Bars.Close[0] = 98.5;
            sim.CalcBar();
            Check(sim.m_ActiveTrade != null, "the second trade stays open at a full range of unrealized profit");
            sim.HandleClick(new MouseClickArgs { buttons = MouseButtons.Left, keys = Keys.F12 });
            rows = File.ReadAllLines(path);
            Check(rows.Length == 3 && rows[1].Contains(",Long,Closed,") && rows[2].Contains(",Short,Discarded,"),
                "reset archives closed trades and marks the unfinished trade discarded");
            Check(rows[2].EndsWith(",,,,,,,"), "discarded row has no exit fill or realized P&L");

            sim.m_CompletedBars[11] = MakeBar(11, 100, 100, 98, 98);
            click.bar_number = 10;
            click.point = new ChartPoint(first.Time, first.Close);
            sim.HandleClick(click);
            string[] files = Directory.GetFiles(directory, "*.csv");
            Check(files.Length == 2 && File.ReadAllLines(path).Length == 3, "a new run preserves the previous run's file");
            rows = File.ReadAllLines(sim.m_TradeExportPath);
            Check(rows.Length == 2 && rows[1].Contains(",Short,Closed,") && rows[1].Contains(",99,\"one-range target\",4,3.50"),
                "historical clicks export their replayed exit in the same row");
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, true);
        }
    }

    static void DeleteMarkedTrade()
    {
        string directory = Path.Combine(Path.GetTempPath(), "manual-trade-delete-" + Guid.NewGuid().ToString("N"));
        try
        {
            var sim = new ManualTradingExitTests { TradeExportDirectory = directory };
            var first = MakeBar(10, 100, 101, 99, 100);
            var second = MakeBar(12, 100, 101, 99, 100);
            second.Time = first.Time;
            sim.ChartCustomDraw.Environment.TimeAnchors[first.Time] = 10;
            var removed = sim.Trade(1, 0, 4);
            removed.EntryTime = first.Time;
            removed.IsClosed = true;
            removed.ExitBar = 11;
            removed.ExitTime = first.Time;
            removed.ExitPrice = 101;
            var kept = sim.Trade(1, 5, 4);
            kept.EntryBar = 12;
            kept.EntryTime = second.Time;
            kept.IsClosed = true;
            kept.ExitBar = 13;
            kept.ExitTime = second.Time;
            kept.ExitPrice = 102;
            var active = sim.Trade(1, 15, 4);
            active.EntryBar = 14;
            var activeBar = MakeBar(14, 100, 101, 99, 100);
            active.EntryTime = activeBar.Time;
            sim.m_CompletedBars[10] = first;
            sim.m_CompletedBars[12] = second;
            sim.m_CompletedBars[14] = activeBar;
            sim.m_FirstCompletedBar = 10;
            sim.m_LastCompletedBar = 14;
            sim.m_ActiveTrade = active;
            sim.m_Trades.AddRange(new[] { removed, kept, active });
            sim.ExportTrades(null);
            string path = sim.m_TradeExportPath;

            var note = new ITextObject(sim.DrwText.Drawings, first.Time, "NOTE");
            var otherNote = new ITextObject(sim.DrwText.Drawings, second.Time, "OTHER BAR") {
                Location = new ChartPoint(12, 100)
            };
            var marker = new ITrendLineObject(sim.DrwTrendLine.Drawings, first.Time);
            var arrow = new IArrowObject(sim.DrwArrow.Drawings, new ChartPoint(10, 100));
            var rectangle = new IRectangleObject(sim.DrwRectangle.Drawings,
                new ChartPoint(8, 99), new ChartPoint(10, 101));
            var crossingRectangle = new IRectangleObject(sim.DrwRectangle.Drawings,
                new ChartPoint(8, 99), new ChartPoint(12, 101));
            sim.DrwText.Drawings.AddRange(new[] { note, otherNote });
            sim.DrwTrendLine.Drawings.Add(marker);
            sim.DrwArrow.Drawings.Add(arrow);
            sim.DrwRectangle.Drawings.AddRange(new[] { rectangle, crossingRectangle });

            var click = new MouseClickArgs { buttons = MouseButtons.Left, keys = Keys.Left,
                point = new ChartPoint(first.Time, first.Close), bar_number = 10, data_number = 1 };
            sim.HandleClick(click);
            Check(sim.m_Trades.Count == 3, "Session Navigator's arrow click does not delete a trade");
            click.keys = Keys.None;
            sim.HandleClick(click);
            Check(sim.m_Trades.Count == 2 && sim.m_Trades[0] == kept && sim.m_ActiveTrade == active,
                "plain left-click deletes only the selected entry, even with a shared timestamp");
            Near(sim.GetDailyNetAtEntry(second), 0, "deleted trade no longer contributes to entry-time P&L");
            Near(sim.BuildTradeMarks()[0].TotalDollars, 10, "remaining labels recalculate without changing the recorded fill");
            Check(!note.Exist && !arrow.Exist && !rectangle.Exist &&
                otherNote.Exist && crossingRectangle.Exist && marker.Exist,
                "deletion clears anchored chart objects and preserves other bars, spanning shapes, and day breaks");
            string[] rows = File.ReadAllLines(path);
            Check(rows.Length == 3 && rows[1].Contains(",Closed,12,") && rows[2].Contains(",Open,14,"),
                "trade deletion rewrites the current export without the deleted trade");

            click.keys = Keys.Up;
            click.bar_number = 14;
            click.point = new ChartPoint(activeBar.Time, activeBar.Close);
            sim.HandleClick(click);
            Check(sim.m_ActiveTrade == null && sim.m_Trades.Count == 1 && File.ReadAllLines(path).Length == 2,
                "clicking an open trade's entry removes its working stop and export row");
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, true);
        }
    }

    static void DeleteTradeAfterClickFallback()
    {
        foreach (Keys plainClick in new[] { Keys.None, Keys.LButton })
        {
            var sim = new ManualTradingExitTests { RangeSizeTicks = 4 };
            var entry = MakeBar(10, 100, 101, 99, 100);
            sim.m_CompletedBars[10] = entry;
            sim.m_FirstCompletedBar = sim.m_LastCompletedBar = 10;
            sim.Bars.FullSymbolData.Current = 11;
            sim.ChartCustomDraw.Environment.TimeAnchors[entry.Time] = 10;

            var click = new MouseClickArgs { buttons = MouseButtons.Left, keys = Keys.Up,
                point = new ChartPoint(entry.Time, entry.Close), bar_number = 1, data_number = 1 };
            sim.HandleClick(click);
            Check(sim.m_ActiveTrade != null && sim.m_ActiveTrade.EntryBar == 10,
                "entry uses the time and price when the mouse bar number is unusable");

            var note = new ITextObject(sim.DrwText.Drawings, entry.Time, "ENTRY NOTE");
            sim.DrwText.Drawings.Add(note);
            click.keys = plainClick;
            sim.HandleClick(click);
            Check(sim.m_ActiveTrade == null && sim.m_Trades.Count == 0 && !note.Exist,
                "clicking the same resolved bar deletes the trade and its drawing");
        }
    }

    static void DeleteClickGeneratedArrow()
    {
        var sim = new ManualTradingExitTests { RangeSizeTicks = 4 };
        var entry = MakeBar(10, 100, 101, 99, 100);
        sim.m_CompletedBars[10] = entry;
        sim.m_FirstCompletedBar = sim.m_LastCompletedBar = 10;
        sim.Bars.FullSymbolData.Current = 11;
        var click = new MouseClickArgs { buttons = MouseButtons.Left, keys = Keys.Up,
            point = new ChartPoint(entry.Time, entry.Close), bar_number = 10, data_number = 1 };
        sim.HandleClick(click);
        click.keys = Keys.None;
        sim.leftMouseDown = true;
        sim.HandleClick(click);
        sim.ChartToolBar.Dispatch();
        var timer = Timer.Active;
        timer.Fire();
        Check(Timer.Active == timer, "deferred arrow cleanup waits while the left button is held");

        var arrow = new IArrowObject(sim.DrwArrow.Drawings, new ChartPoint(10, 100));
        var neighboringArrow = new IArrowObject(sim.DrwArrow.Drawings, new ChartPoint(11, 100));
        var note = new ITextObject(sim.DrwText.Drawings, entry.Time, "TEXT") { Location = new ChartPoint(10, 100) };
        sim.DrwArrow.Drawings.AddRange(new[] { arrow, neighboringArrow });
        sim.DrwText.Drawings.Add(note);
        sim.leftMouseDown = false;
        timer.Fire();
        Check(!arrow.Exist && neighboringArrow.Exist && note.Exist && Timer.Active == null,
            "mouse-up cleanup removes only the late arrow on the deleted trade's bar");

        sim.QueueClickArrowCleanup(10);
        sim.ChartToolBar.Dispatch();
        timer = Timer.Active;
        var laterArrow = new IArrowObject(sim.DrwArrow.Drawings, new ChartPoint(10, 100));
        sim.DrwArrow.Drawings.Add(laterArrow);
        sim.ResetTrades();
        timer.Fire();
        Check(laterArrow.Exist && Timer.Active == null, "a reset invalidates pending arrow cleanup");
    }

    static void Rendering()
    {
        var drawer = new TradeDrawer();
        foreach (int direction in new[] {1, -1})
        using (var bitmap = new Bitmap(400, 300))
        using (Graphics graphics = Graphics.FromImage(bitmap)) {
            var context = new DrawContext { graphics = graphics };
            var mark = new TradeMark { EntryBar = 0, ExitBar = 2, EntryPrice = 100, ExitPrice = 100,
                StopPrice = 99, Direction = direction, Dollars = 5, TotalDollars = 12.5, Closed = true };
            int arrowColor = (direction > 0 ? Color.DarkBlue : Color.Red).ToArgb();
            graphics.Clear(Color.Gray); drawer.Publish(new[] { mark }); drawer.Draw(context, EDrawPhases.Final);
            Check(bitmap.GetPixel(25, 100).ToArgb() == arrowColor, "entry geometry points right from left candle edge in trade color");
            Check(bitmap.GetPixel(95, 100).ToArgb() == arrowColor, "exit geometry points left from right candle edge in trade color");
            Check(bitmap.GetPixel(15, 101).ToArgb() == arrowColor, "entry shaft extends outside candle with added thickness");
            Check(bitmap.GetPixel(105, 101).ToArgb() == arrowColor, "exit shaft extends outside candle with added thickness");
            int black = 0;
            for (int y = 0; y < bitmap.Height; y++) for (int x = 0; x < bitmap.Width; x++) {
                if (bitmap.GetPixel(x, y).ToArgb() != Color.Black.ToArgb()) continue;
                black++;
                Check(direction > 0 ? y < 88 : y >= 112, "bold black Trade/Total label stays outside exit-bar tail on correct side");
            }
            Check(black > 50, "both P&L label lines are rendered");
            Check(bitmap.GetPixel(350, 101).ToArgb() == Color.Gray.ToArgb(), "closed trade removes active stop line");
            graphics.Clear(Color.Gray); mark.Closed = false;
            drawer.Publish(new[] { mark }); drawer.Draw(context, EDrawPhases.Final);
            Color stop = bitmap.GetPixel(350, 101);
            Check(stop.R > stop.G, "open trade displays red dashed stop across remaining chart");
            graphics.Clear(Color.Gray); mark.Closed = true; context.Environment.Spacing = 40;
            drawer.Publish(new[] { mark }); drawer.Draw(context, EDrawPhases.Final);
            Check(bitmap.GetPixel(18, 100).ToArgb() == arrowColor, "entry arrow tracks zoomed candle edge");
            Check(bitmap.GetPixel(142, 100).ToArgb() == arrowColor, "exit arrow uses exact chart index despite identical bar times");
        }
    }
    static void Main() {
        RangeExitRules(); TwoRangeDrawdownStop(); ProfitableOppositeColorClose(); AccountingAndAnchors();
        ResetClearsTradesAndBalance(); TradeExport(); DeleteMarkedTrade(); DeleteTradeAfterClickFallback();
        DeleteClickGeneratedArrow(); Rendering();
        Console.WriteLine("PASS: " + checks + " manual range trading exit, annotation and export assertions");
    }
}
