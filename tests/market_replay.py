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
        initial=view()
        catalog=call('/v1/replay')
        rows=catalog['snapshots']
        symbols={r['symbol'] for r in rows}
        assert symbols=={'BTCUSDT','BTCUSDC','BCHUSDT','DOGEUSDT','ETHUSDT','ETHUSDC','BNBUSDT','XRPUSDT'}
        assert len(rows)==34 and len({x['id'] for x in rows})==34
        for row in rows:
            market=call('/v1/replay/market/'+row['id'])
            assert market['mode']=='replay' and market['synthetic']
            assert market['symbol']==row['symbol'] and market['mark']==row['mark']
            assert market['liquidityIntact']==row['liquidityIntact']
            assert len(market['candles'])==96 and market['candles'][-1]['close']==market['last']
            assert all(c['low']<=min(c['open'],c['close'])<=max(c['open'],c['close'])<=c['high'] and c['volume']>0 for c in market['candles'])
            assert len(market['asks'])==len(market['bids'])==8 and len(market['trades'])==12
            assert market['asks'][0]['price']>market['bids'][0]['price'] and market['spread']>0
            assert any(x['wall'] for x in market['bids'])==row['liquidityIntact']
            assert market['trades'][0]['price']==market['last']
        assert call('/v1/replay/market/btcusdc-fresh')['quote']=='USDC'
        assert call('/v1/replay/market/ethusdt-stale')['ageSeconds']==15
        assert call('/v1/replay/market/xrpusdt-future')['ageSeconds']==-1
        try: call('/v1/replay/market/not-present')
        except urllib.error.HTTPError as err: assert err.code==404
        else: raise AssertionError('Unknown snapshot was returned')
        assert view()['total']==initial['total'] and view()['holdings']==initial['holdings']
    finally: stop(process)
print('PASS: 8 markets, 34 snapshots, consistent OHLC/book/tape/age, read only')
