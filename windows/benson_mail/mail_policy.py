"""Local sender policy and durable skipped-mail queue. Never modifies server mail."""
from .runtime_i18n import text as _t, localized, localized_method, localized_from_root
from contextlib import contextmanager
from datetime import datetime, timezone
from email.utils import parseaddr
import copy
import hashlib
import json
import os
from pathlib import Path
import re
import shutil
import tempfile
import threading

DEFAULT_SPAM_FOLDERS = ['Spam', 'Junk', 'Junk Email', 'Junk E-mail', '[Gmail]/Spam', '垃圾邮件', '垃圾箱']
DEFAULT = {'mode': 'blacklist', 'addresses': [], 'skip_spam': False,
           'save_blocked_original': False,
           'spam_folders': DEFAULT_SPAM_FOLDERS,
           'spam_folder_options': DEFAULT_SPAM_FOLDERS}
_THREAD_LOCK = threading.RLock()

def sender_address(value):
    return parseaddr(str(value or ''))[1].strip().casefold()

def validate_policy(value):
    if not isinstance(value, dict): raise ValueError(_t('屏蔽规则无效。'))
    mode = value.get('mode', 'blacklist')
    if mode not in ('blacklist', 'whitelist'): raise ValueError(_t('请选择黑名单或白名单。'))
    raw = value.get('addresses', [])
    if not isinstance(raw, list) or len(raw) > 10000: raise ValueError(_t('邮箱地址列表无效。'))
    addresses = []
    for item in raw:
        address = sender_address(item)
        if not re.fullmatch(r'[^\s@<>]+@[^\s@<>]+\.[^\s@<>]+', address) or len(address) > 254:
            raise ValueError(_t('请输入完整的邮箱地址：') + str(item)[:100])
        if address not in addresses: addresses.append(address)
    skip = value.get('skip_spam', False)
    if not isinstance(skip, bool): raise ValueError(_t('垃圾邮件选项无效。'))
    save_original = value.get('save_blocked_original', False)
    if not isinstance(save_original, bool): raise ValueError(_t('被屏蔽邮件原文选项无效。'))
    raw_folders = value.get('spam_folders', value.get('spam_folder_options', DEFAULT_SPAM_FOLDERS))
    raw_options = value.get('spam_folder_options', raw_folders)
    if not isinstance(raw_folders, list) or len(raw_folders) > 500 or not isinstance(raw_options, list) or len(raw_options) > 500:
        raise ValueError(_t('垃圾邮件文件夹列表无效。'))
    def normalize_folders(items):
        folders = []
        seen = set()
        for item in items:
            if not isinstance(item, str):
                raise ValueError(_t('垃圾邮件文件夹列表无效。'))
            folder = item.strip()
            if not folder or len(folder) > 255 or any(ord(char) < 32 or ord(char) == 127 for char in folder):
                raise ValueError(_t('垃圾邮件文件夹列表无效。'))
            folded = folder.casefold()
            if folded not in seen:
                folders.append(folder)
                seen.add(folded)
        return folders
    spam_folder_options = normalize_folders(raw_options)
    requested_enabled = normalize_folders(raw_folders)
    enabled = {folder.casefold() for folder in requested_enabled}
    spam_folders = [folder for folder in spam_folder_options if folder.casefold() in enabled]
    return {'mode': mode, 'addresses': addresses, 'skip_spam': skip,
            'save_blocked_original': save_original,
            'spam_folders': spam_folders, 'spam_folder_options': spam_folder_options}

@contextmanager
def _store(root):
    folder = Path(root) / 'blocked_mail'
    folder.mkdir(parents=True, exist_ok=True, mode=0o700)
    with _THREAD_LOCK, (folder / 'state.lock').open('a+b') as lock:
        if os.name == 'nt':
            import msvcrt
            lock.seek(0); lock.write(b'\0'); lock.flush(); lock.seek(0)
            msvcrt.locking(lock.fileno(), msvcrt.LK_LOCK, 1)
        else:
            import fcntl
            fcntl.flock(lock, fcntl.LOCK_EX)
        try:
            path = folder / 'state.json'
            value = json.loads(path.read_text(encoding='utf-8')) if path.exists() else {'records': {}}
            value.setdefault('records', {})
            yield value
            fd, temporary = tempfile.mkstemp(prefix='.state-', dir=folder)
            try:
                with os.fdopen(fd, 'w', encoding='utf-8') as stream:
                    json.dump(value, stream, ensure_ascii=False); stream.flush(); os.fsync(stream.fileno())
                os.replace(temporary, path)
            finally:
                Path(temporary).unlink(missing_ok=True)
        finally:
            if os.name == 'nt':
                lock.seek(0); msvcrt.locking(lock.fileno(), msvcrt.LK_UNLCK, 1)
            else: fcntl.flock(lock, fcntl.LOCK_UN)

def _policy(root, state):
    if 'policy' in state: return validate_policy(state['policy'])
    for name in ('config.json', 'settings.json'):
        path = Path(root) / name
        if path.exists():
            config = json.loads(path.read_text(encoding='utf-8'))
            if 'mail_policy' in config: return validate_policy(config['mail_policy'])
    return copy.deepcopy(DEFAULT)

@localized_from_root
def policy_status(root):
    with _store(root) as state:
        records = [{key: value for key, value in record.items() if key not in ('message', 'answer', 'new_notified')}
                   for record in state['records'].values() if record.get('state') != 'summarized']
        records.sort(key=lambda value: value.get('received', ''), reverse=True)
        return {'policy': _policy(root, state), 'records': records, 'count': len(records),
                'senders': sorted({record['sender'] for record in records if record.get('sender')})}

