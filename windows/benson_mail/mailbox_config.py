"""Provider presets and a validated, read-only IMAP transport."""
import base64
import hashlib
import imaplib
import ipaddress
import re
import ssl
import socket
import json
import urllib.parse
import urllib.request
import time
import threading

IMAP_ERROR = imaplib.IMAP4.error
_OAUTH_REFRESH_LOCKS = {}
_OAUTH_REFRESH_LOCKS_GUARD = threading.Lock()


def managed_oauth_token(config, fallback_secret, *, force_refresh=False):
    """Refresh a managed OAuth credential once per saved mailbox at a time.

    The secret provider is called only after acquiring the per-mailbox lock so
    concurrent checks reload the latest DPAPI-protected refresh token. The
    update callback must finish secure persistence before this returns a token.
    Legacy/manual tokens never enter this helper.
    """
    value = normalize(config)
    if value.get('oauth_mode') != 'managed':
        raise ValueError('Managed OAuth sign-in is not configured for this mailbox.')
    binding = str(config.get('secret_binding') or config.get('_oauth_lock_key') or mailbox_id(value))
    lock_key = binding.casefold()
    with _OAUTH_REFRESH_LOCKS_GUARD:
        lock = _OAUTH_REFRESH_LOCKS.setdefault(lock_key, threading.RLock())
    with lock:
        provider = config.get('_oauth_secret_provider')
        secret = provider() if callable(provider) else fallback_secret
        if not isinstance(secret, str) or not secret:
            raise ValueError('OAuth credentials are unavailable; sign in again.')
        from .oauth_client import access_token, credential_json
        identity = {'gmail': 'google', 'outlook': 'microsoft'}.get(value.get('mail_provider'))
        token, updated = access_token(secret, {
            'provider': identity,
            'client_id': value.get('oauth_client_id', ''),
            'tenant': value.get('oauth_tenant', 'common'),
            'email': value.get('account', ''),
            'proxy_mode': config.get('proxy_mode', 'direct'),
            'proxy_host': config.get('proxy_host', ''),
            'proxy_port': config.get('proxy_port', 10808),
        }, force_refresh=force_refresh)
        if updated is not None:
            persist = config.get('_oauth_secret_update')
            if not callable(persist):
                raise RuntimeError(
                    'OAuth sign-in needs renewal but secure storage is unavailable; '
                    'reconnect this mailbox before monitoring.'
                )
            try:
                persist(credential_json(updated))
            except Exception:
                raise RuntimeError(
                    'The refreshed OAuth sign-in could not be saved securely; '
                    'mailbox connection stopped. Retry the connection.'
                ) from None
        return token

PRESETS = [
    {'id': '163', 'name': '网易163', 'host': 'imap.163.com'},
    {'id': '126', 'name': '网易126', 'host': 'imap.126.com'},
    {'id': 'yeah', 'name': '网易Yeah', 'host': 'imap.yeah.net'},
    {'id': 'qq', 'name': 'QQ / Foxmail', 'host': 'imap.qq.com'},
    {'id': 'exmail', 'name': '腾讯企业邮箱', 'host': 'imap.exmail.qq.com'},
    {'id': 'gmail', 'name': 'Gmail', 'host': 'imap.gmail.com'},
    {'id': 'outlook', 'name': 'Outlook / Microsoft 365', 'host': 'outlook.office365.com', 'mail_auth': 'oauth2'},
    {'id': 'icloud', 'name': 'iCloud', 'host': 'imap.mail.me.com'},
    {'id': 'yahoo', 'name': 'Yahoo', 'host': 'imap.mail.yahoo.com'},
    {'id': 'custom', 'name': '其他邮箱（自定义 IMAP）', 'host': ''},
]

