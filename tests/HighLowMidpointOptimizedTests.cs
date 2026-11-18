using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

class HighLowMidpointOptimizedTests
{
    // PRODUCTION_ENGINE
    private static int checks;
    private static readonly DateTime Start = new DateTime(2026, 10, 31, 6, 30, 0);
    private static void Check(bool condition, string message)
    {
        checks++; if (!condition) throw new Exception(message);
    }
    private static void Near(double a, double b, string message)
    {
        Check(Math.Abs(a - b) < 1e-8, message + ": " + a + " / " + b);
    }
    private static void Equal(Reading a, Reading b, string message)
    {
        Near(a.Upper, b.Upper, message + " upper"); Near(a.Lower, b.Lower, message + " lower");
        Near(a.Midpoint, b.Midpoint, message + " midpoint"); Near(a.Factor, b.Factor, message + " speed");
        Near(a.NextTargetFactor, b.NextTargetFactor, message + " next choice");
        Near(a.Slope, b.Slope, message + " slope"); Near(a.Efficiency, b.Efficiency, message + " efficiency");
        Check(a.LongTouch == b.LongTouch && a.ShortTouch == b.ShortTouch && a.DeepTouch == b.DeepTouch &&
            a.Direction == b.Direction && a.Ready == b.Ready && a.MaturedOutcomes == b.MaturedOutcomes,
            message + " observations");
    }
    private static Reading Bar(ChannelEngine engine, int index, double open, double close, bool completed)
    {
        return engine.Evaluate(index, Start.AddSeconds(index), open,
            Math.Max(open, close) + .15, Math.Min(open, close) - .15, close, completed);
    }
    private static void Throws(Settings p)
    {
        bool threw = false;
        try { new ChannelEngine(p); } catch (ArgumentException) { threw = true; }
        Check(threw, "invalid inputs rejected");
    }
    private static void Tests()
    {
        Throws(new Settings { HighLength = 0 }); Throws(new Settings { MidLength = -1 });
        Throws(new Settings { MinFactor = 1.5 }); Throws(new Settings { MaxFactor = .5 });
        Throws(new Settings { Margin = Double.NaN }); Throws(new Settings { MinEfficiency = 2 });
        Throws(new Settings { Horizon = 400 }); Throws(new Settings { RewardRanges = Double.PositiveInfinity });

        // Fixed mode matches a straightforward EMA of H, L and (H+L)/2.
        var p = new Settings { Adaptive = false, HighLength = 8, LowLength = 5, MidLength = 24 };
        var fixedEngine = new ChannelEngine(p);
        double eh = 0, el = 0, em = 0;
        for (int i = 1; i <= 160; i++)
        {
            double open = 100 + i * .2, close = open + Math.Sin(i) * .3;
            double high = Math.Max(open, close) + .15, low = Math.Min(open, close) - .15;
            eh = i == 1 ? high : eh + 2.0 / 9 * (high - eh);
            el = i == 1 ? low : el + 2.0 / 6 * (low - el);
            em = i == 1 ? (high + low) / 2 : em + 2.0 / 25 * ((high + low) / 2 - em);
            Reading r = Bar(fixedEngine, i, open, close, true);
            Near(r.Upper, Math.Max(eh, el), "fixed high EMA"); Near(r.Lower, Math.Min(eh, el), "fixed low EMA");
            Near(r.Midpoint, em, "midpoint uses HL/2, not close"); Near(r.Factor, 1, "adaptation disabled");
        }

        Check(Contact(1, 101, 100, 102, 101, 102.5, 100.5, 102) == 1, "bullish low inside prior channel");
        Check(Contact(1, 101, 100, 102, 101, 102.5, 99.5, 102) == -2, "deep slice not a good contact");
        Check(Contact(1, 101, 100, 100.5, 101, 102.5, 100.5, 102) == 0, "approach must be from above");
        Check(Contact(1, 101, 100, 102, 102, 102.5, 100.5, 101.5) == 0, "bullish rejection required");
        Check(Contact(-1, -100, -101, -102, -101, -100.5, -102.5, -102) == 1, "shorts mirror longs");
        var episode = new Episode { Entry = 100, Range = 1, Side = 1 };
        UpdateOutcome(episode, 101.5, 98.5, 1, 1);
        Check(episode.Result == -1, "double-hit OHLC scored adverse");
        UpdateOutcome(episode, 105, 100, 1, 1);
        Check(episode.Result == -1, "later recovery cannot rewrite first outcome");
        Check(ChooseCandidate(new[] { .02, .08, .06 }, new[] { true, true, true }, 0, 1, .01) == 1,
            "can return from an eligible adaptive speed to a better fixed anchor");
        Check(ChooseCandidate(new[] { .02, .08, .12 }, new[] { true, true, true }, 0, 1, .01) == 2,
            "new adaptive speed must beat both incumbent and anchor");
        Check(ChooseCandidate(new[] { .075, .08, .06 }, new[] { true, true, true }, 0, 1, .01) == 0,
            "small differences cannot churn selection");
        Check(ChooseCandidate(new[] { .2, .08, .06 }, new[] { false, true, true }, 0, 1, .01) == 1,
            "insufficient or low-quality evidence falls back to anchor");

        var closedOnly = new ChannelEngine(new Settings());
        var intrabar = new ChannelEngine(new Settings());
        var mirrored = new ChannelEngine(new Settings());
        var prefix = new List<Reading>();
        var random = new Random(26031);
        double previous = 1000;
        int changes = 0, matured = 0, lastSwitchBar = -1000000;
        double previousFactor = 1, previousTarget = 1;
        // Alternating directional impulses and noisy phases; deterministic, no future inputs.
        for (int i = 1; i <= 6000; i++)
        {
            int regime = (i / 180) % 4;
            double change = regime == 0 ? .6 : regime == 1 ? -.6 : (random.NextDouble() - .5) * 1.5;
            if (i % 7 == 0) change *= -1;
            double close = previous + change;
            double high = Math.Max(previous, close) + .15, low = Math.Min(previous, close) - .15;
            Reading a = Bar(closedOnly, i, previous, close, true);
            double committedUpper = i > 1 ? prefix[prefix.Count - 1].Upper : 0;
            double committedFactor = i > 1 ? prefix[prefix.Count - 1].Factor : 1;
            Reading preview = intrabar.Evaluate(i, Start.AddSeconds(i), previous, previous + .01, previous - .01, previous, false);
            Check(!preview.LongTouch && !preview.ShortTouch && preview.MaturedOutcomes == 0, "preview cannot commit contacts or outcomes");
            for (int repeat = 0; repeat < 3; repeat++) Bar(intrabar, i, previous, close, false);
            Reading b = Bar(intrabar, i, previous, close, true);
            Equal(a, b, "tick previews cannot change close-only replay");
            Reading duplicate = Bar(intrabar, i, previous, close, true);
            Check(!duplicate.NewClose && !duplicate.SelectionChanged, "duplicate close is idempotent");
            Equal(b, duplicate, "duplicate close preserves values");
            Reading mirror = mirrored.Evaluate(i, Start.AddSeconds(i), -previous, -low, -high, -close, true);
            Near(a.Upper, -mirror.Lower, "mirror upper/lower"); Near(a.Midpoint, -mirror.Midpoint, "mirror midpoint");
            Near(a.Factor, mirror.Factor, "symmetric adaptation");
            Check(a.LongTouch == mirror.ShortTouch && a.ShortTouch == mirror.LongTouch, "symmetric contacts");
            Check(a.Factor >= .5 && a.Factor <= 2, "periods bounded");
            Near(a.HighPeriod, 8 * a.Factor, "effective high period");
            Check(a.Upper >= a.Lower, "channel always ordered");
            if (i > 1)
            {
                Near(a.Factor, previousFactor + 2.0 / 9 * (previousTarget - previousFactor), "learning starts on following bar");
                Near(prefix[prefix.Count - 1].Upper, committedUpper, "old reading remains unchanged");
                Near(prefix[prefix.Count - 1].Factor, committedFactor, "old speed remains unchanged");
            }
            if (a.SelectionChanged)
            {
                Check(i - lastSwitchBar >= 12, "selection hold prevents rapid switching");
                changes++; lastSwitchBar = i;
            }
            matured += a.MaturedOutcomes;
            prefix.Add(a); previous = close; previousFactor = a.Factor; previousTarget = a.NextTargetFactor;
        }
        Check(matured > 100, "synthetic replay actually exercises outcome learning");
        Check(changes > 0, "synthetic replay actually changes selection");

        // Replaying a prefix alone gives exactly the prefix of a longer replay.
        var truncated = new ChannelEngine(new Settings());
        random = new Random(26031); previous = 1000;
        for (int i = 1; i <= 2700; i++)
        {
            int regime = (i / 180) % 4;
            double change = regime == 0 ? .6 : regime == 1 ? -.6 : (random.NextDouble() - .5) * 1.5;
            if (i % 7 == 0) change *= -1;
            double close = previous + change;
            Equal(prefix[i - 1], Bar(truncated, i, previous, close, true), "future suffix cannot alter prefix");
            previous = close;
        }

        // A pending touch cannot contribute before Horizon future closes.
        var delayed = new ChannelEngine(new Settings { Horizon = 7, MinSlope = 0, MinEfficiency = 0, MinFactor = 1, MaxFactor = 1 });
        int firstContact = -1, firstMaturity = -1;
        for (int i = 1; i <= 200; i++)
        {
            double close = 100 + i * .2;
            Reading r = delayed.Evaluate(i, Start.AddSeconds(i), close - .1, close + .1, close - 1, close, true);
            if ((r.LongTouch || r.DeepTouch) && firstContact < 0) firstContact = i;
            if (r.MaturedOutcomes > 0 && firstMaturity < 0) firstMaturity = i;
        }
        Check(firstContact > 0 && firstMaturity == firstContact + 7, "full outcome window required exactly");

        var untouched = new ChannelEngine(new Settings());
        var gapPreview = new ChannelEngine(new Settings());
        for (int i = 1; i <= 100; i++)
        {
            Bar(untouched, i, 100 + i, 100.5 + i, true);
            Bar(gapPreview, i, 100 + i, 100.5 + i, true);
        }
        gapPreview.Evaluate(200, Start.AddDays(1), 400, 402, 399, 401, false);
        Equal(Bar(untouched, 101, 201, 201.5, true), Bar(gapPreview, 101, 201, 201.5, true),
            "even a gap preview leaves all committed state untouched");

        // Gap previews are pure; a completed gap restarts at the fixed anchor.
        var gapEngine = new ChannelEngine(new Settings());
        for (int i = 1; i <= 150; i++) Bar(gapEngine, i, 100 + i, 100.5 + i, true);
        DateTime gapTime = Start.AddDays(1);
        gapEngine.Evaluate(151, gapTime, 400, 402, 399, 401, false);
        Reading gap = gapEngine.Evaluate(151, gapTime, 400, 402, 399, 401, true);
        Check(!gap.Ready && gap.MaturedOutcomes == 0, "gap clears pending observations and warmup");
        Near(gap.Upper, 402, "gap seeds high"); Near(gap.Lower, 399, "gap seeds low");
        Near(gap.Midpoint, 400.5, "gap seeds midpoint"); Near(gap.Factor, 1, "gap seeds anchor speed");
        var sameTime = new ChannelEngine(new Settings());
        sameTime.Evaluate(1, Start, 100, 101, 99, 100, true);
        Reading same = sameTime.Evaluate(2, Start, 101, 102, 100, 101, true);
        Near(same.Upper, 101 + 2.0 / 9, "same-timestamp range bars stay separate");
        bool rejected = false;
        try { sameTime.Evaluate(1, Start, 100, 101, 99, 100, true); } catch (ArgumentException) { rejected = true; }
        Check(rejected, "out-of-order history rejected");
        Console.WriteLine("Passed {0} checks; synthetic selections changed {1} times; matured observations {2}.", checks, changes, matured);
    }

