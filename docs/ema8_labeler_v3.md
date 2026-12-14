# RangeBarEma8Labeler V3

The study labels completed range bars for visual review. It never sends orders. The signal is computed before replay of later bars. Grading history and trade outcomes are excluded from the rating.

## Reviewing a chart

The number identifies the same bar as in V2. The suffix is the model's rating. Gold means ungraded, green means GOOD, red means BAD and cyan means MISSED. Keep the decision to take a setup separate from the simulated outcome. Use the existing Alt+A/S/D/U plus click controls for GOOD, BAD, MISSED and undo. After external edits use Alt+R plus click. Load the full chart history if the study pauses saving to protect unmatched IDs.

| Input | Default | Effect |
| --- | --- | --- |
| ShowQuality | true | Turn off to grade blind. |
| ShowV2Ratings | false | Display V2 grades on regular markers for comparison. Replay remains V3. |
| ShowMarginal | true | Include M markers. |
| ShowResearch | true | Include R markers for three-bar review. |
| ShowOverlaps | false | Show suppressed candidates with an asterisk. BlockedById identifies the active marker. |
| ShowUngraded | true | Include ungraded markers. |
| ReplayTargetTicks | 7 | Fixed replay target for every eligible entry. |
| DelayProbeMs | 500 | Earliest elapsed time for a delayed bar-close observation. |

For blind validation leave marginal markers visible. If comparing all historical markers, show overlaps too. New research IDs follow the largest saved ID and can appear between older numbers. The CSV keeps the original fields through ApproachSteps, then adds V3 measurements and replay fields. A saved manual MISSED mark keeps its original source.

## Reading QualityV3 and ReasonV3

The V2 candidate thresholds remain the starting pool. V3 uses directional measurements so short and long conditions mirror each other. ReasonV3 records the deciding rule. The tiers are provisional and describe setup quality.

- **M** covers a pre-opening impulse, weak slopes, inadequate separation, a buckle, weak swing clearance, congestion or flattening without supporting trend strength. A valid opening pattern needs the three-bar impulse and pullback to develop from the configured StartTime onward. There is no fixed waiting period.
- **B** covers eligible two-bar setups outside the higher tiers. A fast impulse can compensate for some flattening. Near-eight-tick separation can pass with strong slopes and confirmed clearance.
- **A** requires aligned EMAs and a local breakout with supporting closes. Wider-range clearance can be limited.
- **A+** requires at least ten ticks of separation and breakout clearance across all three historical ranges, at least four ticks of recent closing clearance, minimum 8 EMA movement of half a tick, limited penetration and compression, and no congestion.
- **R** is for separate three-bar study. Automatic additions require the original proximity, trend, session and run checks, strong slopes, at least ten ticks of separation, both EMAs continuing with the trend and at least ten ticks of clearance on the 30- and 50-bar ranges. No R or M starts a replay.

PriorSwing uses the most recent confirmed pivot with two neighbors on each side, searching up to 30 bars back from the last bar before the pullback. WickClearTicks and CloseClearTicks measure the strongest excursion and strongest close past that pivot through confirmation. Blank means no pivot was found. Touches8_20 and Touches24_20 count bars containing each EMA over the preceding 20 bars. ImpulseSec and ImpulseTicksPerSec use three closing-price steps preceding the pullback. SetupSec spans the last pre-pullback close to confirmation.

## Replay limits

Eligible entries start at the signal close. The next bar starts evaluation. A 14-tick stop or the configured target takes priority over the close. If both are touched in one bar the result is ambiguous. After favorable movement, exit on the first opposite-color close at break-even or better for this trade. A losing opposite close keeps the trade open. An open trade blocks subsequent entries until it resolves. At the session boundary the simulation marks unfinished trades unresolved. Each later eligible opportunity can be reviewed even after a winner. This is an individual trade replay, with no daily sizing or recovery policy.

Prices are gross hypothetical fills. FirstProfitMs and ExitMs use the timestamps of the bars containing the events. NextCloseMs and ProbeCloseMs measure the first following close and first close at or after the probe delay while evaluating the trade. Moves are direction-adjusted ticks from the signal close. A blank probe means the trade ended before an observation was available. NonAdvancingTimestamp flags a first following bar with no positive elapsed time. These bars cannot establish actual order latency, fill probability, spread or slippage.

## Validation

Run `python3 tests/test_ema8_labeler.py` with a .NET SDK. Tests use the production engine in both directions. The development window ends November 27. Keep the November 30 through December 11 mornings separate for prospective human grading. Record disagreements before adjusting thresholds.
