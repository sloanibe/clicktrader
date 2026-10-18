#!/usr/bin/env python3
"""Ensure signal changes stay within explicitly approved trading/history edits."""
from pathlib import Path
import hashlib
import re
import subprocess
from check_four_tick_pinbar import method

ROOT = Path(__file__).resolve().parents[1]



def remove_annotations(source):
    for name in ('DrawFilledEntryMarkers', 'ClearFilledEntryMarkers', 'FinalizeActiveTradeEntryMarker', 'CheckForHiddenPierceSignals'):
        if re.search(r'        private (?:static )?\w+ ' + name + r'\(', source):
            source = source.replace(method(source, name), '')
    for text in (
        '        // Snapshot the realized strategy P&L when a position opens.  When it\n'
        '        // closes, the delta is the result of that one completed trade.\n',
        '        private double m_ClosedEquityAtEntry = 0;\n',
        '        private int m_StagedPinBodyTicks = 0;\n',
        '        private ITrendLineObject m_GoSignalMarker;\n',
        '        // Filled-trade annotations are retained after the position closes so\n'
        '        // the chart keeps a clean record of executed entries.\n'
        '        private readonly List<IDrawObject> m_TradeEntryMarkers = new List<IDrawObject>();\n'
        '        private IArrowObject m_ActiveTradeEntryArrow;\n',
        '            if (m_GoSignalMarker != null) { m_GoSignalMarker.Delete(); m_GoSignalMarker = null; }\n',
        '                if (m_GoSignalMarker != null) m_GoSignalMarker.Delete();\n',
        '                int filledPinBodyTicks = m_StagedPinBodyTicks;\n',
        '                m_ClosedEquityAtEntry = StrategyInfo.ClosedEquity;\n',
        '                DrawFilledEntryMarkers(currentPosition, entryPrice, tickSize,\n'
        '                                       filledEntrySetup, filledPinBodyTicks);\n',
        '                FinalizeActiveTradeEntryMarker();\n',
        '            ClearFilledEntryMarkers();\n',
        '            if (m_ActiveEntrySetup == EEntrySetup.PinBar)\n'
        '                m_StagedPinBodyTicks = 0;\n',
        '            m_StagedPinBodyTicks = Math.Max(0,\n'
        '                                             GetActivePinBarRangeTicks() -\n'
        '                                             m_PinProjectionTailTicks);\n',
        '                m_StagedPinBodyTicks = m_PinEntryCandidateBodyTicks;\n',
        '                m_StagedPinBodyTicks = 0;\n',
    ):
        source = source.replace(text, '')
    return source

