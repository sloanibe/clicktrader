using System;
using System.Drawing;
using System.Windows.Forms;
using System.Runtime.InteropServices;
using PowerLanguage;
using PowerLanguage.Function;
using System.Collections.Generic;

namespace PowerLanguage.Strategy
{
    [IOGMode(IOGMode.Enabled)]
    [MouseEvents(true)]
    [SameAsSymbol(true)]
    [RecoverDrawings(false)]
    // Safety interlock: MultiCharts must have Auto Trading explicitly enabled
    // before this signal is permitted to transmit an order.
    public class RangeBarTradingV3 : SignalObject
    {
        private enum EEntrySetup { None, PinBar, Ema24Bounce, Ema8Bounce, ShiftProjection }

        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int virtualKey);

        // BEGIN HISTORY PNL STATE
        private static readonly RangeBarPnlBook s_DayPnl = new RangeBarPnlBook();
        private bool m_DayPnlReady;
        private double m_DayRealizedPnl, m_DayOpenPnl;
        // END HISTORY PNL STATE
        private static RangeBarTradingV3 s_LastActiveChart;

        // The only user-facing strategy settings.
        // Zero measures completed chart bars; positive values override the range.
        [Input] public int RangeSizeTicks { get; set; }
        // For legacy EMA entries, positive values can tighten the initial
        // two-ranges-plus-spread stop.
        [Input] public int ProtectiveStopLossTicks { get; set; }
        [Input] public int ProfitTargetTicks { get; set; }
        // Legacy EMA entries can tighten to a two-tick loss after one range
        // of spread-adjusted open profit.
        [Input] public bool AutoProtectiveStopOn1BarProfit { get; set; }
        [Input] public bool EnablePinBarTrading { get; set; }
        [Input] public bool Enable24EMABounceTrading { get; set; }
        [Input] public bool Enable8EMABounceTrading { get; set; }
        // Set true on the ask chart and false on the bid chart. Entry routing
        // is restricted to the corresponding buy-only or sell-only direction.
        [Input] public bool IsAskChart { get; set; }
        // Legacy EMA setups use this profit-mode switch. Shift and pin trades
        // instead use the session P&L category latched at their entry fill.
        [Input] public bool UseOppositeColorExitForProfits { get; set; }
        // Shared by manual and pin-bar entries. False enters at completion;
        // true requires one tick beyond the boundary in the trade direction.
        [Input] public bool ShiftProjectionRequireOneTickConfirmation { get; set; }

        // BEGIN HISTORY OBSERVER STATE
        // History is an observer. Keep the committed Input list and order-management state intact.
        private static readonly bool WriteTradeHistory = true;
        private const string TradeHistoryDirectory = @"C:\rangebar_entries";
        private const string TradeHistoryStream = "default";
        private readonly RangeBarJournalWriter m_HistoryWriter = new RangeBarJournalWriter();
        private RangeBarJournalRecord m_HistoryIntent;
        private readonly List<RangeBarJournalRecord> m_HistoryBars = new List<RangeBarJournalRecord>();
        private DateTime m_HistoryErrorTime;
        private bool m_HistoryCleanupScheduled;

        // END HISTORY OBSERVER STATE

        // Fixed internal behavior; these are intentionally not exposed in the
        // Strategy Properties dialog.
        private const int OrderQuantity = 1;
        private const int MinimumAutomaticLossTicks = 9;
        private const int SpreadAllowanceTicks = 2;
        private const int RecoverySessionProfitGoalTicks = 5;
        private const int OppositeColorExitMinimumProfitTicks = 5;
        private const int OneBarProfitTargetTicks = 5;
        private const int HudRefreshMilliseconds = 100;
        private const bool ShowHUD = true;
        // PB shapes scale from the original five-tick definitions.  For
        // example, PB2/PB1/PB0 are 3/2, 4/1, 5/0 on MES 5-tick bars. On an
        // 8-tick bar PB1 accepts both 6/2 and the equally compact 7/1 form.
        private const int BasePinBarRangeTicks = 5;
        private const int PinBarMinEmaSeparationTicks = 3;
        private const double PinBarMinFastEmaSlopeDegrees = 20.0;
        private const double StrongContinuationFastSlopeDegrees = 40.0;
        private const double StrongContinuationSlowSlopeDegrees = 15.0;
        private const double StrongContinuationSeparationTicks = 3.0;
        private const int MasterTrendPeriod = 60;
        private const int MinExpansionTicks = 25;
        private const int MinBreadth_15_60 = 5;
        private const int MinBreadth_5_15 = 4;
        // Mirrors RangeEMA8Bounce's provisional visual detector.
        // A four-tick 8/24 spread is enough for a clean 8E pullback; the
        // prior 4.5-tick gate excluded otherwise well-fanned MES examples.
        private const double Ema8MinSeparationTicks = 4.0;
        private const double Ema8MinFastSlopeDegrees = 39.0;
        // The 24 EMA is inherently slower than the 8.  A 39-degree best
        // directional slope still confirms the strong, fanned continuation
        // required for an 8E bounce.
        private const double Ema8MinSlowSlopeDegrees = 39.0;
        private const double Ema8StrongOneBarFastSlopeDegrees = 50.0;
        private const double Ema8StrongOneBarSlowSlopeDegrees = 40.0;
        private const double Ema8StrongOneBarTrendSlopeDegrees = 30.0;
        private const double Ema8StrongOneBarRecoveryFraction = 0.75;
        private const double Ema8MinPenetrationTicks = 1.0;
        // A two-bar pullback may probe four and a half ticks through the 8
        // EMA before rejecting; tighter caps excluded otherwise clean MYM
        // eight-tick-bar examples.
        private const double Ema8MaxPenetrationTicks = 4.5;
        private const double Ema8MinLocalDisplacementTicks = 1.0;
        // Match RangeEMA8Bounce's half-tick penetration comparison.
        private const double Ema8PenetrationRoundingAllowanceTicks = 0.25;
        // Keep the live 24-EMA setup recognition aligned with
        // RangeEMA24Bounce: a completed/rejecting bar may stop within
        // one tick of the EMA rather than touching it exactly.
        private const double Ema24TouchToleranceTicks = 1.0;
        // A trade is allowed only inside a persistent, fully aligned 8/24/50
        // EMA profile. These values are the initial settings derived from the
        // transition diagnostic and can be refined from future samples.
        private const int ProfileEmaLength = 50;
        private const int ProfileSlopeBars = 3;
        private const int ProfilePersistenceBars = 4;
        private const int PinBarSlowEmaPersistenceBars = 4;
        private const double ProfileMinFastSlowSeparationTicks = 3.0;
        private const double ProfileMinSlowTrendSeparationTicks = 2.0;
        private const double ProfileMinFastTrendSeparationTicks = 5.0;
        private const double ProfileMinFastSlopeDegrees = 20.0;
        private const double ProfileMinSlowSlopeDegrees = 20.0;
        private const double ProfileMinTrendSlopeDegrees = 10.0;
        private const double ProfileMaximumCompressionTicks = 1.0;

        private IOrderPriced m_BuyStop;
        private IOrderPriced m_SellStop;
        private IOrderPriced m_PinBuyStop, m_PinSellStop;
        private IOrderPriced m_ManualBuyStop, m_ManualSellStop;
        private IOrderPriced m_BuyExitStop;
        private IOrderPriced m_SellExitStop;
        private IOrderPriced m_ColorTrailLongStop;
        private IOrderPriced m_ColorTrailShortStop;
        private IOrderPriced m_BuyExitLimit;
        private IOrderPriced m_SellExitLimit;
        private IOrderMarket m_CloseLongNextBar;
        private IOrderMarket m_CloseShortNextBar;
        private IOrderMarket m_ColorCloseLongNextBar;
        private IOrderMarket m_ColorCloseShortNextBar;

        private XAverage m_FastEMA;
        private XAverage m_SlowEMA;
        private XAverage m_ProfileEMA;
        private XAverage m_MasterEMA;

        private double m_StopPrice = 0;
        private double m_ProtectiveStopPrice = 0;
        private double m_DrawdownEntryPrice;
        private double m_BestExitQuote;
        private int m_DrawdownRangeTicks;
        private double m_ProfitTargetPrice = 0;
        private double m_LastSentPrice = 0;
        private bool m_LetSessionProfitRun = false;
        // Shift and pin entries latch their P&L category at the fill.
        private bool m_SessionProfitRuleActive = false;
        private int m_ProfitRuleEntryBar = -1;
        private bool m_ColorCloseExitRequested = false;
        private bool m_OppositeColorProfitArmed = false;
        private double m_RecoverySessionPnlAtEntry = 0;
        private double m_OppositeColorStopPrice = 0;
        private bool m_HasFlatSessionPnlSnapshot = false;
        private double m_FlatSessionPnlSnapshot = 0;
        
        private int m_LastMarketPosition = 0;

        private bool m_BuyOrderActive = false;
        private bool m_SellOrderActive = false;
        private bool m_AutoEntryArmed = false;
        // Retained for the legacy four-tick PB projection engine.
        private bool m_FourTickPinBarMode = false;
        private int m_ArmedDirection = 0;
        private int m_PinProjectionBar = -1;
        private int m_PinProjectionDirection = 0;
        private bool m_PinProjectionTailReached = false;
        private bool m_PinProjectionBroken = false;
        // Once a forming PB reaches its live trigger, retain its established
        // context for the rest of that range bar.  The projected price still
        // moves with new extremes; only soft EMA/filter flicker is ignored.
        private bool m_PinProjectionQualified = false;
        private int m_PinProjectionTailTicks = 3;
        private bool m_PinProjectionOpenAligned = false;
        private int m_PinBarOrderBar = -1;
        private int m_EmaBounceProjectionBar = -1;
        private int m_EmaBounceProjectionDirection = 0;
        private int m_EmaBounceOrderBar = -1;
        private readonly double[] m_Ema24RuleFast = new double[10];
        private readonly double[] m_Ema24RuleSlow = new double[10];
        private int m_Ema8BounceProjectionBar = -1;
        private int m_Ema8BounceProjectionDirection = 0;
        private bool m_Ema8BounceProjectionBroken = false;
        private int m_Ema8BounceOrderBar = -1;
        private bool m_PinEntryCandidateValid = false;
        private int m_PinEntryCandidateDirection = 0;
        private double m_PinEntryCandidatePrice = 0;
        private int m_PinEntryCandidateBodyTicks = 0;
        private bool m_EmaEntryCandidateValid = false;
        private int m_EmaEntryCandidateDirection = 0;
        private double m_EmaEntryCandidatePrice = 0;
        private bool m_Ema8EntryCandidateValid = false;
        private int m_Ema8EntryCandidateDirection = 0;
        private double m_Ema8EntryCandidatePrice = 0;
        private bool m_ShiftProjectionActive = false;
        private int m_ShiftProjectionBar = -1;
        private EEntrySetup m_ActiveEntrySetup = EEntrySetup.None;
        private bool m_FlattenRequested = false;
        // Persistent kill mode entered by disarming or by emergency flatten in a
        // position. It suppresses every entry/exit order and flattens any open
        // or late-arriving fill until the user explicitly arms again.
        // Start locked.  A newly loaded/recalculated signal must never arm or
        // transmit an entry without a deliberate manual action by the trader.
        private bool m_KillModeActive = true;
        private bool m_StartupOrderCancellationRequested = false;
        private bool m_DraggingTarget = false;
        private bool m_HudDisplayEnabled = true;
        private string m_ClickFeedback = null;
        private DateTime m_ClickFeedbackExpiresAt = DateTime.MinValue;
        private DateTime m_LastHudRefreshAt = DateTime.MinValue;
        private int m_HudAnchorBar = -1;
        private int m_HudLayoutBar = -1;
        private DateTime m_HudAnchorTime = DateTime.MinValue;
        private double m_HudAnchorHigh = 0;
        private double m_HudAnchorLow = 0;
        private string m_LastHudText = null;
        private Color m_LastHudColor = Color.Empty;
        private string m_LastControlsActionText = null;
        private double m_AutoRangeTicks = 0;
        private DateTime m_EmergencyMessageExpiresAt = DateTime.MinValue;
        private readonly List<int> m_EmergencyCancelOrderIds = new List<int>();
        private bool m_EmergencyCancellationPending = false;
        private string m_StrategyBrokerProfile = string.Empty;
        private string m_StrategyBrokerAccount = string.Empty;
        private string m_StrategyBrokerSymbol = string.Empty;
        
        private ITrendLineObject m_TargetLine;
        private ITrendLineObject m_StopLine;
        private bool m_BreakEvenRangeReached;
        private ITrendLineObject m_BreakEvenPreviewLine;
        private ITextObject m_BreakEvenPreviewLabel;
        private ITrendLineObject m_RecoveryColorStopLine;
        private ITextObject m_RecoveryColorStopLabel;
        private ITrendLineObject m_ProjectedEntryLine;
        private ITextObject m_ProjectedEntryLabel;
        private ITrendLineObject m_ShiftTailLine;
        private ITrendLineObject m_ShiftCompletionLine;
        private ITrendLineObject m_ShiftTargetLine;
        private ITrendLineObject m_ShiftStopLine;
        private ITrendLineObject m_PinBarTailLine;
        private ITrendLineObject m_PinBarCompletionLine;
        private ITrendLineObject m_PinBarStopLine;
        private ITrendLineObject m_PinBarTargetLine;
        private ITextObject m_PinBarLabel;
        private ITrendLineObject m_EmaBounceTailLine;
        private ITrendLineObject m_EmaBounceCompletionLine;
        private ITrendLineObject m_EmaBounceStopLine;
        private ITrendLineObject m_EmaBounceTargetLine;
        private ITextObject m_EmaBounceLabel;
        private ITrendLineObject m_Ema8BounceTailLine;
        private ITrendLineObject m_Ema8BounceCompletionLine;
        private ITextObject m_Ema8BounceLabel;
        private ITextObject m_HUDLabel;
        private ITextObject m_ControlsHintLabel;
        private ITextObject m_ControlsActionHintLabel;
        private ITextObject m_EmergencyLabel;

        public RangeBarTradingV3(object ctx) : base(ctx)
        {
            RangeSizeTicks = 0;
            ProtectiveStopLossTicks = 0;
            ProfitTargetTicks = 0;
            AutoProtectiveStopOn1BarProfit = true;
            // Start with every automated setup disabled.  A newly applied
            // signal should remain visually quiet and unable to project an
            // entry until the trader explicitly enables a setup with F1-F3.
            EnablePinBarTrading = false;
            Enable24EMABounceTrading = false;
            Enable8EMABounceTrading = false;
            IsAskChart = true;
            UseOppositeColorExitForProfits = true;
            ShiftProjectionRequireOneTickConfirmation = false;
        }

        protected override void Create()
        {
            m_FastEMA = new XAverage(this); m_SlowEMA = new XAverage(this);
            m_ProfileEMA = new XAverage(this); m_MasterEMA = new XAverage(this);
            m_BuyStop = OrderCreator.Stop(new SOrderParameters(Contracts.Default, "RangeBuy", EOrderAction.Buy));
            m_SellStop = OrderCreator.Stop(new SOrderParameters(Contracts.Default, "RangeSell", EOrderAction.SellShort));
            CreateNamedEntryOrders();
            // Match the proven RenkoTailTrading exit-order construction. These
            // actions are only emitted while the matching position is active.
            m_BuyExitStop = OrderCreator.Stop(new SOrderParameters(Contracts.Default, "ProtectLong", EOrderAction.Sell));
            m_SellExitStop = OrderCreator.Stop(new SOrderParameters(Contracts.Default, "ProtectShort", EOrderAction.BuyToCover));
            m_ColorTrailLongStop = OrderCreator.Stop(new SOrderParameters(Contracts.Default, "ColorTrailLong", EOrderAction.Sell));
            m_ColorTrailShortStop = OrderCreator.Stop(new SOrderParameters(Contracts.Default, "ColorTrailShort", EOrderAction.BuyToCover));
            m_BuyExitLimit = OrderCreator.Limit(new SOrderParameters(Contracts.Default, "ProfitLong", EOrderAction.Sell));
            m_SellExitLimit = OrderCreator.Limit(new SOrderParameters(Contracts.Default, "ProfitShort", EOrderAction.BuyToCover));
            m_CloseLongNextBar = OrderCreator.MarketNextBar(new SOrderParameters(Contracts.Default, "EmergLong", EOrderAction.Sell));
            m_CloseShortNextBar = OrderCreator.MarketNextBar(new SOrderParameters(Contracts.Default, "EmergShort", EOrderAction.BuyToCover));
            m_ColorCloseLongNextBar = OrderCreator.MarketNextBar(new SOrderParameters(Contracts.Default, "ColorCloseLong", EOrderAction.Sell));
            m_ColorCloseShortNextBar = OrderCreator.MarketNextBar(new SOrderParameters(Contracts.Default, "ColorCloseShort", EOrderAction.BuyToCover));
        }

        protected override void StartCalc()
        {
            m_FastEMA.Length = 8; m_FastEMA.Price = Bars.Close;
            m_SlowEMA.Length = 24; m_SlowEMA.Price = Bars.Close;
            m_ProfileEMA.Length = ProfileEmaLength; m_ProfileEMA.Price = Bars.Close;
            m_MasterEMA.Length = MasterTrendPeriod; m_MasterEMA.Price = Bars.Close;
            // Do not reset live execution state here. MultiCharts may call
            // StartCalc again during a broker/order-triggered recalculation. The
            // RenkoTail strategy preserves its state across those recalculations;
            // clearing these flags here would make an armed order disappear on
            // the next tick. Field initializers provide clean state for a newly
            // created strategy instance, and Destroy handles drawing cleanup.
        }

        private void ClearTradingDrawings() {
            if (m_HUDLabel != null) { m_HUDLabel.Delete(); m_HUDLabel = null; }
            if (m_ControlsHintLabel != null) { m_ControlsHintLabel.Delete(); m_ControlsHintLabel = null; }
            if (m_ControlsActionHintLabel != null) { m_ControlsActionHintLabel.Delete(); m_ControlsActionHintLabel = null; }
            if (m_TargetLine != null) { m_TargetLine.Delete(); m_TargetLine = null; }
            if (m_StopLine != null) { m_StopLine.Delete(); m_StopLine = null; }
            m_BreakEvenRangeReached = false;
            UpdateBreakEvenPreview(0, 0);
            ClearRecoveryColorStopProjection();
            if (m_EmergencyLabel != null) { m_EmergencyLabel.Delete(); m_EmergencyLabel = null; }
            ClearProjectedEntryLine();
            ClearPinBarProjectionLines();
            ClearEmaBounceProjectionLines();
            ClearEma8BounceProjectionLines();
        }

        protected override void CalcBar()
        {
            double tickSize = (double)Bars.Info.MinMove / Bars.Info.PriceScale;
            if (tickSize <= 0) tickSize = 0.25;

            // Measure completed bars only: a forming bar can be smaller than
            // the chart's configured range. Ignore empty/invalid measurements.
            if (Bars.Status == EBarState.Close) {
                double measuredTicks = Math.Round(
                    Math.Abs(Bars.High[0] - Bars.Low[0]) / tickSize);
                if (measuredTicks > 0 && !double.IsInfinity(measuredTicks))
                    m_AutoRangeTicks = measuredTicks;
            }
            // Do not create drawings or query the broker during historical
            // calculation.  MultiCharts can remain stuck in "Calculating" if
            // the order tracker is touched in that pass.
            if (!Environment.IsRealTimeCalc) return;

            RefreshEmergencyCancellationStatus();
            if (m_EmergencyLabel != null && DateTime.Now >= m_EmergencyMessageExpiresAt)
                ClearEmergencyIndicator();

            int currentPosition = StrategyInfo.MarketPosition;
            if (currentPosition == 0) {
                double realizedPnl = UpdateAndGetRealizedPnL();
                if (m_DayPnlReady) {
                    m_FlatSessionPnlSnapshot = realizedPnl;
                    m_HasFlatSessionPnlSnapshot = true;
                }
            }

            // A chart-role change must also cancel an already-staged entry
            // that is no longer permitted before it can be transmitted.
            if (currentPosition == 0 &&
                ((m_BuyOrderActive && !IsEntryDirectionAllowed(1)) ||
                 (m_SellOrderActive && !IsEntryDirectionAllowed(-1)))) {
                CancelWorkingEntryOrders();
                ClearPendingEntry();
            }

            if (!EnablePinBarTrading && !m_FourTickPinBarMode) {
                m_PinProjectionBar = -1;
                m_PinProjectionDirection = 0;
                m_PinProjectionTailReached = false;
                m_PinProjectionBroken = false;
                m_PinProjectionQualified = false;
                m_PinProjectionTailTicks = 3;
                m_PinProjectionOpenAligned = false;
                ClearPinBarProjectionLines();
                if (m_ActiveEntrySetup == EEntrySetup.PinBar && currentPosition == 0)
                    ClearPinBarEntryIfActive();
            }

            if (!Enable24EMABounceTrading) {
                ResetEmaBounceProjection();
                if (m_ActiveEntrySetup == EEntrySetup.Ema24Bounce && currentPosition == 0)
                    ClearEmaBounceEntryIfActive();
            }

            if (!Enable8EMABounceTrading) {
                ResetEma8BounceProjection();
                ClearEma8BounceProjectionLines();
                if (m_ActiveEntrySetup == EEntrySetup.Ema8Bounce && currentPosition == 0) {
                    CancelWorkingEntryOrders();
                    ClearPendingEntry();
                }
            }

            if (!m_FourTickPinBarMode && !EnablePinBarTrading &&
                !Enable24EMABounceTrading && !Enable8EMABounceTrading &&
                currentPosition == 0 && !m_ShiftProjectionActive) {
                m_AutoEntryArmed = false;
                m_FourTickPinBarMode = false;
                m_ArmedDirection = 0;
            }

            // An EMA-bounce order belongs only to the bar that created it. If
            // that bar ended without a fill, cancel its order before assessing
            // the next bar as a completely fresh bounce candidate.
            if (m_ActiveEntrySetup == EEntrySetup.Ema24Bounce &&
                currentPosition == 0 && m_EmaBounceOrderBar != Bars.CurrentBar)
                ClearEmaBounceEntryIfActive();

            if (m_ActiveEntrySetup == EEntrySetup.Ema8Bounce &&
                currentPosition == 0 && m_Ema8BounceOrderBar != Bars.CurrentBar) {
                CancelWorkingEntryOrders();
                ClearPendingEntry();
            }

            // A staged pin order is also valid only for the bar that formed its
            // tail. A new bar starts a new, independent pin-bar evaluation.
            if (m_ActiveEntrySetup == EEntrySetup.PinBar &&
                currentPosition == 0 && m_PinBarOrderBar != Bars.CurrentBar)
                ClearPinBarEntryIfActive();

            // A Shift projection belongs to the bar from which it was created.
            // An unfilled order is removed before the next bar is evaluated.
            if (m_ShiftProjectionActive && currentPosition == 0 &&
                m_ShiftProjectionBar != Bars.CurrentBar)
                ClearShiftProjectionEntry();

            // Setup projections are informational even while the strategy is
            // unarmed. An open position hides them so the trade-management
            // controls remain visually distinct.
            ResetAutomaticEntryCandidates();
            UpdatePinBarProjection(tickSize, currentPosition);
            UpdateEmaBounceProjection(tickSize, currentPosition);
            UpdateEma8BounceProjection(tickSize, currentPosition);
            ReconcileAutomaticEntryCandidates(tickSize, currentPosition);
            UpdateShiftProjectionEntry(tickSize, currentPosition);

            // Highest-priority execution path, modeled after RenkoTailTrading's
            // nuclear flatten. Do not emit entry, stop-loss, or target orders
            // while kill mode is active. Re-send only the market close until the
            // platform confirms that the position is flat.
            if (m_KillModeActive) {
                m_BuyOrderActive = m_SellOrderActive = false;
                m_ActiveEntrySetup = EEntrySetup.None;
                m_EmaBounceOrderBar = -1;
                m_PinBarOrderBar = -1;
                m_ShiftProjectionActive = false;
                m_ShiftProjectionBar = -1;
                m_StopPrice = m_LastSentPrice = 0;
                m_ProtectiveStopPrice = m_ProfitTargetPrice = 0;
                bool brokerPositionAvailable;
                int brokerPosition = GetBrokerPositionForStrategy(out brokerPositionAvailable);
                int positionToFlatten = brokerPositionAvailable
                    ? brokerPosition
                    : currentPosition;
                m_FlattenRequested = positionToFlatten != 0;

                // A prior version could leave a working native order behind
                // after a chart reload.  On first real-time calculation, ask
                // the order tracker to cancel every working order owned by
                // this signal before doing anything else.
                if (!m_StartupOrderCancellationRequested) {
                    m_StartupOrderCancellationRequested = true;
                    RequestTrackerOrderCancellations();
                }

                if (Bars.LastBarOnChart) {
                    if (positionToFlatten > 0) m_CloseLongNextBar.Send();
                    else if (positionToFlatten < 0) m_CloseShortNextBar.Send();
                }

                m_LastMarketPosition = currentPosition;
                MaintainTradeHistory();
                if (ShowHUD && m_HudDisplayEnabled) UpdateHUD();
                return;
            }

            if (currentPosition != 0 && m_LastMarketPosition == 0) {
                m_BreakEvenRangeReached = false;
                double entryPrice = StrategyInfo.AvgEntryPrice != 0 ? StrategyInfo.AvgEntryPrice : Bars.Close[0];
                double sessionPnlAtEntry = m_HasFlatSessionPnlSnapshot
                    ? m_FlatSessionPnlSnapshot
                    : UpdateAndGetRealizedPnL();
                EEntrySetup filledEntrySetup = m_ActiveEntrySetup;
                m_SessionProfitRuleActive =
                    filledEntrySetup == EEntrySetup.ShiftProjection ||
                    filledEntrySetup == EEntrySetup.PinBar;
                m_ProfitRuleEntryBar = Bars.CurrentBar;
                int activeProfitTargetTicks = GetProfitTargetTicksForNewTrade(
                    sessionPnlAtEntry, tickSize);
                double targetDist = activeProfitTargetTicks * tickSize;
                m_RecoverySessionPnlAtEntry = sessionPnlAtEntry;
                m_LetSessionProfitRun = m_SessionProfitRuleActive && activeProfitTargetTicks == 0;
                m_OppositeColorStopPrice = 0;
                ClearRecoveryColorStopProjection();

                int direction = currentPosition > 0 ? 1 : -1;
                InitializeProtectiveStop(direction, entryPrice, tickSize);
                m_ProfitTargetPrice = activeProfitTargetTicks > 0 ? entryPrice + direction * targetDist : 0;
                m_BuyOrderActive = m_SellOrderActive = false; m_StopPrice = m_LastSentPrice = 0;
                // A confirmed fill consumes the armed state immediately. Do
                // not enter kill mode here: the open trade and all of its exit
                // management must continue normally, but no subsequent entry
                // may be staged without another deliberate arm action.
                m_AutoEntryArmed = false;
                m_FourTickPinBarMode = false;
                m_ArmedDirection = 0;
                m_ColorCloseExitRequested = false;
                m_OppositeColorProfitArmed = false;
                m_ActiveEntrySetup = EEntrySetup.None;
                m_EmaBounceOrderBar = -1;
                m_PinBarOrderBar = -1;
                m_ShiftProjectionActive = false;
                m_ShiftProjectionBar = -1;
                ClearProjectedEntryLine();
                ClearPinBarProjectionLines();
                UpdateTargetLine(); UpdateStopLine();
            }

            UpdateOppositeColorExitManagement(currentPosition, tickSize);
            UpdateProtectiveStopManagement(currentPosition, tickSize);

            if (currentPosition == 0) {
                if (m_BuyOrderActive && m_StopPrice > 0 &&
                    IsEntryDirectionAllowed(1)) {
                    // Entry handling is identical in both profit modes: once
                    // a setup's tail/bounce is valid, stage a native buy stop
                    // at its projected range-bar completion price.
                    if (Bars.LastBarOnChart) {
                        SendEntryStop(1);
                        m_LastSentPrice = m_StopPrice;
                    }
                    UpdateProjectedEntryLine();
                } else if (m_SellOrderActive && m_StopPrice > 0 &&
                           IsEntryDirectionAllowed(-1)) {
                    // Mirror the long path with a native sell stop at the
                    // short setup's projected completion price.
                    if (Bars.LastBarOnChart) {
                        SendEntryStop(-1);
                        m_LastSentPrice = m_StopPrice;
                    }
                    UpdateProjectedEntryLine();
                } else if (m_BuyOrderActive || m_SellOrderActive) {
                    // Final transmission guard: no future entry path can send
                    // a stop on the chart's prohibited side.
                    CancelWorkingEntryOrders();
                    ClearPendingEntry();
                } else {
                    ClearProjectedEntryLine();
                }
            }

            if (Bars.LastBarOnChart) {
                // Keep the strategy-owned exit controls visible and separate
                // from MultiCharts' native-order badges.
                if (currentPosition != 0) {
                    UpdateTargetLine();
                    UpdateStopLine();
                }
                SubmitActiveExitOrders(currentPosition);
            }

            if (currentPosition == 0 && m_LastMarketPosition != 0) { 
                // Require a deliberate re-arm after every completed trade.
                // This applies equally to profit targets, protective stops,
                // and any other path that takes the strategy flat.
                m_KillModeActive = true;
                m_FlattenRequested = false;
                m_AutoEntryArmed = false;
                m_FourTickPinBarMode = false;
                m_ArmedDirection = 0;
                m_ProtectiveStopPrice = m_ProfitTargetPrice = 0; 
                m_BuyOrderActive = m_SellOrderActive = false; 
                m_ActiveEntrySetup = EEntrySetup.None;
                m_EmaBounceOrderBar = -1;
                m_PinBarOrderBar = -1;
                m_ShiftProjectionActive = false;
                m_ShiftProjectionBar = -1;
                m_LastSentPrice = 0; 
                m_LetSessionProfitRun = false;
                m_SessionProfitRuleActive = false;
                m_ColorCloseExitRequested = false;
                m_OppositeColorProfitArmed = false;
                m_RecoverySessionPnlAtEntry = 0;
                m_OppositeColorStopPrice = 0;
                ClearTradingDrawings(); 
            }
            m_LastMarketPosition = currentPosition;
            if (ShowHUD && m_HudDisplayEnabled) UpdateHUD();
            MaintainTradeHistory();
        }