    private static double Num(string value) { return Double.Parse(value, CultureInfo.InvariantCulture); }
    private static string F(double value) { return value.ToString("R", CultureInfo.InvariantCulture); }
    private static void Replay(string input, string output)
    {
        var adaptive = new ChannelEngine(new Settings());
        var fixed8 = new ChannelEngine(new Settings { Adaptive = false, MinFactor = 1, MaxFactor = 1 });
        var fixed4 = new ChannelEngine(new Settings { Adaptive = false, HighLength = 4, LowLength = 4, MinFactor = 1, MaxFactor = 1 });
        var fixed16 = new ChannelEngine(new Settings { Adaptive = false, HighLength = 16, LowLength = 16, MinFactor = 1, MaxFactor = 1 });
        using (var source = new StreamReader(input))
        using (var target = new StreamWriter(output))
        {
            string[] names = source.ReadLine().TrimStart('\uFEFF').Split(',');
            var columns = new Dictionary<string, int>();
            for (int n = 0; n < names.Length; n++) columns[names[n]] = n;
            target.WriteLine("Bar,Time,Open,High,Low,Close,Ready,Direction,Slope,Efficiency,Range,Upper,Lower,Midpoint,Factor,NextTargetFactor,HighPeriod,LongTouch,ShortTouch,DeepTouch,SelectionChanged,Fixed8Upper,Fixed8Lower,Fixed8LongTouch,Fixed8ShortTouch,Fixed8DeepTouch,Fixed4Upper,Fixed4Lower,Fixed4LongTouch,Fixed4ShortTouch,Fixed4DeepTouch,Fixed16Upper,Fixed16Lower,Fixed16LongTouch,Fixed16ShortTouch,Fixed16DeepTouch");
            string line; int rows = 0;
            while ((line = source.ReadLine()) != null)
            {
                string[] values = line.Split(',');
                int bar = Int32.Parse(values[columns["BarNumber"]], CultureInfo.InvariantCulture);
                DateTime time = DateTime.Parse(values[columns["Time"]], CultureInfo.InvariantCulture);
                double open = Num(values[columns["Open"]]), high = Num(values[columns["High"]]);
                double low = Num(values[columns["Low"]]), close = Num(values[columns["Close"]]);
                Reading r = adaptive.Evaluate(bar, time, open, high, low, close, true);
                Reading b = fixed8.Evaluate(bar, time, open, high, low, close, true);
                Reading fast = fixed4.Evaluate(bar, time, open, high, low, close, true);
                Reading slow = fixed16.Evaluate(bar, time, open, high, low, close, true);
                target.WriteLine(String.Join(",", new[] { bar.ToString(), time.ToString("yyyy-MM-dd HH:mm:ss.fff"),
                    F(open), F(high), F(low), F(close), r.Ready.ToString(), r.Direction.ToString(), F(r.Slope), F(r.Efficiency), F(r.Range),
                    F(r.Upper), F(r.Lower), F(r.Midpoint), F(r.Factor), F(r.NextTargetFactor), F(r.HighPeriod),
                    r.LongTouch.ToString(), r.ShortTouch.ToString(), r.DeepTouch.ToString(), r.SelectionChanged.ToString(),
                    F(b.Upper), F(b.Lower), b.LongTouch.ToString(), b.ShortTouch.ToString(), b.DeepTouch.ToString(),
                    F(fast.Upper), F(fast.Lower), fast.LongTouch.ToString(), fast.ShortTouch.ToString(), fast.DeepTouch.ToString(),
                    F(slow.Upper), F(slow.Lower), slow.LongTouch.ToString(), slow.ShortTouch.ToString(), slow.DeepTouch.ToString() }));
                rows++;
            }
            Console.WriteLine("Replayed {0} raw OHLC bars; ignored all source EMA, signal and forward-outcome columns.", rows);
        }
    }
    public static void Main(string[] args)
    {
        Tests();
        if (args.Length == 2) Replay(args[0], args[1]);
    }
}
