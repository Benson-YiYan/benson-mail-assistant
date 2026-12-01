"""Minimal OpenAI-compatible chat client. Never logs keys or response bodies."""
from .runtime_i18n import text as _t, localized, localized_method, localized_from_root
import json
import re
import socket
import ssl
import sys
import hashlib
from pathlib import Path
import certifi
import urllib.error
import urllib.parse
import urllib.request

from .runtime_i18n import _LANGUAGE
from .context_budget import ContextLengthError, is_context_error

class AIDiagnosticError(RuntimeError):
    """User-facing AI failure with sanitized diagnostics."""


class AIConfigurationError(ValueError):
    """User-facing AI configuration failure."""


MAX_RESPONSE = 4 * 1024 * 1024


def _context_length_error(safe_to_retry=True, diagnostic=""):
    message = {'en': 'The AI provider rejected the request because it exceeds the model context window.',
               'es': 'El proveedor de IA rechazó la solicitud porque supera la ventana de contexto del modelo.'
               }.get(_LANGUAGE.get(), '请求超过模型的上下文窗口，AI 服务商拒绝了请求。')
    return ContextLengthError(message + ' [AI_CONTEXT_LENGTH]' + diagnostic, safe_to_retry=safe_to_retry)


def _provider_diagnostic(payload, key='', http_status=None):
    """Report structured identifiers, never the provider's free-form error text."""
    details = [f'HTTP={http_status}'] if http_status is not None else []
    error = payload.get('error') if isinstance(payload, dict) else None
    if isinstance(error, dict):
        secret = key.strip()
        for field in ('code', 'type', 'status'):
            value = error.get(field)
            if type(value) is int:
                value = str(value)
            if not isinstance(value, str) or not re.fullmatch(r'[A-Za-z0-9][A-Za-z0-9_.:-]{0,255}', value):
                continue
            if (secret and any(candidate.lower() in value.lower() for candidate in
                               (secret, urllib.parse.quote(secret, safe='')))) or re.match(
                                   r'(?i)(?:sk-|rk-|pk-|gh[pousr]_|github_pat_|AIza|eyJ)', value):
                continue
            details.append(f'provider.{field}={value}')
    return ' [' + '; '.join(details) + ']' if details else ''


def tls_context():
    """Use native Windows chain building plus bundled public trust roots."""
    if sys.platform == 'win32':
        import truststore
        context = truststore.SSLContext(ssl.PROTOCOL_TLS_CLIENT)
    else:
        context = ssl.create_default_context()
    context.load_verify_locations(cafile=certifi.where())
    context.minimum_version = ssl.TLSVersion.TLSv1_2
    context.check_hostname = True
    context.verify_mode = ssl.CERT_REQUIRED
    return context

@localized
def connection_error(error, key):
    reason = error.reason if isinstance(error, urllib.error.URLError) else error
    code = 'AI_NETWORK'
    if isinstance(reason, FileNotFoundError):
        code = 'AI_LOCAL_FILE_MISSING'
        hint = {'en': 'A required local runtime or certificate file is missing. Reinstall the latest complete app.', 'es': 'Falta un archivo local de ejecución o certificados. Reinstala la aplicación completa.'}.get(_LANGUAGE.get(), '本地运行组件或证书文件缺失，请重新安装最新版完整应用')
    elif isinstance(reason, PermissionError):
        code = 'AI_LOCAL_PERMISSION'
        hint = {'en': 'Local runtime file access denied. Check app permissions.', 'es': 'Acceso a un archivo local denegado. Revisa los permisos.'}.get(_LANGUAGE.get(), '本地运行文件访问被拒绝，请检查应用权限')
    elif isinstance(reason, ssl.SSLCertVerificationError):
        code = 'AI_TLS_CERTIFICATE'
        hint = _t('TLS 证书验证失败，请检查电脑时间、代理或服务商证书')
    elif isinstance(reason, socket.gaierror):
        code = 'AI_DNS'
        hint = _t('DNS 解析失败，请检查域名和 DNS 设置')
    elif isinstance(reason, (TimeoutError, socket.timeout)):
        code = 'AI_TIMEOUT'
        hint = _t('连接或读取超时（最长等待 120 秒）')
    elif isinstance(reason, ConnectionRefusedError):
        code = 'AI_CONNECTION_REFUSED'
        hint = _t('服务器或代理拒绝连接，请检查地址、端口及代理是否运行')
    else:
        hint = _t('连接失败，请检查网络、代理和基础地址')
    detail = str(reason)
    if key.strip():
        for secret in (key.strip(), urllib.parse.quote(key.strip(), safe=''), urllib.parse.quote_plus(key.strip()), json.dumps(key.strip())[1:-1]):
            detail = detail.replace(secret, _t('[已隐藏密钥]'))
    detail = re.sub(r'https?://\S+', _t('[地址已隐藏]'), detail)
    detail = re.sub(r'(?i)authorization\s*["\']?\s*[=:][^\r\n]*', _t('[授权头已隐藏]'), detail)
    detail = re.sub(r'(?i)(bearer\s+|(?:api[_-]?key|token|authorization)\s*["\']?\s*[=:]\s*["\']?)\S+',
                    _t(r'\1[已隐藏]'), detail)
    detail = ' '.join(detail.split())[:500]
    fields = [code]
    for name, label in (('errno', 'OS'), ('winerror', 'Win32'), ('verify_code', 'TLS')):
        native = getattr(reason, name, None)
        if type(native) is int:
            fields.append(f'{label}={native}')
    suffix = ' [' + '; '.join(fields) + ']'

    return (_t('AI 接口%s。\n具体原因：%s: %s') % (hint, type(reason).__name__, detail)) + suffix

