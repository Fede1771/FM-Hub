"""Isolated browser verification host. All data is synthetic and temporary."""
from copy import deepcopy
import json
from pathlib import Path
import sys
from tempfile import TemporaryDirectory
import threading

ROOT=Path(__file__).resolve().parents[1]
ARTIFACTS=Path(sys.argv[1]).resolve()
ARTIFACTS.mkdir(parents=True, exist_ok=True)
sys.path[:0]=[str(ROOT),str(ROOT/'tests')]
from fixtures import dataset
from football_fixtures import football_dataset
from fm_app.server import create_app_server,Handler
from fm_app.contracts import cache_key
from fm_app.analysis import analyze
from fm_app.storage import atomic_json

temp=TemporaryDirectory(prefix='touchline-ui-')
server=create_app_server(port=int(sys.argv[3]) if len(sys.argv)>3 else 0,storage=Path(temp.name)/'imports',config_file=Path(temp.name)/'sync.json',start_watcher=False)
server.watcher.configure(folder=str(Path(temp.name)/'games'),enabled=False)
# Synthetic browser fixtures must never query public services with invented names.
server.state.club_colors.lookup=lambda data,force=False:{'status':'not_found','club_uid':data.get('club_uid'),'expires_at':4102444800}
original=football_dataset()
from fm_app.tactics import FORMATION_CATALOG
from fm_app.fm26 import ROLES
stored_records=[]
for formation, copy_id, team_slot in [('433','reserve-copy',1),('4231','first-copy',0)]:
    form=next(f for f in FORMATION_CATALOG if f['id']==formation)
    lineup=[]
    for i,slot in enumerate(form['slots']):
        row={'uid':[1,3,5,6,4,8,9,15,13,16,14][i] if team_slot==0 else None,'instruction_scope':'Posición','instructions':{}}
        for phase in ('ip','oop'):
            position=slot[phase+'_position']
            row[phase+'_position']=position
            row[phase+'_role']=next(rid for rid,r in ROLES.items() if r['phase']==('in_possession' if phase=='ip' else 'out_of_possession') and position in r['positions'] and not r.get('subposition_rule'))
        lineup.append(row)
    stored_records.append({'id':copy_id,'name':'Plan personalizado' if team_slot==0 else form['name'],'team_slot':team_slot,'mentality':'Positiva',
        'positions_available':True,'formation_ip':form['name'],'formation_oop':form['defensive'],'lineup':lineup})
original['stored_tactics']={'available':True,'schema_version':2,'active_identified':True,'active_id':'first-copy','records':stored_records}
server.state.dataset=deepcopy(original)
for style in original['styles']:
    server.state.cache[cache_key(original['id'],style,0)]=analyze(original,style)
server.test_counts={}

class TestHandler(Handler):
    # Reuse local connections across the many CSS and module requests from Chromium.
    protocol_version = "HTTP/1.1"

    def do_POST(self):
        self.server.test_counts[self.path]=self.server.test_counts.get(self.path,0)+1
        if self.path=='/__test/legacy-preferences':
            if not self.trusted() or self.headers.get('X-FM-App')!='1':
                return self.reply(403,{})
            # Deliberately bypass new validation to model an upgrade from old data.
            atomic_json(server.state.storage/'preferences.json', {original['career_id']: self.body()})
            return self.reply(200,{})
        if self.path=='/__test/change':
            if not self.trusted() or self.headers.get('X-FM-App')!='1':
                return self.reply(403,{})
            body=self.body()
            data=deepcopy(original)
            data['id']=body.get('id','new-save')
            if body.get('career_id'):
                data['career_id']=body['career_id']
            if body.get('date'):
                data['date']=body['date']
            if body.get('passing_delta'):
                data['players'][0]['attributes']['passing']+=body['passing_delta']
            if body.get('short'):
                data['players']=data['players'][:10]
            if body.get('dense'):
                from fm_app.performance import observations
                template=original['football']['player_matches'][0]
                data['football']['player_matches']=[]
                players=data['players']
                for match_index, match in enumerate(observations(data)):
                    for offset in range(17):
                        player=players[(match_index*7+offset)%len(players)]
                        data['football']['player_matches'].append({**template,'player_uid':player['uid'],
                            'date':match['date'],'competition_id':match['competition_id'],
                            'opponent_team_id':match['opponent_team_id'],
                            'minutes':80 if offset<11 else 15,'rating':round(6+(offset%7)*0.35,2),
                            'goals':0,'assists':0})
            if body.get('fixturesUnavailable'):
                data['football']['fixtures']=[]
                data['football']['readers']['fixtures']={'status':'unavailable','rows':0,'reason':'Formato de prueba no compatible.'}
                data['football']['readers']['player_match_stats']={'status':'available','rows':len(data['football']['player_matches'])}
            if body.get('empty'):
                data=None
            with server.state.lock:
                server.state.dataset=data
                server.state.cache.clear()
            return self.reply(200,{})
        return super().do_POST()

    def do_GET(self):
        if self.path=='/__test/counts':return self.reply(200,self.server.test_counts)
        return super().do_GET()

server.RequestHandlerClass=TestHandler
_orig_handle_error=server.handle_error
def _quiet_disconnect_error(request,client_address):
    if isinstance(sys.exc_info()[1],(ConnectionAbortedError,ConnectionResetError,BrokenPipeError)):
        return
    _orig_handle_error(request,client_address)
server.handle_error=_quiet_disconnect_error
server.request_shutdown=server.shutdown
address={'url':f'http://127.0.0.1:{server.server_port}','storage':temp.name}
Path(sys.argv[2]).write_text(json.dumps(address),encoding='utf-8')
print(address['url'],flush=True)
try:
    server.serve_forever()
finally:
    server.watcher.stop();server.state.close();server.server_close();temp.cleanup()