    protected override void OnMouseEvent(MouseClickArgs arg) {
            MarkChartActive();
            double tickSize = (double)Bars.Info.MinMove / Bars.Info.PriceScale; if (tickSize <= 0) tickSize = 0.25;

            // Escape plus left-click is an alternate emergency control for
            // chart configurations that consume the middle-wheel click.
            if (arg.buttons == MouseButtons.Left &&
                IsEscapeHeld(arg.keys)) {
                m_HudDisplayEnabled = true;
                ActivateEmergencyFlatten(true);
                if (ShowHUD) UpdateHUD(true);
                return;
            }

            // Some MultiCharts chart configurations omit F12 from arg.keys,
            // so also check its physical Windows key state.
            if (arg.buttons == MouseButtons.Left &&
                IsF12Held(arg.keys)) {
                // Emergency flatten is also the explicit safety reset: make
                // the HUD visible again so the resulting UNARMED state is
                // immediately observable.
                m_HudDisplayEnabled = true;
                ActivateEmergencyFlatten(true);
                if (ShowHUD) UpdateHUD(true);
                return;
            }

            if (arg.buttons == MouseButtons.Left && IsF11Held(arg.keys)) {
                ToggleHudDisplay();
                return;
            }

            if (arg.buttons == MouseButtons.Left && IsF1Held(arg.keys)) {
                TogglePinBarTrading(tickSize);
                if (ShowHUD && m_HudDisplayEnabled) UpdateHUD(true);
                return;
            }

            if (arg.buttons == MouseButtons.Left && IsF2Held(arg.keys)) {
                Toggle24EmaBounceTrading(tickSize);
                if (ShowHUD && m_HudDisplayEnabled) UpdateHUD(true);
                return;
            }

            if (arg.buttons == MouseButtons.Left && IsF3Held(arg.keys)) {
                Toggle8EmaBounceTrading(tickSize);
                if (ShowHUD && m_HudDisplayEnabled) UpdateHUD(true);
                return;
            }

            if (arg.buttons == MouseButtons.Left && IsF4Held(arg.keys)) {
                ToggleProfitManagementMode(tickSize);
                if (ShowHUD && m_HudDisplayEnabled) UpdateHUD(true);
                return;
            }

            if (arg.buttons != MouseButtons.Left) return;
            if (IsControlClick(arg.keys)) {
                m_HudDisplayEnabled = true;
                m_ClickFeedback = null;
                Toggle24EmaBounceWatch(tickSize);
                if (ShowHUD && m_HudDisplayEnabled) UpdateHUD(true);
            }
            else if (IsShiftClick(arg.keys)) {
                m_HudDisplayEnabled = true;
                m_ClickFeedback = null;
                ToggleShiftProjectionEntry(tickSize);
                if (ShowHUD && m_HudDisplayEnabled) UpdateHUD(true);
            }
            else if (m_DraggingTarget) {
                m_ProfitTargetPrice = Math.Round(arg.point.Price / tickSize) * tickSize;
                m_DraggingTarget = false;
                UpdateTargetLine();
                // Re-submit immediately at the price selected on our strategy
                // line. This is the authoritative target price, unlike moving
                // MultiCharts' broker-order badge directly.
                SubmitActiveExitOrders(StrategyInfo.MarketPosition);
            }
            else if (StrategyInfo.MarketPosition != 0 &&
                     IsTradeControlLineHit(arg, m_TargetLine, m_ProfitTargetPrice, tickSize)) {
                m_DraggingTarget = true;
                SetTargetLineSelected(true);
            }
            else if (StrategyInfo.MarketPosition != 0 &&
                     IsTradeControlLineHit(arg, m_StopLine, m_ProtectiveStopPrice, tickSize)) {
                MoveProtectiveStopToBreakEven(StrategyInfo.MarketPosition, tickSize);
            }
        }

        private void MarkChartActive() {
            RangeBarTradingV3 previous = s_LastActiveChart;
            if (previous == this) return;

            s_LastActiveChart = this;
            if (previous != null) previous.DisarmForChartSwitch();
        }

        private void DisarmForChartSwitch() {
            // Switching chart focus must not flatten an existing position. It
            // only removes a pending entry and prevents the next automatic
            // entry from being sent by the chart that was left behind.
            m_AutoEntryArmed = false;
            m_FourTickPinBarMode = false;
            m_ArmedDirection = 0;
            m_BuyOrderActive = m_SellOrderActive = false;
            m_ActiveEntrySetup = EEntrySetup.None;
            m_EmaBounceOrderBar = -1;
            m_PinBarOrderBar = -1;
            m_ShiftProjectionActive = false;
            m_ShiftProjectionBar = -1;
            m_StopPrice = m_LastSentPrice = 0;
            CancelWorkingEntryOrders();
            ClearPendingEntry();

            if (StrategyInfo.MarketPosition == 0) {
                m_KillModeActive = true;
                m_FlattenRequested = false;
                ClearTradingDrawings();
            }
        }

        private void Toggle24EmaBounceWatch(double tickSize) {
            // An open position makes Ctrl-click an immediate cancel/flatten.
            // Include broker state in case the signal has not seen the fill yet.
            bool brokerPositionAvailable;
            int brokerPosition = GetBrokerPositionForStrategy(out brokerPositionAvailable);
            if (StrategyInfo.MarketPosition != 0 ||
                (brokerPositionAvailable && brokerPosition != 0)) {
                ActivateEmergencyFlatten(true);
                return;
            }
            if (m_AutoEntryArmed && !m_FourTickPinBarMode &&
                Enable24EMABounceTrading) {
                CancelWorkingEntryOrders();
                ActivateKillMode(0);
                return;
            }

            CancelWorkingEntryOrders();
            ClearPendingEntry();
            ClearPinBarProjectionLines();
            ResetEmaBounceProjection();
            ResetEma8BounceProjection();
            ClearEma8BounceProjectionLines();
            ClearEmergencyIndicator();
            m_ShiftProjectionActive = false;
            m_ShiftProjectionBar = -1;
            m_KillModeActive = false;
            m_FlattenRequested = false;
            EnablePinBarTrading = false;
            Enable8EMABounceTrading = false;
            Enable24EMABounceTrading = true;
            m_AutoEntryArmed = true;
            m_FourTickPinBarMode = false;
            m_HudDisplayEnabled = true;
            m_ArmedDirection = IsAskChart ? 1 : -1;
            m_PinProjectionBar = -1;
            m_PinProjectionQualified = false;
            // Arming starts watching immediately. The setup engine applies
            // all indicator rules before a projected entry can qualify.
            RefreshSetupCandidates(tickSize);
        }

        private void ArmAutomatedEntryMode(double tickSize,
                                           int requestedDirection = 0) {
            int direction = requestedDirection != 0
                ? requestedDirection
                : m_SlowEMA[0] >= m_SlowEMA[1] ? 1 : -1;
            // Reject the opposite chart side before changing the armed,
            // emergency, or pending-entry state.
            if (!IsEntryDirectionAllowed(direction)) return;

            m_FourTickPinBarMode = false;
            ClearEmergencyIndicator();
            m_KillModeActive = false;
            m_FlattenRequested = false;
            m_AutoEntryArmed = true;
            // Legacy automatic modes use the 24 EMA direction: flat/rising
            // is bullish; falling is bearish. A Shift projection already
            // has an explicit, permitted direction,
            // so use that direction when it also transitions from unarmed to
            // armed.
            m_ArmedDirection = direction;
            m_PinProjectionBar = Bars.CurrentBar;
            m_PinProjectionDirection = m_ArmedDirection;
            m_PinProjectionTailReached = false;
            m_PinProjectionBroken = false;
            m_PinProjectionTailTicks = GetInitialPinBarTailTicks();
            m_PinProjectionOpenAligned = IsPinBarOpenOnCorrectEmaSide(
                m_PinProjectionDirection, tickSize);
            m_BuyOrderActive = m_SellOrderActive = false;
            m_ActiveEntrySetup = EEntrySetup.None;
            m_EmaBounceOrderBar = -1;
            m_PinBarOrderBar = -1;
            m_ShiftProjectionActive = false;
            m_ShiftProjectionBar = -1;
            m_StopPrice = m_LastSentPrice = 0;
            ClearProjectedEntryLine();

            // Arming can occur between normal CalcBar calls.  Build and
            // arbitrate both candidates here as well, otherwise both drawings
            // can briefly exist and a later pin invalidation appears to have
            // removed the EMA setup that was merely hidden.
            ResetAutomaticEntryCandidates();
            UpdatePinBarProjection(tickSize, StrategyInfo.MarketPosition);
            UpdateEmaBounceProjection(tickSize, StrategyInfo.MarketPosition);
            UpdateEma8BounceProjection(tickSize, StrategyInfo.MarketPosition);
            ReconcileAutomaticEntryCandidates(tickSize, StrategyInfo.MarketPosition);
        }

        private void TogglePinBarTrading(double tickSize) {
            EnablePinBarTrading = !EnablePinBarTrading;
            if (m_ActiveEntrySetup == EEntrySetup.PinBar &&
                StrategyInfo.MarketPosition == 0)
                ClearPinBarEntryIfActive();
            m_PinProjectionBar = -1;
            m_PinProjectionDirection = 0;
            m_PinProjectionTailReached = false;
            m_PinProjectionBroken = false;
            m_PinProjectionTailTicks = GetInitialPinBarTailTicks();
            m_PinProjectionOpenAligned = false;
            ClearPinBarProjectionLines();

            ResetAutomaticEntryCandidates();
            UpdatePinBarProjection(tickSize, StrategyInfo.MarketPosition);
            UpdateEmaBounceProjection(tickSize, StrategyInfo.MarketPosition);
            UpdateEma8BounceProjection(tickSize, StrategyInfo.MarketPosition);
            ReconcileAutomaticEntryCandidates(tickSize, StrategyInfo.MarketPosition);
        }

        private void Toggle24EmaBounceTrading(double tickSize) {
            Enable24EMABounceTrading = !Enable24EMABounceTrading;
            if (m_ActiveEntrySetup == EEntrySetup.Ema24Bounce &&
                StrategyInfo.MarketPosition == 0)
                ClearEmaBounceEntryIfActive();
            ResetEmaBounceProjection();
            RefreshSetupCandidates(tickSize);
        }

        private void Toggle8EmaBounceTrading(double tickSize) {
            Enable8EMABounceTrading = !Enable8EMABounceTrading;
            if (m_ActiveEntrySetup == EEntrySetup.Ema8Bounce &&
                StrategyInfo.MarketPosition == 0) {
                CancelWorkingEntryOrders();
                ClearPendingEntry();
            }
            ClearEma8BounceProjectionLines();
            RefreshSetupCandidates(tickSize);
        }

        private void RefreshSetupCandidates(double tickSize) {
            if (!m_FourTickPinBarMode && !EnablePinBarTrading && !Enable24EMABounceTrading &&
                !Enable8EMABounceTrading && StrategyInfo.MarketPosition == 0 &&
                !m_ShiftProjectionActive) {
                m_AutoEntryArmed = false;
                m_FourTickPinBarMode = false;
                m_ArmedDirection = 0;
            }
            ResetAutomaticEntryCandidates();
            UpdatePinBarProjection(tickSize, StrategyInfo.MarketPosition);
            UpdateEmaBounceProjection(tickSize, StrategyInfo.MarketPosition);
            UpdateEma8BounceProjection(tickSize, StrategyInfo.MarketPosition);
            ReconcileAutomaticEntryCandidates(tickSize, StrategyInfo.MarketPosition);
        }

        private int GetInitialPinBarTailTicks() {
            int rangeTicks = GetActivePinBarRangeTicks();
            return rangeTicks - GetPinBarPB2BodyTicks(rangeTicks);
        }

        private int GetActivePinBarRangeTicks() {
            // Prefer the configured ATIC/range-bar size. When the strategy is
            // set to auto-detect, use the live measured range instead.
            double tickSize = (double)Bars.Info.MinMove / Bars.Info.PriceScale;
            return Math.Max(1, (int)Math.Round(GetActiveRangeTicks(tickSize)));
        }

        private int GetPinBarPB2BodyTicks(int rangeTicks) {
            return Math.Max(1, (int)Math.Round(rangeTicks * 2.0 /
                                                BasePinBarRangeTicks));
        }

        private int GetPinBarPB1BodyTicks(int rangeTicks) {
            return Math.Max(1, (int)Math.Round(rangeTicks * 1.0 /
                                                BasePinBarRangeTicks));
        }

        private bool IsSupportedPinBarShape(int rangeTicks, int bodyTicks) {
            return bodyTicks == GetPinBarPB2BodyTicks(rangeTicks) ||
                   (bodyTicks >= 0 &&
                    bodyTicks <= GetPinBarPB1BodyTicks(rangeTicks));
        }

        private int GetPinBarDisplayLevel(int rangeTicks, int bodyTicks) {
            if (bodyTicks == 0) return 0;
            if (bodyTicks <= GetPinBarPB1BodyTicks(rangeTicks)) return 1;
            return 2;
        }

        private void ActivateKillMode(int currentPosition) {
            m_KillModeActive = true;
            m_FlattenRequested = currentPosition != 0;
            m_AutoEntryArmed = false;
            m_FourTickPinBarMode = false;
            m_ArmedDirection = 0;
            m_PinProjectionBar = -1;
            m_PinProjectionDirection = 0;
            m_PinProjectionTailReached = false;
            m_PinProjectionBroken = false;
            m_PinProjectionTailTicks = 3;
            m_PinProjectionOpenAligned = false;
            m_EmaBounceProjectionBar = -1;
            m_EmaBounceProjectionDirection = 0;
            m_BuyOrderActive = m_SellOrderActive = false;
            m_ActiveEntrySetup = EEntrySetup.None;
            m_EmaBounceOrderBar = -1;
            m_PinBarOrderBar = -1;
            m_ShiftProjectionActive = false;
            m_ShiftProjectionBar = -1;
            m_StopPrice = m_LastSentPrice = 0;
            m_ProtectiveStopPrice = m_ProfitTargetPrice = 0;
            m_LetSessionProfitRun = false;
            m_SessionProfitRuleActive = false;
            m_ColorCloseExitRequested = false;
            m_RecoverySessionPnlAtEntry = 0;
            m_DraggingTarget = false;
            ClearTradingDrawings();
        }

        private void ActivateEmergencyFlatten(bool showEmergencyMessage) {
            int currentPosition = StrategyInfo.MarketPosition;
            ActivateKillMode(currentPosition);
            string cancellationStatus = RequestTrackerOrderCancellations();
            if (showEmergencyMessage) ShowEmergencyIndicator(cancellationStatus);
            else ClearEmergencyIndicator();

            // Prefer the broker-reported side immediately; CalcBar continues
            // the request until that same broker position is confirmed flat.
            bool brokerPositionAvailable;
            int brokerPosition = GetBrokerPositionForStrategy(out brokerPositionAvailable);
            int positionToFlatten = brokerPositionAvailable
                ? brokerPosition
                : currentPosition;
            m_FlattenRequested = positionToFlatten != 0;
            if (positionToFlatten > 0) m_CloseLongNextBar.Send();
            else if (positionToFlatten < 0) m_CloseShortNextBar.Send();
        }

        private string RequestTrackerOrderCancellations() {
            m_EmergencyCancelOrderIds.Clear();
            m_EmergencyCancellationPending = false;

            var tradeManager = TradeManager;
            if (tradeManager == null || tradeManager.TradingData == null ||
                tradeManager.TradingData.Orders == null)
                return "EMERGENCY: ORDER TRACKER UNAVAILABLE";

            try {
                tradeManager.ProcessEvents();
                var orders = tradeManager.TradingData.Orders.Items;
                if (orders == null) return "EMERGENCY: NO WORKING STRATEGY ORDERS";

                List<string> requested = new List<string>();
                foreach (var order in orders) {
                    if (!IsThisStrategyOrder(order.StrategyName, order.Name) || !IsWorkingOrder((int)order.State)) continue;
                    RememberStrategyBrokerScope(order.Profile, order.Account,
                                                GetTrackerSymbol(order));

                    // ITradingProfile is exposed by MultiCharts as the objects
                    // in TradingProfiles; use its documented order ID rather
                    // than sending a synthetic priced order.
                    foreach (var tradingProfile in tradeManager.TradingProfiles) {
                        if (!string.Equals(tradingProfile.Name, order.Profile, StringComparison.OrdinalIgnoreCase)) continue;
                        tradingProfile.CancelOrder(order.OrderID);
                        m_EmergencyCancelOrderIds.Add(order.OrderID);
                        requested.Add(DescribeOrder(order.Name, order.Contracts, order.StopPrice, order.LimitPrice));
                        break;
                    }
                }

                if (requested.Count == 0) return "EMERGENCY: NO WORKING STRATEGY ORDERS";

                m_EmergencyCancellationPending = true;
                return "EMERGENCY: CANCEL REQUESTED " + string.Join(", ", requested.ToArray());
            } catch (Exception ex) {
                Output.WriteLine("RangeBarTrading tracker cancel error: " + ex.Message);
                return "EMERGENCY: ORDER CANCEL ERROR";
            }
        }

        private bool HasWorkingStrategyOrders() {
            if (m_BuyOrderActive || m_SellOrderActive) return true;

            var tradeManager = TradeManager;
            if (tradeManager == null || tradeManager.TradingData == null ||
                tradeManager.TradingData.Orders == null) return false;

            try {
                tradeManager.ProcessEvents();
                var orders = tradeManager.TradingData.Orders.Items;
                if (orders == null) return false;
                foreach (var order in orders) {
                    if (IsThisStrategyOrder(order.StrategyName, order.Name))
                        RememberStrategyBrokerScope(order.Profile, order.Account,
                                                    GetTrackerSymbol(order));
                    if (IsThisStrategyOrder(order.StrategyName, order.Name) &&
                        IsWorkingOrder((int)order.State)) return true;
                }
            } catch (Exception ex) {
                Output.WriteLine("RangeBarTrading working-order check error: " + ex.Message);
            }
            return false;
        }

        private void RememberStrategyBrokerScope(string profile, string account,
                                                 string symbol) {
            if (string.IsNullOrEmpty(profile) || string.IsNullOrEmpty(account)) return;
            m_StrategyBrokerProfile = profile;
            m_StrategyBrokerAccount = account;
            if (!string.IsNullOrEmpty(symbol)) m_StrategyBrokerSymbol = symbol;
        }

        private int GetBrokerPositionForStrategy(out bool isAvailable) {
            isAvailable = false;
            var tradeManager = TradeManager;
            if (tradeManager == null || tradeManager.TradingData == null ||
                tradeManager.TradingData.Positions == null) return 0;

            try {
                tradeManager.ProcessEvents();
                // If this instance has not yet recorded its profile/account,
                // recover it from the strategy's tracked orders first.
                if (string.IsNullOrEmpty(m_StrategyBrokerProfile) ||
                    string.IsNullOrEmpty(m_StrategyBrokerAccount) ||
                    string.IsNullOrEmpty(m_StrategyBrokerSymbol)) {
                    var orders = tradeManager.TradingData.Orders.Items;
                    if (orders != null) {
                        foreach (var order in orders) {
                            if (IsThisStrategyOrder(order.StrategyName, order.Name)) {
                                RememberStrategyBrokerScope(order.Profile, order.Account,
                                                            GetTrackerSymbol(order));
                                break;
                            }
                        }
                    }
                }

                if (string.IsNullOrEmpty(m_StrategyBrokerProfile) ||
                    string.IsNullOrEmpty(m_StrategyBrokerAccount) ||
                    string.IsNullOrEmpty(m_StrategyBrokerSymbol)) return 0;

                var positions = tradeManager.TradingData.Positions.Items;
                if (positions == null) return 0;
                isAvailable = true;
                int brokerPosition = 0;
                foreach (var position in positions) {
                    if (!string.Equals(position.Profile, m_StrategyBrokerProfile,
                                       StringComparison.OrdinalIgnoreCase) ||
                        !string.Equals(position.Account, m_StrategyBrokerAccount,
                                       StringComparison.OrdinalIgnoreCase) ||
                        !string.Equals(GetTrackerSymbol(position),
                                       m_StrategyBrokerSymbol,
                                       StringComparison.OrdinalIgnoreCase)) continue;
                    brokerPosition += position.Value;
                }
                return brokerPosition;
            } catch (Exception ex) {
                Output.WriteLine("RangeBarTrading broker-position check error: " + ex.Message);
                isAvailable = false;
                return 0;
            }
        }

        private string GetTrackerSymbol(object trackerItem) {
            if (trackerItem == null) return string.Empty;
            string[] propertyNames = {
                "Symbol", "SymbolName", "Instrument", "InstrumentName"
            };
            Type itemType = trackerItem.GetType();
            foreach (string propertyName in propertyNames) {
                var property = itemType.GetProperty(propertyName);
                if (property == null) continue;
                object value = property.GetValue(trackerItem, null);
                if (value != null && !string.IsNullOrEmpty(value.ToString()))
                    return value.ToString();
            }
            return string.Empty;
        }

        private bool IsThisStrategyOrder(string strategyName, string orderName) {
            if (!string.Equals(strategyName, GetType().Name, StringComparison.OrdinalIgnoreCase)) return false;
            return IsEntryOrderName(orderName) ||
                   orderName == "ProtectLong" || orderName == "ProtectShort" ||
                   orderName == "ColorTrailLong" || orderName == "ColorTrailShort" ||
                   orderName == "ProfitLong" || orderName == "ProfitShort" ||
                   orderName == "ColorCloseLong" ||
                   orderName == "ColorCloseShort";
        }

        private static bool IsEntryOrderName(string orderName) {
            return orderName == "RangeBuy" || orderName == "RangeSell" ||
                   orderName == "pin bar" || orderName == "manual" ||
                   orderName == "pin bar buy" || orderName == "pin bar sell" ||
                   orderName == "manual buy" || orderName == "manual sell";
        }

        private bool IsWorkingOrder(int state) {
            // Order & Position Tracker state values: PreSubmitted (0),
            // Submitted (1), Sent (5), PartiallyFilled (7), and PreChanged
            // (8) can still be active at the broker or Paper Trader.
            return state == 0 || state == 1 || state == 5 ||
                   state == 7 || state == 8;
        }

        private string DescribeOrder(string orderName, int contracts, double? stopPrice, double? limitPrice) {
            double? price = stopPrice.HasValue ? stopPrice : limitPrice;
            return orderName + " x" + contracts +
                   (price.HasValue ? " @ " + price.Value.ToString("0.00") : "");
        }

        private void RefreshEmergencyCancellationStatus() {
            if (!m_EmergencyCancellationPending || m_EmergencyCancelOrderIds.Count == 0) return;

            try {
                var tradeManager = TradeManager;
                if (tradeManager == null || tradeManager.TradingData == null ||
                    tradeManager.TradingData.Orders == null) return;

                tradeManager.ProcessEvents();
                var orders = tradeManager.TradingData.Orders.Items;
                if (orders == null) return;

                List<string> cancelled = new List<string>();
                foreach (var order in orders) {
                    if (!m_EmergencyCancelOrderIds.Contains(order.OrderID)) continue;
                    // Order & Position Tracker's Cancelled state is 2.
                    if ((int)order.State != 2) return;
                    cancelled.Add(DescribeOrder(order.Name, order.Contracts, order.StopPrice, order.LimitPrice));
                }

                if (cancelled.Count != m_EmergencyCancelOrderIds.Count) return;
                m_EmergencyCancellationPending = false;
                ShowEmergencyIndicator("EMERGENCY: CANCELLED " + string.Join(", ", cancelled.ToArray()));
            } catch (Exception ex) {
                Output.WriteLine("RangeBarTrading tracker status error: " + ex.Message);
            }
        }

        private void ShowEmergencyIndicator(string text) {
            double tickSize = (double)Bars.Info.MinMove / Bars.Info.PriceScale;
            if (tickSize <= 0) tickSize = 0.25;
            ChartPoint point = new ChartPoint(Bars.Time[0], Bars.High[0] + (20 * tickSize));
            if (m_EmergencyLabel == null) {
                m_EmergencyLabel = DrwText.Create(point, text);
                m_EmergencyLabel.Size = 16;
                m_EmergencyLabel.HStyle = ETextStyleH.Left;
                m_EmergencyLabel.VStyle = ETextStyleV.Above;
            }
            m_EmergencyLabel.Location = point;
            m_EmergencyLabel.Text = text;
            m_EmergencyLabel.Color = Color.Red;
            m_EmergencyMessageExpiresAt = DateTime.Now.AddSeconds(2);
        }

        private void ClearEmergencyIndicator() {
            if (m_EmergencyLabel != null) { m_EmergencyLabel.Delete(); m_EmergencyLabel = null; }
            m_EmergencyMessageExpiresAt = DateTime.MinValue;
        }

        private void UpdateFourTickPinBarProjection(double tickSize,
                                                    int currentPosition) {
            m_PinEntryCandidateValid = false;
            m_PinProjectionQualified = false;
            double tailPrice = 0;
            double completionPrice = 0;
            int bodyTicks = 0;
            int direction = m_ArmedDirection;
            bool valid = m_AutoEntryArmed && currentPosition == 0 &&
                         !m_ShiftProjectionActive && !m_KillModeActive &&
                         Bars.CurrentBar > 1 && m_FastEMA != null &&
                         m_SlowEMA != null &&
                         GetActiveRangeTicks(tickSize) == 4 &&
                         IsEntryDirectionAllowed(direction) &&
                         IsFourTickPinBarContextValid(
                             direction, m_FastEMA[0], m_SlowEMA[0],
                             Bars.Open[1], Bars.Close[1]) &&
                         TryGetFourTickPinBarProjection(
                             direction, tickSize, Bars.Open[0], Bars.High[0],
                             Bars.Low[0], Bars.Close[0],
                             direction > 0 ? Bars.Low[1] : Bars.High[1],
                             m_FastEMA[0], Bars.Status == EBarState.Close,
                             out tailPrice, out completionPrice, out bodyTicks);
            if (!valid) {
                ClearPinBarProjectionLines();
                // Cancel before clearing the setup so no obsolete stop is
                // left working when a live tail or EMA check fails.
                if (currentPosition == 0 && m_ActiveEntrySetup == EEntrySetup.PinBar) {
                    CancelWorkingEntryOrders();
                    ClearPendingEntry();
                }
                return;
            }

            m_PinProjectionBar = Bars.CurrentBar;
            m_PinProjectionDirection = direction;
            m_PinProjectionTailTicks = 4 - bodyTicks;
            m_PinEntryCandidateValid = true;
            m_PinEntryCandidateDirection = direction;
            double entryPrice = GetConfirmedEntryPrice(completionPrice, direction, tickSize);
            m_PinEntryCandidatePrice = entryPrice;
            m_PinEntryCandidateBodyTicks = bodyTicks;
            UpdatePinBarTailProjectionLine(tailPrice);
            UpdatePinBarProjectionLine(ref m_PinBarCompletionLine,
                                       entryPrice, true);
            UpdatePinBarProjectionLabel(entryPrice, direction, true, bodyTicks);
            UpdateSessionExitProjectionLines(ref m_PinBarStopLine,
                                             ref m_PinBarTargetLine,
                                             entryPrice, direction, tickSize);
        }

        private static bool IsFourTickPinBarEmaOrderValid(
            int direction, double ema8, double ema24) {
            // The 50 EMA filter is disabled for the legacy four-tick pin engine.
            // Strict ordering: touching EMAs cannot arm or qualify a setup.
            return direction > 0
                ? ema8 > ema24
                : direction < 0 && ema8 < ema24;
        }

        private static bool IsFourTickPinBarContextValid(
            int direction, double ema8, double ema24,
            double previousOpen, double previousClose) {
            // A doji is permitted, since it has no opposite bar color.
            return IsFourTickPinBarEmaOrderValid(direction, ema8, ema24) &&
                   (direction > 0 ? previousClose >= previousOpen
                                  : previousClose <= previousOpen);
        }

        // A direct reversal from the live extreme must finish a single-tail
        // four-tick bar: 3-tail/1-body or 4-tail/0-body. Re-evaluate every tick;
        // neither qualification nor the EMA check is latched from an old tick.
        private static bool TryGetFourTickPinBarProjection(
            int direction, double tickSize, double open, double high,
            double low, double close, double previousTail, double fastEma,
            bool barClosed, out double tailPrice, out double completionPrice,
            out int bodyTicks) {
            tailPrice = completionPrice = 0;
            bodyTicks = 0;
            if (tickSize <= 0 || (direction != 1 && direction != -1)) return false;
            // Numerical roundoff only: do not allow a fraction of a tick to
            // penetrate the EMA or the preceding bar's extreme.
            double epsilon = tickSize * 0.000001;
            double liveTail = direction > 0 ? low : high;
            double tailTicks = direction * (open - liveTail) / tickSize;
            int roundedTailTicks = (int)Math.Round(tailTicks);
            if ((roundedTailTicks != 3 && roundedTailTicks != 4) ||
                Math.Abs(tailTicks - roundedTailTicks) > 0.000001) return false;
            if (direction > 0
                ? liveTail < previousTail - epsilon || liveTail < fastEma - epsilon
                : liveTail > previousTail + epsilon || liveTail > fastEma + epsilon)
                return false;

            double completion = Math.Round(
                (liveTail + direction * 4 * tickSize) / tickSize) * tickSize;
            // A wick beyond the projected body-side boundary makes this
            // shape impossible, even if the tail subsequently reverses.
            if (direction > 0 ? high > completion + epsilon : low < completion - epsilon)
                return false;
            // A completed bar that closed at the tail is not a pin reversal.
            if (barClosed && Math.Abs(close - completion) > epsilon) return false;
            tailPrice = liveTail;
            completionPrice = completion;
            bodyTicks = 4 - roundedTailTicks;
            return true;
        }

