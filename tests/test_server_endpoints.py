import json
from pathlib import Path
from tempfile import TemporaryDirectory
import threading
import unittest
import urllib.request
import urllib.error
from unittest.mock import patch
from fm_app.server import create_app_server
from fm_app.contracts import cache_key
from fixtures import dataset, fake_save


class ServerEndpointsTest(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.temp=TemporaryDirectory();root=Path(cls.temp.name)
        cls.server=create_app_server(port=0,storage=root/'imports',config_file=root/'sync.json',start_watcher=False)
        cls.server.state.dataset=dataset();cls.data=cls.server.state.dataset
        cls.server.watcher.configure(folder=str(root/'games'),enabled=False)
        cls.thread=threading.Thread(target=cls.server.serve_forever,daemon=True);cls.thread.start()
        cls.base=f'http://127.0.0.1:{cls.server.server_port}'

    @classmethod
    def tearDownClass(cls):
        cls.server.watcher.stop();cls.server.shutdown();cls.server.state.close();cls.server.server_close();cls.thread.join(3);cls.temp.cleanup()

    def request(self,path,body=None,headers=None,method=None):
        raw=None if body is None else json.dumps(body).encode()
        req=urllib.request.Request(self.base+path,data=raw,headers={'Content-Type':'application/json','X-FM-App':'1',**(headers or {})},method=method)
        try:
            with urllib.request.urlopen(req,timeout=30) as response:
                result=response.read();return response.status,result,response.headers
        except urllib.error.HTTPError as error:
            try:
                return error.code,error.read(),error.headers
            finally:
                error.close()

    def payload(self,**kwargs):return {'dataset_id':self.data['id'],**kwargs}

    def test_scout_tools_http_scope_and_source_validation(self):
        body={'career_id':self.server.state.dataset['career_id']}
        self.assertEqual(self.request('/api/staff',{**body,'source':'csv'})[0],200)
        self.assertEqual(self.request('/api/staff',{**body,'career_id':'wrong'})[0],409)
        self.assertEqual(self.request('/api/staff',{**body,'source':'unknown'})[0],400)
        self.assertEqual(self.request('/api/live/view',{'age_max':40,'max_wage':0})[0],200)
        self.assertEqual(self.request('/api/live/start',{'db':'bad'})[0],400)
        request=urllib.request.Request(f'http://127.0.0.1:{self.server.server_port}/api/live/start',data=b'{"db":"both"}',headers={'Content-Type':'application/json','Origin':'https://outside.invalid','X-FM-App':'1'})
        with self.assertRaises(urllib.error.HTTPError) as rejected:urllib.request.urlopen(request)
        self.assertEqual(rejected.exception.code,403)
        rejected.exception.close()

    def test_static_modules_served_and_paths_contained(self):
        for path in ('/','/modulos/app.js','/modulos/api.js','/modulos/views.js','/modulos/session.js','/estilos/style.css','/favicon.ico','/recursos/fmhub.ico','/recursos/fmhub.png','/modulos/icons.js','/estilos/icons.css','/fluent/sprite.svg','/fluent/LICENSE.txt'):
            with self.subTest(path=path):self.assertEqual(self.request(path)[0],200)
        status, sprite, headers = self.request('/fluent/sprite.svg')
        self.assertEqual(status, 200)
        self.assertIn('image/svg+xml', headers.get('Content-Type', ''))
        self.assertIn(b'<symbol id="chartMultiple"', sprite)
        self.assertEqual(self.request('/%2e%2e/fm_app/server.py')[0],404)

    def test_planners_cache_results_but_replacement_snapshot_invalidates_them(self):
        from football_fixtures import football_dataset
        original=self.server.state.dataset
        try:
            self.server.state.dataset=football_dataset();data=self.server.state.dataset
            body={'dataset_id':data['id'],'career_id':data['career_id'],'formation':'433'}
            with patch('fm_app.server.plan_matches',return_value={'marker':'plan'}) as solve:
                self.assertEqual(self.request('/api/matchday',body)[0],200)
                self.assertEqual(self.request('/api/matchday',dict(reversed(list(body.items()))))[0],200)
                self.assertEqual(solve.call_count,1)
                self.assertEqual(self.request('/api/matchday',{**body,'required':[3]})[0],200)
                self.assertEqual(solve.call_count,2)
                self.server.state.dataset=dict(data)
                self.assertEqual(self.request('/api/matchday',body)[0],200)
                self.assertEqual(solve.call_count,3)
            with patch('fm_app.server.plan_recruitment',return_value={'marker':'market'}) as solve:
                for _ in range(2):self.assertEqual(self.request('/api/market/plan',{**body,'budget':2200})[0],200)
                self.assertEqual(solve.call_count,1)
        finally:self.server.state.dataset=original

    def test_solver_http_outcomes_and_timeout_retry_are_not_cached(self):
        from football_fixtures import football_dataset
        from fm_app.solver_support import SolverTimeout, SolverFailure
        original=self.server.state.dataset
        try:
            self.server.state.dataset=football_dataset();data=self.server.state.dataset
            body={'dataset_id':data['id'],'career_id':data['career_id']}
            with patch('fm_app.server.plan_matches',side_effect=[SolverTimeout(6),{'ok':True}]) as solve:
                status,raw,_=self.request('/api/matchday',body)
                self.assertEqual(status,408);self.assertEqual(json.loads(raw)['code'],'solver_timeout')
                self.assertEqual(self.request('/api/matchday',body)[0],200);self.assertEqual(solve.call_count,2)
            for code,http in [('solver_infeasible',400),('solver_model_invalid',500)]:
                self.server.state.dataset=dict(data)
                with patch('fm_app.server.plan_matches',side_effect=SolverFailure('Message',code,http,retryable=False)):
                    status,raw,_=self.request('/api/matchday',body)
                    self.assertEqual(status,http);self.assertEqual(json.loads(raw)['code'],code)
        finally:self.server.state.dataset=original

    def test_import_during_planning_does_not_block_status_or_publish_an_old_result(self):
        from football_fixtures import football_dataset
        from concurrent.futures import ThreadPoolExecutor
        original=self.server.state.dataset;started=threading.Event();release=threading.Event()
        try:
            self.server.state.dataset=football_dataset();data=self.server.state.dataset
            body={'dataset_id':data['id'],'career_id':data['career_id']}
            def solve(*args):started.set();release.wait(10);return {'old':True}
            with patch('fm_app.server.plan_matches',side_effect=solve),ThreadPoolExecutor(max_workers=1) as pool:
                pending=pool.submit(self.request,'/api/matchday',body)
                self.assertTrue(started.wait(10))
                try:
                    self.assertEqual(self.request('/api/status')[0],200)
                    self.server.state.dataset={**data,'id':'replacement'}
                finally:release.set()
                self.assertEqual(pending.result(10)[0],409)
            self.assertEqual(self.server.state.planning_cache.snapshot()['entries'],0)
        finally:release.set();self.server.state.dataset=original

    def test_timeout_for_a_replaced_snapshot_is_reported_as_stale(self):
        from football_fixtures import football_dataset
        from fm_app.solver_support import SolverTimeout
        original=self.server.state.dataset
        try:
            self.server.state.dataset=football_dataset();data=self.server.state.dataset
            def solve(*args):
                self.server.state.dataset={**data,'id':'new-save'}
                raise SolverTimeout(6)
            with patch('fm_app.server.plan_matches',side_effect=solve):
                status,body,_=self.request('/api/matchday',{'dataset_id':data['id'],'career_id':data['career_id']})
                self.assertEqual(status,409);self.assertNotIn('retry_time_limit_seconds',json.loads(body))
        finally:self.server.state.dataset=original

    def test_status_reports_identity_and_sync(self):
        status,body,_=self.request('/api/status');body=json.loads(body)
        self.assertEqual(status,200);self.assertEqual(body['application'],'Touchline')
        self.assertEqual(body['sync']['state'],'paused')

    def test_color_lookup_only_uses_current_club_and_rejects_stale_result(self):
        original=self.server.state.dataset
        body=self.payload(career_id=original['career_id'])
        self.assertEqual(self.request('/api/club-colors',{**body,'dataset_id':'old'})[0],409)
        with patch.object(self.server.state.club_colors,'lookup',return_value={'status':'not_found'}) as lookup:
            self.assertEqual(self.request('/api/club-colors',{**body,'club':'Injected club','url':'http://127.0.0.1'})[0],200)
            self.assertIs(lookup.call_args.args[0],original)
        def replace(data,force):
            with self.server.state.lock:self.server.state.dataset={**data,'id':'new-save'}
            return {'status':'found'}
        try:
            with patch.object(self.server.state.club_colors,'lookup',side_effect=replace):
                self.assertEqual(self.request('/api/club-colors',body)[0],409)
        finally:self.server.state.dataset=original

    def test_activation_is_local_and_invokes_window_callback(self):
        from unittest.mock import Mock
        activate=Mock();self.server.request_activate=activate
        try:
            self.assertTrue(json.loads(self.request('/api/activate',{})[1])['activated'])
            activate.assert_called_once()
            self.assertEqual(self.request('/api/activate',{},headers={'X-FM-App':'0'})[0],403)
        finally:self.server.request_activate=None

    def test_current_tactic_requires_current_dataset_and_confirmed_plan(self):
        self.assertEqual(self.request('/api/current-tactic',{'dataset_id':'old'})[0],409)
        self.assertEqual(self.request('/api/current-tactic',self.payload())[0],400)

    def test_tactic_refresh_is_bound_to_current_snapshot_and_reports_busy(self):
        self.assertEqual(self.request('/api/tactics/refresh',{'dataset_id':'old'})[0],409)
        with patch.object(self.server.state,'reimport_current',return_value='tactic-job') as refresh:
            status,body,_=self.request('/api/tactics/refresh',self.payload())
            self.assertEqual(status,202)
            self.assertEqual(json.loads(body)['job_id'],'tactic-job')
            refresh.assert_called_once_with(self.data['id'])
        with patch.object(self.server.state,'reimport_current',return_value=None):
            self.assertEqual(self.request('/api/tactics/refresh',self.payload())[0],409)

    def test_analysis_uses_precomputed_cache(self):
        marker={'style':'possession','cached':True}
        self.server.state.cache[cache_key(self.data['id'],'possession',0)]=marker
        with patch('fm_app.server.analyze',side_effect=AssertionError('must use cache')):
            status,body,_=self.request('/api/analyze',self.payload())
        self.assertEqual(status,200);self.assertTrue(json.loads(body)['cached'])
        self.server.state.cache.clear()

    def test_simulates_catalog_and_rejects_unknown_input(self):
        status,body,_=self.request('/api/simulate',self.payload(formation='352'))
        self.assertEqual(status,200);self.assertEqual(len(json.loads(body)['lineup']),11)
        for values in ({'formation':'bad'},{'style':'bad'},{'prompt':{}},{'excluded':[999999]},{'primary_slot':True},{'overrides':{'tempo':'invalid'}}):
            with self.subTest(values=values):self.assertEqual(self.request('/api/simulate',self.payload(**values))[0],400)
        self.assertEqual(self.request('/api/analyze',[])[0],400)
        self.assertEqual(self.request('/api/analyze',{'dataset_id':'old'})[0],409)

    def test_origin_and_application_header_are_enforced(self):
        self.assertEqual(self.request('/api/status',headers={'Origin':'https://other.example'})[0],403)
        self.assertEqual(self.request('/api/analyze',self.payload(),headers={'X-FM-App':'0'})[0],403)

    def test_preferences_and_retention_persist_in_temporary_storage(self):
        prefs={'career_id':self.data['career_id'],'primary_slot':0,'style':'wide','excluded':[],'labels':{'0':'Titulares'},'formation':'352'}
        self.assertEqual(self.request('/api/preferences',prefs)[0],200)
        self.assertEqual(json.loads(self.request('/api/preferences')[1])['style'],'wide')
        self.assertEqual(self.request('/api/retention',{'max_snapshots':3,'max_total_mb':1024})[0],200)
        self.assertEqual(self.request('/api/retention',{'max_snapshots':0,'max_total_mb':1})[0],400)

    def test_planning_is_persisted_and_bound_to_current_career(self):
        payload=self.payload(career_id=self.data['career_id'],action='record_snapshot')
        status,body,_=self.request('/api/planning',payload)
        self.assertEqual(status,200)
        self.assertEqual(len(json.loads(body)['history']),1)
        self.assertEqual(self.request('/api/planning',{**payload,'career_id':'other'})[0],409)
        status,body,_=self.request('/api/planning',{**payload,'action':'save_scenario','name':'Rotación','preferences':{'formation':'433'}})
        self.assertEqual(status,200)
        self.assertEqual(json.loads(body)['scenarios'][0]['name'],'Rotación')
        self.assertEqual(self.request('/api/compare',{**payload,'left':1,'right':2})[0],200)
        self.assertEqual(self.request('/api/compare',{**payload,'left':True,'right':2})[0],400)
        self.assertEqual(self.request('/api/compare',{**payload,'dataset_id':'old','left':1,'right':2})[0],409)

    def test_parallel_status_and_configuration_do_not_deadlock(self):
        from concurrent.futures import ThreadPoolExecutor
        with ThreadPoolExecutor(max_workers=4) as executor:
            futures=[executor.submit(self.request,'/api/status') if i%2 else executor.submit(self.request,'/api/sync/config',{'enabled':False,'target_save':'auto'}) for i in range(12)]
            self.assertTrue(all(f.result(timeout=10)[0]==200 for f in futures))

    def test_football_endpoints_are_bound_to_career_and_snapshot(self):
        from football_fixtures import football_dataset
        original=self.server.state.dataset
        self.server.state.dataset=football_dataset()
        data=self.server.state.dataset
        body={'dataset_id':data['id'],'career_id':data['career_id']}
        try:
            for path in ('/api/matchday','/api/performance','/api/market/search','/api/market/plan','/api/strategy'):
                with self.subTest(path=path):
                    self.assertEqual(self.request(path,{**body,'career_id':'other'})[0],409)
            self.assertEqual(self.request('/api/matchday',{**body,'formation':'433'})[0],200)
            self.assertEqual(json.loads(self.request('/api/performance',body)[1])['summary']['matches'],3)
            self.assertEqual(self.request('/api/market/plan',{**body,'budget':2200,'positions':['MC']})[0],200)
        finally:self.server.state.dataset=original

    def test_solver_keeps_status_responsive_and_discards_replaced_snapshot(self):
        from copy import deepcopy
        original=self.server.state.dataset
        body=self.payload(career_id=original['career_id'])
        def compute(data,params):
            self.assertEqual(self.request('/api/status')[0],200)
            with self.server.state.lock:self.server.state.dataset=deepcopy(data)
            return {'stale':True}
        try:
            with patch('fm_app.server.plan_matches',side_effect=compute):
                self.assertEqual(self.request('/api/matchday',body)[0],409)
        finally:self.server.state.dataset=original

    def test_invalid_upload_ends_job_and_preserves_dataset(self):
        req=urllib.request.Request(self.base+'/api/import',data=b'bad'*1000,headers={'X-FM-App':'1','X-FM-Filename':'test.fm'},method='PUT')
        with self.assertRaises(urllib.error.HTTPError) as caught:urllib.request.urlopen(req,timeout=5)
        self.assertEqual(caught.exception.code,400);caught.exception.close()
        self.assertFalse(self.server.state.busy());self.assertIs(self.server.state.dataset,self.data)

    def test_live_presets_work_without_dataset_and_staff_accepts_large_utf8_csv(self):
        original=self.server.state.dataset
        self.server.state.dataset=None
        try:
            code,raw,_=self.request('/api/live/presets',{'action':'save','name':'Juveniles','filters':{'age_max':21,'max_value':5000}})
            self.assertEqual(code,200);presets=json.loads(raw)['presets'];self.assertEqual(len(presets),1)
            code,raw,_=self.request('/api/live/presets',{'action':'list'})
            self.assertEqual(code,200);self.assertEqual(json.loads(raw)['presets'][0]['name'],'Juveniles')
            code,raw,_=self.request('/api/live/presets',{'action':'delete','id':presets[0]['id']})
            self.assertEqual(code,200);self.assertEqual(json.loads(raw)['presets'],[])
        finally:self.server.state.dataset=original
        header='uid;Nombre;Club;Salario;Juzgar habilidad;Juzgar potencial;Conocimientos tácticos;Determinación\n'
        row_tpl='{i};Técnico Ñoño {pad};Club Atlético;{i};15;15;15;15\n'
        lines=[header]
        for i in range(1,450):
            lines.append(row_tpl.format(i=i,pad='á'*50+'a'*20))
        csv_text=''.join(lines)[:49500].rsplit('\n',1)[0]
        payload=json.dumps({'source':'csv','role':'scout','career_id':self.data['career_id'],'csv':csv_text},ensure_ascii=False).encode('utf-8')
        self.assertGreater(len(payload),65536)
        code,raw,_=self.request('/api/staff',json.loads(payload))
        self.assertEqual(code,200);self.assertGreater(json.loads(raw)['count'],400)
