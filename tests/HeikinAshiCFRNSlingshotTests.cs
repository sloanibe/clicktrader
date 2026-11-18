using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

class HeikinAshiCFRNSlingshotTests
{
    // PRODUCTION_ENGINE
    private sealed class OriginalHA
    {
        // ORIGINAL_HA_ENGINE
    }
    private static readonly DateTime Start = new DateTime(2026, 10, 17, 6, 30, 0);
    private static int checks;
    private static void Check(bool condition, string message)
    {
        checks++; if (!condition) throw new Exception(message);
    }
    private static void Near(double actual, double expected, string message)
    {
        Check(Math.Abs(actual - expected) < 1e-7, message + ": " + actual + " vs " + expected);
    }
    private static Reading Sample(SlingshotEngine engine, int bar, bool completed, double perturbation)
    {
        double close = 100 + 4 * Math.Sin(bar * .043) + Math.Sin(bar * .49) + perturbation;
        return engine.Evaluate(bar, Start.AddSeconds(2 * bar), close - .1, close + .3, close - .4, close, completed);
    }
    private static Reading Stage(double fast, double priorFast, double cycle, double priorCycle, double slope)
    {
        return new Reading { Fast = fast, PreviousFast = priorFast, Cycle = cycle,
            PreviousCycle = priorCycle, Slope = slope, Ready = true, PriceRangeValid = true };
    }
    private static Reading SetupStep(SetupTracker tracker, Settings p, int direction, int bar,
        double fast, double priorFast, double cycle, double priorCycle, double slope)
    {
        Reading r = Stage(direction * fast, direction * priorFast, direction * cycle,
            direction * priorCycle, direction * slope);
        tracker.Advance(p, direction, bar, r);
        r.LoadedLong = direction > 0 && tracker.Armed;
        r.LoadedShort = direction < 0 && tracker.Armed;
        return r;
    }
    private static void Load(SetupTracker tracker, Settings p, int direction)
    {
        SetupStep(tracker, p, direction, 1, 60, 60, -12, -13, 1);
        SetupStep(tracker, p, direction, 2, -50, 60, -11, -12, 1);
    }

    // Independent batch reference: full lists, direct min/max, and explicit
    // triangular weights, rather than the production rolling-window classes.
    private static double Stoch(List<double> lows, List<double> highs, double value, int length,
        double fallback, out double span)
    {
        double lo = Double.MaxValue, hi = Double.MinValue;
        for (int i = Math.Max(0, lows.Count - length); i < lows.Count; i++)
        { lo = Math.Min(lo, lows[i]); hi = Math.Max(hi, highs[i]); }
        span = hi - lo;
        return span > 1e-12 ? Math.Max(0, Math.Min(100, 100 * (value - lo) / span)) : fallback;
    }
    private static double RefEma(double value, double previous, int length, bool first)
    {
        double alpha = 2.0 / (length + 1);
        return first ? value : alpha * value + (1 - alpha) * previous;
    }
    private static void ReferenceTest(int triangleLength)
    {
        Settings p = new Settings { CycleMode = 0, UseOriginalHAFast = false, CycleSmoothing = triangleLength };
        var engine = new SlingshotEngine(p);
        var lows = new List<double>(); var highs = new List<double>();
        var fs = new List<double>(); var ss = new List<double>(); var cn = new List<double>();
        var cycleHistory = new List<double>();
        double fast = 50, reference = 50, priorFn = 50, priorSn = 50, priorCn = 50;
        for (int bar = 1; bar <= 620; bar++)
        {
            double close = bar > 450 ? 100 : 100 + 4 * Math.Sin(bar * .043) + Math.Sin(bar * .49);
            double high = bar > 450 ? close : close + .3;
            double low = bar > 450 ? close : close - .4;
            Reading r = engine.Evaluate(bar, Start.AddSeconds(2 * bar), close, high, low, close, true);
            lows.Add(low); highs.Add(high);
            double fastSpan, slowSpan, ignored;
            double a = Stoch(lows, highs, close, p.FastLookback, 50, out fastSpan);
            double b = Stoch(lows, highs, close, p.SlowLookback, 50, out slowSpan);
            bool fv = fastSpan >= Math.Max(1e-12, p.MinPriceRangeTicks * p.Tick);
            bool sv = slowSpan >= Math.Max(1e-12, p.MinPriceRangeTicks * p.Tick);
            if (!fv) a = 50; if (!sv) b = 50;
            fs.Add(RefEma(a, bar == 1 ? 0 : fs[bar - 2], p.FastSmoothing, bar == 1));
            ss.Add(RefEma(b, bar == 1 ? 0 : ss[bar - 2], p.SlowSmoothing, bar == 1));
            double fn = Stoch(fs, fs, fs[bar - 1], p.FastNormalize, fv ? priorFn : 50, out ignored);
            double sn = Stoch(ss, ss, ss[bar - 1], p.SlowNormalize, sv ? priorSn : 50, out ignored);
            double c = Stoch(ss, ss, ss[bar - 1], p.CycleNormalize, sv ? priorCn : 50, out ignored);
            if (!fv) fn = 50; if (!sv) sn = c = 50;
            cn.Add(c);
            fast = RefEma(fn, fast, p.OutputSmoothing, bar == 1);
            reference = RefEma(sn, reference, p.OutputSmoothing, bar == 1);
            Near(r.FastStage, fs[bar - 1], "first fast stochastic stage");
            Near(r.SlowStage, ss[bar - 1], "first slow stochastic stage");
            Near(r.Fast, 2 * fast - 100, "nested fast against independent batch calculation");
            Near(r.Reference, 2 * reference - 100, "brown reference against batch calculation");
            if (bar >= triangleLength)
            {
                double weighted = 0, weightSum = 0;
                for (int offset = 0; offset < triangleLength; offset++)
                {
                    int weight = Math.Min(offset + 1, triangleLength - offset);
                    weighted += cn[bar - 1 - offset] * weight; weightSum += weight;
                }
                double expected = 2 * weighted / weightSum - 100;
                Near(r.Cycle, expected, "trailing triangular weights, no future data");
                cycleHistory.Add(expected);
                if (r.Ready)
                    Near(r.Slope, (expected - cycleHistory[cycleHistory.Count - 1 - p.SlopeBars]) / p.SlopeBars,
                        "cycle slope uses completed history");
            }
            Check(r.PriceRangeValid == (fv && sv), "quiet price-range gate");
            Check(Finite(r.Fast) && Finite(r.Cycle) && Finite(r.Reference) &&
                Math.Abs(r.Fast) <= 100.000001 && Math.Abs(r.Cycle) <= 100.000001 &&
                Math.Abs(r.Reference) <= 100.000001, "all plotted oscillators finite and bounded");
            if (bar > 560)
            {
                Near(r.Fast, 0, "flat prices return fast to neutral");
                Near(r.Cycle, 0, "flat prices return cycle to neutral");
                Check(!r.Long && !r.Short && !r.LoadedLong && !r.LoadedShort, "flat prices suppress signals");
            }
            priorFn = fn; priorSn = sn; priorCn = c;
        }
    }