        private void UpdatePinBarProjection(double tickSize, int currentPosition) {
            m_PinEntryCandidateValid = false;
            m_PinProjectionQualified = false;
            if (m_FourTickPinBarMode) {
                UpdateFourTickPinBarProjection(tickSize, currentPosition);
                return;
            }
            if (!EnablePinBarTrading || currentPosition != 0 || m_KillModeActive ||
                m_ShiftProjectionActive || GetActiveRangeTicks(tickSize) <= 0) {
                ClearPinBarProjectionLines();
                if (currentPosition == 0) ClearPinBarEntryIfActive();
                return;
            }
            // MultiCharts can briefly rebuild function instances while the
            // chart is recalculating. Skip this visual/setup pass until both
            // EMA functions are available again instead of dereferencing a
            // transient null and aborting the entire strategy calculation.
            if (m_FastEMA == null || m_SlowEMA == null) {
                ClearPinBarProjectionLines();
                ClearPinBarEntryIfActive();
                return;
            }

            // An armed direction is deliberately persistent. While unarmed,
            // choose one informational pin shape per new bar from the same
            // 24 EMA slope rule.
            if (m_PinProjectionBar != Bars.CurrentBar) {
                m_PinProjectionBar = Bars.CurrentBar;
                m_PinProjectionDirection = m_AutoEntryArmed
                    ? m_ArmedDirection
                    : GetUnarmedPinBarProjectionDirection(tickSize);
                m_PinProjectionTailReached = false;
                m_PinProjectionBroken = false;
                m_PinProjectionQualified = false;
                m_PinProjectionTailTicks = GetInitialPinBarTailTicks();
                m_PinProjectionOpenAligned = IsPinBarOpenOnCorrectEmaSide(
                    m_PinProjectionDirection, tickSize);
            }

            int direction = m_AutoEntryArmed ? m_ArmedDirection : m_PinProjectionDirection;
            if (direction == 0) {
                ClearPinBarProjectionLines();
                ClearPinBarEntryIfActive();
                return;
            }

            // Each chart is a one-sided workspace: ask charts display only
            // buy setups and bid charts display only sell setups.
            if (!IsEntryDirectionAllowed(direction)) {
                ClearPinBarProjectionLines();
                ClearPinBarEntryIfActive();
                return;
            }

            double projectedLow;
            double projectedHigh;
            int pinBarRangeTicks = GetActivePinBarRangeTicks();
            int bodyTicks = pinBarRangeTicks - m_PinProjectionTailTicks;
            GetPinBarProjectionPrices(direction, m_PinProjectionTailTicks, bodyTicks,
                                       tickSize, out projectedLow, out projectedHigh);
            if (m_PinProjectionTailTicks < pinBarRangeTicks)
                UpdatePinBarFormationState(direction, projectedLow, projectedHigh, tickSize);

            if (m_PinProjectionBroken ||
                !CanStillFormPinBar(direction, m_PinProjectionTailTicks, bodyTicks,
                                     tickSize)) {
                // A PB2 can extend to PB1, then PB0. Advance only through
                // those valid RangePBBounce shapes on the same live bar.
                bool foundNextShape = false;
                for (int nextTail = m_PinProjectionTailTicks + 1;
                     nextTail <= pinBarRangeTicks;
                     nextTail++) {
                    int nextBody = pinBarRangeTicks - nextTail;
                    if (!IsSupportedPinBarShape(pinBarRangeTicks, nextBody))
                        continue;
                    if (!CanStillFormPinBar(direction, nextTail, nextBody, tickSize))
                        continue;

                    m_PinProjectionTailTicks = nextTail;
                    bodyTicks = nextBody;
                    m_PinProjectionBroken = false;
                    GetPinBarProjectionPrices(direction, nextTail, nextBody, tickSize,
                                               out projectedLow, out projectedHigh);
                    m_PinProjectionTailReached = HasReachedPinBarTail(
                        direction, projectedLow, projectedHigh, tickSize);
                    foundNextShape = true;
                    break;
                }

                if (!foundNextShape) {
                    m_PinProjectionBroken = true;
                    ClearPinBarProjectionLines();
                    ClearPinBarEntryIfActive();
                    return;
                }
            }

            double tailPrice = direction > 0 ? projectedLow : projectedHigh;
            double completionPrice = direction > 0 ? projectedHigh : projectedLow;
            // The current bar and its projected tail must both respect the
            // preceding bar's extreme. A new pin after an invalidated pin is
            // assessed against that immediately preceding bar, not an old setup.
            double epsilon = tickSize * 0.000001;
            bool previousExtremeValid = Bars.CurrentBar > 1 && (direction > 0
                ? Bars.Low[0] >= Bars.Low[1] - epsilon && projectedLow >= Bars.Low[1] - epsilon
                : Bars.High[0] <= Bars.High[1] + epsilon && projectedHigh <= Bars.High[1] + epsilon);
            if (!previousExtremeValid || !IsSupportedPinBarShape(pinBarRangeTicks, bodyTicks) ||
                (Bars.Status == EBarState.Close && Math.Abs(Bars.Close[0] - completionPrice) > epsilon)) {
                ClearPinBarProjectionLines();
                ClearPinBarEntryIfActive();
                return;
            }
            double entryPrice = GetConfirmedEntryPrice(completionPrice, direction, tickSize);

            // The PB drawing is a live projection, not an order-status
            // indicator.  Keep it on every IOG update as long as this range
            // bar can still complete as PB2, PB1, or PB0.  The qualification
            // checks below use live EMA/close values and can legitimately
            // flicker while the bar forms; allowing them to clear this line
            // left the trader without the projected stop/entry level until
            // the final ticks of an otherwise viable bar.
            UpdatePinBarTailProjectionLine(tailPrice);
            UpdatePinBarProjectionLine(ref m_PinBarCompletionLine,
                                       entryPrice, false);
            UpdatePinBarProjectionLabel(entryPrice, direction, false,
                                        bodyTicks);

            // Arming persists, but qualification belongs to the live setup.
            // Recheck every tick so an invalidated pin cannot keep its stop.
            m_PinProjectionQualified = false;

            bool isCompactPB = bodyTicks <=
                GetPinBarPB1BodyTicks(pinBarRangeTicks) && direction != 0;
            // Every PB shape must have a prior bar in the trade direction,
            // a tail on the trend side of the 8 EMA, and three consecutive
            // 8-EMA moves in that same direction.
            bool hasPriorTrendConfirmation = isCompactPB
                ? HasThreeBarPinBarCloseBreakout(direction)
                : HasTwoPriorPinBarTrendCloses(direction);
            bool hasPriorBarConfirmation = isCompactPB
                ? HasCompactPinBarPriorTrendConfirmation(direction, tickSize)
                : HasPinBarPriorBarDirection(direction);
            if (!hasPriorTrendConfirmation ||
                !hasPriorBarConfirmation ||
                !HasRequiredEmaFan(direction, tickSize) ||
                !HasDirectionalFastEmaSlopeForThreeBars(direction) ||
                !IsPinBarTailOnFastEmaSide(direction, projectedLow,
                                             projectedHigh)) {
                ClearPinBarProjectionLines();
                ClearPinBarEntryIfActive();
                return;
            }
            bool trendFilterPass = isCompactPB
                ? HasSharplyMovingFastEma(direction, tickSize)
                : IsPinBarTrendFilterValid(direction, tickSize);
            if (!trendFilterPass) {
                ClearPinBarProjectionLines();
                ClearPinBarEntryIfActive();
                return;
            }

            bool pinSetupEligible = isCompactPB
                ? IsCompactPinBarContinuationValid(direction, projectedLow,
                                                    projectedHigh, tickSize)
                : m_PinProjectionOpenAligned &&
                  (HasPinBarLeadInStructure(direction) ||
                   IsStrongPinBarContinuationValid(direction, projectedLow,
                                                    projectedHigh, tickSize));
            // Clearance is intentionally disabled while PB projections are
            // being retuned. A touched, otherwise-valid projected PB may
            // highlight and arm regardless of bars to its left.
            bool rangeClearancePass = true;
            if (!pinSetupEligible) {
                ClearPinBarProjectionLines();
                ClearPinBarEntryIfActive();
                return;
            }
            bool projectionActive = m_PinProjectionTailReached &&
                                    pinSetupEligible && rangeClearancePass;
            if (projectionActive)
                m_PinProjectionQualified = true;
            UpdatePinBarProjectionLine(ref m_PinBarCompletionLine, entryPrice,
                                       m_PinProjectionQualified);
            UpdatePinBarProjectionLabel(entryPrice, direction,
                                        m_PinProjectionQualified, bodyTicks);

            // Keep the projected entry price available for setup arbitration
            // even before the pin tail is reached. Order staging still uses
            // m_PinEntryCandidateValid below, so this does not arm early.
            m_PinEntryCandidateDirection = direction;
            m_PinEntryCandidatePrice = entryPrice;
            m_PinEntryCandidateBodyTicks = bodyTicks;

            // A pin becomes an actionable entry candidate only after its tail
            // is reached. Until then it cannot displace an EMA order.
            if (m_PinProjectionQualified) {
                m_PinEntryCandidateValid = true;
                m_PinEntryCandidateDirection = direction;
                m_PinEntryCandidatePrice = entryPrice;
                m_PinEntryCandidateBodyTicks = bodyTicks;
            } else {
                ClearPinBarEntryIfActive();
            }
        }

        private bool IsPinBarTrendFilterValid(int direction, double tickSize) {
            if (Bars.CurrentBar < 8 || direction == 0) return false;

            double minimumSeparation = PinBarMinEmaSeparationTicks * tickSize;
            double emaSeparation = direction > 0
                ? m_FastEMA[0] - m_SlowEMA[0]
                : m_SlowEMA[0] - m_FastEMA[0];
            if (emaSeparation < minimumSeparation) return false;

            double fastEmaSlope = GetAngle(m_FastEMA[0], m_FastEMA[3], 3, tickSize);
            return direction > 0
                ? fastEmaSlope >= PinBarMinFastEmaSlopeDegrees
                : fastEmaSlope <= -PinBarMinFastEmaSlopeDegrees;
        }

        private bool HasPinBarRangeClearance(int direction,
                                             double projectedCompletionPrice,
                                             int lookbackBars) {
            for (int barsBack = 1; barsBack <= lookbackBars; barsBack++) {
                if (direction > 0 && projectedCompletionPrice <= Bars.High[barsBack])
                    return false;
                if (direction < 0 && projectedCompletionPrice >= Bars.Low[barsBack])
                    return false;
            }
            return true;
        }

        private bool IsCompactPinBarContinuationValid(int direction,
                                                        double projectedLow,
                                                        double projectedHigh,
                                                        double tickSize) {
            return direction > 0
                ? HasDirectional824PinBarTrendContext(direction, tickSize) &&
                  HasMinimumPinBarFastSlowSeparation(tickSize) &&
                  HasSharplyMovingFastEma(direction, tickSize) &&
                  HasThreeBarPinBarCloseBreakout(direction) &&
                  HasCompactPinBarPriorTrendConfirmation(direction, tickSize) &&
                  projectedLow >= m_FastEMA[0]
                : direction < 0 &&
                  HasDirectional824PinBarTrendContext(direction, tickSize) &&
                  HasMinimumPinBarFastSlowSeparation(tickSize) &&
                  HasSharplyMovingFastEma(direction, tickSize) &&
                  HasThreeBarPinBarCloseBreakout(direction) &&
                  HasCompactPinBarPriorTrendConfirmation(direction, tickSize) &&
                  projectedHigh <= m_FastEMA[0];
        }

        // PB1/PB0 continuations can have a rapidly turning 8 EMA, but their
        // direction must still agree with the 8/24 order and 24-EMA slope.
        // The 50 EMA is intentionally excluded from this PB rule.
        private bool HasDirectional824PinBarTrendContext(int direction,
                                                           double tickSize) {
            return direction > 0
                ? m_FastEMA[0] > m_SlowEMA[0] &&
                  HasPersistentPinBarSlowEmaDirection(1)
                : direction < 0 && m_FastEMA[0] < m_SlowEMA[0] &&
                  HasPersistentPinBarSlowEmaDirection(-1);
        }

        private bool HasPersistentPinBarSlowEmaDirection(int direction) {
            if (Bars.CurrentBar < PinBarSlowEmaPersistenceBars) return false;
            for (int barsBack = 0; barsBack < PinBarSlowEmaPersistenceBars;
                 barsBack++) {
                if (direction > 0 && m_SlowEMA[barsBack] <= m_SlowEMA[barsBack + 1])
                    return false;
                if (direction < 0 && m_SlowEMA[barsBack] >= m_SlowEMA[barsBack + 1])
                    return false;
            }
            return true;
        }

        private bool HasMinimumPinBarFastSlowSeparation(double tickSize) {
            return Math.Abs(m_FastEMA[0] - m_SlowEMA[0]) >=
                   PinBarMinEmaSeparationTicks * tickSize;
        }

        private bool HasSharplyMovingFastEma(int direction, double tickSize) {
            if (Bars.CurrentBar < 3) return false;
            double slope = GetAngle(m_FastEMA[0], m_FastEMA[3], 3, tickSize);
            return direction > 0
                ? slope >= PinBarMinFastEmaSlopeDegrees
                : direction < 0 && slope <= -PinBarMinFastEmaSlopeDegrees;
        }

        private bool HasDirectionalFastEmaSlopeForThreeBars(int direction) {
            if (Bars.CurrentBar < 3 || direction == 0) return false;
            return direction > 0
                ? m_FastEMA[0] > m_FastEMA[1] &&
                  m_FastEMA[1] > m_FastEMA[2] &&
                  m_FastEMA[2] > m_FastEMA[3]
                : m_FastEMA[0] < m_FastEMA[1] &&
                  m_FastEMA[1] < m_FastEMA[2] &&
                  m_FastEMA[2] < m_FastEMA[3];
        }

        private bool HasPinBarPriorBarDirection(int direction) {
            return direction > 0
                ? Bars.Close[1] > Bars.Open[1]
                : direction < 0 && Bars.Close[1] < Bars.Open[1];
        }

        // A completed PB0 is a zero-body directional pin bar: its open and
        // close are both at the completion extreme.  Accept it as the prior
        // compact-PB confirmation, while retaining the strict body-color
        // requirement for every other pin-bar setup.
        private bool HasCompactPinBarPriorTrendConfirmation(int direction,
                                                              double tickSize) {
            return HasPinBarPriorBarDirection(direction) ||
                   IsPriorDirectionalPB0(direction, tickSize);
        }

        private bool IsPriorDirectionalPB0(int direction, double tickSize) {
            double tolerance = tickSize * 0.1;
            double open = RoundToTick(Bars.Open[1], tickSize);
            double high = RoundToTick(Bars.High[1], tickSize);
            double low = RoundToTick(Bars.Low[1], tickSize);
            double close = RoundToTick(Bars.Close[1], tickSize);

            return direction > 0
                ? Math.Abs(open - high) <= tolerance &&
                  Math.Abs(close - high) <= tolerance &&
                  (int)Math.Round((open - low) / tickSize) == GetActivePinBarRangeTicks()
                : direction < 0 &&
                  Math.Abs(open - low) <= tolerance &&
                  Math.Abs(close - low) <= tolerance &&
                  (int)Math.Round((high - open) / tickSize) == GetActivePinBarRangeTicks();
        }

        // PB continuation entries require two completed bars of directional
        // follow-through immediately before the current pin bar.
        private bool HasTwoPriorPinBarTrendCloses(int direction) {
            if (Bars.CurrentBar < 2) return false;
            for (int barsBack = 1; barsBack <= 2; barsBack++) {
                bool closesWithTrend = direction > 0
                    ? Bars.Close[barsBack] > Bars.Open[barsBack]
                    : Bars.Close[barsBack] < Bars.Open[barsBack];
                if (!closesWithTrend) return false;
            }
            return true;
        }

        private bool HasThreeBarPinBarCloseBreakout(int direction) {
            if (Bars.CurrentBar < 3) return false;
            for (int barsBack = 1; barsBack <= 3; barsBack++) {
                if (direction > 0 && Bars.Close[0] <= Bars.Close[barsBack])
                    return false;
                if (direction < 0 && Bars.Close[0] >= Bars.Close[barsBack])
                    return false;
            }
            return true;
        }

        private bool IsPinBarTailOnFastEmaSide(int direction,
                                                 double projectedLow,
                                                 double projectedHigh) {
            return direction > 0
                ? projectedLow >= m_FastEMA[0]
                : direction < 0 && projectedHigh <= m_FastEMA[0];
        }

        private int GetUnarmedPinBarProjectionDirection(double tickSize) {
            if (HasSharplyMovingFastEma(1, tickSize)) return 1;
            if (HasSharplyMovingFastEma(-1, tickSize)) return -1;
            return GetSlowEmaDirection();
        }

        // Keep the live PB projection aligned with the display rule.  The two
        // completed lead-in bars must step in the trade direction; the live
        // PB candidate itself may form its normal rejection tail.
        private bool HasPinBarLeadInStructure(int direction) {
            for (int barsBack = 1; barsBack <= 2; barsBack++) {
                int priorBar = barsBack + 1;
                bool passes = direction > 0
                    ? Bars.Low[barsBack] >= Bars.Low[priorBar] &&
                      Bars.Close[barsBack] > Bars.Open[barsBack] &&
                      Bars.Close[barsBack] > Bars.Close[priorBar]
                    : Bars.High[barsBack] <= Bars.High[priorBar] &&
                      Bars.Close[barsBack] < Bars.Open[barsBack] &&
                      Bars.Close[barsBack] < Bars.Close[priorBar];
                if (!passes)
                    return false;
            }
            return true;
        }

        private bool IsStrongPinBarContinuationValid(int direction,
                                                       double projectedLow,
                                                       double projectedHigh,
                                                       double tickSize) {
            double fastSlope = GetAngle(m_FastEMA[0], m_FastEMA[3], 3, tickSize);
            double slowSlope = GetAngle(m_SlowEMA[0], m_SlowEMA[3], 3, tickSize);
            double separation = Math.Abs(m_FastEMA[0] - m_SlowEMA[0]) / tickSize;
            return direction > 0
                ? Bars.Close[1] > Bars.Open[1] && projectedLow >= m_FastEMA[0] &&
                  separation >= StrongContinuationSeparationTicks &&
                  fastSlope >= StrongContinuationFastSlopeDegrees &&
                  slowSlope >= StrongContinuationSlowSlopeDegrees
                : Bars.Close[1] < Bars.Open[1] && projectedHigh <= m_FastEMA[0] &&
                  separation >= StrongContinuationSeparationTicks &&
                  fastSlope <= -StrongContinuationFastSlopeDegrees &&
                  slowSlope <= -StrongContinuationSlowSlopeDegrees;
        }

        private bool IsPinBarOpenOnCorrectEmaSide(int direction, double tickSize) {
            double open = RoundToTick(Bars.Open[0], tickSize);
            return direction > 0 ? open > m_SlowEMA[0] : open < m_SlowEMA[0];
        }

        private bool HasReachedPinBarTail(int direction, double projectedLow,
                                          double projectedHigh, double tickSize) {
            double tolerance = tickSize * 0.1;
            return direction > 0
                ? Bars.Low[0] <= projectedLow + tolerance
                : Bars.High[0] >= projectedHigh - tolerance;
        }

        private int GetSlowEmaDirection() {
            if (Bars.CurrentBar < 2) return 1;
            return m_SlowEMA[0] >= m_SlowEMA[1] ? 1 : -1;
        }

        private void GetPinBarProjectionPrices(int direction, int tailTicks, int bodyTicks,
                                               double tickSize, out double projectedLow,
                                               out double projectedHigh) {
            double open = RoundToTick(Bars.Open[0], tickSize);
            if (direction > 0) {
                projectedLow = open - (tailTicks * tickSize);
                projectedHigh = open + (bodyTicks * tickSize);
            } else {
                projectedLow = open - (bodyTicks * tickSize);
                projectedHigh = open + (tailTicks * tickSize);
            }
            projectedLow = RoundToTick(projectedLow, tickSize);
            projectedHigh = RoundToTick(projectedHigh, tickSize);
        }

        private void UpdatePinBarFormationState(int direction, double projectedLow,
                                                double projectedHigh, double tickSize) {
            if (m_PinProjectionBroken || m_PinProjectionTailReached) return;

            double tolerance = tickSize * 0.1;
            bool tailTouched = direction > 0
                ? Bars.Low[0] <= projectedLow + tolerance
                : Bars.High[0] >= projectedHigh - tolerance;
            bool bodySideTouched = direction > 0
                ? Bars.High[0] >= projectedHigh - tolerance
                : Bars.Low[0] <= projectedLow + tolerance;

            if (tailTouched && bodySideTouched) {
                // On a completed range bar, the close tells us which boundary
                // was touched last. A valid pin reaches its tail first and
                // finishes at the body-side boundary.
                double bodySidePrice = direction > 0 ? projectedHigh : projectedLow;
                m_PinProjectionTailReached =
                    Math.Abs(Bars.Close[0] - bodySidePrice) <= tolerance;
                m_PinProjectionBroken = !m_PinProjectionTailReached;
            } else if (tailTouched) {
                m_PinProjectionTailReached = true;
            } else if (bodySideTouched) {
                m_PinProjectionBroken = true;
            }
        }

        private bool CanStillFormPinBar(int direction, int tailTicks, int bodyTicks,
                                        double tickSize) {
            double projectedLow;
            double projectedHigh;
            GetPinBarProjectionPrices(direction, tailTicks, bodyTicks, tickSize,
                                       out projectedLow, out projectedHigh);
            return CanStillFormPinBar(projectedLow, projectedHigh, tickSize);
        }

        private bool CanStillFormPinBar(double projectedLow, double projectedHigh,
                                        double tickSize) {
            double tolerance = tickSize * 0.1;
            return Bars.Low[0] >= projectedLow - tolerance &&
                   Bars.High[0] <= projectedHigh + tolerance;
        }

        private double GetConfirmedEntryPrice(double completionPrice, int direction, double tickSize) {
            return RoundToTick(completionPrice +
                (ShiftProjectionRequireOneTickConfirmation ? direction * tickSize : 0), tickSize);
        }

        private bool IsEntryDirectionAllowed(int direction) {
            return direction > 0 ? IsAskChart : direction < 0 && !IsAskChart;
        }

        private void ArmOrUpdateProjectedPinBarEntry(int direction, double projectedLow,
                                                     double projectedHigh, double tickSize) {
            if (!m_AutoEntryArmed || StrategyInfo.MarketPosition != 0 ||
                direction == 0 || !IsEntryDirectionAllowed(direction)) return;

            // EMA Bounce owns the single entry order whenever both setups are
            // available. A pin can only create or update its own pending order.
            if (m_ActiveEntrySetup != EEntrySetup.None &&
                m_ActiveEntrySetup != EEntrySetup.PinBar) return;

            m_ActiveEntrySetup = EEntrySetup.PinBar;
            m_PinBarOrderBar = Bars.CurrentBar;
            m_BuyOrderActive = direction > 0;
            m_SellOrderActive = direction < 0;
            m_StopPrice = GetConfirmedEntryPrice(
                direction > 0 ? projectedHigh : projectedLow, direction, tickSize);
            m_LastSentPrice = 0;
        }

        private void ClearPinBarEntryIfActive() {
            if (m_ActiveEntrySetup == EEntrySetup.PinBar &&
                StrategyInfo.MarketPosition == 0) {
                CancelWorkingEntryOrders();
                ClearPinBarProjectionLines();
                ClearPendingEntry();
                m_PinBarOrderBar = -1;
            }
        }

        private void UpdateEmaBounceProjection(double tickSize, int currentPosition) {
            if (m_FourTickPinBarMode || !Enable24EMABounceTrading || currentPosition != 0 ||
                m_ShiftProjectionActive || Bars.CurrentBar < 10 ||
                GetActiveRangeTicks(tickSize) <= 0) {
                ClearEmaBounceProjectionLines();
                ClearEmaBounceEntryIfActive();
                return;
            }

            m_EmaBounceProjectionBar = Bars.CurrentBar;
            m_EmaBounceProjectionDirection = IsAskChart ? 1 : -1;
            double projectedLow;
            double projectedHigh;
            // Re-evaluate every update. An earlier qualifying slope cannot
            // keep an entry alive after the indicator rules cease to pass.
            if (!IsEntryDirectionAllowed(m_EmaBounceProjectionDirection) ||
                !TryGetEmaBounceProjectionPrices(m_EmaBounceProjectionDirection,
                    tickSize, out projectedLow, out projectedHigh)) {
                ClearEmaBounceProjectionLines();
                ClearEmaBounceEntryIfActive();
                return;
            }

            bool emaBoundaryReached = HasReachedEmaBounceBoundary(
                m_EmaBounceProjectionDirection, projectedLow, projectedHigh, tickSize);
            double tailPrice = m_EmaBounceProjectionDirection > 0
                ? projectedLow
                : projectedHigh;
            double completionPrice = m_EmaBounceProjectionDirection > 0
                ? projectedHigh
                : projectedLow;
            double entryPrice = RoundToTick(completionPrice, tickSize);
            UpdateEmaBounceTailLine(tailPrice);
            UpdateEmaBounceCompletionLine(completionPrice,
                                          emaBoundaryReached);
            UpdateEmaBounceProjectionLabel(completionPrice,
                                           m_EmaBounceProjectionDirection,
                                           emaBoundaryReached);
            UpdateEmaBounceExitProjectionLines(entryPrice,
                                               m_EmaBounceProjectionDirection,
                                               tickSize);

            // As with pin bars, retain the possible entry price for choosing
            // which projection to display.  The validity flag below remains
            // the gate for actual order staging.
            m_EmaEntryCandidateDirection = m_EmaBounceProjectionDirection;
            m_EmaEntryCandidatePrice = entryPrice;

            // A displayed projection is only a possible bounce.  Do not put a
            // native stop order on the chart until price has actually reached
            // the EMA-side boundary of that projected range bar.  This is the
            // same gate used by pin bars: show the setup first, stage the
            // entry only after its required boundary has been touched.
            if (!emaBoundaryReached) {
                ClearEmaBounceEntryIfActive();
                return;
            }

            m_EmaEntryCandidateValid = true;
        }

        private bool HasReachedEmaBounceBoundary(int direction, double projectedLow,
                                                  double projectedHigh, double tickSize) {
            double close = direction > 0 ? projectedHigh : projectedLow;
            double slowAtCompletion = m_SlowEMA[1] + (2.0 / 25.0) *
                (close - m_SlowEMA[1]);
            double tolerance = Ema24TouchToleranceTicks * tickSize;
            // Actual price must have reached the same one-tick contact zone
            // that the indicator will use at the projected completion.
            return Bars.Low[0] <= slowAtCompletion + tolerance &&
                   Bars.High[0] >= slowAtCompletion - tolerance;
        }

        private int Evaluate24EmaBounceCompletion(double low, double high,
                                                   double close, double tickSize) {
            if (Bars.CurrentBar < 10 || tickSize <= 0) return 0;
            for (int back = 1; back < 10; back++) {
                m_Ema24RuleFast[back] = m_FastEMA[back];
                m_Ema24RuleSlow[back] = m_SlowEMA[back];
            }
            // Close-based XAverage values at the proposed range-bar finish.
            // Use the prior completed EMA, never advance the live EMA twice.
            m_Ema24RuleFast[0] = m_FastEMA[1] + (2.0 / 9.0) *
                (close - m_FastEMA[1]);
            m_Ema24RuleSlow[0] = m_SlowEMA[1] + (2.0 / 25.0) *
                (close - m_SlowEMA[1]);
            return Range24BounceRules.Evaluate(m_Ema24RuleFast, m_Ema24RuleSlow,
                tickSize, Bars.Open[0], low, high, close);
        }

        // Live counterpart of RangeEMA8Bounce: project the range bar that
        // could finish as a qualifying 8 EMA bounce, then stage its breakout
        // only after the projected tail has actually been reached.
        private void UpdateEma8BounceProjection(double tickSize, int currentPosition) {
            if (m_FourTickPinBarMode || !Enable8EMABounceTrading || currentPosition != 0 ||
                m_ShiftProjectionActive || GetActiveRangeTicks(tickSize) <= 0) {
                ClearEma8BounceProjectionLines();
                return;
            }

            if (m_Ema8BounceProjectionBar != Bars.CurrentBar) {
                m_Ema8BounceProjectionBar = Bars.CurrentBar;
                m_Ema8BounceProjectionDirection = 0;
                m_Ema8BounceProjectionBroken = false;
            }
            if (m_Ema8BounceProjectionBroken) {
                ClearEma8BounceProjectionLines();
                return;
            }

            // Keep the already-qualified context for this live range bar.
            // The projection price is still calculated afresh below, so it
            // advances as the bar makes a new high or low.
            if (m_Ema8BounceProjectionDirection == 0)
                m_Ema8BounceProjectionDirection = GetEma8BounceDirection(tickSize);
            int direction = m_Ema8BounceProjectionDirection;
            if (direction == 0 || !IsEntryDirectionAllowed(direction) ||
                !HasEma8BounceDirectionStillOrdered(direction)) {
                m_Ema8BounceProjectionBroken = direction != 0;
                ClearEma8BounceProjectionLines();
                return;
            }
            double projectedLow, projectedHigh;
            if (!TryGetEma8BounceProjectionPrices(direction, tickSize,
                                                    out projectedLow, out projectedHigh)) {
                m_Ema8BounceProjectionBroken = true;
                ClearEma8BounceProjectionLines();
                return;
            }
            bool tailReached = direction > 0
                ? Bars.Low[0] <= projectedLow + tickSize * 0.1
                : Bars.High[0] >= projectedHigh - tickSize * 0.1;
            bool completedPullbackGate = HasTwoBarCounterTrendEma8Pullback(direction);
            double tail = direction > 0 ? projectedLow : projectedHigh;
            double completion = direction > 0 ? projectedHigh : projectedLow;
            // A forming 8-EMA bounce is already a competing chart setup.
            // Keep its possible completion in the display arbitration before
            // the tail is reached; only the Valid flag below controls whether
            // it may replace the working entry order.
            m_Ema8EntryCandidateDirection = direction;
            m_Ema8EntryCandidatePrice = RoundToTick(completion, tickSize);
            UpdateEma8BounceLine(ref m_Ema8BounceTailLine, tail, Color.Gray,
                                  ETLStyle.ToolDashed, 1);
            UpdateEma8BounceLine(ref m_Ema8BounceCompletionLine, completion,
                                  tailReached && completedPullbackGate
                                      ? Color.MediumSeaGreen : Color.Gray,
                                  ETLStyle.ToolSolid, 2);
            UpdateEma8BounceLabel(completion, direction,
                                  tailReached && completedPullbackGate);
            if (!tailReached || !completedPullbackGate) return;
            m_Ema8EntryCandidateValid = true;
        }

        private bool HasEma8BounceDirectionStillOrdered(int direction) {
            return direction > 0 ? m_FastEMA[0] > m_SlowEMA[0]
                                 : direction < 0 && m_FastEMA[0] < m_SlowEMA[0];
        }

        private int GetEma8BounceDirection(double tickSize) {
            if (Bars.CurrentBar < 9) return 0;
            int direction = m_FastEMA[0] > m_SlowEMA[0] ? 1 :
                            m_FastEMA[0] < m_SlowEMA[0] ? -1 : 0;
            if (direction == 0 || Math.Abs(m_FastEMA[0] - m_SlowEMA[0]) / tickSize < Ema8MinSeparationTicks)
                return 0;
            if (!HasRequiredEmaFanOrStrong8To50Separation(direction, tickSize))
                return 0;
            // APMA requires two countertrend bars immediately preceded by two
            // trend-color bars; no one-bar rejection exception is allowed.
            if (!HasTwoBarCounterTrendEma8Pullback(direction))
                return 0;
            double fastBest = GetBestDirectionalEmaSlope(m_FastEMA, direction, tickSize);
            double slowBest = GetBestDirectionalEmaSlope(m_SlowEMA, direction, tickSize);
            bool slopes = direction > 0
                ? fastBest >= Ema8MinFastSlopeDegrees && slowBest >= Ema8MinSlowSlopeDegrees
                : fastBest <= -Ema8MinFastSlopeDegrees && slowBest <= -Ema8MinSlowSlopeDegrees;
            return slopes ? direction : 0;
        }

        private double GetBestDirectionalEmaSlope(XAverage ema, int direction, double tickSize) {
            double best = direction > 0 ? Double.NegativeInfinity : Double.PositiveInfinity;
            for (int barsBack = 0; barsBack <= 6; barsBack++) {
                double angle = GetAngle(ema[barsBack], ema[barsBack + 3], 3, tickSize);
                best = direction > 0 ? Math.Max(best, angle) : Math.Min(best, angle);
            }
            return best;
        }

        private double GetBestPriorDirectionalEmaSlope(XAverage ema, int direction,
                                                        double tickSize) {
            double best = direction > 0 ? Double.NegativeInfinity : Double.PositiveInfinity;
            for (int barsBack = 1; barsBack <= 6; barsBack++) {
                double angle = GetAngle(ema[barsBack], ema[barsBack + 3], 3, tickSize);
                best = direction > 0 ? Math.Max(best, angle) : Math.Min(best, angle);
            }
            return best;
        }

