using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

class TwoSecondMomentumTests
{
    // PRODUCTION_ENGINE
    private static int checks;
    private static readonly DateTime Start = new DateTime(2026, 10, 24, 6, 30, 0);

    private static void Check(bool condition, string message)
    {
        checks++;
        if (!condition) throw new Exception(message);
    }
    private static void Near(double a, double b, string message) { Check(Math.Abs(a - b) < 1e-8, message); }
    private static Settings Simple(int direction)
    {
        return new Settings { VelocityBars = 1, Smooth = 1, Baseline = 2, MinExcursion = 2,
            ExcursionMultiple = 0, MinImpulse = .5, ImpulseMultiple = 0,
            MinTurn = .25, TurnMultiple = 0, Direction = direction };
    }
    private static Reading Bar(MomentumEngine e, int number, double close, bool completed)
    {
        return e.Evaluate(number, Start.AddSeconds(2 * number), close, close + .125, close - .125, close, completed);
    }
    private static void Warm(MomentumEngine e)
    {
        Bar(e, 1, 100, true); Bar(e, 2, 100, true);
        Check(Bar(e, 3, 100, true).Ready, "baseline warms on prior completed bars");
    }
    private static void Arm(MomentumEngine e, int side)
    {
        Warm(e);
        Reading impulse = Bar(e, 4, 100 + .5 * side, true);
        Check(side > 0 ? impulse.ShortArmed : impulse.LongArmed, "meaningful excursion arms mirrored setup");
        Check(!impulse.Short && !impulse.Long && !impulse.ShortWarning && !impulse.LongWarning,
            "impulse alone is neither stall nor failure");
    }

