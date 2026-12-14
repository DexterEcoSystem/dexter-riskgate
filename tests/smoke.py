import concurrent.futures
import json
import os
from pathlib import Path
import socket
import subprocess
import sys
import tempfile
import time
import urllib.error
import urllib.request

dll = Path(sys.argv[1]).resolve()
helper = Path(__file__).resolve().parents[1] / "hermes/dexter-riskgate/check.py"
dotnet = os.environ.get("DOTNET_EXE", "dotnet")
with socket.socket() as sock:
    sock.bind(("127.0.0.1", 0))
    port = sock.getsockname()[1]

def call(route, data=None):
    req = urllib.request.Request(f"http://127.0.0.1:{port}/{route}",
           data=None if data is None else json.dumps(data).encode(),
           headers={"Content-Type": "application/json"})
    try:
        with urllib.request.urlopen(req, timeout=5) as response:
            return response.status, json.load(response)
    except urllib.error.HTTPError as response:
        return response.code, json.load(response)

def proposal(i, snapshot="fresh", **kwargs):
    return dict(dict(requestId=i, snapshotId=snapshot, symbol="BTCUSDT", side="long",
                     quantity=0.005, entry=60000, stop=59800), **kwargs)

with tempfile.TemporaryDirectory() as folder:
    journal = Path(folder) / "audit.jsonl"
    env = dict(os.environ, RISKGATE_PORT=str(port), RISKGATE_JOURNAL=str(journal),
               RISKGATE_REPLAY=str(dll.parent / "replay.json"))
    def start():
        process = subprocess.Popen([dotnet, str(dll)], env=env, cwd=folder,
                   stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
        for _ in range(100):
            if process.poll() is not None:
                raise RuntimeError(f"RiskGate process exited: {process.returncode}")
            try:
                if call("health")[1]["mode"] == "replay":
                    return process
            except OSError:
                pass
            time.sleep(0.05)
        process.kill()
        process.wait()
        raise RuntimeError("RiskGate did not start.")
    def stop(process):
        process.terminate()
        process.wait(timeout=10)
    def assess(p, reason):
        status, result = call("v1/orders", p)
        assert status == 200, (status, result)
        d = result["decision"]
        assert (d["outcome"], d["reason"]) == (("pass" if reason == "checks_passed" else "reject"), reason), d
        assert d["mode"] == "replay" and len(d["replaySha256"]) == 64
        if d["outcome"] == "pass":
            receipt = result["exchangeReceipt"]
            assert receipt["venue"] == "replay-exchange" and receipt["status"] == "simulated_submission"
            assert len(receipt["submissionId"]) == 32
        else:
            assert result["exchangeReceipt"] is None
        return result

    process = start()
    try:
        base = f"http://127.0.0.1:{port}"
        with urllib.request.urlopen(base + "/", timeout=5) as page:
            assert "frame-ancestors 'none'" in page.headers["Content-Security-Policy"]
            assert "Dexter RiskGate" in page.read().decode()
        for asset, media in [("/dashboard.js", "javascript"), ("/dashboard.css", "text/css")]:
            with urllib.request.urlopen(base + asset, timeout=5) as response:
                assert media in response.headers["Content-Type"]
                assert len(response.read()) > 100
        assert call("v1/dashboard")[1]["total"] == 0
        first = assess(proposal("same"), "checks_passed")
        assert first["decision"]["notional"] == 300
        assert first["decision"]["stopDistanceRisk"] == 1
        assert not first["duplicate"]
        repeat = assess(proposal("same"), "checks_passed")
        assert repeat["duplicate"] and repeat["exchangeReceipt"] == first["exchangeReceipt"]
        assert call("v1/orders", proposal("same", stop=59700))[0] == 409
        assess(proposal("gone", "wall-removed"), "liquidity_removed")
        assess(proposal("late", "stale"), "stale_snapshot")
        assess(proposal("future", "future"), "future_snapshot")
        assess(proposal("unknown", "missing"), "snapshot_not_found")
        assess(proposal("different-symbol", symbol="ETHUSDT"), "symbol_mismatch")
        assess(proposal("wrong-stop", stop=60100), "invalid_stop")
        assess(proposal("short", side="short", stop=60200), "checks_passed")
        assess(proposal("too-big", quantity=0.1), "notional_limit")
        assess(proposal("too-risky", stop=58000), "risk_limit")
        assess(proposal("negative", quantity=-0.1), "invalid_proposal")
        assert call("v1/orders", proposal("../wrong"))[0] == 400
        with concurrent.futures.ThreadPoolExecutor(max_workers=8) as pool:
            copies = list(pool.map(lambda _: assess(proposal("parallel"), "checks_passed"), range(16)))
        assert sum(not x["duplicate"] for x in copies) == 1
        assert len({x["exchangeReceipt"]["submissionId"] for x in copies}) == 1
        cmd = [sys.executable, str(helper), "wall-removed", "--request-id", "via-helper"]
        out = subprocess.check_output(cmd, env=env)
        assert json.loads(out)["decision"]["reason"] == "liquidity_removed"
        view = call("v1/dashboard")[1]
        assert (view["journalAvailable"], view["total"], view["passed"], view["rejected"]) == (True, 13, 3, 10)
        assert view["recent"][0]["proposal"]["requestId"] == "via-helper"
        assert view["recent"][-1]["proposal"]["requestId"] == "same"
    finally:
        stop(process)

    lines = journal.read_text().splitlines()
    assert len(lines) == 13, len(lines)
    assert any(json.loads(line)["proposal"]["requestId"] == "same" for line in lines)
    assert sum(json.loads(line)["exchangeReceipt"] is not None for line in lines) == 3
    process = start()
    try:
        assert call("v1/dashboard")[1]["total"] == 13
        repeat = assess(proposal("same"), "checks_passed")
        assert repeat["duplicate"] and repeat["exchangeReceipt"] == first["exchangeReceipt"]
        assert call("v1/orders", proposal("same", stop=59900))[0] == 409
    finally:
        stop(process)
    assert journal.read_text().splitlines() == lines
    with journal.open("a") as f:
        f.write('{"partial":')
    assert subprocess.run([dotnet, str(dll)], cwd=folder, env=env,
        stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL, timeout=10).returncode != 0

print("PASS: connector, simulator receives only passing orders, HTTP decisions, replay checks, limits, concurrency, idempotency, helper, restart, torn journal")
