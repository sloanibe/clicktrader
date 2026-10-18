using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

class RangeBarHASlingshotTests
{
    // PRODUCTION_ENGINE
    private static readonly DateTime Start = new DateTime(2026, 10, 17, 6, 30, 0);
    private static int checks;
    private static void Check(bool value, string message)
    {
        checks++; if (!value) throw new Exception(message);
    }
    private static void Near(double actual, double expected, string message)
    {
        Check(Math.Abs(actual - expected) < 1e-9, message);
    }
    private static Settings Simple()
    {
        return new Settings { Baseline = 3, FastPeriod = 1, CyclePeriod = 9,
            SlopeBars = 2, MinSlope = .05, MinBodyTicks = .1 };
    }
    private static Reading Score(SlingshotEngine engine, int bar, double score, bool closed)
    {
        double body = score / (100 - Math.Abs(score));
        return engine.Evaluate(bar, Start.AddSeconds(2 * bar),
            100 - body / 2, 100.5, 99.5, 100 + body / 2, closed);
    }
    private static void Seed(SlingshotEngine engine, int direction)
    {
        for (int bar = 1; bar <= 15; bar++) Score(engine, bar, bar < 5 ? 0 : 40 * direction, true);
    }
    private static void Tests()
    {
        foreach (int direction in new[] { 1, -1 })
        {
            var engine = new SlingshotEngine(Simple()); Seed(engine, direction);
            Reading load = Score(engine, 16, -40 * direction, true);
            Check(direction > 0 ? load.LoadedLong : load.LoadedShort, "countertrend separation arms mirrored spring");
            Check(!load.Long && !load.Short, "loading is not entry");
            Reading preview = Score(engine, 17, -10 * direction, false);
            Check(!preview.Long && !preview.Short && !preview.LoadedLong && !preview.LoadedShort,
                "preview never prints committed stage markers");
            Score(engine, 17, -40 * direction, false);
            Reading release = Score(engine, 17, -10 * direction, true);
            Check(direction > 0 ? release.Long && !release.Short : release.Short && !release.Long,
                "return through countertrend threshold releases in trend direction");
            Check(direction * release.Fast < 0, "early release occurs before zero crossing");
            Check(direction * release.Body < 0, "release can occur with HA body still countertrend");
            Check(direction * (release.Cycle - release.Fast) > 3, "release occurs before full reunion");
            Reading duplicate = Score(engine, 17, -10 * direction, true);
            Check(!duplicate.NewClose && duplicate.Long == release.Long && duplicate.Short == release.Short,
                "duplicate close retains marker without duplicate event");
            Reading reunion = Score(engine, 18, 40 * direction, true);
            Check(direction > 0 ? reunion.ReturnLong : reunion.ReturnShort, "later convergence prints return-to-cycle event");
            Check(!reunion.Long && !reunion.Short, "convergence is distinct from entry");
            for (int bar = 19; bar <= 24; bar++)
            {
                Reading continued = Score(engine, bar, 40 * direction, true);
                Check(!continued.Long && !continued.Short && !continued.ReturnLong && !continued.ReturnShort,
                    "continuing impulse cannot repeat release or reunion");
            }
            Score(engine, 25, -40 * direction, true);
            Reading second = Score(engine, 26, -10 * direction, true);
            Check(direction > 0 ? second.Long : second.Short, "new impulse and load can release another spring");
        }

        var crossedCycle = new SlingshotEngine(Simple()); Seed(crossedCycle, 1);
        Score(crossedCycle, 16, -40, true);
        Reading late = Score(crossedCycle, 17, 40, true);
        Check(!late.Long && !late.ReturnLong && !late.LoadedLong, "jump straight into cycle cannot become a late entry");

        var recross = new SlingshotEngine(Simple()); Seed(recross, 1);
        Score(recross, 16, -40, true); Score(recross, 17, -10, true);
        Score(recross, 18, -40, true);
        Reading repeat = Score(recross, 19, -10, true);
        Check(!repeat.Long && !repeat.ReturnLong, "second threshold return cannot duplicate a released spring");
        Check(Score(recross, 20, 40, true).ReturnLong, "original released spring can still complete once");

        var flipped = new SlingshotEngine(Simple()); Seed(flipped, 1);
        Score(flipped, 16, -40, true); Score(flipped, 17, -40, true);
        Reading flip = Score(flipped, 18, -40, true);
        Check(flip.CanceledLong && !flip.LoadedLong, "cycle sign reversal invalidates load");
        Check(!Score(flipped, 19, -10, true).Long, "return after cycle failure cannot release old load");

        var reversalAfterRelease = new SlingshotEngine(Simple()); Seed(reversalAfterRelease, 1);
        Score(reversalAfterRelease, 16, -40, true); Score(reversalAfterRelease, 17, -10, true);
        bool canceled = false;
        for (int bar = 18; bar <= 23; bar++)
        {
            Reading r = Score(reversalAfterRelease, bar, -40, true);
            canceled |= r.CanceledLong;
            Check(!r.ReturnLong, "adverse move is not mislabeled as completed slingshot");
        }
        Check(canceled, "released cycle can fail before reunion");

        var quiet = new SlingshotEngine(Simple());
        for (int bar = 1; bar <= 40; bar++)
        {
            Reading r = Score(quiet, bar, bar % 2 == 0 ? 5 : -5, true);
            Check(!r.Long && !r.Short && !r.LoadedLong && !r.LoadedShort,
                "weak alternating market cannot qualify impulse");
        }

        var gateSettings = Simple(); gateSettings.Direction = 1;
        var gate = new SlingshotEngine(gateSettings); Seed(gate, -1);
        Check(!Score(gate, 16, 40, true).LoadedShort, "long-only mode cannot arm short");
        Check(!Score(gate, 17, 10, true).Short, "long-only mode cannot emit short");

        var slopeSettings = Simple(); slopeSettings.MinSlope = 99;
        var slope = new SlingshotEngine(slopeSettings); Seed(slope, 1);
        Check(!Score(slope, 16, -40, true).LoadedLong, "prior slope filter prevents unqualified impulse");
        var separationSettings = Simple(); separationSettings.Separation = 100;
        var separated = new SlingshotEngine(separationSettings); Seed(separated, 1);
        Check(!Score(separated, 16, -40, true).LoadedLong, "insufficient separation cannot load");
        var bodySettings = Simple(); bodySettings.MinBodyTicks = 4;
        var body = new SlingshotEngine(bodySettings); Seed(body, 1);
        Check(!Score(body, 16, -40, true).LoadedLong, "absolute load-body floor prevents tiny excitation");

        var countSettings = Simple(); countSettings.LoadBars = 2;
        var count = new SlingshotEngine(countSettings); Seed(count, 1);
        Check(!Score(count, 16, -40, true).LoadedLong, "one bar insufficient when two are required");
        Score(count, 17, 0, true);
        Check(!Score(count, 18, -40, true).LoadedLong, "interrupted loads cannot accumulate");
        var countValid = new SlingshotEngine(countSettings); Seed(countValid, 1);
        Score(countValid, 16, -40, true);
        Check(Score(countValid, 17, -40, true).LoadedLong, "consecutive qualifying load bars arm");
        Check(Score(countValid, 18, -10, true).Long, "multi-bar load can release");

        var expirySettings = Simple(); expirySettings.Expiry = 2;
        var expiry = new SlingshotEngine(expirySettings); Seed(expiry, 1);
        Score(expiry, 16, -40, true); Score(expiry, 17, -21, true); Score(expiry, 18, -21, true);
        Reading stale = Score(expiry, 19, -10, true);
        Check(!stale.Long && stale.CanceledLong, "loaded spring expires before a late return");
        var oldImpulse = new SlingshotEngine(expirySettings); Seed(oldImpulse, 1);
        Score(oldImpulse, 16, 0, true); Score(oldImpulse, 17, 0, true); Score(oldImpulse, 18, 0, true);
        Check(!Score(oldImpulse, 19, -40, true).LoadedLong, "expired prior impulse cannot start a new load");

        var exact = new SlingshotEngine(Simple()); Seed(exact, 1);
        Score(exact, 16, -40, true);
        Check(!Score(exact, 17, -20, true).Long, "touch of return threshold does not trigger");
        Check(Score(exact, 18, -10, true).Long, "cross from exact threshold can release");

        var gap = new SlingshotEngine(Simple()); Seed(gap, -1);
        Score(gap, 16, 40, true);
        Reading gapResult = gap.Evaluate(17, Start.AddMinutes(5), 100, 100.5, 99.5, 100, true);
        Check(!gapResult.Ready && !gapResult.Short && !gapResult.LoadedShort, "gap clears stale spring and reheats baseline");
        var skip = new SlingshotEngine(Simple()); Seed(skip, -1);
        Score(skip, 16, 40, true);
        Check(!Score(skip, 18, 10, true).Ready, "missing bar number resets context");

        var clean = new SlingshotEngine(new Settings());
        var ticked = new SlingshotEngine(new Settings());
        for (int bar = 1; bar <= 220; bar++)
        {
            double score = bar % 40 < 27 ? 40 : bar % 40 < 32 ? -40 : bar % 40 < 35 ? -10 : 40;
            for (int tick = 0; tick < 6; tick++) Score(ticked, bar, -40 + tick * 15, false);
            Reading a = Score(clean, bar, score, true), b = Score(ticked, bar, score, true);
            Near(a.Fast, b.Fast, "tick count cannot change fast line");
            Near(a.Cycle, b.Cycle, "tick count cannot compound slow cycle");
            Near(a.Slope, b.Slope, "preview cannot change stored slope");
            Near(a.Scale, b.Scale, "current ticks excluded from baseline");
            Check(a.Long == b.Long && a.Short == b.Short && a.LoadedLong == b.LoadedLong &&
                a.LoadedShort == b.LoadedShort && a.ReturnLong == b.ReturnLong && a.ReturnShort == b.ReturnShort,
                "intrabar and close-only event histories agree");
        }
        var flat = new SlingshotEngine(new Settings());
        for (int bar = 1; bar <= 80; bar++)
        {
            Reading r = flat.Evaluate(bar, Start.AddSeconds(2 * bar), 100, 100, 100, 100, true);
            Near(r.Fast, 0, "flat data does not divide by zero");
            Near(r.Cycle, 0, "flat data produces neutral cycle");
            Check(!r.Long && !r.Short, "flat data never releases");
        }
        var scaleEngine = new SlingshotEngine(Simple());
        for (int bar = 1; bar <= 4; bar++) Score(scaleEngine, bar, 0, true);
        Reading spike = scaleEngine.Evaluate(5, Start.AddSeconds(10), 100, 120, 100, 120, true);
        Near(spike.Scale, 1, "current expansion cannot inflate its own denominator");
        Check(spike.Raw < 100 && spike.Raw > 95, "raw value remains bounded");

        var rawSettings = Simple(); rawSettings.NativeHA = false;
        var rawEngine = new SlingshotEngine(rawSettings); var nativeEngine = new SlingshotEngine(Simple());
        double lastOpen = 0, lastClose = 0;
        for (int bar = 1; bar <= 120; bar++)
        {
            double open = 100 + Math.Sin(bar * .2), close = open + Math.Cos(bar * .3) * .4;
            double high = Math.Max(open, close) + .3, low = Math.Min(open, close) - .3;
            double ho = bar == 1 ? open : (lastOpen + lastClose) / 2, hc = (open + high + low + close) / 4;
            Reading a = rawEngine.Evaluate(bar, Start.AddSeconds(2 * bar), open, high, low, close, true);
            Reading b = nativeEngine.Evaluate(bar, Start.AddSeconds(2 * bar), ho,
                Math.Max(high, Math.Max(ho, hc)), Math.Min(low, Math.Min(ho, hc)), hc, true);
            Near(a.Fast, b.Fast, "ordinary chart mode computes same HA fast line");
            Near(a.Cycle, b.Cycle, "ordinary chart mode computes same cycle");
            Check(a.Long == b.Long && a.Short == b.Short && a.ReturnLong == b.ReturnLong && a.ReturnShort == b.ReturnShort,
                "source modes agree on events");
            lastOpen = ho; lastClose = hc;
        }
        var invalid = Simple(); invalid.CyclePeriod = invalid.FastPeriod;
        bool rejected = false;
        try { new SlingshotEngine(invalid); } catch (ArgumentException) { rejected = true; }
        Check(rejected, "cycle must be slower than fast line");
        Console.WriteLine("Passed " + checks + " slingshot checks.");
    }

