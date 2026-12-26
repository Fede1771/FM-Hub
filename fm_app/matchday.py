"""Explainable match-day and joint three-fixture planning with CP-SAT."""
from datetime import date, timedelta

from fm_app.fm26 import ROLES
from fm_app.tactics import FORMATIONS_BY_ID, STYLES
from fm_app.recommendations import slot_choices, role_score
from fm_app.performance import upcoming, fixture_view, observations, player_performance
from fm_app.solver_support import time_budget, check_outcome


def integer(value, label, low, high):
    if type(value) is not int or not low <= value <= high:
        raise ValueError(f'{label}: elegí un valor entre {low} y {high}.')
    return value


def identifiers(value, valid, label, maximum=100):
    if not isinstance(value, list) or len(value) > maximum or any(type(uid) is not int or uid not in valid for uid in value):
        raise ValueError(label+' contiene jugadores inválidos.')
    return set(value)


def specifications(data, params):
    style = params.get('style', 'possession')
    if style not in STYLES:
        raise ValueError('Estilo desconocido.')
    draft = params.get('draft')
    if draft is not None:
        from fm_app.current_tactic import audit_tactic
        audited = audit_tactic(data, {**draft, 'confirmed': True})
        slots = []
        for index, row in enumerate(draft['lineup']):
            slots.append({'id': str(index), 'ip_position': row['ip_position'], 'oop_position': row['oop_position'],
                          'role': row['ip_role'], 'defend': row['oop_role']})
        return slots, draft.get('style', style), audited['name']
    formation = params.get('formation', '433')
    if formation not in FORMATIONS_BY_ID:
        raise ValueError('Elegí un esquema válido.')
    return FORMATIONS_BY_ID[formation]['slots'], style, FORMATIONS_BY_ID[formation]['name']


def evaluate_slot(player, slot, style):
    if slot['role'] in ROLES:
        ip = {'id': slot['role'], 'position': slot['ip_position'], 'score': role_score(player, slot['role'], style, slot['ip_position'])}
        oop = {'id': slot['defend'], 'position': slot['oop_position'], 'score': role_score(player, slot['defend'], style, slot['oop_position'])}
        return ip, oop, round(.8*ip['score']+.2*oop['score'], 2)
    return slot_choices(player, slot, style)


def readiness(data, player, fixture, overrides=None, indexed=None):
    override = (overrides or {}).get(str(player['uid']), 'auto')
    if override not in ('auto', 'available', 'unavailable'):
        raise ValueError('Estado manual de disponibilidad inválido.')
    warnings, blocks = [], []
    if indexed is not None:
        injuries_by_uid, suspensions_by_uid = indexed
        player_injuries = injuries_by_uid.get(player['uid'], ())
        player_suspensions = suspensions_by_uid.get(player['uid'], ())
    else:
        player_injuries = (r for r in data.get('football', {}).get('injuries', []) if r.get('player_uid') == player['uid'])
        player_suspensions = (r for r in data.get('football', {}).get('suspensions', []) if r.get('player_uid') == player['uid'])
    for row in player_injuries:
        if row.get('kind') == 'typed' and row.get('date') and row['date'] > fixture['date']:
            blocks.append('Lesión registrada: regreso previsto '+row['date'])
    for row in player_suspensions:
        if row.get('competition_id') is not None and row['competition_id'] == fixture.get('competition_id'):
            blocks.append('Posible sanción en esta competición; confirmar en FM')
        else:
            warnings.append('Hay una sanción registrada con otro ámbito; confirmar su vigencia en FM')
    condition, sharpness = player.get('condition'), player.get('sharpness')
    if condition is None:
        warnings.append('Condición física no disponible')
    elif condition < 70:
        blocks.append('Condición física menor a 70 % en el guardado')
    elif condition < 90:
        warnings.append('Condición física para revisar: '+str(condition)+' %')
    if sharpness is None:
        warnings.append('Ritmo de competición no disponible')
    elif sharpness < 80:
        warnings.append('Ritmo de competición para revisar: '+str(sharpness)+' %')
    if override == 'unavailable':
        blocks = ['No disponible, confirmado manualmente']
    elif override == 'available':
        warnings += ['Disponible, confirmado manualmente', *blocks]
        blocks = []
    return {'available': not blocks, 'blocks': blocks, 'warnings': warnings,
            'condition': condition, 'sharpness': sharpness, 'manual': override}


