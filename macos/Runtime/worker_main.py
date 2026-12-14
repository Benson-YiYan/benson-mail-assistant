"""Standalone bundled worker. Never requires system Python or developer tools."""
import json
import os
from pathlib import Path
import runpy
import sys

def main():
    args = sys.argv[1:]
    # These arguments precede the selected operation in launchd and tests.
    for option, variable in [('--home', 'BENSON_MAIL_HOME'), ('--app', 'BENSON_MAIL_APP')]:
        if option in args:
            index = args.index(option)
            os.environ[variable] = args[index + 1]
            del args[index:index + 2]
    operation = args.pop(0) if args else '--daemon'
    if operation == '--render-markdown-batch':
        from markdown_render import render
        request = json.load(sys.stdin)
        if not isinstance(request, list) or any(not isinstance(text, str) for text in request):
            raise ValueError('Invalid Markdown batch.')
        json.dump([render(text) for text in request], sys.stdout, ensure_ascii=False)
        return
    if operation == '--render-markdown':
        from markdown_render import render
        print(render(sys.stdin.read(), args[0] if args else "markdown"), end='')
        return
    from runtime_paths import data_home
    home = data_home()
    home.mkdir(parents=True, exist_ok=True, mode=0o700)
    os.umask(0o077)
    if operation == '--daemon':
        os.environ['BENSON_MAIL_BACKGROUND'] = '1'
        _trim_daemon_logs(home)
    # Bundle a trusted CA store and also honor the user's macOS trust store.
    import certifi
    import truststore
    os.environ.setdefault('SSL_CERT_FILE', certifi.where())
    truststore.inject_into_ssl()
    if operation == '--codex-models':
        from codex_models import list_models
        config = json.loads(sys.stdin.read() or '{}')
        try:
            print(json.dumps(list_models(config)))
        except Exception as error:
            from cli_diagnostics import describe_error
            print(json.dumps({'error': describe_error(error, 'model_list')}))
            raise SystemExit(1)
        return
    if operation == '--test-tls':
        import ssl
        # Exercise the packaged SSL runtime without credentials or network traffic.
        context = ssl.create_default_context()
        print(json.dumps({'ok': context.verify_mode == ssl.CERT_REQUIRED and context.check_hostname}))
        return
    if operation == '--migrate-reports':
        from report_layout import migrate_reports
        try:
            config_path = home / 'settings.json'
            config = json.loads(config_path.read_text(encoding='utf-8')) if config_path.exists() else {}
            print(json.dumps({'ok': True, **migrate_reports(home, config)}, ensure_ascii=False))
        except Exception as error:
            print(json.dumps({'ok': False, 'error': str(error)}, ensure_ascii=False))
            raise SystemExit(1)
        return
    if operation in ('--assistant-tools', '--assistant-features'):
        from assistant_tools import dispatch
        try:
            request = json.loads(Path(args[0]).read_text(encoding='utf-8'))
            if request.get('action') == 'mail_agent' and request.get('op') == 'send':
                from mail_agent import dispatch as agent_dispatch
                from mail_chat import _atomic
                from time import monotonic
                progress = Path(args[0]).with_suffix('.progress')
                last = 0
                def publish(text):
                    nonlocal last
                    now = monotonic()
                    if not text or now - last >= .2:
                        _atomic(progress, text)
                        last = now
                result = agent_dispatch(home, request, on_progress=publish)
            else:
                result = dispatch(home, request)
            print(json.dumps({'ok': True, **result}, ensure_ascii=False))
        except Exception as error:
            try:
                from assistant_tools import record_diagnostic
                record_diagnostic(home, locals().get('request', {}).get('action') or locals().get('request', {}).get('op') or operation.lstrip('-'), error)
            except Exception: pass
            from cli_diagnostics import describe_error
            detail = describe_error(error, locals().get('operation', 'operation'))
            print(json.dumps({'ok': False, 'error': detail}, ensure_ascii=False))
            raise SystemExit(1)
        return
    if operation == '--mail-policy':
        from mail_policy import policy_status, policy_save, policy_remove_records, policy_summarize_records
        try:
            if not args:
                raise ValueError('Missing policy request')
            request = json.loads(Path(args[0]).read_text(encoding='utf-8'))
            action = request.get('action')
            if action == 'status':
                result = policy_status(home)
            elif action == 'save':
                result = policy_save(home, request.get('policy'))
            elif action == 'remove_records':
                result = policy_remove_records(home, request.get('ids'))
            elif action == 'summarize_records':
                result = policy_summarize_records(home, request.get('ids'))
                (home / 'mail_watch').mkdir(parents=True, exist_ok=True, mode=0o700)
                (home / 'mail_watch' / 'check.request').touch()
            else:
                raise ValueError('Unknown policy action')
            print(json.dumps({'ok': True, **result}, ensure_ascii=False))
        except Exception as error:
            try:
                from assistant_tools import record_diagnostic
                record_diagnostic(home, locals().get('request', {}).get('action') or locals().get('request', {}).get('op') or operation.lstrip('-'), error)
            except Exception: pass
            from cli_diagnostics import describe_error
            detail = describe_error(error, locals().get('operation', 'operation'))
            print(json.dumps({'ok': False, 'error': detail}, ensure_ascii=False))
            raise SystemExit(1)
        return
    if operation in ('--report-retry', '--chat-history', '--chat-send'):
        from mail_chat import report_retry, chat_history, chat_send
        try:
            if operation == '--chat-send':
                if not args:
                    raise ValueError('Missing chat request')
                request = json.loads(Path(args[0]).read_text(encoding='utf-8'))
                progress = Path(args[0]).with_suffix('.progress')
                accumulated = ''
                last_progress = 0
                def delta(text):
                    nonlocal accumulated, last_progress
                    import time
                    from mail_chat import clean_internal_source_tags, _atomic
                    accumulated += text
                    now = time.monotonic()
                    if now - last_progress >= .3:
                        _atomic(progress, clean_internal_source_tags(accumulated))
                        last_progress = now
                result = chat_send(home, request['path'], request.get('text', ''), request.get('files', []), on_delta=delta, limit=request.get('limit'))
            else:
                if not args:
                    raise ValueError('Missing report path')
                result = (report_retry(home, args[0]) if operation == '--report-retry'
                          else chat_history(home, args[0], int(args[1]) if len(args) > 1 else None))
            print(json.dumps({'ok': True, **result}, ensure_ascii=False))
        except Exception as error:
            try:
                from assistant_tools import record_diagnostic
                record_diagnostic(home, locals().get('request', {}).get('action') or locals().get('request', {}).get('op') or operation.lstrip('-'), error)
            except Exception: pass
            from cli_diagnostics import describe_error
            detail = describe_error(error, locals().get('operation', 'operation'))
            print(json.dumps({'ok': False, 'error': detail}, ensure_ascii=False))
            raise SystemExit(1)
        return
    if operation == '--test-api':
        from ai_probe import test_connection
        try:
            config = json.loads((home / 'settings.json').read_text(encoding='utf-8'))
            print(test_connection(home, config))
        except Exception as error:
            try:
                from assistant_tools import record_diagnostic
                record_diagnostic(home, 'test_api', error)
            except Exception:
                pass
            from cli_diagnostics import describe_error
            print(describe_error(error, 'test_api'))
            raise SystemExit(1)
        return
    if operation in ('--language-status', '--download-language'):
        from language_packs import status, download, LanguagePackError
        try:
            result = status(home, 'macos') if operation == '--language-status' else download(home, args[0] if args else '', 'macos')
            print(json.dumps(result, ensure_ascii=False))
        except (LanguagePackError, OSError) as error:
            print(json.dumps({'ok': False, 'error': str(error)}, ensure_ascii=False))
            raise SystemExit(1)
        return
    modules = {'--daemon': 'mail_daemon', '--reader': 'mail_watch',
               '--mail_watch': 'mail_watch', '--mail_export': 'mail_export',
               '--test-api': 'ai_runner'}
    if operation == '--find-codex':
        from runtime_paths import codex_executable
        print(codex_executable(args[0] if args else ''))
        return
    if operation == '--diagnose':
        from pypdf import PdfReader
        from zoneinfo import ZoneInfo
        print(json.dumps({'ok': True, 'frozen': bool(getattr(sys, 'frozen', False)),
                          'home': str(home), 'pdf': PdfReader.__name__,
                          'timezone': str(ZoneInfo('Asia/Shanghai'))}))
        return
    if operation == '--harness-fixture':
        from harness_smoke import fixture
        fixture()
        return
    if operation == '--harness-self-test':
        from harness_smoke import run
        print(json.dumps(run()))
        return
    if operation == '--self-test':
        from worker_selftest import run
        run()
        return
    if operation == '--update-install':
        from update_install import main as update_main
        raise SystemExit(update_main(args))
    if operation == '--outlook-token':
        from outlook_token import main as token_main
        token_main()
        return
    if operation == '--oauth-login':
        # Contract for the native UI:
        #   worker --home HOME --oauth-login PROVIDER EMAIL CLIENT_ID --tenant TENANT --private-input
        # Private fields arrive as one bounded JSON object on stdin, never argv.
        import argparse
        from oauth_client import authorize
        parser = argparse.ArgumentParser(prog='oauth-login')
        parser.add_argument('provider', choices=('google', 'microsoft'))
        parser.add_argument('email')
        parser.add_argument('client_id')
        parser.add_argument('--tenant', default='common')
        parser.add_argument('--private-input', action='store_true')
        parser.add_argument('--gmail-trash', action='store_true')
        values = parser.parse_args(args)
        try:
            if not values.private_input:
                raise ValueError('Secure OAuth login input is required.')
            raw = sys.stdin.buffer.read(8193)
            if not raw or len(raw) > 8192:
                raise ValueError('OAuth login input is invalid.')
            private = json.loads(raw)
            if not isinstance(private, dict) or set(private) != {'client_secret', 'mailbox_proxy'}:
                raise ValueError('OAuth login input is invalid.')
            client_secret = private.get('client_secret', '')
            proxy = private.get('mailbox_proxy')
            if not isinstance(client_secret, str) or not isinstance(proxy, dict) or set(proxy) != {
                'proxy_mode', 'proxy_host', 'proxy_port'
            }:
                raise ValueError('OAuth login input is invalid.')
            credential = authorize(
                values.provider, values.email, values.client_id,
                tenant=values.tenant, client_secret=client_secret, mailbox_proxy=proxy, gmail_trash=values.gmail_trash,
            )
            print(json.dumps(credential, ensure_ascii=False, separators=(',', ':')))
        except Exception as error:
            from cli_diagnostics import describe_error
            print(json.dumps({
                'ok': False,
                'error': describe_error(error, 'oauth_sign_in'),
            }, ensure_ascii=False))
            raise SystemExit(1)
        return
    if operation == '--test-mail':
        os.environ.pop('BENSON_MAIL_BACKGROUND', None)
        os.environ['BENSON_MAIL_KEYCHAIN_RETRY'] = '1'
        from mail_connection_io import test
        test(args[0] if args else None)
        return
    if operation not in modules:
        raise SystemExit('Unknown worker operation')
    sys.argv = [modules[operation], *args]
    runpy.run_module(modules[operation], run_name='__main__')


def _trim_daemon_logs(home, limit=500):
    """Keep the newest 500 lines from launchd stdout and stderr logs."""
    for name in ('daemon.log', 'daemon-error.log'):
        path = home / name
        try:
            if not path.is_file():
                continue
            with path.open('rb') as stream:
                stream.seek(0, os.SEEK_END)
                size = stream.tell()
                # Read a bounded tail window; if lines are unusually huge, the
                # fallback below still limits the number of retained records.
                stream.seek(max(0, size - 1024 * 1024))
                tail = stream.read()
            lines = tail.splitlines()[-limit:]
            # launchd already opened stdout/stderr before starting us. Keep
            # these inodes in place, or live messages go to the unlinked log.
            if len(lines) < limit and size == len(tail):
                continue
            with path.open('r+b') as stream:
                stream.write(b'\n'.join(lines) + (b'\n' if lines else b''))
                stream.truncate()
        except OSError:
            # Log cleanup must never prevent the mail service from starting.
            pass

if __name__ == '__main__':
    try:
        main()
    except Exception as error:
        from cli_diagnostics import describe_error
        print(json.dumps({'ok': False, 'error': describe_error(error, 'worker')}, ensure_ascii=False))
        raise SystemExit(1)
