// Production signal methods run with recorded drawings/cancellations and no broker.
class RangeEMA24SignalTests
{
    class BarData
    {
        public int CurrentBar = 20;
        public double[] Open = {100.25}, Low = {100}, High = {100.5};
    }
    class StrategyData { public int MarketPosition; }
    enum EEntrySetup { None, PinBar, Ema24Bounce }
    BarData Bars = new BarData();
    StrategyData StrategyInfo = new StrategyData();
    double[] m_FastEMA = new double[10], m_SlowEMA = new double[10];
    readonly double[] m_Ema24RuleFast = new double[10], m_Ema24RuleSlow = new double[10];
    const double Ema24TouchToleranceTicks = 1;
    bool IsAskChart = true, Enable24EMABounceTrading = true;
    bool m_FourTickPinBarMode, m_ShiftProjectionActive, m_EmaEntryCandidateValid;
    int m_EmaBounceProjectionBar = -1, m_EmaBounceProjectionDirection;
    int m_EmaEntryCandidateDirection, m_EmaBounceOrderBar = -1;
    double m_EmaEntryCandidatePrice, rangeTicks = 5;
    EEntrySetup m_ActiveEntrySetup;
    class Color { public const int Gray = 1; }
    enum ETLStyle { ToolDashed, ToolSolid }
    class ITrendLineObject {
        public double Price;
        public bool Deleted;
        public ETLStyle Style;
        public void Delete() { Deleted = true; }
    }
    ITrendLineObject m_EmaBounceTailLine, m_EmaBounceCompletionLine, m_EmaBounceLabel;
    ITrendLineObject m_EmaBounceStopLine, m_EmaBounceTargetLine;
    bool drawingVisible { get { return m_EmaBounceTailLine != null; } }
    bool workingOrder;
    bool UseOppositeColorExitForProfits;
    const int MinimumAutomaticLossTicks = 9, OneBarProfitTargetTicks = 5;
    int ProtectiveStopLossTicks;
    int cancellations;
    double drawnPrice;
    double GetActiveRangeTicks(double tick) { return rangeTicks; }
    double RoundToTick(double price, double tick) { return Math.Round(price / tick) * tick; }
    double RoundDownToTick(double price, double tick) { return Math.Floor(price / tick) * tick; }
    double RoundUpToTick(double price, double tick) { return Math.Ceiling(price / tick) * tick; }
    void UpdateEmaBounceLine(ref ITrendLineObject line, double price,
                             int color, ETLStyle style, int size) {
        if (line == null) line = new ITrendLineObject();
        line.Price = price; line.Style = style;
    }
    void UpdateEmaBounceTailLine(double price) {
        UpdateEmaBounceLine(ref m_EmaBounceTailLine, price, Color.Gray, ETLStyle.ToolDashed, 1);
    }
    void UpdateEmaBounceCompletionLine(double price, bool active) { drawnPrice = price; }
    void UpdateEmaBounceProjectionLabel(double price, int direction, bool active) { }
    void CancelWorkingEntryOrders() { cancellations++; workingOrder = false; }
    void ClearPendingEntry() { m_ActiveEntrySetup = EEntrySetup.None; }

    // PRODUCTION_ENGINE
    // INDICATOR_ENGINE
    // PRODUCTION_METHODS

