"""Check mailbox cheaply; analyze new mail in a nonpersistent AI session."""
import datetime
import fcntl
import json
import os
import pathlib
import subprocess
import sys
import time
import uuid
from mail_prompt import analysis_prompt
from mail_prompt import clean_internal_source_tags
from mail_check_diagnostics import MailCheckError, check_stage, check_facts, check_marker, check_message, worker_error
from runtime_paths import data_home, child_command, codex_executable
from mailbox_config import mailbox_id, normalize, MailConnectionError, connect, selectable_folders, mail_error
_FOLDER_CACHE = {}
_MESSAGE_ID_CACHE = {}
os.umask(0o077)
BASE = data_home()
DATA = BASE / 'mail_watch'
CONTROL = DATA
ACTIVE_HOME = BASE
ACTIVE_ID = None
ACTIVE_CONNECTION = None
READER = BASE / 'mail_watch.py'
EXPORTER = BASE / 'mail_export.py'
CODEX = '/Applications/ChatGPT.app/Contents/Resources/codex-cli/CodexCLI.app/Contents/MacOS/codex'
PYTHON = sys.executable
STATUS = DATA / 'service.json'
SETTINGS = BASE / 'settings.json'
CHECK_REQUEST = DATA / 'check.request'
NOTIFICATIONS = BASE / 'notifications' / 'pending'
APP = pathlib.Path(os.environ.get('BENSON_MAIL_APP', str(pathlib.Path.home() / 'Applications' / '邮件小秘书.app')))
DATA.mkdir(parents=True, exist_ok=True)

_settings_signature = None
_settings_cache = {}
def settings():
    global _settings_signature, _settings_cache
    try:
        stat = SETTINGS.stat()
    except FileNotFoundError:
        _settings_signature = None
        _settings_cache = {}
        return {}
    signature = (str(SETTINGS), stat.st_mtime_ns, stat.st_ctime_ns, stat.st_size)
    if signature != _settings_signature:
        value = json.loads(SETTINGS.read_text(encoding='utf-8'))
        _settings_cache = value
        _settings_signature = signature
    return _settings_cache.copy()

def runtime_text(zh, en, es):
    """Keep daemon-created notifications and fallback reports in the selected UI language."""
    try:
        language = settings().get('ui_language')
    except (OSError, ValueError, AttributeError):
        language = None  # Reporting a damaged settings file must not crash the error notification path.
    return {'en': en, 'es': es, 'chinglish': en}.get(language, zh)


def unavailable_report(language=None):
    reports = {
        'zh': ('新邮件提醒', '这封邮件在读取前已移出收件箱或删除。', '谁发的', '未知。', '说了啥', '无法读取。',
               '我要干什么', '如需查看，请检查归档或垃圾箱。', '附件里有什么', '未知。', '我该怎么回Ta', '无法建议。'),
        'en': ('New email', 'This message was moved out of the inbox or deleted before it could be read.', 'Sender', 'Unknown.', 'Summary', 'Unavailable.',
               'What I need to do', 'Check the archive or trash if you need to read it.', 'Attachments', 'Unknown.', 'Suggested reply', 'Cannot suggest a reply.'),
        'es': ('Correo nuevo', 'Este mensaje se movió fuera de la bandeja de entrada o se eliminó antes de que pudiera leerse.', 'Remitente', 'Desconocido.', 'Resumen', 'No se puede leer.',
               'Qué debo hacer', 'Si necesitas consultarlo, revisa el archivo o la papelera.', 'Adjuntos', 'Desconocidos.', 'Respuesta sugerida', 'No es posible sugerir una respuesta.')
    }
    parts = reports.get('en' if language == 'chinglish' else language, reports['zh'])
    return '\n\n'.join(f'## {number + 1}. {parts[number * 2]}\n\n{parts[number * 2 + 1]}' for number in range(6))


