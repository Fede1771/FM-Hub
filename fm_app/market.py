"""Visible-attribute market search and budget-constrained joint recruitment."""
from fm_app.solver_support import time_budget, check_outcome
import math
import unicodedata

from fm_app.recommendations import profile, POS_CODES_ES, simulate_formation
from fm_app.matchday import evaluate_slot, integer
from fm_app.tactics import STYLES, FORMATIONS_BY_ID, ATTRS


def amount(value, label, optional=False):
    if optional and value in (None, ''):
        return None
    if type(value) not in (int, float) or not math.isfinite(value) or not 0 <= value <= 10_000_000_000:
        raise ValueError(label+': indicá un importe entre 0 y 10.000.000.000.')
    return value


def scout_player(row):
    attributes, positions = row.get('attributes'), row.get('positions')
    if not isinstance(attributes, dict) or any(type(attributes.get(k)) is not int or not 1 <= attributes[k] <= 20 for k in ATTRS):
        return None
    if not isinstance(positions, dict) or any(type(v) is not int or not 1 <= v <= 20 for v in positions.values()):
        return None
    return {**row, 'team_slot': -1, 'attributes': attributes, 'positions': positions}


def normalized(text):
    return ''.join(c for c in unicodedata.normalize('NFD', str(text)) if not unicodedata.combining(c)).lower()


from collections import OrderedDict
import threading

_MARKET_PROFILE_CACHE = OrderedDict()
_MARKET_CACHE_LOCK = threading.Lock()
_MARKET_CACHE_MAX = 8
_COMPACT_MARKET_KEYS = ('uid', 'name', 'club_name', 'age', 'position_primary', 'best_role', 'best_role_id', 'score', 'similarity', 'transfer_value', 'wage', 'natural_positions', 'scoring_style')


def _get_market_index(data, style):
    dataset_id = data.get('id')
    if not dataset_id:
        return None
    key = (dataset_id, style)
    with _MARKET_CACHE_LOCK:
        cached = _MARKET_PROFILE_CACHE.get(key)
        if cached is not None:
            _MARKET_PROFILE_CACHE.move_to_end(key)
            return cached
    entries = []
    aliases = {'DFI':'LTI','DFD':'LTD','MPC':'MP','MPI':'EXI','MPD':'EXD'}
    for original in data.get('scouting', []):
        norm_text = normalized(original['name']+' '+str(original.get('club_name', '')))
        raw_pos = set(original.get('natural_positions') or []) | {original.get('position_primary')}
        norm_pos = {aliases.get(p, POS_CODES_ES.get(p, p)) for p in raw_pos if p}
        row = dict(original)
        if style == 'possession' and row.get('scoring_style') == 'possession' and row.get('score') is not None:
            pass
        else:
            player = scout_player(row)
            if player:
                prof = profile(player, style)
                row.update(score=prof['score'], best_role=prof['role_name'], best_role_id=prof['best_role'], scoring_style=style)
            elif row.get('scoring_style') != style:
                row['score'] = None
        entries.append((norm_text, norm_pos, row))
    with _MARKET_CACHE_LOCK:
        _MARKET_PROFILE_CACHE[key] = entries
        while len(_MARKET_PROFILE_CACHE) > _MARKET_CACHE_MAX:
            _MARKET_PROFILE_CACHE.popitem(last=False)
    return entries


