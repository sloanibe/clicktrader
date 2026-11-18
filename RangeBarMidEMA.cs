using System;
using System.Drawing;
using PowerLanguage;
using PowerLanguage.Function;

namespace PowerLanguage.Indicator
{
    [SameAsSymbol(true)]
    [UpdateOnEveryTick(true)]
    public class RangeBarMidEMA : IndicatorObject
    {
        private VariableSeries<double> m_Midpoint;
        private XAverage m_EMA;
        private IPlotObject m_Plot;

        [Input] public int EMALength { get; set; }

        public RangeBarMidEMA(object ctx) : base(ctx)
        {
            EMALength = 24;
        }

        protected override void Create()
        {
            m_Midpoint = new VariableSeries<double>(this);
            m_EMA = new XAverage(this);
            m_Plot = AddPlot(new PlotAttributes(
                "Mid EMA", EPlotShapes.Line,
                Color.Blue, Color.Empty, 2, 0, true));
        }

        protected override void StartCalc()
        {
            if (EMALength < 1)
                throw new ArgumentOutOfRangeException("EMALength",
                    "EMA length must be at least 1.");

            m_EMA.Length = EMALength;
            m_EMA.Price = m_Midpoint;
        }

        protected override void CalcBar()
        {
            m_Midpoint.Value = (Bars.High[0] + Bars.Low[0]) / 2.0;
            m_Plot.Set(m_EMA[0]);
        }
    }
}