def enabled():
    global ACTIVE_CONNECTION
    value = settings()
    if not value.get('enabled', True):
        return False
    if ACTIVE_ID is not None and value.get('mailboxes') is not None:
        for profile in value['mailboxes']:
            if not profile.get('enabled', True):
                continue
            connection = profile['connection']
            if mailbox_id(connection) == ACTIVE_ID:
                return True
            if connection.get('read_all_mail') and ACTIVE_CONNECTION:
                configured = normalize(connection)
                active = normalize(ACTIVE_CONNECTION)
                if all(configured[key] == active[key] for key in configured if key != 'mail_folder'):
                    return True
        return False
    return True

def check_interval():
    value = settings().get('interval_seconds', 60)
    return max(10, min(86400, int(value)))

def publish(phase, **extra):
    previous = json.loads(STATUS.read_text()) if STATUS.exists() else {}
    previous.update({'running': True, 'mode': 'automatic-txt', 'phase': phase,
                     'heartbeat': datetime.datetime.now().astimezone().isoformat(), **extra})
    atomic(STATUS, json.dumps(previous, ensure_ascii=False))

def log(message):
    print(datetime.datetime.now().astimezone().isoformat(), message, flush=True)


def _message_id_key(message):
    import re
    value = str(message.get('message_id') or '').strip()
    if not re.fullmatch(r'<[^<>\s]{1,990}>', value):
        return None
    account = str(message.get('mailbox_account') or '').strip().casefold()
    return (account, value[1:-1].casefold()) if account else None


def duplicate_all_folder_message(message):
    """Suppress duplicate folder copies only when a valid Message-ID matches."""
    if not message.get('read_all_mail'):
        return False
    key = _message_id_key(message)
    if not key:
        return False
    value = settings()
    output = pathlib.Path(value.get('output_dir') or pathlib.Path.home() / 'Documents' / '邮件').expanduser()
    cache_key = str(output.resolve())
    cached = _MESSAGE_ID_CACHE.get(cache_key)
    now = time.monotonic()
    if cached is None or now - cached[0] > 60:
        from report_layout import report_files
        from report_metadata import read_metadata
        identifiers = set()
        for report in report_files(output):
            try:
                existing = read_metadata(BASE, report)
                existing_key = _message_id_key(existing)
                if existing_key:
                    identifiers.add(existing_key)
            except (OSError, ValueError, TypeError):
                continue
        cached = (now, identifiers)
        _MESSAGE_ID_CACHE[cache_key] = cached
    return key in cached[1]


def remember_all_folder_message(message):
    if not message.get('read_all_mail'):
        return
    key = _message_id_key(message)
    if not key:
        return
    value = settings()
    output = pathlib.Path(value.get('output_dir') or pathlib.Path.home() / 'Documents' / '邮件').expanduser()
    cache_key = str(output.resolve())
    cached = _MESSAGE_ID_CACHE.setdefault(cache_key, (time.monotonic(), set()))
    cached[1].add(key)

def notify(message, title, report=None):
    from notification_policy import notifications_allowed, read_preferences
    if not notifications_allowed(read_preferences(SETTINGS)):
        return
    try:
        NOTIFICATIONS.mkdir(parents=True, exist_ok=True, mode=0o700)
        identifier = str(uuid.uuid4())
        atomic(NOTIFICATIONS / (identifier + '.json'), json.dumps({
            'id': identifier, 'title': title[:100], 'body': message[:500],
            'created': time.time(), 'report': report,
        }, ensure_ascii=False))
        if APP.exists():
            running = subprocess.run(['/usr/bin/pgrep', '-x', 'BensonMailMac'], capture_output=True, timeout=5)
            if running.returncode:
                subprocess.run(['/usr/bin/open', '-g', '-j', str(APP), '--args', '--background'],
                               capture_output=True, timeout=10, check=True)
    except (OSError, subprocess.SubprocessError):
        log('Native notification queued or unavailable; report retained')

def atomic(path, text):
    temp = path.with_suffix(path.suffix + '.tmp')
    temp.write_text(text, encoding='utf-8')
    temp.replace(path)