@localized
def endpoint(base):
    base = base.strip().rstrip('/')
    try:
        parts = urllib.parse.urlsplit(base)
        _ = parts.port  # Access validates malformed and out-of-range ports.
    except ValueError:
        raise AIConfigurationError(_t('基础地址无效；请填写服务商提供的 API 地址，不含密钥或查询参数。') +
                         ' [AI_BASE_INVALID]') from None
    local = parts.hostname in ('localhost', '127.0.0.1', '::1')
    if not parts.hostname or parts.username or parts.password or parts.query or parts.fragment:
        raise AIConfigurationError(_t('基础地址无效；请填写服务商提供的 API 地址，不含密钥或查询参数。') + ' [AI_BASE_INVALID]')
    if parts.scheme != 'https' and not (parts.scheme == 'http' and local):
        raise AIConfigurationError(_t('请使用 HTTPS 地址；本机 localhost 服务可使用 HTTP。') + ' [AI_BASE_SCHEME]')
    return base if parts.path.endswith('/chat/completions') else base + '/chat/completions'

def identity(base, model=''):
    """Bind a saved key to its destination without storing the key."""
    return endpoint(base)

class NoRedirect(urllib.request.HTTPRedirectHandler):
    def redirect_request(self, request, fp, code, message, headers, newurl):
        return None


def saved_api_key(root, config):
    """Use the same OS credential and endpoint binding as email analysis."""
    from .platform_windows import load_secret
    binding = identity(config.get('api_base', ''))
    key_path = Path(root) / 'api-keys' / (hashlib.sha256(binding.encode()).hexdigest() + '.bin')
    return load_secret(key_path, binding) if key_path.exists() else ''

@localized
def complete(base, model, key, messages, stop=None, on_delta=None):
    url = endpoint(base)
    if not model.strip() or not key.strip():
        raise AIConfigurationError(_t('请填写模型名和 API Key。') + ' [AI_CONFIG_MISSING]')
    if stop is not None and stop.is_set():
        raise AIDiagnosticError(_t('分析已停止，邮件将在下次重试。') + ' [AI_CANCELLED]')
    parameters = {'model': model.strip(), 'messages': messages, 'stream': on_delta is not None}
    if on_delta is not None:
        parameters['stream_options'] = {'include_usage': True}
    payload = json.dumps(parameters, ensure_ascii=False).encode()
    if len(payload) > 2 * 1024 * 1024:
        raise AIDiagnosticError(_t('本封邮件及附件文字过大，尚未发送给 AI，请缩小附件后重试。') + ' [AI_REQUEST_LIMIT]')
    request = urllib.request.Request(url, data=payload, headers={
        'Authorization': 'Bearer ' + key.strip(), 'Content-Type': 'application/json',
        'Accept': 'text/event-stream' if on_delta is not None else 'application/json', 'User-Agent': 'BensonMail/1.1'}, method='POST')
    try:
        handlers = [NoRedirect()]
        if url.startswith('https://'):
            handlers.append(urllib.request.HTTPSHandler(context=tls_context()))
        with urllib.request.build_opener(*handlers).open(request, timeout=120) as response:
            if on_delta is not None and 'text/event-stream' in response.headers.get('Content-Type', '').lower():
                value = read_stream(response, on_delta, stop, key=key)
                raw = None
            else:
                raw = response.read(MAX_RESPONSE + 1)
        if raw is not None and len(raw) > MAX_RESPONSE:
            raise AIDiagnosticError(_t('AI 返回内容过大，邮件保留待重试。') + ' [AI_RESPONSE_LIMIT]')
        if raw is not None:
            value = json.loads(raw)
            if is_context_error(value):
                raise _context_length_error(diagnostic=_provider_diagnostic(value, key))
            if isinstance(value, dict) and isinstance(value.get('error'), dict) and not value.get('choices'):
                raise AIDiagnosticError(_t('AI 接口错误（HTTP %s）：%s。') %
                                   (200, _t('请检查服务商状态和接口配置')) +
                                   ' [AI_PROVIDER_RESPONSE]' + _provider_diagnostic(value, key, 200))
    except urllib.error.HTTPError as error:
        code = error.code
        payload = None
        try:
            try:
                body = error.read(16385)
                if len(body) <= 16384:
                    payload = json.loads(body)
            except (OSError, ValueError):
                pass
        finally:
            error.close()
        diagnostic = _provider_diagnostic(payload, key, code)
        if code in (400, 413, 422) and is_context_error(payload):
            raise _context_length_error(diagnostic=f' [AI_HTTP_{code}]' + diagnostic) from None
        hints = {401: _t('API Key 无效或已过期'), 403: _t('API Key 没有权限'),
                 404: _t('基础地址或模型名不正确'), 429: _t('额度不足或请求过于频繁')}
        raise AIDiagnosticError((_t('AI 接口错误（HTTP %s）：%s。') % (code, hints.get(code, _t('请检查服务商状态和接口配置')))) + f' [AI_HTTP_{code}]' + diagnostic) from None
    except (urllib.error.URLError, TimeoutError, OSError) as error:
        raise AIDiagnosticError(connection_error(error, key)) from None
    except (ValueError, UnicodeError):
        raise AIDiagnosticError(_t('AI 接口返回的不是有效 JSON，请检查基础地址。') + ' [AI_RESPONSE_JSON_INVALID]') from None
    try:
        from .assistant_tools import record_usage
        record_usage('api', model, value.get('usage') if isinstance(value, dict) else None, base=base)
    except Exception:
        pass  # Storage errors must not invalidate an otherwise successful paid response.
    if stop is not None and stop.is_set():
        raise AIDiagnosticError(_t('分析已停止，邮件将在下次重试。') + ' [AI_CANCELLED]')
    try:
        choice = value['choices'][0]
        if choice.get('finish_reason') == 'length':
            raise AIDiagnosticError(_t('AI 返回内容被截断，邮件保留待重试；请检查模型输出限制。') + ' [AI_OUTPUT_TRUNCATED; finish_reason=length]')
        content = choice['message']['content']
        if isinstance(content, list):
            content = '\n'.join(part.get('text', '') for part in content if isinstance(part, dict))
        if not isinstance(content, str) or not content.strip():
            raise ValueError()
        return content.strip()
    except (KeyError, IndexError, TypeError, ValueError):
        raise AIDiagnosticError(_t('AI 没有返回报告，请检查模型是否支持 Chat Completions。') + ' [AI_RESPONSE_EMPTY]') from None


