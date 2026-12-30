"""Retain observed match reports by career and compare measured performance."""
from datetime import date
import hashlib
import math
from pathlib import Path

from fm_app.football_data import match_key
from fm_app.storage import atomic_json, read_json

METRICS = ('xg_for', 'xg_against', 'shots_for', 'shots_against', 'possession', 'pass_completion')


def numeric(value):
    return value if type(value) in (int, float) and math.isfinite(value) and value >= 0 else None


def upcoming(data, limit=3):
    rows = data.get('football', {}).get('fixtures', [])
    today = data.get('date')
    return sorted((r for r in rows if not r.get('played') and r.get('date') and today and r['date'] >= today),
                  key=lambda r: (r['date'], r.get('kick_off_time') or '', match_key(r)))[:limit]


def fixture_view(row, club_uid):
    home = row.get('home_club_uid') == club_uid
    opponent = row.get('away_club_name' if home else 'home_club_name')
    return {'id': match_key(row), 'date': row.get('date'), 'kick_off_time': row.get('kick_off_time'),
            'competition_id': row.get('competition_id'),
            'competition': row.get('competition_name') or f"Competición #{row.get('competition_id', '?')}",
            'opponent': opponent or 'Rival sin identificar', 'venue': 'Local' if home else 'Visitante',
            'goals_for': numeric(row.get('home_goals' if home else 'away_goals')),
            'goals_against': numeric(row.get('away_goals' if home else 'home_goals')),
            'home_team_id': row.get('home_team_id'), 'away_team_id': row.get('away_team_id'),
            'own_team_id': row.get('home_team_id' if home else 'away_team_id'),
            'opponent_team_id': row.get('away_team_id' if home else 'home_team_id')}


def observations(data, retained=None):
    football = data.get('football', {})
    club = data.get('club_uid', football.get('club_uid'))
    stats = {}
    for row in football.get('team_stats', []):
        stats.setdefault(match_key(row), {})[row.get('team_id')] = row
    result = []
    for fixture in football.get('fixtures', []):
        if not fixture.get('played') or not fixture.get('date') or fixture['date'] > data.get('date', ''):
            continue
        row = fixture_view(fixture, club)
        pair = stats.get(row['id'], {})
        own, other = pair.get(row['own_team_id'], {}), pair.get(row['opponent_team_id'], {})
        metrics = {'xg_for': numeric(own.get('expected_goals')), 'xg_against': numeric(other.get('expected_goals')),
                   'shots_for': numeric(own.get('shots')), 'shots_against': numeric(other.get('shots')),
                   'possession': numeric(own.get('possession_percent')), 'pass_completion': None}
        attempts, completed = numeric(own.get('passes_attempted')), numeric(own.get('passes_completed'))
        if attempts and completed is not None and completed <= attempts:
            metrics['pass_completion'] = round(100*completed/attempts, 2)
        old = (retained or {}).get(row['id'], {})
        same_score = (row['goals_for'] is not None and row['goals_against'] is not None and
                      row['goals_for'] == old.get('goals_for') and row['goals_against'] == old.get('goals_against'))
        borrowed = []
        sources = {key: data['id'] for key in METRICS if metrics[key] is not None}
        if same_score:
            for key in METRICS:
                if metrics[key] is None and numeric(old.get('metrics', {}).get(key)) is not None:
                    metrics[key] = old['metrics'][key]; borrowed.append(key)
                    sources[key] = old.get('metric_sources', {}).get(key, old.get('observed_dataset_id'))
        result.append({**row, 'metrics': metrics, 'retained_metrics': borrowed,
                       'metric_sources': sources,
                       'observed_dataset_id': data['id'], 'reader_version': football.get('reader_version')})
    return sorted(result, key=lambda r: (r['date'], r['id']))