    private static void OriginalFastTests()
    {
        foreach (bool native in new[] { true, false })
        foreach (int period in new[] { 1, 2, 4 })
        {
            var p = new Settings { CycleMode = 1, NativeHA = native, BodyFastPeriod = period, BodyBaseline = 20 + period };
            var engine = new SlingshotEngine(p);
            var original = new OriginalHA.SlingshotEngine(new OriginalHA.Settings {
                NativeHA = native, FastPeriod = period, Baseline = p.BodyBaseline, Direction = 0 });
            for (int bar = 1; bar <= 300; bar++)
            {
                DateTime time = Start.AddSeconds(2 * bar + (bar > 150 ? 120 : 0));
                double o = 100 + 3 * Math.Sin(bar * .07), c = o + .4 * Math.Cos(bar * .3);
                double h = Math.Max(o, c) + .3, l = Math.Min(o, c) - .2;
                for (int tick = 0; tick < 4; tick++)
                {
                    double previewClose = c + tick * .1;
                    double previewHigh = Math.Max(h, previewClose);
                    Reading a = engine.Evaluate(bar, time, o, previewHigh, l, previewClose, false);
                    OriginalHA.Reading b = original.Evaluate(bar, time, o, previewHigh, l, previewClose, false);
                    Near(a.Fast, b.Fast, "green preview matches original HA production engine");
                    Near(a.BodyScale, b.Scale, "preview uses exactly the original prior-range baseline");
                }
                Reading result = engine.Evaluate(bar, time, o, h, l, c, true);
                OriginalHA.Reading baseline = original.Evaluate(bar, time, o, h, l, c, true);
                Near(result.Fast, baseline.Fast, "completed green equals original HA production engine, including gaps");
                Near(result.PreviousFast, baseline.PreviousFast, "previous green equals original for threshold crossings");
                Near(result.BodyRaw, baseline.Raw, "signed body normalization matches original");
            }
        }
        var defaults = new SlingshotEngine(new Settings { CycleMode = 1 });
        var changedCycle = new SlingshotEngine(new Settings { CycleMode = 1, BandPassPeriod = 160, SlowLookback = 55, CycleNormalize = 31,
            CycleSmoothing = 22, SlopeBars = 7, OutputSmoothing = 9 });
        var changedBody = new SlingshotEngine(new Settings { CycleMode = 1, BodyBaseline = 35, BodyFastPeriod = 7 });
        var nestedMode = new SlingshotEngine(new Settings { CycleMode = 1, UseOriginalHAFast = false });
        bool cycleChanged = false, bodyChanged = false;
        for (int bar = 1; bar <= 400; bar++)
        {
            Reading a = Sample(defaults, bar, true, 0), b = Sample(changedCycle, bar, true, 0);
            Reading c = Sample(changedBody, bar, true, 0), d = Sample(nestedMode, bar, true, 0);
            Near(a.Fast, b.Fast, "cycle and brown smoothing settings cannot delay original green line");
            Check(a.FastReady == b.FastReady, "green visibility is independent of cycle warmup");
            Near(a.Cycle, c.Cycle, "body settings cannot change cycle calculation");
            Near(a.Cycle, d.Cycle, "switching green mode preserves cycle calculation");
            Near(a.Reference, d.Reference, "switching green mode preserves brown reference");
            Near(a.NestedFast, d.Fast, "optional v1 mode retains the earlier nested green calculation");
            cycleChanged |= Math.Abs(a.Cycle - b.Cycle) > 1;
            bodyChanged |= Math.Abs(a.Fast - c.Fast) > .01;
            Check(a.FastReady == (bar > 20), "default body green warms up independently after 20 prior bars");
        }
        Check(cycleChanged && bodyChanged, "independence checks exercise genuinely different filters");
    }

