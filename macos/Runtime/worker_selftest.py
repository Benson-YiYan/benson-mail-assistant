"""Synthetic packaged-worker integration test. No mailbox or real AI/keychain."""
import hashlib
import json
import os
from pathlib import Path
import threading
from http.server import BaseHTTPRequestHandler, HTTPServer
from unittest.mock import patch
import contextlib
import io
import runpy
import sys
from email.message import EmailMessage

def reader_test(home):
    """Execute the actual reader with synthetic IMAP and keychain boundaries."""
    from mailbox_config import mailbox_id
    connection = {'account': 'demo@example.invalid', 'host': 'mail.example.invalid',
                  'port': 1993, 'security': 'ssl', 'username': 'synthetic-login',
                  'mail_folder': 'Archive', 'mail_auth': 'password'}
    class Box:
        uids = [1]
        def response(self, name): return name, [b'42']
        def uid(self, command, *args):
            if command == 'search': return 'OK', [' '.join(map(str, self.uids)).encode()]
            message = EmailMessage()
            message['From'] = 'synthetic@example.invalid'; message['Subject'] = '模拟其他邮箱'
            message.set_content('SYNTHETIC_IMAP_BODY')
            return 'OK', [(b'2 (INTERNALDATE "17-Oct-2026 08:00:00 +0800")', message.as_bytes())]
        def logout(self): pass
    box = Box()
    base = home / 'reader-fixture'
    def execute(*args):
        output = io.StringIO()
        with patch.object(sys, 'argv', ['mail_watch', *args]), contextlib.redirect_stdout(output):
            code = 0
            try: runpy.run_module('mail_watch', run_name='__main__')
            except SystemExit as error: code = error.code or 0
        return code, json.loads(output.getvalue().strip())
    with patch.dict(os.environ, {'BENSON_MAIL_HOME': str(base)}), \
         patch('mail_connection_io.load', return_value=(connection, 'SYNTHETIC')), \
         patch('mailbox_config.connect', return_value=box) as transport:
        code, result = execute()
        assert code == 0 and result['initialized']
        assert transport.call_args.args[0]['host'] == 'mail.example.invalid'
        box.uids = [1, 2]
        code, result = execute()
        assert code == 0 and result['pending_messages'] == 1
        message = json.loads(Path(result['report']).read_text())[0]
        assert message['mailbox_key'] == mailbox_id(connection)
        assert 'SYNTHETIC_IMAP_BODY' in message['bodies'][0]['text']
        code, result = execute('ack', '2')
        assert code == 0 and json.loads((base/'mail_watch/state.json').read_text())['pending'] == []
        before = (base/'mail_watch/state.json').read_bytes()
        connection['mail_folder'] = 'Different-folder'
        code, result = execute()
        # The checker now exposes the stable machine-readable diagnostic code
        # instead of relying on localized text in the subprocess protocol.
        assert code == 1 and result.get('diagnostic', {}).get('reason') == 'MAIL_PROFILE_STATE_MISMATCH'
        assert (base/'mail_watch/state.json').read_bytes() == before

def language_pack_test(home):
    """Exercise data-only language install and the frozen CLI without any network."""
    import language_packs as packs
    import subprocess
    root = home / 'language-fixture'
    root.mkdir()
    (root / 'settings.json').write_text('{"ui_language":"en","account":"synthetic@example.invalid"}')
    original = (root / 'settings.json').read_bytes()
    bundled = ['chinglish'] if getattr(sys, 'frozen', False) else []
    assert packs.status(root, 'macos')['available'] == bundled
    data = json.dumps({'schema_version': 1, 'language': 'es', 'platform': 'macos',
                       'exact': {'邮件小秘书': 'Asistente de correo electrónico'}, 'templates': [],
                       'guides': {'mail_account': 'Configuración del buzón', 'quick_start': 'Guía rápida'}}, ensure_ascii=False).encode()
    manifest = {'schema_version': 1, 'language_packs': {'macos-es': {
        'url': 'https://synthetic.example.invalid/es.json', 'size': len(data), 'sha256': hashlib.sha256(data).hexdigest()}}}
    packs.download(root, 'es', 'macos', manifest, lambda _: data)
    assert packs.status(root, 'macos')['available'] == sorted([*bundled, 'es'], key=packs.CODES.index)
    assert (root / 'settings.json').read_bytes() == original
    if getattr(sys, 'frozen', False):
        command = [sys.executable, '--home', str(root), '--language-status']
    else:
        command = [sys.executable, str(Path(__file__).with_name('worker_main.py')), '--home', str(root), '--language-status']
    result = subprocess.run(command, capture_output=True, text=True, timeout=30, check=True)
    assert json.loads(result.stdout)['available'] == sorted([*bundled, 'es'], key=packs.CODES.index)

