"""Loopback HTTP transport; domain logic lives in validated services."""
import argparse
from collections import OrderedDict, deque
import gzip
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
import json
import logging
import mimetypes
import os
from pathlib import Path
import threading
import time
from urllib.parse import parse_qs, unquote, urlparse
import webbrowser

from fm_app.analysis import STYLES, analyze
from fm_app.recommendations import simulate_formation
from fm_app.current_tactic import audit_tactic
from fm_app.contracts import ACTIVE_STATES, MAX_SAVE, analysis_parameters, cache_key, validate_preferences
from fm_app.dataset import load_dataset
from fm_app.jobs import AppState
from fm_app.storage import ROOT, STORAGE, atomic_json, read_json
from fm_app.watcher import SaveWatcher
from fm_app.planning import compare_players
from fm_app.data_quality import legacy_scouting, link_legacy_scouting, scouting_report
from fm_app.matchday import plan_matches
from fm_app.market import search_market, plan_recruitment
from fm_app.solver_support import SolverFailure
from fm_app.planning_cache import SnapshotChanged

STATIC = ROOT/'web'
logger = logging.getLogger(__name__)


_STATIC_CACHE = {}
_STATIC_CACHE_LOCK = threading.Lock()
_COMPRESSIBLE_EXTS = {'.html', '.js', '.css', '.svg', '.txt', '.json'}
_STRIP_INSTRUCTION_KEYS = ('localization', 'menu_verified_es', 'spanish_source')


def _compact_instruction(item):
    if not isinstance(item, dict):
        return item
    return {k: v for k, v in item.items() if k not in _STRIP_INSTRUCTION_KEYS}


def _compact_phase(ex):
    if not isinstance(ex, dict):
        return ex
    out = {k: v for k, v in ex.items() if k not in ('localization', 'spanish_source', 'menu_verified_es', 'behaviours')}
    if isinstance(ex.get('instructions'), list):
        out['instructions'] = [_compact_instruction(i) for i in ex['instructions']]
    return out


def _compact_tactic(tactic):
    if not isinstance(tactic, dict):
        return tactic
    out = dict(tactic)
    if isinstance(tactic.get('instructions'), list):
        out['instructions'] = [_compact_instruction(i) for i in tactic['instructions']]
    if isinstance(tactic.get('lineup'), list):
        lineup = []
        for slot in tactic['lineup']:
            if not isinstance(slot, dict):
                lineup.append(slot)
                continue
            s = {k: v for k, v in slot.items() if k != 'individual_instructions'}
            if 'in_possession' in s:
                s['in_possession'] = _compact_phase(s['in_possession'])
            if 'out_of_possession' in s:
                s['out_of_possession'] = _compact_phase(s['out_of_possession'])
            lineup.append(s)
        out['lineup'] = lineup
    return out


def compact_analysis_http(payload):
    """Strip unused localization metadata and duplicate fields from HTTP responses only."""
    if not isinstance(payload, dict):
        return payload
    out = {k: v for k, v in payload.items() if k != 'formations_catalog'}
    if isinstance(payload.get('tactics'), list):
        out['tactics'] = [_compact_tactic(t) for t in payload['tactics']]
    if isinstance(payload.get('requested_tactic'), dict):
        out['requested_tactic'] = _compact_tactic(payload['requested_tactic'])
    if 'lineup' in payload and 'instructions' in payload:
        out = _compact_tactic(out)
    if isinstance(payload.get('profiles'), dict):
        out['profiles'] = {uid: _compact_phase(prof) for uid, prof in payload['profiles'].items()}
    return out


