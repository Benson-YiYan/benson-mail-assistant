"""Gmail API mailbox adapter for the app's IMAP-shaped consumers."""
import base64
import datetime
import email
import email.policy
import email.parser
import json
import zlib
import re
import urllib.error
import urllib.parse
import urllib.request
import ssl
import http.client
import io

from oauth_client import _network_detail

API = 'https://gmail.googleapis.com/gmail/v1/users/me'


class GmailNetworkError(RuntimeError):
    """A network diagnostic containing no request or response data."""


class GmailAPIError(RuntimeError):
    def __init__(self, status, body=b''):
        self.status = self.code = int(status)
        self.reasons = ()
        self.api_status = ''
        try:
            error = json.loads(body)['error']
            def code(value):
                return value if isinstance(value, str) and re.fullmatch(r'[A-Za-z][A-Za-z0-9_\-.]{0,255}', value) else ''
            self.api_status = code(error.get('status'))
            reasons = []
            for name in ('details', 'errors'):
                entries = error.get(name)
                for entry in entries if isinstance(entries, list) else ():
                    reason = code(entry.get('reason')) if isinstance(entry, dict) else ''
                    if reason and reason not in reasons:
                        reasons.append(reason)
            self.reasons = tuple(reasons)
        except (ValueError, TypeError, KeyError, AttributeError):
            pass
        known = {'SERVICE_DISABLED', 'accessNotConfigured', 'insufficientPermissions',
                 'ACCESS_TOKEN_SCOPE_INSUFFICIENT'}
        self.reason = next((r for r in self.reasons if r in known), next(iter(self.reasons), ''))
        codes = tuple(dict.fromkeys(filter(None, (self.api_status, *self.reasons))))
        super().__init__(f'Gmail API HTTP {self.status}' + (f' ({", ".join(codes)})' if codes else ''))


def _request(token, path, params=None, *, method='GET', body=None, proxy=None, context=None):
    url = API + path
    if params:
        url += '?' + urllib.parse.urlencode(params)
    data = json.dumps(body).encode() if body is not None else None
    request = urllib.request.Request(url, data=data, method=method, headers={
        'Authorization': 'Bearer ' + token,
        'Accept': 'application/json',
        **({'Content-Type': 'application/json'} if data is not None else {}),
    })
    try:
        context = context or ssl.create_default_context()
        if proxy:
            from mailbox_config import proxy_socket
            parsed = urllib.parse.urlsplit(url)
            sock = proxy_socket(proxy, parsed.hostname, parsed.port or 443, timeout=30)
            with context.wrap_socket(sock, server_hostname=parsed.hostname) as secured:
                secured.settimeout(30)
                target = parsed.path + (('?' + parsed.query) if parsed.query else '')
                secured.sendall(request.method.encode('ascii') + b' ' + target.encode('ascii') + b' HTTP/1.1\r\n')
                headers = dict(request.header_items())
                headers['Host'] = parsed.hostname
                if data is not None: headers['Content-Length'] = str(len(data))
                for key, value in headers.items(): secured.sendall(f'{key}: {value}\r\n'.encode('latin-1'))
                secured.sendall(b'\r\n')
                if data is not None: secured.sendall(data)
                response = http.client.HTTPResponse(secured)
                response.begin()
                raw = response.read(4 * 1024 * 1024 + 1)
            if response.status >= 400:
                raise GmailAPIError(response.status, raw[:65536])
            return json.loads(raw)
        else:
            opener = urllib.request.build_opener(urllib.request.HTTPSHandler(context=context))
            response_context = opener.open(request, timeout=30)
        with response_context as response:
            return json.load(response)
    except urllib.error.HTTPError as error:
        with error:
            raise GmailAPIError(error.code, error.read(65536)) from None
    except (urllib.error.URLError, TimeoutError, OSError, http.client.HTTPException) as error:
        raise GmailNetworkError('Gmail API network request failed ' + _network_detail(error)) from None


def _decode(data):
    if not data:
        return b''
    return base64.urlsafe_b64decode(data + '=' * ((4 - len(data) % 4) % 4))


def _headers(payload):
    return {str(item.get('name', '')).lower(): str(item.get('value', ''))
            for item in payload.get('headers', []) if isinstance(item, dict)}


def _walk(payload):
    yield payload
    for child in payload.get('parts', []) or []:
        yield from _walk(child)


def _raw_message(item):
    return _decode(item.get('raw'))


class _BytesSocket:
    def __init__(self, value): self._stream = io.BytesIO(value)
    def makefile(self, *args, **kwargs): return self._stream