def conversation_test(home):
    import mail_chat
    root = home / 'conversation-fixture'
    reports = root / 'reports'
    reports.mkdir(parents=True)
    (root / 'settings.json').write_text(json.dumps({'ui_language': 'es', 'output_dir': str(reports)}), encoding='utf-8')
    report = reports / 'synthetic.md'
    report.write_text('Original report', encoding='utf-8')
    from report_metadata import write_metadata
    write_metadata(root, report, {'uid': 456, 'subject': 'Fixture', 'bodies': [{'text': 'Original fact 42'}], 'attachments': []})
    selected = root / 'notes.txt'
    selected.write_text('User-selected fact 99', encoding='utf-8')
    with patch.object(mail_chat, '_complete', return_value='Informe nuevo') as model:
        mail_chat.report_retry(root, report)
        assert 'español' in model.call_args.args[2][0]['content']
        assert report.read_text(encoding='utf-8').startswith('邮件编号：456\n')
        mail_chat.chat_send(root, report, 'Fixture question', [str(selected)])
        assert 'User-selected fact 99' in model.call_args.args[2][-1]['content']
        mail_chat.chat_send(root, report, 'Fixture follow-up')
        assert 'Fixture question' in json.dumps(model.call_args.args[2])
    assert len(mail_chat.chat_history(root, report)['messages']) == 4


