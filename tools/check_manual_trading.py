#!/usr/bin/env python3
"""Test ManualTrading range exits, annotations, and trade exports."""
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
    signal = (ROOT / "RangeBarTrading.cs").read_text()
    harness = (ROOT / "tests/ManualTradingExitTests.cs").read_text()
    manual_names = ("ConfigureTradeExits", "ProcessCompletedBar", "ProcessPartialBar",
                    "ProcessBarSnapshot", "ProcessPrice", "ExitQuote", "UpdateProtectiveStop", "ReadCurrentBar",
                    "TradeDollars", "NetProfitDollars", "BuildTradeMarks", "DollarText", "GetDailyNet", "GetDailyNetAtEntry", "GetSessionDate",
                    "InferRangeTicks", "TryFindClickedBar", "HandleClick", "DeleteTradeAtEntryBar", "QueueClickArrowCleanup",
                    "CloseTrade", "TallyAndLabel",
                    "ExportTrades", "BuildTradeCsv", "CsvText", "FinishTradeExport", "ResetTrades", "ClearChartDrawings",
                    "IsSessionNavigatorDayBreak", "IsDrawingAnchoredToBar", "IsAnchorOnBar")
    source = manual.replace("TradeMark[] BuildTradeMarks", "TradeMarkArray BuildTradeMarks")
    methods = "\n".join(method(source, name).replace("TradeMarkArray BuildTradeMarks", "TradeMark[] BuildTradeMarks") for name in manual_names)
    methods += "\n" + method(manual.replace("protected override void CalcBar", "private void CalcBar"), "CalcBar")
    harness = harness.replace("    // MANUAL_METHODS", methods)
    spread_constant = next(line for line in signal.splitlines() if "const int SpreadAllowanceTicks" in line)
    assert spread_constant.strip() in manual, "Simulator and live strategy spread allowances differ"
    harness = harness.replace("    // SPREAD_CONSTANT", spread_constant)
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
            subprocess.run([str(csc), "/nologo", "/r:System.Drawing.dll", "/r:System.Windows.Forms.dll",
                            "/out:" + win(executable), win(code)], check=True)
            subprocess.run([str(executable)], check=True)
        elif shutil.which("mcs") and shutil.which("mono"):
            subprocess.run(["mcs", "-r:System.Drawing", "-r:System.Windows.Forms", "-out:" + str(executable), str(code)], check=True)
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