class GmailMailbox:
    """Read-only IMAP-shaped monitoring and explicitly confirmed mailbox actions."""
    def __init__(self, token, folder='INBOX', proxy=None, context=None):
        self.token = token
        self.proxy = proxy
        self.context = context or ssl.create_default_context()
        self.folder = folder
        self.selected = None
        self._ids = {}
        self._validity = None

    def verify(self):
        _request(self.token, '/profile', proxy=self.proxy, context=self.context)

    def verify_messages(self):
        _request(self.token, '/messages', {'labelIds': [self.selected], 'maxResults': 1},
                 proxy=self.proxy, context=self.context)

    def list(self):
        labels = _request(self.token, '/labels', proxy=self.proxy, context=self.context).get('labels', [])
        rows = []
        for label in labels:
            name = label.get('name', '')
            if not name:
                continue
            # Mark labels that can be selected as folders.
            rows.append((b'() "/" "' + name.replace('"', '\\"').encode('utf-8') + b'"', b''))
        return 'OK', rows

    def select(self, folder='INBOX', readonly=True):
        if not readonly:
            raise ValueError('Gmail mailbox must be opened read-only.')
        labels = _request(self.token, '/labels', proxy=self.proxy, context=self.context).get('labels', [])
        label = next((x for x in labels if x.get('name') == folder or x.get('id') == folder), None)
        if not label:
            return 'NO', [b'Unknown Gmail label']
        self.selected = label['id']
        self._validity = str(zlib.crc32(self.selected.encode('utf-8')) & 0x7fffffff or 1)
        return 'OK', [b'0']

    def response(self, name):
        if name.upper() == 'UIDVALIDITY':
            return name, [self._validity.encode() if self._validity else b'1']
        return name, [None]

    def uid(self, command, *args):
        command = command.lower()
        if command == 'search':
            if not self.selected:
                raise ValueError('Select a Gmail label before searching messages.')
            query = ''
            if len(args) >= 2 and str(args[1]).upper() == 'SINCE':
                since = datetime.datetime.strptime(args[2], '%d-%b-%Y').date()
                query += ' after:' + since.isoformat()
            if len(args) >= 4 and str(args[3]).upper() == 'BEFORE':
                before = datetime.datetime.strptime(args[4], '%d-%b-%Y').date()
                query += ' before:' + before.isoformat()
            ids, page = [], None
            while True:
                params = {'labelIds': [self.selected], 'maxResults': 500}
                if query:
                    params['q'] = query.strip()
                if page:
                    params['pageToken'] = page
                data = _request(self.token, '/messages', params, proxy=self.proxy, context=self.context)
                ids.extend(item['id'] for item in data.get('messages', []))
                page = data.get('nextPageToken')
                if not page:
                    break
            # Gmail API message IDs are stable hexadecimal identifiers. Map
            # them to stable numeric UIDs so progress survives list reordering.
            self._ids = {str(int(value, 16)): value for value in ids if re.fullmatch(r'[0-9a-fA-F]+', value)}
            return 'OK', [' '.join(self._ids).encode()]
        if command == 'fetch':
            sequence = str(args[0])
            fields = str(args[1]) if len(args) > 1 else ''
            header_only = 'HEADER.FIELDS' in fields.upper()
            requested = []
            for part in sequence.split(','):
                if ':' in part:
                    start, end = part.split(':', 1)
                    requested.extend(str(i) for i in range(int(start), int(end) + 1))
                else:
                    requested.append(part)
            rows = []
            for uid in requested:
                message_id = self._ids.get(uid)
                if not message_id:
                    continue
                params = {'format': 'metadata', 'metadataHeaders': [
                    'Subject', 'From', 'Date', 'X-Spam-Flag', 'X-Spam-Status', 'X-Junk-Status']}
                if not header_only:
                    params = {'format': 'raw'}
                item = _request(self.token, '/messages/' + urllib.parse.quote(message_id), params,
                                proxy=self.proxy, context=self.context)
                raw = _raw_message(item)
                parsed = email.parser.BytesParser(policy=email.policy.default).parsebytes(raw) if raw else None
                hdr = ({key.lower(): str(parsed.get(key, '')) for key in
                        ('Subject', 'From', 'Date', 'X-Spam-Flag', 'X-Spam-Status', 'X-Junk-Status')}
                       if parsed is not None else _headers(item.get('payload', {})))
                internal = datetime.datetime.fromtimestamp(int(item.get('internalDate', 0)) / 1000, datetime.timezone.utc)
                flags = [b'\\Seen'] if 'UNREAD' not in item.get('labelIds', []) else []
                meta = (f'{uid} UID {uid} FLAGS ('.encode() + b' '.join(flags) + b') INTERNALDATE "' +
                        internal.strftime('%d-%b-%Y %H:%M:%S %z').encode() + b'"')
                if header_only:
                    header = email.message.EmailMessage(policy=email.policy.default)
                    for key in ('subject', 'from', 'date', 'x-spam-flag', 'x-spam-status', 'x-junk-status'):
                        if hdr.get(key):
                            header[key] = hdr[key]
                    rows.append((meta, header.as_bytes()))
                elif 'BODY.PEEK[]' in fields.upper() or 'RFC822' in fields.upper():
                    rows.append((meta, raw))
                else:
                    rows.append((meta, b''))
            return 'OK', rows
        return 'BAD', [b'Unsupported read-only Gmail operation']

    def trash(self, uid):
        """Move one user-confirmed message to Trash if the saved token permits it."""
        if not str(uid).isdigit() or int(uid) <= 0:
            raise ValueError('Invalid original Gmail message identity.')
        path = '/messages/' + format(int(uid), 'x') + '/trash'
        try:
            _request(self.token, path, method='POST', proxy=self.proxy, context=self.context)
        except RuntimeError as error:
            if getattr(error, 'status', None) == 403 or '(HTTP 403)' in str(error):
                raise ValueError('This Gmail connection lacks permission to move messages to Trash.') from error
            raise

    def logout(self):
        return 'OK', [b'LOGOUT completed']


def send_message(token, account, recipient, subject, body, proxy=None, context=None, attachments=(), message=None):
    if message is None:
        message = email.message.EmailMessage()
        message['From'] = account
        message['To'] = recipient
        message['Subject'] = subject
        message['Auto-Submitted'] = 'auto-generated'
        message.set_content(body)
        for filename, content in attachments:
            message.add_attachment(content, maintype='application', subtype='octet-stream', filename=filename)
    encoded = base64.urlsafe_b64encode(message.as_bytes()).decode().rstrip('=')
    return _request(token, '/messages/send', method='POST', body={'raw': encoded}, proxy=proxy, context=context)
