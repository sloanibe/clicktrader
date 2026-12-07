using System;
using System.Drawing;

class SessionProfitRuleTests {
    class EnvironmentData { public bool IsRealTimeCalc = true; }
    EnvironmentData Environment = new EnvironmentData();
    const int SpreadAllowanceTicks = 2;
    const int OneBarProfitTargetTicks = 5;
    const int OrderQuantity = 1;
    enum EBarState { Open, Close }
    enum ETLStyle { ToolDashed }
    class ITrendLineObject {
        public double Price;
        public bool Deleted;
        public void Delete() { Deleted = true; }
    }
    class InstrumentInfo { public double BigPointValue = 5; }
    class BarData {
        public InstrumentInfo Info = new InstrumentInfo();
        public int CurrentBar = 11;
        public bool LastBarOnChart = true;
        public EBarState Status = EBarState.Open;
        public double[] Open = {100}, Close = {99.75}, High = {101}, Low = {99};
    }
    class StrategyData { public double OpenEquity, AvgEntryPrice = 100; }
    class CloseOrder { public int Sends; public void Send() { Sends++; } }
    class Order {
        public int Sends;
        public double Price;
        public void Send(double price) { Sends++; Price = price; }
    }
    BarData Bars = new BarData();
    StrategyData StrategyInfo = new StrategyData();
    CloseOrder m_CloseLongNextBar = new CloseOrder(), m_CloseShortNextBar = new CloseOrder();
    CloseOrder m_ColorCloseLongNextBar = new CloseOrder(), m_ColorCloseShortNextBar = new CloseOrder();
    bool m_SessionProfitRuleActive = true, m_LetSessionProfitRun = true;
    bool UseOppositeColorExitForProfits, m_ColorCloseExitRequested, m_OppositeColorProfitArmed;
    int m_ProfitRuleEntryBar = 10;
    double m_OppositeColorStopPrice, m_ProtectiveStopPrice, m_ProfitTargetPrice;
    Order m_BuyExitStop = new Order(), m_SellExitStop = new Order();
    Order m_BuyExitLimit = new Order(), m_SellExitLimit = new Order();
    Order m_ColorTrailLongStop = new Order(), m_ColorTrailShortStop = new Order();
    ITrendLineObject m_PinBarStopLine, m_PinBarTargetLine;
    ITrendLineObject m_PinBarTailLine, m_PinBarCompletionLine, m_PinBarLabel;
    double UpdateAndGetRealizedPnL() { return StrategyInfo.OpenEquity; }
    int ProtectiveStopLossTicks;
    double? recoveryProjection;
    double rangeTicks = 4;
    double GetActiveRangeTicks(double tickSize) { return rangeTicks; }
    void ClearRecoveryColorStopProjection() { recoveryProjection = null; }
    double RoundToTick(double price, double tickSize) { return Math.Round(price / tickSize) * tickSize; }
    void UpdateShiftProjectionLine(ref ITrendLineObject line, double price,
                                  Color color, ETLStyle style, int size) {
        if (line == null) line = new ITrendLineObject();
        line.Price = price;
    }

    // PRODUCTION_METHODS

