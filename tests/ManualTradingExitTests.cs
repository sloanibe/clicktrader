using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;

class RenkoExitReference
{
    public class BarValue { public int Number; public DateTime Time; public double Open, High, Low, Close; }
    public class Trade {
        public int EntryBar = 10, LastProcessed = 10, ExitBar, Direction;
        public double EntryPrice = 100, StopPrice, ExitPrice, TargetPrice;
        public DateTime ExitTime;
        public bool Closed;
    }
    double m_TickSize = .25;
    // RENKO_METHODS
    public Trade Entry(int side, double pnl, int range, double stopPrice) {
        return new Trade { Direction = side, StopPrice = stopPrice,
            TargetPrice = Math.Abs(pnl) < .005 ? 100 + side * range * m_TickSize : 0 };
    }
    public void Step(Trade trade, BarValue bar, bool closed) { ProcessBar(trade, bar, closed); }
}

class ManualTradingExitTests
{
    int ProtectiveStopLossTicks, Contracts = 1, SessionStartHour = 6, SessionStartMinute = 30;
    bool TakeOneBarProfitWhenFlat = true;
    double RoundTripCostDollars, m_TickSize = .25, m_BigPointValue = 5;
    enum EBarState { Open, Inside, Close }
    class BarValue { public int Number; public DateTime Time; public double Open, High, Low, Close; }
    class ManualTrade {
        public int EntryBar = 10, Direction, RangeTicks, LastClosedBarProcessed = 10, ExitBar;
        public double EntryPrice = 100, EntryHigh = 100.75, EntryLow = 99.25, TargetPrice, StopPrice, ExitPrice;
        public DateTime EntryTime, ExitTime, SessionDate;
        public bool UseProfitTarget, IsClosed;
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
    int exits;
    void CloseTrade(ManualTrade trade, int barNumber, DateTime time, double price, string reason) {
        Check(!trade.IsClosed, "trade closes only once");
        trade.IsClosed = true; trade.ExitPrice = price; trade.ExitBar = barNumber; trade.ExitTime = time;
        if (m_ActiveTrade == trade) m_ActiveTrade = null;
        exits++;
    }
    // MANUAL_METHODS
    static class LiveSignal {
        // SIGNAL_METHODS
    }

    // Lightweight chart-coordinate facade lets the actual custom renderer draw
    // on a bitmap, without activating a trading platform or broker connection.
    class TradeMark {
        public int EntryBar, ExitBar, Direction;
        public double EntryPrice, ExitPrice, StopPrice, Dollars, TotalDollars;
        public bool Closed;
    }
    interface IChartCustomDrawer { void Draw(DrawContext context, EDrawPhases phase); }
    enum EDrawPhases { Final }
    struct ChartPoint { public DateTime Time; public double Price; public ChartPoint(DateTime t, double p) { Time = t; Price = p; } }
    class Bar { public DateTime Time = new DateTime(2026, 10, 18); public double High = 104, Low = 96; }
    class ChartBars {
        public uint Count { get { return 4; } }
        public void Get(uint from, uint to, out Bar[] bars) { bars = new[] { new Bar() }; }
    }
    class ChartEnvironment {
        public ChartBars Bars = new ChartBars(); public float Spacing = 20;
        public float BarIndex2PointX(uint index) { return 40 + index * Spacing; }
        public PointF ChartPoint2Point(ChartPoint point) { return new PointF(40, 200 - (float)point.Price); }
    }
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

    static void ExitParity()
    {
        var random = new Random(18);
        foreach (int side in new[] {1, -1})
        foreach (int range in new[] {3, 4, 5, 8, 12})
        foreach (double pnl in new[] {-100.0, -.01, -.001, 0, .001, .01, 100})
        for (int trial = 0; trial < 20; trial++) {
            var sim = new ManualTradingExitTests(); var reference = new RenkoExitReference();
            var trade = sim.Trade(side, pnl, range); var expected = reference.Entry(side, pnl, range, 100 - side * (2 * range + 1) * .25);
            Near(trade.StopPrice, expected.StopPrice, "range stop is two full ranges plus one tick from entry");
            Check(trade.UseProfitTarget == (expected.TargetPrice != 0), "zero-day mode matches Renko");
            if (trade.UseProfitTarget) Near(trade.TargetPrice, expected.TargetPrice, "target equals one actual range");
            for (int number = 11; number <= 24; number++) {
                double o = 100 + random.Next(-12, 13) * .25, c = o + random.Next(-6, 7) * .25;
                double h = Math.Max(o, c) + random.Next(0, 5) * .25, l = Math.Min(o, c) - random.Next(0, 5) * .25;
                var bar = MakeBar(number, o, h, l, c);
                sim.ProcessCompletedBar(trade, bar);
                reference.Step(expected, new RenkoExitReference.BarValue { Number = number, Time = bar.Time,
                    Open = o, High = h, Low = l, Close = c }, true);
                Check(trade.IsClosed == expected.Closed, "completed exit timing matches Renko production");
                if (trade.IsClosed) {
                    Near(trade.ExitPrice, expected.ExitPrice, "exit fill matches Renko including adverse slippage");
                    Check(trade.ExitBar == expected.ExitBar && trade.ExitTime == expected.ExitTime, "exit annotation anchors match fill bar");
                    break;
                }
            }
        }
    }