def search_market(data, params):
    query = params.get('query', '')
    if not isinstance(query, str) or len(query) > 120:
        raise ValueError('La búsqueda admite hasta 120 caracteres.')
    age_min = integer(params.get('age_min', 16), 'Edad mínima', 12, 65)
    age_max = integer(params.get('age_max', 40), 'Edad máxima', 12, 65)
    if age_min > age_max:
        raise ValueError('La edad mínima supera a la máxima.')
    max_wage = amount(params.get('max_wage'), 'Salario máximo', True)
    max_value = amount(params.get('max_value'), 'Valor máximo', True)
    position, style = params.get('position', 'all'), params.get('style', 'possession')
    if style not in STYLES or position not in {'all', *POS_CODES_ES.values(), *POS_CODES_ES.keys(), 'DFI', 'DFD', 'MPC', 'MPI', 'MPD'}:
        raise ValueError('Posición o estilo desconocido.')
    norm_query = normalized(query) if query else ''
    aliases = {'DFI':'LTI','DFD':'LTD','MPC':'MP','MPI':'EXI','MPD':'EXD'}
    requested = aliases.get(position, POS_CODES_ES.get(position, position))
    compact = bool(params.get('compact'))
    index = _get_market_index(data, style)
    rows = []
    if index is not None:
        for norm_text, norm_pos, cached_row in index:
            if norm_query and norm_query not in norm_text:
                continue
            age = cached_row.get('age')
            if age is None or not age_min <= age <= age_max:
                continue
            if max_wage is not None and (cached_row.get('wage') is None or cached_row['wage'] > max_wage):
                continue
            if max_value is not None and (cached_row.get('transfer_value') is None or cached_row['transfer_value'] > max_value):
                continue
            if position != 'all' and requested not in norm_pos:
                continue
            rows.append(dict(cached_row))
    else:
        for original in data.get('scouting', []):
            if norm_query and norm_query not in normalized(original['name']+' '+str(original.get('club_name', ''))):
                continue
            age = original.get('age')
            if age is None or not age_min <= age <= age_max:
                continue
            if max_wage is not None and (original.get('wage') is None or original['wage'] > max_wage):
                continue
            if max_value is not None and (original.get('transfer_value') is None or original['transfer_value'] > max_value):
                continue
            positions = set(original.get('natural_positions') or []) | {original.get('position_primary')}
            if position != 'all' and requested not in {aliases.get(p, POS_CODES_ES.get(p, p)) for p in positions}:
                continue
            row = dict(original)
            if not (style == 'possession' and row.get('scoring_style') == 'possession' and row.get('score') is not None):
                player = scout_player(row)
                if player:
                    prof = profile(player, style)
                    row.update(score=prof['score'], best_role=prof['role_name'], best_role_id=prof['best_role'], scoring_style=style)
                elif row.get('scoring_style') != style:
                    row['score'] = None
            rows.append(row)
    similarity = None
    if params.get('similar_uid') not in (None, ''):
        from fm_app.similarity import rank_similar
        uid = integer(params['similar_uid'], 'Jugador de referencia', 1, 2**63-1)
        rows, similarity = rank_similar(data, rows, uid, params.get('similar_mode', 'level'))
    else:
        rows.sort(key=lambda r: (-(r.get('score') if r.get('score') is not None else -1), r['name']))
    total = len(rows)
    has_page = 'limit' in params or 'offset' in params
    page_meta = {}
    if has_page:
        offset = integer(params.get('offset', 0), 'Desplazamiento', 0, 1000000)
        limit = integer(params.get('limit', 100), 'Límite', 1, 500)
        rows = rows[offset:offset+limit]
        page_meta = {'total': total, 'offset': offset, 'limit': limit, 'has_more': offset + limit < total}
    if compact:
        rows = [{k: r.get(k) for k in _COMPACT_MARKET_KEYS} for r in rows]
    return {'dataset_id': data['id'], 'career_id': data['career_id'], 'rows': rows,
            'count': total, **page_meta, 'similarity': similarity, 'source': data.get('scouting_source', {}), 'style': style,
            'limits': 'El índice de mercado evalúa el encaje individual con posesión para el estilo elegido. Disponibilidad, conocimiento del ojeador, elegibilidad, precio negociado y moneda deben confirmarse en FM. Los importes conservan la unidad monetaria de los datos de origen.'}


