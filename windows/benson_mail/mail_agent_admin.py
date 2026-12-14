"""Reviewable MailAgent changes to non-credential app preferences and rules."""
import copy
import json
import os
import plistlib
import sys
import re
from pathlib import Path

if __package__:
    from . import mail_agent_rules as rules, mail_chat as chat
    from .mail_policy import policy_save, validate_policy
    from .notification_policy import normalize_preferences
else:
    import mail_agent_rules as rules
    import mail_chat as chat
    from mail_policy import policy_save, validate_policy
    from notification_policy import normalize_preferences

SETTINGS = {
    'interval_seconds': 60, 'mail_policy': {},
    'api_model': '', 'cli_model': '', 'cli_reasoning_effort': '', 'summary_prompt': '', 'chat_enter_to_send': False,
    'notifications_enabled': True, 'quiet_hours': {'enabled': False, 'start': '22:00', 'end': '08:00'},
    'ui_language': 'zh', 'ai_provider': 'api', 'output_dir': '', 'autostart': False,
    'usage_rates': {}, 'mailbox_monitoring': {},
}
RULE_FIELDS = ('enabled', 'field', 'comparison', 'value', 'action', 'destination', 'tone', 'instructions', 'reply_mode', 'reply_body', 'reply_eml_path', 'remind')


def _login_path():
    return Path.home() / 'Library' / 'LaunchAgents' / 'com.benson.mail-ui.plist'


def _profile_rows(config):
    if __package__:
        from .mailbox_config import mailbox_id
    else:
        from mailbox_config import mailbox_id
    profiles = config.get('mailboxes')
    if profiles is None:
        legacy = config if __package__ else config.get('mailbox')
        profiles = ([legacy] if __package__ else [{'connection': legacy}]) if legacy and legacy.get('account') else []
    for row in profiles:
        connection = row if __package__ else row['connection']
        if connection.get('account'):
            yield mailbox_id(connection), row, connection


def preferences(config, root=None):
    values = {key: config.get(key, default) for key, default in SETTINGS.items()}
    if __package__:
        values['interval_seconds'] = config.get('interval', 60)
    else:
        values['autostart'] = _login_path().is_file()
    values['ui_language'] = values['ui_language'] or 'zh'
    values['quiet_hours'] = {**SETTINGS['quiet_hours'], **(values['quiet_hours'] or {})}
    values['mail_policy'] = validate_policy(values['mail_policy'] or {})
    enabled = 'monitor_enabled' if __package__ else 'enabled'
    values['mailbox_monitoring'] = {identifier: {'account': connection['account'],
                                                'enabled': row.get(enabled, True),
                                                'read_all_mail': connection.get('read_all_mail', False)}
                                    for identifier, row, connection in _profile_rows(config)}
    if root is not None:
        if __package__:
            from .assistant_tools import _rates
        else:
            from assistant_tools import _rates
        values['usage_rates'] = _rates(root, config.get('api_model', ''), config.get('api_base', ''))
    return values