class PerformanceStore:
    def __init__(self, storage):
        self.root = Path(storage)/'performance'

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
            return cached[1]
        value = read_json(path)
        if value is None and not path.exists():
            return {'schema_version': 1, 'career_id': data['career_id'], 'matches': {}}
        if not isinstance(value, dict) or value.get('career_id') != data['career_id'] or value.get('schema_version') != 1 or not isinstance(value.get('matches'), dict):
            raise ValueError('El archivo de rendimiento no se pudo leer; se conserva para recuperarlo.')
        cache[str(path)] = (mtime, value)
        return value

    def ingest(self, data):
        value = self.read(data)
        for row in observations(data, value['matches']):
            value['matches'][row['id']] = row
        ordered = sorted(value['matches'].values(), key=lambda r: (r['date'], r['id']))[-2000:]
        value['matches'] = {r['id']: r for r in ordered}
        if ordered:
            path = self.path(data)
            atomic_json(path, value, backup=True)
            cache = getattr(self, '_cache', None)
            if cache is not None:
                cache.pop(str(path), None)
        return value

    def view(self, data, filters=None, interventions=()):
        filters = filters or {}
        all_rows = observations(data, self.read(data)['matches'])
        rows = all_rows
        competition = filters.get('competition', 'all')
        if competition != 'all':
            rows = [r for r in rows if str(r['competition_id']) == str(competition)]
        venue = filters.get('venue', 'all')
        if venue not in ('all', 'Local', 'Visitante'):
            raise ValueError('Filtro de localía desconocido.')
        if venue != 'all':
            rows = [r for r in rows if r['venue'] == venue]
        limit = filters.get('limit', 20)
        if type(limit) is not int or not 1 <= limit <= 500:
            raise ValueError('Elegí entre 1 y 500 partidos.')
        rows = rows[-limit:]
        cutoff = filters.get('cutoff')
        if cutoff:
            try:
                date.fromisoformat(cutoff)
            except (ValueError, TypeError):
                raise ValueError('Fecha de comparación inválida.') from None
        before = [r for r in rows if cutoff and r['date'] < cutoff]
        after = [r for r in rows if cutoff and r['date'] >= cutoff]
        linked = linked_player_reports(data, rows)
        players = player_performance(data, rows, linked)
        report_counts = {key: 0 for key in {(str(r['competition_id']), r['date'], r['opponent_team_id']) for r in rows}}
        for key, _ in linked:
            report_counts[key] += 1
        report_coverage = {'linked': len(linked),
                           'with_minutes': sum(numeric(r.get('minutes')) is not None for _, r in linked),
                           'with_rating': sum(numeric(r.get('rating')) is not None and 1 <= r['rating'] <= 10 for _, r in linked),
                           'matches_with_reports': sum(count > 0 for count in report_counts.values()),
                           'minimum_missing': sum(max(0, 11 - count) for count in report_counts.values())}
        return {'dataset_id': data['id'], 'career_id': data['career_id'], 'available': data.get('football', {}).get('available', False),
                'matches': rows, 'players': players, 'usage': squad_usage(players), 'report_coverage': report_coverage, 'summary': summarize(rows), 'before': summarize(before), 'after': summarize(after),
                'cutoff': cutoff, 'interventions': list(interventions),
                'upcoming': [fixture_view(r, data.get('club_uid')) for r in upcoming(data)],
                'coverage': {'played': len(all_rows), 'with_xg': sum(r['metrics']['xg_for'] is not None for r in rows),
                             'shown': len(rows), 'retained': sum(bool(r['retained_metrics']) for r in rows)},
                'readers': data.get('football', {}).get('readers', {}),
                'limits': 'Se muestran observaciones del guardado, no predicciones. Los informes ausentes conservan datos desconocidos. La comparación antes/después es descriptiva y depende de rivales, localía y cantidad de partidos. Los partidos del día elegido se incluyen después.'}


def linked_player_reports(data, matches):
    """Only use appearances that join the managed first team's filtered fixtures."""
    keys = {(str(r['competition_id']), r['date'], r['opponent_team_id']) for r in matches}
    players = {p['uid']: p for p in data['players']}
    linked = []
    seen = set()
    for r in data.get('football', {}).get('player_matches', []):
        uid = r.get('player_uid')
        key = (str(r.get('competition_id')), r.get('date'), r.get('opponent_team_id'))
        if uid not in players or key not in keys or not r.get('has_stats') or (uid, key) in seen:
            continue
        seen.add((uid, key))
        linked.append((key, r))
    return linked


def player_performance(data, matches, linked=None):
    linked = linked_player_reports(data, matches) if linked is None else linked
    players = {p['uid']: p for p in data['players']}
    groups = {}
    for _, r in linked:
        groups.setdefault(r['player_uid'], []).append(r)
    result = []
    for uid, rows in groups.items():
        ratings = [r['rating'] for r in rows if numeric(r.get('rating')) is not None and 1 <= r['rating'] <= 10]
        minutes = [r['minutes'] for r in rows if numeric(r.get('minutes')) is not None]
        result.append({'uid': uid, 'name': players[uid]['name'], 'age': players[uid].get('age'), 'reports': len(rows),
                       'minutes': sum(minutes) if minutes else None, 'minutes_sample': len(minutes),
                       'rating': round(sum(ratings)/len(ratings), 2) if ratings else None, 'rating_sample': len(ratings),
                       **{key: sum(r[key] for r in rows if numeric(r.get(key)) is not None) if any(numeric(r.get(key)) is not None for r in rows) else None for key in ('goals','assists')}})
    return sorted(result, key=lambda p: (-(p['minutes'] or 0), p['name']))


def squad_usage(players):
    """Describe only minutes present in linked first-team match reports."""
    played = sorted((p for p in players if numeric(p.get('minutes')) is not None and p['minutes'] > 0),
                    key=lambda p: p['minutes'], reverse=True)
    total = sum(p['minutes'] for p in played)
    known_age = [p for p in played if type(p.get('age')) is int and 12 <= p['age'] <= 65]
    age_minutes = sum(p['minutes'] for p in known_age)
    return {'observed_minutes': total,
            'players_with_minutes': len(played),
            'rated_players': sum(p.get('rating') is not None for p in played),
            'top11_share': round(100 * sum(p['minutes'] for p in played[:11]) / total, 1) if len(played) > 11 else None,
            'weighted_age': round(sum(p['age'] * p['minutes'] for p in known_age) / age_minutes, 1) if age_minutes else None,
            'age_minutes': age_minutes,
            'under21_share': round(100 * sum(p['minutes'] for p in known_age if p['age'] < 21) / age_minutes, 1) if age_minutes else None}


def summarize(rows):
    scored = [r for r in rows if r['goals_for'] is not None and r['goals_against'] is not None]
    wins = sum(r['goals_for'] > r['goals_against'] for r in scored)
    draws = sum(r['goals_for'] == r['goals_against'] for r in scored)
    result = {'matches': len(rows), 'result_sample': len(scored), 'wins': wins, 'draws': draws,
              'losses': len(scored)-wins-draws,
              'points_per_match': round((3*wins+draws)/len(scored), 2) if scored else None,
              'goals_for': sum(r['goals_for'] for r in scored) if scored else None,
              'goals_against': sum(r['goals_against'] for r in scored) if scored else None, 'metrics': {}}
    for key in METRICS:
        values = [r['metrics'][key] for r in rows if r['metrics'][key] is not None]
        result['metrics'][key] = {'mean': round(sum(values)/len(values), 2) if values else None, 'sample': len(values)}
    return result
