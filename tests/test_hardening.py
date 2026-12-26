import json
import os
from pathlib import Path
from tempfile import TemporaryDirectory
import threading
import unittest
from unittest.mock import patch
import urllib.error
import urllib.request

from fm_app.club_colors import ClubColors
from fm_app.server import create_app_server
from fm_app.storage import atomic_json


class HardeningTests(unittest.TestCase):
    def test_atomic_json_creates_backup_when_requested(self):
        with TemporaryDirectory(ignore_cleanup_errors=True) as tmp:
            path = Path(tmp) / 'career.json'
            atomic_json(path, {'v': 1}, backup=True)
            self.assertFalse(path.with_name('career.json.bak').exists())
            atomic_json(path, {'v': 2}, backup=True)
            bak = path.with_name('career.json.bak')
            self.assertTrue(bak.is_file())
            self.assertEqual(json.loads(bak.read_text(encoding='utf-8')), {'v': 1})
            self.assertEqual(json.loads(path.read_text(encoding='utf-8')), {'v': 2})

    def test_club_colors_circuit_breaker_opens_after_three_failures(self):
        with TemporaryDirectory(ignore_cleanup_errors=True) as tmp:
            colors = ClubColors(tmp)
            with patch('fm_app.club_colors.sportsdb', side_effect=OSError('offline')), \
                 patch('fm_app.club_colors.espn', side_effect=OSError('offline')):
                for i in range(3):
                    res = colors.lookup({'club': f'Club Fail {i}', 'club_uid': i + 1})
                    self.assertEqual(res['status'], 'unavailable')
                res_open = colors.lookup({'club': 'Club Fast Fail', 'club_uid': 99})
                self.assertEqual(res_open['status'], 'unavailable')
                self.assertTrue(res_open.get('circuit_open'))

    def test_server_exposes_p95_idempotency_and_optional_session_token(self):
        with TemporaryDirectory(ignore_cleanup_errors=True) as tmp:
            server = create_app_server(port=0, enable_watcher=False, storage=Path(tmp) / 'imports')
            thread = threading.Thread(target=server.serve_forever, daemon=True)
            thread.start()
            base = f'http://127.0.0.1:{server.server_port}'
            try:
                # Hit /api/data to record a latency sample
                req = urllib.request.Request(base + '/api/data')
                with urllib.request.urlopen(req, timeout=5) as resp:
                    self.assertEqual(resp.status, 200)
                with urllib.request.urlopen(base + '/api/status', timeout=5) as resp:
                    status = json.load(resp)
                    self.assertIsNotNone(status['p95_ms'])

                # Idempotency-Key returns same payload without re-running handler
                headers = {'Content-Type': 'application/json', 'X-FM-App': '1', 'Idempotency-Key': 'idem-key-1'}
                post1 = urllib.request.Request(base + '/api/retention', data=json.dumps({'max_snapshots': 6, 'max_total_mb': 1024}).encode(), headers=headers)
                with urllib.request.urlopen(post1, timeout=5) as resp:
                    self.assertEqual(json.load(resp)['max_snapshots'], 6)
                post2 = urllib.request.Request(base + '/api/retention', data=json.dumps({'max_snapshots': 9, 'max_total_mb': 2048}).encode(), headers=headers)
                with urllib.request.urlopen(post2, timeout=5) as resp:
                    self.assertEqual(json.load(resp)['max_snapshots'], 6)

                # Opt-in X-FM-Session check
                with patch.dict(os.environ, {'TOUCHLINE_REQUIRE_SESSION_TOKEN': '1', 'TOUCHLINE_HOST_SESSION': 'secret-tok'}):
                    bad = urllib.request.Request(base + '/api/data')
                    with self.assertRaises(urllib.error.HTTPError) as ctx:
                        urllib.request.urlopen(bad, timeout=5)
                    self.assertEqual(ctx.exception.code, 403)
                    good = urllib.request.Request(base + '/api/data', headers={'X-FM-Session': 'secret-tok'})
                    with urllib.request.urlopen(good, timeout=5) as resp:
                        self.assertEqual(resp.status, 200)
            finally:
                server.shutdown()
                server.state.close()
                server.server_close()
                thread.join(timeout=5)
