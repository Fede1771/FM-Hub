"""Real local processes; all persistence is isolated in temporary directories."""
import json
import os
from pathlib import Path
import subprocess
import sys
import tempfile
import time
import unittest
import urllib.request

ROOT = Path(__file__).resolve().parents[1]
FLAGS = subprocess.CREATE_NO_WINDOW if os.name == 'nt' else 0


@unittest.skipUnless(os.name == 'nt', 'Native suite is Windows only')
class HostLifecycleTests(unittest.TestCase):
    def wait_ready(self, process, ready):
        deadline = time.monotonic() + 45
        while not ready.exists():
            if process.poll() is not None:
                self.fail('Backend exited before ready')
            if time.monotonic() > deadline:
                self.fail('Backend did not become ready')
            time.sleep(.05)
        result = json.loads(ready.read_text(encoding='utf-8'))
        self.assertEqual(result['session'], 'suite-test-session')
        self.assertTrue(result['url'].startswith('http://127.0.0.1:'))
        return result

    def start(self, folder, parent):
        ready = Path(folder) / 'ready.json'
        process = subprocess.Popen([sys.executable, '-B', str(ROOT / 'app_desktop.py'),
            '--headless', '--no-sync', '--port', '0', '--ready-file', str(ready), '--parent-pid', str(parent)],
            cwd=ROOT, env={**os.environ, 'TOUCHLINE_DATA_DIR': folder, 'TOUCHLINE_HOST_SESSION': 'suite-test-session'},
            stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL, creationflags=FLAGS)
        self.addCleanup(self.stop, process)
        return process, ready

    @staticmethod
    def stop(process):
        if process.poll() is None:
            process.terminate()
            process.wait(timeout=15)

    def test_ephemeral_port_ready_handshake_and_clean_shutdown(self):
        folder = self.enterContext(tempfile.TemporaryDirectory())
        process, ready = self.start(folder, os.getpid())
        address = self.wait_ready(process, ready)['url']
        with urllib.request.urlopen(address + 'api/status?probe=1', timeout=5) as response:
            probe = json.load(response)
            self.assertEqual(probe['application'], 'Touchline')
            self.assertIn('restoring', probe)
        with urllib.request.urlopen(address + 'api/status', timeout=5) as response:
            self.assertEqual(json.load(response)['application'], 'Touchline')
        request = urllib.request.Request(address + 'api/shutdown', data=b'{}',
            headers={'Content-Type': 'application/json', 'X-FM-App': '1'})
        with urllib.request.urlopen(request, timeout=5) as response:
            self.assertEqual(response.status, 200)
        self.assertEqual(process.wait(timeout=20), 0)
        self.assertFalse(ready.exists())

    def test_parent_exit_stops_service_without_leaving_an_orphan(self):
        folder = self.enterContext(tempfile.TemporaryDirectory())
        parent = subprocess.Popen([sys.executable, '-c', 'import time; time.sleep(60)'], creationflags=FLAGS)
        self.addCleanup(self.stop, parent)
        process, ready = self.start(folder, parent.pid)
        self.wait_ready(process, ready)
        parent.terminate()
        parent.wait(timeout=10)
        self.assertEqual(process.wait(timeout=20), 0)
        self.assertFalse(ready.exists())


if __name__ == '__main__':
    unittest.main()
