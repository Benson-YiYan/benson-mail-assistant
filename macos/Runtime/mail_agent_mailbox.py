"""Read-only mailbox discovery scoped to the accounts selected for this turn."""
from datetime import date
from email import policy
from email.parser import BytesParser
from imaplib import IMAP4
import json
import re
from urllib.parse import quote

if __package__:
    from .gmail_api import GmailMailbox, _request as gmail_request, _decode
    from .mailbox_config import connect, folder_name, require_ok, parse_list_folders
else:
    from gmail_api import GmailMailbox, _request as gmail_request, _decode
    from mailbox_config import connect, folder_name, require_ok, selectable_folders

PAGE = 10
STEPS = 10
RAW_LIMIT = 512 * 1024
MONTHS = ('Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec')
FIELDS = ('subject', 'from', 'to', 'date')
_HEADER_PEEK = '(UID BODY.PEEK[HEADER.FIELDS (SUBJECT FROM TO DATE)])'


def _date(value):
    if not isinstance(value, str) or not re.fullmatch(r'\d{4}-\d{2}-\d{2}', value):
        raise ValueError('Use YYYY-MM-DD for mail search dates.')
    return date.fromisoformat(value)


def _imap_date(value):
    return f'{value.day}-{MONTHS[value.month - 1]}-{value.year}'


def _short(value, maximum=300):
    return str(value or '').strip()[:maximum]


def _mail_text(raw, truncated):
    msg = BytesParser(policy=policy.default).parsebytes(raw)
    part = msg.get_body(preferencelist=('plain', 'html'))
    text = ''
    if part is not None:
        try:
            text = part.get_content(errors='replace')
        except (TypeError, LookupError):
            payload = part.get_payload(decode=True)
            text = payload.decode('utf-8', 'replace') if isinstance(payload, bytes) else ''
        if part.get_content_type() == 'text/html':
            if __package__:
                from .mail_agent_web import PageText
            else:
                from mail_agent_web import PageText
            parser = PageText()
            parser.feed(text)
            text = ' '.join(parser.parts)
    return {**{field: _short(msg.get(field)) for field in FIELDS},
            'body': text.strip()[:4500], 'body_truncated': truncated or len(text.strip()) > 4500,
            'attachment_names': [_short(part.get_filename()) for part in msg.walk() if part.get_filename()][:20]}


def _headers(rows):
    result = {}
    for row in rows or []:
        if not isinstance(row, tuple) or not all(isinstance(item, bytes) for item in row[:2]) or len(row) < 2:
            continue
        match = re.search(rb'\bUID (\d+)\b', row[0], re.I)
        if match:
            msg = BytesParser(policy=policy.default).parsebytes(row[1], headersonly=True)
            result[match[1].decode('ascii')] = {field: _short(msg.get(field)) for field in FIELDS}
    return result


