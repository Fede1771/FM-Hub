"""Additional user choices, kept separately from existing preferences and scenarios."""
from copy import deepcopy
from datetime import date, datetime, timezone
import hashlib
import json
from pathlib import Path
import uuid

from fm_app.storage import atomic_json, read_json


class StrategyStore:
    def __init__(self, storage):
        self.root = Path(storage)/'strategy'

    def path(self, data):
        return self.root/(hashlib.sha256(data['career_id'].encode()).hexdigest()+'.json')

    def read(self, data):
        path = self.path(data)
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
                value = {'schema_version': 1, 'career_id': data['career_id'], 'match_settings': {}, 'market_presets': [], 'interventions': []}
            if not isinstance(value, dict) or value.get('schema_version') != 1 or value.get('career_id') != data['career_id'] or not isinstance(value.get('match_settings'), dict) or not isinstance(value.get('market_presets'), list) or not isinstance(value.get('interventions'), list):
                raise ValueError('No se pudo leer la planificación adicional; el archivo se conserva.')
            cache[str(path)] = (mtime, value)
        value = deepcopy(value)
        if value.get('match_settings', {}).get('dataset_id') != data['id']:
            value['match_settings'].pop('availability', None)
        return {**value, 'dataset_id': data['id']}

    def update(self, data, params):
        value = self.read(data)
        action = params.get('action')
        if action == 'match_settings':
            settings = params.get('settings')
            if not isinstance(settings, dict) or len(json.dumps(settings)) > 20000:
                raise ValueError('Configuración de partidos inválida.')
            value['match_settings'] = {**deepcopy(settings), 'dataset_id': data['id']}
        elif action == 'save_preset':
            name = valid_name(params.get('name'))
            config = params.get('config')
            if not isinstance(config, dict) or len(json.dumps(config)) > 20000:
                raise ValueError('Vista de mercado inválida.')
            if len(value['market_presets']) >= 15:
                raise ValueError('Podés guardar hasta 15 vistas de mercado por carrera.')
            value['market_presets'].append({'id': uuid.uuid4().hex, 'name': name, 'config': deepcopy(config)})
        elif action == 'delete_preset':
            value['market_presets'] = [p for p in value['market_presets'] if p['id'] != params.get('id')]
        elif action == 'record_change':
            name = valid_name(params.get('name'))
            try:
                applied = date.fromisoformat(params.get('date'))
                current = date.fromisoformat(data['date'])
            except (ValueError, TypeError):
                raise ValueError('Indicá una fecha válida de tu partida.') from None
            if applied > current:
                raise ValueError('El cambio aplicado no puede estar en el futuro de la partida.')
            if len(value['interventions']) >= 200:
                raise ValueError('Ya hay 200 cambios registrados en esta carrera.')
            value['interventions'].append({'id': uuid.uuid4().hex, 'name': name, 'date': applied.isoformat(),
                'scenario_id': str(params.get('scenario_id') or '')[:64], 'dataset_id': data['id'],
                'recorded_at': datetime.now(timezone.utc).isoformat()})
        else:
            raise ValueError('Acción de planificación desconocida.')
        path = self.path(data)
        atomic_json(path, value, backup=True)
        cache = getattr(self, '_cache', None)
        if cache is not None:
            cache.pop(str(path), None)
        return value


def valid_name(value):
    if not isinstance(value, str) or not value.strip() or len(value) > 80:
        raise ValueError('Escribí un nombre de hasta 80 caracteres.')
    return value.strip()
