# RangeBarMidEMA

Plots a blue exponential moving average of each bar's midpoint,
`(High + Low) / 2`, on the price chart.

The `EMALength` input defaults to **24** and accepts positive integers. The line
updates on every tick as the developing bar's high and low change. Calculations
use the platform's `XAverage` function, matching the existing EMA indicators.

Create an indicator named **RangeBarMidEMA** in PowerLanguage .NET Editor using
[RangeBarMidEMA.cs](../RangeBarMidEMA.cs). Compile it, add it to the range chart
on the symbol's price scale, and adjust `EMALength` in the indicator inputs as
needed.