class MailboxReader:
    def __init__(self, open_account):
        self.open_account = open_account
        self.clients = {}
        self.folders = {}
        self.pages = {}
        self.messages = {}

    def connect(self, account):
        if account not in self.clients:
            self.clients[account] = self.open_account(account)
        return self.clients[account]

    def close(self):
        for client in self.clients.values():
            try:
                client.logout()
            except Exception:
                pass

    @staticmethod
    def gmail(client, path, params):
        return gmail_request(client.token, path, params, proxy=client.proxy, context=client.context)

    def folder_names(self, account, client):
        if account not in self.folders:
            if isinstance(client, GmailMailbox):
                names = [row['id'] for row in self.gmail(client, '/labels', {}).get('labels', []) if row.get('id')]
            elif __package__:
                names = [row['name'] for row in parse_list_folders(require_ok(client.list(), 'LIST'))]
            else:
                names = selectable_folders(client)
            self.folders[account] = names
        return self.folders[account]

    def select(self, account, client, folder):
        require_ok(client.select(folder_name(folder), readonly=True), 'EXAMINE')
        validity = (client.response('UIDVALIDITY')[1] or [None])[0]
        if not isinstance(validity, bytes) or not validity.isdigit():
            raise ValueError('The server did not provide a stable folder identifier.')
        return validity

    def execute(self, step, accounts):
        op = step.get('op')
        if op == 'read':
            account, folder, uid, validity = self.messages[step.get('message')]
            client = self.connect(account)
            if isinstance(client, GmailMailbox):
                size = self.gmail(client, '/messages/' + quote(uid, safe=''), {'format': 'metadata', 'fields': 'sizeEstimate'}).get('sizeEstimate')
                if not isinstance(size, int) or size > RAW_LIMIT:
                    return {'status': 'body_too_large_or_size_unknown'}
                raw = _decode(self.gmail(client, '/messages/' + quote(uid, safe=''), {'format': 'raw', 'fields': 'raw'}).get('raw'))
            else:
                if self.select(account, client, folder) != validity:
                    return {'status': 'folder_changed'}
                rows = require_ok(client.uid('fetch', uid, f'(UID BODY.PEEK[]<0.{RAW_LIMIT + 1}>)'), 'FETCH')
                raw = next((row[1] for row in rows if isinstance(row, tuple) and len(row) > 1
                            and isinstance(row[1], bytes) and re.search(rb'\bUID ' + uid.encode() + rb'\b', row[0])), b'')
            if not raw:
                return {'status': 'message_unavailable'}
            return {'status': 'ok', 'account': account, 'folder': folder, 'mail': _mail_text(raw[:RAW_LIMIT], len(raw) > RAW_LIMIT)}
        if op == 'page':
            account, folder, query, since, before, cursor, pending_folders = self.pages[step.get('cursor')]
            if not cursor and pending_folders:
                folder, *pending_folders = pending_folders
        elif op in ('folders', 'search'):
            account = step.get('account')
            if account not in accounts:
                return {'status': 'account_not_selected'}
            folder = step.get('folder', '')
            query = step.get('text', '')
            if not isinstance(folder, str) or not isinstance(query, str) or len(query) > 300 or any(ord(c) < 32 for c in query):
                return {'status': 'invalid_search'}
            since = _date(step['since']) if step.get('since') else None
            before = _date(step['before']) if step.get('before') else None
            cursor = None
            pending_folders = []
        else:
            return {'status': 'unsupported_read_operation'}
        client = self.connect(account)
        if op == 'folders':
            names = self.folder_names(account, client)
            offset = step.get('offset', 0)
            if type(offset) is not int or offset < 0:
                return {'status': 'invalid_offset'}
            return {'status': 'ok', 'account': account, 'folders': names[offset:offset + 40],
                    'next_offset': offset + 40 if offset + 40 < len(names) else None}
        if folder and folder not in self.folder_names(account, client):
            return {'status': 'unknown_folder'}
        if isinstance(client, GmailMailbox):
            params = {'maxResults': PAGE, 'includeSpamTrash': 'true'}
            terms = [query, 'after:' + since.isoformat() if since else '', 'before:' + before.isoformat() if before else '']
            if folder:
                params['labelIds'] = folder
            if any(terms):
                params['q'] = ' '.join(s for s in terms if s)
            if cursor:
                params['pageToken'] = cursor
            data = self.gmail(client, '/messages', params)
            ids = [row['id'] for row in data.get('messages', []) if re.fullmatch(r'[0-9a-fA-F]+', row.get('id', ''))][:PAGE]
            index = {}
            for uid in ids:
                try:
                    item = self.gmail(client, '/messages/' + quote(uid, safe=''), {'format': 'metadata', 'fields': 'payload(headers)'})
                    index[uid] = {row['name'].casefold(): _short(row.get('value')) for row in item.get('payload', {}).get('headers', [])
                                  if row.get('name', '').casefold() in FIELDS}
                except (OSError, ValueError, RuntimeError):
                    index[uid] = {'headers_unavailable': True}
            next_cursor = data.get('nextPageToken')
            validity = None
        else:
            if not folder:
                names = self.folder_names(account, client)
                if not names:
                    return {'status': 'no_selectable_folders'}
                folder, *pending_folders = sorted(names, key=lambda name: (name.upper() != 'INBOX', name.casefold()))
            try:
                validity = self.select(account, client, folder)
            except (IMAP4.error, OSError, RuntimeError, ValueError):
                return self.search_result(account, folder, query, since, before, pending_folders, None, [],
                                          status='folder_read_failed')
            if cursor:
                remaining, expected = cursor
                if expected != validity:
                    return {'status': 'folder_changed'}
            else:
                criteria = []
                if since:
                    criteria.extend(('SINCE', _imap_date(since)))
                if before:
                    criteria.extend(('BEFORE', _imap_date(before)))
                charset = None
                if query:
                    criteria.append('TEXT')
                    client.literal = query.encode('utf-8')
                    if not query.isascii() and not getattr(client, 'utf8_enabled', False):
                        charset = 'UTF-8'
                args = (('CHARSET', charset) if charset else ()) + tuple(criteria or ['ALL'])
                try:
                    rows = require_ok(client.uid('search', *args), 'SEARCH')
                except (IMAP4.error, OSError, RuntimeError, ValueError):
                    return self.search_result(account, folder, query, since, before, pending_folders, None, [],
                                              status='folder_search_failed')
                remaining = sorted(set((rows[0] or b'').split()), key=lambda token: int(token) if token.isdigit() else -1, reverse=True)
                remaining = [uid.decode('ascii') for uid in remaining if uid.isdigit()]
            ids = remaining[:PAGE]
            next_cursor = (remaining[PAGE:], validity) if len(remaining) > PAGE else None
            index = _headers(require_ok(client.uid('fetch', ','.join(ids), _HEADER_PEEK), 'FETCH')) if ids else {}
        matches = []
        for uid in ids:
            ident = f'm{len(self.messages) + 1}'
            self.messages[ident] = account, folder, uid, validity
            matches.append({'message': ident, **index.get(uid, {'headers_unavailable': True})})
        return self.search_result(account, folder, query, since, before, pending_folders, next_cursor, matches)

    def search_result(self, account, folder, query, since, before, pending_folders, next_cursor, matches, status='ok'):
        next_page = None
        if next_cursor or pending_folders:
            next_page = f'p{len(self.pages) + 1}'
            self.pages[next_page] = account, folder, query, since, before, next_cursor, pending_folders
        return {'status': status, 'account': account, 'folder': folder or 'entire Gmail account', 'matches': matches,
                'other_folders_pending': len(pending_folders), 'next_page': next_page}


