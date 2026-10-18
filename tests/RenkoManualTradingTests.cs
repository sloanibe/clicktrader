using System;
using System.Globalization;
using System.Drawing;
using System.Collections.Generic;
class RenkoManualTradingTests
{
    class BarValue { public int Number; public DateTime Time; public double Open, High, Low, Close; }
    class Trade {
        public int EntryBar, LastProcessed, ExitBar, Direction;
        public double EntryPrice, StopPrice, ExitPrice;
        public DateTime ExitTime;
        public bool Closed;
        public double TargetPrice;
    }
    private readonly Dictionary<int, BarValue> m_Bars = new Dictionary<int, BarValue>();
    private readonly List<Trade> m_Trades = new List<Trade>();
    private int Contracts = 1;
    private int DayStartHour, DayStartMinute;
    private int OneBarProfitTicks, m_LastCompleted = -1;
    private double m_BigPointValue = 5;
    private sealed class TradeMark {
        public int EntryBar, ExitBar, Direction;
        public double EntryPrice, ExitPrice, StopPrice, Dollars, TotalDollars;
        public bool Closed;
    }
    private double m_TickSize = .25;
    // PRODUCTION_METHODS
    static int checks;
    static void Check(bool value, string message) {
        checks++; if (!value) throw new Exception(message);
    }
    static Trade Entry() {
        return new Trade { Direction = 1, EntryBar = 10, LastProcessed = 10, EntryPrice = 100, StopPrice = 98.75 };
    }
    static BarValue Bar(int number, double open, double low, double close) {
        return new BarValue { Number = number, Open = open, High = Math.Max(open, close), Low = low, Close = close };
    }
    static void Main() {
        var indicator = new RenkoManualTradingTests();
        var prior = Bar(9, 99, 98, 100);
        Check(IsLowerTailSetup(Bar(10, 100, 98.5, 101), prior), "tail below previous body qualifies");
        Check(!IsLowerTailSetup(Bar(10, 100, 99, 101), prior), "equal previous body boundary does not qualify");
        Check(!IsLowerTailSetup(Bar(10, 98, 98, 99), prior), "body without lower tail does not qualify");
        var trade = Entry();
        indicator.ProcessBar(trade, Bar(10, 100, 95, 99), true);
        Check(!trade.Closed, "entry bar cannot retroactively stop or exit trade");
        indicator.ProcessBar(trade, Bar(11, 101, 99, 100.25), false);
        Check(!trade.Closed, "forming bearish bar cannot color exit");
        indicator.ProcessBar(trade, Bar(11, 101, 99, 100.25), true);
        Check(trade.Closed && trade.ExitPrice == 99.75 && trade.ExitBar == 11, "profitable bearish close fills two ticks below close");
        trade = Entry();
        indicator.ProcessBar(trade, Bar(11, 100, 99, 100), true);
        indicator.ProcessBar(trade, Bar(12, 100, 99, 101), true);
        Check(!trade.Closed, "doji and bullish bars keep trade open");
        indicator.ProcessBar(trade, Bar(13, 101, 99, 100.5), true);
        Check(trade.Closed && trade.ExitPrice == 100, "first later bearish bar fills with two tick slippage");
        trade = Entry();
        indicator.ProcessBar(trade, Bar(11, 100, 98.75, 99), true);
        Check(trade.ExitPrice == 98.75, "exact stop touch beats bearish close");
        trade = Entry();
        indicator.ProcessBar(trade, Bar(11, 98, 97, 99), true);
        Check(trade.ExitPrice == 98, "gap exit uses worse open price");
        trade = Entry();
        indicator.ProcessBar(trade, Bar(11, 100, 98.5, 100), false);
        Check(trade.Closed && trade.ExitPrice == 98.75, "forming bar stop touch exits immediately");
        indicator.ProcessBar(trade, Bar(12, 97, 96, 96), true);
        Check(trade.ExitPrice == 98.75, "closed trade cannot be overwritten");
        foreach (int side in new[] {1, -1}) {
            trade = Entry(); trade.Direction = side;
            trade.StopPrice = 100 - side * 2;
            for (int number = 11; number <= 12; number++) {
                double close = number == 11 ? 100 : 100 - side * .5;
                var opposing = Bar(number, close + side * .25, 99, close);
                opposing.High = 101;
                indicator.ProcessBar(trade, opposing, true);
                Check(!trade.Closed, "break-even and losing opposite close cannot exit before tail stop");
            }
            var stopBar = Bar(13, 100, side > 0 ? 98 : 99, 100);
            stopBar.High = side > 0 ? 101 : 102;
            indicator.ProcessBar(trade, stopBar, false);
            Check(trade.Closed && trade.ExitPrice == trade.StopPrice,
                  "tail stop exits adverse trade intrabar on both sides");
        }
        Check(GetDirection(101, 100) == 1, "EMA 8 above 24 means long");
        Check(GetDirection(99, 100) == -1, "EMA 8 below 24 means short");
        Check(GetDirection(100, 100) == 0 && GetDirection(Double.NaN, 100) == 0,
              "equal or unavailable EMAs cannot infer direction");
        trade = Entry(); trade.Direction = -1; trade.StopPrice = 102;
        var shortBar = Bar(11, 100, 99, 99); shortBar.High = 101;
        indicator.ProcessBar(trade, shortBar, true);
        Check(!trade.Closed, "bearish bar continues short");
        shortBar = Bar(12, 99, 99, 99.75); shortBar.High = 101;
        indicator.ProcessBar(trade, shortBar, false);
        Check(!trade.Closed, "forming bullish bar does not exit short");
        indicator.ProcessBar(trade, shortBar, true);
        Check(trade.Closed && trade.ExitPrice == 100.25, "profitable bullish close fills two ticks above close for short");
        trade = Entry(); trade.Direction = -1; trade.StopPrice = 102;
        shortBar = Bar(11, 100, 99, 101); shortBar.High = 102;
        indicator.ProcessBar(trade, shortBar, true);
        Check(trade.Closed && trade.ExitPrice == 102, "short upper stop takes priority over color close");
        trade = Entry(); trade.Direction = -1; trade.StopPrice = 102;
        shortBar = Bar(11, 103, 99, 100); shortBar.High = 104;
        indicator.ProcessBar(trade, shortBar, true);
        Check(trade.ExitPrice == 103, "short gap uses worse opening price");
        shortBar = Bar(10, 100, 99, 99); shortBar.High = 102;
        Check(IsTailSetup(shortBar, prior, -1), "optional tail test mirrors for shorts");
        DateTime time = new DateTime(2026, 10, 16);
        var lower = Bar(20, 99, 98, 100); lower.Time = time;
        var upper = Bar(21, 101, 100, 102); upper.Time = time;
        indicator.m_Bars[20] = lower; indicator.m_Bars[21] = upper;
        BarValue found;
        Check(indicator.TryFindClickedBar(20, time, 101, out found) && found.Number == 20,
              "exact index distinguishes bricks sharing timestamp");
        Check(indicator.TryFindClickedBar(-1, time, 101, out found) && found.Number == 21,
              "timestamp and price fallback resolves unavailable click index");
        Check(!indicator.TryFindClickedBar(22, time.AddDays(1), 101, out found),
              "forming or unknown timestamp never falls back to a different bar");
        PointF entryTip = ArrowTip(100, 20, 60, true);
        PointF exitTip = ArrowTip(140, 20, 90, false);
        Check(entryTip.X == 93 && entryTip.Y == 60, "entry tip sits at left body edge and exact close height");
        Check(exitTip.X == 147 && exitTip.Y == 90, "exit tip sits at right body edge and exact close height");
        Check(ArrowTip(120, 20, 60, true).X - entryTip.X == 20,
              "adjacent Renko bars retain separate positions regardless of timestamps");
        using (var bitmap = new Bitmap(200, 130)) {
            using (Graphics graphics = Graphics.FromImage(bitmap)) {
                graphics.Clear(Color.Gray);
                DrawArrow(graphics, entryTip, true);
                DrawArrow(graphics, exitTip, false);
            }
            Check(bitmap.GetPixel(85, 60).ToArgb() == Color.White.ToArgb(),
                  "entry arrow is rendered as white geometry without a font glyph");
            Check(bitmap.GetPixel(155, 90).ToArgb() == Color.White.ToArgb(),
                  "exit arrow geometry points left toward its candle");
        }
        var removed = Entry(); removed.Closed = true; removed.ExitBar = 14;
        var preserved = Entry(); preserved.EntryBar = 20;
        indicator.m_Trades.Add(removed); indicator.m_Trades.Add(preserved);
        Check(indicator.RemoveTradeAt(10) && indicator.m_Trades.Count == 1 &&
              indicator.m_Trades[0] == preserved,
              "removing closed trade preserves other trade and active tracking");
        Check(!indicator.RemoveTradeAt(14) && indicator.m_Trades.Count == 1,
              "exit bar click cannot remove an unrelated trade");
        Check(indicator.RemoveTradeAt(20) && indicator.m_Trades.Count == 0,
              "removing active entry clears tracking and releases overlapping bars");
        Check(!indicator.RemoveTradeAt(20), "removal cannot delete a trade twice");
        var profit = Entry(); profit.Closed = true; profit.ExitBar = 12; profit.ExitPrice = 101;
        Check(TradeDollars(profit, 5, 1) == 5, "one point MES long earns five dollars");
        profit.ExitPrice = 100.25;
        Check(TradeDollars(profit, 5, 1) == 1.25, "one tick MES earns one dollar twenty five cents");
        profit.Direction = -1; profit.ExitPrice = 99;
        Check(TradeDollars(profit, 5, 2) == 10, "profitable short scales by contract count");
        profit.ExitPrice = 100.25;
        Check(TradeDollars(profit, 5, 1) == -1.25, "short adverse tick is negative dollars");
        Check(Double.IsNaN(TradeDollars(profit, 0, 1)), "missing instrument multiplier is unavailable rather than guessed");
        Check(Double.IsNaN(TradeDollars(Entry(), 5, 1)), "open trades contribute no realized profit");
        Check(DollarText(-1.25) == "-$1.25" && DollarText(5) == "+$5.00" &&
              DollarText(0) == "$0.00", "dollar labels include direction and cents");
        profit.Direction = 1; profit.ExitPrice = 101;
        var loss = Entry(); loss.EntryBar = 20; loss.Closed = true; loss.ExitBar = 22; loss.ExitPrice = 99.5;
        var open = Entry(); open.EntryBar = 30;
        indicator.m_Trades.Clear();
        indicator.m_Trades.Add(loss); indicator.m_Trades.Add(open); indicator.m_Trades.Add(profit);
        var marks = indicator.BuildTradeMarks();
        Check(marks[0].EntryBar == 10 && marks[0].Dollars == 5 && marks[0].TotalDollars == 5,
              "historical insertion orders tally by chart entry");
        Check(marks[1].Dollars == -2.5 && marks[1].TotalDollars == 2.5,
              "running total includes gains and losses");
        Check(!marks[2].Closed && Double.IsNaN(marks[2].Dollars),
              "open trade leaves realized running tally unchanged");
        indicator.RemoveTradeAt(10);
        marks = indicator.BuildTradeMarks();
        Check(marks[0].EntryBar == 20 && marks[0].TotalDollars == -2.5,
              "deleting an earlier trade recalculates later running totals");
        indicator.Contracts = 3;
        Check(indicator.BuildTradeMarks()[0].Dollars == -7.5, "configured quantity scales displayed dollars");
        var tailBar = Bar(10, 100, 99, 101); tailBar.High = 102;
        Check(EntryTailStop(tailBar, 1, .25) == 98.5, "long losing exit is two ticks below entry tail");
        Check(EntryTailStop(tailBar, -1, .25) == 102.5, "short losing exit is two ticks above entry tail");
        Check(EntryTailStop(tailBar, 1, .5) == 98 && EntryTailStop(tailBar, -1, .5) == 103,
              "tail offset scales with instrument tick size");
        foreach (int side in new[] {1, -1}) {
            var slipped = Entry(); slipped.Direction = side; slipped.StopPrice = 100 - side * 3;
            var reversal = Bar(11, 100 + side * 2, 99, 100 + side);
            reversal.High = 102;
            indicator.ProcessBar(slipped, reversal, true);
            Check(slipped.Closed && slipped.ExitPrice == 100 + side * .5,
                  "two tick adverse slippage mirrors long and short profit exits");
            Check(TradeDollars(slipped, 5, 1) == 2.5,
                  "MES dollar calculation uses slippage adjusted price");
        }
        indicator.Contracts = 1;
        indicator.m_Trades.Clear();
        var first = Entry(); first.StopPrice = 98;
        var second = Entry(); second.EntryBar = 11; second.LastProcessed = 11;
        second.EntryPrice = 99; second.StopPrice = 97;
        indicator.m_Trades.Add(first); indicator.m_Trades.Add(second);
        indicator.UpdateOpenTrades(Bar(12, 100, 99, 99.5), true);
        Check(!first.Closed && second.Closed && second.ExitPrice == 99,
              "same reversal exits profitable second entry while losing first stays open");
        indicator.UpdateOpenTrades(Bar(13, 99, 97.75, 97.75), false);
        Check(first.Closed && first.ExitPrice == 97.75 && second.ExitPrice == 99,
              "live stop only closes remaining affected trade and preserves earlier exit");
        marks = indicator.BuildTradeMarks();
        Check(marks[0].EntryBar == 11 && marks[0].TotalDollars == 0 && marks[1].EntryBar == 10 &&
              marks[1].TotalDollars == -11.25, "overlapping trade totals follow exit chronology");
        indicator.m_Trades.Clear();
        first = Entry(); second = Entry(); second.EntryBar = 11; second.LastProcessed = 11;
        second.EntryPrice = 101; second.StopPrice = 99.5;
        indicator.m_Trades.Add(first); indicator.m_Trades.Add(second);
        indicator.UpdateOpenTrades(Bar(12, 100, 99.25, 99.25), false);
        Check(!first.Closed && second.Closed, "different entry tails maintain independent intrabar stops");
        Check(indicator.RemoveTradeAt(11) && indicator.m_Trades.Count == 1,
              "deleting overlapping stopped trade preserves first open trade");
        indicator.UpdateOpenTrades(Bar(13, 102, 101, 101.5), true);
        Check(first.Closed && first.ExitPrice == 101, "preserved trade continues after deleting overlapping entry");
        indicator.m_Trades.Clear();
        first = Entry(); second = Entry(); second.EntryBar = 11; second.LastProcessed = 11;
        second.EntryPrice = 100.5;
        indicator.m_Trades.Add(first); indicator.m_Trades.Add(second);
        indicator.UpdateOpenTrades(Bar(12, 102, 101, 101.5), true);
        Check(first.Closed && second.Closed && first.ExitBar == 12 && second.ExitBar == 12,
              "one opposite bar can exit all qualifying overlapping trades");
        indicator.m_Trades.Clear();
        first = Entry(); first.Closed = true; first.ExitBar = 12; first.ExitPrice = 101;
        first.ExitTime = new DateTime(2026, 10, 15, 23, 59, 0);
        second = Entry(); second.Closed = true; second.EntryBar = 13; second.ExitBar = 15;
        second.ExitPrice = 99; second.ExitTime = new DateTime(2026, 10, 16, 0, 0, 0);
        indicator.m_Trades.Add(first); indicator.m_Trades.Add(second);
        marks = indicator.BuildTradeMarks();
        Check(marks[0].TotalDollars == 5 && marks[1].TotalDollars == -5,
              "midnight resets totals instead of carrying yesterday profit");
        indicator.DayStartHour = 6; indicator.DayStartMinute = 30;
        Check(indicator.GetTradeDay(new DateTime(2026, 10, 16, 6, 29, 59)) == new DateTime(2026, 10, 15),
              "before configured day start belongs to previous trading day");
        Check(indicator.GetTradeDay(new DateTime(2026, 10, 16, 6, 30, 0)) == new DateTime(2026, 10, 16),
              "exact configured start opens new trading day");
        first.ExitTime = new DateTime(2026, 10, 16, 6, 29, 0);
        second.ExitTime = new DateTime(2026, 10, 16, 6, 30, 0);
        marks = indicator.BuildTradeMarks();
        Check(marks[0].TotalDollars == 5 && marks[1].TotalDollars == -5,
              "custom boundary resets same calendar date totals");
        second.ExitTime = new DateTime(2026, 10, 16, 6, 29, 30);
        Check(indicator.BuildTradeMarks()[1].TotalDollars == 0, "same trading day accumulates normally");
        indicator.RemoveTradeAt(first.EntryBar);
        Check(indicator.BuildTradeMarks()[0].TotalDollars == -5, "deletion updates only remaining day total");
        var overnight = Entry();
        var exitBar = Bar(11, 102, 101, 101.5);
        exitBar.Time = new DateTime(2026, 10, 17, 8, 0, 0);
        indicator.ProcessBar(overnight, exitBar, true);
        Check(overnight.ExitTime == exitBar.Time, "trade records exit timestamp for daily allocation");
        foreach (int side in new[] {1, -1}) {
            var targeted = Entry(); targeted.Direction = side;
            targeted.StopPrice = 100 - side * 3; targeted.TargetPrice = 100 + side;
            var earlyColor = Bar(11, 100 + side * .75, 99.5, 100 + side * .5);
            earlyColor.High = 100.75;
            indicator.ProcessBar(targeted, earlyColor, true);
            Check(!targeted.Closed, "zero day mode ignores opposite color before full bar target");
            var targetBar = Bar(12, 100, side > 0 ? 99.5 : 99, 100 + side);
            targetBar.High = side > 0 ? 101 : 100.5;
            indicator.ProcessBar(targeted, targetBar, false);
            Check(targeted.Closed && targeted.ExitPrice == targeted.TargetPrice,
                  "one bar target exits intrabar at exact target on both sides");
        }
        indicator.DayStartHour = indicator.DayStartMinute = 0;
        indicator.m_Trades.Clear(); indicator.m_Bars.Clear();
        DateTime morning = new DateTime(2026, 10, 16, 8, 0, 0);
        for (int n = 10; n <= 14; n++) {
            var chartBar = Bar(n, 100, 99.5, 100); chartBar.High = 100.5;
            chartBar.Time = morning.AddMinutes(n - 10);
            indicator.m_Bars[n] = chartBar;
        }
        Check(indicator.GetOneBarDistance(10) == 1, "four tick chart measures one point target");
        indicator.OneBarProfitTicks = 8;
        Check(indicator.GetOneBarDistance(10) == 2, "explicit bar size override supports other chart sizes");
        indicator.OneBarProfitTicks = 0;
        var laterTarget = Entry(); laterTarget.EntryBar = 13; laterTarget.EntryPrice = 100;
        var earlierTarget = Entry(); earlierTarget.EntryBar = 10;
        indicator.m_Trades.Add(laterTarget); indicator.m_Trades.Add(earlierTarget);
        indicator.m_Bars[11].High = 101;
        indicator.m_LastCompleted = 14;
        indicator.RebuildTrades(null);
        Check(earlierTarget.TargetPrice == 101 && earlierTarget.Closed,
              "first trade of zero day captures full range");
        Check(laterTarget.TargetPrice == 0,
              "later entry after realized profit keeps normal color exits");
        indicator.RemoveTradeAt(10); indicator.RebuildTrades(null);
        Check(laterTarget.TargetPrice == 101,
              "historical deletion recomputes later zero day target eligibility");
        var overlappingTarget = Entry(); overlappingTarget.EntryBar = 14;
        indicator.m_Trades.Add(overlappingTarget); indicator.RebuildTrades(null);
        Check(overlappingTarget.TargetPrice == 101 && !laterTarget.Closed,
              "overlapping entries while realized day remains zero both latch target");
        indicator.m_Trades.Clear();
        var priorLoss = Entry(); priorLoss.Closed = true; priorLoss.ExitBar = 12;
        priorLoss.ExitTime = indicator.m_Bars[12].Time; priorLoss.ExitPrice = 99;
        indicator.m_Trades.Add(priorLoss);
        Check(indicator.GetDailyRealizedAt(indicator.m_Bars[13]) == -5,
              "daily deficit is not treated as zero");
        priorLoss.ExitTime = priorLoss.ExitTime.AddDays(-1);
        Check(indicator.GetDailyRealizedAt(indicator.m_Bars[13]) == 0,
              "previous day deficit cannot disable new day special target");
        Console.WriteLine("PASS: " + checks + " Renko manual trading assertions");
    }
}