    static int checks;
    static void Check(bool condition, string name) {
        checks++;
        if (!condition) throw new Exception(name);
    }
    static void Main() {
        var trade = new SessionProfitRuleTests();
        foreach (int range in new[] {1, 2, 4, 5, 6, 7, 8, 12, 20}) {
            trade.rangeTicks = range;
            foreach (bool globalMode in new[] {false, true}) {
                trade.UseOppositeColorExitForProfits = globalMode;
                Check(trade.GetProfitTargetTicksForNewTrade(0, .25) == range, "zero P&L targets one range");
                double oneRangeDollars = range * .25 * trade.Bars.Info.BigPointValue;
                Check(trade.GetProfitTargetTicksForNewTrade(oneRangeDollars - .01, .25) == range,
                    "a positive balance below one range keeps the target");
                Check(trade.GetProfitTargetTicksForNewTrade(oneRangeDollars, .25) == 0,
                    "banking one range lets profits run on the next trade");
                Check(trade.GetProfitTargetTicksForNewTrade(-.01, .25) == 0, "negative P&L has no target");
            }
            foreach (int side in new[] {1, -1}) foreach (double tick in new[] {.25, .5, 1.0}) {
                ITrendLineObject stop = null, target = null;
                trade.StrategyInfo.OpenEquity = 0;
                trade.UpdateSessionExitProjectionLines(ref stop, ref target, 100, side, tick);
                Check(stop.Price == 100 - side * (2 * range + 2) * tick,
                      "stop preview uses two ranges plus two spread ticks");
                Check(target.Price == 100 + side * range * tick, "target preview scales in either direction");
                trade.m_ProtectiveStopPrice = stop.Price;
                trade.m_ProfitTargetPrice = 100 + side * trade.GetProfitTargetTicksForNewTrade(0, tick) * tick;
                trade.SubmitActiveExitOrders(side);
                var limit = side > 0 ? trade.m_BuyExitLimit : trade.m_SellExitLimit;
                var protective = side > 0 ? trade.m_BuyExitStop : trade.m_SellExitStop;
                Check(limit.Price == target.Price && protective.Price == stop.Price,
                      "submitted exits agree with preview for the same fill price");
            }
        }
        foreach (int side in new[] {1, -1})
        foreach (int range in new[] {1, 2, 4, 6, 7, 8})
        foreach (bool sessionRule in new[] {false, true})
        foreach (double sessionPnl in new[] {-100.0, 0.0, 100.0})
        foreach (bool pendingColorExit in new[] {false, true}) {
            var protectedTrade = new SessionProfitRuleTests();
            protectedTrade.rangeTicks = range;
            protectedTrade.m_SessionProfitRuleActive = sessionRule;
            protectedTrade.m_LetSessionProfitRun = sessionPnl != 0;
            protectedTrade.m_ColorCloseExitRequested = pendingColorExit;
            protectedTrade.StrategyInfo.OpenEquity = sessionPnl;
            protectedTrade.StrategyInfo.AvgEntryPrice = 100.25;
            // An old saved input cannot widen the two-range-plus-spread cap.
            protectedTrade.ProtectiveStopLossTicks = 100;
            double stop = protectedTrade.StrategyInfo.AvgEntryPrice -
                side * protectedTrade.GetProtectiveStopLossTicks(.25) * .25;
            protectedTrade.m_ProtectiveStopPrice = stop;
            protectedTrade.SubmitActiveExitOrders(side);
            var protectiveOrder = side > 0 ? protectedTrade.m_BuyExitStop : protectedTrade.m_SellExitStop;
            var wrongSideOrder = side > 0 ? protectedTrade.m_SellExitStop : protectedTrade.m_BuyExitStop;
            Check(stop == 100.25 - side * (2 * range + 2) * .25,
                  "protective stop anchored to actual average fill and capped at two ranges plus spread");
            Check(protectiveOrder.Sends == 1 && protectiveOrder.Price == stop && wrongSideOrder.Sends == 0,
                  "native protective stop submitted regardless of session P&L, setup category or pending color exit");
        }
        // A new range selection must replace the preceding target distance.
        trade.rangeTicks = 4;
        Check(trade.GetProfitTargetTicksForNewTrade(0, .25) == 4, "initial four-tick target");
        trade.rangeTicks = 6;
        Check(trade.GetProfitTargetTicksForNewTrade(0, .25) == 6, "six-tick target after range change");
        trade.rangeTicks = 4;
        trade.m_SessionProfitRuleActive = false;
        trade.UseOppositeColorExitForProfits = false;
        Check(trade.GetProfitTargetTicksForNewTrade(-100, .25) == 5, "legacy fixed mode retained");
        trade.UseOppositeColorExitForProfits = true;
        Check(trade.GetProfitTargetTicksForNewTrade(100, .25) == 0, "legacy run mode retained");

        foreach (int side in new[] {1, -1}) {
            ITrendLineObject stop = null, target = null;
            trade.StrategyInfo.OpenEquity = 0;
            trade.UpdateSessionExitProjectionLines(ref stop, ref target, 100, side, .25);
            Check(stop.Price == 100 - side * 2.5, "protective preview matches 10T distance");
            Check(target.Price == 100 + side, "4T target preview on correct side");
            trade.UpdateSessionExitProjectionLines(ref stop, ref target, 100.25, side, .25);
            Check(target.Price == 100.25 + side, "target follows entry");
            var oldTarget = target;
            trade.StrategyInfo.OpenEquity = -.01;
            trade.UpdateSessionExitProjectionLines(ref stop, ref target, 100, side, .25);
            Check(target == null && oldTarget.Deleted, "negative P&L removes fixed target preview");
            Check(stop != null && !stop.Deleted, "protective preview retained in recovery");
            trade.StrategyInfo.OpenEquity = 5;
            trade.UpdateSessionExitProjectionLines(ref stop, ref target, 100, side, .25);
            Check(target == null, "one range banked removes the fixed target preview");
            trade.StrategyInfo.OpenEquity = 0;
            trade.UpdateSessionExitProjectionLines(ref stop, ref target, 100, side, .25);
            Check(target != null, "zero P&L recreates target");

            foreach (bool lastBarOnChart in new[] {false, true})
            foreach (int profitTicks in new[] {-5, -1, 0, 1, 2, 3, 5, 7, 12}) {
                var recovery = new SessionProfitRuleTests();
                recovery.m_ProtectiveStopPrice = 100 - side * 2.5;
                recovery.Bars.Close[0] = 100 + side * profitTicks * .25;
                recovery.Bars.Open[0] = recovery.Bars.Close[0] + side * .25;
                recovery.Bars.High[0] = 120; recovery.Bars.Low[0] = 80;
                var trail = side > 0 ? recovery.m_ColorTrailLongStop : recovery.m_ColorTrailShortStop;
                var close = side > 0 ? recovery.m_ColorCloseLongNextBar : recovery.m_ColorCloseShortNextBar;
                recovery.UpdateSessionProfitExit(side, .25);
                recovery.SubmitActiveExitOrders(side);
                Check(close.Sends == 0, "forming opposite bar cannot exit, regardless of old extremes");
                recovery.Bars.Status = EBarState.Close;
                recovery.Bars.CurrentBar = recovery.m_ProfitRuleEntryBar;
                recovery.UpdateSessionProfitExit(side, .25);
                Check(close.Sends == 0, "entry bar cannot trigger color exit");
                recovery.Bars.CurrentBar++;
                recovery.Environment.IsRealTimeCalc = false;
                recovery.UpdateSessionProfitExit(side, .25);
                Check(close.Sends == 0, "historical calculation cannot submit market exit");
                recovery.Environment.IsRealTimeCalc = true;
                recovery.Bars.LastBarOnChart = lastBarOnChart;
                // Even stale trailing state cannot stage a profit stop in recovery.
                recovery.m_OppositeColorProfitArmed = true;
                recovery.m_OppositeColorStopPrice = 100 + side * .25;
                recovery.recoveryProjection = recovery.m_OppositeColorStopPrice;
                recovery.UpdateSessionProfitExit(side, .25);
                recovery.SubmitActiveExitOrders(side);
                int expectedSends = profitTicks > SpreadAllowanceTicks ? 1 : 0;
                Check(close.Sends == expectedSends,
                      "first profitable opposite bar requests a market exit even when a new bar exists");
                Check(recovery.m_ColorCloseExitRequested == (expectedSends == 1),
                      "only an opposite close profitable after spread requests an exit");
                Check(trail.Sends == 0 && !recovery.m_OppositeColorProfitArmed &&
                      recovery.recoveryProjection == null, "session recovery has no intrabar profit trail");
                var protective = side > 0 ? recovery.m_BuyExitStop : recovery.m_SellExitStop;
                Check(protective.Sends == 2 && protective.Price == 100 - side * 2.5,
                      "original protective stop remains active while holding or waiting for exit fill");
                recovery.UpdateSessionProfitExit(side, .25);
                recovery.Bars.CurrentBar++;
                recovery.UpdateSessionProfitExit(side, .25);
                Check(close.Sends == expectedSends, "repeated updates cannot duplicate market exit");
                Check(recovery.m_CloseLongNextBar.Sends == 0 && recovery.m_CloseShortNextBar.Sends == 0,
                      "recovery never sends emergency flatten orders");
                var wrongSideClose = side > 0 ? recovery.m_ColorCloseShortNextBar : recovery.m_ColorCloseLongNextBar;
                Check(wrongSideClose.Sends == 0, "color close never sends the opposite position's exit");
            }
            foreach (bool doji in new[] {false, true}) {
                var hold = new SessionProfitRuleTests();
                hold.Bars.Status = EBarState.Close;
                hold.Bars.Close[0] = 100 + side;
                hold.Bars.Open[0] = hold.Bars.Close[0] - (doji ? 0 : side * .25);
                hold.UpdateSessionProfitExit(side, .25);
                Check(!hold.m_ColorCloseExitRequested, "profitable same-color and doji bars stay open");
            }
            var recovering = new SessionProfitRuleTests();
            recovering.Bars.Status = EBarState.Close;
            foreach (int profitTicks in new[] {-4, 0, 1, 2}) {
                recovering.Bars.Close[0] = 100 + side * profitTicks * .25;
                recovering.Bars.Open[0] = recovering.Bars.Close[0] + side * .25;
                recovering.UpdateSessionProfitExit(side, .25);
                Check(!recovering.m_ColorCloseExitRequested,
                      "unprofitable opposite closes leave the trade eligible for a later exit");
                recovering.Bars.CurrentBar++;
            }
            recovering.Bars.Close[0] = 100 + side * .75;
            recovering.Bars.Open[0] = recovering.Bars.Close[0] + side * .25;
            recovering.UpdateSessionProfitExit(side, .25);
            Check(recovering.m_ColorCloseExitRequested, "first profitable close exits after earlier losing closes");
            var profitable = new SessionProfitRuleTests();
            profitable.m_LetSessionProfitRun = false;
            profitable.Bars.Status = EBarState.Close;
            profitable.Bars.Close[0] = 100 + side;
            profitable.Bars.Open[0] = profitable.Bars.Close[0] + side * .25;
            profitable.UpdateSessionProfitExit(side, .25);
            Check(!profitable.m_ColorCloseExitRequested, "fixed-target trade ignores opposite close");
            Check(profitable.recoveryProjection == null, "fixed-target trade has no recovery projection");
        }
        var guides = new SessionProfitRuleTests();
        var stopGuide = guides.m_PinBarStopLine = new ITrendLineObject();
        var targetGuide = guides.m_PinBarTargetLine = new ITrendLineObject();
        var tailGuide = guides.m_PinBarTailLine = new ITrendLineObject();
        var entryGuide = guides.m_PinBarCompletionLine = new ITrendLineObject();
        var label = guides.m_PinBarLabel = new ITrendLineObject();
        guides.ClearPinBarProjectionLines();
        Check(stopGuide.Deleted && targetGuide.Deleted && tailGuide.Deleted &&
              entryGuide.Deleted && label.Deleted, "all pending pin guides deleted");
        Check(guides.m_PinBarStopLine == null && guides.m_PinBarTargetLine == null &&
              guides.m_PinBarCompletionLine == null, "guide references cleared");
        guides.ClearPinBarProjectionLines();
        Check(true, "repeated cleanup is safe");
        Console.WriteLine("PASS: " + checks + " session-profit assertions");
    }
}