        private bool TryGetEma8BounceProjectionPrices(int direction, double tickSize,
                                                        out double projectedLow, out double projectedHigh) {
            double range = GetActiveRangeTicks(tickSize) * tickSize;
            double ema = m_FastEMA[0];
            double localReference = direction > 0 ? Math.Min(Bars.Low[1], Bars.Low[2]) :
                                                    Math.Max(Bars.High[1], Bars.High[2]);
            projectedLow = projectedHigh = 0;
            if (direction > 0) {
                double maximumPenetration = Ema8MaxPenetrationTicks +
                    Ema8PenetrationRoundingAllowanceTicks - 0.000001;
                // Two counter-trend bars are now mandatory, so either a
                // shallow touch or a normal penetration may complete setup.
                double minimumPenetration = 0;
                double lower = Math.Max(Bars.High[0] - range,
                                        ema - maximumPenetration * tickSize);
                double upper = Math.Min(Bars.Low[0],
                                        ema - minimumPenetration * tickSize);
                upper = Math.Min(upper, localReference - Ema8MinLocalDisplacementTicks * tickSize);
                if (lower > upper) return false;
                projectedLow = RoundDownToTick(upper, tickSize);
                projectedHigh = projectedLow + range;
                return projectedHigh >= Bars.Open[0] && projectedHigh >= ema;
            }
            double minimumPenetrationShort = 0;
            double maximumPenetrationShort = Ema8MaxPenetrationTicks +
                Ema8PenetrationRoundingAllowanceTicks - 0.000001;
            double highLower = Math.Max(Bars.High[0], ema + minimumPenetrationShort * tickSize);
            highLower = Math.Max(highLower, localReference + Ema8MinLocalDisplacementTicks * tickSize);
            double highUpper = Math.Min(Bars.Low[0] + range,
                                        ema + maximumPenetrationShort * tickSize);
            if (highLower > highUpper) return false;
            projectedHigh = RoundUpToTick(highLower, tickSize);
            projectedLow = projectedHigh - range;
            return projectedLow <= Bars.Open[0] && projectedLow <= ema;
        }

        private bool HasTwoBarCounterTrendEma8Pullback(int direction) {
            return direction > 0
                ? Bars.Close[1] < Bars.Open[1] && Bars.Close[2] < Bars.Open[2] &&
                  Bars.Close[3] > Bars.Open[3] && Bars.Close[4] > Bars.Open[4]
                : direction < 0 && Bars.Close[1] > Bars.Open[1] &&
                  Bars.Close[2] > Bars.Open[2] && Bars.Close[3] < Bars.Open[3] &&
                  Bars.Close[4] < Bars.Open[4];
        }

        private bool HasStrongOneBarEma8RejectionContext(int direction,
                                                           double tickSize) {
            if (Bars.CurrentBar < 1) return false;
            bool priorCounterTrend = direction > 0
                ? Bars.Close[1] < Bars.Open[1]
                : direction < 0 && Bars.Close[1] > Bars.Open[1];
            if (!priorCounterTrend || !HasRequiredEmaFan(direction, tickSize))
                return false;

            double fastSlope = GetBestDirectionalEmaSlope(m_FastEMA, direction, tickSize);
            double slowSlope = GetBestDirectionalEmaSlope(m_SlowEMA, direction, tickSize);
            double trendSlope = GetBestDirectionalEmaSlope(m_ProfileEMA, direction, tickSize);
            return direction > 0
                ? fastSlope >= Ema8StrongOneBarFastSlopeDegrees &&
                  slowSlope >= Ema8StrongOneBarSlowSlopeDegrees &&
                  trendSlope >= Ema8StrongOneBarTrendSlopeDegrees
                : fastSlope <= -Ema8StrongOneBarFastSlopeDegrees &&
                  slowSlope <= -Ema8StrongOneBarSlowSlopeDegrees &&
                  trendSlope <= -Ema8StrongOneBarTrendSlopeDegrees;
        }

        private bool HasStrongOneBarEma8Rejection(int direction, double tickSize) {
            if (!HasStrongOneBarEma8RejectionContext(direction, tickSize)) return false;
            double priorRange = Math.Abs(Bars.High[1] - Bars.Low[1]);
            double recovery = direction > 0 ? Bars.Close[0] - Bars.Low[0] :
                              direction < 0 ? Bars.High[0] - Bars.Close[0] : 0;
            return priorRange > 0 && recovery + tickSize * 0.1 >=
                   priorRange * Ema8StrongOneBarRecoveryFraction;
        }

        private void UpdateEma8BounceLine(ref ITrendLineObject line, double price, Color color,
                                          ETLStyle style, int size) {
            ChartPoint begin = new ChartPoint(Bars.Time[0], price);
            ChartPoint end = new ChartPoint(Bars.Time[0].AddMinutes(5), price);
            if (line == null) line = DrwTrendLine.Create(begin, end);
            if (line == null) return;
            line.Begin = begin; line.End = end; line.ExtRight = true;
            line.Color = color; line.Style = style; line.Size = size;
        }

        private void UpdateEma8BounceLabel(double price, int direction, bool active) {
            ChartPoint point = new ChartPoint(Bars.Time[0], price);
            if (m_Ema8BounceLabel == null) { m_Ema8BounceLabel = DrwText.Create(point, "8E"); m_Ema8BounceLabel.Size = 9; m_Ema8BounceLabel.HStyle = ETextStyleH.Center; }
            m_Ema8BounceLabel.Location = point; m_Ema8BounceLabel.Text = "8E";
            m_Ema8BounceLabel.Color = active ? Color.MediumSeaGreen : Color.Gray;
            m_Ema8BounceLabel.VStyle = direction > 0 ? ETextStyleV.Above : ETextStyleV.Below;
        }

        private void ClearEma8BounceProjectionLines() {
            if (m_Ema8BounceTailLine != null) { m_Ema8BounceTailLine.Delete(); m_Ema8BounceTailLine = null; }
            if (m_Ema8BounceCompletionLine != null) { m_Ema8BounceCompletionLine.Delete(); m_Ema8BounceCompletionLine = null; }
            if (m_Ema8BounceLabel != null) { m_Ema8BounceLabel.Delete(); m_Ema8BounceLabel = null; }
        }

        private void ResetEma8BounceProjection() {
            m_Ema8BounceProjectionBar = -1;
            m_Ema8BounceProjectionDirection = 0;
            m_Ema8BounceProjectionBroken = false;
        }

        // BEGIN EMA24 INDICATOR RULES
        // Kept identical to RangeEMA24Bounce's engine for standalone study imports.
        // Arrays run newest to oldest. All inputs must describe completed bars.
        internal static class Range24BounceRules
        {
            public static int Evaluate(double[] fast, double[] slow, double tickSize,
                                       double open, double low, double high,
                                       double close)
            {
                if (tickSize <= 0 || fast.Length < 10 || slow.Length < 8) return 0;
                bool bullishFastSlope = false, bearishFastSlope = false;
                double slowAverage = 0, separationAverage = 0;
                double currentFastSlope = 0;
                for (int back = 0; back < 7; back++)
                {
                    double fastSlope = Math.Atan2(fast[back] - fast[back + 3],
                        3 * tickSize) * 180.0 / Math.PI;
                    if (back == 0) currentFastSlope = fastSlope;
                    bullishFastSlope |= fastSlope >= 18;
                    bearishFastSlope |= fastSlope <= -18;
                    if (back < 5)
                    {
                        slowAverage += Math.Atan2(slow[back] - slow[back + 3],
                            3 * tickSize) * 180.0 / Math.PI;
                        separationAverage += Math.Abs(fast[back] - slow[back]) / tickSize;
                    }
                }
                slowAverage /= 5;
                separationAverage /= 5;
                // Only a current fast slope in the signal direction permits
                // a smaller average gap; historical strength alone does not.
                bool strongCurrentFastSlope = fast[0] > slow[0]
                    ? currentFastSlope >= 20 : currentFastSlope <= -20;
                double minimumSeparation = strongCurrentFastSlope ? 2 : 3;
                // One minimum price increment of tolerance outside the bar range.
                if (separationAverage < minimumSeparation || low > slow[0] + tickSize ||
                    high < slow[0] - tickSize)
                    return 0;

                // EMA conditions establish the trend; touch and a matching body
                // closing on the trend side identify the bounce, with no prior-bar gate.
                if (fast[0] > slow[0] && bullishFastSlope && slowAverage >= 20 &&
                    close > slow[0] && close > open)
                    return 1;
                if (fast[0] < slow[0] && bearishFastSlope && slowAverage <= -20 &&
                    close < slow[0] && close < open)
                    return -1;
                return 0;
            }
        }
        // END EMA24 INDICATOR RULES

        // Legacy PB and 8-EMA entries use a properly fanned EMA
        // stack. The 8/24 and 24/50 gaps must each span at least half a bar
        // (2.5 ticks on 5-tick bars; 4 ticks on 8-tick bars).
        private bool HasRequiredEmaFan(int direction, double tickSize) {
            double minimumGap = GetActiveRangeTicks(tickSize) * 0.5;
            return direction > 0
                ? m_FastEMA[0] > m_SlowEMA[0] &&
                  m_SlowEMA[0] > m_ProfileEMA[0] &&
                  (m_FastEMA[0] - m_SlowEMA[0]) / tickSize >= minimumGap &&
                  (m_SlowEMA[0] - m_ProfileEMA[0]) / tickSize >= minimumGap
                : direction < 0 && m_FastEMA[0] < m_SlowEMA[0] &&
                  m_SlowEMA[0] < m_ProfileEMA[0] &&
                  (m_SlowEMA[0] - m_FastEMA[0]) / tickSize >= minimumGap &&
                  (m_ProfileEMA[0] - m_SlowEMA[0]) / tickSize >= minimumGap;
        }

        // An exceptionally strong 8-EMA leg can be traded even while the
        // 24/50 pair has not yet fanned. Preserve directional ordering and
        // the 8/24 half-bar gap, then allow an 8E bounce once the 8-to-50
        // distance spans two complete range bars.
        private bool HasRequiredEmaFanOrStrong8To50Separation(int direction,
                                                                double tickSize) {
            if (HasRequiredEmaFan(direction, tickSize)) return true;
            double minimumGap = GetActiveRangeTicks(tickSize) * 0.5;
            double strongDistance = GetActiveRangeTicks(tickSize) * 2.0;
            return direction > 0
                ? m_FastEMA[0] > m_SlowEMA[0] && m_SlowEMA[0] > m_ProfileEMA[0] &&
                  (m_FastEMA[0] - m_SlowEMA[0]) / tickSize >= minimumGap &&
                  (m_FastEMA[0] - m_ProfileEMA[0]) / tickSize >= strongDistance
                : direction < 0 && m_FastEMA[0] < m_SlowEMA[0] &&
                  m_SlowEMA[0] < m_ProfileEMA[0] &&
                  (m_SlowEMA[0] - m_FastEMA[0]) / tickSize >= minimumGap &&
                  (m_ProfileEMA[0] - m_FastEMA[0]) / tickSize >= strongDistance;
        }

        // Legacy profile gate. A profile must hold
        // through four consecutive bars and must not be compressing as it does
        // when a formerly directional market transitions into congestion.
        private int GetTradeProfileDirection(double tickSize) {
            return GetTradeProfileDirectionAt(0, tickSize);
        }

        // A 24-EMA bounce is a pullback in an established slower trend. The
        // fast 8 EMA can legitimately curl against that trend while price
        // tests the 24, so this version deliberately requires only the 24
        // and 50 EMA slopes in addition to the normal alignment and spread.
        private int Get24EmaTradeProfileDirection(double tickSize) {
            double fast = m_FastEMA[0];
            double slow = m_SlowEMA[0];
            double trend = m_ProfileEMA[0];
            int direction = fast > slow && slow > trend ? 1 :
                            fast < slow && slow < trend ? -1 : 0;
            if (direction == 0) return 0;
            double fastSlow = Math.Abs(fast - slow) / tickSize;
            double slowTrend = Math.Abs(slow - trend) / tickSize;
            double fastTrend = Math.Abs(fast - trend) / tickSize;
            if (fastSlow < ProfileMinFastSlowSeparationTicks ||
                slowTrend < ProfileMinSlowTrendSeparationTicks ||
                fastTrend < ProfileMinFastTrendSeparationTicks)
                return 0;
            double slowSlope = GetBestPriorDirectionalEmaSlope(m_SlowEMA, direction,
                                                                 tickSize);
            double trendSlope = GetAngle(m_ProfileEMA[0],
                                         m_ProfileEMA[ProfileSlopeBars],
                                         ProfileSlopeBars, tickSize);
            return direction > 0
                ? slowSlope >= ProfileMinSlowSlopeDegrees &&
                  trendSlope >= ProfileMinTrendSlopeDegrees ? 1 : 0
                : slowSlope <= -ProfileMinSlowSlopeDegrees &&
                  trendSlope <= -ProfileMinTrendSlopeDegrees ? -1 : 0;
        }

        private int GetTradeProfileDirectionAt(int barsBack, double tickSize) {
            double fast = m_FastEMA[barsBack];
            double slow = m_SlowEMA[barsBack];
            double trend = m_ProfileEMA[barsBack];
            int direction = fast > slow && slow > trend ? 1 :
                            fast < slow && slow < trend ? -1 : 0;
            if (direction == 0) return 0;

            double fastSlowSeparation = Math.Abs(fast - slow) / tickSize;
            double slowTrendSeparation = Math.Abs(slow - trend) / tickSize;
            double fastTrendSeparation = Math.Abs(fast - trend) / tickSize;
            if (fastSlowSeparation < ProfileMinFastSlowSeparationTicks ||
                slowTrendSeparation < ProfileMinSlowTrendSeparationTicks ||
                fastTrendSeparation < ProfileMinFastTrendSeparationTicks)
                return 0;

            double fastSlope = GetAngle(m_FastEMA[barsBack],
                                        m_FastEMA[barsBack + ProfileSlopeBars],
                                        ProfileSlopeBars, tickSize);
            double slowSlope = GetAngle(m_SlowEMA[barsBack],
                                        m_SlowEMA[barsBack + ProfileSlopeBars],
                                        ProfileSlopeBars, tickSize);
            double trendSlope = GetAngle(m_ProfileEMA[barsBack],
                                         m_ProfileEMA[barsBack + ProfileSlopeBars],
                                         ProfileSlopeBars, tickSize);
            if (direction > 0)
                return fastSlope >= ProfileMinFastSlopeDegrees &&
                       slowSlope >= ProfileMinSlowSlopeDegrees &&
                       trendSlope >= ProfileMinTrendSlopeDegrees ? 1 : 0;
            return fastSlope <= -ProfileMinFastSlopeDegrees &&
                   slowSlope <= -ProfileMinSlowSlopeDegrees &&
                   trendSlope <= -ProfileMinTrendSlopeDegrees ? -1 : 0;
        }

        private void ResetAutomaticEntryCandidates() {
            m_PinEntryCandidateValid = false;
            m_PinEntryCandidateDirection = 0;
            m_PinEntryCandidatePrice = 0;
            m_PinEntryCandidateBodyTicks = 0;
            m_EmaEntryCandidateValid = false;
            m_EmaEntryCandidateDirection = 0;
            m_EmaEntryCandidatePrice = 0;
            m_Ema8EntryCandidateValid = false;
            m_Ema8EntryCandidateDirection = 0;
            m_Ema8EntryCandidatePrice = 0;
        }

        private void ReconcileAutomaticEntryCandidates(double tickSize,
                                                        int currentPosition) {
            ApplyProjectionDisplayPriority();
            if (currentPosition != 0 || !m_AutoEntryArmed ||
                m_ShiftProjectionActive ||
                m_ActiveEntrySetup == EEntrySetup.ShiftProjection) return;

            EEntrySetup selectedSetup = EEntrySetup.None;
            int selectedDirection = 0;
            double selectedPrice = 0;
            // Use the same nearest-target rule for execution as for the
            // drawing.  Earlier code gave 8-EMA setups absolute priority,
            // which could leave a farther stop working while a nearer valid
            // setup was displayed.
            SelectCloserEntryCandidate(m_Ema8EntryCandidateValid,
                                       EEntrySetup.Ema8Bounce,
                                       m_Ema8EntryCandidateDirection,
                                       m_Ema8EntryCandidatePrice,
                                       ref selectedSetup, ref selectedDirection,
                                       ref selectedPrice);
            SelectCloserEntryCandidate(m_EmaEntryCandidateValid,
                                       EEntrySetup.Ema24Bounce,
                                       m_EmaEntryCandidateDirection,
                                       m_EmaEntryCandidatePrice,
                                       ref selectedSetup, ref selectedDirection,
                                       ref selectedPrice);
            SelectCloserEntryCandidate(m_PinEntryCandidateValid,
                                       EEntrySetup.PinBar,
                                       m_PinEntryCandidateDirection,
                                       m_PinEntryCandidatePrice,
                                       ref selectedSetup, ref selectedDirection,
                                       ref selectedPrice);

            if (selectedSetup == EEntrySetup.None) {
                if (m_ActiveEntrySetup == EEntrySetup.PinBar ||
                    m_ActiveEntrySetup == EEntrySetup.Ema24Bounce ||
                    m_ActiveEntrySetup == EEntrySetup.Ema8Bounce) {
                    CancelWorkingEntryOrders();
                    ClearPendingEntry();
                }
                return;
            }

            if (!IsEntryDirectionAllowed(selectedDirection)) {
                if (m_ActiveEntrySetup == EEntrySetup.PinBar ||
                    m_ActiveEntrySetup == EEntrySetup.Ema24Bounce ||
                    m_ActiveEntrySetup == EEntrySetup.Ema8Bounce) {
                    CancelWorkingEntryOrders();
                    ClearPendingEntry();
                }
                return;
            }

            bool setupChanged = m_ActiveEntrySetup != EEntrySetup.None &&
                                m_ActiveEntrySetup != selectedSetup;
            bool directionChanged = (m_BuyOrderActive && selectedDirection < 0) ||
                                    (m_SellOrderActive && selectedDirection > 0);
            if (setupChanged || directionChanged) {
                CancelWorkingEntryOrders();
                ClearPendingEntry();
            }

            m_ActiveEntrySetup = selectedSetup;
            m_BuyOrderActive = selectedDirection > 0;
            m_SellOrderActive = selectedDirection < 0;
            m_StopPrice = selectedPrice;
            m_LastSentPrice = 0;
            if (selectedSetup == EEntrySetup.PinBar)
            {
                m_PinBarOrderBar = Bars.CurrentBar;
            }
            else if (selectedSetup == EEntrySetup.Ema24Bounce) {
                m_EmaBounceOrderBar = Bars.CurrentBar;
            } else {
                m_Ema8BounceOrderBar = Bars.CurrentBar;
            }
        }

        private void SelectCloserEntryCandidate(bool candidateValid,
                                                EEntrySetup candidateSetup,
                                                int candidateDirection,
                                                double candidatePrice,
                                                ref EEntrySetup selectedSetup,
                                                ref int selectedDirection,
                                                ref double selectedPrice) {
            if (!candidateValid || candidateDirection == 0 || candidatePrice <= 0)
                return;
            if (selectedSetup == EEntrySetup.None ||
                Math.Abs(candidatePrice - Bars.Close[0]) <
                Math.Abs(selectedPrice - Bars.Close[0])) {
                selectedSetup = candidateSetup;
                selectedDirection = candidateDirection;
                selectedPrice = candidatePrice;
            }
        }

        // Each recognizer evaluates independently, but only one live setup
        // should occupy the chart. Keep the completion/target that is nearest
        // to the current price; the others remain evaluated and can take over
        // immediately if their target becomes closer or the winner fails.
        private void ApplyProjectionDisplayPriority() {
            EEntrySetup visibleSetup = EEntrySetup.None;
            double visiblePrice = 0;
            int projectedSetupCount = 0;

            SelectCloserProjection(m_PinEntryCandidateDirection,
                                    m_PinEntryCandidatePrice,
                                    EEntrySetup.PinBar, ref projectedSetupCount,
                                    ref visibleSetup, ref visiblePrice);
            SelectCloserProjection(m_EmaEntryCandidateDirection,
                                    m_EmaEntryCandidatePrice,
                                    EEntrySetup.Ema24Bounce, ref projectedSetupCount,
                                    ref visibleSetup, ref visiblePrice);
            SelectCloserProjection(m_Ema8EntryCandidateDirection,
                                    m_Ema8EntryCandidatePrice,
                                    EEntrySetup.Ema8Bounce, ref projectedSetupCount,
                                    ref visibleSetup, ref visiblePrice);

            // Do not suppress a single tentative projection: it is the early
            // PB line that must remain visible while the bar can still form.
            if (projectedSetupCount < 2) return;

            if (visibleSetup != EEntrySetup.PinBar)
                ClearPinBarProjectionLines();
            if (visibleSetup != EEntrySetup.Ema24Bounce)
                ClearEmaBounceProjectionLines();
            if (visibleSetup != EEntrySetup.Ema8Bounce)
                ClearEma8BounceProjectionLines();
        }

        private void SelectCloserProjection(int candidateDirection,
                                             double candidatePrice,
                                             EEntrySetup candidateSetup,
                                             ref int projectedSetupCount,
                                             ref EEntrySetup visibleSetup,
                                             ref double visiblePrice) {
            if (candidateDirection == 0 || candidatePrice <= 0) return;
            projectedSetupCount++;
            if (visibleSetup == EEntrySetup.None ||
                Math.Abs(candidatePrice - Bars.Close[0]) <
                Math.Abs(visiblePrice - Bars.Close[0])) {
                visibleSetup = candidateSetup;
                visiblePrice = candidatePrice;
            }
        }

        private bool TryGetEmaBounceProjectionPrices(int direction, double tickSize,
                                                      out double projectedLow,
                                                      out double projectedHigh) {
            double range = GetActiveRangeTicks(tickSize) * tickSize;
            double roundingTolerance = tickSize * 0.1;
            double nearTouchAllowance = Ema24TouchToleranceTicks * tickSize;
            projectedLow = projectedHigh = 0;
            if (direction == 0 || range <= 0 || tickSize <= 0 ||
                Bars.CurrentBar < 10) return false;
            // Solve the touch boundary using the 24 EMA at the proposed
            // close (high for buys, low for sells), including its close update.
            double alpha = 2.0 / 25.0;
            double touchOffset = (alpha * range + nearTouchAllowance) / (1 - alpha);

            if (direction > 0) {
                double projectedTouchLow = m_SlowEMA[1] + touchOffset;
                double lowestPossibleLow = Bars.High[0] - range;
                double highestPossibleLow = Math.Min(Bars.Low[0],
                                                      projectedTouchLow);
                if (lowestPossibleLow > highestPossibleLow + roundingTolerance) return false;
                projectedLow = RoundDownToTick(highestPossibleLow, tickSize);
                if (projectedLow < lowestPossibleLow - roundingTolerance) return false;
                projectedHigh = projectedLow + range;
            } else {
                // Bearish mirror: accept a high-side rejection within the
                // same near-touch allowance below the live 24 EMA.
                double projectedTouchHigh = m_SlowEMA[1] - touchOffset;
                double lowestPossibleHigh = Math.Max(Bars.High[0],
                                                      projectedTouchHigh);
                double highestPossibleHigh = Bars.Low[0] + range;
                if (lowestPossibleHigh > highestPossibleHigh + roundingTolerance) return false;
                projectedHigh = RoundUpToTick(lowestPossibleHigh, tickSize);
                if (projectedHigh > highestPossibleHigh + roundingTolerance) return false;
                projectedLow = projectedHigh - range;
            }

            projectedLow = RoundToTick(projectedLow, tickSize);
            projectedHigh = RoundToTick(projectedHigh, tickSize);
            double close = direction > 0 ? projectedHigh : projectedLow;
            return Evaluate24EmaBounceCompletion(projectedLow, projectedHigh,
                close, tickSize) == direction;
        }

        private void ArmOrUpdateProjectedEmaBounceEntry(int direction,
                                                        double projectedLow,
                                                        double projectedHigh,
                                                        double tickSize) {
            if (!m_AutoEntryArmed || StrategyInfo.MarketPosition != 0 ||
                direction == 0 || !IsEntryDirectionAllowed(direction)) return;

            // The strategy owns one pending entry at a time. An EMA bounce has
            // priority, so it replaces a still-working pin-bar entry; a current
            // position was already rejected above and therefore cannot receive
            // another entry order.
            if (m_ActiveEntrySetup == EEntrySetup.PinBar) {
                ClearPendingEntry();
                m_PinBarOrderBar = -1;
            } else if (m_ActiveEntrySetup != EEntrySetup.None &&
                       m_ActiveEntrySetup != EEntrySetup.Ema24Bounce)
                return;

            m_ActiveEntrySetup = EEntrySetup.Ema24Bounce;
            m_EmaBounceOrderBar = Bars.CurrentBar;
            m_BuyOrderActive = direction > 0;
            m_SellOrderActive = direction < 0;
            double completionPrice = direction > 0 ? projectedHigh : projectedLow;
            m_StopPrice = RoundToTick(completionPrice, tickSize);
            m_LastSentPrice = 0;
        }

        private void ClearEmaBounceEntryIfActive() {
            if (m_ActiveEntrySetup == EEntrySetup.Ema24Bounce &&
                StrategyInfo.MarketPosition == 0) {
                CancelWorkingEntryOrders();
                ClearPendingEntry();
                m_EmaBounceOrderBar = -1;
            }
        }

        private void UpdateEmaBounceExitProjectionLines(double entryPrice,
                                                        int direction, double tickSize) {
            double stopPrice = RoundToTick(entryPrice - direction *
                GetProtectiveStopLossTicks(tickSize) * tickSize, tickSize);
            UpdateEmaBounceLine(ref m_EmaBounceStopLine, stopPrice,
                                Color.Gray, ETLStyle.ToolDashed, 1);
            // EMA entries use the F4 profit mode, not the pin/manual session
            // target. LET RUN has no fixed profit price to preview.
            if (UseOppositeColorExitForProfits) {
                if (m_EmaBounceTargetLine != null) {
                    m_EmaBounceTargetLine.Delete();
                    m_EmaBounceTargetLine = null;
                }
                return;
            }
            double targetPrice = RoundToTick(entryPrice + direction *
                OneBarProfitTargetTicks * tickSize, tickSize);
            UpdateEmaBounceLine(ref m_EmaBounceTargetLine, targetPrice,
                                Color.Gray, ETLStyle.ToolDashed, 1);
        }

        private void UpdateEmaBounceTailLine(double price) {
            UpdateEmaBounceLine(ref m_EmaBounceTailLine, price, Color.Gray,
                                ETLStyle.ToolDashed, 1);
        }

        private void UpdateEmaBounceCompletionLine(double price, bool active) {
            Color color = active ? Color.DarkViolet : Color.Gray;
            UpdateEmaBounceLine(ref m_EmaBounceCompletionLine, price, color,
                                ETLStyle.ToolSolid, 2);
        }

        private void UpdateEmaBounceLine(ref ITrendLineObject line, double price,
                                         Color color, ETLStyle style, int size) {
            ChartPoint begin = new ChartPoint(Bars.Time[0], price);
            ChartPoint end = new ChartPoint(Bars.Time[0].AddMinutes(5), price);
            if (line == null) {
                line = DrwTrendLine.Create(begin, end);
                if (line == null) return;
            } else {
                line.Begin = begin;
                line.End = end;
            }
            line.ExtRight = true;
            line.Color = color;
            line.Style = style;
            line.Size = size;
        }

        private void UpdateEmaBounceProjectionLabel(double price, int direction,
                                                    bool active) {
            // Anchor on the live bar and align into the chart. A future-time
            // anchor can fall outside the visible pane until the user expands it.
            ChartPoint point = new ChartPoint(Bars.Time[0], price);
            if (m_EmaBounceLabel == null) {
                m_EmaBounceLabel = DrwText.Create(point, "24E");
                m_EmaBounceLabel.Size = 9;
                m_EmaBounceLabel.HStyle = ETextStyleH.Center;
            }
            m_EmaBounceLabel.Location = point;
            m_EmaBounceLabel.Text = "24E";
            m_EmaBounceLabel.Color = active ? Color.DarkViolet : Color.Gray;
            m_EmaBounceLabel.VStyle = direction > 0 ? ETextStyleV.Above : ETextStyleV.Below;
        }

        private void ClearEmaBounceProjectionLines() {
            if (m_EmaBounceTailLine != null) { m_EmaBounceTailLine.Delete(); m_EmaBounceTailLine = null; }
            if (m_EmaBounceCompletionLine != null) { m_EmaBounceCompletionLine.Delete(); m_EmaBounceCompletionLine = null; }
            if (m_EmaBounceStopLine != null) { m_EmaBounceStopLine.Delete(); m_EmaBounceStopLine = null; }
            if (m_EmaBounceTargetLine != null) { m_EmaBounceTargetLine.Delete(); m_EmaBounceTargetLine = null; }
            if (m_EmaBounceLabel != null) { m_EmaBounceLabel.Delete(); m_EmaBounceLabel = null; }
        }

        private void ResetEmaBounceProjection() {
            m_EmaBounceProjectionBar = -1;
            m_EmaBounceProjectionDirection = 0;
            ClearEmaBounceProjectionLines();
        }

        private void ClearPendingEntry() {
            m_BuyOrderActive = m_SellOrderActive = false;
            m_ActiveEntrySetup = EEntrySetup.None;
            m_StopPrice = m_LastSentPrice = 0;
            ClearProjectedEntryLine();
        }

        private void ToggleShiftProjectionEntry(double tickSize) {
            // A fill clears the projection flag. Include signal and broker
            // positions so the next click still cancels and flattens, even
            // when the broker fill has not reached the signal yet.
            bool brokerPositionAvailable;
            int brokerPosition = GetBrokerPositionForStrategy(out brokerPositionAvailable);
            if (m_ShiftProjectionActive ||
                m_ActiveEntrySetup == EEntrySetup.ShiftProjection ||
                StrategyInfo.MarketPosition != 0 ||
                (brokerPositionAvailable && brokerPosition != 0)) {
                ActivateEmergencyFlatten(true);
                return;
            }

            StartShiftProjectionEntry(tickSize);
        }

        private void StartShiftProjectionEntry(double tickSize) {
            if (StrategyInfo.MarketPosition != 0) {
                SetClickFeedback("SHIFT BLOCKED | POSITION ALREADY OPEN");
                return;
            }
            if (GetActiveRangeTicks(tickSize) <= 0) {
                SetClickFeedback("SHIFT BLOCKED | WAITING FOR RANGE");
                return;
            }

            // Manual entries retain the EMA-side safety gate: buy only above
            // the 24 EMA and sell only below it. The chart role then limits
            // that permitted direction to its buy-only or sell-only side.
            int direction = m_FastEMA[0] > m_SlowEMA[0] ? 1 :
                            m_FastEMA[0] < m_SlowEMA[0] ? -1 : 0;
            if (direction == 0 || !IsEntryDirectionAllowed(direction)) {
                SetClickFeedback(IsAskChart
                    ? "SHIFT BLOCKED | ASK REQUIRES EMA8 ABOVE EMA24"
                    : "SHIFT BLOCKED | BID REQUIRES EMA8 BELOW EMA24");
                return;
            }

            // Manual mode replaces automation; it must never restore a
            // previous pin/EMA watch when cancelled, expired, or invalidated.
            m_AutoEntryArmed = false;
            m_FourTickPinBarMode = false;
            m_ArmedDirection = 0;
            ResetAutomaticEntryCandidates();
            m_EmaBounceOrderBar = -1;
            m_PinBarOrderBar = -1;

            ClearEmergencyIndicator();
            m_KillModeActive = false;
            m_FlattenRequested = false;
            CancelWorkingEntryOrders();
            ClearPendingEntry();
            ClearPinBarProjectionLines();
            ClearEmaBounceProjectionLines();
            ClearEma8BounceProjectionLines();
            m_ShiftProjectionActive = true;
            m_ShiftProjectionBar = Bars.CurrentBar;
            UpdateShiftProjectionEntry(tickSize, StrategyInfo.MarketPosition);
            SubmitShiftProjectionEntryNow();
            UpdateProjectedEntryLine();
        }