    private static void Tests()
    {
        foreach (int side in new[] { 1, -1 })
        {
            var e = new MomentumEngine(Simple(-side)); Arm(e, side);
            Reading warning = Bar(e, 5, 100 + .75 * side, true);
            Check(side > 0 ? warning.ShortWarning : warning.LongWarning,
                "warning appears while price still advances, at half peak speed");
            Check(!warning.Short && !warning.Long, "slowing alone cannot produce an arrow");
            Reading pause = Bar(e, 6, 100 + .75 * side, true);
            Check(!pause.ShortWarning && !pause.LongWarning && !pause.Short && !pause.Long,
                "zero velocity is a pause, with no repeated warning");
            Reading preview = Bar(e, 7, 100 + .5 * side, false);
            Check(!preview.Short && !preview.Long && !preview.NewClose && !preview.ShortWarning && !preview.LongWarning,
                "preview exposes no events");
            Bar(e, 7, 100 + 2 * side, false);
            Reading turn = Bar(e, 7, 100 + .5 * side, true);
            Check(side > 0 ? turn.Short && !turn.Long : turn.Long && !turn.Short,
                "negative oriented velocity plus price break triggers correct arrow");
            Near(turn.RetreatTicks, 1.5, "retreat measures extreme-to-confirmation price distance in ticks");
            Reading duplicate = Bar(e, 7, 100 + .5 * side, true);
            Check(!duplicate.NewClose && duplicate.Short == turn.Short && duplicate.Long == turn.Long,
                "duplicate close retains plots without another drawing or alert");
            for (int n = 8; n <= 12; n++)
            {
                Reading continuation = Bar(e, n, 100 + (7 - n) * .25 * side, true);
                Check(!continuation.Short && !continuation.Long, "continuing decline cannot repeat the same signal");
            }
            Bar(e, 13, 99 + .5 * side, true);
            // A separate explicit sequence tests fresh rearming below.
        }

        var fresh = new MomentumEngine(Simple(-1)); Arm(fresh, 1);
        Check(Bar(fresh, 5, 100, true).Short, "abrupt reversal can warn and confirm on the same completed candle");
        Bar(fresh, 6, 99.75, true);
        Check(Bar(fresh, 7, 100.5, true).ShortArmed, "fresh meaningful rally can rearm after consumed setup");
        Check(Bar(fresh, 8, 100, true).Short, "fresh rally generates one new signal");

        var resumed = new MomentumEngine(Simple(-1)); Arm(resumed, 1);
        Check(Bar(resumed, 5, 100.75, true).ShortWarning, "first slowdown warns");
        Check(!Bar(resumed, 6, 101.5, true).Short, "renewed rally invalidates the immediate stall");
        Check(Bar(resumed, 7, 101.75, true).ShortWarning, "new slowdown can warn after renewed momentum");

        var gated = new MomentumEngine(Simple(-1)); Arm(gated, 1);
        Reading narrow = Bar(gated, 5, 100.4375, true);
        Check(narrow.VelocityTicks < 0 && !narrow.Short, "negative velocity without previous-low break is insufficient");
        Check(Bar(gated, 6, 100.25, true).Short, "later price confirmation allowed while setup remains valid");
        var ungatedSettings = Simple(-1); ungatedSettings.PriceConfirmation = false;
        var ungated = new MomentumEngine(ungatedSettings); Arm(ungated, 1);
        Check(Bar(ungated, 5, 100.4375, true).Short, "optional early mode omits price-break confirmation");

        var tinySettings = Simple(-1); tinySettings.MinExcursion = 8;
        var tiny = new MomentumEngine(tinySettings); Warm(tiny);
        Bar(tiny, 4, 100.5, true); Bar(tiny, 5, 100.75, true);
        Check(!Bar(tiny, 6, 100, true).Short, "small excursion cannot qualify through a percentage slowdown");
        var slowSettings = Simple(-1); slowSettings.MinImpulse = 5;
        var slow = new MomentumEngine(slowSettings); Warm(slow);
        Bar(slow, 4, 100.5, true); Bar(slow, 5, 100.75, true);
        Check(!Bar(slow, 6, 100, true).Short, "excursion without sufficient peak velocity cannot qualify");

        var fixedSettings = Simple(-1); fixedSettings.TurnMultiple = 1;
        var fixedScale = new MomentumEngine(fixedSettings); Arm(fixedScale, 1);
        Reading expansion = fixedScale.Evaluate(5, Start.AddSeconds(10), 100.5, 110, 90, 100.75, true);
        Near(expansion.ShortThresholdTicks, 1, "setup freezes scale from before rally start");
        Reading afterExpansion = Bar(fixedScale, 6, 100.75, true);
        Check(afterExpansion.ScaleTicks > expansion.ScaleTicks, "rolling baseline sees new volatility");
        Near(afterExpansion.ShortThresholdTicks, 1, "baseline changes cannot move active setup threshold");
        Near(afterExpansion.VelocityTicks, 0, "velocity never depends on normalization denominator");

        var expirySettings = Simple(-1); expirySettings.Expiry = 2;
        var expired = new MomentumEngine(expirySettings); Arm(expired, 1);
        Bar(expired, 5, 100.5, true); Bar(expired, 6, 100.5, true);
        Check(!Bar(expired, 7, 100, true).Short, "stale setup expires before later reversal");
        var risingExpiry = new MomentumEngine(expirySettings); Arm(risingExpiry, 1);
        for (int n = 5; n <= 10; n++) Bar(risingExpiry, n, 100.5 + .25 * (n - 4), true);
        Check(Bar(risingExpiry, 11, 100, true).Short, "new closing highs refresh expiry during a sustained rally");

        var blocked = new MomentumEngine(Simple(1)); Warm(blocked);
        Bar(blocked, 4, 100.5, true); Bar(blocked, 5, 100.75, true);
        Check(!Bar(blocked, 6, 100, true).Short, "long-only mode suppresses short state and arrows");

        var flat = new MomentumEngine(new Settings());
        for (int n = 1; n < 80; n++)
        {
            Reading r = flat.Evaluate(n, Start.AddSeconds(2 * n), 100, 100, 100, 100, true);
            Near(r.VelocityTicks, 0, "flat prices have zero velocity");
            Check(!r.Short && !r.Long && !r.ShortWarning && !r.LongWarning, "flat prices never signal");
            Check(Finite(r.ScaleTicks), "zero ranges retain a finite tick-size floor");
        }

        var rawSettings = Simple(0); rawSettings.VelocityBars = 3; rawSettings.Smooth = 2;
        var raw = new MomentumEngine(rawSettings);
        Bar(raw, 1, 100, true); Bar(raw, 2, 100, true); Bar(raw, 3, 100, true);
        Reading seed = Bar(raw, 4, 100.75, true);
        Near(seed.RawTicks, 1, "three-bar displacement is divided by three");
        Check(!seed.Ready, "smoothing warmup required after first complete velocity window");
        Reading smoothed = Bar(raw, 5, 101.5, true);
        Near(smoothed.VelocityTicks, 5.0 / 3, "EMA is applied to actual unnormalized velocity");
        Check(smoothed.Ready, "baseline and smoothing warmup complete");

        var clean = new MomentumEngine(new Settings());
        var ticked = new MomentumEngine(new Settings());
        int shortCount = 0, longCount = 0;
        for (int n = 1; n <= 1000; n++)
        {
            double price = 100 + 2 * Math.Sin(n * .18);
            for (int t = 0; t < 5; t++) Bar(ticked, n, price + t - 2, false);
            Reading a = Bar(clean, n, price, true), b = Bar(ticked, n, price, true);
            Near(a.VelocityTicks, b.VelocityTicks, "intrabar previews cannot compound EMA");
            Near(a.ScaleTicks, b.ScaleTicks, "intrabar previews cannot alter baseline");
            Check(a.Short == b.Short && a.Long == b.Long && a.ShortWarning == b.ShortWarning &&
                a.LongWarning == b.LongWarning && a.ShortArmed == b.ShortArmed && a.LongArmed == b.LongArmed,
                "tick-preview path equals close-only calculation");
            if (a.Short) shortCount++; if (a.Long) longCount++;
        }
        Check(shortCount > 5 && longCount > 5, "default settings detect both directions on controlled oscillating prices");

        foreach (int gapKind in new[] { 0, 1, 2 })
        {
            var gap = new MomentumEngine(Simple(-1)); Arm(gap, 1);
            int n = gapKind == 2 ? 6 : 5;
            DateTime time = gapKind == 0 ? Start.AddSeconds(12) : gapKind == 1 ? Start.AddSeconds(4) : Start.AddSeconds(10);
            gap.Evaluate(n, time, 100, 100.125, 99.875, 100, false);
            Reading r = gap.Evaluate(n, time, 100, 100.125, 99.875, 100, true);
            Check(!r.Ready && !r.Short && !r.ShortArmed, "missing interval, backwards clock or skipped bar resets setup");
            Check(!gap.Evaluate(n + 1, time.AddSeconds(2), 100, 100.125, 99.875, 100, true).Ready,
                "gap requires fresh baseline warmup");
        }

        foreach (double invalid in new[] { 0, -1, Double.NaN, Double.PositiveInfinity })
        {
            var s = new Settings(); s.MinTurn = invalid;
            bool rejected = false;
            try { new MomentumEngine(s); } catch (ArgumentException) { rejected = true; }
            Check(rejected, "invalid turn floors rejected");
        }
        var invalidFraction = new Settings(); invalidFraction.StallFraction = 1;
        bool fractionRejected = false;
        try { new MomentumEngine(invalidFraction); } catch (ArgumentException) { fractionRejected = true; }
        Check(fractionRejected, "stall fraction must be strictly between zero and one");
        var invalidOHLC = new MomentumEngine(new Settings());
        bool ohlcRejected = false;
        try { invalidOHLC.Evaluate(1, Start, 100, 99, 98, 100, true); }
        catch (ArgumentException) { ohlcRejected = true; }
        Check(ohlcRejected, "invalid OHLC rejected");
        Console.WriteLine("Passed " + checks + " 2-sec Momentum checks.");
    }

