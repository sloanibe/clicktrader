#!/usr/bin/env python3
"""Test HeikinAshi-CFRN Slingshot's production engine; optionally replay HA data.

Uses Mono or the Windows .NET Framework compiler under WSL.
--platform-dir also compiles the complete indicator against MultiCharts.NET.
"""
import argparse
from pathlib import Path
import shutil
import subprocess
import tempfile

ROOT = Path(__file__).resolve().parents[1]


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    replay = parser.add_mutually_exclusive_group()
    replay.add_argument("--replay", type=Path, help="Replay HA diagnostics with the prior v3 band-pass mode")
    replay.add_argument("--raw-replay", type=Path, help="Replay ordinary 2s Time,RawOpen,RawHigh,RawLow,RawClose through new mode 3")
    parser.add_argument("--output", type=Path)
    parser.add_argument("--platform-dir", type=Path)
    args = parser.parse_args()
    replay_path = args.replay or args.raw_replay
    if bool(replay_path) != bool(args.output):
        parser.error("--replay or --raw-replay must be supplied with --output")
    source_path = ROOT / "HeikinAshiCFRNSlingshot.cs"
    engine = source_path.read_text().split("// ENGINE_BEGIN", 1)[1].split("\n", 1)[1].split("// ENGINE_END", 1)[0]
    harness = (ROOT / "tests/HeikinAshiCFRNSlingshotTests.cs").read_text().replace("    // PRODUCTION_ENGINE", engine)
    original = (ROOT / "RangeBarHASlingshot.cs").read_text().split("// ENGINE_BEGIN", 1)[1].split("\n", 1)[1].split("// ENGINE_END", 1)[0]
    harness = harness.replace("        // ORIGINAL_HA_ENGINE", original)
    csc = Path("/mnt/c/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe")
    windows = not shutil.which("mcs") and csc.exists()
    if not windows and not (shutil.which("mcs") and shutil.which("mono")):
        raise SystemExit("Install Mono or use WSL with the .NET Framework compiler.")
    with tempfile.TemporaryDirectory(prefix="cfrn-slingshot-", dir="/mnt/c/Windows/Temp" if windows else None) as folder:
        code, executable = Path(folder) / "Tests.cs", Path(folder) / "Tests.exe"
        code.write_text(harness)
        if args.output:
            args.output.parent.mkdir(parents=True, exist_ok=True)

        def win(path):
            return subprocess.check_output(["wslpath", "-w", str(path.resolve())], text=True).strip()

        if windows:
            subprocess.run([str(csc), "/nologo", "/out:" + win(executable), win(code)], check=True)
            replay_args = [win(replay_path), win(args.output)] if replay_path else []
            subprocess.run([str(executable)] + replay_args + (["raw"] if args.raw_replay else []), check=True)
        else:
            subprocess.run(["mcs", "-out:" + str(executable), str(code)], check=True)
            replay_args = [str(replay_path), str(args.output)] if replay_path else []
            subprocess.run(["mono", str(executable)] + replay_args + (["raw"] if args.raw_replay else []), check=True)
        if args.platform_dir:
            references = [args.platform_dir / name for name in ("PLTypes.dll", "PLStudiesProxy.dll", "PLCommon.dll")]
            if windows:
                command = [str(csc), "/nologo", "/target:library", "/r:System.Drawing.dll",
                           "/out:" + win(Path(folder) / "HeikinAshiCFRNSlingshot.dll")]
                command += ["/r:" + win(path) for path in references] + [win(source_path)]
            else:
                command = ["mcs", "-target:library", "-r:System.Drawing",
                           "-out:" + str(Path(folder) / "HeikinAshiCFRNSlingshot.dll")]
                command += ["-r:" + str(path) for path in references] + [str(source_path)]
            subprocess.run(command, check=True)
            print("Full indicator compiled against installed MultiCharts assemblies.")


if __name__ == "__main__":
    main()
