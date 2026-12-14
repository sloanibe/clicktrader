"""Compare the archived mechanical rule with observed EMA pullback choices."""

import numpy as np
import pandas as pd
from sklearn.ensemble import ExtraTreesClassifier

from .context import OUT, feature, load, log, old, profile

# No P&L, date, side, future price, time of day or prior strategy labels.
KEYS = [
    "opposing",
    "body",
    "bars_since_peak",
    "above_24_bars",
    "gap8",
    "gap24",
    "sep",
    "peak_sep",
    "ema8_rate",
    "ema24_rate",
    "peak_from24",
    "prior_break",
    "pull_depth",
    "sec20",
]


def pool(f):
    return (
        f["aligned"]
        and f["flip"]
        and f["ema24_rate"] > 0
        and 1 <= f["opposing"] <= 4
        and (
            (abs(f["gap8"]) <= 5 and f["close8"] >= -1)
            or (abs(f["gap24"]) <= 5 and f["close24"] >= -1)
        )
    )


def shape(f):
    # A clean pullback starts at the most recent swing. Do not require a
    # breakout above the previous 100-bar range.
    if not pool(f) or f["opposing"] != f["bars_since_peak"] or not f["local_extreme"]:
        return 0
    if (
        f["nearest"] == 8
        and f["opposing"] == 2
        and f["sep"] >= 6
        and -5 <= f["gap8"] <= 1
        and f["above_24_bars"] >= 6
        and f["ema8_rate"] > 0.5
        and f["ema24_rate"] > 0.5
        and f["peak_from24"] >= 18
    ):
        return 8
    if (
        f["nearest"] == 24
        and f["opposing"] in [2, 3]
        and f["peak_sep"] >= 6
        and -4 <= f["gap24"] <= 2
        and f["ema24_rate"] >= 0.3
        and f["peak_from24"] >= 14
        and f["pull_depth"] <= 24
    ):
        return 24
    return 0


def early_two(f):
    # Approximate the eight recorded first choices from their chart geometry.
    # This is an in-sample description. Test when it actually fires FIRST.
    if not (
        pool(f)
        and f["opposing"] == f["bars_since_peak"] == 2
        and f["local_extreme"]
        and f["peak_sep"] >= 5.5
        and f["ema8_rate"] > 0
        and f["ema24_rate"] >= 0.4
    ):
        return 0
    if (
        f["nearest"] == 8
        and -3 <= f["gap8"] <= 0
        and f["sep"] >= 8
        and min(f["ema8_rate"], f["ema24_rate"]) >= 1
    ):
        return 8
    if f["nearest"] == 24 and abs(f["gap24"]) <= 2 and f["peak_from24"] >= 15:
        return 24
    return 0


def score(df, test):
    # Learn the probability of a logged choice in this defined opportunity set,
    # not a forecast of profit. Fixed classifier, no performance-based tuning.
    model = ExtraTreesClassifier(
        n_estimators=160,
        max_depth=9,
        min_samples_leaf=6,
        max_features=0.65,
        random_state=717,
        n_jobs=3,
    )
    model.fit(df[KEYS], df.chosen)
    return model.predict_proba(test[KEYS])[:, 1]


