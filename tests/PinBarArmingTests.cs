using System;

// Production arming methods are injected by check_four_tick_pinbar.py.
// Drawing and broker operations only record calls in this harness.
class PinBarArmingTests {
    enum EEntrySetup { None, PinBar, ShiftProjection }
    class BarData { public int CurrentBar = 10; }
    class PositionData { public int MarketPosition; }
    BarData Bars = new BarData();
    PositionData StrategyInfo = new PositionData();
    double[] m_SlowEMA = {100, 99}, m_FastEMA = {101}, m_ProfileEMA = {99};
    string feedback;
    void SetClickFeedback(string message) { feedback = message; }
    bool IsAskChart = true;
    bool EnablePinBarTrading, Enable24EMABounceTrading, Enable8EMABounceTrading;
    bool m_FourTickPinBarMode, m_AutoEntryArmed, m_HudDisplayEnabled;
    bool m_KillModeActive = true, m_FlattenRequested = true;
    bool m_PinProjectionTailReached, m_PinProjectionBroken, m_PinProjectionQualified;
    bool m_PinProjectionOpenAligned, m_BuyOrderActive, m_SellOrderActive;
    bool m_ShiftProjectionActive;
    int m_ArmedDirection, m_PinProjectionBar, m_PinProjectionDirection;
    int m_PinProjectionTailTicks, m_EmaBounceOrderBar, m_PinBarOrderBar, m_ShiftProjectionBar;
    double m_StopPrice, m_LastSentPrice;
    EEntrySetup m_ActiveEntrySetup;
    int emergencyClears, cancellations, refreshes;
    int manualStarts;
    void StartShiftProjectionEntry(double tickSize) { manualStarts++; }
    void ClearEmergencyIndicator() { emergencyClears++; }
    void CancelWorkingEntryOrders() { cancellations++; }
    void ClearPendingEntry() { m_ActiveEntrySetup = EEntrySetup.None; }
    void ClearPinBarProjectionLines() { }
    void ResetEmaBounceProjection() { }
    void ResetEma8BounceProjection() { }
    void ClearEma8BounceProjectionLines() { }
    void ClearProjectedEntryLine() { }
    void ResetAutomaticEntryCandidates() { }
    void UpdatePinBarProjection(double tickSize, int position) { }
    void UpdateEmaBounceProjection(double tickSize, int position) { }
    void UpdateEma8BounceProjection(double tickSize, int position) { }
    void ReconcileAutomaticEntryCandidates(double tickSize, int position) { }
    void RefreshSetupCandidates(double tickSize) { refreshes++; }
    int GetInitialPinBarTailTicks() { return 3; }
    bool IsPinBarOpenOnCorrectEmaSide(int direction, double tickSize) { return true; }
    class RecordedOrder {
        public int Sends;
        public void Send() { Sends++; }
    }
    RecordedOrder m_CloseLongNextBar = new RecordedOrder();
    RecordedOrder m_CloseShortNextBar = new RecordedOrder();
    bool brokerAvailable;
    int brokerPosition, trackerCancellations, emergencyDisplays;
    int m_EmaBounceProjectionBar, m_EmaBounceProjectionDirection;
    double m_ProtectiveStopPrice, m_ProfitTargetPrice, m_RecoverySessionPnlAtEntry;
    bool m_LetSessionProfitRun, m_SessionProfitRuleActive, m_ColorCloseExitRequested, m_DraggingTarget;
    int GetBrokerPositionForStrategy(out bool available) {
        available = brokerAvailable;
        return brokerPosition;
    }
    string RequestTrackerOrderCancellations() {
        Check(!m_AutoEntryArmed && !m_ShiftProjectionActive &&
              !m_BuyOrderActive && !m_SellOrderActive &&
              m_ActiveEntrySetup == EEntrySetup.None,
              "local entries disarm before tracker cancellations");
        trackerCancellations++;
        return "CANCEL REQUESTED";
    }
    void ShowEmergencyIndicator(string status) { emergencyDisplays++; }
    void ClearTradingDrawings() { }

    // PRODUCTION_METHODS

