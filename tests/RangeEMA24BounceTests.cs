using System;
using System.Collections.Generic;

class RangeEMA24BounceTests
{
    // PRODUCTION_ENGINE

    static int checks;
    static void Expect(string name, int expected, double[] fast, double[] slow,
                       double low, double high, double close,
                       double? open = null)
    {
        int actual = Range24BounceRules.Evaluate(fast, slow, .25,
            open ?? (low + high) / 2, low, high, close);
        if (actual != expected)
            throw new Exception(name + ": expected " + expected + ", got " + actual);
        checks++;
    }

    static double[] Ema(double step, double offset)
    {
        double[] values = new double[10];
        for (int back = 0; back < values.Length; back++)
            values[back] = 100 + offset - back * step;
        return values;
    }

    static double[] Mirror(double[] values)
    {
        double[] result = new double[values.Length];
        for (int i = 0; i < values.Length; i++) result[i] = 200 - values[i];
        return result;
    }

    static void Main()
    {
        double[] slow = Ema(.25, 0), fast = Ema(.25, .75);
        Expect("bullish, exactly three ticks average gap", 1, fast, slow, 99.75, 101, 100.75);
        Expect("bearish mirror", -1, Ema(-.25, -.75), Ema(-.25, 0), 99, 100.25, 99.25);
        Expect("bullish half-tick near touch", 1, fast, slow, 100.125, 101, 100.75);
        Expect("bullish exactly one tick away", 1, fast, slow, 100.25, 101, 100.75);
        Expect("bullish outside one tick", 0, fast, slow, 100.2501, 101, 100.75);
        Expect("bearish half-tick near touch", -1, Ema(-.25, -.75), Ema(-.25, 0), 99, 99.875, 99.25);
        Expect("bearish exactly one tick away", -1, Ema(-.25, -.75), Ema(-.25, 0), 99, 99.75, 99.25);
        Expect("bearish outside one tick", 0, Ema(-.25, -.75), Ema(-.25, 0), 99, 99.7499, 99.25);
        Expect("close on EMA is insufficient", 0, fast, slow, 99.75, 101, 100);
        Expect("weak fast momentum", 0, Ema(.05, 1), slow, 99.75, 101, 100.75);
        Expect("weak slow momentum", 0, fast, Ema(.05, 0), 99.75, 101, 100.75);
        Expect("strong current fast slope permits sub-three-tick gap", 1, Ema(.25, .74), slow, 99.75, 101, 100.75);
        Expect("current separation may be below three ticks", 1, Ema(.20, .70), slow, 99.75, 101, 100.75);
        Expect("previously rejected sub-four-tick gap now qualifies", 1, Ema(.25, .99), slow, 99.75, 101, 100.75);
        // Current three-bar slope is zero, while older readings remain strong.
        double[] flattened = Ema(.25, 0);
        flattened[0] = flattened[3];
        double[] flatFast = (double[])flattened.Clone();
        for (int back = 0; back < flatFast.Length; back++) flatFast[back] += 1;
        Expect("no separate current slope minimum", 1, flatFast, flattened, 99, 100, 99.75);
        // The 24 EMA still requires a qualifying five-bar average.
        double[] spike = Ema(0, 0);
        spike[0] += .5;
        double[] spikeFast = (double[])spike.Clone();
        for (int back = 0; back < spikeFast.Length; back++) spikeFast[back] += 1;
        Expect("single strong slow slope is insufficient", 0, spikeFast, spike, 100, 101, 100.75);
        // A strong average does not override the required current EMA order.
        double[] wrongOrder = Ema(.6, 2);
        wrongOrder[0] = 99.9;
        Expect("wrong current order", 0, wrongOrder, slow, 99.75, 101, 100.75);
        // One qualifying fast slope is enough within the seven-bar window.
        double[] oneFastSlope = Ema(0, 2);
        oneFastSlope[7] -= .5;
        Expect("only fifth fast slope qualifies", 1, oneFastSlope, slow, 99.75, 101, 100.75);
        Expect("only fifth bearish fast slope qualifies", -1, Mirror(oneFastSlope), Ema(-.25, 0), 99, 100.25, 99.25);
        Expect("positive fast slope cannot qualify bearish signal", 0, Ema(.25, -2), Ema(-.25, 0), 99, 100.25, 99.25);
        double[] oldFastSlope = new double[] {102, 102, 102, 102, 102, 102, 102, 102, 101.5, 102};
        Expect("sixth fast slope qualifies", 1, oldFastSlope, slow, 99.75, 101, 100.75);
        Expect("sixth bearish fast slope qualifies", -1, Mirror(oldFastSlope), Ema(-.25, 0), 99, 100.25, 99.25);
        double[] tooOldFastSlope = new double[] {102, 102, 102, 102, 102, 102, 102, 102, 102, 101.5, 102};
        Expect("seventh fast slope qualifies", 1, tooOldFastSlope, slow, 99.75, 101, 100.75);
        Expect("seventh bearish fast slope qualifies", -1, Mirror(tooOldFastSlope), Ema(-.25, 0), 99, 100.25, 99.25);
        double[] outsideWindow = new double[] {102, 102, 102, 102, 102, 102, 102, 102, 102, 102, 101.5};
        Expect("eighth fast slope is outside window", 0, outsideWindow, slow, 99.75, 101, 100.75);
        Expect("eighth bearish fast slope is outside window", 0, Mirror(outsideWindow), Ema(-.25, 0), 99, 100.25, 99.25);
        // Reported missed bounce: Oct 30, 07:42:09.780, bar 76819.
        double[] reportedFast = new double[] {7654.150084, 7654.192965, 7654.533812, 7654.686329, 7654.668138, 7654.430463, 7653.982023, 7653.548316, 7653.204978, 7652.906400};
        double[] reportedSlow = new double[] {7652.838710, 7652.737728, 7652.714922, 7652.603176, 7652.416496, 7652.148365, 7651.813440, 7651.492869};
        Expect("reported pullback now qualifies", 1, reportedFast, reportedSlow, 7652.75, 7654, 7654, 7652.75);
        Expect("bullish body required for long", 0, fast, slow, 99.75, 101, 100.5, 100.75);
        Expect("bearish body required for short", 0, Ema(-.25, -.75), Ema(-.25, 0), 99, 100.25, 99.5, 99.25);
        Expect("bullish doji excluded", 0, fast, slow, 99.75, 101, 100.5, 100.5);
        Expect("bearish doji excluded", 0, Ema(-.25, -.75), Ema(-.25, 0), 99, 100.25, 99.5, 99.5);
        Expect("explicit bullish body accepted", 1, fast, slow, 99.75, 101, 100.75, 100);
        Expect("explicit bearish body accepted", -1, Ema(-.25, -.75), Ema(-.25, 0), 99, 100.25, 99.25, 100);
        Expect("bullish exactly two ticks with current strength", 1, Ema(.25, .5), slow, 99.75, 101, 100.75);
        Expect("bearish exactly two ticks with current strength", -1, Ema(-.25, -.5), Ema(-.25, 0), 99, 100.25, 99.25);
        Expect("bullish below two ticks rejected", 0, Ema(.25, .49), slow, 99.75, 101, 100.75);
        Expect("bearish below two ticks rejected", 0, Ema(-.25, -.49), Ema(-.25, 0), 99, 100.25, 99.25);
        double[] historicalStrength = Ema(.25, .8);
        historicalStrength[0] = historicalStrength[3];
        Expect("historical strength alone cannot relax bullish gap", 0, historicalStrength, slow, 99.75, 101, 100.75);
        Expect("historical strength alone cannot relax bearish gap", 0, Mirror(historicalStrength), Ema(-.25, 0), 99, 100.25, 99.25);
        double[] latestFast = new double[] {7588.918683, 7588.966878, 7589.243128, 7589.384022, 7589.422314, 7589.685833, 7589.810356, 7589.613315, 7589.145691, 7588.830174};
        double[] latestSlow = new double[] {7587.919174, 7587.846929, 7587.833618, 7587.753933, 7587.623840, 7587.547652, 7587.399622, 7587.130024, 7586.771765};
        Expect("12:36:34 bounce qualifies with sixth-bar strength", 1, latestFast, latestSlow, 7587.500000, 7588.750000, 7588.750000, 7587.750000);
        // Prior close was just above its EMA; it must not block this short.
        double[] priorCrossFast = new double[] {7658.339963, 7658.294238, 7657.949734, 7657.863944, 7658.110785, 7658.499581, 7658.785176, 7658.938083, 7658.848964, 7659.020097};
        double[] priorCrossSlow = new double[] {7659.394051, 7659.471795, 7659.469342, 7659.575372, 7659.799317, 7660.064476, 7660.287473, 7660.464645, 7660.570266};
        Expect("06:34:01 bearish bounce without prior-close restriction", -1, priorCrossFast, priorCrossSlow, 7658.500000, 7659.750000, 7658.500000, 7659.750000);
        Expect("mirrored bullish bounce without prior-close restriction", 1, Mirror(priorCrossFast), Mirror(priorCrossSlow), -7459.75, -7458.5, -7458.5, -7459.75);
        double justBelow18 = Math.Tan(17.99 * Math.PI / 180) * .25;
        double justAbove18 = Math.Tan(18.01 * Math.PI / 180) * .25;
        Expect("bullish slope below 18 rejected", 0, Ema(justBelow18, 1.5), slow, 99.75, 101, 100.75);
        Expect("bullish slope above 18 accepted", 1, Ema(justAbove18, 1.5), slow, 99.75, 101, 100.75);
        Expect("bearish slope above minus 18 rejected", 0, Ema(-justBelow18, -1.5), Ema(-.25, 0), 99, 100.25, 99.25);
        Expect("bearish slope below minus 18 accepted", -1, Ema(-justAbove18, -1.5), Ema(-.25, 0), 99, 100.25, 99.25);
        double nineteen = Math.Tan(19 * Math.PI / 180) * .25;
        Expect("19 degree bullish slope does not relax separation", 0, Ema(nineteen, .3), slow, 99.75, 101, 100.75);
        Expect("minus 19 degree bearish slope does not relax separation", 0, Ema(-nineteen, -.3), Ema(-.25, 0), 99, 100.25, 99.25);
        double[] eighteenFast = new double[] {7683.971805, 7683.963749, 7684.239106, 7684.307422, 7684.109543, 7684.069413, 7684.303530, 7684.461682, 7684.379305, 7684.059107};
        double[] eighteenSlow = new double[] {7682.855521, 7682.756001, 7682.734784, 7682.624765, 7682.418223, 7682.258938, 7682.172759, 7682.035607, 7681.799573, 7681.477797};
        Expect("21:45:57 bounce qualifies with 18.05 degree slope", 1, eighteenFast, eighteenSlow, 7682.750000, 7684.000000, 7684.000000, 7682.750000);
        Console.WriteLine("PASS: " + checks + " RangeEMA24Bounce rule checks");
        new DisplayFixture().Check();
    }
    // Capture drawing requests from the production display method. The fixture
    // deliberately offers no timestamp lookup or next-bar dependency.
    class DisplayFixture
    {
        class Color { public const int DarkViolet = 1; }
        enum ETextStyleH { Center }
        enum ETextStyleV { Below, Above }
        class ChartPoint
        {
            public int BarNumber;
            public double Price;
            public ChartPoint(int barNumber, double price) { BarNumber = barNumber; Price = price; }
        }
        class IDrawObject { }
        class IArrowObject : IDrawObject
        {
            public ChartPoint Location;
            public bool Down;
            public int Color, Size;
        }
        class ITextObject : IDrawObject
        {
            public ChartPoint Location;
            public int Color, Size;
            public ETextStyleH HStyle;
            public ETextStyleV VStyle;
        }
        class ArrowContainer
        {
            public List<IArrowObject> Items = new List<IArrowObject>();
            public IArrowObject Create(ChartPoint point, bool down)
            {
                var item = new IArrowObject { Location = point, Down = down };
                Items.Add(item); return item;
            }
        }
        class TextContainer
        {
            public ITextObject Create(ChartPoint point, string text) { return new ITextObject { Location = point }; }
        }
        class BarData
        {
            public int CurrentBar = 100;
            public double[] Low = new double[] {99};
            public double[] High = new double[] {101};
        }
        BarData Bars = new BarData();
        ArrowContainer DrwArrow = new ArrowContainer();
        TextContainer DrwText = new TextContainer();
        List<IDrawObject> m_DisplayDrawings = new List<IDrawObject>();
        int m_LastSignalBar;

        // PRODUCTION_DISPLAY

        public void Check()
        {
            DrawBounceArrow(1, .25);
            if (DrwArrow.Items.Count != 1 || DrwArrow.Items[0].Down ||
                DrwArrow.Items[0].Location.BarNumber != 100 || DrwArrow.Items[0].Location.Price != 98.5)
                throw new Exception("Long must immediately draw an up arrow two ticks below its low");
            DrawBounceArrow(1, .25);
            if (DrwArrow.Items.Count != 1) throw new Exception("Repeated close must not duplicate arrows");
            Bars.CurrentBar = 101;
            DrawBounceArrow(-1, .25);
            if (DrwArrow.Items.Count != 2 || !DrwArrow.Items[1].Down ||
                DrwArrow.Items[1].Location.BarNumber != 101 || DrwArrow.Items[1].Location.Price != 101.5)
                throw new Exception("Short must immediately draw a down arrow two ticks above its high");
            Console.WriteLine("PASS: immediate arrows, bar-number anchoring, direction, offsets, and duplicate suppression");
        }
    }

}
