"""Public club-color lookup. Saves, manager names and file paths never leave the PC."""
from concurrent.futures import Future
import hashlib
import json
import re
import threading
import time
import unicodedata
import urllib.parse
import urllib.request
from pathlib import Path

from fm_app.storage import atomic_json, read_json

HOSTS = {'site.web.api.espn.com', 'site.api.espn.com', 'www.thesportsdb.com'}


def normalized(value):
    text = unicodedata.normalize('NFKD', str(value or '')).casefold()
    return ''.join(c for c in text if c.isalnum() and not unicodedata.combining(c))


def canonical(value):
    text = unicodedata.normalize('NFKD', str(value or '')).casefold()
    words = re.findall(r'[a-z0-9]+', ''.join(c for c in text if not unicodedata.combining(c)))
    generic = {'club','football','futbol','futebol','fc','cf','afc','ac','sc','ca','de','del','the','atletico','atletica','calcio','sad','saf'}
    return ''.join(w for w in words if w not in generic)


def color(value):
    if not isinstance(value, str):
        return None
    value = value.strip().lstrip('#')
    return '#'+value.lower() if re.fullmatch(r'[0-9a-fA-F]{6}', value) else None


def choose_team(query, rows, names, aliases=()):
    """Require an unambiguous complete-name/alias match, never the first search hit."""
    for wanted in (query, *aliases):
        exact, equivalent = [], []
        for row in rows:
            candidate_names = names(row)
            if normalized(wanted) in {normalized(n) for n in candidate_names if n}:
                exact.append(row)
            elif len(canonical(wanted)) >= 5 and canonical(wanted) in {canonical(n) for n in candidate_names if n}:
                equivalent.append(row)
        matches = exact or equivalent
        if matches:
            return matches[0] if len(matches) == 1 else None
    return None


class NoRedirect(urllib.request.HTTPRedirectHandler):
    def redirect_request(self, req, fp, code, msg, headers, newurl):
        return None


def public_json(url):
    parsed = urllib.parse.urlparse(url)
    if parsed.scheme != 'https' or parsed.hostname not in HOSTS or parsed.port not in (None, 443):
        raise ValueError('Fuente de colores no permitida.')
    request = urllib.request.Request(url, headers={'User-Agent':'Touchline/1.3 (public football club colors)', 'Accept':'application/json'})
    with urllib.request.build_opener(NoRedirect).open(request, timeout=4) as response:
        raw = response.read(512*1024+1)
    if len(raw) > 512*1024:
        raise ValueError('Respuesta de colores demasiado grande.')
    value = json.loads(raw)
    if not isinstance(value, dict):
        raise ValueError('Respuesta de colores inválida.')
    return value


def palette(primary, secondary, source, source_url, matched_name):
    primary, secondary = color(primary), color(secondary)
    if not primary:
        return None
    inferred = secondary is None or primary == secondary
    if inferred:
        secondary = '#ffffff' if primary != '#ffffff' else '#202020'
    return {'primary':primary, 'secondary':secondary, 'source':source, 'source_url':source_url,
            'matched_name':str(matched_name)[:160], 'secondary_adapted':inferred}


def espn(query, gender=None, aliases=()):
    url = 'https://site.web.api.espn.com/apis/search/v2?'+urllib.parse.urlencode({'query':aliases[0] if aliases else query,'limit':5,'type':'team','sport':'soccer'})
    data = public_json(url)
    rows = [r for group in data.get('results', []) if isinstance(group, dict) and group.get('type') == 'team'
            for r in group.get('contents', []) if isinstance(r, dict) and r.get('sport') == 'soccer']
    if gender in ('men','women'):
        def women(row):
            text=' '.join(str(row.get(k) or '') for k in ('defaultLeagueSlug','subtitle','displayName')).casefold()
            return bool(re.search(r'(^|[. _-])w([. _-]|$)|women|femenin|femin|reina|nwsl|wsl',text))
        rows=[r for r in rows if women(r)==(gender=='women')]
    row = choose_team(query, rows, lambda r: [r.get('displayName'), r.get('shortDisplayName')], aliases)
    if not row:
        return None
    uid = re.fullmatch(r's:600~t:(\d{1,10})', str(row.get('uid')))
    league = row.get('defaultLeagueSlug')
    if not uid or not isinstance(league, str) or not re.fullmatch(r'[a-z0-9._-]{1,60}', league):
        return None
    team_id = uid[1]
    details = public_json(f'https://site.api.espn.com/apis/site/v2/sports/soccer/{league}/teams/{team_id}').get('team', {})
    if not isinstance(details, dict) or str(details.get('id')) != team_id:
        return None
    return palette(details.get('color'), details.get('alternateColor'), 'ESPN',
                   f'https://www.espn.com/soccer/team/_/id/{team_id}', row.get('displayName'))