def normalize(raw):
    value = raw.get('mailbox') or raw
    account = str(value.get('account', '')).strip().lower()
    if len(account) > 254 or not re.fullmatch(r'[^\s@\x00-\x1f]+@[^\s@/\\\x00-\x1f]+\.[^\s@/\\\x00-\x1f]+', account):
        raise ValueError('请输入完整的邮箱地址，例如 name@example.com。')
    host = str(value.get('host', 'imap.163.com')).strip().lower()
    try:
        ipaddress.ip_address(host)
    except ValueError:
        try: host = host.encode('idna').decode('ascii')
        except UnicodeError: raise ValueError('IMAP 服务器地址无效。') from None
        if len(host) > 253 or not all(re.fullmatch(r'[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?', part) for part in host.split('.')):
            raise ValueError('IMAP 服务器只填写域名或 IP，不要包含 https://、端口或路径。')
    try:
        if isinstance(value.get('port'), bool): raise ValueError()
        port = int(value.get('port', 993))
        if str(value.get('port', 993)).strip() != str(port) or not 1 <= port <= 65535: raise ValueError()
    except (TypeError, ValueError):
        raise ValueError('IMAP 端口应为1至65535的整数。') from None
    security = value.get('security', 'ssl')
    auth = value.get('mail_auth', 'password')
    if security not in ('ssl', 'starttls'): raise ValueError('请选择 SSL/TLS 或 STARTTLS 加密。')
    if auth not in ('password', 'oauth2'): raise ValueError('请选择密码／授权码或 OAuth2 访问令牌。')
    username = str(value.get('username') or account).strip()
    folder = str(value.get('mail_folder') or 'INBOX').strip()
    if not username or any(ord(c) < 32 or ord(c) == 127 for c in username + folder):
        raise ValueError('登录用户名和邮件文件夹不能包含换行或控制字符。')
    oauth_client_id = str(value.get('oauth_client_id', '') or '').strip()
    oauth_tenant = str(value.get('oauth_tenant', 'common') or 'common').strip()
    oauth_mode = str(value.get('oauth_mode', 'manual') or 'manual').strip()
    if len(oauth_client_id) > 512 or any(ord(c) < 33 for c in oauth_client_id):
        raise ValueError('OAuth 客户端 ID 无效。')
    if len(oauth_tenant) > 255 or any(ord(c) < 33 for c in oauth_tenant):
        raise ValueError('Microsoft 租户无效。')
    if oauth_mode not in ('manual', 'managed'):
        raise ValueError('OAuth 登录状态无效。')
    if oauth_mode == 'managed' and (auth != 'oauth2' or str(value.get('mail_provider', '')) not in ('gmail', 'outlook') or not oauth_client_id):
        raise ValueError('托管 OAuth 登录需要 Gmail 或 Outlook、OAuth2 登录方式及客户端 ID。')
    mail_provider = str(value.get('mail_provider', 'custom'))
    if oauth_mode == 'managed':
        preset = next((item for item in PRESETS if item['id'] == mail_provider), None)
        if (preset is None or host != preset['host'] or port != 993 or security != 'ssl' or
                username.casefold() != account.casefold()):
            raise ValueError('浏览器登录需使用服务商默认的 IMAP 服务器、993 端口、SSL/TLS 和完整邮箱地址。')
    return {'account': account, 'username': username, 'host': host, 'port': port,
            'security': security, 'mail_folder': folder, 'mail_auth': auth,
            'mail_provider': mail_provider,
            'oauth_client_id': oauth_client_id, 'oauth_tenant': oauth_tenant, 'oauth_mode': oauth_mode,
            **normalize_proxy(value)}

class ProxyConnectionError(OSError):
    """Proxy failures never contain server-supplied text or credentials."""


def normalize_proxy(value):
    mode = str(value.get('proxy_mode', 'direct'))
    if mode not in ('direct', 'system', 'http', 'socks5'):
        raise ValueError('请选择直连、系统代理、HTTP CONNECT 或 SOCKS5。')
    host = str(value.get('proxy_host', '')).strip()
    if mode in ('http', 'socks5'):
        if not host or len(host) > 253 or any(c in host for c in '/@?#\\\r\n\t ') or '://' in host:
            raise ValueError('代理地址只填写主机名或 IP，不要包含协议、路径或账号密码。')
        try:
            ipaddress.ip_address(host)
        except ValueError:
            try: host = host.encode('idna').decode('ascii')
            except UnicodeError: raise ValueError('代理主机名无效。') from None
            if not all(re.fullmatch(r'[a-zA-Z0-9](?:[a-zA-Z0-9-]{0,61}[a-zA-Z0-9])?', p) for p in host.split('.')):
                raise ValueError('代理主机名无效。')
    # Ignore inactive fields so old saved values cannot break Direct/System mode.
    port = 10808
    if mode in ('http', 'socks5'):
        raw = value.get('proxy_port', 10808)
        try:
            port = int(raw)
            if isinstance(raw, bool) or str(raw).strip() != str(port) or not 1 <= port <= 65535: raise ValueError()
        except (ValueError, TypeError):
            raise ValueError('代理端口应为1至65535的整数。') from None
    return {'proxy_mode': mode, 'proxy_host': host if mode in ('http', 'socks5') else '', 'proxy_port': port}