    static void RangeStopRegression()
    {
        int[] ranges = {3, 4, 5, 8, 12, 16};
        int[] stops = {7, 9, 11, 17, 25, 33};
        foreach (int side in new[] {1, -1})
        foreach (double pnl in new[] {-20.0, 0, 20})
        for (int i = 0; i < ranges.Length; i++) {
            var sim = new ManualTradingExitTests();
            var trade = sim.Trade(side, pnl, ranges[i]);
            Near(Math.Abs(trade.EntryPrice - trade.StopPrice) / .25, stops[i], "stop-distance table across chart ranges and session modes");
            // Change only the entry candle tail: range-based risk must stay fixed.
            trade.EntryLow = 90; trade.EntryHigh = 110; sim.ConfigureTradeExits(trade, pnl);
            Near(Math.Abs(trade.EntryPrice - trade.StopPrice) / .25, stops[i], "entry tail cannot shrink or expand range-based stop");
            double before = 100 - side * (stops[i] - 1) * .25;
            sim.ProcessCompletedBar(trade, MakeBar(11, 100, Math.Max(100, before), Math.Min(100, before), before));
            Check(!trade.IsClosed, "losing opposing close remains open through exactly two adverse ranges");
            sim.ProcessCompletedBar(trade, MakeBar(12, before, Math.Max(before, trade.StopPrice), Math.Min(before, trade.StopPrice), trade.StopPrice));
            Check(trade.IsClosed, "additional tick reaches protective stop");
            Near(trade.ExitPrice, trade.StopPrice, "exact stop touch fills at intended range stop");
            Near(sim.TradeDollars(trade), -stops[i] * 1.25, "MES gross stop dollars include one extra tick exactly once");
        }
        foreach (int side in new[] {1, -1}) {
            var sim = new ManualTradingExitTests();
            // User's $10-per-bar example: ordinary two-point / eight-tick MES range.
            double far = 100 - side * 2;
            var entry = MakeBar(20, far, Math.Max(100, far), Math.Min(100, far), 100);
            sim.m_CompletedBars[20] = entry; sim.m_FirstCompletedBar = sim.m_LastCompletedBar = 20;
            int range = sim.InferRangeTicks(20);
            Check(range == 8, "infer eight ticks from actual $10 MES bar OHLC");
            var trade = sim.Trade(side, -10, range);
            double smallLoss = 100 - side * 1.5;
            sim.ProcessCompletedBar(trade, MakeBar(21, 100, Math.Max(100, smallLoss), Math.Min(100, smallLoss), smallLoss));
            Check(!trade.IsClosed, "reported $7.50 adverse move no longer stops a $10-per-range trade");
            double twoRanges = 100 - side * 4;
            sim.ProcessPartialBar(trade, MakeBar(22, smallLoss, Math.Max(smallLoss, twoRanges), Math.Min(smallLoss, twoRanges), twoRanges));
            Check(!trade.IsClosed, "live partial snapshot still holds at two full adverse ranges");
            sim.m_ActiveTrade = trade; sim.Bars.FullSymbolData.Current = 24;
            sim.Bars.Status = EBarState.Inside; sim.Bars.Close[0] = 100 - side * 4.25;
            sim.CalcBar();
            Near(trade.ExitPrice, 100 - side * 4.25, "live stop triggers at seventeen adverse ticks");
            Near(sim.TradeDollars(trade), -21.25, "$10 MES range has $21.25 stop loss per contract before costs");
            sim.Contracts = 2; sim.RoundTripCostDollars = 2;
            Near(sim.TradeDollars(trade), -44.5, "stop result scales by contracts and deducts round-trip cost");
        }
    }