    private static void CycleModesTests()
    {
        double pass = FilterAmplitude(80), fastNoise = FilterAmplitude(8), slowDrift = FilterAmplitude(800);
        Check(pass > .98 && pass < 1.02, "band-pass retains its selected 80-bar cycle amplitude");
        Check(fastNoise < .1 * pass, "band-pass rejects much faster oscillation");
        Check(slowDrift < .1 * pass, "band-pass rejects much slower drift");
        foreach (int period in new[] { 8, 80, 120 })
        {
            var p = new Settings { CycleMode = 1, BandPassPeriod = period };
            var bandPass = new SlingshotEngine(p);
            var tsi = new SlingshotEngine(new Settings { CycleMode = 2, BandPassPeriod = period });
            var stochastic = new SlingshotEngine(new Settings { CycleMode = 0, BandPassPeriod = period });
            var ticked = new SlingshotEngine(new Settings { CycleMode = 1, BandPassPeriod = period });
            var scaled = new SlingshotEngine(new Settings { CycleMode = 1, BandPassPeriod = period, BandPassScaleTicks = 16 });
            double gamma = 1 / Math.Cos(4 * Math.PI * p.BandPassBandwidth / period);
            double alpha = gamma - Math.Sqrt(gamma * gamma - 1), beta = Math.Cos(2 * Math.PI / period);
            double x1 = 0, x2 = 0, bp1 = 0, bp2 = 0, m1 = 0, m2 = 0, a1 = 0, a2 = 0;
            var history = new List<double>();
            for (int bar = 1; bar <= 1000; bar++)
            {
                double c = 100 - .01 * bar + 3 * Math.Sin(2 * Math.PI * bar / 80) + .7 * Math.Sin(2 * Math.PI * bar / 11);
                DateTime time = Start.AddSeconds(2 * bar);
                for (int tick = 0; tick < 3; tick++)
                {
                    double pc = c + tick * .1;
                    ticked.Evaluate(bar, time, c, pc + .4, c - .5, pc, false);
                }
                Reading r = bandPass.Evaluate(bar, time, c, c + .4, c - .5, c, true);
                Reading t = tsi.Evaluate(bar, time, c, c + .4, c - .5, c, true);
                Reading s = stochastic.Evaluate(bar, time, c, c + .4, c - .5, c, true);
                Reading previewed = ticked.Evaluate(bar, time, c, c + .4, c - .5, c, true);
                Reading scale = scaled.Evaluate(bar, time, c, c + .4, c - .5, c, true);
                double bp = bar == 1 ? 0 : .5 * (1 - alpha) * (c - x2) + beta * (1 + alpha) * bp1 - alpha * bp2;
                double change = bar == 1 ? 0 : c - x1;
                m1 = RefEma(change, m1, p.TsiLong, bar == 1);
                a1 = RefEma(Math.Abs(change), a1, p.TsiLong, bar == 1);
                m2 = RefEma(m1, m2, p.TsiShort, bar == 1);
                a2 = RefEma(a1, a2, p.TsiShort, bar == 1);
                double expected = 100 * bp / (p.BandPassScaleTicks * p.Tick + Math.Abs(bp));
                Near(r.BandPassRaw, bp, "published band-pass recurrence against independent scalar reference");
                Near(r.Cycle, expected, "band-pass uses fixed tick scaling");
                Near(t.Cycle, a2 > p.Tick * 1e-9 ? 100 * m2 / a2 : 0, "TSI double-smoothed change ratio");
                Near(r.BandPass, t.BandPass, "cycle selector cannot change other candidate values");
                Near(r.Stochastic, s.Cycle, "legacy mode selects unchanged stochastic candidate");
                Near(r.Fast, t.Fast, "TSI selection cannot change original green");
                Near(r.Fast, s.Fast, "legacy selection cannot change original green");
                Near(r.Cycle, previewed.Cycle, "preview ticks cannot compound band-pass recursion");
                Near(r.Tsi, previewed.Tsi, "preview ticks cannot compound TSI recursion");
                Near(r.Fast, previewed.Fast, "preview ticks cannot compound green");
                Near(r.BandPassRaw, scale.BandPassRaw, "display scaling cannot change band-pass response");
                Check(r.Ready == (bar > p.Warmup), "mode-specific warmup");
                if (bar > p.Warmup)
                    Near(r.Slope, (expected - history[history.Count - p.SlopeBars]) / p.SlopeBars, "selected signed cycle slope");
                Check(Finite(r.Cycle) && Finite(t.Cycle) && Math.Abs(r.Cycle) <= 100 && Math.Abs(t.Cycle) <= 100.000001,
                    "candidate outputs finite and bounded");
                history.Add(expected);
                x2 = bar == 1 ? c : x1; x1 = c; bp2 = bp1; bp1 = bp;
            }
        }
        foreach (int mode in new[] { 0, 1, 2 })
        {
            var p = new Settings { CycleMode = mode };
            var flat = new SlingshotEngine(p);
            for (int bar = 1; bar <= p.Warmup + 20; bar++)
            {
                Reading r = flat.Evaluate(bar, Start.AddSeconds(2 * bar), 100, 100, 100, 100, true);
                Near(r.Fast, 0, "flat green neutral in every mode"); Near(r.Cycle, 0, "flat cycle neutral from startup");
                Check(!r.Long && !r.Short, "flat data produces no release");
            }
            var engine = new SlingshotEngine(p);
            for (int bar = 1; bar <= p.Warmup + 5; bar++) Sample(engine, bar, true, 0);
            int resetBar = p.Warmup + 6;
            DateTime resetTime = Start.AddDays(1);
            // A preview across the gap must not reset the committed state.
            engine.Evaluate(resetBar, resetTime, 100, 101, 99, 100, false);
            Reading reset = engine.Evaluate(resetBar, resetTime, 100, 101, 99, 100, true);
            var clean = new SlingshotEngine(new Settings { CycleMode = mode });
            clean.Evaluate(1, resetTime, 100, 101, 99, 100, true);
            Check(!reset.Ready && !reset.Long && !reset.Short, "mode-specific gap reset clears setup eligibility");
            for (int i = 1; i <= p.Warmup + 5; i++)
            {
                double c = 100 + Math.Sin(i * .11);
                DateTime time = resetTime.AddSeconds(2 * i);
                Reading a = engine.Evaluate(resetBar + i, time, c, c + .4, c - .4, c, true);
                Reading b = clean.Evaluate(1 + i, time, c, c + .4, c - .4, c, true);
                Near(a.Cycle, b.Cycle, "all recursive cycle state is reset across gaps");
                Near(a.Tsi, b.Tsi, "TSI state resets even when not selected");
                Check(a.Ready == b.Ready, "cycle readiness rebuild matches fresh calculation");
            }
        }
    }