def public_dataset(data):
    """Strip raw scouting list and unused internal subtables from transport payloads."""
    if data is None:
        return None
    scouting = data.get('scouting') or []
    result = {
        k: v for k, v in data.items()
        if k not in ('scouting', 'fm26_reference', 'liverpool_reference', '_scouting_fp', '_scouting_by_pos')
    }
    result['scouting'] = []
    result['scouting_count'] = len(scouting)
    fb = data.get('football')
    if isinstance(fb, dict):
        seen_comps = {}
        for fx in fb.get('fixtures') or ():
            cid = fx.get('competition_id')
            if cid is not None and cid not in seen_comps:
                seen_comps[cid] = {'competition_id': cid, 'competition_name': fx.get('competition_name')}
        result['football'] = {
            'available': fb.get('available', False),
            'reason': fb.get('reason'),
            'reader_version': fb.get('reader_version'),
            'readers': fb.get('readers', {}),
            'fixtures': list(seen_comps.values()),
        }
    st = data.get('stored_tactics')
    if isinstance(st, dict) and isinstance(st.get('records'), list):
        result['stored_tactics'] = {
            **st,
            'records': [{k: v for k, v in rec.items() if k != 'raw'} for rec in st['records']],
        }
    te = data.get('tactic_editor')
    if isinstance(te, dict) and 'locks' in te:
        result['tactic_editor'] = {k: v for k, v in te.items() if k != 'locks'}
    return result


