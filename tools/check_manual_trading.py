#!/usr/bin/env python3
"""Test range-based ManualTrading stops, Renko-style exit mechanics, and annotations."""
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
    manual = (ROOT / "ManualTrading.cs").read_text()
    renko = (ROOT / "RenkoManualTrading.cs").read_text()
    signal = (ROOT / "RangeBarTrading.cs").read_text()
    harness = (ROOT / "tests/ManualTradingExitTests.cs").read_text()
    manual_names = ("ConfigureTradeExits", "IsOpposingColorClose", "IsProfitableOpposingColorClose", "ProcessCompletedBar", "ProcessPartialBar",
                    "StopReached", "TargetReached", "StopTouched", "TargetTouched", "StopFill", "ReadCurrentBar",
                    "TradeDollars", "BuildTradeMarks", "DollarText", "GetDailyNet", "GetDailyNetAtEntry", "GetSessionDate",
                    "InferRangeTicks", "TryFindClickedBar")
    source = manual.replace("TradeMark[] BuildTradeMarks", "TradeMarkArray BuildTradeMarks")
    methods = "\n".join(method(source, name).replace("TradeMarkArray BuildTradeMarks", "TradeMark[] BuildTradeMarks") for name in manual_names)
    methods += "\n" + method(manual.replace("protected override void CalcBar", "private void CalcBar"), "CalcBar")
    harness = harness.replace("    // MANUAL_METHODS", methods)
    signal_methods = "\n".join(method(signal, name).replace("private static bool", "public static bool")
                               for name in ("IsOpposingColorClose", "IsProfitableOpposingColorClose"))
    harness = harness.replace("    // SIGNAL_METHODS", signal_methods)
    harness = harness.replace("    // RENKO_METHODS", "\n".join(method(renko, name) for name in
        ("ProcessBar", "Finish", "StopReached", "EntryTailStop", "TargetReached")))
    renderer = manual[manual.index("        private sealed class TradeDrawer"):manual.rfind("\n    }\n}")]
    harness = harness.replace("    // PRODUCTION_RENDERER", renderer)
    csc = Path("/mnt/c/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe")
    windows = not shutil.which("mcs") and csc.exists()
    with tempfile.TemporaryDirectory(prefix="manual-exit-check-", dir="/mnt/c/Windows/Temp" if windows else None) as folder:
        code, executable = Path(folder) / "Tests.cs", Path(folder) / "Tests.exe"
        code.write_text(harness)
        if windows:
            def win(p):
                return subprocess.check_output(["wslpath", "-w", str(p)], text=True).strip()
            subprocess.run([str(csc), "/nologo", "/r:System.Drawing.dll", "/out:" + win(executable), win(code)], check=True)
            subprocess.run([str(executable)], check=True)
        elif shutil.which("mcs") and shutil.which("mono"):
            subprocess.run(["mcs", "-r:System.Drawing", "-out:" + str(executable), str(code)], check=True)
            subprocess.run(["mono", str(executable)], check=True)
        else:
            raise SystemExit("Install Mono or run under WSL with the .NET Framework compiler.")
        if args.platform_dir:
            references = [args.platform_dir / name for name in ("PLTypes.dll", "PLStudiesProxy.dll", "PLCommon.dll")]
            if windows:
                command = [str(csc), "/nologo", "/target:library", "/r:System.Drawing.dll", "/r:System.Windows.Forms.dll",
                           "/out:" + win(Path(folder) / "ManualTrading.dll")]
                command += ["/r:" + win(path) for path in references] + [win(ROOT / "ManualTrading.cs")]
            else:
                command = ["mcs", "-target:library", "-r:System.Drawing", "-r:System.Windows.Forms",
                           "-out:" + str(Path(folder) / "ManualTrading.dll")]
                command += ["-r:" + str(path) for path in references] + [str(ROOT / "ManualTrading.cs")]
            subprocess.run(command, check=True)
            print("Full ManualTrading indicator compiled against installed MultiCharts assemblies.")



if __name__ == "__main__":
    main()