    static void SignalColorExitParity()
    {
        foreach (int side in new[] {1, -1})
        foreach (double tick in new[] {.25, .5, 1.0})
        foreach (double profitTicks in new[] {-5.0, -1, 0, .0000005, 1, 2, 5})
        foreach (int color in new[] {-1, 0, 1})
        foreach (bool completed in new[] {false, true}) {
            var sim = new ManualTradingExitTests { TakeOneBarProfitWhenFlat = false, m_TickSize = tick };
            var trade = sim.Trade(side, -10, 8);
            double close = 100 + side * profitTicks * tick;
            double open = close - color * tick;
            bool signalExit = LiveSignal.IsProfitableOpposingColorClose(side, completed, open, close, 100, tick);
            bool expected = completed && side * color < 0 && profitTicks > 1e-6;
            Check(signalExit == expected, "live signal requires completed profitable opposing close");
            var bar = MakeBar(21, open, Math.Max(open, close), Math.Min(open, close), close);
            if (completed) sim.ProcessCompletedBar(trade, bar);
            else sim.ProcessPartialBar(trade, bar);
            Check(trade.IsClosed == signalExit, "simulation and live signal agree on color exit eligibility");
        }
    }

    static void ProfitTargetOption()
    {
        foreach (int side in new[] {1, -1})
        foreach (double pnl in new[] {-10.0, 0, 10})
        foreach (bool enabled in new[] {false, true}) {
            var sim = new ManualTradingExitTests { TakeOneBarProfitWhenFlat = enabled };
            var trade = sim.Trade(side, pnl, 8);
            bool targetMode = enabled && pnl == 0;
            Check(trade.UseProfitTarget == targetMode, "one-range option applies only to flat realized session P&L");
            Near(trade.StopPrice, 100 - side * 4.25, "profit option preserves two-range-plus-one-tick protective stop");
            double beyond = 100 + side * 2.25;
            sim.ProcessCompletedBar(trade, MakeBar(11, 100, Math.Max(100, beyond), Math.Min(100, beyond), beyond));
            Check(trade.IsClosed == targetMode, "disabled option runs beyond one-range profit on same-color bars");
            if (targetMode) {
                Near(trade.ExitPrice, 100 + side * 2, "enabled flat-day target fills at one full range");
            } else {
                double losing = 100 - side * .25;
                sim.ProcessCompletedBar(trade, MakeBar(12, losing + side * .25,
                    Math.Max(100, losing), Math.Min(100, losing), losing));
                Check(!trade.IsClosed, "running mode retains profitable-close requirement on losing opposite-color bar");
                double close = 100 + side;
                sim.ProcessCompletedBar(trade, MakeBar(13, close + side * .25,
                    Math.Max(close, close + side * .25), Math.Min(close, close + side * .25), close));
                Check(trade.IsClosed, "running mode exits next profitable completed opposite-color bar");
                Near(trade.ExitPrice, 100 + side * .5, "running mode includes two-tick adverse exit slippage");
            }
            // Settings determine each new entry's mode; they do not rewrite an
            // already accepted trade's latched exits.
            var latched = sim.Trade(side, 0, 8);
            sim.TakeOneBarProfitWhenFlat = !enabled;
            Check(latched.UseProfitTarget == enabled, "existing entry retains its chosen target mode");
            Check(sim.Trade(side, 0, 8).UseProfitTarget == !enabled, "next entry uses changed target option");
            sim.TakeOneBarProfitWhenFlat = false;
            var stopped = sim.Trade(side, 0, 8);
            double adverse = stopped.StopPrice;
            sim.ProcessPartialBar(stopped, MakeBar(11, 100, Math.Max(100, adverse), Math.Min(100, adverse), adverse));
            Check(stopped.IsClosed, "running mode still exits when protective stop is touched");
            Near(stopped.ExitPrice, adverse, "running option leaves protective stop fill unchanged");
        }
    }