def validated_setting(key, value, before):
    if key in ('chat_enter_to_send', 'notifications_enabled', 'autostart') and type(value) is bool:
        return value
    if key == 'interval_seconds' and type(value) is int and 10 <= value <= 86400:
        return value
    if key == 'ui_language' and value in ('zh', 'en', 'es', 'chinglish'):
        return value
    if key == 'cli_reasoning_effort' and value in ('', 'off', 'minimal', 'low', 'medium', 'high', 'xhigh', 'max', 'ultra'):
        return value
    if key in ('api_model', 'cli_model') and isinstance(value, str) and len(value) <= 160 and not any(ord(c) < 32 for c in value) and (key == 'cli_model' or value.strip()):
        return value.strip()
    if key == 'summary_prompt' and isinstance(value, str) and len(value) <= 12000:
        return value.strip()
    if key == 'ai_provider' and value in ('api', 'codex', 'deepseek_harness'):
        return value
    if key == 'output_dir' and isinstance(value, str) and 0 < len(value) <= 1024 and not any(ord(c) < 32 for c in value):
        directory = Path(value.strip()).expanduser()
        if directory.is_absolute():
            directory = directory.resolve()
            parent = directory
            while not parent.exists() and parent != parent.parent:
                parent = parent.parent
            if parent.is_dir() and os.access(parent, os.W_OK):
                return str(directory)
        raise ValueError('Choose an absolute, writable report folder.')
    if key == 'usage_rates' and isinstance(value, dict) and value and value.keys() <= {'input_per_million', 'output_per_million', 'currency'}:
        if __package__:
            from .assistant_tools import validate_usage_rates
        else:
            from assistant_tools import validate_usage_rates
        if 'currency' in value and not isinstance(value['currency'], str):
            raise ValueError('Use a three-letter currency code.')
        return {**validate_usage_rates({**before, **value}), 'model': before.get('model', '')}
    if key == 'mailbox_monitoring' and isinstance(value, dict) and len(value) == 1:
        identifier, patch = next(iter(value.items()))
        if identifier in before and isinstance(patch, dict) and patch and patch.keys() <= {'enabled', 'read_all_mail'} and all(type(v) is bool for v in patch.values()):
            return {**before, identifier: {**before[identifier], **patch}}
    if key == 'mail_policy' and isinstance(value, dict) and value.keys() <= {'mode', 'addresses', 'skip_spam', 'save_blocked_original', 'spam_folders', 'spam_folder_options'}:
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
        before = preferences(config, root)[key]
        patch = value
        value = validated_setting(key, value, before)
        if key == 'mailbox_monitoring':
            identifier = next(iter(patch))
            before, value = {identifier: before[identifier]}, {identifier: value[identifier]}
        if before == value:
            return None
        return {'key': key, 'before': before, 'after': value, 'patch': patch, 'changes': f'{key}: {before} → {value}'}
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
            chat._atomic(path, json.dumps(rules.snapshot_rules(root, rules.validate(current)), ensure_ascii=False))
        return {'rule_number': index + 1}
    return _apply_setting(root, proposal, controller)


def _validate_provider(root, config, provider):
    if __package__:
        from . import ai_api, deepseek_harness_ai, platform_windows
    else:
        import ai_api, deepseek_harness_ai
        from runtime_paths import codex_executable
    if provider == 'api':
        if not config.get('api_model', '').strip() or not ai_api.saved_api_key(root, config):
            raise ValueError('Configure the API service in Settings before switching to it.')
    elif provider == 'deepseek_harness':
        deepseek_harness_ai.discover(config.get('harness_path', ''))
    elif __package__:
        if not platform_windows.verify_codex(config.get('codex_command') or []):
            raise ValueError('Configure Codex CLI in Settings before switching to it.')
    else:
        codex_executable(config.get('codex_path', ''))