def resolve_proxy(value):
    mode = value['proxy_mode']
    if mode == 'direct': return None
    if mode != 'system': return (mode, value['proxy_host'], value['proxy_port'])
    proxies = urllib.request.getproxies()
    selected = next((k for k in ('socks', 'https', 'http', 'all') if proxies.get(k)), None)
    candidate = proxies[selected] if selected else None
    if not candidate:
        raise ProxyConnectionError('System proxy unavailable (PAC-only settings are not supported); configure HTTP CONNECT or SOCKS5. No direct fallback.')
    try:
        parsed = urllib.parse.urlsplit(candidate if '://' in candidate else 'http://' + candidate)
        if parsed.username is not None or parsed.password is not None:
            raise ValueError()
        kind = {'http': 'http', 'socks5': 'socks5', 'socks5h': 'socks5', 'socks': 'socks5'}.get(parsed.scheme.lower())
        # CPython's macOS _scproxy reports SOCKS settings with an http:// URL.
        if selected == 'socks' and parsed.scheme.lower() == 'http': kind = 'socks5'
        if not kind or not parsed.hostname or parsed.path not in ('', '/') or parsed.query or parsed.fragment:
            raise ValueError()
        port = parsed.port or (1080 if kind == 'socks5' else 80)
        normalized = normalize_proxy({'proxy_mode': kind, 'proxy_host': parsed.hostname, 'proxy_port': port})
        return (kind, normalized['proxy_host'], normalized['proxy_port'])
    except (ValueError, TypeError):
        raise ProxyConnectionError('Unsupported system proxy; use an unauthenticated HTTP CONNECT or SOCKS5 proxy. No direct fallback.') from None


def proxy_socket(proxy, host, port, timeout=25):
    kind, proxy_host, proxy_port = proxy
    endpoint = f'{proxy_host}:{proxy_port}'
    stage, sock = 'TCP connection', None
    deadline = time.monotonic() + timeout
    def remaining():
        result = deadline - time.monotonic()
        if result <= 0: raise TimeoutError()
        return result
    def receive(count):
        result = b''
        while len(result) < count:
            sock.settimeout(remaining())
            data = sock.recv(count - len(result))
            if not data: raise ConnectionError('Proxy closed connection')
            result += data
        return result
    try:
        sock = socket.create_connection((proxy_host, proxy_port), remaining())
        stage = 'HTTP CONNECT' if kind == 'http' else 'SOCKS5 negotiation'
        if kind == 'http':
            authority = f'[{host}]:{port}' if ':' in host else f'{host}:{port}'
            sock.settimeout(remaining())
            sock.sendall(f'CONNECT {authority} HTTP/1.1\r\nHost: {authority}\r\n\r\n'.encode('ascii'))
            header = bytearray()
            # Read only through the header: an IMAP greeting may follow immediately.
            while not header.endswith(b'\r\n\r\n'):
                if len(header) >= 16384: raise ValueError('Oversized proxy response')
                header.extend(receive(1))
            first = bytes(header).split(b'\r\n', 1)[0]
            match = re.fullmatch(rb'HTTP/1\.[01] ([0-9]{3})(?: [^\r\n]*)?', first)
            if not match: raise ValueError('Invalid proxy response')
            status = int(match.group(1))
            if not 200 <= status < 300: raise ProxyConnectionError(f'Proxy {endpoint}: HTTP CONNECT rejected (status {status}). No direct fallback.')
        else:
            sock.settimeout(remaining())
            sock.sendall(b'\x05\x01\x00')
            if receive(2) != b'\x05\x00': raise ValueError('Proxy requires authentication or rejected SOCKS5')
            # Domain form delegates DNS to the proxy, even when local DNS is blocked.
            try:
                address = ipaddress.ip_address(host)
                destination = bytes([1 if address.version == 4 else 4]) + address.packed
            except ValueError:
                domain = host.encode('idna')
                if len(domain) > 255: raise ValueError('Invalid destination name')
                destination = b'\x03' + bytes([len(domain)]) + domain
            sock.settimeout(remaining())
            sock.sendall(b'\x05\x01\x00' + destination + port.to_bytes(2, 'big'))
            response = receive(4)
            if response[:3] != b'\x05\x00\x00':
                raise ProxyConnectionError(f'Proxy {endpoint}: SOCKS5 CONNECT rejected (code {response[1]}). No direct fallback.')
            if response[3] == 1: receive(4)
            elif response[3] == 4: receive(16)
            elif response[3] == 3: receive(receive(1)[0])
            else: raise ValueError('Invalid SOCKS5 address type')
            receive(2)
        sock.settimeout(timeout)
        return sock
    except Exception as error:
        if sock is not None: sock.close()
        if isinstance(error, ProxyConnectionError): raise
        reason = 'timed out' if isinstance(error, (TimeoutError, socket.timeout)) else type(error).__name__
        raise ProxyConnectionError(f'Proxy {endpoint}: {stage} failed ({reason}). No direct fallback.') from None


class ProxyIMAP4(imaplib.IMAP4):
    def __init__(self, host, port, proxy, timeout=25):
        self._mail_proxy = proxy
        super().__init__(host, port, timeout=timeout)

    def _create_socket(self, timeout):
        return proxy_socket(self._mail_proxy, self.host, self.port, timeout)


