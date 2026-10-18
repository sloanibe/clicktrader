#!/usr/bin/env python3
"""Test the production RangeBar-HA-Slingshot engine and optional HA CSV replay.

Requires Mono, or the Windows .NET Framework compiler under WSL.
--platform-dir additionally compiles the complete indicator against MultiCharts.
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
    parser.add_argument("--platform-dir", type=Path)
    args = parser.parse_args()
    if bool(args.replay) != bool(args.output):
        parser.error("--replay and --output must be supplied together")
    source_path = ROOT / "RangeBarHASlingshot.cs"
    source = source_path.read_text()
    engine = source.split("// ENGINE_BEGIN", 1)[1].split("\n", 1)[1].split("// ENGINE_END", 1)[0]
    harness = (ROOT / "tests/RangeBarHASlingshotTests.cs").read_text().replace("    // PRODUCTION_ENGINE", engine)
    csc = Path("/mnt/c/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe")
    windows = not shutil.which("mcs") and csc.exists()
    if not windows and not (shutil.which("mcs") and shutil.which("mono")):
        raise SystemExit("Install Mono or run under WSL with the .NET Framework compiler.")
    with tempfile.TemporaryDirectory(prefix="ha-slingshot-", dir="/mnt/c/Windows/Temp" if windows else None) as folder:
        code, executable = Path(folder) / "Tests.cs", Path(folder) / "Tests.exe"
        code.write_text(harness)
        if args.output:
            args.output.parent.mkdir(parents=True, exist_ok=True)
        def win(path):
            return subprocess.check_output(["wslpath", "-w", str(path.resolve())], text=True).strip()
        if windows:
            subprocess.run([str(csc), "/nologo", "/out:" + win(executable), win(code)], check=True)
            replay = [win(args.replay), win(args.output)] if args.replay else []
            subprocess.run([str(executable)] + replay, check=True)
        else:
            subprocess.run(["mcs", "-out:" + str(executable), str(code)], check=True)
            replay = [str(args.replay), str(args.output)] if args.replay else []
            subprocess.run(["mono", str(executable)] + replay, check=True)
        if args.platform_dir:
            references = [args.platform_dir / name for name in ("PLTypes.dll", "PLStudiesProxy.dll", "PLCommon.dll")]
            if windows:
                command = [str(csc), "/nologo", "/target:library", "/r:System.Drawing.dll",
                           "/out:" + win(Path(folder) / "RangeBarHASlingshot.dll")]
                command += ["/r:" + win(path) for path in references] + [win(source_path)]
            else:
                command = ["mcs", "-target:library", "-r:System.Drawing",
                           "-out:" + str(Path(folder) / "RangeBarHASlingshot.dll")]
                command += ["-r:" + str(path) for path in references] + [str(source_path)]
            subprocess.run(command, check=True)
            print("Full indicator compiled against installed MultiCharts assemblies.")


if __name__ == "__main__":
    main()