def _apply_setting(root, proposal, controller):
    key = proposal['key']
    if key not in SETTINGS:
        raise ValueError('This setting must be changed manually.')
    storage_key = 'interval' if __package__ and key == 'interval_seconds' else key
    path = controller.path if controller is not None else root / ('config.json' if __package__ else 'settings.json')
    restart_keys = {'ai_provider', 'api_model', 'cli_model', 'cli_reasoning_effort', 'mailbox_monitoring'}
    lock = controller.config_lock if controller is not None else chat._locked(path)
    with lock:
        live = controller.config if controller is not None else chat._config(root)
        config = copy.deepcopy(live)
        before = preferences(config, root)[key]
        if key == 'mailbox_monitoring':
            baseline = proposal['before']
            before = {identifier: before.get(identifier) for identifier in baseline}
        if before != proposal['before']:
            raise ValueError('The setting changed since the preview. Ask for a new proposal.')
        source = proposal.get('patch', proposal['after'])
        after = validated_setting(key, source, before)
        if after != proposal['after']:
            raise ValueError('The setting proposal no longer matches the settings preview.')
        auxiliary = None
        previous_auxiliary = None
        if key == 'ai_provider':
            _validate_provider(root, config, after)
        if key == 'ui_language' and getattr(sys, 'frozen', False):
            if __package__:
                from .language_packs import pack_paths
            else:
                from language_packs import pack_paths
            if after not in pack_paths(root, 'windows' if __package__ else 'macos'):
                raise ValueError('Install this language pack in Settings before switching languages.')
        if key == 'mailbox_monitoring':
            identifier, updated = next(iter(after.items()))
            profile = next(((row, connection) for ident, row, connection in _profile_rows(config) if ident == identifier), None)
            if profile is None:
                raise ValueError('The selected mailbox is no longer configured.')
            row, connection = profile
            if config.get('mailboxes') is None:
                config['mailboxes'] = [row]
                if __package__:
                    # The legacy row must not share the whole top-level configuration.
                    from .bridge import MAIL_FIELDS
                    row = connection = {k: config[k] for k in MAIL_FIELDS if k in config}
                    config['mailboxes'] = [row]
            if __package__ and updated['enabled'] and controller is not None and not controller.fixture and not controller.mailbox_secret(connection):
                raise ValueError('Set up the mailbox credential before enabling it.')
            row['monitor_enabled' if __package__ else 'enabled'] = updated['enabled']
            connection['read_all_mail'] = updated['read_all_mail']
            if __package__:
                from .mailbox_config import mailbox_id
                if config.get('account') and mailbox_id(config) == identifier:
                    config['read_all_mail'] = updated['read_all_mail']
            else:
                from mailbox_config import mailbox_id
                if config.get('mailbox') and mailbox_id(config['mailbox']) == identifier:
                    config['mailbox']['read_all_mail'] = updated['read_all_mail']
        elif key == 'usage_rates':
            if __package__:
                from .assistant_tools import _rate_binding
            else:
                from assistant_tools import _rate_binding
            auxiliary = root / 'usage-rates.json'
            with chat._locked(auxiliary):
                saved = json.loads(auxiliary.read_text(encoding='utf-8')) if auxiliary.exists() else {}
                binding = _rate_binding(config.get('api_model', ''), config.get('api_base', ''))
                saved.setdefault('rates', {})[binding] = after
                chat._atomic(auxiliary, json.dumps(saved))
            return {'setting': key, 'value': after}
        elif key == 'autostart' and not __package__:
            auxiliary = _login_path()
            if after:
                executable = Path(sys.executable).resolve()
                app = next((folder for folder in executable.parents if folder.suffix == '.app'), None)
                if app is None:
                    raise ValueError('Start Mail Secretary from the installed app to change login startup.')
                agent = {'Label': 'com.benson.mail-ui', 'ProgramArguments': ['/usr/bin/open', '-g', str(app), '--args', '--background'], 'RunAtLoad': True}
                chat._atomic(auxiliary, plistlib.dumps(agent).decode('utf-8'))
            else:
                auxiliary.unlink(missing_ok=True)
            return {'setting': key, 'value': after}
        else:
            config[storage_key] = after
        if key == 'output_dir':
            Path(after).mkdir(parents=True, exist_ok=True)
        if key == 'mail_policy':
            auxiliary = root / 'blocked_mail' / 'state.json'
            if auxiliary.exists():
                previous_auxiliary = auxiliary.read_text(encoding='utf-8')
        registry = key == 'autostart' and controller is not None and not controller.fixture
        if registry:
            from . import platform_windows
        try:
            if key == 'mail_policy':
                policy_save(root, after)
            if registry:
                platform_windows.set_autostart(after, launcher=controller.launcher)
            chat._atomic(path, json.dumps(config, ensure_ascii=False))
        except Exception:
            if auxiliary is not None:
                if previous_auxiliary is None:
                    auxiliary.unlink(missing_ok=True)
                else:
                    chat._atomic(auxiliary, previous_auxiliary)
            if registry:
                platform_windows.set_autostart(before, launcher=controller.launcher)
            raise
        if controller is not None:
            controller.config.update(config)
    if controller is not None:
        services = controller.all_services()
        if key in restart_keys and controller.active():
            for service in services:
                service.stop()
            for service in services:
                service.join()
            if config.get('enabled') and any(p.get('monitor_enabled', True) for p in controller.profiles()):
                controller.command('start', {})
        elif key != 'mailbox_monitoring':
            for service in services:
                service.config[storage_key] = config[storage_key]
                if storage_key == 'interval':
                    service.set_interval(config[storage_key])
                if hasattr(service.analyzer, 'config'):
                    service.analyzer.config[storage_key] = config[storage_key]
    return {'setting': key, 'value': after}