    private static void Replay(string input, string output)
    {
        var engine = new SlingshotEngine(new Settings());
        int bars = 0, longs = 0, shorts = 0, returns = 0;
        using (var reader = new StreamReader(input))
        using (var writer = new StreamWriter(output))
        {
            string[] header = reader.ReadLine().Split(',');
            int ti = Array.IndexOf(header, "Time"), oi = Array.IndexOf(header, "HAOpen");
            int hi = Array.IndexOf(header, "HAHigh"), li = Array.IndexOf(header, "HALow"), ci = Array.IndexOf(header, "HAClose");
            writer.WriteLine("Time,Open,High,Low,Close,Fast,Cycle,Ready,LoadedLong,LoadedShort,Long,Short,ReturnLong,ReturnShort");
            string line;
            while ((line = reader.ReadLine()) != null)
            {
                string[] cells = line.Split(',');
                Reading r = engine.Evaluate(++bars, DateTime.Parse(cells[ti], CultureInfo.InvariantCulture),
                    Double.Parse(cells[oi], CultureInfo.InvariantCulture), Double.Parse(cells[hi], CultureInfo.InvariantCulture),
                    Double.Parse(cells[li], CultureInfo.InvariantCulture), Double.Parse(cells[ci], CultureInfo.InvariantCulture), true);
                if (r.Long) longs++; if (r.Short) shorts++; if (r.ReturnLong || r.ReturnShort) returns++;
                writer.WriteLine(String.Join(",", new[] {cells[ti], cells[oi], cells[hi], cells[li], cells[ci],
                    r.Fast.ToString("R", CultureInfo.InvariantCulture), r.Cycle.ToString("R", CultureInfo.InvariantCulture),
                    r.Ready.ToString(), r.LoadedLong.ToString(), r.LoadedShort.ToString(), r.Long.ToString(), r.Short.ToString(),
                    r.ReturnLong.ToString(), r.ReturnShort.ToString()}));
            }
        }
        Console.WriteLine("Replay: " + bars + " HA bars; " + longs + " LONG, " + shorts + " SHORT releases; " + returns + " returns to cycle. No range EMA filter or P&L test.");
    }
    static void Main(string[] args)
    {
        Tests(); if (args.Length == 2) Replay(args[0], args[1]);
    }
}
