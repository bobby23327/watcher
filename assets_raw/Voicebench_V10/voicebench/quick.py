"""Windows recording desk. The legacy server and project files are independent."""

import argparse
import csv
from http.server import BaseHTTPRequestHandler
import json
import os
from pathlib import Path
from urllib.parse import parse_qs, urlsplit
import webbrowser

from .data_lock import acquire_data_lock
from .quick_project import Project
from .server import BoundedServer

ROOT = Path(__file__).resolve().parents[1]
DEFAULT_SHEET = ROOT.parent.parent / 'docs' / 'evac-voice-recording-sheet.csv'
PORT = 8766
MAX_UPLOAD = 2 * 1024 * 1024
STATIC = {'/': ('quick.html', 'text/html'), '/quick.css': ('quick.css', 'text/css'),
          '/quick.js': ('quick.js', 'text/javascript')}


class Handler(BaseHTTPRequestHandler):
    @property
    def project(self):
        return self.server.project

    def response(self, data, mime, status=200, filename=None):
        self.send_response(status)
        self.send_header('Content-Type', mime)
        self.send_header('Content-Length', str(len(data)))
        self.send_header('Cache-Control', 'no-store')
        if filename:
            self.send_header('Content-Disposition', f'attachment; filename="{filename}"')
        self.end_headers()
        self.wfile.write(data)

    def json(self, value, status=200):
        self.response(json.dumps(value, ensure_ascii=False).encode('utf-8'), 'application/json; charset=utf-8', status)

    def check_origin(self):
        host = f'127.0.0.1:{self.server.server_port}'
        origin = self.headers.get('Origin')
        if self.headers.get('Host') != host or (origin and origin != 'http://' + host):
            raise PermissionError('请从本机 Voicebench 页面发起操作')

    def read_body(self, mime):
        self.check_origin()
        if self.headers.get('Sec-Fetch-Site') in ('cross-site', 'same-site'):
            raise PermissionError('请从本机 Voicebench 页面发起操作')
        if self.headers.get_content_type() != mime:
            raise ValueError('请求格式错误')
        size = int(self.headers.get('Content-Length', '0'))
        if not 0 < size <= MAX_UPLOAD:
            raise ValueError('请求为空或超过 2 MiB')
        body = self.rfile.read(size)
        if len(body) != size:
            raise ValueError('请求未传输完整')
        return body

    def do_GET(self):
        url = urlsplit(self.path)
        try:
            self.check_origin()
            if url.path in STATIC:
                name, mime = STATIC[url.path]
                self.response((ROOT / 'web' / name).read_bytes(), mime + '; charset=utf-8')
            elif url.path == '/api/project':
                self.json(self.project.state())
            elif url.path == '/api/results':
                self.json(self.project.results())
            elif url.path == '/api/wav':
                params = parse_qs(url.query)
                wav = self.project.audio_path(params.get('cue', [''])[0])
                name = wav.name if 'download' in params else None
                self.response(wav.read_bytes(), 'audio/wav', filename=name)
            else:
                self.json({'error': '页面不存在'}, 404)
        except PermissionError as error:
            self.json({'error': str(error)}, 403)
        except FileNotFoundError as error:
            self.json({'error': str(error)}, 404)

    def do_POST(self):
        try:
            if self.path == '/api/import':
                self.project.import_sheet(self.read_body('text/csv'))
                self.json(self.project.state())
                return
            body = json.loads(self.read_body('application/json'))
            if not isinstance(body, dict):
                raise ValueError('请求格式错误')
            self.action(body)
            self.json({'ok': True})
        except PermissionError as error:
            self.json({'error': str(error)}, 403)
        except (csv.Error, ValueError, OSError) as error:
            self.json({'error': str(error)}, 400)

    def action(self, body):
        if self.path == '/api/settings':
            self.project.update(body)
        elif self.path == '/api/generate':
            self.project.start(body.get('ids'), body.get('key'))
        elif self.path == '/api/stop':
            self.project.stop_batch()
        elif self.path == '/api/output':
            os.startfile(self.project.output)
        else:
            raise ValueError('操作不存在')

    def log_message(self, format, *args):
        if len(args) >= 2 and str(args[1]).startswith(('4', '5')):
            super().log_message(format, *args)


def main():
    parser = argparse.ArgumentParser(description='Windows GPT-Live recording desk')
    parser.add_argument('--data', type=Path, default=ROOT, help='Directory containing Config and Output')
    parser.add_argument('--port', type=int, default=PORT)
    parser.add_argument('--no-open', action='store_true')
    args = parser.parse_args()
    root = args.data.resolve()
    (root / 'Config').mkdir(parents=True, exist_ok=True)
    with acquire_data_lock(root / 'Config'):
        with BoundedServer(('127.0.0.1', args.port), Handler) as server:
            server.project = Project(root, DEFAULT_SHEET)
            try:
                url = f'http://127.0.0.1:{server.server_port}/'
                print(f'Voicebench · {url} · Ctrl+C to stop', flush=True)
                if not args.no_open:
                    webbrowser.open(url)
                server.serve_forever()
            except KeyboardInterrupt:
                pass
            finally:
                server.project.shutdown()


if __name__ == '__main__':
    main()
