using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

class RangeBarSlingshotTests
{
    // PRODUCTION_ENGINE
    private static int checks;
    private static readonly DateTime Start = new DateTime(2026, 10, 17, 6, 30, 0);
    private static void Check(bool value, string message)
    {
        checks++; if (!value) throw new Exception(message);
    }
    private static void Near(double actual, double expected, string message)
    {
        Check(Math.Abs(actual - expected) < 1e-9, message);
    }
    private static Reading Bar(SlingshotEngine engine, int bar, double close, bool closed)
    {
        // Four-tick span. Close at an extreme; open need not control momentum.
        return engine.Evaluate(bar, Start.AddSeconds(2 * bar), close, close + .5, close - .5, close, closed);
    }
    private static Reading Move(SlingshotEngine engine, int bar, double previous, double close, bool closed)
    {
        double high = close >= previous ? close : close + 1;
        double low = close >= previous ? close - 1 : close;
        return engine.Evaluate(bar, Start.AddSeconds(2 * bar), previous, high, low, close, closed);
    }
    private static void Seed(SlingshotEngine engine, int direction)
    {
        for (int bar = 1; bar <= 120; bar++) Move(engine, bar, 1000 + direction * (bar - 1), 1000 + direction * bar, true);
    }
    private static Reading Pullback(SlingshotEngine engine, int direction, int bars)
    {
        Reading last = null;
        for (int n = 1; n <= bars; n++)
            last = Move(engine, 120 + n, 1000 + direction * (121 - n), 1000 + direction * (120 - n), true);
        return last;
    }
    private static Reading Recover(SlingshotEngine engine, int direction, int bars, bool closed)
    {
        return Move(engine, 121 + bars, 1000 + direction * (120 - bars), 1000 + direction * (121 - bars), closed);
    }
    private static void Tests()
    {
        foreach (int direction in new[] { 1, -1 })
        foreach (int depth in new[] { 3, 9 })
        {
            var engine = new SlingshotEngine(new Settings()); Seed(engine, direction);
            Reading load = Pullback(engine, direction, depth);
            Check(direction > 0 ? load.LoadedLong : load.LoadedShort, "range pullback arms in trend direction");
            Check(!load.Long && !load.Short, "load is distinct from release");
            Reading preview = Recover(engine, direction, depth, false);
            Check(!preview.Long && !preview.Short && !preview.LoadedLong && !preview.LoadedShort,
                "forming range bar cannot print stage markers");
            Reading release = Recover(engine, direction, depth, true);
            Check(direction > 0 ? release.Long && !release.Short : release.Short && !release.Long,
                "mirrored EMA bounce and threshold recovery release");
            Check(release.EntryEma == (depth == 3 ? 8 : 24), "correct 8/24 EMA touch family recorded");
            Check(direction * release.Fast < 0, "early release precedes oscillator zero crossing");
            Check(direction * (release.Cycle - release.Fast) > 3, "release precedes full convergence");
            Reading duplicate = Recover(engine, direction, depth, true);
            Check(!duplicate.NewClose && duplicate.Long == release.Long && duplicate.Short == release.Short,
                "duplicate close retains marker without duplicate alert event");
            bool returned = false;
            double previous = 1000 + direction * (121 - depth);
            for (int n = 1; n <= 8; n++)
            {
                Reading r = Move(engine, 121 + depth + n, previous, previous + direction, true);
                previous += direction;
                Check(!r.Long && !r.Short, "continuation cannot repeat entry");
                if (r.ReturnLong || r.ReturnShort)
                {
                    Check(!returned, "only one reunion per spring"); returned = true;
                }
            }
            Check(returned, "later directional continuation can rejoin cycle");
        }

        var noTouch = new SlingshotEngine(new Settings()); Seed(noTouch, 1);
        Check(Pullback(noTouch, 1, 2).LoadedLong, "momentum can load before price reaches EMA");
        Check(!Recover(noTouch, 1, 2, true).Long, "threshold return without EMA contact cannot release");

        var strongGate = new Settings { MinFastSlope = 10 };
        var noPriorSlope = new SlingshotEngine(strongGate); Seed(noPriorSlope, 1);
        Check(!Pullback(noPriorSlope, 1, 3).LoadedLong, "prior EMA slope must qualify before loading");
        var gapGate = new SlingshotEngine(new Settings { MinEmaGap = 1000 }); Seed(gapGate, 1);
        Check(!Pullback(gapGate, 1, 3).LoadedLong, "compressed EMA relationship cannot qualify impulse");
        var directionGate = new SlingshotEngine(new Settings { Direction = -1 }); Seed(directionGate, 1);
        Check(!Pullback(directionGate, 1, 3).LoadedLong && !Recover(directionGate, 1, 3, true).Long,
            "short-only mode suppresses long stages");
        var penetration = new SlingshotEngine(new Settings { MaxPenetration = 0 }); Seed(penetration, 1);
        Pullback(penetration, 1, 9);
        Check(!Recover(penetration, 1, 9, true).Long, "closing beyond allowed 24 EMA penetration invalidates spring");
        var failedContext = new SlingshotEngine(new Settings()); Seed(failedContext, 1);
        Pullback(failedContext, 1, 15);
        Check(!Recover(failedContext, 1, 15, true).Long, "trend/cycle failure cannot resurrect old load");

        var stale = new SlingshotEngine(new Settings { Expiry = 2 }); Seed(stale, 1);
        Pullback(stale, 1, 4);
        Check(!Recover(stale, 1, 4, true).Long, "expired loaded spring cannot support later recovery");
        var wrongRange = new SlingshotEngine(new Settings()); Seed(wrongRange, 1);
        Pullback(wrongRange, 1, 3);
        Reading mismatch = wrongRange.Evaluate(124, Start.AddSeconds(248), 1117, 1118.25, 1117, 1118, true);
        Check(!mismatch.RangeMatches && !mismatch.Long, "five-tick bar cannot release configured four-tick setup");
        Check(!Move(wrongRange, 125, 1118, 1119, true).Long, "range mismatch consumes old spring");

        var gap = new SlingshotEngine(new Settings()); Seed(gap, 1); Pullback(gap, 1, 3);
        Reading longGap = gap.Evaluate(124, Start.AddHours(2), 1117, 1118, 1117, 1118, true);
        Check(!longGap.Ready && !longGap.Long, "large time gap resets state and warm-up");
        var normalRangeTiming = new SlingshotEngine(new Settings()); Seed(normalRangeTiming, 1);
        Reading slowBar = normalRangeTiming.Evaluate(121, Start.AddMinutes(7), 1120, 1120, 1119, 1119, true);
        Check(slowBar.Ready, "ordinary minutes-long range bar does not inherit HA thirty-second reset");
        var skip = new SlingshotEngine(new Settings()); Seed(skip, 1);
        Check(!Move(skip, 122, 1120, 1119, true).Ready, "skipped bar number resets context");

        var decline = new SlingshotEngine(new Settings()); Seed(decline, 1); Pullback(decline, 1, 3);
        double last = 1117;
        for (int n = 1; n <= 5; n++)
        {
            Reading r = Move(decline, 123 + n, last, last - .05, true); last -= .05;
            Check(!r.Long, "weakening adverse movement alone cannot satisfy price rejection");
        }

        var clean = new SlingshotEngine(new Settings()); var ticked = new SlingshotEngine(new Settings());
        for (int bar = 1; bar <= 300; bar++)
        {
            double close = 1000 + bar * .4 + 3 * Math.Sin(bar * .4);
            for (int tick = 0; tick < 5; tick++) Bar(ticked, bar, close - .2 + tick * .1, false);
            Reading a = Bar(clean, bar, close, true), b = Bar(ticked, bar, close, true);
            Near(a.Fast, b.Fast, "previews cannot compound fast momentum");
            Near(a.Cycle, b.Cycle, "previews cannot compound cycle");
            Near(a.EmaFast, b.EmaFast, "previews cannot compound 8 EMA");
            Near(a.EmaSlow, b.EmaSlow, "previews cannot compound 24 EMA");
            Near(a.FastSlope, b.FastSlope, "previews cannot affect slope history");
            Check(a.Long == b.Long && a.Short == b.Short && a.LoadedLong == b.LoadedLong &&
                a.LoadedShort == b.LoadedShort && a.ReturnLong == b.ReturnLong && a.ReturnShort == b.ReturnShort,
                "intrabar and close-only event histories agree");
        }
        var geometryA = new SlingshotEngine(new Settings()); var geometryB = new SlingshotEngine(new Settings());
        for (int bar = 1; bar <= 130; bar++)
        {
            double close = 1000 + bar;
            Reading a = geometryA.Evaluate(bar, Start.AddSeconds(2 * bar), close - 1, close, close - 1, close, true);
            Reading b = geometryB.Evaluate(bar, Start.AddSeconds(2 * bar), close - .25, close, close - 1, close, true);
            Near(a.Raw, b.Raw, "momentum depends on close progress, not candle-body size");
            Near(a.Fast, b.Fast, "different bodies with identical closes yield identical fast lines");
        }
        var math = new SlingshotEngine(new Settings { Lookback = 2, FastPeriod = 1 });
        Move(math, 1, 1000, 1001, true); Move(math, 2, 1001, 1002, true);
        Near(Move(math, 3, 1002, 1003, true).Raw, 50, "one configured range per bar maps to +50");
        var rapid = new SlingshotEngine(new Settings()); var slow = new SlingshotEngine(new Settings());
        for (int bar = 1; bar <= 140; bar++)
        {
            double close = 1000 + bar * .5 + Math.Sin(bar);
            Reading a = rapid.Evaluate(bar, Start, close, close + .5, close - .5, close, true);
            Reading b = slow.Evaluate(bar, Start.AddMinutes(bar), close, close + .5, close - .5, close, true);
            Near(a.Fast, b.Fast, "equal prices with same-second or slow bars have equal per-bar momentum");
            Near(a.EmaSlow, b.EmaSlow, "EMA periods count bars, not elapsed seconds");
            Check(a.Long == b.Long && a.Short == b.Short, "bar timing does not alter signals within gap allowance");
        }
        var flat = new SlingshotEngine(new Settings());
        for (int bar = 1; bar <= 120; bar++)
        {
            Reading r = Bar(flat, bar, 1000, true);
            Near(r.Fast, 0, "unchanged closes yield zero momentum");
            Check(!r.Long && !r.Short, "flat closes cannot release");
        }
        var invalid = new Settings { EmaFastPeriod = 24, EmaSlowPeriod = 8 };
        bool rejected = false;
        try { new SlingshotEngine(invalid); } catch (ArgumentException) { rejected = true; }
        Check(rejected, "reversed EMA periods rejected");
        Console.WriteLine("Passed " + checks + " raw range slingshot checks.");
    }

