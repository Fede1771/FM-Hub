"""Career-scoped scenarios and bounded, immutable attribute observations."""
from copy import deepcopy
from datetime import datetime, timezone
import hashlib
import json
from pathlib import Path
import uuid

from fm_app.contracts import validate_preferences
from fm_app.fm26 import ENGINE_VERSION, ROLES
from fm_app.recommendations import role_score, profile
from fm_app.storage import atomic_json, read_json

MAX_SCENARIOS = 20
MAX_OBSERVATIONS = 120
FORMULA_VERSION = 1  # Increment only when the numeric role-score formula changes.


class PlanningStore:
    """Caller holds AppState.lock when reading/modifying the career document."""
    def __init__(self, storage):
        self.root = Path(storage) / 'planning'

    def path(self, career_id):
        return self.root / (hashlib.sha256(career_id.encode()).hexdigest() + '.json')

    def read(self, data):
        path = self.path(data['career_id'])
        mtime = None
        try:
            mtime = path.stat().st_mtime_ns
        except OSError:
            pass
        cache = getattr(self, '_cache', None)
        if cache is None:
            cache = {}
            self._cache = cache
        cached = cache.get(str(path))
        if cached is not None and cached[0] == mtime:
            value = cached[1]
        else:
            value = read_json(path)
            if value is None and not path.exists():
                value = {'schema_version': 1, 'career_id': data['career_id'], 'scenarios': [], 'history': []}
            if not isinstance(value, dict) or value.get('schema_version') != 1 or value.get('career_id') != data['career_id'] or not isinstance(value.get('scenarios'), list) or not isinstance(value.get('history'), list):
                raise ValueError('No se pudo leer la planificación guardada. El archivo original se conserva para recuperarlo.')
            cache[str(path)] = (mtime, value)
        return {**value, 'dataset_id': data['id']}

    def write(self, data, value):
        path = self.path(data['career_id'])
        atomic_json(path, value, backup=True)
        cache = getattr(self, '_cache', None)
        if cache is not None:
            cache.pop(str(path), None)

    def record(self, data):
        value = self.read(data)
        # Reopening an import or rebuilding its analysis must not create an observation.
        if not any(h['dataset_id'] == data['id'] for h in value['history']):
            value['history'].append({'dataset_id': data['id'], 'date': data.get('date'),
                'filename': data.get('source', {}).get('filename', 'Partida'),
                'engine_version': ENGINE_VERSION, 'formula_version': FORMULA_VERSION,
                'recorded_at': datetime.now(timezone.utc).isoformat(),
                'players': [{'uid': p['uid'], 'name': p['name'], 'age': p.get('age'),
                    'attributes': p['attributes'], 'positions': p['positions'],
                    'team_slot': p.get('team_slot')} for p in [*data['players'], *data.get('loans', [])]]})
            value['history'] = value['history'][-MAX_OBSERVATIONS:]
            self.write(data, value)
        return value

    def save_scenario(self, data, params):
        name = params.get('name')
        if not isinstance(name, str) or not name.strip() or len(name) > 60:
            raise ValueError('Escribí un nombre de hasta 60 caracteres.')
        prefs = validate_preferences(params.get('preferences'), data)
        draft = params.get('draft')
        if draft is not None:
            draft = validate_draft(draft, data)
        value = self.read(data)
        scenario_id = params.get('scenario_id')
        existing = next((s for s in value['scenarios'] if s['id'] == scenario_id), None)
        if scenario_id and existing is None:
            raise ValueError('El escenario ya no existe.')
        if not existing and len(value['scenarios']) >= MAX_SCENARIOS:
            raise ValueError(f'Podés guardar hasta {MAX_SCENARIOS} escenarios por carrera.')
        entry = {'id': scenario_id or uuid.uuid4().hex, 'name': name.strip(),
                 'dataset_id': data['id'], 'date': data.get('date'),
                 'engine_version': ENGINE_VERSION, 'formula_version': FORMULA_VERSION,
                 'saved_at': datetime.now(timezone.utc).isoformat(),
                 'preferences': prefs, 'draft': draft}
        if existing:
            value['scenarios'][value['scenarios'].index(existing)] = entry
        else:
            value['scenarios'].append(entry)
        self.write(data, value)
        return value

    def delete_scenario(self, data, scenario_id):
        value = self.read(data)
        value['scenarios'] = [s for s in value['scenarios'] if s['id'] != scenario_id]
        self.write(data, value)
        return value


