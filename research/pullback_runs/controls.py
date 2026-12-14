"""Isolate the effect of the runner exit with fixed signal and risk rules."""

import json
from functools import lru_cache

from .context import HERE, OUT, SPECIAL, load, log, old
from .focused import rule_sets
from .replay import Plan, resolve, session, summary


def controls(st, sets):
    @lru_cache(None)
    def cached(day, i, d, first, p):
        return resolve(st.days[day], i, d, first, p)

    table = []
    for rule, guard in [
        ("original", "open"),
        ("both_then_fast", "open"),
        ("both_then_fast", "budget"),
        ("active8", "two"),
    ]:
        first = {}
        for exit in ["flip", "target", "ema8", "two"]:
            rows = []
            later = []
            p = Plan(exit=exit, guard=guard)
            for day, b in st.days.items():
                row, ledger = session(day, b, sets[day][rule], rule, p, cached)
                rows.append(row)
                later.extend(ledger[1:])
                initial = ledger[0] if ledger else None
                assert first.setdefault(day, initial) == initial
            for group in ["ordinary", "review", "all"]:

                def include(r, group=group):
                    return group == "all" or (r["day"] in SPECIAL) == (group == "review")

                nets = [x["net"] for x in later if include(x)]
                table.append(
                    dict(
                        rule=rule,
                        guard=guard,
                        exit=exit,
                        group=group,
                        **summary(list(filter(include, rows))),
                        runners=len(nets),
                        over7=sum(n > 7 for n in nets),
                        best=max(nets, default=0),
                        losses=sum(n < 0 for n in nets),
                    )
                )
    old.write(OUT / "runner_control.csv", table)
    log("Verified identical first trades for the four follow-up exits and compared resulting days.")


if __name__ == "__main__":
    study, _ = load()
    controls(study, rule_sets(study, json.loads((HERE / "cache/candidates.json").read_text())))