def run_reader(*args):
    command = child_command('mail_watch', *args) if getattr(sys, 'frozen', False) else [PYTHON, str(READER), *args]
    environment = {**os.environ, 'BENSON_MAIL_HOME': str(ACTIVE_HOME)}
    if ACTIVE_CONNECTION:
        environment['BENSON_MAIL_ACCOUNT'] = str(ACTIVE_CONNECTION.get('account', ''))
    phase = 'ack' if args and args[0] == 'ack' else 'scan'
    with check_stage(phase):
        result = subprocess.run(command, capture_output=True, text=True, timeout=180, env=environment)
        try:
            value = json.loads(result.stdout)
        except ValueError:
            value = None
        if not isinstance(value, dict):
            raise worker_error(None, phase, 'MAIL_READER_RESPONSE_INVALID', exit_code=result.returncode) from None
        if result.returncode:
            if value.get('error') == 'MailConnectionError' and isinstance(value.get('detail'), str):
                error = MailConnectionError(value['detail'])
                code = value.get('http_code')
                error.code = code if type(code) is int and 100 <= code <= 599 else None
                error.returncode = result.returncode
                error.mail_check_worker = value.get('diagnostic')
                raise error
            raise worker_error(value.get('diagnostic'), phase, 'MAIL_READER_RESPONSE_INVALID', exit_code=result.returncode)
        return value


def export_report(folder):
    with check_stage('report_save'):
        command = child_command('mail_export', folder / 'mail.json', folder / 'answer.txt') if getattr(sys, 'frozen', False) else [PYTHON, str(EXPORTER), str(folder / 'mail.json'), str(folder / 'answer.txt')]
        result = subprocess.run(command, capture_output=True, text=True, timeout=30)
        try:
            value = json.loads(result.stdout)
        except ValueError:
            value = None
        if result.returncode or not isinstance(value, dict) or not isinstance(value.get('saved'), str) or not value['saved']:
            raise worker_error(value.get('diagnostic') if isinstance(value, dict) else None,
                               'report_save', 'MAIL_EXPORT_RESPONSE_INVALID', exit_code=result.returncode) from None
        target = value['saved']
        atomic(folder / 'saved.json', json.dumps({'saved': target}, ensure_ascii=False))
    return target


def save_blocked_original(message, decision):
    from blocked_report import render_original
    original = BASE / 'blocked_mail' / decision['id'] / 'message.eml'
    if not original.is_file():
        original = DATA / str(message['uid']) / 'message.eml'
    raw = original.read_bytes() if original.is_file() else None
    # Mark this as an original-only report so history backfill will not treat
    # it as an already completed AI summary.
    cached = {**decision['message'], 'report_type': 'blocked_original'}
    from mail_export import export
    return str(export(cached, render_original(cached, decision['reason'],
                                              settings().get('ui_language', 'zh'), raw), base=BASE))


