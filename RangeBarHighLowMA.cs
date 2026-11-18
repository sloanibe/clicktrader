using System;
using System.Drawing;
using PowerLanguage;
using PowerLanguage.Function;

namespace PowerLanguage.Indicator
{
    // Indicator name in PowerLanguage .NET Editor: RangeBar-High-Low-MA.
    [SameAsSymbol(true)]
    [UpdateOnEveryTick(true)]
    public class RangeBarHighLowMA : IndicatorObject
    {
        private XAverage m_HighEMA;
        private XAverage m_LowEMA;
        private IPlotObject m_HighPlot;
        private IPlotObject m_LowPlot;

        [Input] public int HighEMALength { get; set; }
        [Input] public int LowEMALength { get; set; }

        public RangeBarHighLowMA(object ctx) : base(ctx)
        {
            HighEMALength = 20;
            LowEMALength = 20;
        }

        protected override void Create()
        {
            m_HighEMA = new XAverage(this);
            m_LowEMA = new XAverage(this);
            m_HighPlot = AddPlot(new PlotAttributes(
                "High EMA", EPlotShapes.Line,
                Color.Blue, Color.Empty, 2, 0, true));
            m_LowPlot = AddPlot(new PlotAttributes(
                "Low EMA", EPlotShapes.Line,
                Color.Red, Color.Empty, 2, 0, true));
        }

        protected override void StartCalc()
        {
            if (HighEMALength < 1)
                throw new ArgumentOutOfRangeException("HighEMALength",
                    "High EMA length must be at least 1.");
            if (LowEMALength < 1)
                throw new ArgumentOutOfRangeException("LowEMALength",
                    "Low EMA length must be at least 1.");

            m_HighEMA.Length = HighEMALength;
            m_HighEMA.Price = Bars.High;
            m_LowEMA.Length = LowEMALength;
            m_LowEMA.Price = Bars.Low;
        }

        protected override void CalcBar()
        {
            m_HighPlot.Set(m_HighEMA[0]);
            m_LowPlot.Set(m_LowEMA[0]);
        }
    }
}
