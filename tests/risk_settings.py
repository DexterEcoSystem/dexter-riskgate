import json, os, socket, subprocess, sys, tempfile, time
from pathlib import Path
import urllib.request

dll=Path(sys.argv[1]).resolve()
with socket.socket() as s:
    s.bind(('127.0.0.1',0)); port=s.getsockname()[1]
base=f'http://127.0.0.1:{port}'
with tempfile.TemporaryDirectory() as td:
    path=Path(td)/'policy.json'
    def write(**changes):
        data=dict(maxNotional=500,maxStopDistanceRisk=5,maxSnapshotAgeSeconds=3,requireLiquidity=True)
        data.update(changes)
        tmp=path.with_suffix('.tmp')
        tmp.write_text(json.dumps(data),encoding='utf-8')
        os.replace(tmp,path)
    def call(route, payload=None):
        raw=None if payload is None else json.dumps(payload).encode()
        req=urllib.request.Request(base+route,data=raw,headers={'Content-Type':'application/json'})
        with urllib.request.urlopen(req,timeout=3) as res: return json.load(res)
    def send(i,snapshot,expected):
        result=call('/v1/orders',dict(requestId=i,snapshotId=snapshot,symbol='BTCUSDT',side='long',quantity=.005,entry=60000,stop=59800))
        assert result['decision']['reason']==expected,result
        assert (result['exchangeReceipt'] is not None)==(expected=='checks_passed'),result
        return result
    write()
    env=dict(os.environ,RISKGATE_POLICY=str(path),RISKGATE_JOURNAL=str(Path(td)/'audit.jsonl'),
             RISKGATE_PORT=str(port),RISKGATE_REPLAY=str(dll.parent/'replay.json'))
    p=subprocess.Popen(['dotnet',str(dll)],env=env,cwd=td,stdout=subprocess.DEVNULL,stderr=subprocess.DEVNULL)
    try:
        for _ in range(60):
            if p.poll() is not None: raise RuntimeError('Connector stopped before readiness')
            try:
                if call('/health')['policyAvailable']: break
            except OSError: time.sleep(.08)
        else: raise RuntimeError('Connector not ready')
        previous=send('a','fresh','checks_passed')
        write(maxNotional=200)
        changed=send('b','fresh','notional_limit')
        assert changed['decision']['policyVersion']!=previous['decision']['policyVersion']
        duplicate=send('a','fresh','checks_passed')
        assert duplicate['duplicate'] and duplicate['exchangeReceipt']==previous['exchangeReceipt']
        write(maxStopDistanceRisk=.5); send('c','fresh','risk_limit')
        write(maxSnapshotAgeSeconds=15); send('d','stale','checks_passed')
        write(requireLiquidity=False); send('e','wall-removed','checks_passed')
        write(replayEquity=1000,maxRiskPerTradePercent=.05)
        limited=send('pct-block','fresh','risk_per_trade_limit')['decision']
        assert (limited['riskPercentOfEquity'],limited['maxRiskPerTradePercent'],limited['perTradeBudget'])==(.1,.05,.5),limited
        write(replayEquity=1000,maxRiskPerTradePercent=.1)
        at_cap=send('pct-at-cap','fresh','checks_passed')['decision']
        assert at_cap['riskPercentOfEquity']==at_cap['maxRiskPerTradePercent']
        write(replayEquity=1000,maxRiskPerTradePercent=1,maxStopDistanceRisk=.5)
        send('pct-money-still-applies','fresh','risk_limit')
        write(replayEquity=1000)
        send('pct-incomplete','fresh','policy_unavailable')
        path.write_text('{"bad":true}',encoding='utf-8')
        assert not call('/health')['policyAvailable']
        send('f','fresh','policy_unavailable')
        path.rename(path.with_suffix('.bad'))
        send('g','fresh','policy_unavailable')
        write()
        assert call('/health')['policyAvailable']
        send('h','wall-removed','liquidity_removed')
    finally:
        p.terminate(); p.wait(timeout=10)
print('PASS: hot policy changes, previous decisions unchanged, invalid or missing policy blocks submission')

