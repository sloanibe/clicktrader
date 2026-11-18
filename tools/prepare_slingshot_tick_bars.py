#!/usr/bin/env python3
"""Group chronological Date,Time,Price ticks into ordinary two-second OHLC.

No empty bars are invented. Source timestamps are retained without conversion.
Records are stamped with the interval's closing time; ticks exactly at a
boundary enter the interval that starts there. --source-kind is mandatory so
ask quotes cannot be presented as trade ticks in research artifacts.
"""
import argparse
import csv
from datetime import datetime, timedelta
import json
from pathlib import Path


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("ticks", type=Path)
    parser.add_argument("output", type=Path)
    parser.add_argument("--start", type=datetime.fromisoformat, required=True)
    parser.add_argument("--end", type=datetime.fromisoformat, required=True)
    parser.add_argument("--source-kind", choices=("ask", "bid", "trade"), required=True)
    args = parser.parse_args()
    if args.start >= args.end or args.start.microsecond or args.end.microsecond or args.start.second % 2 or args.end.second % 2:
        parser.error("Use increasing two-second-aligned start/end times (end exclusive).")
    args.output.parent.mkdir(parents=True, exist_ok=True)
    current = previous = None
    values = None
    ticks = bars = 0
    last_date = last_clock = None
    timestamp = None
    with args.ticks.open(newline="", encoding="utf-8-sig") as source, args.output.open("w", newline="") as target:
        reader = csv.DictReader(source)
        writer = csv.writer(target)
        writer.writerow(["Time", "RawOpen", "RawHigh", "RawLow", "RawClose"])
        for row in reader:
            if row["Date"] != last_date or row["Time"] != last_clock:
                timestamp = datetime.strptime(row["Date"] + " " + row["Time"], "%m/%d/%Y %H:%M:%S")
                last_date, last_clock = row["Date"], row["Time"]
            if previous is not None and timestamp < previous:
                raise ValueError("Ticks are out of order; sort/verify source before aggregation.")
            previous = timestamp
            if timestamp < args.start:
                continue
            if timestamp >= args.end:
                break
            end = timestamp.replace(second=timestamp.second // 2 * 2) + timedelta(seconds=2)
            price = float(row["Price"])
            ticks += 1
            if end != current:
                if values is not None:
                    writer.writerow([current.isoformat(sep=" "), *values])
                    bars += 1
                current, values = end, [price, price, price, price]
            else:
                values[1], values[2], values[3] = max(values[1], price), min(values[2], price), price
        if values is not None:
            writer.writerow([current.isoformat(sep=" "), *values])
            bars += 1
    metadata = dict(source=str(args.ticks), source_kind=args.source_kind, start=args.start.isoformat(),
                    end_exclusive=args.end.isoformat(), timestamp_convention="interval end", interval_seconds=2,
                    time_zone="unverified source-file clock, no conversion", ticks=ticks, ordinary_bars=bars,
                    empty_bars="omitted", purpose="calculation experiment; no fills or P&L")
    args.output.with_suffix(".json").write_text(json.dumps(metadata, indent=2) + "\n")
    print(json.dumps(metadata, indent=2))


if __name__ == "__main__":
    main()
