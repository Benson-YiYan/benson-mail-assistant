import email
import email.policy
import datetime
import imaplib
import json
import pathlib
import re
import subprocess
import sys
from runtime_paths import data_home
from mail_connection_io import load
from mailbox_config import connect, mailbox_id, MailConnectionError, mail_error, require_ok
from mail_check_diagnostics import MailCheckError, check_facts

ROOT = data_home() / 'mail_watch'
STATE = ROOT / 'state.json'
ROOT.mkdir(parents=True, exist_ok=True, mode=0o700)

def save(value):
    temp = STATE.with_suffix('.tmp')
    temp.write_text(json.dumps(value, ensure_ascii=False))
    temp.chmod(0o600)
    temp.replace(STATE)


secret = ''
connection = None
stage = '连接邮箱'
phase = 'queue'
try:
    if len(sys.argv) > 1 and sys.argv[1] == 'ack':
        phase = 'ack'
        state = json.loads(STATE.read_text())
        ids = set(sys.argv[2:])
        state['pending'] = [u for u in state['pending'] if str(u) not in ids]
        state['historical_pending'] = [u for u in state.get('historical_pending', []) if str(u) not in ids]
        state['historical_apply_policy'] = {str(uid): value for uid, value in state.get('historical_apply_policy', {}).items()
                                            if str(uid) not in ids}
        save(state)
        print(json.dumps({'acknowledged': list(ids)}))
        sys.exit(0)
    phase = 'credentials'
    connection, secret = load()
    phase = 'connect'
    client = connect(connection, secret)
    identity = mailbox_id(connection)
    phase = 'scan'
    stage = 'UIDVALIDITY 读取邮件文件夹标识'
    response = client.response('UIDVALIDITY')
    raw = response[1][0] if isinstance(response, tuple) and len(response) == 2 and response[1] else None
    validity = raw.decode('ascii', 'replace') if isinstance(raw, bytes) else str(raw or '')
    if not validity.isascii() or not validity.isdigit():
        raise MailCheckError('scan', 'MAIL_UIDVALIDITY_INVALID')
    stage = 'UID SEARCH 检查邮件编号'
    try:
        uid_data = require_ok(client.uid('search', None, 'ALL'), 'UID SEARCH')
    except Exception as error:
        if connection.get('mail_provider') == 'gmail':
            from mailbox_config import gmail_connection_error
            raise gmail_connection_error('messages.list', error) from None
        raise
    current_uids = {int(u) for u in uid_data[0].split()}
    phase = 'queue'
    stage = 'IMAP read-only retrieval or synchronization' if connection.get('ui_language') in ('en', 'chinglish') else 'IMAP 只读读取或同步'
    next_uid = max(current_uids, default=0) + 1
    if not STATE.exists():
        save({'uidvalidity': validity, 'next_uid': next_uid, 'pending': [], 'historical_pending': [], 'mailbox_key': identity})
        print(json.dumps({'initialized': True, 'existing_messages': len(current_uids), 'new_messages': 0}))
    else:
        state = json.loads(STATE.read_text())
        if state.get('mailbox_key', identity) != identity:
            raise MailCheckError('queue', 'MAIL_PROFILE_STATE_MISMATCH')
        state['mailbox_key'] = identity
        if state['uidvalidity'] != validity:
            raise MailCheckError('scan', 'MAIL_UIDVALIDITY_CHANGED')
        available = current_uids
        fresh = sorted(u for u in available if u >= state['next_uid'])
        state['pending'] = sorted(set(state['pending']) | set(fresh))
        state['next_uid'] = max(state['next_uid'], next_uid)
        save(state)
        from assistant_tools import consume_history, _root
        def queue_history(uids, policies):
            state['pending'] = sorted(set(state['pending']) | (set(uids) & available))
            state['historical_pending'] = sorted(set(state.get('historical_pending', [])) | (set(uids) & available))
            policy_by_uid = state.setdefault('historical_apply_policy', {})
            for uid in set(uids) & available:
                policy_by_uid[str(uid)] = bool(policies.get(str(uid), False))
            save(state)
        consume_history(_root(), identity, validity, queue_history)
        messages = []
        for uid in state['pending']:
            if uid not in available:
                messages.append({'uid': uid, 'uidvalidity': validity, 'unavailable': True, 'mailbox_key': identity,
                                 'mailbox_account': connection['account']})
                continue
            phase = 'fetch'
            stage = 'UID FETCH'
            status, data = client.uid('fetch', str(uid), '(INTERNALDATE BODY.PEEK[] FLAGS)')
            if status != 'OK':
                raise MailCheckError('fetch', 'MAIL_FETCH_REJECTED')
            fetched = next((item for item in data or () if isinstance(item, tuple)), None)
            if not fetched:
                raise MailCheckError('fetch', 'MAIL_FETCH_EMPTY')
            phase = 'message_read'
            raw = fetched[1]
            internaldate = re.search(rb'INTERNALDATE "([^"]+)"', fetched[0])
            received_at = datetime.datetime.strptime(internaldate.group(1).decode(), '%d-%b-%Y %H:%M:%S %z').isoformat() if internaldate else datetime.datetime.now(datetime.timezone.utc).isoformat()
            folder = ROOT / str(uid)
            folder.mkdir(exist_ok=True, mode=0o700)
            raw_path = folder / 'message.eml'
            raw_path.write_bytes(raw)
            raw_path.chmod(0o600)
            msg = email.message_from_bytes(raw, policy=email.policy.default)
            bodies, attachments = [], []
            for index, part in enumerate(msg.walk()):
                if part.is_multipart():
                    continue
                filename = part.get_filename()
                if filename or part.get_content_disposition() == 'attachment':
                    name = filename or 'attachment'
                    extension = pathlib.Path(name).suffix
                    if not re.fullmatch(r'\.[A-Za-z0-9]{1,10}', extension):
                        extension = '.bin'
                    path = folder / ('attachment-' + str(index) + extension)
                    payload = part.get_payload(decode=True) or b''
                    path.write_bytes(payload)
                    path.chmod(0o600)
                    attachments.append({'filename': name, 'type': part.get_content_type(), 'bytes': len(payload), 'path': str(path)})
                elif part.get_content_type() in ('text/plain', 'text/html'):
                    try:
                        bodies.append({'type': part.get_content_type(), 'text': part.get_content()})
                    except Exception:
                        bodies.append({'type': part.get_content_type(), 'text': (part.get_payload(decode=True) or b'').decode('utf-8', errors='replace')})
            from mail_policy import spam_metadata
            metadata = spam_metadata(msg, fetched[0].decode('utf-8', errors='replace'),
                                     connection.get('mail_folder', 'INBOX'), connection.get('spam_folders'))
            from eml_tools import cache_original, MAX_ORIGINAL_BYTES
            original_cache = cache_original(data_home(), raw) if len(raw) <= MAX_ORIGINAL_BYTES else ''
            message = {**metadata, 'raw_eml_path': original_cache, 'mail_folder': connection.get('mail_folder', 'INBOX'), 'uidvalidity': validity, 'uid': uid, 'mailbox_key': identity, 'mailbox_account': connection['account'],
                'mail_provider': connection.get('mail_provider', ''),
                'read_all_mail': bool(connection.get('read_all_mail')), 'historical': uid in set(state.get('historical_pending', [])),
                'apply_mail_policy': bool(state.get('historical_apply_policy', {}).get(str(uid), False)),
                'message_id': str(msg.get('Message-ID', '') or '').strip()[:1000],
                'from': str(msg.get('From', '')), 'subject': str(msg.get('Subject', '')), 'date': str(msg.get('Date', '')),
                'received_at': received_at, 'reply_to': str(msg.get('Reply-To', '')), 'bodies': bodies, 'attachments': attachments}
            phase = 'rules'
            from mail_agent_rules import apply, move_message, notify_review
            from assistant_tools import _root
            moved = apply(_root(), message, raw,
                          lambda action, dest: move_message(client, message, action, dest, connection['mail_folder']),
                          lambda: notify_review(_root()))
            if moved:
                message['unavailable'] = True
            messages.append(message)
        phase = 'queue'
        report = ROOT / 'pending.json'
        report.write_text(json.dumps(messages, ensure_ascii=False, indent=2))
        report.chmod(0o600)
        print(json.dumps({'new_messages': len(fresh), 'pending_messages': len(messages), 'report': str(report)}, ensure_ascii=False))
    try:
        client.logout()
    except Exception:
        pass  # Do not invalidate a result already written to stdout.
except Exception as error:
    facts = check_facts(error, phase)
    if connection and (isinstance(error, imaplib.IMAP4.error) or
                       phase in ('connect', 'scan', 'fetch') and isinstance(error, OSError)):
        wrapped = mail_error(error, connection, secret, stage, connection.get('ui_language', 'zh'))
        wrapped.mail_check_phase = phase
        if isinstance(error, imaplib.IMAP4.error):
            wrapped.mail_check_reason = 'MAIL_IMAP_REJECTED'
        facts = {**facts, **check_facts(wrapped, phase)}
        error = wrapped
    diagnostic = {'error': type(error).__name__, 'diagnostic': facts, 'http_code': facts.get('http_code')}
    if isinstance(error, MailConnectionError):
        diagnostic['detail'] = str(error)
    else:
        # Keep generic exception text out of the subprocess protocol.
        diagnostic['detail'] = facts['reason']
    print(json.dumps(diagnostic, ensure_ascii=False))
    sys.exit(1)