    private static double FilterAmplitude(int inputPeriod)
    {
        var engine = new SlingshotEngine(new Settings { CycleMode = 1 });
        double energy = 0;
        for (int bar = 1; bar <= 8000; bar++)
        {
            double c = 100 + Math.Sin(2 * Math.PI * bar / inputPeriod);
            Reading r = engine.Evaluate(bar, Start.AddSeconds(2 * bar), c, c + .25, c - .25, c, true);
            if (bar > 4000) energy += r.BandPassRaw * r.BandPassRaw;
        }
        return Math.Sqrt(2 * energy / 4000);
    }

    private static void SlowClockTests()
    {
        Check(new Settings().CycleMode == 3, "new default selects independent slower-clock HA");
        foreach (int seconds in new[] { 4, 10, 20 })
        foreach (int period in new[] { 1, 2, 4 })
        {
            var clock = new SlowHAClock(seconds, 20, period, 3, .25);
            var engine = new SlingshotEngine(new Settings { CycleMode = 3, CycleSeconds = seconds });
            var legacy = new SlingshotEngine(new Settings { CycleMode = 1 });
            var ranges = new List<double>(); var values = new List<double>();
            double ho = 0, hc = 0, expected = 0, priorValue = 0, priorSlope = 0;
            var ticks = new List<double>();
            for (int bar = 1; bar <= 1000; bar++)
            {
                // Independent underlying ticks; direct slow OHLC does not use
                // the production aggregator's rolling high/low/open state.
                var local = new List<double>();
                for (int t = 0; t < 4; t++)
                {
                    double price = 100 - .004 * bar + 3 * Math.Sin((4 * bar + t) * .009) + .3 * Math.Cos((4 * bar + t) * .21);
                    local.Add(price); ticks.Add(price);
                }
                double o = local[0], c = local[3], h = Math.Max(Math.Max(local[0], local[1]), Math.Max(local[2], local[3]));
                double l = Math.Min(Math.Min(local[0], local[1]), Math.Min(local[2], local[3]));
                DateTime time = Start.AddSeconds(2 * bar);
                bool updated = clock.Add(time, o, h, l, c);
                SlowReading s = clock.At(time);
                Check(updated == (2 * bar % seconds == 0), "slow candle closes only at clock boundary");
                if (updated)
                {
                    double directHigh = Double.MinValue, directLow = Double.MaxValue;
                    foreach (double price in ticks) { directHigh = Math.Max(directHigh, price); directLow = Math.Min(directLow, price); }
                    double directClose = ticks[ticks.Count - 1], directOpen = ticks[0];
                    double nextHc = (directOpen + directHigh + directLow + directClose) / 4;
                    double nextHo = values.Count == 0 ? directOpen : (ho + hc) / 2;
                    double span = Math.Max(directHigh, Math.Max(nextHo, nextHc)) - Math.Min(directLow, Math.Min(nextHo, nextHc));
                    double sum = 0; for (int j = Math.Max(0, ranges.Count - 20); j < ranges.Count; j++) sum += ranges[j];
                    double scale = Math.Max(.25, ranges.Count == 0 ? .25 : sum / Math.Min(20, ranges.Count));
                    double body = nextHc - nextHo, raw = 100 * body / (scale + Math.Abs(body));
                    expected = RefEma(raw, expected, period, values.Count == 0);
                    Near(s.Open, directOpen, "10-second ordinary open against ticks");
                    Near(s.High, directHigh, "10-second ordinary high against ticks");
                    Near(s.Low, directLow, "10-second ordinary low against ticks");
                    Near(s.Close, directClose, "10-second ordinary close against ticks");
                    Near(s.HAOpen, nextHo, "HA open is calculated after aggregation");
                    Near(s.HAClose, nextHc, "HA close is calculated after aggregation");
                    Near(s.Value, expected, "slow body momentum against independent tick aggregation");
                    Near(s.Slope, values.Count >= 3 ? (expected - values[values.Count - 3]) / 3 : 0,
                        "slope measures slow candles, not held fast-chart samples");
                    Check(s.Ready == (values.Count + 1 > Math.Max(20, 3 * period) + 3), "slow warmup on slow clock");
                    values.Add(expected); ranges.Add(span); ho = nextHo; hc = nextHc; ticks.Clear();
                    priorValue = s.Value; priorSlope = s.Slope;
                }
                else if (values.Count > 0)
                {
                    Near(s.Value, priorValue, "forming source cannot move committed cycle");
                    Near(s.Slope, priorSlope, "slow slope is held through the entire next interval");
                }
                // Native-HA test input here is arbitrary but identical across
                // cycle modes; only the raw secondary stream feeds the clock.
                for (int preview = 0; preview < 2; preview++)
                {
                    Reading pr = engine.Evaluate(bar, time, o, h, l, c, false, s);
                    Check(!pr.Long && !pr.Short && !pr.NewClose, "slow-mode previews cannot print events");
                }
                Reading a = engine.Evaluate(bar, time, o, h, l, c, true, s);
                Reading b = legacy.Evaluate(bar, time, o, h, l, c, true);
                Near(a.Fast, b.Fast, "slow-clock mode preserves actual legacy green at every close");
                Check(a.FastReady == b.FastReady, "missing or warming slow source cannot delay green");
                Check(a.Ready == (bar > 20 && s.Ready), "signals gated by both clocks");
                if (a.Ready) { Near(a.Cycle, s.Value, "cycle selects completed slow candle"); Near(a.Slope, s.Slope, "cycle uses held slow slope"); }
                Check(!engine.Evaluate(bar, time, o, h, l, c, true, s).NewClose, "duplicate primary close is idempotent");
            }
        }
        var partial = new SlowHAClock(10, 1, 1, 1, .25);
        for (int sec = 4; sec <= 10; sec += 2) Check(!partial.Add(Start.AddSeconds(sec), 100, 101, 99, 100), "partial first bucket rejected");
        Check(!partial.At(Start.AddSeconds(10)).Ready, "partial initial bucket never warms cycle");
        for (int sec = 12; sec <= 60; sec += 2) partial.Add(Start.AddSeconds(sec), 100, 101, 99, 100);
        SlowReading committed = partial.At(Start.AddSeconds(60));
        Check(committed.Ready && committed.Candles == 5, "only five full slow candles committed");
        Check(!partial.Add(Start.AddSeconds(60), 100, 101, 99, 100), "identical source duplicate is ignored");
        Check(!partial.At(Start.AddSeconds(59)).Ready, "future slow data never eligible for earlier fast time");
        Check(partial.At(Start.AddSeconds(62)).Ready, "one fast-bar delivery delay allowed");
        Check(!partial.At(Start.AddSeconds(64)).Ready, "stale source disables signals");
        partial.Add(Start.AddSeconds(64), 100, 101, 99, 100);
        Check(!partial.At(Start.AddSeconds(64)).Ready, "missing two-second source bar resets slow state");
        Check(partial.At(Start.AddSeconds(64)).Generation != committed.Generation, "gap changes generation to cancel setups");
        bool rejected = false;
        try { partial.Add(Start.AddSeconds(64), 100, 102, 99, 100); } catch (ArgumentException) { rejected = true; }
        Check(rejected, "changed completed source is rejected rather than rewriting history");
        rejected = false;
        try { partial.Add(Start.AddSeconds(62), 100, 101, 99, 100); } catch (ArgumentException) { rejected = true; }
        Check(rejected, "backward source rejected");
        rejected = false;
        try { partial.Add(Start.AddSeconds(65), 100, 101, 99, 100); } catch (ArgumentException) { rejected = true; }
        Check(rejected, "unaligned source rejected");
        var noSource = new SlingshotEngine(new Settings());
        for (int bar = 1; bar <= 400; bar++)
        {
            Reading r = Sample(noSource, bar, true, 0);
            Check(!r.Ready && !r.Long && !r.Short && !r.LoadedLong && !r.LoadedShort, "missing ordinary source never creates cycle events");
            Check(r.FastReady == (bar > 20), "green remains available without ordinary source");
        }
        var cursor = new CompletedSourceCursor();
        var consumed = new List<int>();
        int current = 1;
        Func<int, DateTime> sourceTime = delegate(int ago) {
            Check(ago >= 0 && ago < current, "adapter never reads a future or out-of-bounds loaded index");
            return Start.AddSeconds((current - ago) * 2);
        };
        Action<int> consume = delegate(int ago) { consumed.Add(current - ago); };
        cursor.Drain(current, false, Start.AddSeconds(2), sourceTime, consume);
        Check(consumed.Count == 0, "forming secondary with matching end label is not a completed source");
        current = 2;
        cursor.Drain(current, false, Start.AddSeconds(2), sourceTime, consume);
        Check(consumed.Count == 1 && consumed[0] == 1, "deferred secondary is consumed after next source bar arrives");
        cursor.Drain(current, true, Start.AddSeconds(2), sourceTime, consume);
        Check(consumed.Count == 1, "future secondary close cannot cross primary time horizon");
        cursor.Drain(current, true, Start.AddSeconds(4), sourceTime, consume);
        cursor.Drain(current, true, Start.AddSeconds(4), sourceTime, consume);
        Check(consumed.Count == 2 && consumed[1] == 2, "source close delivered exactly once");
        current = 7;
        cursor.Drain(current, false, Start.AddSeconds(14), sourceTime, consume);
        Check(consumed.Count == 6, "cursor catches all unseen completed bars while deferring current forming bar");
        for (int i = 0; i < consumed.Count; i++) Check(consumed[i] == i + 1, "no source bars duplicated or skipped during catch-up");
        var gated = new SlingshotEngine(new Settings());
        for (int bar = 1; bar <= 22; bar++) Sample(gated, bar, true, 0);
        var injected = new SlowReading { Value = -50, Slope = -1, Ready = true, Generation = 1 };
        injected.End = injected.LastSource = Start.AddSeconds(46);
        Reading impulse = gated.Evaluate(23, Start.AddSeconds(46), 102, 103, 99, 100, true, injected);
        injected.End = injected.LastSource = Start.AddSeconds(48);
        Reading load = gated.Evaluate(24, Start.AddSeconds(48), 95, 106, 94, 105, true, injected);
        Check(impulse.Ready && load.LoadedShort, "mode 3 can arm a short after fast countertrend expansion");
        Reading lost = gated.Evaluate(25, Start.AddSeconds(50), 106, 107, 99, 100, true, null);
        Check(!lost.Ready && !lost.LoadedShort && !lost.Short, "lost source cancels loaded setup before potential crossing");
        injected.End = injected.LastSource = Start.AddSeconds(52); injected.Generation++;
        Reading recovered = gated.Evaluate(26, Start.AddSeconds(52), 106, 107, 99, 100, true, injected);
        Check(!recovered.Short && !recovered.LoadedShort, "source recovery cannot release old loaded setup");
    }