def gather(question, accounts, history, open_account, plan, mail_targets=None):
    """Expose only small pages as reference, with explicit incomplete coverage."""
    reader = MailboxReader(open_account)
    results = []
    exhausted = False
    try:
        for _ in range(STEPS):
            try:
                step = plan(question, accounts, history, results)
            except (OSError, RuntimeError, ValueError, TypeError):
                return {'status': 'planner_unavailable', 'results': results}
            if not isinstance(step, dict) or step.get('op') in ('done', None):
                break
            try:
                result = reader.execute(step, accounts)
            except (KeyError, TypeError, ValueError):
                result = {'status': 'invalid_mail_reference_or_search'}
            except Exception:
                # Raw connection/IMAP exceptions can contain sensitive fields.
                result = {'status': 'provider_read_failed'}
            results.append({'op': step.get('op'), 'result': result})
            if mail_targets is not None:
                for match in result.get('matches', []):
                    ident = match['message']
                    account, folder, uid, validity = reader.messages[ident]
                    mail_targets[ident] = {'mailbox': account, 'folder': folder or '',
                                           'uid': uid if validity else str(int(uid, 16)),
                                           'validity': validity or '',
                                           'subject': match.get('subject', ''), 'sender': match.get('from', '')}
            if sum(len(json.dumps(item, ensure_ascii=False)) for item in results) >= 14000:
                exhausted = True
                break
        else:
            exhausted = True
    finally:
        reader.close()
    return {'status': 'limited' if exhausted else ('available' if results else 'not_requested'), 'results': results}