        private void UpdateShiftProjectionEntry(double tickSize, int currentPosition) {
            if (!m_ShiftProjectionActive) return;
            if (currentPosition != 0 || m_ShiftProjectionBar != Bars.CurrentBar ||
                GetActiveRangeTicks(tickSize) <= 0) {
                ClearShiftProjectionEntry();
                return;
            }

            // Maintain the same EMA-side safety gate while the projected
            // order is live. An EMA cross/equality removes the order.
            int direction = m_FastEMA[0] > m_SlowEMA[0] ? 1 :
                            m_FastEMA[0] < m_SlowEMA[0] ? -1 : 0;
            if (direction == 0) {
                if (m_ActiveEntrySetup == EEntrySetup.ShiftProjection) {
                    CancelWorkingEntryOrders();
                    ClearPendingEntry();
                }
                return;
            }
            if (!IsEntryDirectionAllowed(direction)) {
                ClearShiftProjectionEntry();
                return;
            }

            double rangeTicks = GetActiveRangeTicks(tickSize);
            double range = rangeTicks * tickSize;
            // Anchor the projected range to the live extreme in the intended
            // direction. This starts at the bar open, then moves with the
            // forming bar just like a pin projection instead of staying fixed
            // at the original open price.
            double projectedLow;
            double projectedHigh;
            if (direction > 0) {
                projectedLow = RoundToTick(Bars.Low[0], tickSize);
                projectedHigh = RoundToTick(projectedLow + range, tickSize);
            } else {
                projectedHigh = RoundToTick(Bars.High[0], tickSize);
                projectedLow = RoundToTick(projectedHigh - range, tickSize);
            }
            double completionPrice = direction > 0 ? projectedHigh : projectedLow;
            // Manual and pin entries share the optional confirmation tick.
            double entryPrice = GetConfirmedEntryPrice(completionPrice, direction, tickSize);

            bool buyDirection = direction > 0;
            if (m_ActiveEntrySetup == EEntrySetup.ShiftProjection &&
                ((m_BuyOrderActive && !buyDirection) ||
                 (m_SellOrderActive && buyDirection)))
                CancelWorkingEntryOrders();

            m_ActiveEntrySetup = EEntrySetup.ShiftProjection;
            m_BuyOrderActive = buyDirection;
            m_SellOrderActive = !buyDirection;
            m_StopPrice = entryPrice;
            m_LastSentPrice = 0;
            double tailPrice = direction > 0 ? projectedLow : projectedHigh;
            UpdateShiftProjectionLines(tailPrice, entryPrice, direction,
                                       tickSize);
        }

        private void SubmitShiftProjectionEntryNow() {
            if (!Bars.LastBarOnChart ||
                m_ActiveEntrySetup != EEntrySetup.ShiftProjection ||
                m_StopPrice <= 0) return;

            if (m_BuyOrderActive && IsEntryDirectionAllowed(1)) {
                SendEntryStop(1);
                m_LastSentPrice = m_StopPrice;
            } else if (m_SellOrderActive && IsEntryDirectionAllowed(-1)) {
                SendEntryStop(-1);
                m_LastSentPrice = m_StopPrice;
            }
        }

        // BEGIN ENTRY DIRECTION FIX
        private void CreateNamedEntryOrders() {
            // Create is called only once. Input changes must never leave a bid chart
            // holding a Buy order created from the constructor's ask-chart default.
            m_PinBuyStop = OrderCreator.Stop(new SOrderParameters(Contracts.Default, "pin bar buy", EOrderAction.Buy));
            m_PinSellStop = OrderCreator.Stop(new SOrderParameters(Contracts.Default, "pin bar sell", EOrderAction.SellShort));
            m_ManualBuyStop = OrderCreator.Stop(new SOrderParameters(Contracts.Default, "manual buy", EOrderAction.Buy));
            m_ManualSellStop = OrderCreator.Stop(new SOrderParameters(Contracts.Default, "manual sell", EOrderAction.SellShort));
        }
        // END ENTRY DIRECTION FIX

        // BEGIN HISTORY OBSERVER METHODS
        // These methods only read chart state, capture snapshots and enqueue copies.
        // No file access, broker queries, order sends, or trading-state assignments occur here.
        private void CaptureTradeHistoryIntent(int direction) {
            if (!WriteTradeHistory || !Environment.IsRealTimeCalc) return;
            try {
                var intent = NewTradeHistoryRecord();
                intent.Side = direction; intent.Quantity = OrderQuantity; intent.Price = m_StopPrice;
                intent.SubmittedPrice = m_StopPrice;
                intent.Setup = m_ActiveEntrySetup == EEntrySetup.PinBar ? "pin bar" :
                    m_ActiveEntrySetup == EEntrySetup.ShiftProjection ? "manual" : m_ActiveEntrySetup.ToString();
                m_HistoryIntent = intent;
            } catch (Exception ex) { ReportHistoryError(ex.Message); }
        }

        private RangeBarJournalRecord NewTradeHistoryRecord() {
            double tick = (double)Bars.Info.MinMove / Bars.Info.PriceScale;
            if (tick <= 0) tick = 0.25;
            // Do not call GetActiveRangeTicks: its fallback mutates m_AutoRangeTicks.
            double range = RangeSizeTicks > 0 ? RangeSizeTicks : m_AutoRangeTicks;
            if (range <= 0 && Bars.CurrentBar > 1)
                range = Math.Round(Math.Abs(Bars.High[1] - Bars.Low[1]) / tick);
            var record = new RangeBarJournalRecord {
                TradeId = Guid.NewGuid().ToString("N"), Profile = Profile ?? "", Account = Account ?? "",
                Symbol = Bars.Info.Name, Stream = TradeHistoryStream, Role = IsAskChart ? "ask" : "bid",
                TickSize = tick, RangeTicks = range, BarNumber = Bars.CurrentBar
            };
            SnapshotHistoryBar(record, 0);
            return record;
        }

        private void SnapshotHistoryBar(RangeBarJournalRecord record, int barsBack) {
            record.BarTime = Bars.Time[barsBack];
            record.Open = Bars.Open[barsBack]; record.High = Bars.High[barsBack];
            record.Low = Bars.Low[barsBack]; record.Close = Bars.Close[barsBack];
            record.TickId = barsBack == 0 ? Bars.TickIDValue & 0x7fffffff : 0;
            record.FinalBar = barsBack > 0 || Bars.Status == EBarState.Close;
            if (barsBack < Bars.CurrentBar) {
                record.PreviousBarTime = Bars.Time[barsBack + 1];
                record.PreviousOpen = Bars.Open[barsBack + 1]; record.PreviousHigh = Bars.High[barsBack + 1];
                record.PreviousLow = Bars.Low[barsBack + 1]; record.PreviousClose = Bars.Close[barsBack + 1];
            }
        }

        protected override void OnBrokerStategyOrderFilled(bool is_buy, int quantity, double avg_fill_price) {
            base.OnBrokerStategyOrderFilled(is_buy, quantity, avg_fill_price);
            if (!WriteTradeHistory || quantity <= 0) return;
            try {
                if (double.IsNaN(avg_fill_price) || double.IsInfinity(avg_fill_price))
                    throw new InvalidOperationException("Invalid broker fill price");
                int side = is_buy ? 1 : -1;
                bool entry = side == (IsAskChart ? 1 : -1);
                var record = m_HistoryIntent != null ? m_HistoryIntent.Copy() : NewTradeHistoryRecord();
                record.EventId = Guid.NewGuid().ToString("N"); record.TradeId = Guid.NewGuid().ToString("N");
                record.Kind = entry ? "entry" : "exit"; record.Observed = DateTime.Now;
                record.Side = side; record.Quantity = quantity; record.Price = avg_fill_price;
                record.FillBarTime = Bars.Time[0]; record.FillBarNumber = Bars.CurrentBar;
                record.FillTickId = Bars.TickIDValue & 0x7fffffff;
                var actualBar = record.Copy(); actualBar.FillAnchor = null; actualBar.BarNumber = Bars.CurrentBar;
                SnapshotHistoryBar(actualBar, 0); record.FillAnchor = actualBar;
                if (entry && m_HistoryIntent != null) {
                    int back = Bars.CurrentBar - record.BarNumber;
                    if (back >= 0 && back <= Bars.CurrentBar) SnapshotHistoryBar(record, back);
                } else { record.BarNumber = Bars.CurrentBar; SnapshotHistoryBar(record, 0); }
                m_HistoryWriter.Enqueue(TradeHistoryDirectory, record);
                if (!record.FinalBar || !record.FillAnchor.FinalBar) m_HistoryBars.Add(record.Copy());
                if (!entry) m_HistoryIntent = null;
            } catch (Exception ex) { ReportHistoryError(ex.Message); }
        }

        private void MaintainTradeHistory() {
            if (!WriteTradeHistory) return;
            try {
                if (!m_HistoryCleanupScheduled) {
                    var scope = NewTradeHistoryRecord();
                    if (scope.RangeTicks > 0 && !string.IsNullOrWhiteSpace(scope.Profile) && !string.IsNullOrWhiteSpace(scope.Account)) {
                        scope.Kind = "consolidate"; m_HistoryWriter.Enqueue(TradeHistoryDirectory, scope);
                        m_HistoryCleanupScheduled = true;
                    }
                }
                for (int i = m_HistoryBars.Count - 1; i >= 0; i--) {
                    var record = m_HistoryBars[i];
                    bool ready = true;
                    int back = Bars.CurrentBar - record.BarNumber;
                    if (!record.FinalBar) {
                        if (back < 0 || (back == 0 && Bars.Status != EBarState.Close)) ready = false;
                        else SnapshotHistoryBar(record, back);
                    }
                    if (record.FillAnchor != null && !record.FillAnchor.FinalBar) {
                        int fillBack = Bars.CurrentBar - record.FillAnchor.BarNumber;
                        if (fillBack < 0 || (fillBack == 0 && Bars.Status != EBarState.Close)) ready = false;
                        else SnapshotHistoryBar(record.FillAnchor, fillBack);
                    }
                    if (!ready) continue;
                    record.Target = record.EventId; record.EventId = Guid.NewGuid().ToString("N"); record.Kind = "bar";
                    m_HistoryWriter.Enqueue(TradeHistoryDirectory, record); m_HistoryBars.RemoveAt(i);
                }
                string error = m_HistoryWriter.TakeError();
                if (error != null) ReportHistoryError(error);
            } catch (Exception ex) { ReportHistoryError(ex.Message); }
        }

        private void ReportHistoryError(string message) {
            if (DateTime.UtcNow >= m_HistoryErrorTime) {
                Output.WriteLine("RangeBar trade history: " + message);
                m_HistoryErrorTime = DateTime.UtcNow.AddSeconds(30);
            }
        }

        // END HISTORY OBSERVER METHODS

        private void SendEntryStop(int direction) {
            if (!IsEntryDirectionAllowed(direction)) return;
            if (!IsDailyPnlEntryReady()) return;
            CaptureTradeHistoryIntent(direction);
            if (m_ActiveEntrySetup == EEntrySetup.PinBar)
                (direction > 0 ? m_PinBuyStop : m_PinSellStop).Send(m_StopPrice, OrderQuantity);
            else if (m_ActiveEntrySetup == EEntrySetup.ShiftProjection)
                (direction > 0 ? m_ManualBuyStop : m_ManualSellStop).Send(m_StopPrice, OrderQuantity);
            else if (direction > 0)
                m_BuyStop.Send(m_StopPrice, OrderQuantity);
            else
                m_SellStop.Send(m_StopPrice, OrderQuantity);
        }

        private void ClearShiftProjectionEntry() {
            if (m_ActiveEntrySetup == EEntrySetup.ShiftProjection &&
                StrategyInfo.MarketPosition == 0) {
                CancelWorkingEntryOrders();
                ClearPendingEntry();
            }
            m_ShiftProjectionActive = false;
            m_ShiftProjectionBar = -1;
        }

        private void CancelWorkingEntryOrders() {
            var tradeManager = TradeManager;
            if (tradeManager == null || tradeManager.TradingData == null ||
                tradeManager.TradingData.Orders == null) return;

            try {
                tradeManager.ProcessEvents();
                var orders = tradeManager.TradingData.Orders.Items;
                if (orders == null) return;

                foreach (var order in orders) {
                    if (!IsThisStrategyOrder(order.StrategyName, order.Name) ||
                        !IsEntryOrderName(order.Name) ||
                        !IsWorkingOrder((int)order.State)) continue;

                    foreach (var tradingProfile in tradeManager.TradingProfiles) {
                        if (!string.Equals(tradingProfile.Name, order.Profile,
                                           StringComparison.OrdinalIgnoreCase)) continue;
                        tradingProfile.CancelOrder(order.OrderID);
                        break;
                    }
                }
            } catch (Exception ex) {
                Output.WriteLine("RangeBarTrading entry cancel error: " + ex.Message);
            }
        }

        private double RoundToTick(double price, double tickSize) {
            return Math.Round(price / tickSize) * tickSize;
        }

        private double RoundDownToTick(double price, double tickSize) {
            return Math.Floor(price / tickSize) * tickSize;
        }

        private double RoundUpToTick(double price, double tickSize) {
            return Math.Ceiling(price / tickSize) * tickSize;
        }

        private void UpdatePinBarProjectionLine(ref ITrendLineObject line,
                                                double price, bool active) {
            try {
                ChartPoint begin = new ChartPoint(Bars.Time[0], price);
                ChartPoint end = new ChartPoint(Bars.Time[0].AddMinutes(5), price);
                ITrendLineObject target = line;
                if (target == null) {
                    target = DrwTrendLine.Create(begin, end);
                    if (target == null) return;
                    line = target;
                } else {
                    target.Begin = begin;
                    target.End = end;
                }
                // Completion is also the actionable entry level. Range bars do
                // not have predictable future timestamps, so extend the line.
                target.ExtRight = true;
                target.Color = active ? Color.DodgerBlue : Color.Gray;
                target.Style = ETLStyle.ToolSolid;
                target.Size = 2;
            } catch (NullReferenceException) {
                line = null;
            }
        }

        private void UpdatePinBarTailProjectionLine(double price) {
            try {
                ChartPoint begin = new ChartPoint(Bars.Time[0], price);
                ChartPoint end = new ChartPoint(Bars.Time[0].AddMinutes(5), price);
                ITrendLineObject target = m_PinBarTailLine;
                if (target == null) {
                    target = DrwTrendLine.Create(begin, end);
                    if (target == null) return;
                    m_PinBarTailLine = target;
                } else {
                    target.Begin = begin;
                    target.End = end;
                }
                target.ExtRight = true;
                target.Color = Color.Gray;
                target.Style = ETLStyle.ToolDashed;
                target.Size = 1;
            } catch (NullReferenceException) {
                m_PinBarTailLine = null;
            }
        }

        private void ClearPinBarProjectionLines() {
            if (m_PinBarStopLine != null) { m_PinBarStopLine.Delete(); m_PinBarStopLine = null; }
            if (m_PinBarTargetLine != null) { m_PinBarTargetLine.Delete(); m_PinBarTargetLine = null; }
            if (m_PinBarTailLine != null) { m_PinBarTailLine.Delete(); m_PinBarTailLine = null; }
            if (m_PinBarCompletionLine != null) { m_PinBarCompletionLine.Delete(); m_PinBarCompletionLine = null; }
            if (m_PinBarLabel != null) { m_PinBarLabel.Delete(); m_PinBarLabel = null; }
        }

        private void UpdatePinBarProjectionLabel(double price, int direction,
                                                 bool active, int bodyTicks) {
            try {
                // Keep the label inside the visible pane by extending its text
                // left from the current bar rather than placing it at a future
                // time. MultiCharts can dispose/rebuild a drawing between
                // ticks, so use a local reference and treat that as transient.
                ChartPoint point = new ChartPoint(Bars.Time[0], price);
                string text = "PB" + GetPinBarDisplayLevel(
                    GetActivePinBarRangeTicks(), bodyTicks);
                if (m_FourTickPinBarMode)
                    text += direction > 0 ? " BUY" : " SELL";
                ITextObject label = m_PinBarLabel;
                if (label == null) {
                    label = DrwText.Create(point, text);
                    if (label == null) return;
                    m_PinBarLabel = label;
                    label.Size = 10;
                    label.HStyle = ETextStyleH.Center;
                }
                label.Location = point;
                label.Text = text;
                label.VStyle = direction > 0 ? ETextStyleV.Above : ETextStyleV.Below;
                label.Color = active ? Color.DodgerBlue : Color.Gray;
            } catch (NullReferenceException) {
                // A drawing may disappear while the chart is being rebuilt.
                // Retry creation on the next calculation instead of stopping
                // the strategy's order-management loop.
                m_PinBarLabel = null;
            }
        }


        private bool IsF12Held(Keys eventKeys) {
            if ((eventKeys & Keys.KeyCode) == Keys.F12) return true;
            try {
                return (GetAsyncKeyState((int)Keys.F12) & 0x8000) != 0;
            } catch {
                return false;
            }
        }

        private bool IsF1Held(Keys eventKeys) {
            Keys keyCode = eventKeys & Keys.KeyCode;
            if (keyCode == Keys.F1) return true;
            try {
                return (GetAsyncKeyState((int)Keys.F1) & 0x8000) != 0;
            } catch {
                return false;
            }
        }

        private bool IsEscapeHeld(Keys eventKeys) {
            if ((eventKeys & Keys.KeyCode) == Keys.Escape) return true;
            try {
                return (GetAsyncKeyState((int)Keys.Escape) & 0x8000) != 0;
            } catch {
                return false;
            }
        }

        private bool IsF11Held(Keys eventKeys) {
            if ((eventKeys & Keys.KeyCode) == Keys.F11) return true;
            try {
                return (GetAsyncKeyState((int)Keys.F11) & 0x8000) != 0;
            } catch {
                return false;
            }
        }

        private bool IsF2Held(Keys eventKeys) {
            if ((eventKeys & Keys.KeyCode) == Keys.F2) return true;
            try {
                return (GetAsyncKeyState((int)Keys.F2) & 0x8000) != 0;
            } catch {
                return false;
            }
        }

        private bool IsF3Held(Keys eventKeys) {
            if ((eventKeys & Keys.KeyCode) == Keys.F3) return true;
            try {
                return (GetAsyncKeyState((int)Keys.F3) & 0x8000) != 0;
            } catch {
                return false;
            }
        }

        private bool IsF4Held(Keys eventKeys) {
            if ((eventKeys & Keys.KeyCode) == Keys.F4) return true;
            try {
                return (GetAsyncKeyState((int)Keys.F4) & 0x8000) != 0;
            } catch {
                return false;
            }
        }

        private void ToggleProfitManagementMode(double tickSize) {
            UseOppositeColorExitForProfits = !UseOppositeColorExitForProfits;
            // A pending entry may have been submitted as a native stop in
            // five-tick mode. Re-stage it on the next calculation using the
            // newly selected entry behavior.
            CancelWorkingEntryOrders();

            if (StrategyInfo.MarketPosition == 0) {
                // Refresh exit previews immediately when F4 changes the mode,
                // including on a quiet chart with no new price tick.
                RefreshSetupCandidates(tickSize);
                return;
            }

            // Filled Shift and pin trades keep their entry-time P&L rule,
            // regardless of changes to the legacy global profit switch.
            if (m_SessionProfitRuleActive) {
                SubmitActiveExitOrders(StrategyInfo.MarketPosition);
                return;
            }

            if (UseOppositeColorExitForProfits) {
                // Let-it-run mode: remove the fixed target and let the
                // opposite-color trailing stop arm from live price action.
                m_ProfitTargetPrice = 0;
                if (m_TargetLine != null) {
                    m_TargetLine.Delete();
                    m_TargetLine = null;
                }
                m_OppositeColorProfitArmed = false;
                m_OppositeColorStopPrice = 0;
                ClearRecoveryColorStopProjection();
            } else {
                // Five-tick mode: remove the running stop and install a fixed
                // five-tick target immediately for the open trade.
                m_OppositeColorProfitArmed = false;
                m_OppositeColorStopPrice = 0;
                ClearRecoveryColorStopProjection();
                double entryPrice = StrategyInfo.AvgEntryPrice != 0
                    ? StrategyInfo.AvgEntryPrice
                    : Bars.Close[0];
                m_ProfitTargetPrice = StrategyInfo.MarketPosition > 0
                    ? RoundToTick(entryPrice + OneBarProfitTargetTicks * tickSize, tickSize)
                    : RoundToTick(entryPrice - OneBarProfitTargetTicks * tickSize, tickSize);
                UpdateTargetLine();
            }

            SubmitActiveExitOrders(StrategyInfo.MarketPosition);
        }

        private void ToggleHudDisplay() {
            m_HudDisplayEnabled = !m_HudDisplayEnabled;
            if (!m_HudDisplayEnabled) {
                if (m_HUDLabel != null) { m_HUDLabel.Delete(); m_HUDLabel = null; }
                if (m_ControlsHintLabel != null) {
                    m_ControlsHintLabel.Delete();
                    m_ControlsHintLabel = null;
                }
                if (m_ControlsActionHintLabel != null) {
                    m_ControlsActionHintLabel.Delete();
                    m_ControlsActionHintLabel = null;
                }
            } else if (ShowHUD) {
                UpdateHUD(true);
            }
        }

        private void UpdateRangeBoundaryBreakEven(int currentPosition, double tickSize) {
            if (!Bars.LastBarOnChart) return;
            if (!AutoProtectiveStopOn1BarProfit || m_KillModeActive ||
                currentPosition == 0 || tickSize <= 0) {
                UpdateBreakEvenPreview(0, 0);
                return;
            }

            double rangeTicks = GetActiveRangeTicks(tickSize);
            double entryPrice = StrategyInfo.AvgEntryPrice;
            if (rangeTicks <= 0 || entryPrice <= 0) {
                UpdateBreakEvenPreview(0, 0);
                return;
            }

            int direction = currentPosition > 0 ? 1 : -1;
            double breakEvenStop = RoundToTick(
                entryPrice - direction * SpreadAllowanceTicks * tickSize, tickSize);
            double epsilon = tickSize * 0.000001;
            bool wouldTighten = m_ProtectiveStopPrice <= 0 ||
                direction * (breakEvenStop - m_ProtectiveStopPrice) > epsilon;
            double triggerPrice = entryPrice + direction * (rangeTicks + SpreadAllowanceTicks) * tickSize;
            if (direction * (Bars.Close[0] - triggerPrice) >= -epsilon) {
                m_BreakEvenRangeReached = true;
                if (wouldTighten) m_ProtectiveStopPrice = breakEvenStop;
            }

            UpdateBreakEvenPreview(m_BreakEvenRangeReached ? breakEvenStop : 0, direction);
        }

        private void InitializeProtectiveStop(int direction, double entryPrice, double tickSize) {
            if (!m_SessionProfitRuleActive) {
                m_ProtectiveStopPrice = entryPrice - direction * GetProtectiveStopLossTicks(tickSize) * tickSize;
                return;
            }

            m_DrawdownEntryPrice = entryPrice;
            m_DrawdownRangeTicks = (int)Math.Round(GetActiveRangeTicks(tickSize));
            m_BestExitQuote = EstimatedExitQuote(direction, entryPrice, tickSize);
            m_ProtectiveStopPrice = GetTwoRangeDrawdownStop(direction, tickSize);
        }

        private void UpdateProtectiveStopManagement(int currentPosition, double tickSize) {
            if (!m_SessionProfitRuleActive) {
                UpdateRangeBoundaryBreakEven(currentPosition, tickSize);
                return;
            }

            if (currentPosition == 0 || m_KillModeActive || !Bars.LastBarOnChart ||
                Environment.CalcReason != CalculationReason.Default || tickSize <= 0 ||
                m_DrawdownEntryPrice <= 0 || m_DrawdownRangeTicks <= 0) return;

            int direction = currentPosition > 0 ? 1 : -1;
            // Only the observed quote can advance the peak; the current
            // bar's high/low could have printed before the entry filled.
            double chartPrice = Bars.Close[0];
            if (chartPrice <= 0 || double.IsNaN(chartPrice) || double.IsInfinity(chartPrice)) return;

            double quote = EstimatedExitQuote(direction, chartPrice, tickSize);
            double epsilon = tickSize * 1e-6;
            if (direction * (quote - m_BestExitQuote) <= epsilon) return;

            m_BestExitQuote = quote;
            double stop = GetTwoRangeDrawdownStop(direction, tickSize);
            if (direction * (stop - m_ProtectiveStopPrice) > epsilon)
                m_ProtectiveStopPrice = stop;
        }

        private double GetTwoRangeDrawdownStop(int direction, double tickSize) {
            double stop = RoundToTick(m_BestExitQuote - direction * 2.0 * m_DrawdownRangeTicks * tickSize, tickSize);
            // Use the exchange tick at or just behind entry for fractional
            // fills so the protective stop cannot take a profitable exit.
            double breakEven = direction * Math.Floor(direction * m_DrawdownEntryPrice / tickSize + 1e-6) * tickSize;
            return direction > 0 ? Math.Min(stop, breakEven) : Math.Max(stop, breakEven);
        }

        private void UpdateBreakEvenPreview(double price, int direction) {
            if (price <= 0) {
                if (m_BreakEvenPreviewLine != null) {
                    m_BreakEvenPreviewLine.Delete();
                    m_BreakEvenPreviewLine = null;
                }
                if (m_BreakEvenPreviewLabel != null) {
                    m_BreakEvenPreviewLabel.Delete();
                    m_BreakEvenPreviewLabel = null;
                }
                return;
            }

            UpdateShiftProjectionLine(ref m_BreakEvenPreviewLine, price,
                Color.DarkOrange, ETLStyle.ToolDashed, 2);
            ChartPoint point = new ChartPoint(Bars.Time[0], price);
            if (m_BreakEvenPreviewLabel == null) {
                m_BreakEvenPreviewLabel = DrwText.Create(point, "BREAK-EVEN LEVEL (-2T)");
                if (m_BreakEvenPreviewLabel == null) return;
                m_BreakEvenPreviewLabel.Color = Color.DarkOrange;
                m_BreakEvenPreviewLabel.Size = 9;
                m_BreakEvenPreviewLabel.HStyle = ETextStyleH.Right;
            }
            m_BreakEvenPreviewLabel.Location = point;
            m_BreakEvenPreviewLabel.VStyle = direction > 0 ? ETextStyleV.Above : ETextStyleV.Below;
        }

        private void MoveProtectiveStopToBreakEven(int currentPosition, double tickSize) {
            double entryPrice = StrategyInfo.AvgEntryPrice != 0
                ? StrategyInfo.AvgEntryPrice
                : Bars.Close[0];

            // The manual click permits two ticks of loss for the assumed spread.
            double breakEvenStop = currentPosition > 0
                ? RoundToTick(entryPrice - SpreadAllowanceTicks * tickSize, tickSize)
                : RoundToTick(entryPrice + SpreadAllowanceTicks * tickSize, tickSize);

            if (currentPosition > 0) {
                if (m_ProtectiveStopPrice <= 0 ||
                    m_ProtectiveStopPrice < breakEvenStop)
                    m_ProtectiveStopPrice = breakEvenStop;
            } else {
                if (m_ProtectiveStopPrice <= 0 ||
                    m_ProtectiveStopPrice > breakEvenStop)
                    m_ProtectiveStopPrice = breakEvenStop;
            }

            UpdateStopLine();
            SubmitActiveExitOrders(currentPosition);
        }

        private int GetProfitTargetTicksForNewTrade(double sessionPnlAtEntry,
                                                     double tickSize) {
            if (m_SessionProfitRuleActive)
                return GetSessionProfitTargetTicks(sessionPnlAtEntry, tickSize);
            if (UseOppositeColorExitForProfits) return 0;
            return OneBarProfitTargetTicks;
        }

        private int GetSessionProfitTargetTicks(double sessionPnlAtEntry,
                                               double tickSize) {
            int rangeTicks = Math.Max(0, (int)Math.Round(GetActiveRangeTicks(tickSize)));
            double oneRangeDollars = rangeTicks * tickSize * Bars.Info.BigPointValue * OrderQuantity;
            bool bankedOneRange = oneRangeDollars > 0 && sessionPnlAtEntry > 0 &&
                sessionPnlAtEntry >= oneRangeDollars - oneRangeDollars * 1e-10;
            return sessionPnlAtEntry < 0 || bankedOneRange ? 0 : rangeTicks;
        }

        private void UpdateSessionProfitExit(int currentPosition, double tickSize) {
            m_OppositeColorProfitArmed = false;
            m_OppositeColorStopPrice = 0;
            ClearRecoveryColorStopProjection();
            // A completed range bar can be reported after the next bar exists.
            if (!Environment.IsRealTimeCalc || currentPosition == 0 ||
                !m_LetSessionProfitRun || m_ColorCloseExitRequested ||
                Bars.Status != EBarState.Close || Bars.CurrentBar <= m_ProfitRuleEntryBar ||
                tickSize <= 0) return;

            double entryPrice = StrategyInfo.AvgEntryPrice;
            int direction = currentPosition > 0 ? 1 : -1;
            if (entryPrice <= 0 || !IsProfitableOpposingColorClose(
                direction, Bars.Open[0], Bars.Close[0], entryPrice, tickSize)) return;

            // IOG submits the market exit on the next tick. Keep submitting
            // the native protective stop while awaiting the position update.
            m_ColorCloseExitRequested = true;
            if (direction > 0) m_ColorCloseLongNextBar.Send();
            else m_ColorCloseShortNextBar.Send();
        }

        private static bool IsProfitableOpposingColorClose(int direction,
                                                           double open, double close,
                                                           double entryPrice, double tickSize) {
            double exitQuote = EstimatedExitQuote(direction, close, tickSize);
            return direction * (exitQuote - entryPrice) > tickSize * 1e-6 &&
                   direction * (close - open) < 0;
        }

        private static double EstimatedExitQuote(int direction, double chartPrice, double tickSize) {
            // Longs sell near the bid and shorts buy back near the ask.
            return chartPrice - direction * SpreadAllowanceTicks * tickSize;
        }

