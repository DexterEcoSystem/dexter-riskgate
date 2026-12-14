import datetime as dt, json, os, socket, subprocess, sys, tempfile, time, urllib.request
from pathlib import Path

dll=Path(sys.argv[1]).resolve()
with socket.socket() as s:
    s.bind(('127.0.0.1',0)); port=s.getsockname()[1]
base=f'http://127.0.0.1:{port}'
counter=0
token='c1'*32
with tempfile.TemporaryDirectory() as td:
    pth=Path(td)/'policy.json'
    key=Path(td)/'operator.key'
    key.write_text(token)
    def config(checks=None, **main):
        a={'requireEntryApproval':True,'maxPositions':10,'maxLeverage':2}
        a.update(checks or {})
        p=dict(maxNotional=5000,maxStopDistanceRisk=50,maxSnapshotAgeSeconds=3,requireLiquidity=True,advanced=a)
        p.update(main)
        tmp=pth.with_suffix('.tmp'); tmp.write_text(json.dumps(p),encoding='utf-8'); os.replace(tmp,pth)
    def call(path, data=None, op=False):
        h={'Content-Type':'application/json'}
        if op: h['X-RiskGate-Operator']=token if op is True else op
        req=urllib.request.Request(base+path,data=None if data is None else json.dumps(data).encode(),headers=h)
        with urllib.request.urlopen(req,timeout=5) as res: return json.load(res)
    def action(expected='checks_passed',op=True,**kw):
        global counter
        counter+=1
        args=dict(requestId=f'a{counter}',snapshotId='fresh',symbol='BTCUSDT',side='long',quantity=.005,entry=60000,stop=59800,
            signalAtUtc=dt.datetime.now(dt.timezone.utc).isoformat())
        args.update(kw)
        res=call('/v1/orders',args,op)
        assert res['decision']['reason']==expected,res
        assert bool(res['exchangeReceipt'])==(expected=='checks_passed'),res
        return args['requestId'],res
    def view():return call('/v1/dashboard')
    env=dict(os.environ,RISKGATE_POLICY=str(pth),RISKGATE_JOURNAL=str(Path(td)/'audit.jsonl'),RISKGATE_OPERATOR=str(key),
             RISKGATE_PORT=str(port),RISKGATE_REPLAY=str(dll.parent/'replay.json'))
    def start():
        p=subprocess.Popen(['dotnet',str(dll)],env=env,cwd=td,stdout=subprocess.DEVNULL,stderr=subprocess.DEVNULL)
        for _ in range(80):
            if p.poll() is not None: raise RuntimeError('Startup failure')
            try:
                if call('/health')['policyAvailable']:return p
            except OSError:time.sleep(.07)
        p.kill();p.wait();raise RuntimeError('No healthy server')
    def stop(p):p.terminate();p.wait(timeout=10)
    config()
    process=start()
    try:
        action('approval_required',op=False)
        action('approval_required',op='00'*32)
        action('stale_signal',signalAtUtc='2000-01-01T00:00:00Z')
        action('stale_snapshot',snapshotId='stale')
        action('symbol_not_allowed',symbol='ETHUSDT')
        action('stop_required',stop=0)
        action('leverage_limit',leverage=3)
        config({'agentActions':'cancel'})
        action('action_not_allowed',op=False,action='open')
        config({'minStopPercent':1})
        action('stop_distance_limit')
        config({'feeBpsPerSide':10,'slippageBpsPerSide':5})
        plan,_=action(action='reserve')
        assert view()['reservedRisk']>1
        action('approval_required',op=False,action='fill',targetId=plan)
        action('pending_price_not_reached',action='fill',targetId=plan,snapshotId='high')
        action(action='fill',targetId=plan)
        action('wider_stop_not_allowed',action='amend-stop',targetId=plan,stop=59700)
        action(action='amend-stop',targetId=plan,stop=59900)
        action(action='close',targetId=plan)
        assert view()['holdings']==[]
        config({'maxTotalRisk':1.5,'maxPositions':2})
        pending,_=action(action='reserve')
        action('aggregate_risk_limit',action='reserve')
        assert len(view()['holdings'])==1
        action(op=False,action='cancel',targetId=pending,snapshotId='stale',signalAtUtc=None)
        assert view()['reservedRisk']==0
        config({'maxPositions':1})
        p1,_=action(action='reserve')
        action('position_count_limit',action='open')
        action(op=False,action='cancel',targetId=p1)
        config({'maxSymbolNotional':350})
        p2,_=action(action='reserve')
        action('symbol_position_limit')
        action(op=False,action='cancel',targetId=p2)
        config({'maxTotalRisk':.5,'breachBehavior':'resize'})
        p3,order=action(action='reserve')
        assert order['decision']['quantityAdjusted'] and order['decision']['effectiveQuantity']==.0025
        assert view()['reservedRisk']==.5
        action(op=False,action='cancel',targetId=p3)
        config()
        expired,_=action(action='reserve',signalAtUtc=(dt.datetime.now(dt.timezone.utc)-dt.timedelta(seconds=5)).isoformat())
        config({'signalMaxAgeSeconds':1})
        action('stale_signal',action='fill',targetId=expired)
        assert not view()['holdings']
        config({'dailyLossLimit':1,'countUnrealized':True})
        marked,_=action(snapshotId='high')
        action('daily_loss_limit')
        action(op=False,action='close',targetId=marked,snapshotId='high')
        config({'dailyLossLimit':1,'countUnrealized':False})
        e1,_=action()
        e2,_=action()
        action(op=False,action='close',targetId=e1,snapshotId='low')
        action('daily_loss_limit')
        action(op=False,action='reduce',targetId=e2,quantity=.002,snapshotId='fresh')
        assert view()['holdings'][0]['quantity']==.003
    finally:stop(process)
    process=start()
    try:
        assert view()['holdings'][0]['quantity']==.003 and view()['reservedRisk']>0
        action('daily_loss_limit')
        action(op=False,action='close',targetId=e2,snapshotId='fresh')
        config({'dailyLossLimit':1,'breachBehavior':'block'})
        action('daily_loss_limit')
        action('entry_locked')
        config()
        action('entry_locked')
    finally:stop(process)
print('PASS: replay portfolio, approve, permissions, stops, quote/signal freshness, resize, reserves, limits, drawdown, exits, restart')