    private static void Replay(string input, string output)
    {
        var engine = new SlingshotEngine(new Settings());
        int bars = 0, longs = 0, shorts = 0, returns = 0, mismatches = 0;
        using (var reader = new StreamReader(input))
        using (var writer = new StreamWriter(output))
        {
            string[] header = reader.ReadLine().Split(',');
            int ti = Array.IndexOf(header, "Time"), oi = Array.IndexOf(header, "Open"), hi = Array.IndexOf(header, "High");
            int li = Array.IndexOf(header, "Low"), ci = Array.IndexOf(header, "Close");
            writer.WriteLine("Time,Open,High,Low,Close,Fast,Cycle,Ema8,Ema24,Ready,RangeMatches,LoadedLong,LoadedShort,Long,Short,ReturnLong,ReturnShort,EntryEma");
            string line;
            while ((line = reader.ReadLine()) != null)
            {
                string[] cells = line.Split(',');
                Reading r = engine.Evaluate(++bars, DateTime.Parse(cells[ti], CultureInfo.InvariantCulture),
                    Double.Parse(cells[oi], CultureInfo.InvariantCulture), Double.Parse(cells[hi], CultureInfo.InvariantCulture),
                    Double.Parse(cells[li], CultureInfo.InvariantCulture), Double.Parse(cells[ci], CultureInfo.InvariantCulture), true);
                if (r.Long) longs++; if (r.Short) shorts++; if (r.ReturnLong || r.ReturnShort) returns++;
                if (!r.RangeMatches) mismatches++;
                writer.WriteLine(String.Join(",", new[] {cells[ti], cells[oi], cells[hi], cells[li], cells[ci],
                    r.Fast.ToString("R", CultureInfo.InvariantCulture), r.Cycle.ToString("R", CultureInfo.InvariantCulture),
                    r.EmaFast.ToString("R", CultureInfo.InvariantCulture), r.EmaSlow.ToString("R", CultureInfo.InvariantCulture),
                    r.Ready.ToString(), r.RangeMatches.ToString(), r.LoadedLong.ToString(), r.LoadedShort.ToString(),
                    r.Long.ToString(), r.Short.ToString(), r.ReturnLong.ToString(), r.ReturnShort.ToString(), r.EntryEma.ToString()}));
            }
        }
        Console.WriteLine("Replay: " + bars + " bars; " + longs + " LONG, " + shorts + " SHORT releases; " + returns +
            " returns; " + mismatches + " range mismatches. EMA-filtered oscillator events, no fill/P&L test.");
    }
    static void Main(string[] args) { Tests(); if (args.Length == 2) Replay(args[0], args[1]); }
}