class ProxyIMAP4SSL(imaplib.IMAP4_SSL):
    def __init__(self, host, port, proxy, ssl_context, timeout=25):
        self._mail_proxy = proxy
        super().__init__(host, port, ssl_context=ssl_context, timeout=timeout)

    def _create_socket(self, timeout):
        sock = proxy_socket(self._mail_proxy, self.host, self.port, timeout)
        try:
            return self.ssl_context.wrap_socket(sock, server_hostname=self.host)
        except BaseException:
            sock.close()
            raise


def proxy_transport_selftest():
    """Frozen-worker offline smoke: native proxy detection and local tunnels only."""
    import threading
    original_socket = socket.socket
    # Exercise native registry/_scproxy imports without exposing proxy values.
    assert isinstance(urllib.request.getproxies(), dict)
    for kind in ('http', 'socks5'):
        listener = socket.socket()
        listener.bind(('127.0.0.1', 0)); listener.listen(); listener.settimeout(5)
        errors = []
        def exact(stream, count):
            result = b''
            while len(result) < count:
                block = stream.recv(count - len(result))
                if not block: raise EOFError()
                result += block
            return result
        def serve():
            try:
                stream, _ = listener.accept()
                with stream:
                    stream.settimeout(5)
                    if kind == 'http':
                        header = b''
                        while not header.endswith(b'\r\n\r\n'): header += exact(stream, 1)
                        assert header.startswith(b'CONNECT offline.example.invalid:993 ')
                        stream.sendall(b'HTTP/1.1 200 OK\r\n\r\n')
                    else:
                        assert exact(stream, 3) == b'\x05\x01\x00'
                        stream.sendall(b'\x05\x00')
                        assert exact(stream, 4) == b'\x05\x01\x00\x03'
                        assert exact(stream, exact(stream, 1)[0]) == b'offline.example.invalid'
                        assert exact(stream, 2) == b'\x03\xe1'
                        stream.sendall(b'\x05\x00\x00\x01\x00\x00\x00\x00\x00\x00')
                    assert exact(stream, 4) == b'PING'
                    stream.sendall(b'PONG')
            except BaseException as error: errors.append(type(error).__name__)
        thread = threading.Thread(target=serve, daemon=True); thread.start()
        try:
            with proxy_socket((kind, '127.0.0.1', listener.getsockname()[1]), 'offline.example.invalid', 993, 5) as stream:
                stream.sendall(b'PING'); assert exact(stream, 4) == b'PONG'
            thread.join(6)
            assert not thread.is_alive() and not errors
        finally: listener.close()
    assert socket.socket is original_socket


def mailbox_id(config):
    config = normalize(config)
    return hashlib.sha256('\x1f'.join(str(config[k]) for k in
        ('account', 'username', 'host', 'port', 'security', 'mail_folder', 'mail_auth')).encode()).hexdigest()

def state_identity(config):
    value = normalize(config)
    # Preserve existing Windows progress for the original default connection.
    if (value['username'] == value['account'] and value['port'] == 993 and value['security'] == 'ssl'
            and value['mail_folder'] == 'INBOX' and value['mail_auth'] == 'password'):
        return hashlib.sha256((value['account'] + '|' + value['host']).encode()).hexdigest()[:24]
    return mailbox_id(config)[:24]

def folder_name(value):
    """IMAP modified UTF-7, so custom non-ASCII folder names work too."""
    result, pending = [], []
    def flush():
        if pending:
            result.append('&' + base64.b64encode(''.join(pending).encode('utf-16-be')).decode().rstrip('=').replace('/', ',') + '-')
            pending.clear()
    for char in value:
        if 0x20 <= ord(char) <= 0x7e:
            flush(); result.append('&-' if char == '&' else char)
        else: pending.append(char)
    flush()
    return '"' + ''.join(result).replace('\\', '\\\\').replace('"', '\\"') + '"'


def _decode_modified_utf7(value):
    def decode(match):
        token = match.group(1)
        if not token:
            return '&'
        raw = token.replace(',', '/')
        raw += '=' * ((4 - len(raw) % 4) % 4)
        try: return base64.b64decode(raw).decode('utf-16-be')
        except (ValueError, UnicodeError): return match.group(0)
    return re.sub(r'&([A-Za-z0-9+,]*)-', decode, value)


