"""Records how a shared animation gets going, on this PC, for both cases: you ask, and your partner asks.

    python record_start.py [minutes]        (default 9)

Needs the game with Plappy, Slappy & Grabby and XIV Bridge (/bridge on). It only reads. Runs until one of each has started and ended, or the
minutes are up, then prints the summary and saves everything under bin/recordings, which git ignores. People are "you" and "partner 1".
"""
import datetime
import json
import os
import pathlib
import subprocess
import sys

HERE = pathlib.Path(__file__).resolve().parent
EXE = pathlib.Path(os.environ.get("XIV_BRIDGE_MCP_EXE") or HERE.parent.parent / "XIV-Bridge" / "dist" / "mcp" / "xiv-bridge-mcp.exe")
OUT = HERE.parent / "bin" / "recordings"


def main() -> int:
    sys.stdout.reconfigure(encoding="utf-8")
    solo = "--solo" in sys.argv  # to try the script: also what you play alone
    numbers = [arg for arg in sys.argv[1:] if arg != "--solo"]
    minutes = float(numbers[0]) if numbers else 9
    bridge = subprocess.Popen([str(EXE)], stdin=subprocess.PIPE, stdout=subprocess.PIPE, encoding="utf-8")

    def ask(number, method, params):
        bridge.stdin.write(json.dumps({"jsonrpc": "2.0", "id": number, "method": method, "params": params}) + "\n")
        bridge.stdin.flush()
        for line in bridge.stdout:
            answer = json.loads(line) if line.strip() else {}
            if answer.get("id") == number:
                return answer
        raise SystemExit("XIV Bridge closed without an answer.")

    try:
        ask(1, "initialize", {"protocolVersion": "2025-06-18", "capabilities": {}, "clientInfo": {"name": "plappy-record", "version": "1"}})
        print(f"Recording for up to {minutes:g} minutes. Leave this open.\n"
              "  1. Ask your partner for an animation, let it run until you both look right, then stop it.\n"
              "  2. Have your partner ask you, and do the same.\n", flush=True)
        answer = ask(2, "tools/call", {"name": "xiv_exec", "arguments": {
            "file": str(HERE / "record-start.csx"), "args": {"minutes": minutes, "solo": solo}, "plugins": ["Plappy", "GrabbySlappy"],
            "read_only": True, "timeout_seconds": min(1800, int(minutes * 60) + 30)}})
    finally:
        bridge.stdin.close()
        bridge.terminate()

    result = answer.get("result", {})
    text = "\n".join(item.get("text", "") for item in result.get("content", []))
    if result.get("isError") or "error" in answer:
        print(text or answer)
        return 1
    recording = json.loads(text)["result"]
    if not recording["recorded"]:
        print("No animation was asked for, so there is nothing to save.")
        return 1
    OUT.mkdir(parents=True, exist_ok=True)
    file = OUT / f"start-{datetime.datetime.now():%Y-%m-%d-%H%M%S}.txt"
    file.write_text(recording["text"], encoding="utf-8")
    listing = False
    for line in recording["text"].splitlines():
        listing = line.startswith("--- every change") or (listing and not line.startswith("==="))
        if not listing:
            print(line)
    if not recording["both"]:
        print("\nOnly one of the two cases got as far as starting.")
    print(f"\nSaved: {file}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