    private static void Replay(string input, string output)
    {
        var engine = new MomentumEngine(new Settings());
        int bars = 0, longs = 0, shorts = 0, warnings = 0;
        using (var reader = new StreamReader(input))
        using (var writer = new StreamWriter(output))
        {
            string[] header = reader.ReadLine().TrimStart('\ufeff').Split(',');
            int ti = Array.IndexOf(header, "Time");
            int oi = Column(header, "Open"), hi = Column(header, "High");
            int li = Column(header, "Low"), ci = Column(header, "Close");
            if (ti < 0) throw new ArgumentException("CSV requires Time.");
            writer.WriteLine("Time,Open,High,Low,Close,VelocityTicks,RawTicks,ScaleTicks,Ready,ShortArmed,LongArmed,ShortWarning,LongWarning,Short,Long,RetreatTicks");
            string line;
            while ((line = reader.ReadLine()) != null)
            {
                if (String.IsNullOrWhiteSpace(line)) continue;
                string[] c = line.Split(',');
                double open = Double.Parse(c[oi], CultureInfo.InvariantCulture), high = Double.Parse(c[hi], CultureInfo.InvariantCulture);
                double low = Double.Parse(c[li], CultureInfo.InvariantCulture), close = Double.Parse(c[ci], CultureInfo.InvariantCulture);
                Reading r = engine.Evaluate(++bars, DateTime.Parse(c[ti], CultureInfo.InvariantCulture), open, high, low, close, true);
                if (r.Long) longs++; if (r.Short) shorts++; if (r.ShortWarning || r.LongWarning) warnings++;
                writer.WriteLine(String.Join(",", new[] { c[ti], c[oi], c[hi], c[li], c[ci],
                    r.VelocityTicks.ToString("R", CultureInfo.InvariantCulture), r.RawTicks.ToString("R", CultureInfo.InvariantCulture),
                    r.ScaleTicks.ToString("R", CultureInfo.InvariantCulture), r.Ready.ToString(),
                    r.ShortArmed.ToString(), r.LongArmed.ToString(), r.ShortWarning.ToString(), r.LongWarning.ToString(),
                    r.Short.ToString(), r.Long.ToString(), r.RetreatTicks.ToString("R", CultureInfo.InvariantCulture) }));
            }
        }
        Console.WriteLine("Replay: " + bars + " ordinary bars, " + shorts + " short turns, " + longs +
            " long turns, " + warnings + " stall warnings. Calculation check only; no range-chart filter or trade outcomes.");
    }
    private static int Column(string[] header, string name)
    {
        int i = Array.IndexOf(header, "Raw" + name);
        if (i < 0) i = Array.IndexOf(header, name);
        if (i < 0) throw new ArgumentException("CSV requires ordinary " + name + " or Raw" + name + "; HA columns are not supported.");
        return i;
    }
    static void Main(string[] args) { Tests(); if (args.Length == 2) Replay(args[0], args[1]); }
}