        private void UpdateOppositeColorExitManagement(int currentPosition,
                                                       double tickSize) {
            if (m_SessionProfitRuleActive) {
                UpdateSessionProfitExit(currentPosition, tickSize);
                return;
            }
            bool colorCloseExitActive = UseOppositeColorExitForProfits &&
                                        !m_SessionProfitRuleActive;
            if (!colorCloseExitActive || currentPosition == 0) {
                m_OppositeColorStopPrice = 0;
                ClearRecoveryColorStopProjection();
                return;
            }

            double entryPrice = StrategyInfo.AvgEntryPrice != 0
                ? StrategyInfo.AvgEntryPrice
                : Bars.Close[0];
            double favorableExtremeProfit = currentPosition > 0
                ? Bars.High[0] - entryPrice
                : entryPrice - Bars.Low[0];
            double tolerance = tickSize * 0.1;
            if (!m_OppositeColorProfitArmed &&
                favorableExtremeProfit >=
                (OppositeColorExitMinimumProfitTicks * tickSize) - tolerance) {
                m_OppositeColorProfitArmed = true;
            }
            if (!m_OppositeColorProfitArmed) {
                m_OppositeColorStopPrice = 0;
                ClearRecoveryColorStopProjection();
                return;
            }

            // Project the price where the forming range bar could complete
            // after reversing into the opposite direction. This price is
            // also submitted as the native trailing stop below.
            double range = GetActiveRangeTicks(tickSize) * tickSize;
            double projectedOppositeClose = currentPosition > 0
                ? RoundToTick(Bars.High[0] - range, tickSize)
                : RoundToTick(Bars.Low[0] + range, tickSize);
            // Stage the native reversal stop one tick beyond the projected
            // opposite-color completion, so a merely completed reversal bar
            // does not trigger the exit until price trades through it.
            double stagedReversalStop = currentPosition > 0
                ? RoundToTick(projectedOppositeClose - tickSize, tickSize)
                : RoundToTick(projectedOppositeClose + tickSize, tickSize);
            // Arming the profit trail must not install a tighter losing stop.
            // Clamp before ratcheting so a later bar cannot retain such a stop.
            stagedReversalStop = ClampAutomaticLossExitPrice(currentPosition,
                entryPrice, stagedReversalStop, tickSize);
            if (currentPosition > 0) {
                if (m_OppositeColorStopPrice <= 0 ||
                    stagedReversalStop > m_OppositeColorStopPrice)
                    m_OppositeColorStopPrice = stagedReversalStop;
            } else {
                if (m_OppositeColorStopPrice <= 0 ||
                    stagedReversalStop < m_OppositeColorStopPrice)
                    m_OppositeColorStopPrice = stagedReversalStop;
            }
            UpdateRecoveryColorStopProjection(m_OppositeColorStopPrice,
                                               currentPosition);
        }

        private static bool HasModifier(Keys eventKeys, Keys liveModifiers,
                                        Keys modifier, Keys key, Keys leftKey,
                                        Keys rightKey) {
            Keys keyCode = eventKeys & Keys.KeyCode;
            return ((eventKeys | liveModifiers) & modifier) == modifier ||
                   keyCode == key || keyCode == leftKey || keyCode == rightKey;
        }

        private bool IsModifierHeld(Keys eventKeys, Keys modifier, Keys key,
                                    Keys leftKey, Keys rightKey) {
            if (HasModifier(eventKeys, System.Windows.Forms.Control.ModifierKeys,
                            modifier, key, leftKey, rightKey)) return true;
            try {
                return (GetAsyncKeyState((int)key) & 0x8000) != 0;
            } catch {
                return false;
            }
        }

        private bool IsControlClick(Keys keys) {
            return IsModifierHeld(keys, Keys.Control, Keys.ControlKey,
                                  Keys.LControlKey, Keys.RControlKey);
        }

        private bool IsShiftClick(Keys keys) {
            return IsModifierHeld(keys, Keys.Shift, Keys.ShiftKey,
                                  Keys.LShiftKey, Keys.RShiftKey);
        }

        private void SetClickFeedback(string message) {
            m_ClickFeedback = message;
            m_ClickFeedbackExpiresAt = DateTime.UtcNow.AddSeconds(5);
        }

        private void UpdateTargetLine() {
            if (m_ProfitTargetPrice <= 0) return;

            // This is deliberately a short, thick control line beside the
            // current price action—not an extension into the chart's right edge
            // where MultiCharts draws its native target-order badge.
            ChartPoint begin = new ChartPoint(GetTradeControlStartTime(), m_ProfitTargetPrice);
            ChartPoint end = new ChartPoint(Bars.Time[0], m_ProfitTargetPrice);
            if (m_TargetLine == null) {
                m_TargetLine = DrwTrendLine.Create(begin, end);
                m_TargetLine.ExtRight = false;
            } else {
                m_TargetLine.Begin = begin;
                m_TargetLine.End = end;
            }
            m_TargetLine.Color = Color.LimeGreen;
            m_TargetLine.Style = ETLStyle.ToolSolid;
            m_TargetLine.Size = 4;

        }

        private void UpdateStopLine() {
            if (m_ProtectiveStopPrice <= 0) return;

            ChartPoint begin = new ChartPoint(GetTradeControlStartTime(), m_ProtectiveStopPrice);
            ChartPoint end = new ChartPoint(Bars.Time[0], m_ProtectiveStopPrice);
            if (m_StopLine == null) {
                m_StopLine = DrwTrendLine.Create(begin, end);
                m_StopLine.ExtRight = false;
            } else {
                m_StopLine.Begin = begin;
                m_StopLine.End = end;
            }
            m_StopLine.Color = Color.Red;
            m_StopLine.Style = ETLStyle.ToolSolid;
            m_StopLine.Size = 4;

        }

        private void UpdateRecoveryColorStopProjection(double price,
                                                       int currentPosition) {
            ChartPoint begin = new ChartPoint(Bars.Time[0], price);
            ChartPoint end = new ChartPoint(Bars.Time[0].AddMinutes(5), price);
            if (m_RecoveryColorStopLine == null) {
                m_RecoveryColorStopLine = DrwTrendLine.Create(begin, end);
                m_RecoveryColorStopLine.ExtRight = true;
            } else {
                m_RecoveryColorStopLine.Begin = begin;
                m_RecoveryColorStopLine.End = end;
            }
            m_RecoveryColorStopLine.Color = Color.DodgerBlue;
            m_RecoveryColorStopLine.Style = ETLStyle.ToolDashed;
            m_RecoveryColorStopLine.Size = 2;

            string label = "PROJECTED OPPOSITE CLOSE >= 5T";
            ChartPoint labelPoint = new ChartPoint(Bars.Time[0], price);
            if (m_RecoveryColorStopLabel == null) {
                m_RecoveryColorStopLabel = DrwText.Create(labelPoint, label);
                m_RecoveryColorStopLabel.Size = 9;
                m_RecoveryColorStopLabel.HStyle = ETextStyleH.Right;
                m_RecoveryColorStopLabel.Color = Color.DodgerBlue;
            }
            m_RecoveryColorStopLabel.Location = labelPoint;
            m_RecoveryColorStopLabel.Text = label;
            m_RecoveryColorStopLabel.VStyle = currentPosition > 0
                ? ETextStyleV.Above
                : ETextStyleV.Below;
        }

        private void ClearRecoveryColorStopProjection() {
            if (m_RecoveryColorStopLine != null) {
                m_RecoveryColorStopLine.Delete();
                m_RecoveryColorStopLine = null;
            }
            if (m_RecoveryColorStopLabel != null) {
                m_RecoveryColorStopLabel.Delete();
                m_RecoveryColorStopLabel = null;
            }
        }

        private void SubmitActiveExitOrders(int currentPosition) {
            if (currentPosition > 0) {
                if (m_ProtectiveStopPrice > 0) m_BuyExitStop.Send(m_ProtectiveStopPrice);
                if (m_ProfitTargetPrice > 0) m_BuyExitLimit.Send(m_ProfitTargetPrice);
                if (m_OppositeColorProfitArmed && m_OppositeColorStopPrice > 0)
                    m_ColorTrailLongStop.Send(m_OppositeColorStopPrice);
            } else if (currentPosition < 0) {
                if (m_ProtectiveStopPrice > 0) m_SellExitStop.Send(m_ProtectiveStopPrice);
                if (m_ProfitTargetPrice > 0) m_SellExitLimit.Send(m_ProfitTargetPrice);
                if (m_OppositeColorProfitArmed && m_OppositeColorStopPrice > 0)
                    m_ColorTrailShortStop.Send(m_OppositeColorStopPrice);
            }
        }

        private DateTime GetTradeControlStartTime() {
            int barsBack = Math.Min(6, Math.Max(0, Bars.CurrentBar - 1));
            return Bars.Time[barsBack];
        }

        private bool IsTradeControlLineHit(MouseClickArgs arg, ITrendLineObject line, double price, double tickSize) {
            if (line == null || arg.data_number != ExecInfo.BaseDataNumber || price <= 0 ||
                Math.Abs(line.Begin.Price - price) > tickSize * 0.000001) return false;
            int lastBar = Bars.FullSymbolData.Current - 1;
            int barsBack = Math.Min(6, Math.Max(0, Bars.CurrentBar - 1));
            return IsTradeControlHit(arg.point.Price, arg.point.Time, arg.bar_number,
                price, tickSize, line.Begin.Time, line.End.Time, lastBar - barsBack, lastBar);
        }

        private static bool IsTradeControlHit(double clickPrice, DateTime clickTime, int clickedBar,
            double price, double tickSize, DateTime begin, DateTime end, int firstBar, int lastBar) {
            // Almost on the line: at most a quarter tick from its center and
            // within its actual horizontal span. Bar bounds disambiguate range
            // bars sharing a timestamp and reject the empty space to the right.
            return tickSize > 0 && price > 0 &&
                clickedBar >= firstBar && clickedBar <= lastBar &&
                clickTime >= begin && clickTime <= end &&
                Math.Abs(clickPrice - price) <= tickSize * 0.25 + tickSize * 0.000001;
        }

        private void SetTargetLineSelected(bool selected) {
            if (m_TargetLine != null) m_TargetLine.Color = selected ? Color.Orange : Color.LimeGreen;
        }

        private double GetActiveRangeTicks(double tickSize) {
            if (RangeSizeTicks > 0) return RangeSizeTicks;
            if (m_AutoRangeTicks > 0) return m_AutoRangeTicks;

            // Mouse events may arrive before a completed-bar CalcBar pass.
            // Read the preceding completed bar, never the partial live bar.
            if (Bars.CurrentBar > 1 && tickSize > 0) {
                double measuredTicks = Math.Round(
                    Math.Abs(Bars.High[1] - Bars.Low[1]) / tickSize);
                if (measuredTicks > 0 && !double.IsInfinity(measuredTicks))
                    m_AutoRangeTicks = measuredTicks;
            }
            // No guessed range: entry projections wait for a measurement.
            return m_AutoRangeTicks;
        }

        private int GetProtectiveStopLossTicks(double tickSize, bool sessionRule = false) {
            int rangeTicks = (int)Math.Round(GetActiveRangeTicks(tickSize));
            if (rangeTicks <= 0) return 0;
            int maximumStopTicks = (2 * rangeTicks) + SpreadAllowanceTicks;
            return !sessionRule && ProtectiveStopLossTicks > 0
                ? Math.Min(maximumStopTicks, ProtectiveStopLossTicks)
                : maximumStopTicks;
        }

        private static double ClampAutomaticLossExitPrice(int currentPosition,
            double entryPrice, double exitPrice, double tickSize) {
            double direction = currentPosition > 0 ? 1 : -1;
            double result = direction * (exitPrice - entryPrice);
            double minimumLoss = MinimumAutomaticLossTicks * tickSize;
            return result < -1e-8 && result > -minimumLoss
                ? entryPrice - direction * minimumLoss
                : exitPrice;
        }

        private void UpdateProjectedEntryLine() {
            // Pin bars and EMA bounces own a dedicated combined
            // completion/entry line. Do not cover it with the generic pending
            // entry drawing when the native stop order is staged.
            if (m_ActiveEntrySetup == EEntrySetup.PinBar ||
                m_ActiveEntrySetup == EEntrySetup.Ema24Bounce ||
                m_ActiveEntrySetup == EEntrySetup.Ema8Bounce) {
                ClearProjectedEntryLine();
                return;
            }
            // Shift-click owns its own live tail and combined completion/entry
            // line, updated immediately before this generic drawing pass.
            if (m_ActiveEntrySetup == EEntrySetup.ShiftProjection) return;
            if (m_StopPrice <= 0 || (!m_BuyOrderActive && !m_SellOrderActive)) return;
            ChartPoint begin = new ChartPoint(Bars.Time[0], m_StopPrice);
            ChartPoint end = new ChartPoint(Bars.Time[0].AddMinutes(5), m_StopPrice);
            if (m_ProjectedEntryLine == null) {
                m_ProjectedEntryLine = DrwTrendLine.Create(begin, end);
                m_ProjectedEntryLine.Color = Color.DodgerBlue;
                m_ProjectedEntryLine.Style = ETLStyle.ToolDashed;
                m_ProjectedEntryLine.Size = 2;
                m_ProjectedEntryLine.ExtRight = true;
            } else {
                // Move the existing object instead of deleting/recreating it on
                // every tick. This keeps chart rendering out of the order path.
                m_ProjectedEntryLine.Begin = begin;
                m_ProjectedEntryLine.End = end;
            }

        }

        private void ClearProjectedEntryLine() {
            if (m_ProjectedEntryLine != null) { m_ProjectedEntryLine.Delete(); m_ProjectedEntryLine = null; }
            if (m_ProjectedEntryLabel != null) { m_ProjectedEntryLabel.Delete(); m_ProjectedEntryLabel = null; }
            ClearShiftProjectionLines();
        }

        private void UpdateSessionExitProjectionLines(
            ref ITrendLineObject stopLine, ref ITrendLineObject targetLine,
            double entryPrice, int direction, double tickSize) {
            double stopPrice = RoundToTick(entryPrice - direction *
                GetProtectiveStopLossTicks(tickSize, sessionRule: true) * tickSize, tickSize);
            UpdateShiftProjectionLine(ref stopLine, stopPrice,
                                      Color.Gray, ETLStyle.ToolDashed, 1);
            int targetTicks = GetSessionProfitTargetTicks(
                UpdateAndGetRealizedPnL(), tickSize);
            if (targetTicks == 0) {
                if (targetLine != null) { targetLine.Delete(); targetLine = null; }
                return;
            }
            double targetPrice = RoundToTick(
                entryPrice + direction * targetTicks * tickSize, tickSize);
            UpdateShiftProjectionLine(ref targetLine, targetPrice,
                                      Color.Gray, ETLStyle.ToolDashed, 1);
        }

        private void UpdateShiftProjectionLines(double tailPrice,
                                                double completionPrice,
                                                int direction,
                                                double tickSize) {
            UpdateShiftProjectionLine(ref m_ShiftTailLine, tailPrice,
                                      Color.DarkGray, ETLStyle.ToolDashed, 1);
            UpdateShiftProjectionLine(ref m_ShiftCompletionLine, completionPrice,
                                      Color.Green, ETLStyle.ToolSolid, 2);
            UpdateSessionExitProjectionLines(ref m_ShiftStopLine,
                                             ref m_ShiftTargetLine,
                                             completionPrice, direction, tickSize);

            string entryLabelText = direction > 0
                ? "MANUAL SHIFT BUY" : "MANUAL SHIFT SELL";
            ChartPoint entryPoint = new ChartPoint(Bars.Time[0], completionPrice);
            if (m_ProjectedEntryLabel == null) {
                m_ProjectedEntryLabel = DrwText.Create(entryPoint, entryLabelText);
                m_ProjectedEntryLabel.Size = 10;
                m_ProjectedEntryLabel.HStyle = ETextStyleH.Right;
            }
            m_ProjectedEntryLabel.Location = entryPoint;
            m_ProjectedEntryLabel.Text = entryLabelText;
            m_ProjectedEntryLabel.Color = Color.Black;
            m_ProjectedEntryLabel.VStyle = direction > 0
                ? ETextStyleV.Above
                : ETextStyleV.Below;
        }

        private void UpdateShiftProjectionLine(ref ITrendLineObject line,
                                               double price, Color color,
                                               ETLStyle style, int size) {
            try {
                ChartPoint begin = new ChartPoint(Bars.Time[0], price);
                ChartPoint end = new ChartPoint(Bars.Time[0].AddMinutes(5), price);
                ITrendLineObject target = line;
                if (target == null)
                    target = DrwTrendLine.Create(begin, end);
                else {
                    target.Begin = begin;
                    target.End = end;
                }
                if (target == null) return;
                line = target;
                target.ExtRight = true;
                target.Color = color;
                target.Style = style;
                target.Size = size;
            } catch (NullReferenceException) {
                line = null;
            }
        }

        private void ClearShiftProjectionLines() {
            if (m_ShiftTargetLine != null) {
                m_ShiftTargetLine.Delete();
                m_ShiftTargetLine = null;
            }
            if (m_ShiftStopLine != null) {
                m_ShiftStopLine.Delete();
                m_ShiftStopLine = null;
            }
            if (m_ShiftTailLine != null) {
                m_ShiftTailLine.Delete();
                m_ShiftTailLine = null;
            }
            if (m_ShiftCompletionLine != null) {
                m_ShiftCompletionLine.Delete();
                m_ShiftCompletionLine = null;
            }
        }

        private void UpdateHUD(bool force = false) {
            DateTime now = DateTime.UtcNow;
            bool drawingsReady = m_HUDLabel != null &&
                                 m_ControlsHintLabel != null &&
                                 m_ControlsActionHintLabel != null;
            if (!force && drawingsReady &&
                (now - m_LastHudRefreshAt).TotalMilliseconds < HudRefreshMilliseconds)
                return;
            m_LastHudRefreshAt = now;

            // Saved realized P&L plus live open P&L, shared across bid/ask
            // charts for this account, instrument, and history stream.
            double pnl = UpdateAndGetGlobalPnL();
            double tickSize = (double)Bars.Info.MinMove / Bars.Info.PriceScale; if (tickSize <= 0) tickSize = 0.25;
            string setupScope = GetEnabledSetupScope();
            // Always state the automation state explicitly.  The prior
            // watch-only text was ambiguous: it did not tell the trader that
            // automatic entries were still unarmed.
            string status = "UNARMED | " + setupScope;
            if (m_AutoEntryArmed)
                status = m_FourTickPinBarMode
                    ? "ARMED | WAITING FOR 4-TICK PIN BARS"
                    : Enable24EMABounceTrading && !EnablePinBarTrading && !Enable8EMABounceTrading
                        ? "ARMED | 24 EMA WATCH " + (m_ArmedDirection > 0 ? "BUY" : "SELL")
                        : m_ArmedDirection > 0 ? "ARMED BUY" : "ARMED SELL";
            if (m_BuyOrderActive)
                status = m_ActiveEntrySetup == EEntrySetup.Ema24Bounce
                    ? (m_AutoEntryArmed ? "ARMED | 24 EMA ENTRY BUY" : "24 EMA ENTRY BUY") :
                    m_ActiveEntrySetup == EEntrySetup.Ema8Bounce
                        ? (m_AutoEntryArmed ? "ARMED | 8 EMA ENTRY BUY" : "8 EMA ENTRY BUY") :
                    m_ActiveEntrySetup == EEntrySetup.ShiftProjection
                        ? "MANUAL | SHIFT ENTRY BUY"
                        : (m_AutoEntryArmed ? "ARMED | PIN ENTRY BUY" : "PIN ENTRY BUY");
            if (m_SellOrderActive)
                status = m_ActiveEntrySetup == EEntrySetup.Ema24Bounce
                    ? (m_AutoEntryArmed ? "ARMED | 24 EMA ENTRY SELL" : "24 EMA ENTRY SELL") :
                    m_ActiveEntrySetup == EEntrySetup.Ema8Bounce
                        ? (m_AutoEntryArmed ? "ARMED | 8 EMA ENTRY SELL" : "8 EMA ENTRY SELL") :
                    m_ActiveEntrySetup == EEntrySetup.ShiftProjection
                        ? "MANUAL | SHIFT ENTRY SELL"
                        : (m_AutoEntryArmed ? "ARMED | PIN ENTRY SELL" : "PIN ENTRY SELL");
            if (m_FourTickPinBarMode && m_AutoEntryArmed) {
                if (m_ActiveEntrySetup == EEntrySetup.PinBar)
                    status = "ARMED | 4-TICK PIN ENTRY " +
                             (m_BuyOrderActive ? "BUY" : "SELL");
                else if (!m_ShiftProjectionActive && GetActiveRangeTicks(tickSize) != 4)
                    status = "ARMED | 4-TICK PIN BARS REQUIRE 4-TICK RANGE";
            }
            if (StrategyInfo.MarketPosition != 0) {
                status = m_SessionProfitRuleActive
                    ? (m_LetSessionProfitRun ? "IN TRADE | OPPOSITE-COLOR CLOSE"
                                             : "IN TRADE | 1-BAR PROFIT")
                    : UseOppositeColorExitForProfits
                        ? "IN TRADE | LET PROFITS RUN"
                        : "IN TRADE | 5-TICK PROFIT";
            }
            if (m_KillModeActive)
                status = m_FlattenRequested
                    ? "FLATTENING"
                    : "UNARMED";
            bool sessionProfitPreview = m_ShiftProjectionActive || m_FourTickPinBarMode ||
                m_ActiveEntrySetup == EEntrySetup.PinBar;
            if (m_SessionProfitRuleActive && StrategyInfo.MarketPosition != 0)
                status += " | STOP " + m_ProtectiveStopPrice.ToString("0.########");
            else
                status += GetActiveRangeTicks(tickSize) > 0
                    ? " | STOP " + GetProtectiveStopLossTicks(tickSize, sessionProfitPreview) + "T"
                    : " | WAITING FOR RANGE";
            if (m_ClickFeedback != null && now < m_ClickFeedbackExpiresAt)
                status += " | " + m_ClickFeedback;
            string chartRole = IsAskChart ? "ASK / BUY ONLY" : "BID / SELL ONLY";
            string profitMode = m_SessionProfitRuleActive || sessionProfitPreview
                ? ((m_SessionProfitRuleActive ? m_LetSessionProfitRun
                    : GetSessionProfitTargetTicks(m_DayRealizedPnl, tickSize) == 0)
                    ? "OPPOSITE-COLOR CLOSE" : "1 BAR PROFIT")
                : UseOppositeColorExitForProfits
                    ? "LET RUN"
                    : "5T PROFIT";
            string dayPnlText = m_DayPnlReady
                ? string.Format("Day PnL: {0:C2} | Realized: {1:C2} | Open: {2:C2}", pnl, m_DayRealizedPnl, m_DayOpenPnl)
                : string.Format("Day PnL: LOADING HISTORY | Open: {0:C2}", m_DayOpenPnl);
            string strategyText = string.Format("{0} | {1} | {2} | {3}", status, chartRole, profitMode, dayPnlText);
            // MultiCharts lays out separate text objects according to the
            // chart's price scale. Keep the broker and strategy lines in one
            // object so their line spacing is identical on every chart.
            Color brokerStatusColor;
            string brokerText = GetBrokerStatusText(out brokerStatusColor);
            string text = brokerText + "\n" + strategyText;
            // Keep the status block clear of live pin/EMA projection labels.
            // GetStatusLabelPoint places this above ask/buy bars and below
            // bid/sell bars, so the same larger offset works on both sides.
            // This is a two-line block now. Anchor it slightly closer to
            // price than the controls block so a deliberate blank visual row
            // remains after "Esc+click: Flatten".
            ChartPoint hudPoint = GetStatusLabelPoint(tickSize, 13);
            bool layoutChanged = m_HudLayoutBar != Bars.CurrentBar;
            // MultiCharts can leave the previous text rasterized when a text
            // drawing is mutated during a live redraw. Replace the object on
            // actual status changes so an old status cannot overlap the new
            // one and appear as garbled HUD text.
            if (m_HUDLabel != null && m_LastHudText != null &&
                m_LastHudText != text) {
                m_HUDLabel.Delete();
                m_HUDLabel = null;
            }
            if (m_HUDLabel == null) {
                m_HUDLabel = DrwText.Create(hudPoint, text);
            }
            if (m_HUDLabel == null) return;
            m_HUDLabel.Size = 11;
            // In MultiCharts text drawings, Right keeps the visible left edge
            // at the shared chart point; Left aligns the right edges instead.
            m_HUDLabel.HStyle = ETextStyleH.Right;
            m_HUDLabel.VStyle = GetStatusLabelVerticalStyle();
            Color hudColor = brokerStatusColor == Color.Red ||
                             brokerStatusColor == Color.DarkOrange
                ? brokerStatusColor
                : (m_AutoEntryArmed ? Color.Green : Color.Black);
            m_HUDLabel.Text = text;
            m_LastHudText = text;
            // Reapply the color every refresh. MultiCharts can recreate a
            // drawing object while retaining this strategy instance's cache;
            // relying on m_LastHudColor then leaves the new object at its
            // default light-blue color instead of the intended black/green.
            m_HUDLabel.Color = hudColor;
            m_LastHudColor = hudColor;
            if (layoutChanged) m_HUDLabel.Location = hudPoint;
            UpdateControlsHintLabel(tickSize, layoutChanged);
            m_HudLayoutBar = Bars.CurrentBar;
        }

        private string GetEnabledSetupScope() {
            if (m_FourTickPinBarMode) return "4-TICK PB WATCH";
            string scope = "";
            if (EnablePinBarTrading) scope = "PB";
            if (Enable24EMABounceTrading)
                scope += (scope.Length > 0 ? " + " : "") + "24 EMA";
            if (Enable8EMABounceTrading)
                scope += (scope.Length > 0 ? " + " : "") + "8 EMA";
            return scope.Length > 0 ? scope + " WATCH" : "IDLE";
        }

        private ChartPoint GetStatusLabelPoint(double tickSize, int offsetTicks) {
            // Capture the anchor once per forming bar. Moving every text
            // drawing on every new high/low overwhelms MultiCharts' renderer
            // in fast markets and creates the visible smeared afterimage.
            if (m_HudAnchorBar != Bars.CurrentBar) {
                m_HudAnchorBar = Bars.CurrentBar;
                m_HudAnchorTime = Bars.Time[0];
                m_HudAnchorHigh = Bars.High[0];
                m_HudAnchorLow = Bars.Low[0];
            }
            double price = IsAskChart
                ? m_HudAnchorHigh + (offsetTicks * tickSize)
                : m_HudAnchorLow - (offsetTicks * tickSize);
            return new ChartPoint(m_HudAnchorTime, price);
        }

        private ETextStyleV GetStatusLabelVerticalStyle() {
            return IsAskChart ? ETextStyleV.Above : ETextStyleV.Below;
        }

        private string GetBrokerStatusText(out Color color) {
            string text;
            int workingOrders = 0;
            string brokerName = GetBrokerStatusName();
            var tradeManager = TradeManager;
            if (tradeManager == null || tradeManager.TradingData == null ||
                tradeManager.TradingData.Orders == null) {
                text = brokerName + ": TRACKER UNAVAILABLE";
                color = Color.DarkOrange;
            } else {
                try {
                    tradeManager.ProcessEvents();
                    var orders = tradeManager.TradingData.Orders.Items;
                    if (orders != null) {
                        foreach (var order in orders) {
                            if (!IsThisStrategyOrder(order.StrategyName, order.Name)) continue;
                            RememberStrategyBrokerScope(order.Profile, order.Account,
                                                        GetTrackerSymbol(order));
                            if (IsWorkingOrder((int)order.State)) workingOrders++;
                        }
                    }

                    bool brokerPositionAvailable;
                    int brokerPosition = GetBrokerPositionForStrategy(
                        out brokerPositionAvailable);
                    if (!brokerPositionAvailable) {
                        int strategyPosition = StrategyInfo.MarketPosition;
                        if (strategyPosition > 0) {
                            text = string.Format(
                                "{0}: LONG {1} FILLED (SIGNAL) | {2} WORKING | SCOPE PENDING",
                                brokerName, strategyPosition, workingOrders);
                            color = Color.Navy;
                        } else if (strategyPosition < 0) {
                            text = string.Format(
                                "{0}: SHORT {1} FILLED (SIGNAL) | {2} WORKING | SCOPE PENDING",
                                brokerName, Math.Abs(strategyPosition), workingOrders);
                            color = Color.Maroon;
                        } else {
                            text = string.Format("{0}: SCOPE PENDING | {1} WORKING",
                                                 brokerName, workingOrders);
                            color = Color.Black;
                        }
                    } else if (brokerPosition > 0) {
                        text = string.Format("{0}: LONG {1} | {2} WORKING",
                                             brokerName, brokerPosition, workingOrders);
                        color = Color.Navy;
                    } else if (brokerPosition < 0) {
                        text = string.Format("{0}: SHORT {1} | {2} WORKING",
                                             brokerName, Math.Abs(brokerPosition), workingOrders);
                        color = Color.Maroon;
                    } else {
                        text = string.Format("{0}: FLAT | {1} WORKING",
                                             brokerName, workingOrders);
                        color = Color.Black;
                    }
                } catch (Exception ex) {
                    Output.WriteLine("RangeBarTrading broker-status error: " + ex.Message);
                    text = brokerName + ": TRACKER ERROR";
                    color = Color.Red;
                }
            }

            return text;
        }

        private void UpdateControlsHintLabel(double tickSize, bool layoutChanged) {
            const string controlText = "L-click stop marker: Break-even\nF1+Click:\nF2+Click:\nF3+Click:\nF4+Click:\nShift+click:\nCtrl+click:\nF11+click:\nEsc+click:";
            // MultiCharts trims ordinary leading spaces. Non-breaking spaces
            // preserve the action-column offset and keep every action aligned.
            const string actionPadding =
                "\u00A0\u00A0\u00A0\u00A0\u00A0\u00A0\u00A0\u00A0" +
                "\u00A0\u00A0\u00A0\u00A0\u00A0\u00A0\u00A0\u00A0" +
                "\u00A0\u00A0\u00A0\u00A0\u00A0\u00A0\u00A0\u00A0" +
                "\u00A0\u00A0\u00A0\u00A0";
            // The first row is intentionally self-contained in controlText.
            // The remaining rows retain their shared action-column alignment.
            string actionText = actionPadding + "\n" +
                                actionPadding + (EnablePinBarTrading ? "PB ON" : "PB OFF") + "\n" +
                                actionPadding + (Enable24EMABounceTrading ? "24 EMA ON" : "24 EMA OFF") + "\n" +
                                actionPadding + (Enable8EMABounceTrading ? "8 EMA ON" : "8 EMA OFF") + "\n" +
                                actionPadding + "EMA Profit: " +
                                (UseOppositeColorExitForProfits ? "LET RUN" : "5T PROFIT") + "\n" +
                                actionPadding + "Manual\n" +
                                actionPadding + "24 EMA Arm/Disarm or Flatten\n" +
                                actionPadding + "Toggle HUD\n" +
                                actionPadding + "Flatten";
            ChartPoint point = GetStatusLabelPoint(tickSize, 18);
            if (m_ControlsHintLabel == null) {
                m_ControlsHintLabel = DrwText.Create(point, controlText);
            }
            if (m_ControlsHintLabel == null) return;
            m_ControlsHintLabel.Size = 8;
            // Right alignment in MultiCharts places the visible left edge at
            // the chart point, matching the paper-trader status label.
            m_ControlsHintLabel.HStyle = ETextStyleH.Right;
            m_ControlsHintLabel.VStyle = GetStatusLabelVerticalStyle();
            if (layoutChanged) m_ControlsHintLabel.Location = point;
            m_ControlsHintLabel.Color = Color.DarkSlateGray;

            if (m_ControlsActionHintLabel == null) {
                m_ControlsActionHintLabel = DrwText.Create(point, actionText);
            }
            if (m_ControlsActionHintLabel == null) return;
            m_ControlsActionHintLabel.Size = 8;
            m_ControlsActionHintLabel.HStyle = ETextStyleH.Right;
            m_ControlsActionHintLabel.VStyle = GetStatusLabelVerticalStyle();
            if (layoutChanged) m_ControlsActionHintLabel.Location = point;
            if (m_LastControlsActionText != actionText) {
                m_ControlsActionHintLabel.Text = actionText;
                m_LastControlsActionText = actionText;
            }
            m_ControlsActionHintLabel.Color = Color.DarkSlateGray;
        }