def plan_recruitment(data, params):
    seconds = time_budget(params, 5)
    from ortools.sat.python import cp_model
    budget = amount(params.get('budget'), 'Presupuesto de fichajes')
    wage_limit = amount(params.get('wage_budget'), 'Presupuesto salarial semanal adicional', True)
    maximum = integer(params.get('max_signings', 2), 'Máximo de incorporaciones', 0, 3)
    formation, style = params.get('formation', '433'), params.get('style', 'possession')
    if formation not in FORMATIONS_BY_ID or style not in STYLES:
        raise ValueError('Formación o estilo desconocido.')
    targets = params.get('positions', [])
    if not isinstance(targets, list) or not 1 <= len(targets) <= 3 or any(p not in {s['ip_position'] for s in FORMATIONS_BY_ID[formation]['slots']} for p in targets):
        raise ValueError('Elegí entre uno y tres puestos del esquema.')
    primary = params.get('primary_slot', data['default_primary_slot'])
    if type(primary) is not int or primary not in data['slots']:
        raise ValueError('Grupo principal inválido.')
    excluded = params.get('excluded', [])
    valid = {p['uid'] for p in data['players']}
    if not isinstance(excluded, list) or any(type(uid) is not int or uid not in valid for uid in excluded):
        raise ValueError('Jugadores excluidos inválidos.')
    base = simulate_formation(data, formation, style, primary, excluded)
    slots = FORMATIONS_BY_ID[formation]['slots']
    indices = []
    for position in dict.fromkeys(targets):
        matches = [i for i, slot in enumerate(slots) if slot['ip_position'] == position]
        indices.append(min(matches, key=lambda i: base['lineup'][i]['score']))
    fixed = {p['uid'] for i, p in enumerate(base['lineup']) if i not in indices}
    own = [p for p in data['players'] if p['team_slot'] == primary and p['uid'] not in fixed and p['uid'] not in excluded]
    quotes = params.get('quotes', {})
    if not isinstance(quotes, dict) or len(quotes) > 2500:
        raise ValueError('Valores de referencia inválidos.')
    market, costs, wages, unknown_prices = [], {}, {}, 0
    for row in data.get('scouting', []):
        p = scout_player(row)
        if not p or p['uid'] in valid:
            continue
        quote = quotes.get(str(p['uid']), row.get('transfer_value'))
        if quote is None:
            unknown_prices += 1; continue
        cost = amount(quote, 'Valor de referencia')
        wage = amount(row.get('wage'), 'Salario de referencia', True)
        if cost > budget or (wage_limit is not None and (wage is None or wage > wage_limit)):
            continue
        if not any(p['positions'].get(slots[i]['ip_position'].lower(), 1) >= 15 for i in indices):
            continue
        market.append(p); costs[p['uid']] = math.ceil(cost); wages[p['uid']] = math.ceil(wage) if wage is not None else None
    market.sort(key=lambda p: (-max(evaluate_slot(p, slots[i], style)[2] for i in indices), p['uid']))
    market = market[:100]
    pool = own+market
    choices = {(p['uid'], i): evaluate_slot(p, slots[i], style) for p in pool for i in indices}
    model = cp_model.CpModel(); x, buy = {}, {}
    for p in pool:
        variables = []
        for i in indices:
            value = model.new_bool_var(f'x_{p["uid"]}_{i}'); x[p['uid'], i] = value; variables.append(value)
            if p['positions'].get(slots[i]['ip_position'].lower(), 1) < 10:
                model.add(value == 0)
        model.add(sum(variables) <= 1)
        if p['uid'] in costs:
            purchase = model.new_bool_var('buy_'+str(p['uid'])); buy[p['uid']] = purchase
            model.add(sum(variables) == purchase)
    for i in indices:
        model.add(sum(x[p['uid'], i] for p in pool) == 1)
    total = sum(costs[uid]*v for uid, v in buy.items())
    model.add(total <= math.floor(budget)); model.add(sum(buy.values()) <= maximum)
    if wage_limit is not None:
        model.add(sum(math.ceil(wages[uid] or 0)*v for uid, v in buy.items()) <= math.floor(wage_limit))
    quality = sum(round(choices[uid, i][2]*100)*v for (uid, i), v in x.items())
    model.maximize(quality*(math.floor(budget)+1)-total)
    solver = cp_model.CpSolver(); solver.parameters.max_time_in_seconds = seconds; solver.parameters.num_search_workers = 1
    status = solver.solve(model)
    check_outcome(status, seconds, 'No hay una combinación compatible con este presupuesto y los puestos seleccionados.')
    changes, purchases = [], []
    for i in indices:
        p = next(p for p in pool if solver.value(x[p['uid'], i]))
        old = base['lineup'][i]; new_score = choices[p['uid'], i][2]
        changes.append({'position': slots[i]['ip_position'], 'uid': p['uid'], 'name': p['name'],
                        'previous_uid': old['uid'], 'previous_name': next(q['name'] for q in own if q['uid'] == old['uid']),
                        'before': old['score'], 'after': round(new_score, 1), 'gain': round(new_score-old['score'], 1)})
        if p['uid'] in buy:
            purchases.append({'uid': p['uid'], 'name': p['name'], 'cost': costs[p['uid']], 'wage': wages[p['uid']]})
    spent = sum(p['cost'] for p in purchases)
    return {'dataset_id': data['id'], 'career_id': data['career_id'], 'solver': 'OR-Tools CP-SAT',
            'optimal': status == cp_model.OPTIMAL, 'purchases': purchases, 'changes': changes,
            'spent': spent, 'remaining': round(budget-spent, 2),
            'additional_wages': sum(p['wage'] for p in purchases) if all(p['wage'] is not None for p in purchases) else None,
            'lineup_gain': round(sum(c['gain'] for c in changes)/11, 2), 'unknown_prices': unknown_prices,
            'evaluated_market_candidates': len(market),
            'limits': 'Optimización conjunta sobre hasta 100 candidatos compatibles del mercado exportado. Los demás puestos del once base quedan fijos y cada jugador ocupa un solo puesto. Se usan valores y salarios de referencia, no precios de negociación. Inscripción, elegibilidad, cláusulas, comisiones y voluntad de fichar deben confirmarse en FM. Cero incorporaciones puede ser la mejor opción.'}