    private static void Tests()
    {
        OriginalFastTests();
        CycleModesTests();
        SlowClockTests();
        foreach (int period in new[] { 1, 11, 12 }) ReferenceTest(period);
        foreach (int direction in new[] { 1, -1 })
        {
            var p = new Settings { CycleMode = 1 }; var tracker = new SetupTracker(); Load(tracker, p, direction);
            Check(tracker.Armed, "mirrored countertrend excursion loads");
            Reading release = SetupStep(tracker, p, direction, 3, -15, -50, -10, -11, 1);
            Check(direction > 0 ? release.Long && !release.Short : release.Short && !release.Long,
                "threshold return releases even with cycle on opposite side of zero");
            Check(direction * release.Fast < 0, "release can precede fast zero crossing");
            Reading repeated = SetupStep(tracker, p, direction, 4, -14, -15, -9, -10, 1);
            Check(!repeated.Long && !repeated.Short, "no duplicate release");
            Reading reunion = SetupStep(tracker, p, direction, 5, 5, -14, -8, -9, 1);
            Check(direction > 0 ? reunion.ReturnLong : reunion.ReturnShort, "separate return-to-cycle marker");
            Reading after = SetupStep(tracker, p, direction, 6, 7, 5, -7, -8, 1);
            Check(!after.ReturnLong && !after.ReturnShort, "return event fires once");

            tracker = new SetupTracker(); Load(tracker, p, direction);
            Reading invalid = SetupStep(tracker, p, direction, 3, -15, -50, -10, -11, -.2);
            Check(!invalid.Long && !invalid.Short && !tracker.Armed &&
                (direction > 0 ? invalid.CanceledLong : invalid.CanceledShort), "opposing slope cancels setup");
            tracker = new SetupTracker(); Load(tracker, p, direction);
            Reading late = SetupStep(tracker, p, direction, 3, 30, -50, -10, -11, 1);
            Check(!late.Long && !late.Short && !tracker.Armed, "leap into cycle is not a late entry");
            tracker = new SetupTracker(); Load(tracker, p, direction);
            Reading quiet = Stage(-15 * direction, -50 * direction, -10 * direction, -11 * direction, direction);
            quiet.PriceRangeValid = false; tracker.Advance(p, direction, 3, quiet);
            Check(!quiet.Long && !quiet.Short && !tracker.Armed, "insufficient underlying price range cancels setup");
            tracker = new SetupTracker(); Load(tracker, p, direction);
            Reading exact = SetupStep(tracker, p, direction, 3, -20, -50, -10, -11, 1);
            Check(!exact.Long && !exact.Short && tracker.Armed, "threshold touch is not a crossing");
            Reading crossed = SetupStep(tracker, p, direction, 4, -15, -20, -9, -10, 1);
            Check(direction > 0 ? crossed.Long : crossed.Short, "crossing from exact threshold releases");
            p = new Settings { CycleMode = 1, Expiry = 2 }; tracker = new SetupTracker(); Load(tracker, p, direction);
            Reading stale = SetupStep(tracker, p, direction, 5, -15, -50, -10, -11, 1);
            Check(!stale.Long && !stale.Short && !tracker.Armed, "expiry prevents stale releases");
            p = new Settings { CycleMode = 1, Direction = -direction }; tracker = new SetupTracker(); Load(tracker, p, direction);
            Check(!tracker.Armed, "direction filter blocks opposite setup");
        }
        var counted = new SetupTracker(); var countSettings = new Settings { CycleMode = 1, LoadBars = 2 };
        Load(counted, countSettings, 1); Check(!counted.Armed, "two-bar load needs two qualifying bars");
        SetupStep(counted, countSettings, 1, 3, 0, -50, -10, -11, 1);
        SetupStep(counted, countSettings, 1, 4, -50, 0, -9, -10, 1);
        Check(!counted.Armed, "interrupted loads cannot accumulate");
        SetupStep(counted, countSettings, 1, 5, -50, -50, -8, -9, 1);
        Check(counted.Armed, "consecutive bars can load");

        var clean = new SlingshotEngine(new Settings { CycleMode = 1 }); var ticked = new SlingshotEngine(new Settings { CycleMode = 1 });
        for (int bar = 1; bar <= 500; bar++)
        {
            for (int tick = 0; tick < 7; tick++)
            {
                Reading preview = Sample(ticked, bar, false, tick - 3);
                Check(!preview.NewClose && !preview.Long && !preview.Short && !preview.LoadedLong &&
                    !preview.LoadedShort && !preview.ReturnLong && !preview.ReturnShort, "preview cannot commit markers");
            }
            Reading a = Sample(clean, bar, true, 0), b = Sample(ticked, bar, true, 0);
            Near(a.Fast, b.Fast, "tick count cannot change fast output");
            Near(a.Cycle, b.Cycle, "tick count cannot change cycle");
            Near(a.Reference, b.Reference, "tick count cannot change brown reference");
            Near(a.Slope, b.Slope, "tick count cannot change cycle slope");
            Check(a.Long == b.Long && a.Short == b.Short && a.ReturnLong == b.ReturnLong &&
                a.ReturnShort == b.ReturnShort && a.LoadedLong == b.LoadedLong && a.LoadedShort == b.LoadedShort,
                "close-only and ticked signal histories agree");
            Reading duplicate = Sample(ticked, bar, true, 0);
            Check(!duplicate.NewClose && duplicate.Long == b.Long && duplicate.Short == b.Short,
                "duplicate close preserves marker without duplicate event");
        }
        var gaps = new SlingshotEngine(new Settings { CycleMode = 0 });
        for (int bar = 1; bar <= 130; bar++) Sample(gaps, bar, true, 0);
        Reading reset = gaps.Evaluate(131, Start.AddHours(1), 100, 101, 99, 100, true);
        Check(!reset.Ready && !reset.Long && !reset.Short, "time gap clears readiness and state");
        Near(reset.Fast, 0, "gap clears nested normalization"); Near(reset.Cycle, 0, "gap clears TMA");
        var fresh = new SlingshotEngine(new Settings { CycleMode = 0 });
        fresh.Evaluate(1, Start.AddHours(1), 100, 101, 99, 100, true);
        for (int bar = 132; bar < 240; bar++)
        {
            DateTime time = Start.AddHours(1).AddSeconds((bar - 131) * 2);
            double c = 100 + Math.Sin(bar * .1);
            Reading a = gaps.Evaluate(bar, time, c, c + .5, c - .5, c, true);
            Reading b = fresh.Evaluate(bar - 130, time, c, c + .5, c - .5, c, true);
            Near(a.Fast, b.Fast, "gap rebuild fast matches newly seeded engine");
            Near(a.Cycle, b.Cycle, "gap rebuild cycle matches newly seeded engine");
            Check(a.Ready == b.Ready && a.Long == b.Long && a.Short == b.Short, "gap rebuild readiness and releases");
        }
        var skipped = new SlingshotEngine(new Settings { CycleMode = 1 });
        Sample(skipped, 1, true, 0); Check(!Sample(skipped, 3, true, 0).Ready, "bar-number gap resets");
        bool rejected = false;
        try { Sample(skipped, 2, true, 0); } catch (ArgumentException) { rejected = true; }
        Check(rejected, "backward bar index rejected");
        var noTimeReset = new SlingshotEngine(new Settings { CycleMode = 0, GapSeconds = 0 });
        for (int bar = 1; bar <= 130; bar++) Sample(noTimeReset, bar, true, 0);
        Check(noTimeReset.Evaluate(131, Start.AddHours(1), 100, 101, 99, 100, true).Ready,
            "zero gap setting disables elapsed-time reset");
        Check(!noTimeReset.Evaluate(132, Start, 100, 101, 99, 100, true).Ready,
            "backward timestamp resets even with elapsed-time reset disabled");
        rejected = false;
        try { new SlingshotEngine(new Settings { CycleMode = 1 }).Evaluate(1, Start, 100, 99, 101, 100, true); }
        catch (ArgumentException) { rejected = true; }
        Check(rejected, "invalid OHLC rejected");

        var ordinary = new SlingshotEngine(new Settings { CycleMode = 1, NativeHA = false });
        var native = new SlingshotEngine(new Settings { CycleMode = 1 });
        double ho = 0, hc = 0;
        for (int bar = 1; bar <= 320; bar++)
        {
            double o = 100 + Math.Sin(bar * .1), c = o + .4 * Math.Cos(bar * .23);
            double h = Math.Max(o, c) + .5, l = Math.Min(o, c) - .3;
            ho = bar == 1 ? o : (ho + hc) / 2; hc = (o + h + l + c) / 4;
            Reading a = ordinary.Evaluate(bar, Start.AddSeconds(2 * bar), o, h, l, c, true);
            Reading b = native.Evaluate(bar, Start.AddSeconds(2 * bar), ho,
                Math.Max(h, Math.Max(ho, hc)), Math.Min(l, Math.Min(ho, hc)), hc, true);
            Near(a.Fast, b.Fast, "raw OHLC and native HA source equivalence");
            Near(a.Cycle, b.Cycle, "source equivalence for cycle");
            Check(a.Long == b.Long && a.Short == b.Short, "source modes agree on releases");
        }
        foreach (Settings p in new[] { new Settings { CycleMode = 1, SlowLookback = 10 }, new Settings { CycleMode = 1, MinSlope = Double.NaN },
            new Settings { CycleMode = 1, CycleSmoothing = 0 }, new Settings { CycleMode = 1, ReturnBand = 25 }, new Settings { CycleMode = 1, Direction = 2 },
            new Settings { CycleMode = 1, GapSeconds = -1 }, new Settings { CycleMode = 1, Tick = 0 }, new Settings { CycleMode = 4 },
            new Settings { CycleMode = 1, BandPassPeriod = 7 }, new Settings { CycleMode = 1, BandPassBandwidth = .6 },
            new Settings { CycleMode = 1, BandPassScaleTicks = 0 }, new Settings { CycleMode = 1, TsiLong = 0 } })
        {
            rejected = false;
            try { new SlingshotEngine(p); } catch (ArgumentException) { rejected = true; }
            Check(rejected, "invalid settings rejected");
        }
        Console.WriteLine("Passed " + checks + " experimental slingshot checks.");
    }