        private string GetBrokerStatusName() {
            if (!string.IsNullOrEmpty(m_StrategyBrokerProfile))
                return m_StrategyBrokerProfile.ToUpperInvariant();

            try {
                var tradeManager = TradeManager;
                if (tradeManager == null || tradeManager.TradingProfiles == null)
                    return "BROKER";
                var tradingProfiles = tradeManager.TradingProfiles;
                foreach (var tradingProfile in tradingProfiles) {
                    if (tradingProfile == null || string.IsNullOrEmpty(tradingProfile.Name))
                        continue;
                    if (tradingProfile.Name.IndexOf("paper", StringComparison.OrdinalIgnoreCase) >= 0)
                        return tradingProfile.Name.ToUpperInvariant();
                }
                if (tradingProfiles.Length == 1 && tradingProfiles[0] != null &&
                    !string.IsNullOrEmpty(tradingProfiles[0].Name))
                    return tradingProfiles[0].Name.ToUpperInvariant();
            } catch (Exception ex) {
                Output.WriteLine("RangeBarTrading broker-name refresh error: " +
                                 ex.Message);
            }
            return "BROKER";
        }

        private double GetAngle(double valCurrent, double valOld, int barsBack, double tickSize) {
            double rise = valCurrent - valOld;
            double run = (double)barsBack * tickSize; 
            return Math.Atan2(rise, run) * (180.0 / Math.PI);
        }

        protected override void Destroy() {
            if (s_LastActiveChart == this) s_LastActiveChart = null;
            RemoveGlobalPnLContributor();
            ClearTradingDrawings();
        }

        // BEGIN HISTORY PNL METHODS
        private double UpdateAndGetGlobalPnL() {
            DateTime day = DateTime.Now.Date;
            var snapshot = m_HistoryWriter.RequestDayPnl(TradeHistoryDirectory, Profile ?? "", Account ?? "",
                Bars.Info.Name, TradeHistoryStream, day);
            double pointValue = Bars.Info.BigPointValue;
            string group = TradeHistoryDirectory + "|" + Uri.EscapeDataString(Profile ?? "") + "|" +
                Uri.EscapeDataString(Account ?? "") + "|" + Uri.EscapeDataString(Bars.Info.Name) + "|" + TradeHistoryStream;
            double range = RangeSizeTicks > 0 ? RangeSizeTicks : m_AutoRangeTicks;
            string position = (IsAskChart ? "ask" : "bid") + "|" + range.ToString("R", System.Globalization.CultureInfo.InvariantCulture);
            bool isOpen = StrategyInfo.MarketPosition != 0;
            double open = isOpen ? CurrentPosition.OpenProfit : 0;
            var total = s_DayPnl.Update(this, group, position, day, isOpen, open, pointValue, snapshot);
            m_DayPnlReady = snapshot != null && total.Ready && pointValue > 0;
            m_DayRealizedPnl = total.Realized; m_DayOpenPnl = total.Open;
            return total.Total;
        }

        private double UpdateAndGetRealizedPnL() {
            UpdateAndGetGlobalPnL();
            return m_DayRealizedPnl;
        }

        private bool IsDailyPnlEntryReady() {
            double realizedPnl = UpdateAndGetRealizedPnL();
            if (m_DayPnlReady && StrategyInfo.MarketPosition == 0) {
                m_FlatSessionPnlSnapshot = realizedPnl;
                m_HasFlatSessionPnlSnapshot = true;
            }
            if (!m_DayPnlReady) SetClickFeedback("ENTRY WAITING | LOADING DAY PNL");
            return m_DayPnlReady;
        }

