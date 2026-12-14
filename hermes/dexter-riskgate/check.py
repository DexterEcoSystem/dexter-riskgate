import argparse
from datetime import datetime, timezone
import json
import os
import sys
import urllib.error
import urllib.request
import uuid

parser = argparse.ArgumentParser(description="Call the local Dexter RiskGate replay API.")
parser.add_argument("scenario", choices=("fresh", "wall-removed", "stale", "future"))
parser.add_argument("--request-id")
parser.add_argument("--signal-at", help="For a retry use the same ISO 8601 signal timestamp as the original request.")
args = parser.parse_args()
try:
    port = int(os.environ.get("RISKGATE_PORT", "5077"))
    if not 1024 <= port <= 65535:
        raise ValueError("Invalid local port.")
    payload = dict(requestId=args.request_id or uuid.uuid4().hex, snapshotId=args.scenario,
                   symbol="BTCUSDT", side="long", quantity=0.005, entry=60000, stop=59800, signalAtUtc=args.signal_at or datetime.now(timezone.utc).isoformat())
    request = urllib.request.Request(f"http://127.0.0.1:{port}/v1/orders",
                    data=json.dumps(payload).encode(), headers={"Content-Type": "application/json"})
    opener = urllib.request.build_opener(urllib.request.ProxyHandler({}))
    with opener.open(request, timeout=4) as response:
        result = json.load(response)
    if result["decision"]["mode"] != "replay":
        raise ValueError("Unexpected decision mode.")
    print(json.dumps(result, ensure_ascii=False))
except (OSError, KeyError, ValueError) as exc:
    print(f"No replay decision: {exc}", file=sys.stderr)
    sys.exit(2)