def parse_list_folders(rows):
    """Parse selectable folders from IMAP LIST responses without changing mailbox state."""
    found = {}
    pattern = re.compile(rb'^\((?P<flags>[^)]*)\)\s+(?P<delimiter>NIL|"(?:\\.|[^"])*")\s+(?P<name>"(?:\\.|[^"])*"|[^\s]+)$', re.I)
    for item in rows or []:
        raw = item
        if isinstance(item, tuple) and item:
            raw = item[0]
            if len(item) > 1 and isinstance(item[1], bytes):
                literal = re.search(rb'\{(\d+)\}$', raw)
                if literal and int(literal.group(1)) == len(item[1]):
                    raw = raw[:literal.start()] + b'"' + item[1] + b'"'
        if not isinstance(raw, bytes):
            continue
        match = pattern.match(raw.strip())
        if not match:
            continue
        flags = match.group('flags').decode('ascii', 'replace')
        if re.search(r'\\Noselect\b', flags, re.I):
            continue
        token = match.group('name')
        if token.startswith(b'"'):
            try: name = json.loads(token.decode('ascii'))
            except (UnicodeDecodeError, ValueError): continue
        else:
            name = token.decode('ascii', 'replace')
        name = _decode_modified_utf7(name)
        if name:
            found[name] = flags
    return [{'name': name, 'flags': flags} for name, flags in sorted(found.items(), key=lambda row: row[0].casefold())]

class MailConnectionError(RuntimeError):
    """Sanitized connection diagnostic safe for the UI and background status."""


def redact_mail_error(error, secret, username=''):
    text = str(error)
    if secret:
        raw = secret.encode('utf-8')
        payloads = [raw, f"user={username}\x01auth=Bearer {secret}\x01\x01".encode(),
                    f"\0{username}\0{secret}".encode(), f"{username}\0{username}\0{secret}".encode()]
        variants = {secret, secret.replace('\\', '\\\\').replace('"', '\\"'),
                    json.dumps(secret, ensure_ascii=True)[1:-1], urllib.parse.quote(secret, safe='')}
        for payload in payloads:
            encoded = base64.b64encode(payload).decode()
            variants.update((encoded, encoded.rstrip('='), base64.urlsafe_b64encode(payload).decode().rstrip('='), repr(payload)[2:-1]))
        for variant in sorted(variants, key=len, reverse=True):
            if variant: text = text.replace(variant, '[已隐藏凭据]')
    text = re.sub(r'(?i)(bearer\s+|(?:password|passwd|secret|token|authorization|authcode)\s*[=:]\s*)[^\s,;]+',
                  r'\1[已隐藏凭据]', text)
    return ' '.join(text.split())


