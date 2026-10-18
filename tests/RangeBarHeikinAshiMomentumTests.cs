using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

class RangeBarHeikinAshiMomentumTests
{
    // PRODUCTION_ENGINE
    private static int checks;
    private static readonly DateTime Start = new DateTime(2026, 10, 17, 6, 30, 0);
    private static void Check(bool condition, string message)
    {
        checks++;
        if (!condition) throw new Exception(message);
    }
    private static void Near(double actual, double expected, string message)
    {
        Check(Math.Abs(actual - expected) < 1e-9, message);
    }
    private static Settings Simple(int direction)
    {
        return new Settings { Baseline = 2, MomentumPeriod = 1, SignalPeriod = 2,
            Direction = direction, Tick = .25, MinBodyTicks = .1 };
    }
    private static Reading Score(MomentumEngine engine, int bar, double score, bool closed)
    {
        double body = score / (100 - Math.Abs(score));
        return engine.Evaluate(bar, Start.AddSeconds(2 * bar),
            100 - body / 2, 100.5, 99.5, 100 + body / 2, closed);
    }
    private static void Tests()
    {
        foreach (int direction in new[] { 1, -1 })
        {
            var engine = new MomentumEngine(Simple(direction));
            Score(engine, 1, 0, true); Score(engine, 2, 0, true);
            Check(!Score(engine, 3, 40 * direction, true).Long, "impulse is not an entry");
            Check(!Score(engine, 4, 5 * direction, true).ArmedLong, "one pause bar cannot arm long");
            Reading armed = Score(engine, 5, 0, true);
            Check(direction == 1 ? armed.ArmedLong : armed.ArmedShort, "two shallow pause bars arm appropriate side");
            Reading preview = Score(engine, 6, 40 * direction, false);
            Check(!preview.Long && !preview.Short && !preview.ArmedLong && !preview.ArmedShort,
                "forming bar exposes no committed flags");
            Score(engine, 6, -20 * direction, false);
            Reading trigger = Score(engine, 6, 40 * direction, true);
            Check(direction == 1 ? trigger.Long && !trigger.Short : trigger.Short && !trigger.Long,
                "mirrored threshold recovery fires on completion");
            Reading duplicate = Score(engine, 6, 40 * direction, true);
            Check(!duplicate.NewClose && duplicate.Long == trigger.Long && duplicate.Short == trigger.Short,
                "duplicate close preserves marker but cannot alert twice");
            for (int bar = 7; bar < 12; bar++)
            {
                Reading surge = Score(engine, bar, 40 * direction, true);
                Check(!surge.Long && !surge.Short, "continuing surge does not repeat signal");
            }
            Score(engine, 12, 0, true); Score(engine, 13, 0, true);
            Reading second = Score(engine, 14, 40 * direction, true);
            Check(direction == 1 ? second.Long : second.Short, "fresh impulse and pause permit next cycle");
        }
        var noImpulse = new MomentumEngine(Simple(1));
        Score(noImpulse, 1, 0, true); Score(noImpulse, 2, 0, true);
        Score(noImpulse, 3, 0, true); Score(noImpulse, 4, 0, true);
        Check(!Score(noImpulse, 5, 40, true).Long, "quiet market cannot arm without a prior impulse");

        var interrupted = new MomentumEngine(Simple(1));
        Score(interrupted, 1, 0, true); Score(interrupted, 2, 0, true);
        Score(interrupted, 3, 40, true); Score(interrupted, 4, 0, true);
        Score(interrupted, 5, 18, true); Score(interrupted, 6, 0, true);
        Check(!Score(interrupted, 7, 40, true).Long, "nonconsecutive pause bars cannot arm");

        var expirySettings = Simple(1); expirySettings.Expiry = 3;
        var expired = new MomentumEngine(expirySettings);
        Score(expired, 1, 0, true); Score(expired, 2, 0, true);
        Score(expired, 3, 40, true); Score(expired, 4, 0, true); Score(expired, 5, 0, true);
        Score(expired, 6, 0, true);
        Check(!Score(expired, 7, 40, true).Long, "stale impulse expires before a later recovery");

        var adverse = new MomentumEngine(Simple(1));
        Score(adverse, 1, 0, true); Score(adverse, 2, 0, true);
        Score(adverse, 3, 40, true); Score(adverse, 4, 0, true); Score(adverse, 5, 0, true);
        Score(adverse, 6, -40, true);
        Check(!Score(adverse, 7, 40, true).Long, "strong opposite momentum invalidates armed long");

        var floorSettings = Simple(1); floorSettings.MinBodyTicks = 4;
        var floor = new MomentumEngine(floorSettings);
        Score(floor, 1, 0, true); Score(floor, 2, 0, true);
        Score(floor, 3, 40, true); Score(floor, 4, 0, true); Score(floor, 5, 0, true);
        Check(!Score(floor, 6, 40, true).Long, "tiny absolute move cannot pass body floor");

        var slowSignalSettings = Simple(1); slowSignalSettings.SignalPeriod = 20;
        var slowSignal = new MomentumEngine(slowSignalSettings);
        Score(slowSignal, 1, 40, true); Score(slowSignal, 2, 40, true);
        Score(slowSignal, 3, 40, true); Score(slowSignal, 4, 0, true);
        Score(slowSignal, 5, 0, true);
        Check(!Score(slowSignal, 6, 25, true).Long, "cross below signal line cannot trigger");
        Check(!Score(slowSignal, 7, 30, true).Long, "staying above threshold cannot grant a delayed signal");

        var exact = new MomentumEngine(Simple(1));
        Score(exact, 1, 0, true); Score(exact, 2, 0, true); Score(exact, 3, 40, true);
        Score(exact, 4, 0, true); Score(exact, 5, 0, true);
        Check(!Score(exact, 6, 20, true).Long, "touching threshold without clearing it cannot trigger");
        Check(Score(exact, 7, 30, true).Long, "clearing threshold from equality is a valid crossing");

        var clean = new MomentumEngine(new Settings());
        var ticked = new MomentumEngine(new Settings());
        for (int bar = 1; bar <= 120; bar++)
        {
            double score = bar % 12 < 6 ? 40 : bar % 12 < 10 ? 0 : 30;
            for (int tick = 0; tick < 8; tick++) Score(ticked, bar, -40 + tick * 10, false);
            Reading a = Score(clean, bar, score, true), b = Score(ticked, bar, score, true);
            Near(a.Momentum, b.Momentum, "tick previews cannot change completed EMA");
            Near(a.Signal, b.Signal, "tick previews cannot change signal line");
            Near(a.Scale, b.Scale, "tick previews cannot change baseline");
            Check(a.Long == b.Long && a.Short == b.Short && a.ArmedLong == b.ArmedLong,
                "close-only replay agrees with many intrabar previews");
        }
        var flat = new MomentumEngine(new Settings());
        for (int bar = 1; bar < 60; bar++)
        {
            Reading r = flat.Evaluate(bar, Start.AddSeconds(2 * bar), 100, 100, 100, 100, true);
            Near(r.Momentum, 0, "flat data remains zero without division by zero");
            Check(!r.Long && !r.Short, "flat data never signals");
        }
        var normalized = new MomentumEngine(Simple(1));
        Score(normalized, 1, 0, true); Score(normalized, 2, 0, true);
        Reading spike = normalized.Evaluate(3, Start.AddSeconds(6), 100, 120, 100, 120, true);
        Near(spike.Scale, 1, "current expansion excluded from its own baseline");
        Check(spike.Raw > 95 && spike.Raw < 100, "extreme expansion remains bounded");

        var gap = new MomentumEngine(Simple(1));
        Score(gap, 1, 0, true); Score(gap, 2, 0, true); Score(gap, 3, 40, true);
        Score(gap, 4, 0, true); Score(gap, 5, 0, true);
        Reading afterGap = gap.Evaluate(6, Start.AddMinutes(3), 100, 100.5, 99.5, 100.4, true);
        Check(!afterGap.Ready && !afterGap.Long && !afterGap.ArmedLong, "time gap resets setup and requires fresh baseline");

        var rawSettings = Simple(0); rawSettings.NativeHA = false;
        var rawEngine = new MomentumEngine(rawSettings);
        var haEngine = new MomentumEngine(Simple(0));
        double lastO = 0, lastC = 0;
        for (int bar = 1; bar < 80; bar++)
        {
            double open = 100 + Math.Sin(bar * .5), close = open + Math.Cos(bar * .3) * .4;
            double high = Math.Max(open, close) + .3, low = Math.Min(open, close) - .3;
            double hc = (open + high + low + close) / 4, ho = bar == 1 ? open : (lastO + lastC) / 2;
            Reading raw = rawEngine.Evaluate(bar, Start.AddSeconds(2 * bar), open, high, low, close, true);
            Reading ha = haEngine.Evaluate(bar, Start.AddSeconds(2 * bar), ho,
                Math.Max(high, Math.Max(ho, hc)), Math.Min(low, Math.Min(ho, hc)), hc, true);
            Near(raw.Momentum, ha.Momentum, "raw chart HA calculation agrees with supplied native HA");
            Check(raw.Long == ha.Long && raw.Short == ha.Short, "both source modes produce same flags");
            lastO = ho; lastC = hc;
        }
        var invalid = Simple(1); invalid.Recovery = invalid.Pause;
        bool rejected = false;
        try { new MomentumEngine(invalid); } catch (ArgumentException) { rejected = true; }
        Check(rejected, "contradictory thresholds rejected");
        Console.WriteLine("Passed " + checks + " momentum checks.");
    }

