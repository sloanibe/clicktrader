using System;
using System.Drawing;

class SessionProfitRuleTests {
    const int SessionProfitTargetTicks = 4, OneBarProfitTargetTicks = 5;
    const int MinimumAutomaticLossTicks = 9;
    enum EBarState { Open, Close }
    enum ETLStyle { ToolDashed }
    class ITrendLineObject {
        public double Price;
        public bool Deleted;
        public void Delete() { Deleted = true; }
    }
    class BarData {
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
    bool m_SessionProfitRuleActive = true, m_RecoveryModeActive = true;
    bool m_RecoveryProjectionArmed;
    bool UseOppositeColorExitForProfits, m_ColorCloseExitRequested, m_OppositeColorProfitArmed;
    int m_ProfitRuleEntryBar = 10;
    double m_OppositeColorStopPrice, m_ProtectiveStopPrice, m_ProfitTargetPrice;
    Order m_BuyExitStop = new Order(), m_SellExitStop = new Order();
    Order m_BuyExitLimit = new Order(), m_SellExitLimit = new Order();
    Order m_ColorTrailLongStop = new Order(), m_ColorTrailShortStop = new Order();
    ITrendLineObject m_PinBarStopLine, m_PinBarTargetLine;
    ITrendLineObject m_PinBarTailLine, m_PinBarCompletionLine, m_PinBarLabel;
    double UpdateAndGetGlobalPnL() { return StrategyInfo.OpenEquity; }
    int GetProtectiveStopLossTicks(double tickSize) { return 9; }
    double? recoveryProjection;
    double rangeTicks = 4;
    double GetActiveRangeTicks(double tickSize) { return rangeTicks; }
    void ClearRecoveryColorStopProjection() { recoveryProjection = null; }
    void UpdateRecoveryColorStopProjection(double price, int position) { recoveryProjection = price; }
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
        foreach (bool globalMode in new[] {false, true}) {
            trade.UseOppositeColorExitForProfits = globalMode;
            Check(trade.GetProfitTargetTicksForNewTrade(0, .25) == 4, "zero P&L has 4T target");
            Check(trade.GetProfitTargetTicksForNewTrade(100, .25) == 4, "positive P&L has 4T target");
            Check(trade.GetProfitTargetTicksForNewTrade(-.01, .25) == 0, "negative P&L has no target");
        }
        trade.m_SessionProfitRuleActive = false;
        trade.UseOppositeColorExitForProfits = false;
        Check(trade.GetProfitTargetTicksForNewTrade(-100, .25) == 5, "legacy fixed mode retained");
        trade.UseOppositeColorExitForProfits = true;
        Check(trade.GetProfitTargetTicksForNewTrade(100, .25) == 0, "legacy run mode retained");

