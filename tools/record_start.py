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
import time

HERE = pathlib.Path(__file__).resolve().parent
EXE = pathlib.Path(os.environ.get("XIV_BRIDGE_MCP_EXE") or HERE.parent.parent / "XIV-Bridge" / "dist" / "mcp" / "xiv-bridge-mcp.exe")
OUT = HERE.parent / "bin" / "recordings"


def main() -> int:
    sys.stdout.reconfigure(encoding="utf-8")
    solo = "--solo" in sys.argv  # to try the script: also what you play alone
    numbers = [arg for arg in sys.argv[1:] if arg != "--solo"]
    minutes = float(numbers[0]) if numbers else 9
    bridge = subprocess.Popen([str(EXE)], stdin=subprocess.PIPE, stdout=subprocess.PIPE, encoding="utf-8")

    parts, done, errors, end = [], [], 0, time.time() + minutes * 60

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
        number = 1
        while len(done) < 2 and (left := end - time.time()) > 1:
            number += 1
            answer = ask(number, "tools/call", {"name": "xiv_exec", "arguments": {
                "file": str(HERE / "record-start.csx"), "args": {"minutes": left / 60, "solo": solo, "done": done}, "plugins": ["Plappy", "GrabbySlappy"],
                "read_only": True, "timeout_seconds": min(1800, int(left) + 30)}})
            result = answer.get("result", {})
            text = "\n".join(item.get("text", "") for item in result.get("content", []))
            if result.get("isError") or "error" in answer:
                # A plugin that is being loaded again isn't there for a moment.
                errors += 1
                if errors > 5:
                    print(text or answer)
                    break
                time.sleep(3)
                continue
            part = json.loads(text)["result"]
            errors, done = 0, part["done"]
            if part["text"]:
                parts.append(part["text"])
            if not part["reloaded"]:
                break
            print("Plappy or Slappy was loaded anew; recording goes on.", flush=True)
            time.sleep(3)
    finally:
        bridge.stdin.close()
        bridge.terminate()

    if not parts:
        print("No animation was asked for, so there is nothing to save.")
        return 1
    recording = "\n".join(parts)
    OUT.mkdir(parents=True, exist_ok=True)
    file = OUT / f"start-{datetime.datetime.now():%Y-%m-%d-%H%M%S}.txt"
    file.write_text(recording, encoding="utf-8")
    listing = False
    for line in recording.splitlines():
        listing = line.startswith("--- every change") or (listing and not line.startswith("==="))
        if not listing:
            print(line)
    if len(done) < 2:
        print("\nOnly one of the two cases got as far as starting.")
    print(f"\nSaved: {file}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
