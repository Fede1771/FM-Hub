"""Touchline desktop lifecycle, diagnostics and local HTTP host."""
import argparse
import ctypes
import json
import logging
from logging.handlers import RotatingFileHandler
import os
from pathlib import Path
import socket
import sys
import threading
import urllib.request
import webbrowser

from fm_app.storage import ROOT, DATA_DIR
from fm_app.server import create_app_server


def configure_logging():
    folder = DATA_DIR/'logs'
    folder.mkdir(parents=True, exist_ok=True)
    handlers = [RotatingFileHandler(folder/'touchline.log', maxBytes=2*1024*1024, backupCount=3, encoding='utf-8')]
    if sys.stderr is not None:
        handlers.append(logging.StreamHandler())
    logging.basicConfig(level=logging.INFO, format='%(asctime)s [%(levelname)s] %(name)s: %(message)s', handlers=handlers)


def is_port_in_use(port, host='127.0.0.1'):
    with socket.socket(socket.AF_INET, socket.SOCK_STREAM) as connection:
        connection.settimeout(.3)
        return connection.connect_ex((host, port)) == 0


def check_existing_instance(port):
    try:
        with urllib.request.urlopen(f'http://127.0.0.1:{port}/api/status', timeout=1) as response:
            return json.load(response).get('application') == 'Touchline'
    except (OSError, ValueError):
        return False


def activate_existing_instance(port):
    request = urllib.request.Request(f'http://127.0.0.1:{port}/api/activate', data=b'{}',
        headers={'Content-Type': 'application/json', 'X-FM-App': '1'}, method='POST')
    try:
        with urllib.request.urlopen(request, timeout=2) as response:
            return json.load(response).get('activated', False)
    except (OSError, ValueError):
        return False


def find_free_port(start_port=8765, max_attempts=20):
    for port in range(start_port, start_port+max_attempts):
        if not is_port_in_use(port):
            return port
    raise OSError('No se encontró un puerto local disponible.')


def main():
    if len(sys.argv) == 3 and sys.argv[1] == '--graphics-job':
        from fm_app.portraits import main as graphics_main
        raise SystemExit(graphics_main(sys.argv[2]))
    if len(sys.argv) > 1 and sys.argv[1] == '--extract-save':
        from fm_app.extraction import main as extraction_main
        sys.argv.pop(1)
        extraction_main()
        return

    configure_logging()
    logger = logging.getLogger('touchline.desktop')
    if sys.platform == 'win32':
        ctypes.windll.shell32.SetCurrentProcessExplicitAppUserModelID('FMHub.Desktop')
    parser = argparse.ArgumentParser(description='FM Hub · Analizador FM27')
    parser.add_argument('--port', type=int, default=8765)
    parser.add_argument('--browser-only', action='store_true')
    parser.add_argument('--headless', action='store_true', help='Ejecutar el servicio local sin abrir una ventana (verificación).')
    parser.add_argument('--no-sync', action='store_true')
    parser.add_argument('--ready-file', type=Path, help='Archivo de inicio del contenedor nativo.')
    parser.add_argument('--parent-pid', type=int, help='Cerrar el servicio cuando termine el contenedor.')
    args = parser.parse_args()
    if not 0 <= args.port <= 65535 or (args.port == 0 and not args.headless):
        parser.error('Puerto inválido.')
    if (args.ready_file or args.parent_pid) and not args.headless:
        parser.error('El contenedor nativo requiere --headless.')
    if args.parent_pid is not None and args.parent_pid <= 0:
        parser.error('Proceso padre inválido.')
    if args.port and check_existing_instance(args.port):
        activate_existing_instance(args.port)
        return
    instance_mutex = None
    if sys.platform == 'win32' and args.port:
        import time
        kernel = ctypes.windll.kernel32
        kernel.CreateMutexW.restype = ctypes.c_void_p
        instance_mutex = kernel.CreateMutexW(None, False, f'Local\\TouchlineDesktop-{args.port}')
        kernel.WaitForSingleObject.argtypes = [ctypes.c_void_p, ctypes.c_ulong]
        if kernel.WaitForSingleObject(instance_mutex, 0) not in (0, 0x80):
            for _ in range(50):
                if check_existing_instance(args.port):
                    activate_existing_instance(args.port)
                    return
                time.sleep(.1)
            return
        if check_existing_instance(args.port):
            activate_existing_instance(args.port)
            return
    port = find_free_port(args.port) if args.port else 0
    server = create_app_server(port, not args.no_sync, async_restore=bool(args.headless and args.ready_file))
    thread = threading.Thread(target=server.serve_forever, daemon=True, name='TouchlineHTTP')
    thread.start()
    quit_requested = threading.Event()
    closed = threading.Event()
    cleanup_lock = threading.Lock()
    url = f'http://127.0.0.1:{server.server_port}/'

    def cleanup(*_):
        with cleanup_lock:
            if closed.is_set():
                return
            closed.set()
            quit_requested.set()
            logger.info('Cerrando monitor, extracción y servidor.')
            if server.watcher:
                server.watcher.stop()
            server.state.close()
            server.shutdown()
            server.server_close()
            thread.join(timeout=3)
            logger.info('Touchline cerrado.')

    server.request_shutdown = quit_requested.set
    try:
        if args.headless:
            from fm_app.host_lifecycle import publish_ready, watch_parent
            if args.parent_pid:
                watch_parent(args.parent_pid, quit_requested)
            if args.ready_file:
                publish_ready(args.ready_file, server.server_port)
            quit_requested.wait()
        elif args.browser_only:
            webbrowser.open(url)
            quit_requested.wait()
        else:
            import webview
            window = webview.create_window('FM Hub · Analizador FM27', url=url, width=1360, height=920,
                min_size=(720,600), text_select=True, confirm_close=False)
            window.events.closed += cleanup
            server.request_shutdown = window.destroy
            def activate():
                window.restore()
                window.show()
            server.request_activate = activate
            webview.start(icon=str(ROOT/'web/recursos/fmhub.ico'), private_mode=False, storage_path=str(DATA_DIR/'webview'))
    except KeyboardInterrupt:
        pass
    finally:
        cleanup()
        if args.ready_file:
            args.ready_file.unlink(missing_ok=True)


if __name__ == '__main__':
    try:
        main()
    except Exception as error:
        logging.getLogger('touchline.desktop').exception('No se pudo iniciar FM Hub')
        if sys.platform == 'win32' and '--headless' not in sys.argv:
            log_file = DATA_DIR/'logs/touchline.log'
            ctypes.windll.user32.MessageBoxW(None, f'No se pudo iniciar FM Hub: {error}\nRevisá {log_file} o ejecutá scripts/diagnostico.py.', 'FM Hub', 16)
        else:
            raise