def requested_runtime_log(text):
    text = text.strip()
    if re.search(r'\b(?:MAIL_[A-Z0-9_]+|GMAIL_[A-Z0-9_]+|AI_HTTP_[1-5]\d{2})\b|邮箱.{0,20}(?:报错|失败|超时)|后台.{0,20}(?:报错|失败|超时)', text, re.I):
        return True
    if re.search(r'运行(日志|记录)|(?i:\b(?:runtime|activity) logs?\b|registros? de actividad)', text):
        return True
    if re.search(r'日志|(?i:\blogs?\b|\bregistros?\b)', text):
        if re.search(r'邮件小秘书|本(?:机|地|应用|软件)|小秘书的|(?i:this app|mailagent|mail secretary|esta aplicación)', text):
            return True
        return bool(re.fullmatch(r'(?:请|帮我|麻烦你)?\s*(?:看(?:看|一下)?|查(?:查|一下|看)?|读(?:读|一下|取)?|分析|检查)?\s*(?:一下)?(?:最近的?|最新的?)?(?:日志|运行记录)(?:呢|吧|怎么说|里有什么)?[？?。！!\s]*|(?i:(?:please )?(?:show(?: me)?|check|read|inspect|analyze) (?:the )?(?:recent )?logs?|(?:muestra|revisa|lee|analiza) (?:los )?registros?)[.!?\s]*', text))
    return bool(re.search(r'(?:邮件小秘书|小秘书|邮箱检查|邮箱监听).{0,24}(?:报错|超时|失败|没反应|不工作|卡住)', text))


def runtime_log(root):
    # Inspect the whole retained application log. Preserve diagnostic codes and
    # phases, without copying arbitrary exception messages (which can contain credentials).
    root = Path(root)
    names = ('runtime.log',) if __package__ else ('daemon.log', 'daemon-error.log')
    sources = {}
    for name in names:
        events = []
        sources[name] = source = {'status': 'empty', 'events': events}
        try:
            lines = (root / name).read_text(encoding='utf-8', errors='replace').splitlines()
        except FileNotFoundError:
            source['status'] = 'missing'
            continue
        except OSError:
            source['status'] = 'unreadable'
            continue
        for line in lines:
            match = re.match(r'^(\d{4}-\d{2}-\d{2}T[\d.:+Z-]{8,30})\s+(.+)', line)
            detail = (match[2] if match else line).casefold()
            check = re.search(r'\[MAIL_CHECK_FAILED; [A-Za-z0-9_]+; stage=([a-z_]+); reason=([A-Z0-9_]+); HTTP=(?:none|[1-5]\d{2}); OS=(?:none|-?\d+)(?:; (?:WIN|TLS|EXIT|CODE)=[A-Za-z0-9_-]+)*\]', line)
            if check:
                events.append([match[1] if match else '', check[2], check[0], check[1]])
                continue
            code = re.search(r'\[(mail_[a-z0-9_]+|gmail_[a-z0-9_]+|ai_[a-z0-9_]+)(?:[;\]])', detail)
            http = re.search(r'\b(?:ai_http_|http(?:=|\s+))([1-5]\d{2}|none)\b', detail)
            error_code = code[1].upper() if code else ''
            if http:
                error_code = ' '.join(filter(None, (error_code, 'HTTP=' + http[1])))
            phase = re.search(r'(?:阶段：|phase:\s*|stage:\s*|etapa:\s*|stage=)(ssl/tls 连接|xoauth2 认证|login 认证|ssl/tls connection|xoauth2 authentication|login authentication)', detail)
            groups = (
                ('timeout', r'timeout|timed out|超时'), ('permission error', r'permission|unauthorized|forbidden|权限'),
                ('connection error', r'connection failed|连接失败|tls|ssl'), ('error', r'error|failed|错误|失败|需要检查'),
                ('report saved', r'report saved|保存报告'), ('checking', r'正在检查|checking'), ('analyzing', r'正在分析|analyzing'),
                ('paused', r'已暂停|paused'), ('check succeeded', r'check succeeded'), ('running', r'运行中|started'),
            )
            kind = next((label for label, pattern in groups if re.search(pattern, detail)), None)
            if match or kind or error_code or phase:
                stamp = match[1] if match else ''
                if not stamp and events and (error_code or phase):
                    stamp = events[-1][0]
                events.append([stamp, kind or ('error' if error_code else 'runtime event'), error_code, phase[1] if phase else ''])
        if events:
            events.reverse()
            source['status'] = 'available'
    diagnostic = {}
    try:
        if __package__:
            from .assistant_tools import _safe_diagnostic
        else:
            from assistant_tools import _safe_diagnostic
        diagnostic = _safe_diagnostic(json.loads((root / 'last-diagnostic.json').read_text(encoding='utf-8')))
    except (OSError, ValueError):
        pass
    return {'columns': ['time', 'event', 'error_code', 'phase'], 'sources': sources, 'last_diagnostic': diagnostic}
