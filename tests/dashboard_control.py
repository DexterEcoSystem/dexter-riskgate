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

    config({'maxTotalRisk':10,'feeBpsPerSide':10,'dailyLossLimit':9,'countUnrealized':True})
    process=start()
    try:
        catalog=call('/v1/replay')
        assert catalog['mode']=='replay' and len(catalog['sha256'])==64
        cases={x['id']:x for x in catalog['snapshots']}
        assert cases['fresh']['liquidityIntact'] is True and cases['wall-removed']['liquidityIntact'] is False
        assert cases['fresh']['symbol']=='BTCUSDT' and cases['fresh']['mark']==60000
        assert view()['total']==0 and not view()['holdings']  # catalog is read-only
        _,waiting=action('approval_required',op=False,snapshotId='fresh',requestId='hermes-sim-test')
        assert waiting['requestId']=='hermes-sim-test' and waiting['exchangeReceipt'] is None
        assert not view()['holdings']  # simulator never receives an operator credential
        assert next(x for x in view()['risk']['books'] if x['symbol']=='BTCUSDT')=={'symbol':'BTCUSDT','ageSeconds':0,'limitSeconds':3,'fresh':True}
        _,stale=action('stale_snapshot',snapshotId='stale')
        assert stale['decision']['checks'][-1]['actual']==15
        assert stale['decision']['checks'][-1]['limit']==3
        _,wall=action('liquidity_removed',snapshotId='wall-removed')
        assert wall['decision']['checks'][-1]['rule']=='liquidity' and not wall['decision']['checks'][-1]['passed']
        opened,_=action()
        pending,_=action(action='reserve')
        overview=view()['risk']
        assert overview['positionRisk']>0 and overview['positionRisk']==overview['pendingRisk']
        assert overview['dailyPnl']==-.6
        for command in ['pause-entries','resume-entries','flatten-portfolio']:
            for op in [False,'00'*32]:
                try:call('/v1/orders',{'requestId':'denied-'+command,'action':command},op)
                except urllib.error.HTTPError as ex:assert ex.code==403
                else:raise AssertionError('Missing operator authorization')
        pause=dict(requestId='pause',action='pause-entries')
        assert call('/v1/orders',pause,True)['decision']['reason']=='entries_paused'
        assert len(view()['holdings'])==2
        action('operator_paused')
        action('operator_paused',op=False)
        action('operator_paused',action='fill',targetId=pending)
        action(action='reduce',targetId=opened,quantity=.001,op=False)
    finally:stop(process)
    process=start()
    try:
        assert view()['risk']['entriesPaused']
        assert call('/v1/orders',pause,True)['duplicate']
        assert call('/v1/orders',{'requestId':'resume','action':'resume-entries'},True)['decision']['reason']=='entries_resumed'
        assert not view()['risk']['entriesPaused']
        closeall=dict(requestId='flatten',action='flatten-portfolio')
        assert call('/v1/orders',closeall,True)['decision']['reason']=='portfolio_flattened'
        v=view()
        assert v['risk']['entriesPaused'] and not v['holdings'] and v['reservedRisk']==0
        assert v['risk']['dailyPnl']==-.6
        assert call('/v1/orders',closeall,True)['duplicate']
    finally:stop(process)
    process=start()
    try:
        v=view()
        assert v['risk']['entriesPaused'] and not v['holdings'] and v['risk']['dailyPnl']==-.6
    finally:stop(process)
print('Dashboard, checks, operator authorization, pause, reduction, flatten and restart PASS')