    static int checks;
    static void Check(bool condition, string name) {
        checks++;
        if (!condition) throw new Exception(name);
    }
    static void Main() {
        foreach (bool ask in new[] {true, false}) {
            int allowed = ask ? 1 : -1;
            var idleManual = new PinBarArmingTests { IsAskChart = ask };
            idleManual.ToggleShiftProjectionEntry(.25);
            Check(idleManual.manualStarts == 1 && idleManual.trackerCancellations == 0,
                  "idle Shift-click starts a manual entry");
            foreach (bool projectionActive in new[] {true, false}) {
                var staged = new PinBarArmingTests { IsAskChart = ask,
                    m_ShiftProjectionActive = projectionActive,
                    m_ActiveEntrySetup = EEntrySetup.ShiftProjection,
                    m_BuyOrderActive = ask, m_SellOrderActive = !ask,
                    m_AutoEntryArmed = true, m_FourTickPinBarMode = true };
                staged.ToggleShiftProjectionEntry(.25);
                Check(staged.trackerCancellations == 1 && staged.manualStarts == 0 &&
                      staged.m_KillModeActive && !staged.m_FlattenRequested &&
                      !staged.m_ShiftProjectionActive && !staged.m_AutoEntryArmed &&
                      !staged.m_FourTickPinBarMode && staged.emergencyDisplays == 1 &&
                      staged.m_CloseLongNextBar.Sends + staged.m_CloseShortNextBar.Sends == 0,
                      "second Shift-click cancels staged order and stays in kill mode without an unnecessary close");
            }
            foreach (bool brokerOnlyFill in new[] {false, true}) {
                var filledManual = new PinBarArmingTests { IsAskChart = ask,
                    brokerAvailable = brokerOnlyFill, brokerPosition = brokerOnlyFill ? allowed : 0 };
                filledManual.StrategyInfo.MarketPosition = brokerOnlyFill ? 0 : allowed;
                filledManual.ToggleShiftProjectionEntry(.25);
                Check(filledManual.trackerCancellations == 1 && filledManual.manualStarts == 0 &&
                      filledManual.m_KillModeActive && filledManual.m_FlattenRequested &&
                      filledManual.m_CloseLongNextBar.Sends == (ask ? 1 : 0) &&
                      filledManual.m_CloseShortNextBar.Sends == (ask ? 0 : 1),
                      "Shift-click after fill cancels exits and flattens signal or broker position");
                filledManual.ToggleShiftProjectionEntry(.25);
                Check(filledManual.manualStarts == 0 && filledManual.trackerCancellations == 2,
                      "repeated Shift-click while still open cannot stage another entry");
            }
            var rejected = new PinBarArmingTests { IsAskChart = ask };
            rejected.ArmAutomatedEntryMode(.25, -allowed);
            Check(!rejected.m_AutoEntryArmed && rejected.m_ArmedDirection == 0,
                  "opposite direction cannot arm");
            Check(rejected.m_KillModeActive && rejected.m_FlattenRequested &&
                  rejected.emergencyClears == 0, "rejection preserves inactive state");

            var accepted = new PinBarArmingTests { IsAskChart = ask };
            accepted.ArmAutomatedEntryMode(.25, allowed);
            Check(accepted.m_AutoEntryArmed && accepted.m_ArmedDirection == allowed &&
                  !accepted.m_KillModeActive, "permitted direction arms");
            accepted.ArmAutomatedEntryMode(.25, -allowed);
            Check(accepted.m_AutoEntryArmed && accepted.m_ArmedDirection == allowed &&
                  accepted.emergencyClears == 1, "rejection preserves existing permitted watch");

            foreach (int trend in new[] {1, -1}) {
                var automatic = new PinBarArmingTests { IsAskChart = ask };
                automatic.m_SlowEMA[0] = 99 + trend;
                automatic.ArmAutomatedEntryMode(.25);
                Check(automatic.m_AutoEntryArmed == (trend == allowed),
                      "EMA-derived direction respects chart role");
            }

            var watch = new PinBarArmingTests { IsAskChart = ask };
            watch.EnablePinBarTrading = watch.Enable8EMABounceTrading = true;
            watch.m_ShiftProjectionActive = true;
            watch.m_ActiveEntrySetup = EEntrySetup.PinBar;
            watch.Toggle24EmaBounceWatch(.25);
            Check(watch.m_AutoEntryArmed && !watch.m_FourTickPinBarMode &&
                  watch.Enable24EMABounceTrading && !watch.EnablePinBarTrading &&
                  !watch.Enable8EMABounceTrading && watch.m_ArmedDirection == allowed &&
                  watch.refreshes == 1, "Ctrl-click selects and arms only 24 EMA for chart side");
            Check(!watch.m_ShiftProjectionActive && !watch.m_FlattenRequested &&
                  !watch.m_KillModeActive && watch.m_HudDisplayEnabled &&
                  watch.cancellations == 1 && watch.m_ActiveEntrySetup == EEntrySetup.None,
                  "arming cancels prior entry and replaces manual mode without flattening");
            // Disarming remains available after the EMA stack flips.
            watch.m_FastEMA[0] = 100 - allowed;
            watch.Toggle24EmaBounceWatch(.25);
            Check(!watch.m_AutoEntryArmed && watch.m_ArmedDirection == 0 &&
                  watch.m_KillModeActive && watch.cancellations == 2,
                  "second Ctrl-click disarms and cancels pending entry");
            watch.Toggle24EmaBounceWatch(.25);
            Check(watch.m_AutoEntryArmed && watch.Enable24EMABounceTrading &&
                  !watch.m_KillModeActive && watch.refreshes == 2,
                  "third Ctrl-click re-arms without needing F2");

            var legacy = new PinBarArmingTests { IsAskChart = ask,
                m_AutoEntryArmed = true, m_FourTickPinBarMode = true };
            legacy.Toggle24EmaBounceWatch(.25);
            Check(legacy.m_AutoEntryArmed && !legacy.m_FourTickPinBarMode &&
                  legacy.Enable24EMABounceTrading && legacy.m_ArmedDirection == allowed,
                  "Ctrl-click switches an existing PB4 watch to 24 EMA");

            foreach (bool armed in new[] {false, true}) {
                var open = new PinBarArmingTests { IsAskChart = ask,
                    m_AutoEntryArmed = armed, Enable24EMABounceTrading = armed,
                    EnablePinBarTrading = !armed, Enable8EMABounceTrading = !armed };
                open.StrategyInfo.MarketPosition = allowed;
                open.m_ShiftProjectionActive = true;
                open.m_BuyOrderActive = true;
                open.m_SellOrderActive = true;
                open.m_ActiveEntrySetup = EEntrySetup.PinBar;
                open.Toggle24EmaBounceWatch(.25);
                Check(!open.m_AutoEntryArmed && !open.m_FourTickPinBarMode &&
                      !open.m_ShiftProjectionActive && !open.m_BuyOrderActive &&
                      !open.m_SellOrderActive && open.m_ActiveEntrySetup == EEntrySetup.None &&
                      open.m_KillModeActive && open.m_FlattenRequested && open.refreshes == 0,
                      "Ctrl-click disarms automation and clears all pending entry state");
                Check(open.trackerCancellations == 1 && open.emergencyDisplays == 1 &&
                      open.m_CloseLongNextBar.Sends == (ask ? 1 : 0) &&
                      open.m_CloseShortNextBar.Sends == (ask ? 0 : 1),
                      "Ctrl-click immediately cancels tracked orders and closes correct position side");
            }
            var brokerOnly = new PinBarArmingTests { IsAskChart = ask,
                brokerAvailable = true, brokerPosition = allowed };
            brokerOnly.Toggle24EmaBounceWatch(.25);
            Check(!brokerOnly.m_AutoEntryArmed && brokerOnly.m_FlattenRequested &&
                  brokerOnly.trackerCancellations == 1 &&
                  brokerOnly.m_CloseLongNextBar.Sends == (ask ? 1 : 0) &&
                  brokerOnly.m_CloseShortNextBar.Sends == (ask ? 0 : 1),
                  "broker fill is flattened even before the signal reports it");
            brokerOnly.Toggle24EmaBounceWatch(.25);
            Check(!brokerOnly.m_AutoEntryArmed && brokerOnly.trackerCancellations == 2 &&
                  brokerOnly.refreshes == 0, "repeat click while broker remains open cannot rearm");

            var disagrees = new PinBarArmingTests { IsAskChart = ask,
                brokerAvailable = true, brokerPosition = -allowed };
            disagrees.StrategyInfo.MarketPosition = allowed;
            disagrees.Toggle24EmaBounceWatch(.25);
            Check(disagrees.m_CloseLongNextBar.Sends == (ask ? 0 : 1) &&
                  disagrees.m_CloseShortNextBar.Sends == (ask ? 1 : 0),
                  "flatten uses broker side when signal and broker disagree");

            // Watching can start before alignment or warmup; qualification
            // belongs to the same setup engine used by the indicator.
            foreach (double fast in new[] {99.0, 100.0, 101.0}) {
                var attempt = new PinBarArmingTests { IsAskChart = ask };
                attempt.m_FastEMA[0] = fast;
                attempt.Toggle24EmaBounceWatch(.25);
                Check(attempt.m_AutoEntryArmed && attempt.Enable24EMABounceTrading &&
                      !attempt.m_FourTickPinBarMode && attempt.feedback == null,
                      "24 EMA watch does not use PB4 arming filters");
            }
            var startup = new PinBarArmingTests { IsAskChart = ask };
            startup.Bars.CurrentBar = 1;
            startup.m_FastEMA = startup.m_SlowEMA = startup.m_ProfileEMA = null;
            startup.Toggle24EmaBounceWatch(.25);
            Check(startup.m_AutoEntryArmed && startup.Enable24EMABounceTrading &&
                  startup.refreshes == 1, "watch can arm while waiting for EMA warmup");
        }
        Console.WriteLine("PASS: " + checks + " entry arming assertions");
    }
}
