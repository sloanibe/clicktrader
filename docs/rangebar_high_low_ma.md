# RangeBar-High-Low-MA

Plots two exponential moving averages over the price bars:

- **High EMA** (blue): EMA of bar highs, with `HighEMALength` defaulting to 20.
- **Low EMA** (red): EMA of bar lows, with `LowEMALength` defaulting to 20.

The periods are independent positive integers. Both lines update on every tick,
including changes to the developing bar's high and low. Calculations use the
platform's `XAverage` function, matching the existing EMA indicators.

Create an indicator named **RangeBar-High-Low-MA** in PowerLanguage .NET Editor
and use [RangeBarHighLowMA.cs](../RangeBarHighLowMA.cs) as its source. The C#
class name omits hyphens because C# identifiers cannot contain them. Compile it,
add it to the range chart on the symbol's price scale, and adjust either period
in the indicator inputs as needed.