def study_choices(study, manual, comp):
    c = pd.DataFrame(comp).query("pool==1").copy()
    m = pd.DataFrame(manual).query("included==1").copy()
    c["shape"] = [shape(f) for f in c.to_dict("records")]
    c["early_two"] = [early_two(f) for f in c.to_dict("records")]
    c["score"] = np.nan
    for day in sorted(c.day.unique()):
        test = c.day == day
        c.loc[test, "score"] = score(c[~test], c[test])
    c.to_csv(OUT / "choice_scores.csv", index=False)
    groups = {
        "Recorded": m,
        "First": m[m["first"] == 1],
        "Later": m[m["first"] == 0],
        "Fast flips": m.query("nearest==8 and aligned==1 and flip==1"),
        "Slow flips": m.query("nearest==24 and aligned==1 and flip==1"),
        "Pool recorded": c.query("chosen==1"),
        "Pool other": c.query("chosen==0"),
        "Two opposing recorded": c.query("chosen==1 and opposing==2"),
        "Two opposing other": c.query("chosen==0 and opposing==2"),
    }
    rows = []
    for k, g in groups.items():
        rows.append(
            dict(
                group=k,
                n=len(g),
                two=sum(g.opposing == 2),
                three=sum(g.opposing == 3),
                clean_two=sum((g.opposing == 2) & (g.bars_since_peak == 2)),
                aligned=sum(g.aligned),
                flip=sum(g.flip),
                aligned_flip=sum(g.aligned * g.flip),
                fast=sum(g.nearest == 8),
                lab_hit=sum(g.lab > 0),
                lab8=sum(g.lab == 8),
                lab24=sum(g.lab == 24),
                **{"median_" + key: round(g[key].median(), 2) for key in KEYS},
            )
        )
    old.write(OUT / "patterns.csv", rows)
    # Compare recall against *all* logged choices, even those outside the pool.
    matches = []
    for k, mask in [
        ("original", c.lab > 0),
        ("shape", c["shape"] > 0),
        ("learned", c.score >= 0.35),
        ("selective", c.score >= 0.55),
        ("early_two", c.early_two > 0),
    ]:
        keys = set(zip(c[mask].time, c[mask].side))
        hits = pd.Series([(r.time, r.side) in keys for r in m.itertuples()], index=m.index)
        matches.append(
            {
                "rule": k,
                "signals": int(mask.sum()),
                "matched": int(hits.sum()),
                "first_matched": int((hits & m["first"].eq(1)).sum()),
                "precision": round(float(hits.sum() / max(1, mask.sum())), 4),
                "recall": round(float(hits.mean()), 4),
            }
        )
    old.write(OUT / "overlap.csv", matches)
    log("Eight complete logged days. Signal overlap, counting matching direction and time:", matches)
    return c


def signals(study, c, manual):
    # Classifier uses the other seven days for any logged day. Later sessions
    # and reconstructed periods are scored by the same eight-day model.
    out = {}
    manual_keys = {r["time"]: r for r in manual if r["included"]}
    all_rows = []
    for day, b in study.days.items():
        original = {s.i: s.lab for s in study.signals[day] if s.lab}
        for i in range(120, len(b) - 1):
            z = b[i]
            if z.color == b[i - 1].color:
                continue
            f = feature(b, i, z.color)
            if not pool(f) and not original.get(i):
                continue
            all_rows.append(
                dict(
                    day=day,
                    i=i,
                    original=original.get(i, 0),
                    simple=shape(f),
                    early_two=early_two(f),
                    in_pool=pool(f),
                    **f,
                )
            )
    df = pd.DataFrame(all_rows)
    df["score"] = 0.0
    logged = set(c.day)
    for day in sorted(logged):
        sub = (df.day == day) & df.in_pool
        df.loc[sub, "score"] = score(c[c.day != day], df[sub])
    rest = ~df.day.isin(logged) & df.in_pool
    df.loc[rest, "score"] = score(c, df[rest])
    df.to_csv(OUT / "signals.csv", index=False)
    for day, group in df.groupby("day"):
        sets = {
            k: [] for k in ["original", "shape", "learned", "selective", "fast", "slow", "early_two"]
        }
        if day in logged:
            sets["recorded"] = [
                (i, manual_keys[z.time]["side"], manual_keys[z.time]["nearest"])
                for i, z in enumerate(study.days[day])
                if z.time in manual_keys
            ]
        for z in group.itertuples():
            if z.original:
                sets["original"].append((z.i, z.side, z.original))
                sets["fast" if z.original == 8 else "slow"].append((z.i, z.side, z.original))
            if z.early_two:
                sets["early_two"].append((z.i, z.side, z.early_two))
            if z.simple:
                sets["shape"].append((z.i, z.side, z.simple))
            if z.score >= 0.35:
                sets["learned"].append((z.i, z.side, z.nearest))
            if z.score >= 0.55:
                sets["selective"].append((z.i, z.side, z.nearest))
        out[day] = sets
    assert set(out) == set(study.days)
    return out


def build():
    study, raw = load()
    m, c = profile(study, raw)
    comp = study_choices(study, m, c)
    sets = signals(study, comp, m)
    import json

    (OUT.parent / "cache" / "candidates.json").write_text(json.dumps(sets))
    log(
        "Entry rules computed without using trade outcomes. Saved streams for", len(sets), "sessions."
    )
    return study, sets


if __name__ == "__main__":
    build()