def main():
    original = subprocess.check_output(['git', 'show', 'f470557:RangeBarTrading.cs'], cwd=ROOT, text=True)
    current = (ROOT / 'RangeBarTrading.cs').read_text()
    # Recovery now uses the documented five-tick activation and range-plus-one
    # native trail. Verify the exact reviewed implementations before restoring
    # their earlier versions for the existing whole-strategy comparison. Fixed
    # revisions keep this audit independent of the current branch HEAD.
    recovery_baseline = subprocess.check_output(
        ['git', 'show', 'a09f669:RangeBarTrading.cs'], cwd=ROOT, text=True)
    recovery_methods = {
        'UpdateSessionProfitExit': '44768e571e3b23261b5cf86984d1dd23fd1d6f862dad3d3a0a7ba40a2d74c0ea',
        'UpdateRecoveryColorStopProjection': '881c1135c5df71b33ddc119414246529dd570880a254562187acbe13f554b57f',
    }
    for name, expected in recovery_methods.items():
        implementation = method(current, name)
        assert hashlib.sha256(implementation.encode()).hexdigest() == expected, \
            f'Unreviewed recovery implementation: {name}'
        current = current.replace(implementation, method(recovery_baseline, name), 1)
    declaration = '        private bool m_RecoveryProjectionArmed = false;\n'
    assert current.count(declaration) == 1
    current = current.replace(declaration, '', 1)
    current, reset_count = re.subn(r'(?m)^ +m_RecoveryProjectionArmed = false;\n', '', current)
    assert reset_count == 3, 'Recovery activation must reset on entry, flat, and strategy reset'
    for start, end in (
        ('        // BEGIN HISTORY PNL STATE', '        // END HISTORY PNL STATE'),
        ('        // BEGIN HISTORY PNL METHODS', '        // END HISTORY PNL METHODS'),
        ('        // BEGIN HISTORY OBSERVER STATE', '        // END HISTORY OBSERVER STATE'),
        ('        // BEGIN HISTORY OBSERVER METHODS', '        // END HISTORY OBSERVER METHODS'),
        ('        // BEGIN ENTRY DIRECTION FIX', '        // END ENTRY DIRECTION FIX'),
        ('    // BEGIN RANGE BAR JOURNAL --', '    // END RANGE BAR JOURNAL'),
        ('    // BEGIN RANGE BAR JOURNAL WRITER --', '    // END RANGE BAR JOURNAL WRITER'),
    ):
        left = current.index(start)
        right = current.index(end, left) + len(end)
        current = current[:left] + current[right:]
    assert current.count('CaptureTradeHistoryIntent(direction);') == 1
    assert current.count('MaintainTradeHistory();') == 2
    current = current.replace('            CaptureTradeHistoryIntent(direction);', '')
    current = current.replace('                MaintainTradeHistory();', '')
    current = current.replace('            MaintainTradeHistory();', '')
    # The bid-chart repair explicitly permits directional order objects and their
    # submission/name recognition. Every other committed trading line must match.
    original = original.replace(
        '        private IOrderPriced m_PinEntryStop;\n        private IOrderPriced m_ManualEntryStop;',
        '        private IOrderPriced m_PinBuyStop, m_PinSellStop;\n        private IOrderPriced m_ManualBuyStop, m_ManualSellStop;')
    old_creation = '\n'.join([
        '            // Each chart trades one direction. Create one object per named',
        '            // entry type so its recorded name is unambiguous and unique.',
        '            EOrderAction chartEntryAction = IsAskChart ? EOrderAction.Buy : EOrderAction.SellShort;',
        '            m_PinEntryStop = OrderCreator.Stop(new SOrderParameters(Contracts.Default, "pin bar", chartEntryAction));',
        '            m_ManualEntryStop = OrderCreator.Stop(new SOrderParameters(Contracts.Default, "manual", chartEntryAction));',
    ])
    assert old_creation in original
    original = original.replace(old_creation, '')
    assert current.count('            CreateNamedEntryOrders();') == 1
    current = current.replace('            CreateNamedEntryOrders();', '')
    for name in ('SendEntryStop', 'IsEntryOrderName'):
        original = original.replace(method(original, name), '')
        current = current.replace(method(current, name), '')
    # Execution annotations now belong exclusively to RangeBarTradeHistory.
    original = remove_annotations(original)
    # Manual and pin entries now share optional one-tick confirmation.
    original = original.replace(
        '        // Manual entries on ranges of four ticks or less always require\n'
        '        // one tick beyond completion. This enables the same confirmation\n'
        '        // for larger ranges as well.',
        '        // Shared by manual and pin-bar entries. False enters at completion;\n'
        '        // true requires one tick beyond the boundary in the trade direction.')
    old_manual_price = (
        '            // Small ranges always confirm one tick beyond completion. The\n'
        '            // same entry price drives both the drawing and the native order.\n'
        '            bool requireConfirmation = rangeTicks <= 4 ||\n'
        '                                       ShiftProjectionRequireOneTickConfirmation;\n'
        '            double entryPrice = requireConfirmation\n'
        '                ? RoundToTick(completionPrice + (direction > 0 ? tickSize : -tickSize),\n'
        '                              tickSize)\n'
        '                : completionPrice;')
    assert old_manual_price in original
    original = original.replace(old_manual_price,
        '            // Manual and pin entries share the optional confirmation tick.\n'
        '            double entryPrice = GetConfirmedEntryPrice(completionPrice, direction, tickSize);')
    for name in ('UpdateFourTickPinBarProjection', 'UpdatePinBarProjection', 'ArmOrUpdateProjectedPinBarEntry'):
        before = method(original, name)
        after = before
        if name == 'UpdateFourTickPinBarProjection':
            after = after.replace('            m_PinEntryCandidatePrice = completionPrice;',
                '            double entryPrice = GetConfirmedEntryPrice(completionPrice, direction, tickSize);\n'
                '            m_PinEntryCandidatePrice = entryPrice;')
            after = after.replace('completionPrice, true);', 'entryPrice, true);')
            after = after.replace('UpdatePinBarProjectionLabel(completionPrice,', 'UpdatePinBarProjectionLabel(entryPrice,')
            after = after.replace('                                             completionPrice, direction, tickSize);',
                                  '                                             entryPrice, direction, tickSize);')
        elif name == 'UpdatePinBarProjection':
            after = after.replace('double entryPrice = RoundToTick(completionPrice, tickSize);',
                'double entryPrice = GetConfirmedEntryPrice(completionPrice, direction, tickSize);')
            after = after.replace('completionPrice, false);', 'entryPrice, false);')
            after = after.replace('UpdatePinBarProjectionLabel(completionPrice,', 'UpdatePinBarProjectionLabel(entryPrice,')
            after = after.replace('m_PinBarCompletionLine, completionPrice,', 'm_PinBarCompletionLine, entryPrice,')
        else:
            after = after.replace('            m_StopPrice = RoundToTick(\n'
                '                direction > 0 ? projectedHigh : projectedLow, tickSize);',
                '            m_StopPrice = GetConfirmedEntryPrice(\n'
                '                direction > 0 ? projectedHigh : projectedLow, direction, tickSize);')
        if name == 'UpdateFourTickPinBarProjection':
            after = after.replace('            double tailPrice = 0;',
                '            m_PinEntryCandidateValid = false;\n'
                '            m_PinProjectionQualified = false;\n'
                '            double tailPrice = 0;', 1)
        elif name == 'UpdatePinBarProjection':
            after = after.replace('            if (m_FourTickPinBarMode) {',
                '            m_PinEntryCandidateValid = false;\n'
                '            m_PinProjectionQualified = false;\n'
                '            if (m_FourTickPinBarMode) {', 1)
            after = after.replace('!EnablePinBarTrading || currentPosition != 0 ||',
                                  '!EnablePinBarTrading || currentPosition != 0 || m_KillModeActive ||')
            guard = """            // The current bar and its projected tail must both respect the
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
"""
            entry_line = '            double entryPrice = GetConfirmedEntryPrice(completionPrice, direction, tickSize);'
            after = after.replace(entry_line, guard + entry_line, 1)
        assert before != after
        original = original.replace(before, after)
    helper = method(current, 'GetConfirmedEntryPrice')
    assert 'ShiftProjectionRequireOneTickConfirmation ? direction * tickSize : 0' in helper
    current = current.replace(helper, '')
    assert 'ShiftProjectionRequireOneTickConfirmation = false;' in current
    # Approved range-boundary break-even for pin/manual positions, using the
    # existing input slot and default. Preserve all other trading code.
    original = original.replace(
        '        // Retained in its original input slot to preserve saved MultiCharts\n'
        '        // settings. Automatic break-even is intentionally no longer used.',
        '        // Pin/manual trades move the stop to entry after one chart range of\n'
        '        // favorable movement from the actual fill. Enabled by default.')
    assert current.count('            UpdateRangeBoundaryBreakEven(currentPosition, tickSize);') == 1
    assert current.index('            UpdateRangeBoundaryBreakEven(currentPosition, tickSize);') < current.index(
        '                SubmitActiveExitOrders(currentPosition);')
    current = current.replace('            UpdateRangeBoundaryBreakEven(currentPosition, tickSize);', '')
    current = current.replace(method(current, 'UpdateRangeBoundaryBreakEven'), '')
    assert 'AutoProtectiveStopOn1BarProfit = true;' in current
    assert 'DrwArrow.Create' not in current
    assert 'DrawFilledEntryMarkers' not in current
    # Daily history replaces platform equity as the P&L base. Live open profit
    # is read only on the study thread; the writer handles cached disk reads.
    left = original.index('        // Every live instance of this same signal class shares this registry.')
    right = original.index('        private static RangeBarTradingV3 s_LastActiveChart;', left)
    original = original[:left] + original[right:]
    for name in ('UpdateAndGetGlobalPnL', 'RemoveGlobalPnLContributor'):
        original = original.replace(method(original, name), '')
    original = original.replace('UpdateAndGetGlobalPnL(StrategyInfo.OpenEquity)', 'UpdateAndGetGlobalPnL()')
    old_hud = '            string strategyText = string.Format("{0} | {1} | {2} | Session PnL: {3:C2}",\n' + \
              '                                                status, chartRole, profitMode, pnl);'
    new_hud = """            string dayPnlText = m_DayPnlReady
                ? string.Format("Day PnL: {0:C2} | Realized: {1:C2} | Open: {2:C2}", pnl, m_DayRealizedPnl, m_DayOpenPnl)
                : string.Format("Day PnL: LOADING HISTORY | Open: {0:C2}", m_DayOpenPnl);
            string strategyText = string.Format("{0} | {1} | {2} | {3}", status, chartRole, profitMode, dayPnlText);"""
    assert old_hud in original
    original = original.replace(old_hud, new_hud)
    full = (ROOT / 'RangeBarTrading.cs').read_text()
    sender = method(full, 'SendEntryStop')
    assert sender.index('if (!IsDailyPnlEntryReady()) return;') < sender.index('CaptureTradeHistoryIntent(direction);')
    pnl_methods = full.split('// BEGIN HISTORY PNL METHODS')[1].split('// END HISTORY PNL METHODS')[0]
    assert 'CurrentPosition.OpenProfit' in pnl_methods and 'RequestDayPnl(' in pnl_methods
    assert not re.search(r'RangeBarJournal\.(?:Read|Append)|Thread.Sleep|WaitForIdle', pnl_methods)
    for before, after in [('                // Preserve the shared cumulative result before an entry fills.\n                // Reading OpenEquity after the fill can include the spread and\n                // incorrectly classify a flat/positive session as recovery.', '                // Preserve the history-based day total before this entry adds\n                // its own open P&L, including any immediate spread loss.'), ('            // Keep the established per-signal/session calculation intact, but\n            // publish it so the bid and ask chart instances display one total.', '            // Saved realized P&L plus live open P&L, shared across bid/ask\n            // charts for this account, instrument, and history stream.')]:
        original = original.replace(before, after)
    # Plain clicks must be almost on the actual finite stop/target segment.
    original = original.replace('        private const int ProximityTicks = 5;\n', '')
    original = original.replace(
        '            else if (m_ProfitTargetPrice > 0 && Math.Abs(arg.point.Price - m_ProfitTargetPrice) <= (ProximityTicks * tickSize)) {',
        '            else if (StrategyInfo.MarketPosition != 0 &&\n'
        '                     IsTradeControlLineHit(arg, m_TargetLine, m_ProfitTargetPrice, tickSize)) {')
    original = original.replace(
        '            else if (StrategyInfo.MarketPosition != 0 && m_ProtectiveStopPrice > 0 &&\n'
        '                     Math.Abs(arg.point.Price - m_ProtectiveStopPrice) <= (ProximityTicks * tickSize)) {',
        '            else if (StrategyInfo.MarketPosition != 0 &&\n'
        '                     IsTradeControlLineHit(arg, m_StopLine, m_ProtectiveStopPrice, tickSize)) {')
    for name in ('IsTradeControlLineHit', 'IsTradeControlHit'):
        current = current.replace(method(current, name), '')
    # Ignore blank lines introduced by the bounded observer sections; preserve every other line.
    lines = lambda text: [line for line in text.splitlines() if line.strip()]
    assert lines(current) == lines(original), 'Signal changed outside approved history, entry, break-even, and reviewed recovery-trailing changes.'
    observer = (ROOT / 'RangeBarTrading.cs').read_text().split('// BEGIN HISTORY OBSERVER METHODS')[1].split('// END HISTORY OBSERVER METHODS')[0]
    assert not re.search(r'\b(?:GetActiveRangeTicks|SendEntryStop|CancelWorkingEntryOrders|SubmitActiveExitOrders)\s*\(', observer)
    assert 'RangeBarJournal.Append(' not in observer and 'RangeBarJournal.Read(' not in observer
    assert 'WaitForIdle(' not in observer and 'Thread.Sleep(' not in observer
    print('PASS: only approved trading changes including reviewed recovery trailing; history observer does no file I/O or waiting')


if __name__ == '__main__':
    main()
