"""Availability and provenance of contracts and scouting; unknown is never zero."""
from datetime import date
from pathlib import Path
import hashlib
import math

from fm_app.storage import atomic_json, read_json


def normalize_scouts(rows):
    result = []
    for item in rows:
        if not isinstance(item, dict) or type(item.get('uid')) is not int or not isinstance(item.get('name'), str):
            continue
        row = dict(item)
        for key in ('score', 'age', 'wage', 'transfer_value'):
            value = row.get(key)
            row[key] = value if type(value) in (int, float) and math.isfinite(value) and value >= 0 else None
        row['club_name'] = row.get('club_name') if isinstance(row.get('club_name'), str) else 'Club sin verificar'
        row['best_role'] = row.get('best_role') if isinstance(row.get('best_role'), str) else 'Rol sin calcular'
        row['natural_positions'] = [p for p in row.get('natural_positions', []) if isinstance(p, str)] if isinstance(row.get('natural_positions'), list) else []
        result.append(row)
    return result


def scouting_fingerprint(data):
    cached = data.get('_scouting_fp')
    if cached:
        return cached
    import json
    digest = hashlib.sha256(json.dumps(data.get('scouting', []), sort_keys=True, ensure_ascii=False).encode()).hexdigest()
    data['_scouting_fp'] = digest
    return digest


def contract_report(players, game_date):
    alerts, unknown = [], []
    try:
        today = date.fromisoformat(game_date)
    except (ValueError, TypeError):
        today = None
    for player in players:
        contract = player.get('contract') or {}
        try:
            end = date.fromisoformat(contract.get('end'))
            if today is None:
                raise ValueError('Sin fecha de partida')
        except (ValueError, TypeError):
            unknown.append({'player_uid': player['uid'], 'player_name': player['name'],
                            'team_slot': player.get('team_slot'),
                            'reason': 'Fecha de vencimiento o fecha de partida no disponible.'})
            continue
        days = (end - today).days
        months = max(0, round(days / 30.4))
        urgency = 'danger' if months <= 10 else 'warning' if months <= 22 else 'info'
        action = ('Revisar renovación o venta y las reglas de negociación de la competición.' if urgency == 'danger'
                  else 'Evaluar una renovación anticipada.' if urgency == 'warning'
                  else 'Sin alerta de vencimiento con la fecha disponible.')
        if contract.get('has_extension_option'):
            action += ' Hay una opción de extensión del club; verificá su duración y condiciones en FM.'
        alerts.append({'player_uid': player['uid'], 'player_name': player['name'],
                       'team_slot': player.get('team_slot'), 'wage': contract.get('wage'),
                       'contract_end': end.isoformat(), 'months_remaining': months, 'days_remaining': days,
                       'has_extension_option': contract.get('has_extension_option', False),
                       'urgency': urgency, 'badge': 'Vencido' if days < 0 else 'Próximo a vencer' if urgency == 'danger' else 'Revisar renovación' if urgency == 'warning' else 'En término',
                       'action': action, 'transfer_value': player.get('transfer_value')})
    alerts.sort(key=lambda item: (item['days_remaining'], -(item['transfer_value'] or 0)))
    return alerts, {'total': len(players), 'evaluated': len(alerts), 'unknown': len(unknown),
                    'unknown_players': unknown, 'game_date_available': today is not None}


def scouting_report(folder, career_id, report, storage=None):
    """Reuse only a provenance-stamped snapshot of this same career, never a global cache."""
    folder = Path(folder)
    source_file = folder / 'scouting.json'
    stamp_file = folder / 'scouting_source.json'
    # Ad-hoc exports and synthetic fixtures need not have imports/UUID/output.
    # Never let their cache escape the containing export directory.
    from fm_app.storage import valid_import_id
    cache_root = Path(storage) if storage is not None else (folder.parent.parent if valid_import_id(folder.parent.name) or folder.parent.parent.name == 'imports' else folder.parent)
    cache_dir = cache_root / 'scouting_by_career'
    cache_file = cache_dir / (hashlib.sha256(career_id.encode()).hexdigest() + '.json')
    stamp = read_json(stamp_file, {})
    if not isinstance(stamp, dict):
        stamp = {}
    cached = read_json(cache_file, {})
    if not isinstance(cached, dict) or cached.get('career_id') != career_id:
        cached = {}
    rows = read_json(source_file)
    origin, source_date, source_dataset = 'unavailable', None, None
    # Old copies without provenance are accepted only when an extraction log confirms
    # that this import produced scouting. A legacy global-cache copy is unverified.
    validation_fields = report.get('exported_files', [])
    extracted = isinstance(validation_fields, (dict, list)) and 'scouting.json' in validation_fields
    fresh = stamp.get('career_id') == career_id and stamp.get('dataset_id') == report.get('save_sha256', '')[:16]
    if isinstance(rows, list) and (fresh or extracted):
        origin = 'snapshot'
        source_date, source_dataset = report.get('game_date'), report.get('save_sha256', '')[:16]
        entry = {'career_id': career_id, 'date': source_date, 'dataset_id': source_dataset, 'players': rows}
        try:
            atomic_json(cache_file, entry)
        except OSError:
            pass  # Data remains usable when the cache cannot be written.
    elif isinstance(cached.get('players'), list):
        rows, origin = cached['players'], cached.get('origin', 'career_cache')
        source_date, source_dataset = cached.get('date'), cached.get('dataset_id')
    else:
        legacy = isinstance(rows, list) and bool(rows)
        rows = []
        if legacy:
            origin = 'unverified_legacy'
    rows = normalize_scouts(rows)
    return rows, {'origin': origin, 'date': source_date, 'dataset_id': source_dataset,
                  'career_id': career_id, 'count': len(rows),
                  'selection': stamp.get('selection') if fresh else None,
                  'total_external': stamp.get('total_external') if fresh else None,
                  'legacy_available': origin == 'unverified_legacy' or (cache_root.parent / 'scouting_cache.json').is_file()}


def legacy_scouting(storage, current_folder):
    candidates = [('legacy_cache', Path(storage).parent / 'scouting_cache.json')]
    if current_folder:
        candidates.insert(0, ('snapshot', Path(current_folder) / 'output/scouting.json'))
    for source_id, path in candidates:
        rows = read_json(path)
        if isinstance(rows, list) and rows:
            rows = normalize_scouts(rows)
            if rows:
                return {'source_id': source_id, 'players': rows, 'date': None, 'verified': False}
    return {'source_id': None, 'players': [], 'date': None, 'verified': False}


def link_legacy_scouting(storage, data, legacy):
    if not legacy.get('players'):
        raise ValueError('No hay datos anteriores de ojeo para vincular.')
    path = Path(storage) / 'scouting_by_career' / (hashlib.sha256(data['career_id'].encode()).hexdigest() + '.json')
    atomic_json(path, {'career_id': data['career_id'], 'players': legacy['players'],
                      'date': None, 'dataset_id': None, 'origin': 'manual_link'})
