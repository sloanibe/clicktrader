#!/usr/bin/env python3
"""Check indicator/signal 24 EMA rule parity, integration, and optional SDK compile.

Requires Mono or the Windows .NET Framework compiler under WSL.
"""
import argparse
from pathlib import Path
import shutil
import subprocess
import tempfile
from check_four_tick_pinbar import method

ROOT = Path(__file__).resolve().parents[1]


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--platform-dir", type=Path)
    args = parser.parse_args()
    source_path = ROOT / "RangeEMA24Bounce.cs"
    engine = source_path.read_text().split("// ENGINE_BEGIN", 1)[1].split("\n", 1)[1].split("// ENGINE_END", 1)[0]
    signal = (ROOT / "RangeBarTrading.cs").read_text()
    signal_engine = signal.split("// BEGIN EMA24 INDICATOR RULES", 1)[1].split(
        "// END EMA24 INDICATOR RULES", 1)[0]
    signal_engine = signal_engine[signal_engine.index("        // Arrays run"):]
    # Ignore indentation, but fail if the independently importable studies drift.
    if [line.strip() for line in engine.splitlines() if line.strip()] != [
            line.strip() for line in signal_engine.splitlines() if line.strip()]:
        raise SystemExit("Signal and indicator 24 EMA qualification engines differ.")
    harness = (ROOT / "tests/RangeEMA24BounceTests.cs").read_text().replace("    // PRODUCTION_ENGINE", signal_engine)
    display = source_path.read_text().split("// DISPLAY_BEGIN", 1)[1].split("// DISPLAY_END", 1)[0]
    harness = harness.replace("        // PRODUCTION_DISPLAY", display)
    integration = (ROOT / "tests/RangeEMA24SignalTests.cs").read_text()
    integration = integration.replace("    // PRODUCTION_ENGINE", signal_engine)
    integration = integration.replace("    // INDICATOR_ENGINE", engine.replace(
        "Range24BounceRules", "Indicator24BounceRules"))
    names = ("UpdateEmaBounceProjection", "HasReachedEmaBounceBoundary",
             "Evaluate24EmaBounceCompletion", "TryGetEmaBounceProjectionPrices",
             "ClearEmaBounceEntryIfActive", "IsEntryDirectionAllowed",
             "UpdateEmaBounceExitProjectionLines", "ClearEmaBounceProjectionLines",
             "GetProtectiveStopLossTicks")
    integration = integration.replace("    // PRODUCTION_METHODS", "\n".join(
        method(signal, name) for name in names))
    harness = harness.replace("        new DisplayFixture().Check();",
        "        new DisplayFixture().Check();\n        RangeEMA24SignalTests.Run();")
    harness += "\n" + integration
    csc = Path("/mnt/c/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe")
    windows = not shutil.which("mcs") and csc.exists()
    if not windows and not (shutil.which("mcs") and shutil.which("mono")):
        raise SystemExit("Install Mono or run under WSL with the .NET Framework compiler.")
    with tempfile.TemporaryDirectory(prefix="range-24-bounce-", dir="/mnt/c/Windows/Temp" if windows else None) as folder:
        code, executable = Path(folder) / "Tests.cs", Path(folder) / "Tests.exe"
        code.write_text(harness)
        def win(path):
            return subprocess.check_output(["wslpath", "-w", str(path.resolve())], text=True).strip()
        if windows:
            subprocess.run([str(csc), "/nologo", "/out:" + win(executable), win(code)], check=True)
            subprocess.run([str(executable)], check=True)
        else:
            subprocess.run(["mcs", "-out:" + str(executable), str(code)], check=True)
            subprocess.run(["mono", str(executable)], check=True)
        if args.platform_dir:
            references = [args.platform_dir / name for name in ("PLTypes.dll", "PLStudiesProxy.dll", "PLCommon.dll", "PLBuiltInFunctions.dll")]
            if windows:
                command = [str(csc), "/nologo", "/target:library", "/r:System.Drawing.dll",
                           "/out:" + win(Path(folder) / "RangeEMA24Bounce.dll")]
                command += ["/r:" + win(path) for path in references] + [win(source_path)]
            else:
                command = ["mcs", "-target:library", "-r:System.Drawing",
                           "-out:" + str(Path(folder) / "RangeEMA24Bounce.dll")]
                command += ["-r:" + str(path) for path in references] + [str(source_path)]
            subprocess.run(command, check=True)
            print("Full indicator compiled against installed MultiCharts assemblies.")
            signal_references = references + [args.platform_dir / "ATCenterProxy.interop.dll"]
            if windows:
                command = [str(csc), "/nologo", "/target:library", "/r:System.Drawing.dll",
                           "/r:System.Windows.Forms.dll", "/out:" + win(Path(folder) / "RangeBarTrading.dll")]
                command += ["/r:" + win(path) for path in signal_references] + [win(ROOT / "RangeBarTrading.cs")]
            else:
                command = ["mcs", "-target:library", "-r:System.Drawing", "-r:System.Windows.Forms",
                           "-out:" + str(Path(folder) / "RangeBarTrading.dll")]
                command += ["-r:" + str(path) for path in signal_references] + [str(ROOT / "RangeBarTrading.cs")]
            subprocess.run(command, check=True)
            print("Full signal compiled against installed MultiCharts assemblies.")


if __name__ == "__main__":
    main()
