"""Synthetic loopback benchmark of cold, cached and simultaneous three-match plans."""
import argparse
from concurrent.futures import ThreadPoolExecutor
import json
from pathlib import Path
import platform
import statistics
import sys
from tempfile import TemporaryDirectory
import threading
import time
import urllib.request

ROOT=Path(__file__).resolve().parents[1]
sys.path[:0]=[str(ROOT),str(ROOT/'tests')]
from football_fixtures import football_dataset
from fixtures import player
from fm_app.server import create_app_server


def main():
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--output',type=Path,default=ROOT/'build/performance/planning')
    args=parser.parse_args();args.output.mkdir(parents=True,exist_ok=True)
    data=football_dataset()
    data['players'] += [dict(player(1000+i,p),condition=96,sharpness=92) for i,p in enumerate(('dl','dr','aml','amr'))]
    with TemporaryDirectory(prefix='fmhub-planning-') as folder:
        server=create_app_server(port=0,storage=Path(folder)/'imports',enable_watcher=False)
        server.state.dataset=data
        thread=threading.Thread(target=server.serve_forever,daemon=True);thread.start()
        body={'dataset_id':data['id'],'career_id':data['career_id'],'formation':'433','count':3,
              'max_starts':2,'include_youth':True,'youth_starts':2}
        raw=json.dumps(body).encode();url=f'http://127.0.0.1:{server.server_port}/api/matchday'
        def request():
            start=time.perf_counter()
            req=urllib.request.Request(url,data=raw,headers={'Content-Type':'application/json','X-FM-App':'1'})
            with urllib.request.urlopen(req,timeout=45) as response: result=json.load(response)
            assert len(result['games'])==3
            assert all(p['starts']<=2 for p in result['participation'])
            return (time.perf_counter()-start)*1000,result
        rounds=[]
        try:
            request() # Warm Python/native imports independently.
            for n in range(3):
                server.state.dataset=data
                before=server.state.planning_cache.snapshot()['computations']
                cold,result=request();warm=[]
                for _ in range(7):
                    ms,again=request();assert again==result;warm.append(ms)
                assert server.state.planning_cache.snapshot()['computations']-before==1
                server.state.dataset=data
                before=server.state.planning_cache.snapshot();barrier=threading.Barrier(6)
                def burst():barrier.wait(timeout=15);return request()
                with ThreadPoolExecutor(max_workers=6) as pool: simultaneous=list(pool.map(lambda _:burst(),range(6)))
                after=server.state.planning_cache.snapshot()
                assert all(r[1]==simultaneous[0][1] for r in simultaneous)
                assert after['computations']-before['computations']==1
                rounds.append({'round':n+1,'cold_http_ms':cold,'cached_http_ms':warm,
                               'cached_median_ms':statistics.median(warm),'burst_requests':6,
                               'burst_computations':after['computations']-before['computations'],
                               'burst_shared':after['shared']-before['shared'],
                               'retained_entries':after['entries'],'retained_key_and_result_bytes':after['bytes']})
            warm_all=sorted(v for r in rounds for v in r['cached_http_ms'])
            cold_all=sorted(r['cold_http_ms'] for r in rounds)
            report={'synthetic_only':True,'python':platform.python_version(),'rounds':rounds,
                    'cold_median_ms':statistics.median(cold_all),
                    'cold_p95_ms':cold_all[min(len(cold_all)-1,int(len(cold_all)*0.95))],
                    'cached_median_ms':statistics.median(warm_all),
                    'cached_p95_ms':warm_all[min(len(warm_all)-1,int(len(warm_all)*0.95))],
                    'cache_limits':{'entries':32,'serialized_bytes':4*1024*1024,'distinct_in_flight':4},
                    'scope':'Same three-match constraints and snapshot; includes loopback HTTP, excludes save extraction/startup. Cold resets result cache, not OS/import caches.'}
            (args.output/'planning-cache-benchmark.json').write_text(json.dumps(report,indent=2)+'\n',encoding='utf-8')
            print(json.dumps(report))
        finally:
            server.shutdown();server.state.close();server.server_close();thread.join(10)


if __name__=='__main__':main()