        foreach (int side in new[] {1, -1}) {
            ITrendLineObject stop = null, target = null;
            trade.StrategyInfo.OpenEquity = 0;
            trade.UpdateSessionExitProjectionLines(ref stop, ref target, 100, side, .25);
            Check(stop.Price == 100 - side * 2.25, "protective preview matches 9T distance");
            Check(target.Price == 100 + side, "4T target preview on correct side");
            trade.UpdateSessionExitProjectionLines(ref stop, ref target, 100.25, side, .25);
            Check(target.Price == 100.25 + side, "target follows entry");
            var oldTarget = target;
            trade.StrategyInfo.OpenEquity = -.01;
            trade.UpdateSessionExitProjectionLines(ref stop, ref target, 100, side, .25);
            Check(target == null && oldTarget.Deleted, "negative P&L removes fixed target preview");
            Check(stop != null && !stop.Deleted, "protective preview retained in recovery");
            trade.StrategyInfo.OpenEquity = 1;
            trade.UpdateSessionExitProjectionLines(ref stop, ref target, 100, side, .25);
            Check(target != null, "nonnegative preview recreates target");

            var recovery = new SessionProfitRuleTests();
            recovery.m_ProtectiveStopPrice = 100 - side * 2.25;
            var trail = side > 0 ? recovery.m_ColorTrailLongStop : recovery.m_ColorTrailShortStop;
            foreach (int profitTicks in new[] {-1, 0, 1, 4}) {
                recovery.Bars.High[0] = 120;
                recovery.Bars.Low[0] = 80;
                recovery.Bars.Close[0] = 100 + side * profitTicks * .25;
                recovery.UpdateSessionProfitExit(side, .25);
                recovery.SubmitActiveExitOrders(side);
                Check(!recovery.m_OppositeColorProfitArmed && recovery.recoveryProjection == null && trail.Sends == 0,
                      "live profit below five ticks cannot arm trail despite old extremes");
            }
            foreach (int profitTicks in new[] {5, 8, 12}) {
                recovery.Bars.Close[0] = 100 + side * profitTicks * .25;
                recovery.UpdateSessionProfitExit(side, .25);
                recovery.SubmitActiveExitOrders(side);
                Check(recovery.m_OppositeColorProfitArmed && trail.Price == 100 + side * (profitTicks - 5) * .25,
                      "native stop follows favorable live price at range plus one tick distance");
                Check(recovery.recoveryProjection == trail.Price, "guide matches actual stop order");
                recovery.Bars.CurrentBar++;
            }
            int sends = trail.Sends;
            recovery.Bars.Close[0] = 100 + side * 10 * .25;
            recovery.Bars.Status = EBarState.Close;
            recovery.Bars.Open[0] = 100 + side * 11 * .25;
            recovery.UpdateSessionProfitExit(side, .25);
            recovery.SubmitActiveExitOrders(side);
            Check(trail.Price == 100 + side * 7 * .25 && trail.Sends == sends + 1,
                  "new bar and retracement cannot loosen range plus one tick stop");
            Check(recovery.m_CloseLongNextBar.Sends + recovery.m_CloseShortNextBar.Sends == 0 &&
                  !recovery.m_ColorCloseExitRequested, "opposite color close never sends recovery market exit");
            foreach (int resetTicks in new[] {0, -1}) {
                recovery.Bars.Close[0] = 100 + side * resetTicks * .25;
                recovery.UpdateSessionProfitExit(side, .25);
                sends = trail.Sends;
                recovery.SubmitActiveExitOrders(side);
                Check(!recovery.m_RecoveryProjectionArmed && !recovery.m_OppositeColorProfitArmed &&
                      recovery.recoveryProjection == null && recovery.m_OppositeColorStopPrice == 0 && trail.Sends == sends,
                      "break-even or loss resets guide and stops submitting recovery stop");
                recovery.Bars.Close[0] = 100 + side * 4 * .25;
                recovery.UpdateSessionProfitExit(side, .25);
                Check(!recovery.m_OppositeColorProfitArmed, "four ticks cannot rearm stop after reset");
                recovery.Bars.Close[0] = 100 + side * 5 * .25;
                recovery.UpdateSessionProfitExit(side, .25);
                recovery.SubmitActiveExitOrders(side);
                Check(trail.Price == 100 && recovery.m_OppositeColorProfitArmed,
                      "fresh five tick profit rearms range plus one tick trail");
            }
            Check(recovery.m_ProtectiveStopPrice == 100 - side * 2.25,
                  "original protective stop remains unchanged");
            // Different chart ranges must produce different native distances.
            foreach (int chartRange in new[] {4, 5, 8, 12}) {
                var sized = new SessionProfitRuleTests();
                sized.rangeTicks = chartRange;
                sized.Bars.Close[0] = 100 + side * 20 * .25;
                sized.UpdateSessionProfitExit(side, .25);
                sized.SubmitActiveExitOrders(side);
                var sizedStop = side > 0 ? sized.m_ColorTrailLongStop : sized.m_ColorTrailShortStop;
                Check(sizedStop.Price == 100 + side * (20 - chartRange - 1) * .25,
                      "trailing distance uses chart range plus one tick");
            }
            var unknown = new SessionProfitRuleTests();
            unknown.rangeTicks = 0;
            unknown.Bars.Close[0] = 100 + side * 2;
            unknown.UpdateSessionProfitExit(side, .25);
            unknown.SubmitActiveExitOrders(side);
            Check(!unknown.m_OppositeColorProfitArmed && unknown.recoveryProjection == null,
                  "unknown range cannot submit trailing stop");
            recovery.UpdateSessionProfitExit(0, .25);
            Check(!recovery.m_OppositeColorProfitArmed && !recovery.m_RecoveryProjectionArmed &&
                  recovery.recoveryProjection == null, "flat clears trail and guide");
            var profitable = new SessionProfitRuleTests();
            profitable.m_RecoveryModeActive = false;
            profitable.Bars.Status = EBarState.Close;
            profitable.Bars.Close[0] = 100 - side * .25;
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
