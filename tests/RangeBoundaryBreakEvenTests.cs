using System;

// Production stop management and submission with broker orders recorded.
class RangeBoundaryBreakEvenTests {
    const int SpreadAllowanceTicks = 2;
    enum CalculationReason { Default, OrderFilled }
    class EnvironmentData { public CalculationReason CalcReason; }
    EnvironmentData Environment = new EnvironmentData();
    class BarData {
        public bool LastBarOnChart = true;
        public double[] Low = {100}, High = {101}, Close = {101};
    }
    class StrategyData { public double AvgEntryPrice; }
    class Order {
        public int Sends; public double Price;
        public void Send(double price) { Sends++; Price = price; }
    }
    BarData Bars = new BarData();
    StrategyData StrategyInfo = new StrategyData();
    bool AutoProtectiveStopOn1BarProfit = true, m_SessionProfitRuleActive, m_KillModeActive;
    bool m_OppositeColorProfitArmed;
    int ProtectiveStopLossTicks, m_DrawdownRangeTicks;
    double m_DrawdownEntryPrice, m_BestExitQuote;
    double m_ProtectiveStopPrice, m_ProfitTargetPrice, m_OppositeColorStopPrice;
    double rangeTicks = 4;
    Order m_BuyExitStop = new Order(), m_SellExitStop = new Order();
    Order m_BuyExitLimit = new Order(), m_SellExitLimit = new Order();
    Order m_ColorTrailLongStop = new Order(), m_ColorTrailShortStop = new Order();
    double GetActiveRangeTicks(double tick) { return rangeTicks; }
    double RoundToTick(double price, double tick) { return Math.Round(price / tick) * tick; }
    bool m_BreakEvenRangeReached;
    double previewPrice;
    void UpdateBreakEvenPreview(double price, int direction) { previewPrice = price; }
    void UpdateStopLine() { }

    // PRODUCTION_METHODS

    static int checks;
    static void Check(bool condition, string message) {
        checks++; if (!condition) throw new Exception(message);
    }
    static void TwoRangeDrawdown() {
        foreach (int side in new[] {1, -1})
        foreach (double tick in new[] {.25, .5}) {
            var trade = new RangeBoundaryBreakEvenTests {
                rangeTicks = 7, m_SessionProfitRuleActive = true, ProtectiveStopLossTicks = 3
            };
            const double entry = 100;
            double initial = entry - side * 16 * tick;
            trade.StrategyInfo.AvgEntryPrice = entry;
            trade.InitializeProtectiveStop(side, entry, tick);
            Check(trade.m_ProtectiveStopPrice == initial &&
                trade.GetProtectiveStopLossTicks(tick, sessionRule: true) == 16,
                "Shift and pin previews and initial orders use two ranges plus spread regardless of the legacy override");
            trade.Bars.High[0] = entry + 20 * tick;
            trade.Bars.Low[0] = entry - 20 * tick;
            trade.Bars.Close[0] = entry + side * 7 * tick;
            trade.Environment.CalcReason = CalculationReason.OrderFilled;
            trade.UpdateProtectiveStopManagement(side, tick);
            Check(trade.m_ProtectiveStopPrice == initial, "fill recalculation cannot tighten from cached chart data");

            trade.Environment.CalcReason = CalculationReason.Default;
            trade.Bars.Close[0] = entry;
            trade.UpdateProtectiveStopManagement(side, tick);
            Check(trade.m_ProtectiveStopPrice == initial, "pre-entry extremes cannot advance the stop");
            trade.Bars.Close[0] = entry + side * 7 * tick;
            trade.rangeTicks = 4;
            trade.UpdateProtectiveStopManagement(side, tick);
            trade.SubmitActiveExitOrders(side);
            double expectedStop = entry - side * 9 * tick;
            var stop = side > 0 ? trade.m_BuyExitStop : trade.m_SellExitStop;
            var otherStop = side > 0 ? trade.m_SellExitStop : trade.m_BuyExitStop;
            Check(trade.m_BestExitQuote == entry + side * 5 * tick &&
                stop.Price == expectedStop && stop.Sends == 1 && otherStop.Sends == 0,
                "a five-tick realizable peak submits a nine-tick loss stop using the entry-time range");
            trade.Bars.Close[0] = entry + side * 9 * tick;
            trade.UpdateProtectiveStopManagement(side, tick);
            Check(trade.m_ProtectiveStopPrice == entry - side * 7 * tick && trade.previewPrice == 0,
                "the one-range milestone keeps the two-range trail instead of using the legacy break-even jump");
            trade.Bars.Close[0] = entry;
            trade.UpdateProtectiveStopManagement(side, tick);
            Check(trade.m_ProtectiveStopPrice == entry - side * 7 * tick, "retracement cannot loosen the stop");
            trade.Bars.Close[0] = entry + side * 20 * tick;
            trade.UpdateProtectiveStopManagement(side, tick);
            Check(trade.m_ProtectiveStopPrice == entry, "the loss stop cannot move into profit");

            trade.rangeTicks = 7;
            trade.InitializeProtectiveStop(side, entry + side * tick / 2, tick);
            Check(trade.m_DrawdownRangeTicks == 7 && side * (trade.m_ProtectiveStopPrice - entry) < 0,
                "a new trade starts with a fresh quote peak and stop");
            trade.Bars.Close[0] = entry + side * 20 * tick;
            trade.UpdateProtectiveStopManagement(side, tick);
            Check(trade.m_ProtectiveStopPrice == entry, "a fractional fill caps the stop on the loss side of the tick");
        }
    }

