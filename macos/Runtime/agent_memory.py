"""User-editable assistant memory and instructions inside the managed workspace."""
import hashlib
import json
from pathlib import Path

if __package__:
    from . import mail_chat as chat
else:
    import mail_chat as chat

MAX_CHARS = 32000
DEFAULTS = {
    'memory.md': '# 长期记忆 / Long-term memory\n\n',
    'agent.md': '# 自定义指令 / Custom instructions\n\n',
}


def ensure(workspace):
    workspace = Path(workspace)
    workspace.mkdir(parents=True, exist_ok=True)
    for name, default in DEFAULTS.items():
        path = workspace / name
        with chat._locked(path):
            if path.is_symlink():
                raise ValueError('Assistant notes cannot be symbolic links: ' + name)
            if not path.exists():
                chat._atomic(path, default)
            elif not path.is_file():
                raise ValueError('Assistant notes must be regular files: ' + name)


def _revision(path):
    info = path.stat()
    if info.st_size > MAX_CHARS * 4:
        return f'oversized:{info.st_size}:{info.st_mtime_ns}'
    return hashlib.sha256(path.read_bytes()).hexdigest()


def read(workspace):
    ensure(workspace)
    result = {'path': str(workspace), 'errors': {}}
    for name in DEFAULTS:
        path = Path(workspace) / name
        with path.open('rb') as stream:
            raw = stream.read(MAX_CHARS * 4 + 1)
        try:
            text = raw.decode('utf-8-sig')
        except UnicodeError:
            text = raw.decode('utf-8-sig', errors='replace')
            result['errors'][name] = name + ' contains invalid UTF-8; repair it in this editor.'
        if len(raw) > MAX_CHARS * 4 or len(text) > MAX_CHARS or '\x00' in text:
            result['errors'][name] = name + ' exceeds the text limit or contains binary data. The editor shows a shortened repair view.'
        result[name] = text.replace('\x00', '')[:MAX_CHARS]
        result[name + '_revision'] = _revision(path)
    return result


def save(workspace, name, text, revision):
    if name not in DEFAULTS or not isinstance(text, str) or len(text) > MAX_CHARS or '\x00' in text:
        raise ValueError('Invalid assistant note. Use UTF-8 Markdown of at most 32000 characters.')
    ensure(workspace)
    path = Path(workspace) / name
    with chat._locked(path):
        if path.is_symlink():
            raise ValueError('Assistant notes cannot be symbolic links.')
        current = _revision(path)
        if not isinstance(revision, str) or revision != current:
            raise ValueError(name + ' changed since it was loaded. Reload before saving.')
        chat._atomic(path, text)
    return read(workspace)


def update(workspace, response, mode, notes):
    """Apply only the explicit memory channel; never let it edit agent.md."""
    if mode == 'forbid':
        return False
    if 'memory.md' in notes.get('errors', {}):
        raise ValueError(notes['errors']['memory.md'])
    try:
        raw = response.strip()
        if raw.startswith('```'):
            raw = raw.split('\n', 1)[1].rsplit('```', 1)[0]
        value = json.loads(raw)
    except (ValueError, AttributeError, IndexError):
        return False
    text = value.get('memory_update') if isinstance(value, dict) else None
    if text is None or text == notes['memory.md']:
        return False
    save(workspace, 'memory.md', text, notes['memory.md_revision'])
    return True