def analyze(message):
    uid = str(message['uid'])
    with check_stage('status'):
        publish('analyzing', current_subject=message.get('subject', runtime_text('无主题', 'No subject', 'Sin asunto')), error=None)
    with check_stage('queue'):
        folder = (BASE / 'blocked_mail' / message['_policy_record_id'] / 'work') if message.get('_policy_record_id') else DATA / uid
        folder.mkdir(parents=True, exist_ok=True)
        # Cached manual records are deliberately independent from current mailbox UID state.
        folder.mkdir(exist_ok=True)
        atomic(folder / 'mail.json', json.dumps(message, ensure_ascii=False, indent=2))
        answer = folder / 'answer.txt'
        marker = folder / 'notified'
        if not marker.exists():
            notice = runtime_text('发件人：', 'Sender: ', 'Remitente: ') + message.get('from', '')
            notice += '\n' + runtime_text('主题：', 'Subject: ', 'Asunto: ') + message.get('subject', '')
            notice += '\n' + runtime_text('正在整理六项内容，完成后自动保存 Markdown。', 'Preparing the six sections; the Markdown report will be saved automatically.', 'Preparando las seis secciones; el informe Markdown se guardará automáticamente.')
            notify(notice, runtime_text('你有一封新邮件', 'You have a new email', 'Tienes un correo nuevo'))
            atomic(marker, datetime.datetime.now().astimezone().isoformat())
    with check_stage('queue'):
        needs_analysis = not answer.exists() or not answer.read_text(encoding='utf-8').strip()
    if needs_analysis:
        if message.get('unavailable'):
            with check_stage('queue'):
                fallback = unavailable_report(settings().get('ui_language'))
                atomic(answer, fallback)
                message['date'] = datetime.datetime.now(datetime.timezone.utc).strftime('%a, %d %b %Y %H:%M:%S %z')
                atomic(folder / 'mail.json', json.dumps(message, ensure_ascii=False))
        else:
            with check_stage('ai_consent'):
                current_settings = settings()
                profiles = current_settings.get('mailboxes') or []
                gmail_profile = next((item for item in profiles
                                      if item.get('connection', {}).get('mail_provider') == 'gmail'
                                      and item.get('connection', {}).get('account', '').casefold() ==
                                      str(message.get('mailbox_account', '')).casefold()), None)
                if message.get('mail_provider') == 'gmail' or gmail_profile:
                    if not gmail_profile or not gmail_profile.get('connection', {}).get('gmail_ai_consent', False):
                        atomic(STATUS, json.dumps({'running': True, 'mode': 'automatic-txt',
                            'phase': 'consent_required', 'consent_required': True,
                            'consent_account': message.get('mailbox_account', ''),
                            'heartbeat': datetime.datetime.now().astimezone().isoformat(),
                            'account': message.get('mailbox_account', ''), 'subject': message.get('subject', ''),
                            'detail': runtime_text(
                                '此 Gmail 账号尚未同意将邮件内容发送给所选 AI；请到该账号邮箱设置中开启。',
                                'This Gmail account has not consented to sending message content to the selected AI; enable it in this account’s mailbox settings.',
                                'Esta cuenta de Gmail no ha aceptado enviar el contenido de sus mensajes a la IA elegida; actívalo en la configuración de esta cuenta.')}, ensure_ascii=False))
                        raise MailCheckError('ai_consent', 'GMAIL_AI_CONSENT_REQUIRED')
            with check_stage('ai_analysis'):
                prompt = analysis_prompt(current_settings.get('ui_language'), current_settings.get('summary_prompt'))
                temp = folder / 'answer.generated.txt'
                temp.unlink(missing_ok=True)
                provider = current_settings.get('ai_provider', 'codex')
                if provider in ('api', 'deepseek_harness'):
                    from ai_runner import analyze_api
                    summary = analyze_api(message, folder, language=current_settings.get('ui_language', 'zh'))
                    with check_stage('queue'):
                        atomic(temp, summary)
                else:
                    try:
                        executable = codex_executable()
                    except (FileNotFoundError, RuntimeError) as error:
                        raise MailCheckError('ai_analysis', 'AI_CLI_MISSING') from error
                    from mail_chat import codex_options
                    from cli_diagnostics import codex_failure
                    with (folder / 'analysis.log').open('w', encoding='utf-8') as out:
                        result = subprocess.run([executable, 'exec', '--ephemeral', '--skip-git-repo-check', '-s', 'read-only', '--color', 'never', *codex_options(current_settings), '-C', str(folder), '-o', str(temp), prompt], stdout=out, stderr=subprocess.STDOUT, timeout=900)
                    if result.returncode != 0:
                        with (folder / 'analysis.log').open('rb') as diagnostic:
                            diagnostic.seek(0, 2); diagnostic.seek(max(0, diagnostic.tell() - 65536))
                            detail = diagnostic.read(65536).decode('utf-8', errors='replace')
                        raise codex_failure(result.returncode, detail, model=current_settings.get('cli_model', ''), language=current_settings.get('ui_language', 'zh'))
                if not temp.exists() or not temp.read_text(encoding='utf-8').strip():
                    raise MailCheckError('ai_analysis', 'AI_NO_REPORT')
            with check_stage('queue'):
                atomic(temp, clean_internal_source_tags(temp.read_text(encoding='utf-8')))
                if settings().get('ai_provider', 'codex') == 'codex':
                    from assistant_tools import record_usage
                    try: record_usage('codex', current_settings.get('cli_model', ''), root=BASE)
                    except Exception: pass
                temp.replace(answer)
    target = export_report(folder)
    with check_stage('ack'):
        remember_all_folder_message(message)
    if not message.get('_policy_record_id'):
        run_reader('ack', uid)
    notify(runtime_text('六项报告已保存：\n', 'Six-section report saved:\n', 'Informe de seis secciones guardado:\n') + target, runtime_text('✅ 新邮件 Markdown 已完成', '✅ New email Markdown report ready', '✅ Informe Markdown del correo listo'), report=target)
    log('report saved for UID ' + uid + ': ' + target)
    with check_stage('status'):
        publish('idle', latest_report=target, current_subject=None)

