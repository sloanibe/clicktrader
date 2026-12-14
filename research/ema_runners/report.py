"""Standalone, selected-session replay summary."""

import json

import pandas as pd

from .build import OUT, ROOT


def make():
    sizes = pd.read_csv(OUT / "sizes.csv")
    policies = pd.read_csv(OUT / "policies.csv")
    days = pd.read_csv(OUT / "days.csv")
    paired = pd.read_csv(OUT / "paired.csv")
    overview = sizes.query(
        'stress=="base" and restriction=="open" and geometry=="scaled" and payoff=="fixed"'
    )
    overview.to_csv(OUT / "comparison.csv", index=False)

    def convert(df):
        return json.loads(df.to_json(orient="records"))

    data = [convert(x) for x in [sizes, policies, days, paired]]
    html = (
        (ROOT / "template.html")
        .read_text()
        .replace("__DATA__", json.dumps(data, separators=(",", ":")))
    )
    (OUT / "index.html").write_text(html)


if __name__ == "__main__":
    make()
