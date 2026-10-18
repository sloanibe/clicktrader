#!/usr/bin/env python3
"""Exercise RenkoManualTrading production setup, stop, replay and exit rules."""
from pathlib import Path
import shutil
import subprocess
import tempfile
from check_four_tick_pinbar import method
ROOT = Path(__file__).resolve().parents[1]

def main():
    source = (ROOT / "RenkoManualTrading.cs").read_text()
    harness = (ROOT / "tests/RenkoManualTradingTests.cs").read_text()
    names = ("IsLowerTailSetup", "UpdateOpenTrades", "ProcessBar", "Finish", "StopReached", "GetDirection", "IsTailSetup", "TryFindClickedBar", "ArrowTip", "DrawArrow", "RemoveTradeAt", "TradeDollars", "BuildTradeMarks", "DollarText", "EntryTailStop", "GetTradeDay", "TargetReached", "GetOneBarDistance", "GetDailyRealizedAt", "RebuildTrades")
    harness = harness.replace("    // PRODUCTION_METHODS", "\n".join(method(source.replace("TradeMark[] BuildTradeMarks", "TradeMarkArray BuildTradeMarks"), name).replace("TradeMarkArray BuildTradeMarks", "TradeMark[] BuildTradeMarks") for name in names))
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

if __name__ == "__main__":
    main()