def main():
    with (CONTROL / 'daemon.lock').open('w') as lock:
        fcntl.flock(lock, fcntl.LOCK_EX | fcntl.LOCK_NB)
        monitor()

def mailbox_profiles(value):
    if value.get('mailboxes') is None:
        return [None]  # Legacy single-mailbox installation.
    profiles = value['mailboxes']
    identities = [mailbox_id(normalize(p['connection'])) for p in profiles]
    if len(identities) != len(set(identities)):
        raise ValueError(runtime_text('邮箱配置存在重复连接，请重新保存。', 'Duplicate mailbox connections found. Save the mailbox settings again.', 'Hay conexiones de correo duplicadas. Vuelve a guardar la configuración del buzón.'))
    return [p for p in profiles if p.get('enabled', True)]


def activate_profile(profile, value):
    global DATA, ACTIVE_HOME, ACTIVE_ID, ACTIVE_CONNECTION
    if profile is None:
        DATA, ACTIVE_HOME, ACTIVE_ID, ACTIVE_CONNECTION = CONTROL, BASE, None, None
        return
    connection = profile['connection']
    identifier = mailbox_id(normalize(connection))
    ACTIVE_ID, ACTIVE_CONNECTION = identifier, connection
    ACTIVE_HOME = BASE / 'mailboxes' / identifier
    DATA = ACTIVE_HOME / 'mail_watch'
    DATA.mkdir(parents=True, exist_ok=True)
    # Preserve the original baseline and pending work when upgrading an existing mailbox.
    original = CONTROL / 'state.json'
    if original.exists() and not (DATA / 'state.json').exists():
        state = json.loads(original.read_text())
        legacy_id = state.get('mailbox_key')
        first = value.get('mailboxes', [{}])[0].get('connection', {})
        if legacy_id == identifier or (not legacy_id and first and mailbox_id(first) == identifier):
            for path in CONTROL.iterdir():
                if path.name in ('daemon.lock', 'service.json', 'check.request'):
                    continue
                target = DATA / path.name
                if not target.exists():
                    path.rename(target)
    archived = BASE / 'mailbox-archives' / identifier / 'mail_watch'
    if archived.exists() and not (DATA / 'state.json').exists():
        for path in archived.iterdir():
            if not (DATA / path.name).exists():
                path.rename(DATA / path.name)
    atomic(ACTIVE_HOME / 'settings.json', json.dumps({**value, 'mailbox': connection}, ensure_ascii=False))