    // Optional real-data replay exercises the production engine without placing
    // orders. CSV contains all bars; these are timing candidates, not trade P&L.
    private static void Replay(string input, string output)
    {
        var engine = new MomentumEngine(new Settings());
        int longs = 0, bars = 0;
        using (var reader = new StreamReader(input))
        using (var writer = new StreamWriter(output))
        {
            string[] header = reader.ReadLine().Split(',');
            int timeIndex = Array.IndexOf(header, "Time");
            int oi = Array.IndexOf(header, "HAOpen"), hi = Array.IndexOf(header, "HAHigh");
            int li = Array.IndexOf(header, "HALow"), ci = Array.IndexOf(header, "HAClose");
            writer.WriteLine("Time,Open,High,Low,Close,Momentum,Signal,Ready,ArmedLong,Long");
            string line;
            while ((line = reader.ReadLine()) != null)
            {
                string[] cells = line.Split(',');
                double open = Double.Parse(cells[oi], CultureInfo.InvariantCulture);
                double high = Double.Parse(cells[hi], CultureInfo.InvariantCulture);
                double low = Double.Parse(cells[li], CultureInfo.InvariantCulture);
                double close = Double.Parse(cells[ci], CultureInfo.InvariantCulture);
                Reading r = engine.Evaluate(++bars, DateTime.Parse(cells[timeIndex], CultureInfo.InvariantCulture),
                    open, high, low, close, true);
                if (r.Long) longs++;
                writer.WriteLine(String.Join(",", new[] {cells[timeIndex], cells[oi], cells[hi], cells[li], cells[ci],
                    r.Momentum.ToString("R", CultureInfo.InvariantCulture), r.Signal.ToString("R", CultureInfo.InvariantCulture),
                    r.Ready.ToString(), r.ArmedLong.ToString(), r.Long.ToString()}));
            }
        }
        Console.WriteLine("Replay: " + bars + " HA bars, " + longs + " long timing candidates (no EMA filter or outcome test).");
    }
    static void Main(string[] args)
    {
        Tests();
        if (args.Length == 2) Replay(args[0], args[1]);
    }
}