    private static void Replay(string input, string output)
    {
        var engine = new SlingshotEngine(new Settings { CycleMode = 1 });
        var longerBandPass = new SlingshotEngine(new Settings { CycleMode = 1, BandPassPeriod = 120 });
        int bars = 0, longs = 0, shorts = 0, returns = 0;
        using (var reader = new StreamReader(input))
        using (var writer = new StreamWriter(output))
        {
            string[] header = reader.ReadLine().Split(',');
            int ti = Array.IndexOf(header, "Time"), oi = Array.IndexOf(header, "HAOpen");
            int hi = Array.IndexOf(header, "HAHigh"), li = Array.IndexOf(header, "HALow"), ci = Array.IndexOf(header, "HAClose");
            if (ti < 0 || oi < 0 || hi < 0 || li < 0 || ci < 0) throw new Exception("Expected Time and HA OHLC columns.");
            writer.WriteLine("Time,Open,High,Low,Close,Fast,Cycle,Reference,Slope,Ready,FastReady,PriceRangeValid,LoadedLong,LoadedShort,Long,Short,ReturnLong,ReturnShort,NestedFast,Stochastic,BandPass,Tsi,BandPass120,BandPassReady,TsiReady,StochasticReady");
            string line;
            while ((line = reader.ReadLine()) != null)
            {
                string[] cells = line.Split(',');
                DateTime time = DateTime.Parse(cells[ti], CultureInfo.InvariantCulture);
                double o = Double.Parse(cells[oi], CultureInfo.InvariantCulture), h = Double.Parse(cells[hi], CultureInfo.InvariantCulture);
                double l = Double.Parse(cells[li], CultureInfo.InvariantCulture), c = Double.Parse(cells[ci], CultureInfo.InvariantCulture);
                Reading r = engine.Evaluate(++bars, time, o, h, l, c, true);
                Reading longer = longerBandPass.Evaluate(bars, time, o, h, l, c, true);
                if (!Finite(r.Fast) || !Finite(r.Cycle) || !Finite(r.Reference) ||
                    Math.Abs(r.Fast) > 100.000001 || Math.Abs(r.Cycle) > 100.000001 || Math.Abs(r.Reference) > 100.000001 ||
                    !Finite(r.Tsi) || !Finite(longer.BandPass) || Math.Abs(r.Tsi) > 100.000001 || Math.Abs(longer.BandPass) > 100.000001)
                    throw new Exception("Nonfinite or unbounded replay output at bar " + bars);
                if ((r.Long || r.Short) && (!r.Ready || !r.PriceRangeValid)) throw new Exception("Invalid replay release.");
                if (r.Long) longs++; if (r.Short) shorts++; if (r.ReturnLong || r.ReturnShort) returns++;
                writer.WriteLine(String.Join(",", new[] { cells[ti], cells[oi], cells[hi], cells[li], cells[ci],
                    r.Fast.ToString("R", CultureInfo.InvariantCulture), r.Cycle.ToString("R", CultureInfo.InvariantCulture),
                    r.Reference.ToString("R", CultureInfo.InvariantCulture), r.Slope.ToString("R", CultureInfo.InvariantCulture),
                    r.Ready.ToString(), r.FastReady.ToString(), r.PriceRangeValid.ToString(), r.LoadedLong.ToString(), r.LoadedShort.ToString(),
                    r.Long.ToString(), r.Short.ToString(), r.ReturnLong.ToString(), r.ReturnShort.ToString(),
                    r.NestedFast.ToString("R", CultureInfo.InvariantCulture), r.Stochastic.ToString("R", CultureInfo.InvariantCulture),
                    r.BandPass.ToString("R", CultureInfo.InvariantCulture), r.Tsi.ToString("R", CultureInfo.InvariantCulture),
                    longer.BandPass.ToString("R", CultureInfo.InvariantCulture), r.BandPassReady.ToString(),
                    r.TsiReady.ToString(), r.StochasticReady.ToString() }));
            }
        }
        Console.WriteLine("Replay: " + bars + " HA bars; " + longs + " LONG, " + shorts + " SHORT releases; " + returns +
            " returns. Calculation check only; no range EMA filter or P&L test.");
    }
    private static void ReplayRaw(string input, string output)
    {
        var engine = new SlingshotEngine(new Settings { NativeHA = false });
        var legacy = new SlingshotEngine(new Settings { NativeHA = false, CycleMode = 1 });
        var clock = new SlowHAClock(10, 20, 2, 3, .25);
        int bars = 0, longs = 0, shorts = 0, loaded = 0, ready = 0;
        double ho = 0, hc = 0;
        using (var reader = new StreamReader(input))
        using (var writer = new StreamWriter(output))
        {
            string[] header = reader.ReadLine().Split(',');
            int ti = Array.IndexOf(header, "Time"), oi = Array.IndexOf(header, "RawOpen"), hi = Array.IndexOf(header, "RawHigh"),
                li = Array.IndexOf(header, "RawLow"), ci = Array.IndexOf(header, "RawClose");
            if (ti < 0 || oi < 0 || hi < 0 || li < 0 || ci < 0) throw new Exception("Mode 3 requires explicitly ordinary Time,RawOpen,RawHigh,RawLow,RawClose. HA diagnostic OHLC cannot be substituted.");
            writer.WriteLine("Time,Open,High,Low,Close,Fast,Cycle,Reference,Slope,Ready,FastReady,PriceRangeValid,LoadedLong,LoadedShort,Long,Short,ReturnLong,ReturnShort,NestedFast,SlowEnd,SlowCandles,BandPass,CycleMode");
            string line;
            while ((line = reader.ReadLine()) != null)
            {
                string[] cells = line.Split(',');
                DateTime time = DateTime.Parse(cells[ti], CultureInfo.InvariantCulture);
                double o = Double.Parse(cells[oi], CultureInfo.InvariantCulture), h = Double.Parse(cells[hi], CultureInfo.InvariantCulture),
                    l = Double.Parse(cells[li], CultureInfo.InvariantCulture), c = Double.Parse(cells[ci], CultureInfo.InvariantCulture);
                clock.Add(time, o, h, l, c);
                SlowReading s = clock.At(time);
                Reading r = engine.Evaluate(++bars, time, o, h, l, c, true, s);
                Reading old = legacy.Evaluate(bars, time, o, h, l, c, true);
                Near(r.Fast, old.Fast, "raw replay retains green exactly");
                if ((r.Long || r.Short) && (!r.Ready || !r.PriceRangeValid)) throw new Exception("Invalid slow-clock replay release.");
                if (r.Long) longs++; if (r.Short) shorts++; if (r.LoadedLong || r.LoadedShort) loaded++; if (r.Ready) ready++;
                double nextHc = (o + h + l + c) / 4, nextHo = bars == 1 ? o : (ho + hc) / 2;
                ho = nextHo; hc = nextHc;
                writer.WriteLine(String.Join(",", new[] { cells[ti], ho.ToString("R", CultureInfo.InvariantCulture),
                    Math.Max(h, Math.Max(ho, hc)).ToString("R", CultureInfo.InvariantCulture),
                    Math.Min(l, Math.Min(ho, hc)).ToString("R", CultureInfo.InvariantCulture), hc.ToString("R", CultureInfo.InvariantCulture),
                    r.Fast.ToString("R", CultureInfo.InvariantCulture), r.Cycle.ToString("R", CultureInfo.InvariantCulture),
                    r.Reference.ToString("R", CultureInfo.InvariantCulture), r.Slope.ToString("R", CultureInfo.InvariantCulture),
                    r.Ready.ToString(), r.FastReady.ToString(), r.PriceRangeValid.ToString(), r.LoadedLong.ToString(), r.LoadedShort.ToString(),
                    r.Long.ToString(), r.Short.ToString(), r.ReturnLong.ToString(), r.ReturnShort.ToString(),
                    r.NestedFast.ToString("R", CultureInfo.InvariantCulture), s.End.ToString("s"), s.Candles.ToString(),
                    old.BandPass.ToString("R", CultureInfo.InvariantCulture), "3" }));
            }
        }
        Console.WriteLine("Raw-source replay: " + bars + " bars; " + ready + " eligible; " + loaded + " loaded observations; " +
            longs + " LONG / " + shorts + " SHORT releases. All green values match prior mode. Calculation check, not P&L.");
    }
    static void Main(string[] args)
    {
        Tests();
        if (args.Length == 3 && args[2] == "raw") ReplayRaw(args[0], args[1]);
        else if (args.Length == 2) Replay(args[0], args[1]);
    }
}