def validate_draft(draft, data):
    if not isinstance(draft, dict) or len(json.dumps(draft)) > 45000:
        raise ValueError('El borrador táctico no es válido o es demasiado grande.')
    if draft.get('career_id') != data['career_id'] or not isinstance(draft.get('lineup'), list) or len(draft['lineup']) != 11:
        raise ValueError('El borrador debe pertenecer a esta carrera y tener once puestos.')
    editor = data['tactic_editor']
    if not isinstance(draft.get('name'), str) or len(draft['name']) > 100:
        raise ValueError('Nombre de táctica inválido.')
    team = draft.get('team', {})
    if not isinstance(team, dict) or any(not any(o['value'] == v for o in data['instruction_options'].get(k, [])) for k, v in team.items()):
        raise ValueError('Instrucción colectiva inválida.')
    uids = {p['uid'] for p in data['players']}
    for row in draft['lineup']:
        if not isinstance(row, dict):
            raise ValueError('Puesto inválido.')
        instructions = row.get('instructions', {})
        if not isinstance(instructions, dict) or any(not any(o['value'] == v for o in editor['player_options'].get(k, {}).get('options', [])) for k, v in instructions.items()):
            raise ValueError('Instrucción individual inválida.')
        uid = row.get('uid')
        if uid not in (None, '') and (type(uid) is not int or uid not in uids):
            raise ValueError('Jugador ajeno a esta partida.')
        for phase in ('ip', 'oop'):
            position, role_id = row.get(phase+'_position'), row.get(phase+'_role')
            role = editor['roles'].get(role_id)
            if position not in editor['positions'] or (role_id and (not role or position not in role['positions'] or role['phase'] != ('in_possession' if phase == 'ip' else 'out_of_possession'))):
                raise ValueError('Posición o rol del escenario inválido.')
    if draft.get('style') not in data['styles']:
        raise ValueError('Estilo del escenario inválido.')
    return deepcopy(draft)


def compare_players(data, params):
    players = {p['uid']: p for p in [*data['players'], *data.get('loans', [])]}
    ids = [params.get('left'), params.get('right')]
    if any(type(uid) is not int or uid not in players for uid in ids):
        raise ValueError('Elegí dos jugadores disponibles.')
    style = params.get('style', 'possession')
    if style not in data['styles']:
        raise ValueError('Estilo desconocido.')
    left, right = [players[uid] for uid in ids]
    default = profile(left, style)
    specs = {}
    for phase, key in (('ip', 'in_possession'), ('oop', 'out_of_possession')):
        role_id = params.get(phase+'_role', default[key]['id'])
        position = params.get(phase+'_position', default[key]['position'])
        role = ROLES.get(role_id)
        if not role or role['phase'] != key or position not in role['positions']:
            raise ValueError('Elegí un rol compatible con la posición y la fase.')
        specs[phase] = {'role_id': role_id, 'role': role['name'], 'position': position,
                        'key_attributes': list(role['weights'])}
    rows = []
    for p in (left, right):
        ip = role_score(p, specs['ip']['role_id'], style, specs['ip']['position'])
        oop = role_score(p, specs['oop']['role_id'], style, specs['oop']['position'])
        rows.append({'uid': p['uid'], 'name': p['name'], 'ip': ip, 'oop': oop,
                     'overall': round(.8*ip+.2*oop, 1),
                     'ip_familiarity': p['positions'].get(specs['ip']['position'].lower(), 1),
                     'oop_familiarity': p['positions'].get(specs['oop']['position'].lower(), 1)})
    return {'dataset_id': data['id'], 'style': style, 'specs': specs,
            'players': rows, 'delta': {key: round(rows[1][key]-rows[0][key], 1) for key in ('ip', 'oop', 'overall')},
            'engine_version': ENGINE_VERSION, 'formula_version': FORMULA_VERSION}