def scan_profiles(profiles, value):
    """Expand all-folder accounts into per-folder profiles with isolated state identities."""
    now = time.monotonic()
    expanded = []
    for profile in profiles:
        connection = profile['connection'] if profile else {}
        if not connection.get('read_all_mail'):
            expanded.append((profile, None))
            continue
        key = mailbox_id(connection)
        cached = _FOLDER_CACHE.get(key)
        if cached and now - cached[0] < 900:
            folders = cached[1]
        else:
            try:
                with check_stage('folder_list'):
                    activate_profile(profile, value)
                    from mail_connection_io import load
                    selected, secret = load(ACTIVE_HOME)
                    client = connect(selected, secret)
                    try:
                        folders = selectable_folders(client)
                    finally:
                        try: client.logout()
                        except Exception: pass
                if not folders:
                    folders = [connection.get('mail_folder') or 'INBOX']
                _FOLDER_CACHE[key] = (now, folders)
            except Exception as error:
                expanded.append((profile, error))
                continue
        for folder in folders:
            expanded.append(({**profile, 'connection': {**connection, 'mail_folder': folder}}, None))
    return expanded


def check_profiles():
    """Each account failure is isolated; all enabled accounts are checked in a cycle."""
    global DATA, ACTIVE_HOME, ACTIVE_ID, ACTIVE_CONNECTION
    with check_stage('settings'):
        value = settings()
        profiles = mailbox_profiles(value)
    log(f'mail check cycle started: {len(profiles)} mailbox(es)')
    scan = scan_profiles(profiles, value)
    failures = []
    pending = []
    for profile, discovery_error in scan:
        if not settings().get('enabled', True):
            break
        try:
            if discovery_error:
                raise discovery_error
            with check_stage('queue'):
                activate_profile(profile, value)
                if not enabled():
                    continue
                from mail_policy import queued_records, update_record
                profile_identity = ACTIVE_ID
                if profile_identity is None and (DATA / 'state.json').exists():
                    profile_identity = json.loads((DATA / 'state.json').read_text()).get('mailbox_key')
            with check_stage('queue'):
                records = queued_records(BASE, profile_identity)
            for record in records:
                if not enabled(): break
                with check_stage('queue'):
                    update_record(BASE, record['id'], 'processing')
                try:
                    cached = record['message']
                    cached['_policy_record_id'] = record['id']
                    with check_stage('ai_analysis'):
                        analyze(cached)
                    with check_stage('queue'):
                        update_record(BASE, record['id'], 'summarized')
                except Exception as error:
                    try:
                        update_record(BASE, record['id'], 'error', error)
                    except Exception:
                        pass  # Do not replace the actual mailbox failure with a secondary logging error.
                    raise
            with check_stage('status'):
                publish('checking', error=None, current_account=profile['connection']['account'] if profile else None)
            log('mailbox check started')
            with check_stage('scan'):
                result = run_reader()
            log('mailbox scan succeeded')
            if result.get('pending_messages', 0):
                with check_stage('queue'):
                    messages = json.loads(pathlib.Path(result['report']).read_text(encoding='utf-8'))
                for message in messages:
                    if not enabled():
                        break
                    with check_stage('queue'):
                        duplicate = duplicate_all_folder_message(message)
                    if duplicate:
                        with check_stage('ack'):
                            run_reader('ack', str(message['uid']))
                        continue
                    with check_stage('rules'):
                        from mail_policy import intercept
                        skipped = intercept(BASE, message, message.get('mailbox_key', ACTIVE_ID), message.get('uidvalidity', ''),
                                            message['uid'], bypass_sender_rules=bool(message.get('historical')) and not bool(message.get('apply_mail_policy', False)),
                                            details=True)
                    if skipped:
                        if skipped['save_original']:
                            with check_stage('report_save'):
                                target = save_blocked_original(message, skipped)
                            remember_all_folder_message(message)
                            log('blocked original report saved for UID ' + str(message['uid']) + ': ' + target)
                        with check_stage('ack'):
                            run_reader('ack', str(message['uid']))
                        continue
                    with check_stage('ai_analysis'):
                        analyze(message)
            with check_stage('queue'):
                state = DATA / 'state.json'
                if state.exists():
                    pending.extend(json.loads(state.read_text()).get('pending', []))
        except Exception as error:
            try:
                from assistant_tools import record_diagnostic
                record_diagnostic(BASE, 'mail_check', error)
            except Exception:
                pass
            label = profile['connection']['account'] if profile else runtime_text('邮箱', 'Mailbox', 'Buzón')
            facts = check_facts(error)
            failures.append(label + '：' + check_message(error, facts, value.get('ui_language', 'zh')))
            log('mail check failed: ' + check_marker(facts))
    DATA, ACTIVE_HOME, ACTIVE_ID, ACTIVE_CONNECTION = CONTROL, BASE, None, None
    return failures, pending, len(profiles)