def run():
    from runtime_paths import data_home
    from mail_prompt import ANALYSIS_PROMPT, ENGLISH_ANALYSIS_PROMPT, SPANISH_ANALYSIS_PROMPT
    import mail_daemon as daemon
    import ai_runner
    import ai_api
    import http.client
    import urllib.request
    from urllib.parse import urlsplit
    from pypdf import PdfWriter
    home = data_home()
    assert home.name.startswith('BensonMail-package-test-'), 'isolated fixture required'
    checks = []
    language_pack_test(home)
    checks.append('frozen language-pack install/status CLI validates Spanish data-only pack without network or changing account settings')
    conversation_test(home)
    checks.append('frozen report regeneration, selected file extraction and persisted multi-turn context use synthetic AI only')
    from mailbox_config import proxy_transport_selftest
    proxy_transport_selftest()
    checks.append('local HTTP CONNECT/SOCKS5 remote-DNS tunnels and native system proxy detection')
    assert '## 1. 新邮件提醒' in ANALYSIS_PROMPT
    for number in range(1, 7): assert f'\n{number}. ' in ANALYSIS_PROMPT
    checks.append('Markdown format selected and original six report requirements retained')
    reader_test(home)
    checks.append('actual frozen reader baselines a custom mailbox, detects new UID, reads body, acknowledges and rejects mixed mailbox state')
    folder = home / 'mail_watch/101'
    folder.mkdir(parents=True, exist_ok=True)
    attachment = folder / 'contract.txt'
    attachment.write_text('SYNTHETIC_ATTACHMENT_TEXT_101', encoding='utf-8')
    writer = PdfWriter()
    writer.add_blank_page(width=100, height=100)
    pdf = folder / 'blank.pdf'
    writer.write(pdf)
    scanned_pdf = ai_runner.attachment_text(pdf, folder)
    assert '[page:1]' in scanned_pdf and len(scanned_pdf) > len('[page:1]')
    checks.append('bundled PDF reader available without external PDF tools')
    requests = []
    class Handler(BaseHTTPRequestHandler):
        def do_POST(self):
            requests.append(json.loads(self.rfile.read(int(self.headers['Content-Length']))))
            answer = '1 新邮件提醒\n2 发件人：演示\n3 摘要：模拟合同\n4 待办：核对\n5 附件：模拟文字\n6 建议回复：收到'
            body = json.dumps({'choices': [{'message': {'content': answer}, 'finish_reason': 'stop'}]}).encode()
            self.send_response(200); self.end_headers(); self.wfile.write(body)
        def log_message(self, *args): pass
    server = HTTPServer(('127.0.0.1', 0), Handler)
    thread = threading.Thread(target=server.serve_forever, daemon=True)
    thread.start()
    # This server is deliberately local and synthetic. Do not let macOS system
    # proxy discovery route 127.0.0.1 through an unrelated desktop proxy.
    class DirectLocalOpener:
        def open(self, request, timeout=120):
            target = urlsplit(request.full_url)
            if target.scheme != 'http' or target.hostname != '127.0.0.1' or target.port != server.server_port:
                raise AssertionError('synthetic worker test attempted a non-local AI request')
            connection = http.client.HTTPConnection(target.hostname, target.port, timeout=timeout)
            path = target.path + (('?' + target.query) if target.query else '')
            connection.request(request.get_method(), path, body=request.data,
                               headers=dict(request.header_items()))
            response = connection.getresponse()
            class Response:
                def __enter__(self): return self
                def __exit__(self, *_):
                    response.close()
                    connection.close()
                def read(self, size=-1): return response.read(size)
            return Response()
    def direct_local_opener(*_handlers):
        return DirectLocalOpener()
    output = home / 'reports'
    config = {'enabled': True, 'ai_provider': 'api', 'api_base': f'http://127.0.0.1:{server.server_port}/v1',
              'api_model': 'synthetic', 'output_dir': str(output)}
    (home / 'settings.json').write_text(json.dumps(config))
    (home / 'mail_watch/state.json').write_text('{"pending":[101]}')
    message = {'uid': 101, 'subject': '模拟独立安装邮件', 'from': 'demo@example.invalid',
               'received_at': '2026-10-17T00:00:00+00:00',
               'bodies': [{'type': 'text/plain', 'text': 'SYNTHETIC_BODY'}],
               'attachments': [{'filename': 'contract.txt', 'path': str(attachment)}]}
    try:
        with patch.object(ai_api.urllib.request, 'build_opener', side_effect=direct_local_opener), \
             patch.object(ai_runner, 'api_config', return_value=(config, 'SYNTHETIC_KEY')), \
             patch.object(daemon, 'run_reader', return_value={}) as ack, \
             patch.object(daemon, 'notify'):
            daemon.analyze(message)
            assert ack.call_args.args == ('ack', '101')
            daemon.analyze(message)
        assert len(requests) == 1
        assert requests[0]['messages'][0]['content'] == ANALYSIS_PROMPT
        assert 'SYNTHETIC_ATTACHMENT_TEXT_101' in requests[0]['messages'][1]['content']
        report = next(output.rglob('模拟独立安装邮件-08-00.md'))
        assert report.exists() and '6 建议回复' in report.read_text()
        checks.append('packaged API pipeline extracts real attachment text and preserves six-part prompt')
        checks.append('frozen exporter subprocess writes date folders and Markdown; cached retries avoid duplicate AI')
        before = report.read_bytes()
        config['ui_language'] = 'en'
        (home / 'settings.json').write_text(json.dumps(config))
        with patch.object(ai_api.urllib.request, 'build_opener', side_effect=direct_local_opener), patch.object(ai_runner, 'api_config', return_value=(config, 'SYNTHETIC_KEY')), patch.object(daemon, 'run_reader', return_value={}), patch.object(daemon, 'notify'):
            daemon.analyze(message)
            assert len(requests) == 1 and report.read_bytes() == before
            ai_runner.analyze_api(message, folder)
        assert len(requests) == 2 and requests[-1]['messages'][0]['content'] == ENGLISH_ANALYSIS_PROMPT
        assert 'SYNTHETIC_ATTACHMENT_TEXT_101' in requests[-1]['messages'][1]['content']
        checks.append('frozen English prompt follows persisted language; cached existing report is unchanged with no AI recall')
        config['ui_language'] = 'es'
        (home / 'settings.json').write_text(json.dumps(config))
        with patch.object(ai_api.urllib.request, 'build_opener', side_effect=direct_local_opener), patch.object(ai_runner, 'api_config', return_value=(config, 'SYNTHETIC_KEY')), patch.object(daemon, 'run_reader', return_value={}), patch.object(daemon, 'notify') as notice:
            ai_runner.analyze_api(message, folder)
            assert len(requests) == 3 and requests[-1]['messages'][0]['content'] == SPANISH_ANALYSIS_PROMPT
            unavailable = {'uid': 102, 'subject': 'SYNTHETIC_REMOVED', 'from': 'synthetic@example.invalid',
                           'received_at': '2026-10-17T00:00:00+00:00', 'unavailable': True}
            daemon.analyze(unavailable)
            assert len(requests) == 3
            removed_report = next(output.rglob('SYNTHETIC_REMOVED-08-00.md'))
            contents = removed_report.read_text()
            assert '## 1. Correo nuevo' in contents and '## 6. Respuesta sugerida' in contents
            assert 'revisa el archivo o la papelera' in contents
            assert notice.call_args_list[0].args[1] == 'Tienes un correo nuevo'
            assert notice.call_args.args[1] == '✅ Informe Markdown del correo listo'
            daemon.analyze(message)
            assert len(requests) == 3 and report.read_bytes() == before
        checks.append('frozen Spanish prompt, unavailable-message Markdown fallback and notifications use Spanish; no AI for removed mail; cached existing reports remain unchanged')

    finally:
        server.shutdown(); server.server_close()
    print(json.dumps({'ok': True, 'checks': checks}, ensure_ascii=False))
