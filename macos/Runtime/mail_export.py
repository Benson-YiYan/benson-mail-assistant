import datetime
import email.utils
import json
import os
import pathlib
import re
import sys
import unicodedata
from zoneinfo import ZoneInfo
from runtime_paths import data_home
from mail_check_diagnostics import check_facts, check_stage
from report_layout import report_folder, account_for, migrate_reports
from report_metadata import read_metadata, write_metadata
os.umask(0o077)
BASE = data_home()

def destination():
    config = BASE / 'settings.json'
    value = json.loads(config.read_text(encoding='utf-8')) if config.exists() else {}
    return pathlib.Path(value.get('output_dir') or str(pathlib.Path.home() / 'Documents' / '邮件')).expanduser()

def report_path(message, root=None):
    root = destination() if root is None else root
    stamp = message.get('received_at')
    received = datetime.datetime.fromisoformat(stamp) if stamp else email.utils.parsedate_to_datetime(message['date'])
    if received.tzinfo is None:
        received = received.replace(tzinfo=ZoneInfo('Asia/Shanghai'))
    received = received.astimezone(ZoneInfo('Asia/Shanghai'))
    title = unicodedata.normalize('NFC', message.get('subject') or '无主题')
    title = re.sub(r'[\\/:\x00-\x1f\x7f]', '＿', title).strip(' .')[:80] or '无主题'
    return report_folder(message, root) / (title + '-' + received.strftime('%H-%M') + '.md')

def export(message, answer, *, base=None):
    root = pathlib.Path(base) if base is not None else BASE
    config_path = root / 'settings.json'
    config = json.loads(config_path.read_text(encoding='utf-8')) if config_path.exists() else {}
    message = dict(message)
    account = account_for(message, config)
    if account:
        message['mailbox_account'] = account
    migrate_reports(root, config)
    output = pathlib.Path(config.get('output_dir') or str(pathlib.Path.home() / 'Documents' / '邮件')).expanduser()
    target = report_path(message, output)
    target.parent.mkdir(parents=True, exist_ok=True)
    identity = '邮件编号：' + str(message['uid']) + '\n'
    if message.get('mailbox_key'):
        identity += '邮箱标识：' + message['mailbox_key'] + '\n'
    original = target
    count = 0
    def conflicts(candidate):
        for existing in (candidate, candidate.with_suffix('.txt')):
            if existing.exists() and not existing.read_text(encoding='utf-8').startswith(identity):
                return True
        try:
            saved = read_metadata(root, candidate)
            return str(saved.get('uid')) != str(message['uid']) or saved.get('mailbox_key', '') != message.get('mailbox_key', '')
        except FileNotFoundError:
            return False
        except (ValueError, OSError):
            return True
    while conflicts(target):
        count += 1
        suffix = '-' + str(message['uid']) + ('-' + str(count) if count > 1 else '')
        target = original.with_stem(original.stem + suffix)
    legacy = target.with_suffix('.txt')
    if legacy.exists() and legacy.read_text(encoding='utf-8').startswith(identity) and not target.exists():
        return legacy
    temp = target.with_suffix('.md.tmp')
    temp.write_text(identity + answer.strip() + '\n', encoding='utf-8')
    temp.replace(target)
    write_metadata(root, target, message)
    return target

if __name__ == '__main__':
    try:
        with check_stage('queue'):
            message = json.loads(pathlib.Path(sys.argv[1]).read_text(encoding='utf-8'))
            answer = pathlib.Path(sys.argv[2]).read_text(encoding='utf-8')
        print(json.dumps({'saved': str(export(message, answer))}, ensure_ascii=False))
    except Exception as error:
        print(json.dumps({'diagnostic': check_facts(error, 'report_save')}), flush=True)
        raise SystemExit(1) from None