def plan_matches(data, params):
    from ortools.sat.python import cp_model
    seconds = time_budget(params, 6)
    count = integer(params.get('count', 1), 'Partidos', 1, 3)
    fixtures = upcoming(data, count)
    if not fixtures:
        raise ValueError('No hay próximos partidos legibles. Actualizá la lectura de la partida.')
    slots, style, name = specifications(data, params)
    valid = {p['uid'] for p in data['players']}
    excluded = identifiers(params.get('excluded', []), valid, 'Exclusiones')
    required = identifiers(params.get('required', []), valid, 'Titulares fijos', 11)
    rested = identifiers(params.get('rested', []), valid, 'Descansos')
    youth_starts = integer(params.get('youth_starts', 0), 'Titularidades sub-21 mínimas', 0, 9)
    max_starts = integer(params.get('max_starts', 3), 'Máximo de titularidades por jugador', 1, 3)
    primary = params.get('primary_slot', data['default_primary_slot'])
    if type(primary) is not int or primary not in data['slots']:
        raise ValueError('Grupo principal inválido.')
    include_youth = params.get('include_youth', False)
    if type(include_youth) is not bool:
        raise ValueError('La inclusión de juveniles debe ser verdadera o falsa.')
    overrides = params.get('availability', {})
    importance = params.get('importance', {})
    if not isinstance(overrides, dict) or any(str(uid) not in {str(x) for x in valid} for uid in overrides) or not isinstance(importance, dict):
        raise ValueError('Disponibilidad o importancia inválida.')
    if required & (rested | excluded):
        raise ValueError('Un titular fijo está marcado para descansar o excluido. Corregí esa contradicción.')
    players = [p for p in data['players'] if p['uid'] not in excluded and
               (p['team_slot'] == primary or ((include_youth or youth_starts > 0) and p.get('age') is not None and p['age'] <= 21))]
    since = (date.fromisoformat(data['date'])-timedelta(days=14)).isoformat()
    load = {r['uid']: r for r in player_performance(data, [r for r in observations(data) if r['date'] >= since])}
    if not required <= {p['uid'] for p in players}:
        raise ValueError('Hay un titular fijo fuera del grupo incluido.')
    if len(players) < 11:
        raise ValueError('No hay suficientes jugadores incluidos para completar el once.')
    choices = {(p['uid'], s): evaluate_slot(p, slot, style) for p in players for s, slot in enumerate(slots)}
    injuries_by_uid, suspensions_by_uid = {}, {}
    for row in data.get('football', {}).get('injuries', []):
        injuries_by_uid.setdefault(row.get('player_uid'), []).append(row)
    for row in data.get('football', {}).get('suspensions', []):
        suspensions_by_uid.setdefault(row.get('player_uid'), []).append(row)
    indexed_availability = (injuries_by_uid, suspensions_by_uid)
    players_by_uid = {p['uid']: p for p in players}
    model = cp_model.CpModel()
    selected, starts, states, terms = {}, {}, {}, []
    for f, fixture in enumerate(fixtures):
        weight_name = importance.get(match_key_for(fixture), 'medium')
        if weight_name not in ('high', 'medium', 'low'):
            raise ValueError('Importancia del partido desconocida.')
        weight = {'high': 130, 'medium': 100, 'low': 80}[weight_name]
        for p in players:
            uid = p['uid']
            states[uid, f] = readiness(data, p, fixture, overrides, indexed=indexed_availability)
            states[uid, f]['recent_minutes'] = load.get(uid, {}).get('minutes')
            states[uid, f]['recent_reports'] = load.get(uid, {}).get('reports', 0)
            if states[uid, f]['recent_minutes'] is not None:
                states[uid, f]['warnings'].append(f"Carga observada: {states[uid, f]['recent_minutes']} minutos en {states[uid, f]['recent_reports']} informes de los últimos 14 días; cobertura parcial posible")
            variables = []
            for s, slot in enumerate(slots):
                x = model.new_bool_var(f'x_{uid}_{f}_{s}')
                selected[uid, f, s] = x; variables.append(x)
                compatible = p['positions'].get('gk', 1) >= 10 if slot['ip_position'] == 'GK' else max(p['positions'].get(slot['ip_position'].lower(), 1), p['positions'].get(slot['oop_position'].lower(), 1)) >= 10
                if not compatible or not states[uid, f]['available'] or (f == 0 and uid in rested):
                    model.add(x == 0)
                technical = choices[uid, s][2]
                penalty = (max(0, 90-p['condition'])*.15 if p.get('condition') is not None else 0)
                penalty += max(0, 80-p['sharpness'])*.05 if p.get('sharpness') is not None else 0
                terms.append(round(max(0, technical-penalty)*weight)*x)
            start = model.new_bool_var(f'start_{uid}_{f}')
            model.add(sum(variables) == start); starts[uid, f] = start
            if f == 0 and uid in required:
                model.add(start == 1)
        for s in range(11):
            model.add(sum(selected[p['uid'], f, s] for p in players) == 1)
    for p in players:
        model.add(sum(starts[p['uid'], f] for f in range(len(fixtures))) <= max_starts)
        for f in range(1, len(fixtures)):
            gap = (date.fromisoformat(fixtures[f]['date'])-date.fromisoformat(fixtures[f-1]['date'])).days
            if gap <= 3:
                consecutive = model.new_bool_var(f'consecutive_{p["uid"]}_{f}')
                model.add(consecutive >= starts[p['uid'], f-1]+starts[p['uid'], f]-1)
                terms.append(-400*consecutive)  # Four index points, not a medical risk probability.
    youth = [starts[p['uid'], f] for p in players if p.get('age') is not None and p['age'] <= 21 for f in range(len(fixtures))]
    model.add(sum(youth) >= youth_starts)
    model.maximize(sum(terms))
    solver = cp_model.CpSolver(); solver.parameters.max_time_in_seconds = seconds; solver.parameters.num_search_workers = 1
    status = solver.solve(model)
    check_outcome(status, seconds, 'No hay un plan compatible con las restricciones. Revisá fijos, descansos, disponibles, máximo de titularidades y minutos juveniles.')
    games, participation = [], {p['uid']: 0 for p in players}
    for f, fixture in enumerate(fixtures):
        lineup = []
        for s, slot in enumerate(slots):
            p = next(p for p in players if solver.value(selected[p['uid'], f, s]))
            ip, oop, technical = choices[p['uid'], s]; participation[p['uid']] += 1
            lineup.append({'uid': p['uid'], 'name': p['name'], 'position': slot['ip_position'],
                           'ip_role': ROLES[ip['id']]['name'], 'oop_role': ROLES[oop['id']]['name'],
                           'technical_score': technical, 'availability': states[p['uid'], f]})
        games.append({**fixture_view(fixture, data.get('club_uid')), 'lineup': lineup,
                      'technical_score': round(sum(r['technical_score'] for r in lineup)/11, 1)})
    first_states = [{'uid': p['uid'], 'name': p['name'], **states[p['uid'], 0]} for p in players]
    return {'dataset_id': data['id'], 'career_id': data['career_id'], 'name': name, 'style': style,
            'solver': 'OR-Tools CP-SAT', 'optimal': status == cp_model.OPTIMAL, 'games': games,
            'availability': first_states, 'participation': [{'uid': uid, 'name': players_by_uid[uid]['name'], 'starts': n} for uid, n in participation.items()],
            'limits': 'Propuesta heurística. El encaje técnico mantiene 80 % CP y 20 % SP. Se descuentan 0,15 puntos por cada punto de condición menor a 90 y 0,05 por ritmo menor a 80; se penalizan titularidades consecutivas con hasta tres días entre partidos. Usa el estado físico del guardado y no simula recuperación ni probabilidades de lesión. Confirmá disponibilidad e inscripción en FM; las sanciones registradas pueden estar desactualizadas.'}


def match_key_for(fixture):
    from fm_app.football_data import match_key
    return match_key(fixture)