        private void RemoveGlobalPnLContributor() { s_DayPnl.Remove(this); }
        // END HISTORY PNL METHODS

    }
    // BEGIN RANGE BAR JOURNAL -- generated into each standalone study by tools/sync_range_bar_journal.py.
    // Closed trades use compact version 4; unfinished version 3 and legacy versions 1/2 remain readable.
    internal sealed class RangeBarJournalRecord {
        public string EventId = Guid.NewGuid().ToString("N"), TradeId = "", Kind = "", Target = "";
        public string Setup = "unknown", Profile = "", Account = "", Symbol = "", Stream = "default", Role = "";
        public DateTime Observed, BarTime, FillBarTime, PreviousBarTime;
        public int Side, Quantity, BarNumber, FillBarNumber;
        public double Price, Open, High, Low, Close, RangeTicks, TickSize;
        public uint TickId, FillTickId;
        public double SubmittedPrice, PreviousOpen, PreviousHigh, PreviousLow, PreviousClose;
        public bool FinalBar;
        public string AppliedUpdates = "";
        public RangeBarJournalRecord FillAnchor;
        public RangeBarJournalRecord Copy() {
            var copy = (RangeBarJournalRecord)MemberwiseClone();
            copy.FillAnchor = FillAnchor == null ? null : FillAnchor.Copy();
            return copy;
        }
    }
    internal static class RangeBarJournal {
        private static readonly System.Globalization.CultureInfo CI = System.Globalization.CultureInfo.InvariantCulture;
        private static string S(string value) { return Uri.EscapeDataString(value ?? ""); }
        private static string D(double value) { return value.ToString("R", CI); }
        private static string EncodeLegacy(RangeBarJournalRecord r) {
            return string.Join("\t", new[] {"RBJ1", S(r.EventId), S(r.TradeId), S(r.Kind), S(r.Target), S(r.Setup),
                S(r.Profile), S(r.Account), S(r.Symbol), S(r.Stream), S(r.Role),
                r.Observed.ToString("o", CI), r.BarTime.ToString("o", CI), r.Side.ToString(CI), r.Quantity.ToString(CI),
                D(r.Price), r.BarNumber.ToString(CI), r.TickId.ToString(CI), D(r.Open), D(r.High), D(r.Low), D(r.Close),
                D(r.RangeTicks), D(r.TickSize), r.FinalBar ? "1" : "0", r.FillBarTime.ToString("o", CI), r.FillBarNumber.ToString(CI),
                r.FillTickId.ToString(CI), D(r.SubmittedPrice), r.PreviousBarTime.ToString("o", CI), D(r.PreviousOpen),
                D(r.PreviousHigh), D(r.PreviousLow), D(r.PreviousClose)});
        }
        private static RangeBarJournalRecord DecodeLegacy(string line) {
            string[] p = line.Split('\t');
            if (p.Length != 34 || p[0] != "RBJ1") throw new FormatException("Unsupported journal row");
            var r = new RangeBarJournalRecord {
                EventId = Uri.UnescapeDataString(p[1]), TradeId = Uri.UnescapeDataString(p[2]), Kind = Uri.UnescapeDataString(p[3]),
                Target = Uri.UnescapeDataString(p[4]), Setup = Uri.UnescapeDataString(p[5]), Profile = Uri.UnescapeDataString(p[6]),
                Account = Uri.UnescapeDataString(p[7]), Symbol = Uri.UnescapeDataString(p[8]), Stream = Uri.UnescapeDataString(p[9]), Role = Uri.UnescapeDataString(p[10]),
                Observed = DateTime.Parse(p[11], CI, System.Globalization.DateTimeStyles.RoundtripKind),
                BarTime = DateTime.Parse(p[12], CI, System.Globalization.DateTimeStyles.RoundtripKind),
                Side = int.Parse(p[13], CI), Quantity = int.Parse(p[14], CI), Price = double.Parse(p[15], CI),
                BarNumber = int.Parse(p[16], CI), TickId = uint.Parse(p[17], CI), Open = double.Parse(p[18], CI),
                High = double.Parse(p[19], CI), Low = double.Parse(p[20], CI), Close = double.Parse(p[21], CI),
                RangeTicks = double.Parse(p[22], CI), TickSize = double.Parse(p[23], CI), FinalBar = p[24] == "1", FillBarTime = DateTime.Parse(p[25], CI, System.Globalization.DateTimeStyles.RoundtripKind),
                FillBarNumber = int.Parse(p[26], CI), FillTickId = uint.Parse(p[27], CI), SubmittedPrice = double.Parse(p[28], CI), PreviousBarTime = DateTime.Parse(p[29], CI, System.Globalization.DateTimeStyles.RoundtripKind),
                PreviousOpen = double.Parse(p[30], CI), PreviousHigh = double.Parse(p[31], CI),
                PreviousLow = double.Parse(p[32], CI), PreviousClose = double.Parse(p[33], CI)
            };
            if (string.IsNullOrEmpty(r.EventId) || string.IsNullOrEmpty(r.TradeId) ||
                (r.Kind != "entry" && r.Kind != "exit" && r.Kind != "bar") ||
                (r.Side != 1 && r.Side != -1) || r.Quantity <= 0 || double.IsNaN(r.Price) || double.IsInfinity(r.Price))
                throw new FormatException("Invalid journal values");
            return r;
        }
        private const string CompactBegin = "BEGIN RANGE BAR TRADE (RBJ4)";
        private const string TradeBegin = "BEGIN RANGE BAR TRADE (RBJ3)";
        private const string TradeEnd = "END RANGE BAR TRADE";
        private const string Begin = "BEGIN RANGE BAR EVENT (RBJ2)";
        private const string End = "END RANGE BAR EVENT";
        private static readonly string[] Fields = {
            "Event ID", "Trade ID", "Event", "Annotation target ID", "Trade type", "Broker profile", "Account", "Instrument",
            "Stream", "Chart", "Confirmation received", "Annotation bar time", "Action", "Quantity", "Confirmed price",
            "Annotation bar number", "Annotation tick ID", "Bar open", "Bar high", "Bar low", "Bar close", "Range ticks",
            "Tick size", "Bar finalized", "Fill observation bar time", "Fill observation bar number", "Fill observation tick ID",
            "Submitted entry stop price", "Previous bar time", "Previous bar open", "Previous bar high", "Previous bar low", "Previous bar close"
        };
        private static string Quote(string value) {
            return "\"" + value.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\r", "\\r")
                .Replace("\n", "\\n").Replace("\t", "\\t") + "\"";
        }
        private static string Unquote(string value) {
            if (value.Length < 2 || value[0] != '"' || value[value.Length - 1] != '"')
                throw new FormatException("Expected quoted journal text");
            var result = new System.Text.StringBuilder();
            for (int i = 1; i < value.Length - 1; i++) {
                char c = value[i];
                if (c == '\\') {
                    if (++i >= value.Length - 1) throw new FormatException("Incomplete text escape");
                    c = value[i];
                    if (c == 'n') c = '\n'; else if (c == 'r') c = '\r'; else if (c == 't') c = '\t';
                    else if (c != '\\' && c != '"') throw new FormatException("Unknown text escape");
                } else if (c == '"') throw new FormatException("Unescaped quotation mark");
                result.Append(c);
            }
            return result.ToString();
        }
        public static string Encode(RangeBarJournalRecord record) {
            string[] values = EncodeLegacy(record).Split('\t');
            var text = new System.Text.StringBuilder(Begin + "\r\n");
            for (int i = 1; i < values.Length; i++) {
                string value = values[i];
                if (i <= 10) value = Quote(Uri.UnescapeDataString(value));
                if (i == 3) value = record.Kind == "bar" ? "BAR UPDATE" : record.Kind.ToUpperInvariant();
                if (i == 13) value = record.Side > 0 ? "BUY" : "SELL";
                if (i == 24) value = record.FinalBar ? "yes" : "no";
                text.Append("  ").Append(Fields[i - 1]).Append(": ").Append(value).Append("\r\n");
            }
            if (record.FillAnchor != null) Field(text, "Fill bar anchor", Quote(EncodeAnchor(record.FillAnchor)));
            return text.Append(End).ToString();
        }
        public static RangeBarJournalRecord Decode(string text) {
            if (text.StartsWith("RBJ1\t", StringComparison.Ordinal)) return DecodeLegacy(text);
            string[] lines = text.Replace("\r\n", "\n").Split('\n');
            if (lines.Length < 2 || lines[0] != Begin || lines[lines.Length - 1] != End)
                throw new FormatException("Incomplete journal event");
            var values = new Dictionary<string, string>(StringComparer.Ordinal);
            for (int i = 1; i < lines.Length - 1; i++) {
                string line = lines[i].Trim();
                int colon = line.IndexOf(':');
                if (colon <= 0) throw new FormatException("Invalid journal field");
                string key = line.Substring(0, colon);
                if (values.ContainsKey(key)) throw new FormatException("Duplicate journal field");
                values[key] = line.Substring(colon + 1).Trim();
            }
            string anchorText;
            values.TryGetValue("Fill bar anchor", out anchorText);
            values.Remove("Fill bar anchor");
            if (values.Count != Fields.Length) throw new FormatException("Incomplete journal fields");
            var parts = new string[Fields.Length + 1]; parts[0] = "RBJ1";
            for (int i = 1; i < parts.Length; i++) {
                string value;
                if (!values.TryGetValue(Fields[i - 1], out value)) throw new FormatException("Missing journal field");
                if (i == 3) {
                    if (value == "ENTRY") value = "entry"; else if (value == "EXIT") value = "exit";
                    else if (value == "BAR UPDATE") value = "bar"; else throw new FormatException("Invalid event kind");
                    value = S(value);
                } else if (i <= 10) value = S(Unquote(value));
                if (i == 13) {
                    if (value == "BUY") value = "1"; else if (value == "SELL") value = "-1";
                    else throw new FormatException("Invalid action");
                }
                if (i == 24) {
                    if (value == "yes") value = "1"; else if (value == "no") value = "0";
                    else throw new FormatException("Invalid finalization flag");
                }
                parts[i] = value;
            }
            var decoded = DecodeLegacy(string.Join("\t", parts));
            if (anchorText != null) decoded.FillAnchor = DecodeAnchor(decoded, Unquote(anchorText));
            return decoded;
        }
        public static string Hash(string value) {
            using (var hash = System.Security.Cryptography.SHA256.Create())
                return BitConverter.ToString(hash.ComputeHash(System.Text.Encoding.UTF8.GetBytes(value))).Replace("-", "");
        }
        public static string FileName(string directory, string scope) {
            return System.IO.Path.Combine(directory, "rangebar-" + Hash(scope).Substring(0, 24) + ".txt");
        }
        public static string ScopeKey(RangeBarJournalRecord r) {
            return Uri.EscapeDataString(r.Profile) + "|" + Uri.EscapeDataString(r.Account) + "|" +
                Uri.EscapeDataString(r.Symbol) + "|" + Uri.EscapeDataString(r.Stream) + "|" + r.Role + "|" + r.RangeTicks.ToString("R", CI);
        }
        public static bool IsDailyFile(string path) {
            string name = System.IO.Path.GetFileNameWithoutExtension(path);
            DateTime day;
            return name.Length > 11 && name[name.Length - 11] == '-' && DateTime.TryParseExact(
                name.Substring(name.Length - 10), "yyyy-MM-dd", CI, System.Globalization.DateTimeStyles.None, out day);
        }
        public static string DailyFileName(string streamPath, DateTime entryTime) {
            if (entryTime == DateTime.MinValue) throw new InvalidOperationException("History entry has no date.");
            if (entryTime.Kind == DateTimeKind.Utc) entryTime = entryTime.ToLocalTime();
            return System.IO.Path.Combine(System.IO.Path.GetDirectoryName(streamPath),
                "RangeBar--history-" + entryTime.ToString("yyyy-MM-dd", CI) + ".txt");
        }
        public static string[] StreamFiles(string streamPath) {
            var files = new List<string>();
            string directory = System.IO.Path.GetDirectoryName(streamPath);
            if (!System.IO.Directory.Exists(directory)) return files.ToArray();
            string prefix = System.IO.Path.GetFileNameWithoutExtension(streamPath) + "-";
            foreach (string path in HistoryFiles(directory))
                if (IsDailyFile(path) && (System.IO.Path.GetFileName(path).StartsWith("RangeBar--history-", StringComparison.OrdinalIgnoreCase) ||
                    System.IO.Path.GetFileName(path).StartsWith(prefix, StringComparison.OrdinalIgnoreCase))) files.Add(path);
            files.Sort(StringComparer.OrdinalIgnoreCase);
            if (System.IO.File.Exists(streamPath) || System.IO.File.Exists(System.IO.Path.ChangeExtension(streamPath, ".rbj")))
                files.Add(streamPath);
            return files.ToArray();
        }
        public static void SplitDaily(string streamPath) {
            if (IsDailyFile(streamPath) && System.IO.Path.GetFileName(streamPath).StartsWith("RangeBar--history-", StringComparison.OrdinalIgnoreCase)) {
                Consolidate(streamPath); return;
            }
            if (!IsDailyFile(streamPath)) {
                string directory = System.IO.Path.GetDirectoryName(streamPath);
                if (System.IO.Directory.Exists(directory)) foreach (string file in System.IO.Directory.GetFiles(directory,
                    System.IO.Path.GetFileNameWithoutExtension(streamPath) + "-*.txt"))
                    if (IsDailyFile(file)) SplitDaily(file);
            }
            string legacy = System.IO.Path.ChangeExtension(streamPath, ".rbj");
            if (!System.IO.File.Exists(streamPath) && !System.IO.File.Exists(legacy)) return;
            using (var mutex = new System.Threading.Mutex(false, "Local\\RangeBarJournal-" + Hash(System.IO.Path.GetFullPath(streamPath).ToUpperInvariant()))) {
                bool locked = false;
                try {
                    try { locked = mutex.WaitOne(1000); } catch (System.Threading.AbandonedMutexException) { locked = true; }
                    if (!locked) throw new System.IO.IOException("Journal writer busy");
                    var history = new List<RangeBarJournalRecord>(); var seen = new HashSet<string>(StringComparer.Ordinal);
                    ReadFile(streamPath, history, seen, true); ReadFile(legacy, history, seen, true);
                    var fills = Fills(history);
                    if (fills.Count == 0) return;
                    var dates = new Dictionary<string, DateTime>(StringComparer.Ordinal);
                    foreach (var fill in fills) if (fill.Kind == "entry") {
                        DateTime date;
                        if (!dates.TryGetValue(fill.TradeId, out date) || fill.Observed < date) dates[fill.TradeId] = fill.Observed;
                    }
                    var groups = new Dictionary<string, List<RangeBarJournalRecord>>(StringComparer.OrdinalIgnoreCase);
                    foreach (var fill in fills) {
                        DateTime date;
                        if (!dates.TryGetValue(fill.TradeId, out date)) date = fill.Observed;
                        string path = DailyFileName(streamPath, date);
                        List<RangeBarJournalRecord> group;
                        if (!groups.TryGetValue(path, out group)) { group = new List<RangeBarJournalRecord>(); groups[path] = group; }
                        group.Add(fill);
                    }
                    foreach (var group in groups) MergeDaily(group.Key, group.Value);
                    // Only remove the legacy files after every dated file was durably saved.
                    // A partial migration is safe to retry: event IDs deduplicate the copies.
                    if (System.IO.File.Exists(streamPath)) System.IO.File.Delete(streamPath);
                    if (System.IO.File.Exists(legacy)) System.IO.File.Delete(legacy);
                } finally { if (locked) mutex.ReleaseMutex(); }
            }
        }
        private static void MergeDaily(string path, List<RangeBarJournalRecord> records) {
            using (var mutex = new System.Threading.Mutex(false, "Local\\RangeBarJournal-" + Hash(System.IO.Path.GetFullPath(path).ToUpperInvariant()))) {
                bool locked = false;
                try {
                    try { locked = mutex.WaitOne(1000); } catch (System.Threading.AbandonedMutexException) { locked = true; }
                    if (!locked) throw new System.IO.IOException("Daily journal writer busy");
                    var history = new List<RangeBarJournalRecord>(); var seen = new HashSet<string>(StringComparer.Ordinal);
                    ReadFile(path, history, seen, true);
                    foreach (var r in records) if (seen.Add(r.EventId)) history.Add(r.Copy());
                    SaveGrouped(path, history);
                } finally { if (locked) mutex.ReleaseMutex(); }
            }
        }
        public static string[] HistoryFiles(string directory) {
            var files = new List<string>();
            if (!System.IO.Directory.Exists(directory)) return files.ToArray();
            foreach (string path in System.IO.Directory.GetFiles(directory)) {
                if (!System.IO.Path.GetFileName(path).StartsWith("rangebar-", StringComparison.OrdinalIgnoreCase)) continue;
                string extension = System.IO.Path.GetExtension(path);
                if (string.Equals(extension, ".txt", StringComparison.OrdinalIgnoreCase)) files.Add(path);
                else if (string.Equals(extension, ".rbj", StringComparison.OrdinalIgnoreCase) &&
                    !System.IO.File.Exists(System.IO.Path.ChangeExtension(path, ".txt"))) files.Add(path);
            }
            files.Sort(StringComparer.OrdinalIgnoreCase);
            return files.ToArray();
        }
        public static List<RangeBarJournalRecord> Read(string path) {
            var result = new List<RangeBarJournalRecord>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            // Consolidated .txt snapshots are authoritative; retain any additional legacy events.
            ReadFile(path, result, seen);
            if (string.Equals(System.IO.Path.GetExtension(path), ".txt", StringComparison.OrdinalIgnoreCase))
                ReadFile(System.IO.Path.ChangeExtension(path, ".rbj"), result, seen);
            return result;
        }
        private static void ReadFile(string path, List<RangeBarJournalRecord> result, HashSet<string> seen, bool strict = false) {
            if (!System.IO.File.Exists(path)) return;
            string contents;
            try {
                using (var file = new System.IO.FileStream(path, System.IO.FileMode.Open, System.IO.FileAccess.Read, System.IO.FileShare.ReadWrite | System.IO.FileShare.Delete))
                using (var reader = new System.IO.StreamReader(file, System.Text.Encoding.UTF8)) contents = reader.ReadToEnd();
            } catch (System.IO.FileNotFoundException) { return; }
              catch (System.IO.DirectoryNotFoundException) { return; }
            // Only newline-terminated rows/blocks are committed. A later BEGIN abandons a torn block.
            int end = contents.LastIndexOf('\n');
            if (strict && (end < 0 || contents.Substring(end + 1).Trim().Length > 0))
                throw new System.IO.IOException("History has an incomplete final line; original preserved.");
            if (end < 0) return;
            System.Text.StringBuilder block = null;
            foreach (string row in contents.Substring(0, end).Split('\n')) {
                string line = row.TrimEnd('\r');
                if (line == Begin || line == TradeBegin || line == CompactBegin) {
                    if (strict && block != null) throw new System.IO.IOException("History has an incomplete block; original preserved.");
                    block = new System.Text.StringBuilder(line); continue; }
                if ((line == End || line == TradeEnd) && block != null) {
                    block.Append('\n').Append(line);
                    AddDecoded(block.ToString(), result, seen, strict); block = null;
                } else if (line.StartsWith("RBJ1\t", StringComparison.Ordinal)) {
                    block = null; AddDecoded(line, result, seen, strict);
                } else if (block != null) block.Append('\n').Append(line);
                else if (strict && (line.StartsWith("BEGIN RANGE BAR", StringComparison.Ordinal) || line.StartsWith("RBJ", StringComparison.Ordinal)))
                    throw new System.IO.IOException("Unrecognized history version; original preserved.");
            }
            if (strict && block != null) throw new System.IO.IOException("History has an incomplete block; original preserved.");
        }
        private static void AddDecoded(string text, List<RangeBarJournalRecord> result, HashSet<string> seen, bool strict = false) {
            try {
                if (text.StartsWith(CompactBegin, StringComparison.Ordinal)) {
                    foreach (var r in DecodeCompact(text)) if (seen.Add(r.EventId)) result.Add(r);
                } else if (text.StartsWith(TradeBegin, StringComparison.Ordinal)) {
                    foreach (var r in DecodeTrade(text)) if (seen.Add(r.EventId)) result.Add(r);
                } else { var r = Decode(text); if (seen.Add(r.EventId)) result.Add(r); }
            }
            catch (FormatException ex) { if (strict) throw new System.IO.IOException("Invalid history record; original preserved.", ex); }
            catch (OverflowException ex) { if (strict) throw new System.IO.IOException("Invalid history values; original preserved.", ex); }
        }
        private static bool HasUpdate(RangeBarJournalRecord record, string id) {
            foreach (string saved in (record.AppliedUpdates ?? "").Split(',')) if (saved == id) return true;
            return false;
        }
        private static void FoldUpdate(RangeBarJournalRecord target, RangeBarJournalRecord update) {
            if (HasUpdate(target, update.EventId)) return;
            target.AppliedUpdates = string.IsNullOrEmpty(target.AppliedUpdates) ? update.EventId : target.AppliedUpdates + "," + update.EventId;
            // A stale observation must not replace a newer/finalized bar snapshot.
            if (update.FillAnchor != null && (target.FillAnchor == null ||
                ((!target.FillAnchor.FinalBar || update.FillAnchor.FinalBar) && update.FillAnchor.BarTime >= target.FillAnchor.BarTime)))
                target.FillAnchor = update.FillAnchor.Copy();
            if ((target.FinalBar && !update.FinalBar) || update.BarTime < target.BarTime) return;
            target.BarTime = update.BarTime; target.TickId = update.TickId; target.Open = update.Open; target.High = update.High;
            target.Low = update.Low; target.Close = update.Close; target.FinalBar = update.FinalBar;
            target.PreviousBarTime = update.PreviousBarTime; target.PreviousOpen = update.PreviousOpen;
            target.PreviousHigh = update.PreviousHigh; target.PreviousLow = update.PreviousLow; target.PreviousClose = update.PreviousClose;
        }
        public static List<RangeBarJournalRecord> Fills(List<RangeBarJournalRecord> events) {
            var fills = new List<RangeBarJournalRecord>();
            var byId = new Dictionary<string, RangeBarJournalRecord>();
            foreach (var r in events) if (r.Kind == "entry" || r.Kind == "exit") {
                if (byId.ContainsKey(r.EventId)) continue;
                var copy = r.Copy(); fills.Add(copy); byId[r.EventId] = copy;
            }
            // Resolve targets independently of enumeration order, including updates before an entry row.
            foreach (var r in events) if (r.Kind == "bar") {
                RangeBarJournalRecord target;
                if (byId.TryGetValue(r.Target, out target) && target.TradeId == r.TradeId) FoldUpdate(target, r);
            }
            return fills;
        }
        public static RangeBarJournalRecord OpenTrade(List<RangeBarJournalRecord> events, out int remaining) {
            var entries = new Dictionary<string, RangeBarJournalRecord>();
            var quantities = new Dictionary<string, int>();
            foreach (var r in Fills(events)) {
                int quantity; quantities.TryGetValue(r.TradeId, out quantity);
                if (r.Kind == "entry") { entries[r.TradeId] = r; quantity += r.Quantity; }
                else quantity -= r.Quantity;
                quantities[r.TradeId] = quantity;
            }
            RangeBarJournalRecord open = null; remaining = 0;
            foreach (var pair in quantities) if (pair.Value > 0 && entries.ContainsKey(pair.Key)) {
                if (open != null) throw new InvalidOperationException("Multiple open journal trades: use a unique TradeHistoryStream per signal instance.");
                open = entries[pair.Key]; remaining = pair.Value;
            }
            return open;
        }
        private static void Field(System.Text.StringBuilder text, string name, string value) {
            text.Append("  ").Append(name).Append(": ").Append(value).Append("\r\n");
        }
        private static string TimeText(DateTime time) { return time.ToString("o", CI); }
        private static string TradeText(List<RangeBarJournalRecord> group) {
            var entry = new List<RangeBarJournalRecord>(); var exit = new List<RangeBarJournalRecord>();
            int entered = 0, exited = 0; double entryCost = 0, exitCost = 0;
            bool finalized = true;
            foreach (var fill in group) {
                if (fill.Kind == "entry") { entry.Add(fill); entered += fill.Quantity; entryCost += fill.Quantity * fill.Price; }
                else { exit.Add(fill); exited += fill.Quantity; exitCost += fill.Quantity * fill.Price; }
                finalized &= fill.FinalBar;
            }
            var common = entry.Count > 0 ? entry[0] : group[0];
            string status = entry.Count == 0 ? "ENTRY UNKNOWN" : exited == 0 ? "OPEN" :
                exited < entered ? "PARTIALLY CLOSED" : "CLOSED";
            if (exited > entered && entry.Count > 0) status = "QUANTITY MISMATCH";
            var text = new System.Text.StringBuilder(TradeBegin + "\r\n");
            Field(text, "Trade ID", Quote(common.TradeId)); Field(text, "Status", status);
            Field(text, "Trade type", Quote(common.Setup));
            Field(text, "Direction", entry.Count == 0 ? "UNKNOWN ENTRY" : common.Side > 0 ? "LONG" : "SHORT");
            Field(text, "Broker profile", Quote(common.Profile)); Field(text, "Account", Quote(common.Account));
            Field(text, "Instrument", Quote(common.Symbol)); Field(text, "Stream", Quote(common.Stream)); Field(text, "Chart", Quote(common.Role));
            Field(text, "Entry time", entry.Count > 0 ? TimeText(entry[0].Observed) : "unknown");
            Field(text, "Entry price", entered > 0 ? D(entryCost / entered) : "unknown");
            Field(text, "Entry quantity", entered.ToString(CI));
            Field(text, "Exit time", exit.Count > 0 && (status == "CLOSED" || entry.Count == 0) ? TimeText(exit[exit.Count - 1].Observed) : "pending");
            Field(text, "Exit price", exited > 0 ? D(exitCost / exited) : "pending"); Field(text, "Exit quantity", exited.ToString(CI));
            Field(text, "Remaining quantity", entry.Count > 0 ? Math.Max(0, entered - exited).ToString(CI) : "unknown");
            Field(text, "Bar details", finalized ? "FINAL" : "PENDING");
            Field(text, "Range ticks", D(common.RangeTicks)); Field(text, "Tick size", D(common.TickSize));
            // FIFO only within this known trade ID; report realized price movement before fees.
            int lot = 0, used = 0, matched = 0; double result = 0;
            foreach (var close in exit) {
                int remaining = close.Quantity;
                while (remaining > 0 && lot < entry.Count) {
                    var open = entry[lot];
                    if (open.Side == close.Side) break;
                    int quantity = Math.Min(remaining, open.Quantity - used);
                    result += open.Side * (close.Price - open.Price) * quantity;
                    matched += quantity; remaining -= quantity; used += quantity;
                    if (used == open.Quantity) { lot++; used = 0; }
                }
            }
            if (status == "CLOSED" && matched == exited && common.TickSize > 0)
                return CompactText(common, entry, exit, entered, entryCost / entered, exitCost / exited, result / common.TickSize);
            Field(text, "Realized result (price points)", matched > 0 ? D(result) : "pending");
            Field(text, "Realized result (ticks)", matched > 0 && common.TickSize > 0 ? D(result / common.TickSize) : "pending");
            Field(text, "Entry fills", entry.Count.ToString(CI)); Field(text, "Exit fills", exit.Count.ToString(CI));
            foreach (string kind in new[] {"Entry", "Exit"}) {
                var fills = kind == "Entry" ? entry : exit;
                for (int count = 0; count < fills.Count; count++) {
                    var fill = fills[count]; string prefix = kind + " " + (count + 1).ToString(CI) + " ";
                    string[] values = EncodeLegacy(fill).Split('\t');
                    // Persist each confirmed fill's identity/bar/price inside the single trade record.
                    // Shared scope/type fields appear once; updates are folded into these snapshots.
                    for (int i = 1; i < values.Length; i++) {
                        if (i >= 2 && i <= 10) continue;
                        string value = i == 1 ? Quote(fill.EventId) : values[i];
                        if (i == 13) value = fill.Side > 0 ? "BUY" : "SELL";
                        if (i == 24) value = fill.FinalBar ? "yes" : "no";
                        Field(text, prefix + Fields[i - 1], value);
                    }
                    Field(text, prefix + "Applied update IDs", Quote(fill.AppliedUpdates ?? ""));
                    if (fill.FillAnchor != null) Field(text, prefix + "Fill bar anchor", Quote(EncodeAnchor(fill.FillAnchor)));
                }
            }
            return text.Append(TradeEnd).ToString();
        }
        private static string EncodeAnchor(RangeBarJournalRecord anchor) {
            var fields = new List<string> { TimeText(anchor.BarTime), anchor.BarNumber.ToString(CI), anchor.TickId.ToString(CI),
                D(anchor.Open), D(anchor.High), D(anchor.Low), D(anchor.Close), anchor.FinalBar ? "1" : "0" };
            if (!anchor.FinalBar) fields.AddRange(new[] {TimeText(anchor.PreviousBarTime), D(anchor.PreviousOpen),
                D(anchor.PreviousHigh), D(anchor.PreviousLow), D(anchor.PreviousClose)});
            return string.Join("|", fields.ToArray());
        }
        private static RangeBarJournalRecord DecodeAnchor(RangeBarJournalRecord owner, string text) {
            string[] p = text.Split('|');
            if (p.Length != 8 && p.Length != 13) throw new FormatException("Incomplete fill-bar anchor");
            var anchor = owner.Copy(); anchor.FillAnchor = null;
            anchor.BarTime = DateTime.Parse(p[0], CI, System.Globalization.DateTimeStyles.RoundtripKind);
            anchor.BarNumber = int.Parse(p[1], CI); anchor.TickId = uint.Parse(p[2], CI);
            anchor.Open = double.Parse(p[3], CI); anchor.High = double.Parse(p[4], CI);
            anchor.Low = double.Parse(p[5], CI); anchor.Close = double.Parse(p[6], CI);
            if (p[7] != "1" && p[7] != "0") throw new FormatException("Invalid fill-bar state");
            anchor.FinalBar = p[7] == "1";
            if (anchor.BarTime == DateTime.MinValue || anchor.BarNumber < 0 ||
                double.IsNaN(anchor.Open) || double.IsInfinity(anchor.Open) || double.IsNaN(anchor.High) || double.IsInfinity(anchor.High) ||
                double.IsNaN(anchor.Low) || double.IsInfinity(anchor.Low) || double.IsNaN(anchor.Close) || double.IsInfinity(anchor.Close) || anchor.High < anchor.Low)
                throw new FormatException("Invalid fill-bar values");
            anchor.PreviousBarTime = DateTime.MinValue; anchor.PreviousOpen = anchor.PreviousHigh = anchor.PreviousLow = anchor.PreviousClose = 0;
            if (p.Length == 13) {
                anchor.PreviousBarTime = DateTime.Parse(p[8], CI, System.Globalization.DateTimeStyles.RoundtripKind);
                anchor.PreviousOpen = double.Parse(p[9], CI); anchor.PreviousHigh = double.Parse(p[10], CI);
                anchor.PreviousLow = double.Parse(p[11], CI); anchor.PreviousClose = double.Parse(p[12], CI);
            } else if (!anchor.FinalBar) throw new FormatException("Missing forming fill-bar context");
            return anchor;
        }
        private static readonly int[] CompactFields = {1, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20, 21, 24};
        private static string CompactText(RangeBarJournalRecord common, List<RangeBarJournalRecord> entry,
            List<RangeBarJournalRecord> exit, int quantity, double entryPrice, double exitPrice, double ticks) {
            var text = new System.Text.StringBuilder(CompactBegin + "\r\n");
            Field(text, "Trade", CI.TextInfo.ToTitleCase(common.Setup));
            Field(text, "Position", (common.Side > 0 ? "LONG" : "SHORT") + " - " + quantity.ToString(CI) + " " + common.Symbol);
            Field(text, "Entry", entry[0].Observed.ToString("yyyy-MM-dd HH:mm:ss.fff zzz", CI) + " @ " + entryPrice.ToString("0.00########", CI));
            Field(text, "Exit", exit[exit.Count - 1].Observed.ToString("yyyy-MM-dd HH:mm:ss.fff zzz", CI) + " @ " + exitPrice.ToString("0.00########", CI));
            Field(text, "Profit", ticks.ToString("+0.########;-0.########;0", CI) + " ticks (before fees)");
            // Same file, compact textual metadata: identity, scope and exact chart anchors.
            // Finalized closed bars no longer need previous-bar or fill-observation diagnostics.
            var metadata = new System.Text.StringBuilder("id=" + S(common.TradeId) + ";type=" + S(common.Setup) +
                ";profile=" + S(common.Profile) + ";account=" + S(common.Account) + ";symbol=" + S(common.Symbol) +
                ";stream=" + S(common.Stream) + ";chart=" + S(common.Role) + ";range=" + D(common.RangeTicks) + ";tick=" + D(common.TickSize));
            foreach (string kind in new[] {"in", "out"}) foreach (var fill in kind == "in" ? entry : exit) {
                string[] original = EncodeLegacy(fill).Split('\t'); var parts = new List<string>();
                foreach (int index in CompactFields) parts.Add(original[index]);
                parts.Add(S(fill.AppliedUpdates));
                if (!fill.FinalBar) for (int i = 29; i <= 33; i++) parts.Add(original[i]);
                metadata.Append(';').Append(kind).Append('=').Append(string.Join("|", parts.ToArray()));
                if (fill.FillAnchor != null) metadata.Append(";at=").Append(S(fill.EventId)).Append('|').Append(EncodeAnchor(fill.FillAnchor));
            }
            Field(text, "Chart metadata", metadata.ToString());
            return text.Append(TradeEnd).ToString();
        }
        private static List<RangeBarJournalRecord> DecodeCompact(string block) {
            string[] lines = block.Replace("\r\n", "\n").Split('\n');
            if (lines[0] != CompactBegin || lines[lines.Length - 1] != TradeEnd) throw new FormatException("Incomplete compact trade");
            string metadata = null;
            for (int i = 1; i < lines.Length - 1; i++) {
                string line = lines[i].Trim();
                if (!line.StartsWith("Chart metadata: ", StringComparison.Ordinal)) continue;
                if (metadata != null) throw new FormatException("Duplicate compact metadata");
                metadata = line.Substring("Chart metadata: ".Length);
            }
            if (metadata == null) throw new FormatException("Missing chart metadata");
            var common = new Dictionary<string, string>(StringComparer.Ordinal);
            var fillTokens = new List<string>();
            var anchors = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (string token in metadata.Split(';')) {
                int equals = token.IndexOf('=');
                if (equals <= 0) throw new FormatException("Invalid compact metadata");
                string key = token.Substring(0, equals), value = token.Substring(equals + 1);
                if (key == "in" || key == "out") fillTokens.Add(token);
                else if (key == "at") {
                    int divider = value.IndexOf('|');
                    if (divider <= 0) throw new FormatException("Invalid anchor owner");
                    string owner = Uri.UnescapeDataString(value.Substring(0, divider));
                    if (anchors.ContainsKey(owner)) throw new FormatException("Duplicate fill anchor");
                    anchors[owner] = value.Substring(divider + 1);
                }
                else { if (common.ContainsKey(key)) throw new FormatException("Duplicate compact scope"); common[key] = value; }
            }
            foreach (string key in new[] {"id", "type", "profile", "account", "symbol", "stream", "chart", "range", "tick"})
                if (!common.ContainsKey(key)) throw new FormatException("Missing compact scope");
            var result = new List<RangeBarJournalRecord>(); var seen = new HashSet<string>();
            int entered = 0, exited = 0, direction = 0;
            foreach (string token in fillTokens) {
                int equals = token.IndexOf('='); string kind = token.Substring(0, equals);
                string[] compact = token.Substring(equals + 1).Split('|');
                if (compact.Length != 14 && compact.Length != 19) throw new FormatException("Incomplete chart anchor");
                var parts = new string[34]; parts[0] = "RBJ1";
                parts[2] = common["id"]; parts[3] = kind == "in" ? "entry" : "exit"; parts[4] = "";
                parts[5] = common["type"]; parts[6] = common["profile"]; parts[7] = common["account"];
                parts[8] = common["symbol"]; parts[9] = common["stream"]; parts[10] = common["chart"];
                for (int i = 0; i < CompactFields.Length; i++) parts[CompactFields[i]] = compact[i];
                parts[22] = common["range"]; parts[23] = common["tick"];
                parts[25] = DateTime.MinValue.ToString("o", CI); parts[26] = parts[27] = parts[28] = "0";
                parts[29] = DateTime.MinValue.ToString("o", CI); parts[30] = parts[31] = parts[32] = parts[33] = "0";
                if (compact.Length == 19) for (int i = 29; i <= 33; i++) parts[i] = compact[i - 15];
                else if (parts[24] != "1") throw new FormatException("Missing forming-bar identity");
                var fill = DecodeLegacy(string.Join("\t", parts)); fill.AppliedUpdates = Uri.UnescapeDataString(compact[13]);
                if (!seen.Add(fill.EventId)) throw new FormatException("Duplicate compact fill");
                string anchor;
                if (anchors.TryGetValue(fill.EventId, out anchor)) fill.FillAnchor = DecodeAnchor(fill, anchor);
                if (kind == "in") {
                    if (direction != 0 && direction != fill.Side) throw new FormatException("Conflicting entries");
                    direction = fill.Side; entered += fill.Quantity;
                } else exited += fill.Quantity;
                result.Add(fill);
            }
            foreach (string owner in anchors.Keys) if (!seen.Contains(owner)) throw new FormatException("Unknown anchor owner");
            if (entered <= 0 || entered != exited) throw new FormatException("Compact record is not fully closed");
            foreach (var fill in result) if (fill.Side != (fill.Kind == "entry" ? direction : -direction))
                throw new FormatException("Compact close has wrong direction");
            return result;
        }
        private static List<RangeBarJournalRecord> DecodeTrade(string block) {
            var values = new Dictionary<string, string>(StringComparer.Ordinal);
            string[] lines = block.Replace("\r\n", "\n").Split('\n');
            if (lines[0] != TradeBegin || lines[lines.Length - 1] != TradeEnd) throw new FormatException("Incomplete trade record");
            for (int i = 1; i < lines.Length - 1; i++) {
                string line = lines[i].Trim(); int colon = line.IndexOf(':');
                if (colon <= 0) throw new FormatException("Invalid trade field");
                string key = line.Substring(0, colon);
                if (values.ContainsKey(key)) throw new FormatException("Duplicate trade field");
                values[key] = line.Substring(colon + 1).Trim();
            }
            string[] shared = {"Trade ID", "Trade type", "Broker profile", "Account", "Instrument", "Stream", "Chart"};
            foreach (string name in shared) if (!values.ContainsKey(name)) throw new FormatException("Missing trade scope");
            var result = new List<RangeBarJournalRecord>();
            foreach (string kind in new[] {"Entry", "Exit"}) {
                string countText;
                if (!values.TryGetValue(kind + " fills", out countText)) throw new FormatException("Missing fill count");
                int count = int.Parse(countText, CI);
                if (count < 0 || count > values.Count) throw new FormatException("Invalid fill count");
                for (int number = 1; number <= count; number++) {
                    string prefix = kind + " " + number.ToString(CI) + " ";
                    var parts = new string[Fields.Length + 1]; parts[0] = "RBJ1";
                    parts[2] = S(Unquote(values["Trade ID"])); parts[3] = kind == "Entry" ? "entry" : "exit"; parts[4] = "";
                    for (int i = 5; i <= 10; i++) parts[i] = S(Unquote(values[Fields[i - 1]]));
                    for (int i = 1; i < parts.Length; i++) {
                        if (i >= 2 && i <= 10) continue;
                        string value;
                        if (!values.TryGetValue(prefix + Fields[i - 1], out value)) throw new FormatException("Missing fill field");
                        if (i == 1) value = S(Unquote(value));
                        if (i == 13) { if (value == "BUY") value = "1"; else if (value == "SELL") value = "-1"; else throw new FormatException("Invalid side"); }
                        if (i == 24) { if (value == "yes") value = "1"; else if (value == "no") value = "0"; else throw new FormatException("Invalid finalized flag"); }
                        parts[i] = value;
                    }
                    var fill = DecodeLegacy(string.Join("\t", parts));
                    string updates;
                    if (!values.TryGetValue(prefix + "Applied update IDs", out updates)) throw new FormatException("Missing update identities");
                    fill.AppliedUpdates = Unquote(updates);
                    string anchor;
                    if (values.TryGetValue(prefix + "Fill bar anchor", out anchor)) fill.FillAnchor = DecodeAnchor(fill, Unquote(anchor));
                    result.Add(fill);
                }
            }
            if (result.Count == 0) throw new FormatException("Empty trade record");
            return result;
        }
        private static string GroupedText(List<RangeBarJournalRecord> history) {
            const string rule = "================================================================================";
            var order = new List<string>();
            var groups = new Dictionary<string, List<RangeBarJournalRecord>>(StringComparer.Ordinal);
            foreach (var r in Fills(history)) {
                List<RangeBarJournalRecord> group;
                if (!groups.TryGetValue(r.TradeId, out group)) { group = new List<RangeBarJournalRecord>(); groups[r.TradeId] = group; order.Add(r.TradeId); }
                group.Add(r);
            }
            var text = new System.Text.StringBuilder("RangeBar trade history\r\n" +
                "One record per trade. Entry and exit times are broker-confirmation receipt times.\r\n\r\n");
            foreach (string id in order) text.Append(rule).Append("\r\n").Append(TradeText(groups[id]))
                .Append("\r\n").Append(rule).Append("\r\n\r\n");
            return text.ToString();
        }
        private static void SaveGrouped(string path, List<RangeBarJournalRecord> history) {
            string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try {
                byte[] bytes = System.Text.Encoding.UTF8.GetBytes(GroupedText(history));
                using (var file = new System.IO.FileStream(temporary, System.IO.FileMode.CreateNew,
                    System.IO.FileAccess.Write, System.IO.FileShare.None)) {
                    file.Write(bytes, 0, bytes.Length); file.Flush(true);
                }
                if (System.IO.File.Exists(path)) {
                    try { System.IO.File.Replace(temporary, path, null); }
                    catch (System.IO.FileNotFoundException) { System.IO.File.Move(temporary, path); }
                } else System.IO.File.Move(temporary, path);
            } finally {
                try { if (System.IO.File.Exists(temporary)) System.IO.File.Delete(temporary); }
                catch (System.IO.IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
        public static void Consolidate(string path) {
            if (!System.IO.File.Exists(path)) return;
            using (var mutex = new System.Threading.Mutex(false, "Local\\RangeBarJournal-" + Hash(System.IO.Path.GetFullPath(path).ToUpperInvariant()))) {
                bool locked = false;
                try {
                    try { locked = mutex.WaitOne(1000); } catch (System.Threading.AbandonedMutexException) { locked = true; }
                    if (!locked) throw new System.IO.IOException("Journal writer busy");
                    if (!System.IO.File.Exists(path)) return;
                    var history = Read(path);
                    if (Fills(history).Count > 0) SaveGrouped(path, history);
                } finally { if (locked) mutex.ReleaseMutex(); }
            }
        }
        public static void Append(string path, RangeBarJournalRecord record) {
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path));
            using (var mutex = new System.Threading.Mutex(false, "Local\\RangeBarJournal-" + Hash(System.IO.Path.GetFullPath(path).ToUpperInvariant()))) {
                bool locked = false;
                try {
                    try { locked = mutex.WaitOne(1000); } catch (System.Threading.AbandonedMutexException) { locked = true; }
                    if (!locked) throw new System.IO.IOException("Journal writer busy");
                    bool exists = System.IO.File.Exists(path);
                    var stored = new List<RangeBarJournalRecord>();
                    if (exists) ReadFile(path, stored, new HashSet<string>(StringComparer.Ordinal));
                    var history = Read(path);
                    bool duplicate = false;
                    foreach (var prior in stored) if (prior.EventId == record.EventId || HasUpdate(prior, record.EventId)) { duplicate = true; break; }
                    if (duplicate && exists) return;
                    if (!duplicate) history.Add(record.Copy());
                    // Preserve all events while moving late updates into their own trade group.
                    // The flushed temporary file atomically replaces the prior readable journal.
                    SaveGrouped(path, history);
                } finally { if (locked) mutex.ReleaseMutex(); }
            }
        }
    }
    // END RANGE BAR JOURNAL
    // BEGIN RANGE BAR JOURNAL WRITER -- generated into the signal; never accesses MultiCharts study objects.
    internal sealed class RangeBarDayPnl {
        public DateTime Day, Updated;
        public double RealizedPoints;
        public long Revision, Version;
    }
    internal sealed class RangeBarPnlTotal {
        public bool Ready;
        public double Realized, Open;
        public double Total { get { return Realized + Open; } }
    }
    internal sealed class RangeBarPnlBook {
        private sealed class Contribution {
            public string Group, Position;
            public DateTime Day;
            public long Order;
            public bool IsOpen;
            public double Open;
        }
        private readonly object gate = new object();
        private readonly Dictionary<object, Contribution> live = new Dictionary<object, Contribution>();
        private readonly Dictionary<string, RangeBarDayPnl> realized = new Dictionary<string, RangeBarDayPnl>();
        private long sequence;
        public RangeBarPnlTotal Update(object owner, string group, string position, DateTime day,
            bool isOpen, double open, double pointValue, RangeBarDayPnl snapshot) {
            lock (gate) {
                live[owner] = new Contribution { Group = group, Position = position, Day = day,
                    Order = ++sequence, IsOpen = isOpen, Open = open };
                RangeBarDayPnl saved;
                realized.TryGetValue(group, out saved);
                if (snapshot != null && snapshot.Day == day && (saved == null || saved.Day != day || snapshot.Version >= saved.Version))
                    realized[group] = saved = snapshot;
                var result = new RangeBarPnlTotal { Ready = saved != null && saved.Day == day };
                if (result.Ready) result.Realized = saved.RealizedPoints * pointValue;
                var positions = new Dictionary<string, Contribution>(StringComparer.Ordinal);
                foreach (var item in live.Values) if (item.Group == group && item.Day == day && item.IsOpen) {
                    Contribution prior;
                    if (!positions.TryGetValue(item.Position, out prior) || item.Order >= prior.Order) positions[item.Position] = item;
                }
                foreach (var item in positions.Values) result.Open += item.Open;
                return result;
            }
        }
        public void Remove(object owner) { lock (gate) live.Remove(owner); }
    }
    internal sealed class RangeBarJournalWriter {
        private sealed class PnlQuery {
            public bool Pending;
            public DateTime Next;
            public RangeBarDayPnl Result;
        }
        private sealed class Work {
            public string Directory;
            public RangeBarJournalRecord Record;
            public long Revision;
        }
        private sealed class StreamState {
            public RangeBarJournalRecord Open;
            public int Remaining;
            public readonly Dictionary<string, string> Paths = new Dictionary<string, string>(StringComparer.Ordinal);
            public readonly List<RangeBarJournalRecord> Active = new List<RangeBarJournalRecord>();
            public readonly Dictionary<string, RangeBarJournalRecord> Fills = new Dictionary<string, RangeBarJournalRecord>();
        }
        private readonly object gate = new object();
        private readonly Queue<Work> queue = new Queue<Work>();
        private readonly Queue<string> errors = new Queue<string>();
        private readonly Dictionary<string, StreamState> streams = new Dictionary<string, StreamState>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, PnlQuery> pnl = new Dictionary<string, PnlQuery>(StringComparer.Ordinal);
        private bool running;
        private long pnlRevision;
        private static long pnlVersion;
        private System.Threading.Timer retry;
        // The injectable sink makes a blocked/failed disk write testable without touching a broker.
        private readonly Action<string, RangeBarJournalRecord> append;
        public RangeBarJournalWriter() : this(RangeBarJournal.Append) { }
        internal RangeBarJournalWriter(Action<string, RangeBarJournalRecord> sink) { append = sink; }
        internal static string PnlKey(string directory, RangeBarJournalRecord r) {
            return directory + "|" + Uri.EscapeDataString(r.Profile) + "|" + Uri.EscapeDataString(r.Account) + "|" +
                Uri.EscapeDataString(r.Symbol) + "|" + Uri.EscapeDataString(r.Stream) + "|" + r.Observed.Date.ToString("yyyy-MM-dd");
        }
        public RangeBarDayPnl RequestDayPnl(string directory, string profile, string account, string symbol, string stream, DateTime day) {
            if (string.IsNullOrWhiteSpace(profile) || string.IsNullOrWhiteSpace(account)) return null;
            var request = new RangeBarJournalRecord {Kind = "pnl", Profile = profile, Account = account,
                Symbol = symbol, Stream = stream, Observed = day.Date};
            string key = PnlKey(directory, request);
            lock (gate) {
                PnlQuery query;
                if (!pnl.TryGetValue(key, out query)) { query = new PnlQuery(); pnl[key] = query; }
                if (!query.Pending && DateTime.UtcNow >= query.Next) {
                    query.Pending = true; query.Next = DateTime.UtcNow.AddMilliseconds(500);
                    Enqueue(directory, request);
                }
                return query.Result != null && query.Result.Revision == pnlRevision ? query.Result : null;
            }
        }
        internal static double RealizedPoints(List<RangeBarJournalRecord> history, RangeBarJournalRecord filter) {
            var fills = RangeBarJournal.Fills(history);
            fills.Sort(delegate(RangeBarJournalRecord a, RangeBarJournalRecord b) {
                int byTime = a.Observed.CompareTo(b.Observed);
                if (byTime != 0) return byTime;
                if (a.TradeId == b.TradeId && a.Kind != b.Kind) return a.Kind == "entry" ? -1 : 1;
                return string.CompareOrdinal(a.EventId, b.EventId);
            });
            var lots = new Dictionary<string, Queue<RangeBarJournalRecord>>(StringComparer.Ordinal);
            double result = 0;
            foreach (var fill in fills) {
                if (fill.Profile != filter.Profile || fill.Account != filter.Account || fill.Symbol != filter.Symbol || fill.Stream != filter.Stream) continue;
                Queue<RangeBarJournalRecord> queue;
                if (!lots.TryGetValue(fill.TradeId, out queue)) { queue = new Queue<RangeBarJournalRecord>(); lots[fill.TradeId] = queue; }
                if (fill.Kind == "entry") queue.Enqueue(fill.Copy());
                else if (fill.Kind == "exit") {
                    int remaining = fill.Quantity;
                    while (remaining > 0 && queue.Count > 0) {
                        var entry = queue.Peek(); if (entry.Side == fill.Side) break;
                        int closed = Math.Min(remaining, entry.Quantity);
                        DateTime time = fill.Observed.Kind == DateTimeKind.Utc ? fill.Observed.ToLocalTime() : fill.Observed;
                        if (time.Date == filter.Observed.Date) result += entry.Side * (fill.Price - entry.Price) * closed;
                        remaining -= closed; entry.Quantity -= closed;
                        if (entry.Quantity == 0) queue.Dequeue();
                    }
                }
            }
            return result;
        }
        public void Enqueue(string directory, RangeBarJournalRecord record) {
            var item = new Work { Directory = directory, Record = record.Copy() };
            lock (gate) {
                if (record.Kind == "entry" || record.Kind == "exit") {
                    pnlRevision++;
                    foreach (var query in pnl.Values) query.Next = DateTime.MinValue;
                }
                item.Revision = pnlRevision;
                queue.Enqueue(item);
                if (!running) { running = true; System.Threading.ThreadPool.QueueUserWorkItem(Drain); }
            }
        }
        public string TakeError() { lock (gate) return errors.Count > 0 ? errors.Dequeue() : null; }
        internal int PendingCount { get { lock (gate) return queue.Count; } }
        internal bool WaitForIdle(int milliseconds) {
            lock (gate) {
                var deadline = DateTime.UtcNow.AddMilliseconds(milliseconds);
                while (running || queue.Count > 0) {
                    int remaining = (int)(deadline - DateTime.UtcNow).TotalMilliseconds;
                    if (remaining <= 0 || !System.Threading.Monitor.Wait(gate, remaining)) return false;
                }
                return true;
            }
        }
        private void Error(string message) {
            lock (gate) {
                if (errors.Count < 8) errors.Enqueue(message);
            }
        }
        private void Drain(object ignored) {
            for (;;) {
                Work item;
                lock (gate) {
                    if (queue.Count == 0) { running = false; System.Threading.Monitor.PulseAll(gate); return; }
                    item = queue.Peek();
                }
                try { Write(item); }
                catch (System.IO.IOException ex) { Retry(ex.Message); return; }
                catch (UnauthorizedAccessException ex) { Retry(ex.Message); return; }
                catch (Exception ex) {
                    // Unknown association/configuration is reported; it never touches trading state.
                    Error(ex.Message);
                }
                lock (gate) { queue.Dequeue(); }
            }
        }
        private void Retry(string message) {
            Error(message);
            lock (gate) {
                retry = new System.Threading.Timer(delegate(object ignored) {
                    lock (gate) { retry.Dispose(); retry = null; }
                    Drain(null);
                }, null, 1000, System.Threading.Timeout.Infinite);
            }
        }
        private void Write(Work work) {
            var r = work.Record.Copy();
            if (string.IsNullOrWhiteSpace(r.Profile) || string.IsNullOrWhiteSpace(r.Account))
                throw new InvalidOperationException("Trade history requires a trading profile and account.");
            if (r.Kind == "pnl") {
                var history = new List<RangeBarJournalRecord>();
                foreach (string file in RangeBarJournal.HistoryFiles(work.Directory)) history.AddRange(RangeBarJournal.Read(file));
                var result = new RangeBarDayPnl {Day = r.Observed.Date, Updated = DateTime.UtcNow,
                    Revision = work.Revision, RealizedPoints = RealizedPoints(history, r),
                    Version = System.Threading.Interlocked.Increment(ref pnlVersion)};
                lock (gate) { var query = pnl[PnlKey(work.Directory, r)]; query.Result = result; query.Pending = false; }
                return;
            }
            // A fill or migration invalidates cached totals. A later chart call
            // schedules the refresh; no study thread ever reads the files.
            lock (gate) foreach (var query in pnl.Values) query.Next = DateTime.MinValue;
            string scope = RangeBarJournal.ScopeKey(r);
            string streamPath = RangeBarJournal.FileName(work.Directory, scope);
            if (r.Kind == "consolidate") { RangeBarJournal.SplitDaily(streamPath); return; }
            StreamState state;
            if (!streams.TryGetValue(streamPath, out state)) {
                RangeBarJournal.SplitDaily(streamPath);
                var events = new List<RangeBarJournalRecord>();
                state = new StreamState();
                foreach (string file in RangeBarJournal.StreamFiles(streamPath))
                    foreach (var fill in RangeBarJournal.Fills(RangeBarJournal.Read(file))) {
                        if (RangeBarJournal.ScopeKey(fill) != scope || state.Paths.ContainsKey(fill.EventId)) continue;
                        state.Paths[fill.EventId] = file; events.Add(fill);
                    }
                state.Open = RangeBarJournal.OpenTrade(events, out state.Remaining);
                foreach (var fill in RangeBarJournal.Fills(events)) {
                    state.Fills[fill.EventId] = fill;
                    if (state.Open != null && fill.TradeId == state.Open.TradeId) state.Active.Add(fill.Copy());
                }
                streams[streamPath] = state;
            }
            string path;
            if (r.Kind == "bar") {
                if (!state.Paths.TryGetValue(r.Target, out path))
                    throw new InvalidOperationException("Bar annotation has no confirmed journal execution.");
            } else if (state.Open != null) path = state.Paths[state.Open.EventId];
            else path = RangeBarJournal.DailyFileName(streamPath, r.Observed);
            // A cross-midnight trade and all its updates stay on its entry day.
            // Recreate a deleted daily file from only the still-open trade.
            bool missing = !System.IO.File.Exists(path);
            // Another chart may already have recreated the shared daily file.
            // Restore missing own-trade entries even when that file exists again.
            if (state.Active.Count > 0) {
                var present = new HashSet<string>(StringComparer.Ordinal);
                foreach (var saved in RangeBarJournal.Read(path)) present.Add(saved.EventId);
                foreach (var active in state.Active)
                    if (state.Paths[active.EventId] == path && !present.Contains(active.EventId)) append(path, active);
            }
            if (r.Kind == "bar") {
                RangeBarJournalRecord original;
                if (!state.Fills.TryGetValue(r.Target, out original))
                    throw new InvalidOperationException("Bar annotation has no confirmed journal execution.");
                r.TradeId = original.TradeId; r.Setup = original.Setup; r.Side = original.Side; r.Quantity = original.Quantity;
                append(path, r);
                foreach (var active in state.Active) if (active.EventId == r.Target) {
                    active.BarTime = r.BarTime; active.TickId = r.TickId; active.Open = r.Open; active.High = r.High;
                    active.Low = r.Low; active.Close = r.Close; active.FinalBar = r.FinalBar;
                    active.FillAnchor = r.FillAnchor == null ? active.FillAnchor : r.FillAnchor.Copy();
                }
                return;
            }
            if (r.Kind == "entry") {
                if (state.Open != null && state.Open.Side != r.Side)
                    throw new InvalidOperationException("Entry conflicts with recorded open trade; no association was guessed.");
                if (state.Open != null) { r.TradeId = state.Open.TradeId; r.Setup = state.Open.Setup; }
                append(path, r); // State advances only after success, including idempotent retry after an interrupted flush.
                state.Open = r.Copy(); state.Remaining += r.Quantity; state.Fills[r.EventId] = r; state.Paths[r.EventId] = path; state.Active.Add(r.Copy());
            } else if (r.Kind == "exit") {
                if (state.Open == null && (missing || state.Fills.Count == 0)) {
                    // After deletion plus restart there is no recoverable entry. Preserve
                    // the real exit as unknown, with no fabricated entry or connection.
                    r.Setup = "unknown"; append(path, r); state.Fills[r.EventId] = r; state.Paths[r.EventId] = path;
                    return;
                }
                if (state.Open == null || state.Open.Side == r.Side || r.Quantity > state.Remaining)
                    throw new InvalidOperationException("Exit has no matching recorded open quantity; no association was guessed.");
                r.TradeId = state.Open.TradeId; r.Setup = state.Open.Setup;
                append(path, r);
                state.Remaining -= r.Quantity; state.Fills[r.EventId] = r; state.Paths[r.EventId] = path; state.Active.Add(r.Copy());
                if (state.Remaining == 0) { state.Open = null; state.Active.Clear(); }
            } else throw new InvalidOperationException("Unsupported history event.");
        }
    }
    // END RANGE BAR JOURNAL WRITER
}