def read_stream(response, on_delta, stop=None, *, key=''):
    """Consume bounded SSE events; only public answer deltas leave this adapter."""
    chunks, usage, finish, total, ended = [], None, None, 0, False
    data_lines = []

    def consume(data):
        nonlocal usage, finish, ended
        if data.strip() == b'[DONE]':
            ended = True
            return
        if not data.strip():
            return
        try:
            event = json.loads(data)
            if not isinstance(event, dict):
                raise ValueError()
            if event.get('error'):
                if is_context_error(event):
                    raise _context_length_error(not chunks, _provider_diagnostic(event, key))
                raise AIDiagnosticError('AI 服务商返回流式错误 [AI_STREAM_PROVIDER]' + _provider_diagnostic(event, key))
            if isinstance(event.get('usage'), dict):
                usage = event['usage']
            choices = event.get('choices', [])
            if not isinstance(choices, list):
                raise ValueError()
            for choice in choices:
                if not isinstance(choice, dict):
                    raise ValueError()
                if choice.get('index', 0) != 0:
                    continue
                delta = choice.get('delta') or {}
                if not isinstance(delta, dict):
                    raise ValueError()
                content = delta.get('content', '')
                if isinstance(content, list):
                    content = ''.join(p.get('text', '') for p in content
                                      if isinstance(p, dict) and isinstance(p.get('text'), str))
                if isinstance(content, str) and content:
                    chunks.append(content)
                    on_delta(content)
                if choice.get('finish_reason'):
                    finish = choice['finish_reason']
                break
        except (ValueError, UnicodeError, TypeError):
            raise AIDiagnosticError('AI 返回无效的流式数据 [AI_STREAM_INVALID]') from None

    while not ended:
        if stop is not None and stop.is_set():
            raise AIDiagnosticError('AI 请求已停止 [AI_CANCELLED]')
        # Bound the allocation itself, including a provider sending no newline.
        line = response.readline(MAX_RESPONSE - total + 1)
        if not line:
            if data_lines:
                consume(b'\n'.join(data_lines))
            break
        total += len(line)
        if total > MAX_RESPONSE:
            raise AIDiagnosticError('AI 返回流式内容过大 [AI_STREAM_LIMIT]')
        line = line.rstrip(b'\r\n')
        if not line:
            if data_lines:
                consume(b'\n'.join(data_lines))
                data_lines.clear()
        elif line.startswith(b'data:'):
            value = line[5:]
            data_lines.append(value[1:] if value.startswith(b' ') else value)
    if not ended and finish is None:
        raise AIDiagnosticError('AI 流式连接在回答完成前断开 [AI_STREAM_INCOMPLETE]')
    return {'choices': [{'message': {'content': ''.join(chunks)}, 'finish_reason': finish}], 'usage': usage}