def mail_error(error, value, secret, stage, language='zh'):
    language = 'en' if language == 'chinglish' else language
    detail = redact_mail_error(error, secret, value['username'])
    lowered = detail.casefold()
    if isinstance(error, ProxyConnectionError):
        hint = '代理连接失败；请检查代理是否运行及地址、端口。不自动回退到直连。'
    elif isinstance(error, ssl.SSLCertVerificationError):
        hint = 'TLS 证书验证失败；请检查系统时间、代理及服务器证书。不会跳过证书验证。'
    elif isinstance(error, ssl.SSLError):
        hint = 'TLS 加密协商失败；请核对端口和 SSL/TLS 或 STARTTLS 设置。'
    elif isinstance(error, socket.gaierror):
        hint = 'DNS 域名解析失败；请核对 IMAP 域名和网络 DNS。'
    elif isinstance(error, (TimeoutError, socket.timeout)):
        hint = '连接或读取超时（单次最长等待 25 秒）；请检查网络、代理和服务器可达性。'
    elif 'unsafe login' in lowered or '不安全登录' in lowered:
        hint = '服务器判定登录不安全并拒绝访问；请查看邮箱网页中的安全提醒或服务商说明，不能据此判断授权码错误。'
    elif any(term in lowered for term in ('imap disabled', 'imap is disabled', 'imap not enabled', 'imap is not enabled', 'imap未开启', 'imap 未开启', 'imap未开通', 'imap服务未开启')):
        hint = '服务器明确提示 IMAP 未开启；请在邮箱网页设置中启用 IMAP。'
    elif any(term in lowered for term in ('authenticationfailed', 'authentication failed', 'login failed', 'invalid credentials', '认证失败', '授权失败')):
        hint = '服务器拒绝认证；请核对账号、授权码或 OAuth2 令牌及邮箱服务设置。具体拒绝原因以服务器响应为准。'
    elif isinstance(error, ConnectionRefusedError):
        hint = '服务器拒绝连接；请核对 IMAP 地址、端口及网络或代理设置。'
    else:
        hint = '邮箱操作失败；请结合下方阶段和服务器响应检查设置，尚不能确定原因。'
    code = ('MAIL_PROXY' if isinstance(error, ProxyConnectionError) else
            'MAIL_LOCAL_FILE_MISSING' if isinstance(error, FileNotFoundError) else
            'MAIL_LOCAL_PERMISSION' if isinstance(error, PermissionError) else
            'MAIL_TLS_CERTIFICATE' if isinstance(error, ssl.SSLCertVerificationError) else
            'MAIL_TLS' if isinstance(error, ssl.SSLError) else
            'MAIL_DNS' if isinstance(error, socket.gaierror) else
            'MAIL_TIMEOUT' if isinstance(error, (TimeoutError, socket.timeout)) else
            'MAIL_CONNECTION_REFUSED' if isinstance(error, ConnectionRefusedError) else
            'MAIL_AUTH_REJECTED' if isinstance(error, IMAP_ERROR) and stage in ('XOAUTH2 认证', 'LOGIN 认证') else
            'MAIL_OPERATION')
    if isinstance(error, (FileNotFoundError, PermissionError)):
        hint = {'en': 'A local runtime file is missing or inaccessible. Reinstall the complete app and check permissions.',
                'es': 'Falta un archivo local o no se puede acceder a él. Reinstala la aplicación y revisa los permisos.'}.get(language, '本地运行文件缺失或无权访问，请重新安装完整应用并检查权限。')
        return MailConnectionError(f"{hint}\n[{code}; stage={stage}; OS={getattr(error, 'errno', None)}]")
    detail += f" [{code}; OS={getattr(error, 'errno', None)}]"
    error_type = ('IMAP4.' + type(error).__name__) if isinstance(error, IMAP_ERROR) else type(error).__name__
    if language == 'es':
        hints = {
            '代理连接失败；请检查代理是否运行及地址、端口。不自动回退到直连。': 'Falló la conexión con el proxy. Comprueba que esté en ejecución y que la dirección y el puerto sean correctos. No se usará una conexión directa.',
            'TLS 证书验证失败；请检查系统时间、代理及服务器证书。不会跳过证书验证。': 'Falló la verificación del certificado TLS. Comprueba la hora del sistema, el proxy y el certificado del servidor. La verificación sigue activada.',
            'TLS 加密协商失败；请核对端口和 SSL/TLS 或 STARTTLS 设置。': 'Falló la negociación TLS. Comprueba el puerto y la configuración SSL/TLS o STARTTLS.',
            'DNS 域名解析失败；请核对 IMAP 域名和网络 DNS。': 'Falló la resolución DNS. Comprueba el nombre del servidor IMAP y el DNS de la red.',
            '连接或读取超时（单次最长等待 25 秒）；请检查网络、代理和服务器可达性。': 'Se agotó el tiempo de conexión o lectura (25 segundos por operación). Comprueba la red, el proxy y la disponibilidad del servidor.',
            '服务器判定登录不安全并拒绝访问；请查看邮箱网页中的安全提醒或服务商说明，不能据此判断授权码错误。': 'El servidor rechazó el inicio de sesión por considerarlo inseguro. Revisa los avisos de seguridad del correo web y la ayuda del proveedor; esto no demuestra que la contraseña de aplicación sea incorrecta.',
            '服务器明确提示 IMAP 未开启；请在邮箱网页设置中启用 IMAP。': 'El servidor indica que IMAP está desactivado. Actívalo en la configuración del correo web.',
            '服务器拒绝认证；请核对账号、授权码或 OAuth2 令牌及邮箱服务设置。具体拒绝原因以服务器响应为准。': 'El servidor rechazó la autenticación. Comprueba la cuenta, la contraseña de aplicación o el token OAuth2 y la configuración del buzón. Consulta la respuesta del servidor para conocer el motivo.',
            '服务器拒绝连接；请核对 IMAP 地址、端口及网络或代理设置。': 'El servidor rechazó la conexión. Comprueba la dirección IMAP, el puerto, la red y el proxy.',
            '邮箱操作失败；请结合下方阶段和服务器响应检查设置，尚不能确定原因。': 'Falló la operación del buzón. Revisa la fase y la respuesta del servidor que aparecen abajo; todavía no se ha determinado la causa.'}
        stages = {'SSL/TLS 连接':'Conexión SSL/TLS', 'TCP 连接':'Conexión TCP', 'STARTTLS 加密协商':'Negociación STARTTLS',
                  'XOAUTH2 认证':'Autenticación XOAUTH2', 'LOGIN 认证':'Autenticación LOGIN',
                  'CAPABILITY 登录后能力协商':'CAPABILITY tras la autenticación', 'ID 客户端标识协商':'Identificación del cliente ID',
                  'SELECT 只读打开邮件文件夹':'Apertura de carpeta en modo de solo lectura',
                  'UIDVALIDITY 读取邮件文件夹标识':'Identidad de la carpeta UIDVALIDITY', 'UID SEARCH 检查邮件编号':'Identificadores de mensajes UID SEARCH'}
        detail = detail.replace('[已隐藏凭据]', '[credenciales ocultas]')
        return MailConnectionError(f"No se pudo conectar al buzón: {hints[hint]}\nServidor: {value['host']}:{value['port']} ({value['security']})\nFase: {stages.get(stage, stage)}\nCausa: {error_type}: {detail}")
    if language == 'en':
        hints = {
            '代理连接失败；请检查代理是否运行及地址、端口。不自动回退到直连。': 'Proxy connection failed. Check that the proxy is running and its host and port are correct. No direct fallback.',
            'TLS 证书验证失败；请检查系统时间、代理及服务器证书。不会跳过证书验证。': 'TLS certificate verification failed. Check the system clock, proxy and server certificate. Certificate verification remains enabled.',
            'TLS 加密协商失败；请核对端口和 SSL/TLS 或 STARTTLS 设置。': 'TLS negotiation failed. Check the port and SSL/TLS or STARTTLS settings.',
            'DNS 域名解析失败；请核对 IMAP 域名和网络 DNS。': 'DNS lookup failed. Check the IMAP hostname and network DNS settings.',
            '连接或读取超时（单次最长等待 25 秒）；请检查网络、代理和服务器可达性。': 'Connection or read timed out (25 seconds per operation). Check the network, proxy and server availability.',
            '服务器判定登录不安全并拒绝访问；请查看邮箱网页中的安全提醒或服务商说明，不能据此判断授权码错误。': 'The server rejected this as an unsafe login. Check webmail security notices or provider instructions; this does not establish that the authorization code is wrong.',
            '服务器明确提示 IMAP 未开启；请在邮箱网页设置中启用 IMAP。': 'The server explicitly reports that IMAP is disabled. Enable IMAP in webmail settings.',
            '服务器拒绝认证；请核对账号、授权码或 OAuth2 令牌及邮箱服务设置。具体拒绝原因以服务器响应为准。': 'The server rejected authentication. Check the account, authorization code or OAuth2 token and mailbox service settings. The server response below provides the reported reason.',
            '服务器拒绝连接；请核对 IMAP 地址、端口及网络或代理设置。': 'The server refused the connection. Check the IMAP hostname, port, network and proxy settings.',
            '邮箱操作失败；请结合下方阶段和服务器响应检查设置，尚不能确定原因。': 'The mailbox operation failed. Check the stage and server response below; the cause is not yet established.'}
        stages = {'SSL/TLS 连接':'SSL/TLS connection', 'TCP 连接':'TCP connection', 'STARTTLS 加密协商':'STARTTLS negotiation',
                  'XOAUTH2 认证':'XOAUTH2 authentication', 'LOGIN 认证':'LOGIN authentication',
                  'CAPABILITY 登录后能力协商':'CAPABILITY after authentication', 'ID 客户端标识协商':'ID client identification',
                  'SELECT 只读打开邮件文件夹':'SELECT read-only mailbox',
                  'UIDVALIDITY 读取邮件文件夹标识':'UIDVALIDITY mailbox identity', 'UID SEARCH 检查邮件编号':'UID SEARCH message identifiers'}
        return MailConnectionError(f"Mailbox connection failed: {hints[hint]}\nServer: {value['host']}:{value['port']} ({value['security']})\nStage: {stages.get(stage, stage)}\nCause: {error_type}: {detail}")
    return MailConnectionError(f"邮箱连接失败：{hint}\n服务器：{value['host']}:{value['port']} ({value['security']})\n阶段：{stage}\n具体原因：{error_type}: {detail}")