def monitor():
    from report_layout import migrate_reports
    try:
        migration = migrate_reports(BASE, settings())
        if migration.get('errors'):
            log('Report layout migration retained reports needing attention; see migration journal')
    except (OSError, ValueError, RuntimeError):
        log('Report layout migration unavailable; existing reports retained')
    last_error = None
    last_error_notice = float('-inf')

    def notify_check_error(detail):
        nonlocal last_error_notice
        now = time.monotonic()
        if now - last_error_notice >= 30 * 60:
            notify(detail, runtime_text('邮件小秘书需要检查', 'Email Assistant needs attention', 'Asistente de correo electrónico necesita atención'))
            last_error_notice = now

    log('automatic Markdown monitor started; empty checks never invoke AI')
    next_check = 0
    last_started = None
    previous_interval = None
    last_heartbeat = 0
    while True:
        try:
            with check_stage('settings'):
                listening = enabled()
            if not listening:
                if time.monotonic() - last_heartbeat >= 15 or next_check != 0 or last_started is not None:
                    with check_stage('status'):
                        publish('paused', current_subject=None)
                    last_heartbeat = time.monotonic()
                time.sleep(1)
                next_check = 0
                last_started = None
                continue
            with check_stage('settings'):
                interval = check_interval()
            if interval != previous_interval:
                next_check = last_started + interval if last_started is not None else 0
                previous_interval = interval
            if time.monotonic() < next_check and not CHECK_REQUEST.exists():
                if time.monotonic() - last_heartbeat >= 15:
                    with check_stage('status'):
                        publish('error' if last_error else 'idle')
                    last_heartbeat = time.monotonic()
                time.sleep(1)
                continue
            with check_stage('queue'):
                CHECK_REQUEST.unlink(missing_ok=True)
            started = time.monotonic()
            last_started = started
            last_heartbeat = started
            failures, pending, count = check_profiles()
            detail = '\n'.join(failures) if failures else None
            with check_stage('status'):
                publish(('error' if failures else 'idle') if enabled() else 'paused',
                        last_check=datetime.datetime.now().astimezone().isoformat(), pending=pending,
                        error=detail, current_subject=None, current_account=None, mailbox_count=count)
            if detail and detail != last_error:
                notify_check_error(detail)
            last_error = detail
            if not failures:
                log('mailbox check succeeded')
            next_check = started + interval
        except Exception as error:
            facts = check_facts(error)
            try:
                language = settings().get('ui_language', 'zh')
            except Exception:
                language = 'zh'
            detail = check_message(error, facts, language)
            log('mail check failed: ' + check_marker(facts))
            try:
                from assistant_tools import record_diagnostic
                record_diagnostic(BASE, 'mail_check', error)
            except Exception:
                pass
            # Disk/permission errors can make the status file itself unwritable.
            try:
                publish('error', error=detail, current_subject=None)
            except OSError:
                pass
            if detail != last_error:
                notify_check_error(detail)
            last_error = detail
            # Poll for manual checks while waiting to retry, even with invalid settings.
            try:
                delay = check_interval()
            except (OSError, ValueError, TypeError, AttributeError):
                delay = 60
            next_check = time.monotonic() + delay
            time.sleep(1)

if __name__ == '__main__':
    if len(sys.argv) > 1 and sys.argv[1] == '--export-one':
        print(json.dumps({'saved': export_report(pathlib.Path(sys.argv[2]))}, ensure_ascii=False), flush=True)
    elif len(sys.argv) > 1 and sys.argv[1] == '--analyze-one':
        analyze(json.loads(pathlib.Path(sys.argv[2]).read_text(encoding='utf-8')))
    else:
        main()