def sportsdb(query, gender=None, aliases=()):
    data = public_json('https://www.thesportsdb.com/api/v1/json/123/searchteams.php?'+urllib.parse.urlencode({'t':aliases[0] if aliases else query}))
    rows = [r for r in data.get('teams') or [] if isinstance(r, dict) and r.get('strSport') == 'Soccer']
    if gender in ('men','women'):
        rows=[r for r in rows if str(r.get('strGender') or '').casefold() not in ({'female','women'} if gender=='men' else {'male','men'})]
    row = choose_team(query, rows, lambda r: [r.get('strTeam'), *str(r.get('strAlternate') or '').split(',')], aliases)
    if not row or not re.fullmatch(r'\d{1,12}', str(row.get('idTeam'))):
        return None
    return palette(row.get('strColour1'), row.get('strColour2'), 'TheSportsDB',
                   'https://www.thesportsdb.com/team/'+str(row['idTeam']), row.get('strTeam'))


class ClubColors:
    def __init__(self, storage):
        self.path = Path(storage)/'club_colors_cache.json'
        self.lock = threading.RLock()
        self.inflight = {}
        self._consecutive_failures = 0
        self._circuit_open_until = 0.0
        saved = read_json(self.path, {})
        self.cache = saved.get('clubs', {}) if isinstance(saved, dict) and saved.get('schema_version') == 1 and isinstance(saved.get('clubs'), dict) else {}
        self.cache = {k:v for k,v in self.cache.items() if isinstance(v, dict) and type(v.get('checked_at')) in (int,float)}

    def lookup(self, data, force=False):
        name = data.get('club')
        if not isinstance(name, str) or not name.strip() or len(name) > 200:
            raise ValueError('Nombre de club inválido.')
        gender=data.get('club_gender') if data.get('club_gender') in ('men','women') else None
        short=data.get('club_short_name')
        aliases=[short] if isinstance(short,str) and 5 <= len(normalized(short)) <= 160 else []
        key = hashlib.sha256(f"{data.get('club_uid')}:{normalized(name)}:{gender}:{','.join(normalized(a) for a in aliases)}".encode()).hexdigest()
        now = time.time()
        with self.lock:
            entry = self.cache.get(key)
            valid = (isinstance(entry, dict) and entry.get('status') in ('found','not_found','unavailable') and
                     type(entry.get('expires_at')) in (int,float) and entry['expires_at'] > now and
                     (entry.get('status') != 'found' or (color(entry.get('primary')) and color(entry.get('secondary')))))
            if valid and (not force or now-entry.get('attempted_at', entry['checked_at']) < 10):
                return {**entry,'cached':True}
            if now < self._circuit_open_until:
                if isinstance(entry, dict) and entry.get('status') == 'found':
                    return {**entry,'cached':True,'stale':True,'circuit_open':True}
                return {'status':'unavailable','club_uid':data.get('club_uid'),'club':name,'checked_at':now,'expires_at':self._circuit_open_until,'cached':True,'circuit_open':True}
            future = self.inflight.get(key)
            owner = future is None
            if owner:
                future = Future();self.inflight[key] = future
        if not owner:
            return future.result(timeout=16)
        result, failed = None, False
        try:
            for provider in (sportsdb, espn):
                try:
                    result = provider(name,gender,aliases)
                    if result:
                        break
                except (OSError, ValueError, TypeError, KeyError):
                    failed = True
            status = 'found' if result else 'unavailable' if failed else 'not_found'
            entry = {**(result or {}),'status':status,'club_uid':data.get('club_uid'),'club':name,'checked_at':now,
                     'expires_at':now+(30*86400 if result else 300 if failed else 21600)}
            with self.lock:
                if failed and not result:
                    self._consecutive_failures += 1
                    if self._consecutive_failures >= 3:
                        self._circuit_open_until = time.time() + 120.0
                else:
                    self._consecutive_failures = 0
                    self._circuit_open_until = 0.0
                old = self.cache.get(key)
                if not result and isinstance(old, dict) and old.get('status') == 'found' and color(old.get('primary')) and color(old.get('secondary')):
                    entry = {**old,'expires_at':now+300,'stale':True,'attempted_at':now}
                self.cache[key] = entry
                self.cache = dict(sorted(self.cache.items(),key=lambda item:item[1].get('checked_at',0),reverse=True)[:500])
                try:
                    atomic_json(self.path, {'schema_version':1,'clubs':self.cache})
                except OSError:
                    pass  # The colors remain usable even if the disk cache is read-only.
            future.set_result({**entry,'cached':False})
            return {**entry,'cached':False}
        except Exception as error:
            future.set_exception(error)
            raise
        finally:
            with self.lock:
                self.inflight.pop(key, None)