    static void EdgeCases()
    {
        foreach (int side in new[] {1, -1}) {
            var sim = new ManualTradingExitTests();
            foreach (double pnl in new[] {-10.0, 10})
            foreach (int profitTicks in new[] {-1, 0, 1, 2, 5}) {
                var trade = sim.Trade(side, pnl, 4);
                double close = 100 + side * profitTicks * .25;
                double open = close + side * .25;
                var bar = MakeBar(11, open, Math.Max(open, close), Math.Min(open, close), close);
                sim.ProcessCompletedBar(trade, bar);
                Check(trade.IsClosed == (profitTicks > 0), "only pre-slippage profitable opposite closes exit on nonzero days");
                if (trade.IsClosed) {
                    Near(trade.ExitPrice, close - side * .5, "color fill has exactly two adverse ticks");
                    Near(sim.TradeDollars(trade), (profitTicks - 2) * 1.25, "labels include slippage, even a marginal-profit loss");
                }
            }
            var noExit = sim.Trade(side, -10, 4);
            double favorable = 100 + side * .5;
            sim.ProcessCompletedBar(noExit, MakeBar(10, 100, 110, 90, 100));
            Check(!noExit.IsClosed, "entry bar cannot retroactively exit");
            sim.ProcessPartialBar(noExit, MakeBar(11, favorable + side * .25, 100.75, 99.25, favorable));
            Check(!noExit.IsClosed, "forming opposite color cannot trigger a close exit");
            sim.ProcessCompletedBar(noExit, MakeBar(11, 100, 100.75, 99.25, favorable));
            sim.ProcessCompletedBar(noExit, MakeBar(12, favorable, 100.75, 99.25, favorable));
            Check(!noExit.IsClosed, "same color and doji hold");
            var zero = sim.Trade(side, 0, 8);
            Near(zero.TargetPrice, 100 + side * 2, "eight-tick chart target is eight ticks, not four");
            double belowTarget = 100 + side * .5;
            sim.ProcessCompletedBar(zero, MakeBar(11, belowTarget + side * .25, 100.75, 99.25, belowTarget));
            Check(!zero.IsClosed, "zero-day target mode ignores early opposing color");
            var target = MakeBar(12, 100, side > 0 ? 102 : 100.25, side > 0 ? 99.75 : 98, 100);
            sim.ProcessPartialBar(zero, target);
            Near(zero.ExitPrice, zero.TargetPrice, "target fill has no extra two-tick deduction");
            var stop = sim.Trade(side, -10, 4);
            sim.ProcessCompletedBar(stop, MakeBar(11, 100, 105, 95, 100 + side * .25));
            Near(stop.ExitPrice, stop.StopPrice, "stop wins ambiguous historical bar without another slippage charge");
            var gap = sim.Trade(side, -10, 4);
            double gapPrice = 100 - side * 3;
            sim.ProcessCompletedBar(gap, MakeBar(11, gapPrice, Math.Max(100, gapPrice), Math.Min(100, gapPrice), 100));
            Near(gap.ExitPrice, gapPrice, "gap uses worse open rather than clipping to stop");
            var partial = sim.Trade(side, 0, 4);
            sim.ProcessPartialBar(partial, MakeBar(11, 100, 103, 97, 100));
            Near(partial.ExitPrice, partial.StopPrice, "partial historical snapshot resolves stop before target");
            sim.ProtectiveStopLossTicks = 1;
            Near(sim.Trade(side, 0, 4).StopPrice, 100 - side * 2.25, "override cannot tighten two-range stop");
            sim.ProtectiveStopLossTicks = 12;
            Near(sim.Trade(side, 0, 4).StopPrice, 100 - side * 3, "explicit wider stop remains supported");
            sim.ProtectiveStopLossTicks = 0;
            sim.m_ActiveTrade = sim.Trade(side, -10, 4); var live = sim.m_ActiveTrade;
            sim.Bars.Status = EBarState.Open; sim.Bars.Close[0] = 100 - side * 3;
            sim.CalcBar();
            Near(live.ExitPrice, sim.Bars.Close[0], "first live tick handles stop gap and overshoot");
            sim.m_ActiveTrade = sim.Trade(side, 10, 4); live = sim.m_ActiveTrade;
            sim.Bars.Status = EBarState.Inside; sim.Bars.Close[0] = 100 + side * .25;
            sim.CalcBar(); Check(!live.IsClosed, "live forming bar waits for color close");
            sim.Bars.Status = EBarState.Close; sim.Bars.Open[0] = 100 + side * .5;
            sim.Bars.High[0] = 100.75; sim.Bars.Low[0] = 99.25;
            sim.CalcBar();
            Near(live.ExitPrice, sim.Bars.Close[0] - side * .5, "live close uses adjusted color fill");
            int priorExits = sim.exits; sim.CalcBar(); Check(sim.exits == priorExits, "duplicate close never tallies twice");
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
            graphics.Clear(Color.Gray); drawer.Publish(new[] { mark }); drawer.Draw(context, EDrawPhases.Final);
            Check(bitmap.GetPixel(25, 100).ToArgb() == Color.White.ToArgb(), "white entry geometry points right from left candle edge");
            Check(bitmap.GetPixel(99, 100).ToArgb() == Color.White.ToArgb(), "white exit geometry points left from right candle edge");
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
            Check(bitmap.GetPixel(18, 100).ToArgb() == Color.White.ToArgb(), "entry arrow tracks zoomed candle edge");
            Check(bitmap.GetPixel(146, 100).ToArgb() == Color.White.ToArgb(), "exit arrow uses exact chart index despite identical bar times");
        }
    }
    static void Main() {
        RangeStopRegression(); ExitParity(); SignalColorExitParity(); ProfitTargetOption(); EdgeCases(); AccountingAndAnchors(); Rendering();
        Console.WriteLine("PASS: " + checks + " manual trading/Renko exit and annotation assertions");
    }
}