class Handler(BaseHTTPRequestHandler):
    server_version = 'Touchline/2.0'

    def _record_request(self, status, start_time, path):
        if start_time is None or path == '/api/status':
            return
        duration_ms = round((time.perf_counter() - start_time) * 1000.0, 2)
        if hasattr(self.server, 'latencies'):
            with self.server.metrics_lock:
                self.server.latencies.append(duration_ms)
        logger.info(json.dumps({
            'event': 'http_request',
            'method': self.command,
            'path': path,
            'status': status,
            'duration_ms': duration_ms,
        }))

    def _session_authorized(self):
        if os.environ.get('TOUCHLINE_REQUIRE_SESSION_TOKEN') != '1':
            return True
        expected = os.environ.get('TOUCHLINE_HOST_SESSION', '')
        return bool(expected) and self.headers.get('X-FM-Session') == expected

    def reply(self, status, payload):
        raw = json.dumps(payload, ensure_ascii=False).encode('utf-8')
        use_gzip = len(raw) > 1024 and 'gzip' in (self.headers.get('Accept-Encoding') or '').lower()
        body = gzip.compress(raw, compresslevel=5) if use_gzip else raw
        self.send_response(status)
        self.send_header('Content-Type', 'application/json; charset=utf-8')
        self.send_header('Content-Length', str(len(body)))
        if use_gzip:
            self.send_header('Content-Encoding', 'gzip')
            self.send_header('Vary', 'Accept-Encoding')
        self.send_header('Cache-Control', 'no-store')
        self.send_header('X-Content-Type-Options', 'nosniff')
        self.end_headers()
        if hasattr(self, '_req_start'):
            self._record_request(status, self._req_start, getattr(self, '_req_path', ''))
        try:
            self.wfile.write(body)
        except (BrokenPipeError, ConnectionResetError, ConnectionAbortedError):
            pass

    def trusted(self):
        allowed = {f'127.0.0.1:{self.server.server_port}', f'localhost:{self.server.server_port}'}
        return self.headers.get('Host', '') in allowed and self.headers.get('Origin') in ({None} | {f'http://{h}' for h in allowed})

    def body(self):
        size = int(self.headers.get('Content-Length', '0'))
        limit = 262144 if self.path == '/api/staff' else 65536
        if not 2 <= size <= limit:
            raise ValueError('Solicitud inválida o demasiado grande.')
        self.connection.settimeout(10)
        value = json.loads(self.rfile.read(size))
        if not isinstance(value, dict):
            raise ValueError('La solicitud debe ser un objeto.')
        return value

    def log_message(self, fmt, *args):
        logger.debug(fmt, *args)

    def do_GET(self):
        if not self.trusted():
            return self.reply(403, {'error': 'Origen no permitido.'})
        parsed = urlparse(self.path)
        path = parsed.path
        self._req_start = time.perf_counter() if path.startswith('/api/') and self.path != '/api/status?probe=1' else None
        self._req_path = path
        if path.startswith('/api/') and self.path != '/api/status?probe=1' and not self._session_authorized():
            return self.reply(403, {'error': 'Sesión local inválida.'})
        state = self.server.state
        if self.path == '/api/status?probe=1':
            return self.reply(200, {'application': 'Touchline', 'restoring': not state._restored.is_set()})
        if path.startswith('/api/'):
            state.wait_restored()
        if path == '/api/data':
            with state.lock:
                data = state.dataset
            return self.reply(200, public_dataset(data))
        if path == '/api/scouting':
            with state.lock:
                data = state.dataset
            if not data:
                return self.reply(200, {'scouting': [], 'scouting_source': None})
            items = data.get('scouting') or []
            qs = parse_qs(parsed.query)
            if 'limit' in qs or 'offset' in qs:
                try:
                    offset = int(qs.get('offset', ['0'])[0])
                    limit = int(qs.get('limit', ['100'])[0])
                except ValueError:
                    return self.reply(400, {'error': 'Paginación inválida.'})
                if offset < 0 or not 1 <= limit <= 500:
                    return self.reply(400, {'error': 'Paginación fuera de rango.'})
                total = len(items)
                return self.reply(200, {
                    'scouting': items[offset:offset+limit],
                    'total': total,
                    'offset': offset,
                    'limit': limit,
                    'has_more': offset + limit < total,
                    'scouting_source': data.get('scouting_source'),
                })
            return self.reply(200, {'scouting': items, 'scouting_source': data.get('scouting_source')})
        if path == '/api/planning':
            try:
                with state.lock:
                    data = state.dataset
                value = state.planning.read(data) if data else None
            except (ValueError, OSError) as error:
                return self.reply(400, {'error': str(error)})
            return self.reply(200, value)
        if path == '/api/strategy':
            try:
                with state.lock:
                    data = state.dataset
                value = state.strategy.read(data) if data else None
                return self.reply(200, value)
            except (ValueError, OSError) as error:
                return self.reply(400, {'error': str(error)})
        if path == '/api/scouting/legacy':
            with state.lock:
                data = state.dataset
                current_dir = state.store.current() if data else None
            value = legacy_scouting(state.storage, current_dir) if data else {'players': []}
            return self.reply(200, {**value, 'dataset_id': data['id'] if data else None})
        if path == '/api/status':
            with state.lock:
                data = state.dataset
                active = next((dict(j, job_id=k) for k,j in state.jobs.items() if j['status'] in ACTIVE_STATES), None)
                latest = dict(next(reversed(state.jobs.values()))) if state.jobs else None
                latest_id = next(reversed(state.jobs)) if state.jobs else None
                ready = [s for s in STYLES if data and cache_key(data['id'], s, data['default_primary_slot']) in state.cache]
                restore_error = state.restore_error
            sync = self.server.watcher.get_status(include_saves=False) if self.server.watcher else None
            p95_ms = None
            if hasattr(self.server, 'latencies'):
                with self.server.metrics_lock:
                    samples = sorted(self.server.latencies)
                if samples:
                    idx = min(len(samples) - 1, int(len(samples) * 0.95))
                    p95_ms = samples[idx]
            return self.reply(200, {'application': 'Touchline', 'has_dataset': data is not None,
                'dataset_id': data['id'] if data else None, 'club': data['club'] if data else None,
                'game_date': data['date'] if data else None, 'ready_styles': ready, 'active_job': active,
                'last_job': dict(latest, job_id=latest_id) if latest else None, 'restore_error': restore_error, 'sync': sync,
                'p95_ms': p95_ms})
        if path == '/api/sync/status':
            return self.reply(200, self.server.watcher.get_status() if self.server.watcher else {})
        if path == '/api/sync/saves':
            return self.reply(200, self.server.watcher.list_saves() if self.server.watcher else [])
        if path == '/api/retention':
            return self.reply(200, state.store.retention())
        if path == '/api/preferences':
            with state.lock:
                data = state.dataset
            saved = read_json(state.storage/'preferences.json', {})
            return self.reply(200, saved.get(data['career_id']) if data else None)
        if path.startswith('/api/jobs/'):
            with state.lock:
                job = state.jobs.get(path.rsplit('/',1)[1])
                job = dict(job) if job else None
            return self.reply(200 if job else 404, job or {'error': 'Importación no encontrada.'})
        aliases = {'/': 'index.html', '/favicon.ico': 'recursos/fmhub.ico', '/app_icon.ico': 'recursos/fmhub.ico'}
        relative = aliases.get(path, unquote(path).lstrip('/'))
        file = (STATIC/relative).resolve()
        if not file.is_relative_to(STATIC.resolve()) or file.suffix not in ('.html','.js','.css','.ico','.png','.svg','.txt','.json') or not file.is_file():
            return self.reply(404, {'error': 'No encontrado.'})
        st = file.stat()
        etag = f'"{st.st_mtime_ns:x}-{st.st_size:x}"'
        if self.headers.get('If-None-Match') == etag:
            self.send_response(304)
            self.send_header('ETag', etag)
            self.send_header('Cache-Control', 'no-cache')
            self.end_headers()
            return
        cache_key_s = str(file)
        with _STATIC_CACHE_LOCK:
            cached = _STATIC_CACHE.get(cache_key_s)
        if cached is not None and cached[0] == etag:
            _, raw, gz_raw = cached
        else:
            raw = file.read_bytes()
            gz_raw = gzip.compress(raw, compresslevel=6) if (file.suffix in _COMPRESSIBLE_EXTS and len(raw) > 1024) else None
            with _STATIC_CACHE_LOCK:
                _STATIC_CACHE[cache_key_s] = (etag, raw, gz_raw)
        use_gzip = gz_raw is not None and 'gzip' in (self.headers.get('Accept-Encoding') or '').lower()
        body = gz_raw if use_gzip else raw
        self.send_response(200)
        mime = mimetypes.guess_type(file)[0] or 'application/octet-stream'
        self.send_header('Content-Type', mime + ('; charset=utf-8' if file.suffix in ('.html','.js','.css') else ''))
        self.send_header('Content-Length', str(len(body)))
        if use_gzip:
            self.send_header('Content-Encoding', 'gzip')
            self.send_header('Vary', 'Accept-Encoding')
        self.send_header('ETag', etag)
        self.send_header('Cache-Control', 'public, max-age=3600' if '/vendor/' in path or '/fluent/' in path else 'no-cache')
        self.send_header('X-Content-Type-Options', 'nosniff')
        self.send_header('Content-Security-Policy', "default-src 'self'; script-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data:; connect-src 'self'; object-src 'none'; frame-ancestors 'none'")
        self.end_headers()
        try:
            self.wfile.write(body)
        except (BrokenPipeError, ConnectionResetError, ConnectionAbortedError):
            pass

    def do_POST(self):
        if not self.trusted() or self.headers.get('X-FM-App') != '1' or not self._session_authorized():
            return self.reply(403, {'error': 'Origen no permitido.'})
        self._req_start = time.perf_counter()
        self._req_path = self.path.split('?')[0]
        idem_key = self.headers.get('Idempotency-Key', '').strip()
        if idem_key and hasattr(self.server, 'idempotency_cache'):
            with self.server.metrics_lock:
                cached = self.server.idempotency_cache.get((self._req_path, idem_key))
            if cached is not None:
                return self.reply(cached[0], cached[1])
        orig_reply = self.reply
        if idem_key and hasattr(self.server, 'idempotency_cache'):
            def _caching_reply(status, payload):
                if 200 <= status < 300:
                    with self.server.metrics_lock:
                        cache = self.server.idempotency_cache
                        cache[(self._req_path, idem_key)] = (status, payload)
                        while len(cache) > 256:
                            cache.popitem(last=False)
                return orig_reply(status, payload)
            self.reply = _caching_reply
        try:
            params, state = self.body(), self.server.state
            if self.path == '/api/activate':
                activated = self.server.request_activate is not None
                if activated:
                    self.server.request_activate()
                return self.reply(200, {'activated': activated})
            if self.path == '/api/shutdown':
                self.reply(200, {'status': 'closing'})
                threading.Thread(target=self.server.request_shutdown, daemon=True).start()
                return
            state.wait_restored()
            if self.path == '/api/sync/config':
                if not self.server.watcher:
                    return self.reply(503, {'error': 'Sincronizador no inicializado.'})
                return self.reply(200, self.server.watcher.configure(folder=params.get('watch_folder'), target_save=params.get('target_save'), enabled=params.get('enabled')))
            if self.path == '/api/sync/trigger':
                if not self.server.watcher:
                    return self.reply(503, {'error': 'Sincronizador no inicializado.'})
                job_id = self.server.watcher.trigger_sync(params.get('filename'))
                return self.reply(202, {'job_id': job_id})
            if self.path in ('/api/live/start','/api/live/view','/api/live/cancel','/api/live/presets','/api/staff'):
                if self.path == '/api/live/start':
                    return self.reply(202, state.scout_tools.start(params.get('db','both')))
                if self.path == '/api/live/cancel':
                    return self.reply(200, state.scout_tools.cancel())
                if self.path == '/api/live/view':
                    return self.reply(200, state.scout_tools.view(params))
                if self.path == '/api/live/presets':
                    act = params.get('action', 'list')
                    if act == 'list':
                        return self.reply(200, {'presets': state.scout_tools.live_presets()})
                    if act == 'save':
                        return self.reply(200, {'presets': state.scout_tools.save_live_preset(params)})
                    if act == 'delete':
                        return self.reply(200, {'presets': state.scout_tools.delete_live_preset(params.get('id'))})
                    raise ValueError('Acción de filtros en vivo desconocida.')
                with state.lock:
                    data = state.dataset
                    if params.get('career_id') != (data['career_id'] if data else None):
                        return self.reply(409, {'error':'La carrera cambió. Actualizá la pantalla.'})
                value = state.scout_tools.staff(data, params)
                with state.lock:
                    if state.dataset is not data:
                        return self.reply(409, {'error':'La carrera cambió durante la evaluación. Volvé a intentarlo.'})
                return self.reply(200, value)
            if self.path == '/api/retention':
                return self.reply(200, state.store.configure_retention(params))
            with state.lock:
                data = state.dataset
            if data is None:
                return self.reply(409, {'error': 'Cargá una partida .fm para continuar.'})
            if self.path == '/api/club-colors':
                with state.lock:
                    if state.dataset is not data or params.get('dataset_id') != data['id'] or params.get('career_id') != data['career_id']:
                        return self.reply(409, {'error':'La partida cambió. Actualizá la pantalla.'})
                force = params.get('refresh', False)
                if type(force) is not bool:
                    raise ValueError('Actualización de colores inválida.')
                value = state.club_colors.lookup(data, force)
                with state.lock:
                    if state.dataset is not data:
                        return self.reply(409, {'error':'La partida cambió durante la búsqueda de colores.'})
                return self.reply(200, {**value,'dataset_id':data['id'],'career_id':data['career_id']})
            if self.path in ('/api/matchday', '/api/performance', '/api/market/search', '/api/market/plan', '/api/strategy'):
                with state.lock:
                    if state.dataset is not data or params.get('dataset_id') != data['id'] or params.get('career_id') != data['career_id']:
                        return self.reply(409, {'error': 'La partida cambió. Actualizá la pantalla.'})
                    if self.path == '/api/strategy':
                        return self.reply(200, state.strategy.update(data, params))
                # Solvers and read-only analytics run without the application lock.
                if self.path == '/api/performance':
                    value = state.performance.view(data, params, state.strategy.read(data)['interventions'])
                elif self.path == '/api/matchday':
                    value = state.planning_cache.run(data, 'matchday', params, lambda: plan_matches(data, params))
                elif self.path == '/api/market/search':
                    value = search_market(data, params)
                elif self.path == '/api/market/plan':
                    value = state.planning_cache.run(data, 'recruitment', params, lambda: plan_recruitment(data, params))
                with state.lock:
                    if state.dataset is not data:
                        return self.reply(409, {'error': 'La partida cambió durante el cálculo. Volvé a intentarlo.'})
                return self.reply(200, value)
            if self.path in ('/api/planning', '/api/compare', '/api/scouting/link'):
                with state.lock:
                    if state.dataset is not data or params.get('dataset_id') != data['id'] or params.get('career_id') != data['career_id']:
                        return self.reply(409, {'error': 'La partida cambió. Actualizá la pantalla.'})
                if self.path == '/api/compare':
                    value = compare_players(data, params)
                    with state.lock:
                        if state.dataset is not data:
                            return self.reply(409, {'error': 'La partida cambió durante el cálculo. Volvé a intentarlo.'})
                    return self.reply(200, value)
                with state.lock:
                    if state.dataset is not data or params.get('dataset_id') != data['id'] or params.get('career_id') != data['career_id']:
                        return self.reply(409, {'error': 'La partida cambió. Actualizá la pantalla.'})
                    if self.path == '/api/scouting/link':
                        folder = state.store.current()
                        legacy = legacy_scouting(state.storage, folder)
                        if params.get('source_id') != legacy.get('source_id'):
                            raise ValueError('El origen del ojeo cambió. Revisá los datos nuevamente.')
                        link_legacy_scouting(state.storage, data, legacy)
                        if folder:
                            rows, source = scouting_report(folder/'output', data['career_id'], {}, state.storage)
                        else:
                            rows, source = legacy['players'], {'origin': 'manual_link', 'date': None, 'count': len(legacy['players'])}
                        state.dataset = {**data, 'scouting': rows, 'scouting_source': source}
                        state.cache.clear()
                        value = public_dataset(state.dataset)
                    elif params.get('action') == 'record_snapshot':
                        value = state.planning.record(data)
                    elif params.get('action') == 'save_scenario':
                        value = state.planning.save_scenario(data, params)
                    elif params.get('action') == 'delete_scenario':
                        value = state.planning.delete_scenario(data, params.get('scenario_id'))
                    else:
                        raise ValueError('Acción de planificación desconocida.')
                return self.reply(200, value)
            if self.path == '/api/tactics/refresh':
                if params.get('dataset_id') != data['id']:
                    return self.reply(409, {'error':'La partida cambió. Volvé a actualizar la lectura.'})
                job_id = state.reimport_current(data['id'])
                if job_id is None:
                    return self.reply(409, {'error':'Ya hay una importación en curso.'})
                return self.reply(202, {'job_id':job_id})
            if self.path == '/api/preferences':
                if params.get('career_id') != data['career_id']:
                    return self.reply(409, {'error': 'La carrera cambió.'})
                value = validate_preferences(params, data)
                with state.lock:
                    saved = read_json(state.storage/'preferences.json', {})
                    saved[data['career_id']] = value
                    atomic_json(state.storage/'preferences.json', saved)
                return self.reply(200, value)
            if self.path == '/api/current-tactic':
                if params.get('dataset_id') != data['id']:
                    return self.reply(409, {'error':'La partida cambió. Revisá y confirmá tu táctica nuevamente.'})
                return self.reply(200, audit_tactic(data, params))
            if self.path not in ('/api/analyze','/api/simulate'):
                return self.reply(404, {'error': 'No encontrado.'})
            if params.get('dataset_id') != data['id']:
                return self.reply(409, {'error': 'La partida cambió. Actualizá el análisis.'})
            kwargs = analysis_parameters(params, data, simulate=self.path == '/api/simulate')
            key = cache_key(data['id'], **kwargs)
            with state.lock:
                result = state.cache.get(key)
                if result is not None:
                    state.cache.move_to_end(key)
            if result is None:
                if self.path == '/api/analyze' and kwargs.get('primary_slot') == data['default_primary_slot'] and not kwargs.get('prompt') and not kwargs.get('excluded') and not kwargs.get('overrides'):
                    result = state.load_cached_style(data, kwargs['style'])
            if result is None:
                result = (simulate_formation if self.path == '/api/simulate' else analyze)(data, **kwargs)
                result = dict(result, dataset_id=data['id'])
                with state.lock:
                    if state.dataset is data:
                        state.cache[key] = result
                        while len(state.cache) > 64:
                            state.cache.popitem(last=False)
            return self.reply(200, compact_analysis_http(dict(result, dataset_id=data['id'])))
        except SnapshotChanged as error:
            return self.reply(409, {'error': str(error)})
        except SolverFailure as error:
            with state.lock:
                if state.dataset is not data:
                    return self.reply(409, {'error': 'La partida cambió durante el cálculo. Volvé a intentarlo.'})
            return self.reply(error.status, error.payload)
        except (ValueError, TypeError, KeyError, OSError) as error:
            return self.reply(400, {'error': str(error)})

    def do_PUT(self):
        if not self.trusted() or self.headers.get('X-FM-App') != '1':
            return self.reply(403, {'error': 'Origen no permitido.'})
        if self.path != '/api/import':
            return self.reply(404, {'error': 'No encontrado.'})
        state, job_id = self.server.state, None
        state.wait_restored()
        try:
            length = int(self.headers.get('Content-Length', '0'))
            if not 1000 <= length <= MAX_SAVE:
                return self.reply(413, {'error': 'Elegí una partida .fm de hasta 400 MB.'})
            filename = unquote(self.headers.get('X-FM-Filename', 'Partida.fm')).replace('\\','/').rsplit('/',1)[-1][:200]
            if not filename.lower().endswith('.fm'):
                raise ValueError('Elegí una partida .fm.')
            job_id = state.reserve('uploading', 'Recibiendo archivo…')
            if job_id is None:
                return self.reply(409, {'error': 'Ya hay una importación en curso.'})
            folder = state.store.folder(job_id)
            folder.mkdir(parents=True)
            source = folder/'save.fm'
            self.connection.settimeout(90)
            with source.open('wb') as stream:
                remaining = length
                while remaining:
                    chunk = self.rfile.read(min(1024*1024, remaining))
                    if not chunk:
                        raise ValueError('La carga se interrumpió.')
                    stream.write(chunk); remaining -= len(chunk)
            state._validate_save(source)
            from datetime import datetime, timezone
            atomic_json(folder/'import.json', {'filename': filename, 'imported_at': datetime.now(timezone.utc).isoformat()})
            state.executor.submit(state.import_save, job_id, source, folder)
            return self.reply(202, {'job_id': job_id})
        except (ValueError, OSError, RuntimeError) as error:
            if job_id:
                state.progress(job_id, 'error', str(error))
            return self.reply(400, {'error': str(error)})