    static void Main() {
        TwoRangeDrawdown();
        foreach (int side in new[] {1, -1}) foreach (int range in new[] {4, 6, 7, 8})
        foreach (double tick in new[] {.25, .5}) {
            var trade = new RangeBoundaryBreakEvenTests(); trade.rangeTicks = range;
            double boundary = 100 + side * (range + 2) * tick;
            trade.Bars.Low[0] = side > 0 ? 100 : boundary;
            trade.Bars.High[0] = side > 0 ? boundary : 100;
            // Trigger is one full range plus two spread ticks from the fill.
            double entry = 100;
            double bufferedStop = entry - side * 2 * tick;
            trade.StrategyInfo.AvgEntryPrice = entry;
            double originalStop = entry - side * 10 * tick;
            trade.m_ProtectiveStopPrice = originalStop;
            trade.m_ProfitTargetPrice = entry + side * 4 * tick;
            double target = trade.m_ProfitTargetPrice;
            // Regression: adverse excursion, full-range recovery to entry,
            // then a chart boundary reached with only one tick of actual profit.
            trade.Bars.Close[0] = entry - side * range * tick;
            trade.UpdateRangeBoundaryBreakEven(side, tick);
            Check(trade.m_ProtectiveStopPrice == originalStop, "adverse excursion cannot promote stop");
            trade.Bars.Close[0] = entry;
            trade.UpdateRangeBoundaryBreakEven(side, tick);
            Check(trade.m_ProtectiveStopPrice == originalStop, "one range recovery to entry is not profit");
            if (side > 0) trade.Bars.Low[0] = entry - (range - 1) * tick;
            else trade.Bars.High[0] = entry + (range - 1) * tick;
            trade.Bars.Close[0] = entry + side * tick;
            trade.UpdateRangeBoundaryBreakEven(side, tick);
            Check(trade.m_ProtectiveStopPrice == originalStop,
                  "full range from adverse chart extreme with one tick profit cannot promote stop");
            trade.Bars.Close[0] = entry + side * range * tick;
            trade.UpdateRangeBoundaryBreakEven(side, tick);
            Check(trade.m_ProtectiveStopPrice == originalStop && trade.previewPrice == 0,
                  "one chart range before accounting for spread does not qualify");
            trade.Bars.Close[0] = boundary - side * tick;
            trade.UpdateRangeBoundaryBreakEven(side, tick);
            Check(trade.m_ProtectiveStopPrice == originalStop && trade.previewPrice == 0,
                  "preview stays hidden and earlier chart extreme at boundary cannot trigger before live price reaches it");
            trade.Bars.Close[0] = boundary;
            trade.UpdateRangeBoundaryBreakEven(side, tick);
            trade.SubmitActiveExitOrders(side);
            Order stop = side > 0 ? trade.m_BuyExitStop : trade.m_SellExitStop;
            Check(trade.previewPrice == bufferedStop && trade.m_ProtectiveStopPrice == bufferedStop && stop.Sends == 1 && stop.Price == bufferedStop,
                  "legacy EMA mode still submits the two-tick-loss stop after one range plus spread");
            Check(trade.m_ProfitTargetPrice == target, "target stays active and unchanged");
            trade.Bars.Close[0] = boundary - side * 2 * tick;
            trade.UpdateRangeBoundaryBreakEven(side, tick);
            Check(trade.m_ProtectiveStopPrice == bufferedStop && trade.previewPrice == bufferedStop,
                  "retracement preserves the stop and its displayed level");
            trade.Bars.Close[0] = entry - side * tick;
            trade.UpdateRangeBoundaryBreakEven(side, tick);
            trade.SubmitActiveExitOrders(side);
            Check(trade.m_ProtectiveStopPrice == bufferedStop && stop.Price == bufferedStop,
                  "returning through entry cannot widen the native protective stop");
            trade.m_ProtectiveStopPrice = entry + side * tick;
            trade.Bars.Close[0] = boundary;
            trade.UpdateRangeBoundaryBreakEven(side, tick);
            Check(trade.m_ProtectiveStopPrice == entry + side * tick, "never loosen a tighter stop");
            foreach (string gate in new[] {"disabled", "flat", "kill", "historical", "range", "entry", "not favorable"}) {
                trade.m_ProtectiveStopPrice = originalStop;
                trade.AutoProtectiveStopOn1BarProfit = gate != "disabled";
                trade.m_KillModeActive = gate == "kill";
                trade.Bars.LastBarOnChart = gate != "historical";
                trade.rangeTicks = gate == "range" ? 0 : range;
                trade.StrategyInfo.AvgEntryPrice = gate == "entry" ? 0 : gate == "not favorable" ? boundary : entry;
                trade.UpdateRangeBoundaryBreakEven(gate == "flat" ? 0 : side, tick);
                Check(trade.m_ProtectiveStopPrice == originalStop, gate + " suppresses promotion");
            }
        }
        foreach (int side in new[] {1, -1}) {
            var manual = new RangeBoundaryBreakEvenTests();
            manual.StrategyInfo.AvgEntryPrice = 100.25;
            manual.m_ProtectiveStopPrice = 100.25 - side * 4;
            manual.m_ProfitTargetPrice = 100.25 + side * 2;
            double expected = 100.25 - side * .5;
            manual.MoveProtectiveStopToBreakEven(side, .25);
            Order stop = side > 0 ? manual.m_BuyExitStop : manual.m_SellExitStop;
            Check(manual.m_ProtectiveStopPrice == expected && stop.Price == expected && stop.Sends == 1,
                  "manual break-even click uses the same two-tick allowance");
            manual.m_ProtectiveStopPrice = 100.25 + side * .25;
            manual.MoveProtectiveStopToBreakEven(side, .25);
            Check(manual.m_ProtectiveStopPrice == 100.25 + side * .25 && stop.Price == manual.m_ProtectiveStopPrice,
                  "manual break-even preserves a tighter stop");
        }
        Console.WriteLine("PASS: " + checks + " live drawdown and legacy break-even assertions");
    }
}