def require_ok(result, operation):
    status, data = result
    if status != 'OK':
        raise IMAP_ERROR(f'{operation}: {status} {data!r}')
    return data


def gmail_connection_error(stage, error):
    if __package__:
        from .gmail_api import GmailAPIError, GmailNetworkError
    else:
        from gmail_api import GmailAPIError, GmailNetworkError
    if __package__:
        from .oauth_client import OAuthDiagnosticError, _network_detail
    else:
        from oauth_client import OAuthDiagnosticError, _network_detail
    detail = _network_detail(error)
    if isinstance(error, GmailAPIError):
        detail = str(error)
        if error.reason in ('SERVICE_DISABLED', 'accessNotConfigured'):
            detail += ' — Enable Gmail API in the Google Cloud project that owns this OAuth client.'
        elif error.reason in ('insufficientPermissions', 'ACCESS_TOKEN_SCOPE_INSUFFICIENT'):
            detail += ' — The OAuth token lacks the Gmail permission required for this operation.'
    elif stage == 'label' and isinstance(error, MailConnectionError):
        detail = 'Gmail label unavailable. Check the selected folder.'
    elif isinstance(error, (GmailNetworkError, OAuthDiagnosticError)):
        detail = str(error)
    elif stage == 'proxy':
        detail += ' — Check proxy configuration.'
    elif stage == 'oauth':
        detail += ' — Check saved authorization and token refresh.'
    result = MailConnectionError(f'Gmail check failed [stage={stage}]: {detail}')
    result.code = error.code if isinstance(error, GmailAPIError) else 'GMAIL_' + re.sub(r'[^A-Z0-9]+', '_', stage.upper()).strip('_')
    return result


