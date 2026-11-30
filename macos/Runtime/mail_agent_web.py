"""Explicit public web references for MailAgent. No browser cookies or local URLs."""
import http.client
import ipaddress
import json
import os
import socket
import ssl
from html.parser import HTMLParser
from urllib.parse import urlencode, urljoin, urlsplit


class PageText(HTMLParser):
    hidden = {'script', 'style', 'noscript', 'template', 'svg'}

    def __init__(self):
        super().__init__()
        self.parts = []
        self.skip = []

    def handle_starttag(self, tag, attrs):
        if tag in self.hidden:
            self.skip.append(tag)

    def handle_endtag(self, tag):
        if self.skip and self.skip[-1] == tag:
            self.skip.pop()

    def handle_data(self, data):
        if not self.skip and (text := ' '.join(data.split())):
            self.parts.append(text)


def _fetch(url, headers=None):
    for _ in range(4):
        if len(url) > 2048 or any(ord(c) <= 32 or ord(c) == 127 or c == '\\' for c in url):
            raise ValueError('Invalid public HTTPS URL.')
        target = urlsplit(url)
        if (target.scheme != 'https' or not target.hostname or target.username is not None
                or target.password is not None or target.port not in (None, 443)):
            raise ValueError('Only public HTTPS pages on port 443 are supported.')
        host = target.hostname.encode('idna').decode('ascii')
        records = socket.getaddrinfo(host, 443, type=socket.SOCK_STREAM)
        addresses = [ipaddress.ip_address(entry[4][0]) for entry in records]
        if not addresses or any(not ip.is_global or ip.is_multicast or ip.is_reserved for ip in addresses):
            raise ValueError('This address is not a public web page.')
        # Connect to one validated address; keep hostname verification and SNI.
        conn = http.client.HTTPSConnection(host, timeout=8, context=ssl.create_default_context())
        conn._create_connection = lambda address, timeout, source_address: socket.create_connection(
            (str(addresses[0]), 443), timeout, source_address)
        try:
            path = target.path or '/'
            if target.query:
                path += '?' + target.query
            conn.request('GET', path, headers={'User-Agent': 'MailAgent/1.0', **(headers or {})})
            response = conn.getresponse()
            if response.status in (301, 302, 303, 307, 308) and not headers and response.getheader('Location'):
                url = urljoin(url, response.getheader('Location'))
                continue
            if response.status != 200:
                raise ValueError(f'Web request failed (HTTP {response.status}).')
            return url, response.getheader('Content-Type', '').lower(), response.read(524288)
        finally:
            conn.close()
    raise ValueError('Too many web redirects.')


def reference(text):
    words = text.strip().split(maxsplit=1)
    if not words or words[0].lower() not in ('/搜索', '/search', '/网页', '/read'):
        return None
    if len(words) != 2:
        raise ValueError('Add a search query or a public HTTPS URL after the command.')
    command, value = words[0].lower(), words[1]
    try:
        if command in ('/搜索', '/search'):
            token = os.environ.get('BRAVE_SEARCH_API_KEY', '').strip()
            if not token:
                raise ValueError('Set BRAVE_SEARCH_API_KEY to enable web search.')
            if len(value) > 600 or len(value.split()) > 75:
                raise ValueError('Search query is too long.')
            _, _, body = _fetch('https://api.search.brave.com/res/v1/web/search?' + urlencode({'q': value, 'count': 5}),
                                {'X-Subscription-Token': token, 'Accept': 'application/json'})
            rows = json.loads(body).get('web', {}).get('results', [])
            return {'search_results': [{key: str(row.get(key, ''))[:700] for key in ('title', 'url', 'description')}
                                       for row in rows[:5]]}
        url, content_type, body = _fetch(value)
        if not content_type.startswith(('text/html', 'text/plain', 'application/xhtml+xml')):
            raise ValueError('Only public HTML and plain-text pages are supported.')
        text = body.decode('utf-8', errors='replace')
        if not content_type.startswith('text/plain'):
            parser = PageText()
            parser.feed(text)
            text = '\n'.join(parser.parts)
        return {'url': url, 'text': text.strip()[:12000]}
    except (OSError, http.client.HTTPException, UnicodeError, json.JSONDecodeError):
        raise ValueError('Could not load web results. Check the network or try a different public page.') from None