@localized_from_root
def policy_save(root, data):
    validated = validate_policy(data)
    with _store(root) as state: state['policy'] = validated
    return policy_status(root)

@localized_from_root
def policy_remove_records(root, ids):
    if not isinstance(ids, list): raise ValueError(_t('请选择邮件记录。'))
    with _store(root) as state:
        for identifier in ids:
            record = state['records'].get(str(identifier))
            if record and record.get('state') == 'processing': raise ValueError(_t('邮件正在总结，请完成后再删除记录。'))
        for identifier in ids: state['records'].pop(str(identifier), None)
    # Cached attachment files are intentionally retained: existing reports may reference them.
    return policy_status(root)

@localized_from_root
def policy_summarize_records(root, ids):
    if not isinstance(ids, list): raise ValueError(_t('请选择邮件记录。'))
    with _store(root) as state:
        for identifier in ids:
            record = state['records'].get(str(identifier))
            if record and record.get('state') not in ('processing', 'summarized'):
                record['state'] = 'queued'; record.pop('last_error', None)
    return policy_status(root)

def spam_metadata(message, flags='', folder='', spam_folders=None, folder_flags=''):
    """Only explicit provider metadata; never guesses from subject or body text."""
    headers = message if hasattr(message, 'get') else {}
    reasons = []
    for header in ('X-Spam-Flag', 'X-Spam-Status', 'X-Junk-Status'):
        if re.match(r'^\s*(yes|true|spam|junk)(?:\b|;)', str(headers.get(header, '')), re.I): reasons.append(header)
    if re.search(r'(?:^|[\s(])(?:\\?Junk|\$Junk|\\Spam)(?:$|[\s)])', str(flags), re.I): reasons.append('IMAP flag')
    if re.search(r'\\Spam\b', str(flags), re.I): reasons.append('Gmail spam label')
    configured_folders = DEFAULT_SPAM_FOLDERS if spam_folders is None else spam_folders
    if any(str(folder).casefold() == str(name).casefold() for name in configured_folders): reasons.append('junk folder')
    if re.search(r'(?:^|\s)\\Junk(?:\s|$)', str(folder_flags), re.I): reasons.append('junk folder flag')
    return {'is_spam': bool(reasons), 'spam_evidence': reasons}

def block_reason(policy, message, bypass_sender_rules=False):
    if bypass_sender_rules: return None
    if policy['skip_spam'] and message.get('is_spam'): return 'spam'
    address = sender_address(message.get('sender') or message.get('from'))
    listed = address in policy['addresses']
    if policy['mode'] == 'blacklist' and listed: return 'blacklist'
    if policy['mode'] == 'whitelist' and not listed: return 'not_whitelisted'
    return None

def intercept(root, message, mailbox_key, validity, uid, bypass_sender_rules=False, *, details=False, raw=None):
    """Durably save a blocked original before caller acknowledges its local pending UID."""
    with _store(root) as state:
        policy = _policy(root, state)
        reason = block_reason(policy, message, bypass_sender_rules=bypass_sender_rules)
        if not reason: return None if details else False
        identifier = hashlib.sha256(f'{mailbox_key}\0{validity}\0{uid}'.encode()).hexdigest()
        folder = Path(root) / 'blocked_mail' / identifier
        folder.mkdir(exist_ok=True, mode=0o700)
        if identifier not in state['records']:
            cached = copy.deepcopy(message)
            for number, attachment in enumerate(cached.get('attachments', [])):
                if attachment.get('path'):
                    source = Path(attachment['path'])
                    target = folder / f'attachment-{number}{source.suffix}'
                    shutil.copyfile(source, target); target.chmod(0o600)
                    attachment['path'] = str(target)
            state['records'][identifier] = {'id': identifier, 'sender': sender_address(cached.get('sender') or cached.get('from')),
                'subject': cached.get('subject', ''), 'received': cached.get('received') or cached.get('received_at') or cached.get('date', ''),
                'uid': str(uid), 'mailbox_key': str(mailbox_key), 'uidvalidity': str(validity), 'reason': reason,
                'state': 'blocked', 'message': cached, 'created_at': datetime.now(timezone.utc).isoformat()}
        if policy['save_blocked_original'] and raw is not None and not (folder / 'message.eml').exists():
            fd, temporary = tempfile.mkstemp(prefix='.message-', dir=folder)
            try:
                with os.fdopen(fd, 'wb') as stream:
                    stream.write(raw); stream.flush(); os.fsync(stream.fileno())
                os.replace(temporary, folder / 'message.eml')
            finally:
                Path(temporary).unlink(missing_ok=True)
        if details:
            return {'id': identifier, 'reason': reason, 'save_original': policy['save_blocked_original'],
                    'message': copy.deepcopy(state['records'][identifier]['message'])}
        return True

def queued_records(root, mailbox_key):
    with _store(root) as state:
        return [copy.deepcopy(record) for record in state['records'].values()
                if record.get('mailbox_key') == str(mailbox_key) and record.get('state') in ('queued', 'error', 'processing')]

def update_record(root, identifier, status, error=None, report=None):
    with _store(root) as state:
        record = state['records'].get(identifier)
        if record:
            record['state'] = status
            if error is not None: record['last_error'] = str(error)[:1000]
            elif status == 'summarized': record.pop('last_error', None)
            if report: record['report'] = str(report)

def cache_record(root, identifier, job):
    with _store(root) as state:
        record = state['records'].get(identifier)
        if record:
            for key in ('answer', 'target', 'new_notified'):
                if key in job: record[key] = job[key]