def connect(config, secret, context=None, select_folder=True):
    value = normalize(config)
    if value.get('mail_provider') == 'gmail' and value.get('mail_auth') == 'oauth2':
        from .gmail_api import GmailAPIError, GmailMailbox
        stage = 'proxy'
        try:
            proxy = resolve_proxy(value)
            stage = 'oauth'
            if value.get('oauth_mode') == 'managed':
                token = managed_oauth_token(config, secret)
            else:
                from .oauth_client import access_token
                token, _ = access_token(secret, {
                    'provider': 'google', 'client_id': value.get('oauth_client_id', ''),
                    'email': value['account'], 'proxy_mode': value['proxy_mode'],
                    'proxy_host': value['proxy_host'], 'proxy_port': value['proxy_port'],
                })
            from .ai_api import tls_context
            gmail_context = context or tls_context()
            client = GmailMailbox(token, value['mail_folder'], proxy=proxy, context=gmail_context)
            stage = 'profile'
            try:
                client.verify()
            except GmailAPIError as error:
                if error.status != 401 or value.get('oauth_mode') != 'managed':
                    raise
                stage = 'oauth.refresh_after_401'
                token = managed_oauth_token(config, secret, force_refresh=True)
                client = GmailMailbox(token, value['mail_folder'], proxy=proxy, context=gmail_context)
                stage = 'profile'
                client.verify()
            return client
        except Exception as error:
            wrapped = gmail_connection_error(stage, error)
            from .mail_check_diagnostics import check_facts
            wrapped.mail_check_worker = check_facts(error, 'connect')
            raise wrapped from None
    context = context or ssl.create_default_context()
    client = None
    stage = 'SSL/TLS 连接' if value['security'] == 'ssl' else 'TCP 连接'
    try:
        proxy = resolve_proxy(value)
        if value['security'] == 'ssl':
            client = (ProxyIMAP4SSL(value['host'], value['port'], proxy, ssl_context=context, timeout=25) if proxy else
                      imaplib.IMAP4_SSL(value['host'], value['port'], ssl_context=context, timeout=25))
        else:
            client = (ProxyIMAP4(value['host'], value['port'], proxy, timeout=25) if proxy else
                      imaplib.IMAP4(value['host'], value['port'], timeout=25))
            stage = 'STARTTLS 加密协商'
            require_ok(client.starttls(ssl_context=context), 'STARTTLS')
        if value['mail_auth'] == 'oauth2':
            stage = 'XOAUTH2 认证'
            if value.get('oauth_mode') == 'managed':
                token = managed_oauth_token(config, secret)
            else:
                from .oauth_client import access_token
                provider = {'gmail': 'google', 'outlook': 'microsoft'}.get(value.get('mail_provider'))
                token, _ = access_token(secret, {
                    'provider': provider,
                    'client_id': value.get('oauth_client_id', ''),
                    'tenant': value.get('oauth_tenant', 'common'),
                    'email': value.get('account', ''),
                })
            if any(c in token for c in '\r\n\x01'):
                raise ValueError('OAuth2 访问令牌格式无效。')
            token = f"user={value['username']}\x01auth=Bearer {token}\x01\x01".encode()
            require_ok(client.authenticate('XOAUTH2', lambda challenge: token if not challenge else b''), 'AUTHENTICATE')
        else:
            stage = 'LOGIN 认证'
            require_ok(client.login(value['username'], secret), 'LOGIN')
        # imaplib caches pre-auth capabilities; login/authenticate do not refresh them.
        # Ask again after authentication, when extensions such as ID may change.
        stage = 'CAPABILITY 登录后能力协商'
        advertised = require_ok(client.capability(), 'CAPABILITY')
        capabilities = set()
        for item in advertised:
            if item: capabilities.update((item.decode('ascii', 'replace') if isinstance(item, bytes) else str(item)).upper().split())
        if 'ID' in capabilities:
            stage = 'ID 客户端标识协商'
            imaplib.Commands.setdefault('ID', ('AUTH', 'SELECTED'))
            require_ok(client._simple_command('ID', '("name" "BensonMail" "version" "2.0" "vendor" "Benson")'), 'ID')
        if select_folder:
            stage = 'SELECT 只读打开邮件文件夹'
            require_ok(client.select(folder_name(value['mail_folder']), readonly=True), 'SELECT')
        return client
    except Exception as error:
        if client is not None:
            try: client.logout()
            except Exception: pass
        raise mail_error(error, value, secret, stage, config.get('ui_language', 'zh')) from None


def list_folders(config, secret):
    """Discover selectable IMAP folders while retaining the configured folder setting."""
    client = connect(config, secret, select_folder=False)
    try:
        status, rows = client.list()
        if status != 'OK':
            raise IMAP_ERROR(f'LIST: {status}')
        return parse_list_folders(rows)
    finally:
        try: client.logout()
        except Exception: pass
