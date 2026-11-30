"""Reviewable MailAgent changes to a narrow set of app preferences and rules."""
import json
import re
from pathlib import Path

if __package__:
    from . import mail_agent_rules as rules, mail_chat as chat
    from .mail_policy import validate_policy
    from .notification_policy import normalize_preferences
else:
    import mail_agent_rules as rules
    import mail_chat as chat
    from mail_policy import validate_policy
    from notification_policy import normalize_preferences

SETTINGS = {
    'interval_seconds': 60, 'mail_policy': {},
    'api_model': '', 'cli_model': '', 'cli_reasoning_effort': '', 'summary_prompt': '', 'chat_enter_to_send': False,
    'notifications_enabled': True, 'quiet_hours': {'enabled': False, 'start': '22:00', 'end': '08:00'},
    'ui_language': 'zh',
}
RULE_FIELDS = ('enabled', 'field', 'comparison', 'value', 'action', 'destination', 'tone', 'instructions', 'remind')


def preferences(config):
    values = {key: config.get(key, default) for key, default in SETTINGS.items()}
    if __package__:
        values['interval_seconds'] = config.get('interval', 60)
    values['ui_language'] = values['ui_language'] or 'zh'
    values['quiet_hours'] = {**SETTINGS['quiet_hours'], **(values['quiet_hours'] or {})}
    values['mail_policy'] = validate_policy(values['mail_policy'] or {})
    return values


def validated_setting(key, value, before):
    if key in ('chat_enter_to_send', 'notifications_enabled') and type(value) is bool:
        return value
    if key == 'interval_seconds' and type(value) is int and 10 <= value <= 86400:
        return value
    if key == 'ui_language' and value in ('zh', 'en', 'es', 'chinglish'):
        return value
    if key == 'cli_reasoning_effort' and value in ('', 'off', 'minimal', 'low', 'medium', 'high', 'xhigh', 'max'):
        return value
    if key in ('api_model', 'cli_model') and isinstance(value, str) and len(value) <= 160 and not any(ord(c) < 32 for c in value) and (key == 'cli_model' or value.strip()):
        return value.strip()
    if key == 'summary_prompt' and isinstance(value, str) and len(value) <= 12000:
        return value.strip()
    if key == 'mail_policy' and isinstance(value, dict) and value.keys() <= {'mode', 'addresses', 'skip_spam', 'spam_folders', 'spam_folder_options'}:
        return validate_policy({**before, **value})
    if key == 'quiet_hours' and isinstance(value, dict) and value.keys() <= {'enabled', 'start', 'end'}:
        return normalize_preferences({'quiet_hours': {**before, **value}})['quiet_hours']
    raise ValueError('Unsupported setting or invalid value.')


def get_rules(root):
    path = Path(root) / 'mail_agent_rules.json'
    return rules.validate(json.loads(path.read_text(encoding='utf-8'))) if path.exists() else []


def propose(root, config, action):
    if action['kind'] == 'app_setting':
        key, value = action.get('key'), action.get('value')
        if not isinstance(key, str) or key not in SETTINGS:
            return None
        before = preferences(config)[key]
        value = validated_setting(key, value, before)
        if before == value:
            return None
        return {'key': key, 'before': before, 'after': value, 'changes': f'{key}: {before} → {value}'}
    op, number, patch = action.get('operation'), action.get('number'), action.get('rule')
    current = get_rules(root)
    if op not in ('add', 'edit', 'remove'):
        return None
    if op != 'add' and (type(number) is not int or not 1 <= number <= len(current)):
        return None
    before = None if op == 'add' else current[number - 1]
    if op == 'remove':
        after = None
    else:
        if not isinstance(patch, dict) or not set(patch) <= set(RULE_FIELDS):
            return None
        defaults = {'enabled': True, 'field': 'subject', 'comparison': 'contains', 'remind': True}
        after = rules.validate([{**(before or defaults), **patch}])[0]
        if before == after:
            return None
    return {'operation': op, 'number': number if op != 'add' else len(current) + 1,
            'before': before, 'after': after, 'baseline': current,
            'changes': json.dumps({'before': before, 'after': after}, ensure_ascii=False, indent=2)}