    static int checks;
    static void Check(bool condition, string name)
    {
        checks++;
        if (!condition) throw new Exception(name);
    }
    RangeEMA24SignalTests(bool ask)
    {
        IsAskChart = ask;
        for (int i = 0; i < 10; i++)
        {
            m_SlowEMA[i] = 100 - .25 * i;
            m_FastEMA[i] = 100.75 - .25 * i;
        }
        if (!ask)
        {
            for (int i = 0; i < 10; i++)
            {
                m_FastEMA[i] = 200 - m_FastEMA[i];
                m_SlowEMA[i] = 200 - m_SlowEMA[i];
            }
            Bars.Open[0] = 99.75; Bars.Low[0] = 99.5; Bars.High[0] = 100;
        }
    }
    void Tick()
    {
        m_EmaEntryCandidateValid = false;
        m_EmaEntryCandidateDirection = 0;
        m_EmaEntryCandidatePrice = 0;
        UpdateEmaBounceProjection(.25, StrategyInfo.MarketPosition);
    }
    void Stage()
    {
        Check(m_EmaEntryCandidateValid, "only qualifying candidate can stage");
        m_ActiveEntrySetup = EEntrySetup.Ema24Bounce;
        m_EmaBounceOrderBar = Bars.CurrentBar;
        workingOrder = true;
    }
    public static void Run()
    {
        foreach (bool ask in new[] {true, false})
        {
            int side = ask ? 1 : -1;
            var f = new RangeEMA24SignalTests(ask);
            f.Tick();
            Check(f.m_EmaEntryCandidateValid && f.m_EmaEntryCandidateDirection == side,
                "valid directional bounce qualifies without any 50 EMA data");
            Check(f.drawnPrice == f.m_EmaEntryCandidatePrice, "drawing equals entry completion");
            Check(f.m_EmaBounceStopLine.Price == f.drawnPrice - side * 11 * .25 &&
                  f.m_EmaBounceTargetLine.Price == f.drawnPrice + side * 5 * .25,
                  "five-tick range previews eleven-tick stop and five-tick EMA target");
            Check(f.m_EmaBounceStopLine.Style == ETLStyle.ToolDashed &&
                  f.m_EmaBounceTargetLine.Style == ETLStyle.ToolDashed,
                  "exit previews use dashed guides");
            var stopGuide = f.m_EmaBounceStopLine;
            var targetGuide = f.m_EmaBounceTargetLine;
            f.UpdateEmaBounceExitProjectionLines(f.drawnPrice + side * .25, side, .25);
            Check(f.m_EmaBounceStopLine == stopGuide && f.m_EmaBounceTargetLine == targetGuide &&
                  stopGuide.Price == f.drawnPrice + side * .25 - side * 11 * .25 &&
                  targetGuide.Price == f.drawnPrice + side * .25 + side * 5 * .25,
                  "existing stop and target guides move with projected entry");
            f.UseOppositeColorExitForProfits = true;
            f.Tick();
            Check(f.m_EmaBounceStopLine != null && f.m_EmaBounceTargetLine == null &&
                  targetGuide.Deleted, "LET RUN removes fixed target but retains stop preview");
            f.UseOppositeColorExitForProfits = false;
            f.Tick();
            Check(f.m_EmaBounceTargetLine != null && f.m_EmaBounceTargetLine != targetGuide,
                  "switching back to five-tick profit restores target");
            stopGuide = f.m_EmaBounceStopLine; targetGuide = f.m_EmaBounceTargetLine;
            double low, high;
            Check(f.TryGetEmaBounceProjectionPrices(side, .25, out low, out high), "projection exists");
            double close = side > 0 ? high : low;
            Check(f.Evaluate24EmaBounceCompletion(low, high, close, .25) == side,
                "candidate satisfies full indicator rules at completion");
            f.Bars.Open[0] = close;
            f.Tick();
            Check(!f.m_EmaEntryCandidateValid, "projected doji cannot enter");
            Check(f.m_EmaBounceStopLine == null && f.m_EmaBounceTargetLine == null &&
                  stopGuide.Deleted && targetGuide.Deleted,
                  "invalidation deletes both projected exit guides");
            f.Bars.Open[0] = close + side * .25;
            f.Tick();
            Check(!f.m_EmaEntryCandidateValid, "wrong projected body cannot enter");

            f = new RangeEMA24SignalTests(ask);
            if (ask) { f.Bars.Low[0] = 100.5; f.Bars.High[0] = 100.75; f.Bars.Open[0] = 100.5; }
            else { f.Bars.High[0] = 99.5; f.Bars.Low[0] = 99.25; f.Bars.Open[0] = 99.5; }
            f.Tick();
            Check(f.drawingVisible && !f.m_EmaEntryCandidateValid, "projection waits for actual contact");
            if (ask) f.Bars.Low[0] = 100; else f.Bars.High[0] = 100;
            f.Tick();
            Check(f.m_EmaEntryCandidateValid, "actual contact activates candidate");
            f.Stage();
            for (int i = 0; i < 10; i++) f.m_SlowEMA[i] = 100;
            f.Tick();
            Check(!f.m_EmaEntryCandidateValid && !f.workingOrder && f.cancellations == 1,
                "failed average slope cancels entry within same bar");
            for (int i = 0; i < 10; i++) f.m_SlowEMA[i] = 100 - side * .25 * i;
            f.Tick();
            Check(f.m_EmaEntryCandidateValid, "recovering rules may requalify in same bar");

            foreach (int gate in new[] {0, 1, 2, 3, 4})
            {
                f = new RangeEMA24SignalTests(ask); f.Tick(); f.Stage();
                if (gate == 0) f.Enable24EMABounceTrading = false;
                if (gate == 1) f.m_FourTickPinBarMode = true;
                if (gate == 2) f.m_ShiftProjectionActive = true;
                if (gate == 3) f.Bars.CurrentBar = 9;
                if (gate == 4) f.rangeTicks = 0;
                f.Tick();
                Check(!f.m_EmaEntryCandidateValid && !f.drawingVisible && !f.workingOrder &&
                      f.m_EmaBounceStopLine == null && f.m_EmaBounceTargetLine == null,
                    "mode, history, and range gates cancel flat pending entry");
            }
            f = new RangeEMA24SignalTests(ask);
            f.Tick();
            stopGuide = f.m_EmaBounceStopLine; targetGuide = f.m_EmaBounceTargetLine;
            f.StrategyInfo.MarketPosition = side;
            f.Tick();
            Check(f.m_EmaBounceStopLine == null && f.m_EmaBounceTargetLine == null &&
                  stopGuide.Deleted && targetGuide.Deleted,
                  "entry fill removes previews before actual trade controls appear");
            Check(!f.drawingVisible && !f.m_EmaEntryCandidateValid && f.cancellations == 0,
                "open position has no new candidate or cancellation");

            // Test the actual one-tick boundary relative to the projected EMA.
            f = new RangeEMA24SignalTests(ask);
            close = ask ? 101 : 99;
            double slowAtClose = f.m_SlowEMA[1] + (2.0 / 25) * (close - f.m_SlowEMA[1]);
            if (ask) { f.Bars.Low[0] = slowAtClose + .25; f.Bars.High[0] = close; }
            else { f.Bars.High[0] = slowAtClose - .25; f.Bars.Low[0] = close; }
            Check(f.HasReachedEmaBounceBoundary(side, ask ? close - 1.25 : close,
                ask ? close : close + 1.25, .25), "exact one-tick contact accepted");
            if (ask) f.Bars.Low[0] += .0001; else f.Bars.High[0] -= .0001;
            Check(!f.HasReachedEmaBounceBoundary(side, ask ? close - 1.25 : close,
                ask ? close : close + 1.25, .25), "outside one tick not reached");
        }

        foreach (int range in new[] {4, 5, 8}) foreach (int side in new[] {1, -1}) {
            var f = new RangeEMA24SignalTests(side > 0);
            f.rangeTicks = range;
            int expectedStop = Math.Max(9, range * 2 + 1);
            f.UpdateEmaBounceExitProjectionLines(100, side, .25);
            Check(f.m_EmaBounceStopLine.Price == 100 - side * expectedStop * .25 &&
                  f.m_EmaBounceTargetLine.Price == 100 + side * 5 * .25,
                  "EMA target stays five ticks as range-based stop scales");
            f.ProtectiveStopLossTicks = 30;
            f.UpdateEmaBounceExitProjectionLines(100, side, .25);
            Check(f.m_EmaBounceStopLine.Price == 100 - side * 30 * .25,
                  "preview respects wider configured protective stop");
            var stop = f.m_EmaBounceStopLine; var target = f.m_EmaBounceTargetLine;
            f.ClearEmaBounceProjectionLines();
            Check(stop.Deleted && target.Deleted && f.m_EmaBounceStopLine == null &&
                  f.m_EmaBounceTargetLine == null,
                  "shared projection cleanup deletes exit guides on hide, disarm, and chart switch");
        }

        // Independent indicator engine checks completed bars against the live
        // signal adapter over varied EMA histories, tick sizes, and bodies.
        var random = new Random(247);
        int longs = 0, shorts = 0, rejected = 0;
        for (int sample = 0; sample < 3000; sample++)
        {
            var f = new RangeEMA24SignalTests(true);
            double tick = sample % 2 == 0 ? .25 : 1;
            int side = sample % 3 == 0 ? -1 : 1;
            var fast = new double[10]; var slow = new double[10];
            double gap = random.NextDouble() * 6 * tick;
            double step = random.NextDouble() * tick;
            for (int back = 1; back < 10; back++)
            {
                slow[back] = 100 - side * back * step;
                fast[back] = slow[back] + side * gap + (random.NextDouble() - .5) * tick;
                f.m_FastEMA[back] = fast[back]; f.m_SlowEMA[back] = slow[back];
            }
            double close = 100 + side * random.NextDouble() * 5 * tick;
            fast[0] = fast[1] + (2.0 / 9) * (close - fast[1]);
            slow[0] = slow[1] + (2.0 / 25) * (close - slow[1]);
            double low = Math.Min(close, slow[0]) - random.NextDouble() * tick;
            double high = Math.Max(close, slow[0]) + random.NextDouble() * tick;
            f.Bars.Open[0] = close - (sample % 5 == 0 ? -side : side) * tick;
            // Arbitrary current live values must not be advanced twice.
            f.m_FastEMA[0] = 200; f.m_SlowEMA[0] = 50;
            int expected = Indicator24BounceRules.Evaluate(fast, slow, tick,
                f.Bars.Open[0], low, high, close);
            Check(f.Evaluate24EmaBounceCompletion(low, high, close, tick) == expected,
                "signal/indicator parity across completed snapshots");
            if (expected > 0) longs++; else if (expected < 0) shorts++; else rejected++;
        }
        Check(longs > 0 && shorts > 0 && rejected > 0, "parity covers longs, shorts, and rejection");
        // At a finished range bar, the live projection must accept exactly
        // the same directional signals as the indicator, including near touches.
        longs = shorts = rejected = 0;
        for (int sample = 0; sample < 2000; sample++)
        {
            bool ask = sample % 2 == 0;
            int side = ask ? 1 : -1;
            var f = new RangeEMA24SignalTests(ask);
            f.rangeTicks = sample % 3 == 0 ? 8 : 5;
            double low = 99.5 + random.Next(0, 8) * .25;
            double high = low + f.rangeTicks * .25;
            double close = ask ? high : low;
            f.Bars.Low[0] = low; f.Bars.High[0] = high;
            f.Bars.Open[0] = low + random.Next(0, (int)f.rangeTicks + 1) * .25;
            double slowBase = low + random.NextDouble() * (high - low);
            double step = random.NextDouble() * .25;
            double gap = random.NextDouble() * 1.5;
            var fast = new double[10]; var slow = new double[10];
            for (int back = 1; back < 10; back++)
            {
                slow[back] = slowBase - side * back * step;
                fast[back] = slow[back] + side * gap;
                f.m_SlowEMA[back] = slow[back]; f.m_FastEMA[back] = fast[back];
            }
            fast[0] = fast[1] + (2.0 / 9) * (close - fast[1]);
            slow[0] = slow[1] + (2.0 / 25) * (close - slow[1]);
            int expected = Indicator24BounceRules.Evaluate(fast, slow, .25,
                f.Bars.Open[0], low, high, close);
            f.Tick();
            Check(f.m_EmaEntryCandidateValid == (expected == side),
                "completed range-bar projection matches indicator decision: sample=" + sample +
                " expected=" + expected + " actual=" + f.m_EmaEntryCandidateValid +
                " low=" + low + " high=" + high + " slow=" + slow[0] +
                " direction=" + side + " price=" + f.m_EmaEntryCandidatePrice);
            if (f.m_EmaEntryCandidateValid)
                Check(f.m_EmaEntryCandidatePrice == close,
                    "completed range-bar entry equals signal close");
            if (expected > 0) longs++; else if (expected < 0) shorts++; else rejected++;
        }
        Check(longs > 0 && shorts > 0 && rejected > 0, "projection parity exercises all decisions");
        Console.WriteLine("PASS: " + checks + " 24 EMA signal integration/parity checks");
    }
}