def create_app_server(port=8765, enable_watcher=True, storage=STORAGE, config_file=None, start_watcher=True, async_restore=False):
    state = AppState(storage, async_restore=async_restore)
    try:
        server = ThreadingHTTPServer(('127.0.0.1', port), Handler)
    except Exception:
        state.close()
        raise
    server.daemon_threads = True
    server.state = state
    server.metrics_lock = threading.RLock()
    server.latencies = deque(maxlen=500)
    server.idempotency_cache = OrderedDict()
    server.request_shutdown = server.shutdown
    server.request_activate = None
    server.watcher = SaveWatcher(state, config_file) if enable_watcher else None
    if server.watcher and start_watcher:
        server.watcher.start()
    return server


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument('--port', type=int, default=8765)
    parser.add_argument('--open', action='store_true')
    parser.add_argument('--no-sync', action='store_true')
    args = parser.parse_args()
    server = create_app_server(args.port, not args.no_sync)
    print(f'Touchline: http://127.0.0.1:{server.server_port}', flush=True)
    if args.open:
        threading.Timer(.7, lambda: webbrowser.open(f'http://127.0.0.1:{server.server_port}/')).start()
    try:
        server.serve_forever()
    except KeyboardInterrupt:
        pass
    finally:
        if server.watcher:
            server.watcher.stop()
        server.state.close()
        server.server_close()


if __name__ == '__main__':
    main()