def apply(root, proposal, controller=None):
    root = Path(root)
    if proposal['kind'] == 'incoming_rule':
        path = root / 'mail_agent_rules.json'
        with chat._locked(path):
            current = get_rules(root)
            if current != proposal['baseline']:
                raise ValueError('Incoming rules changed since the preview. Ask for a new proposal.')
            index = proposal['number'] - 1
            if proposal['operation'] == 'add':
                current.append(proposal['after'])
            elif proposal['operation'] == 'remove':
                del current[index]
            else:
                current[index] = proposal['after']
            chat._atomic(path, json.dumps(rules.validate(current), ensure_ascii=False))
        return {'rule_number': index + 1}
    key = proposal['key']
    if key not in SETTINGS:
        raise ValueError('This setting must be changed manually.')
    storage_key = 'interval' if __package__ and key == 'interval_seconds' else key
    def update(config):
        before = preferences(config)[key]
        if before != proposal['before']:
            raise ValueError('The setting changed since the preview. Ask for a new proposal.')
        return {**config, storage_key: validated_setting(key, proposal['after'], before)}
    if controller is not None:
        with controller.config_lock:
            next_config = update(controller.config)
            chat._atomic(controller.path, json.dumps(next_config, ensure_ascii=False))
            controller.config[storage_key] = next_config[storage_key]
        for service in controller.all_services():
            service.config[storage_key] = next_config[storage_key]
            if storage_key == 'interval':
                service.set_interval(next_config[storage_key])
            if hasattr(service.analyzer, 'config'):
                service.analyzer.config[storage_key] = next_config[storage_key]
    else:
        path = root / ('config.json' if __package__ else 'settings.json')
        with chat._locked(path):
            chat._atomic(path, json.dumps(update(chat._config(root)), ensure_ascii=False))
    return {'setting': key, 'value': proposal['after']}


def requested_runtime_log(text):
    text = text.strip()
    if re.search(r'运行(日志|记录)|(?i:\b(?:runtime|activity) logs?\b|registros? de actividad)', text):
        return True
    if re.search(r'日志|(?i:\blogs?\b|\bregistros?\b)', text):
        if re.search(r'邮件小秘书|本(?:机|地|应用|软件)|小秘书的|(?i:this app|mailagent|mail secretary|esta aplicación)', text):
            return True
        return bool(re.fullmatch(r'(?:请|帮我|麻烦你)?\s*(?:看(?:看|一下)?|查(?:查|一下|看)?|读(?:读|一下|取)?|分析|检查)?\s*(?:一下)?(?:最近的?|最新的?)?(?:日志|运行记录)(?:呢|吧|怎么说|里有什么)?[？?。！!\s]*|(?i:(?:please )?(?:show(?: me)?|check|read|inspect|analyze) (?:the )?(?:recent )?logs?|(?:muestra|revisa|lee|analiza) (?:los )?registros?)[.!?\s]*', text))
    return bool(re.search(r'(?:邮件小秘书|小秘书|邮箱检查|邮箱监听).{0,24}(?:报错|超时|失败|没反应|不工作|卡住)', text))


def runtime_log(root):
    path = Path(root) / ('runtime.log' if __package__ else 'daemon.log')
    try:
        with path.open('rb') as stream:
            stream.seek(0, 2)
            size = stream.tell()
            stream.seek(max(0, size - 16384))
            lines = stream.read().decode('utf-8', errors='replace').splitlines()
        if size > 16384:
            lines = lines[1:]
    except FileNotFoundError:
        return {'status': 'missing', 'events': []}
    except OSError:
        return {'status': 'unreadable', 'events': []}
    # Send time and a coarse event type, never raw lines, mailbox addresses or file paths.
    events = []
    for line in reversed(lines):
        match = re.match(r'^(\d{4}-\d{2}-\d{2}T[\d.:+Z-]+)\s+(.+)', line)
        if not match:
            continue
        detail = match[2].casefold()
        groups = (
            ('timeout', r'timeout|timed out|超时'), ('permission error', r'permission|unauthorized|forbidden|权限'),
            ('connection error', r'connection failed|连接失败|tls|ssl'), ('error', r'error|failed|错误|失败|需要检查'),
            ('report saved', r'report saved|保存报告'), ('checking', r'正在检查|checking'), ('analyzing', r'正在分析|analyzing'),
            ('paused', r'已暂停|paused'), ('check succeeded', r'check succeeded'), ('running', r'运行中|started'),
        )
        kind = next((label for label, pattern in groups if re.search(pattern, detail)), 'runtime event')
        events.append({'time': match[1], 'event': kind})
        if len(events) == 30:
            break
    return {'status': 'available' if events else 'empty', 'events': events}
