#!/usr/bin/env python3
"""Run production momentum-engine tests; optionally replay an HA diagnostic CSV.

Usage: python3 tools/check_heikin_ashi_momentum.py [--replay INPUT --output OUTPUT]
Requires Mono, or the Windows .NET Framework compiler under WSL.
"""
import argparse
from pathlib import Path
import shutil
import subprocess
import tempfile

ROOT = Path(__file__).resolve().parents[1]


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--replay", type=Path)
    parser.add_argument("--output", type=Path)
    args = parser.parse_args()
    if bool(args.replay) != bool(args.output):
        parser.error("--replay and --output must be supplied together")
    source = (ROOT / "RangeBarHeikinAshiMomentum.cs").read_text()
    engine = source.split("// ENGINE_BEGIN", 1)[1].split("\n", 1)[1].split("// ENGINE_END", 1)[0]
    harness = (ROOT / "tests/RangeBarHeikinAshiMomentumTests.cs").read_text().replace(
        "    // PRODUCTION_ENGINE", engine)
    csc = Path("/mnt/c/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe")
    windows = not shutil.which("mcs") and csc.exists()
    with tempfile.TemporaryDirectory(prefix="ha-momentum-", dir="/mnt/c/Windows/Temp" if windows else None) as folder:
        code, executable = Path(folder) / "Tests.cs", Path(folder) / "Tests.exe"
        code.write_text(harness)
        if args.output:
            args.output.parent.mkdir(parents=True, exist_ok=True)
        if windows:
            def win(path):
                return subprocess.check_output(["wslpath", "-w", str(path.resolve())], text=True).strip()
            subprocess.run([str(csc), "/nologo", "/out:" + win(executable), win(code)], check=True)
            replay = [win(args.replay), win(args.output)] if args.replay else []
            subprocess.run([str(executable)] + replay, check=True)
        elif shutil.which("mcs") and shutil.which("mono"):
            subprocess.run(["mcs", "-out:" + str(executable), str(code)], check=True)
            replay = [str(args.replay), str(args.output)] if args.replay else []
            subprocess.run(["mono", str(executable)] + replay, check=True)
        else:
            raise SystemExit("Install Mono or run under WSL with the .NET Framework compiler.")


if __name__ == "__main__":
    main()
