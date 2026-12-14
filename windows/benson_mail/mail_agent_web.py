"""Explicit public web references for MailAgent. No browser cookies or local URLs."""
import http.client
import ipaddress
import json
import os
import re
import socket
import ssl
from html.parser import HTMLParser
from urllib.parse import parse_qs, urlencode, urljoin, urlsplit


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


def _fetch(url, headers=None, *, timeout=8, read_limit=524288):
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
        import truststore
        context = truststore.SSLContext(ssl.PROTOCOL_TLS_CLIENT)
        conn = http.client.HTTPSConnection(host, timeout=timeout, context=context)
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
                error = ValueError('The public web server rejected the request.')
                error.http_status = response.status
                raise error
            return url, response.getheader('Content-Type', '').lower(), response.read(read_limit)
        finally:
            conn.close()
    raise ValueError('Too many web redirects.')


class SearchLinks(HTMLParser):
    def __init__(self):
        super().__init__()
        self.rows = []
        self.current = None

    def handle_starttag(self, tag, attrs):
        attrs = dict(attrs)
        if tag == 'a' and {'result__a', 'result-link'}.intersection(attrs.get('class', '').split()):
            link = urljoin('https://lite.duckduckgo.com/', attrs.get('href', ''))
            target = urlsplit(link)
            if target.hostname in ('duckduckgo.com', 'html.duckduckgo.com', 'lite.duckduckgo.com') and target.path == '/l/':
                link = parse_qs(target.query).get('uddg', [''])[0]
            if link.startswith('https://'):
                self.current = {'url': link, 'title': ''}

    def handle_data(self, data):
        if self.current:
            self.current['title'] += data

    def handle_endtag(self, tag):
        if tag == 'a' and self.current:
            self.rows.append(self.current)
            self.current = None


def reference(text, config, request, plan):
    """Only the latest typed message is visible to the web planner."""
    if config.get('mail_agent_auto_web', True) is not True or not text.strip():
        return None
    read = request.get('web_read', True) is True
    search = request.get('web_search', True) is True
    urls = [u.rstrip('.,;!?，。；！？') for u in re.findall(r'https://[^\s<>"“”()\[\]，。；！？]+', text)][:2] if read else []
    if not urls and not search:
        return None
    result = {}
    def read_page(url):
        try:
            final, kind, body = _fetch(url)
            if not kind.startswith(('text/html', 'text/plain', 'application/xhtml+xml')):
                raise ValueError('Only public HTML and plain text pages are supported.')
            content = body.decode('utf-8', errors='replace')
            if not kind.startswith('text/plain'):
                parser = PageText()
                parser.feed(content)
                content = '\n'.join(parser.parts)
            result.setdefault('pages', []).append({'url': final, 'text': content.strip()[:9000]})
        except (OSError, ValueError, http.client.HTTPException) as error:
            if __package__:
                from .cli_diagnostics import describe_error
            else:
                from cli_diagnostics import describe_error
            result.setdefault('errors', []).append('A requested public page could not be read. ' + describe_error(error, 'web_read', include_detail=False))
    for url in urls:
        read_page(url)
    if search:
        try:
            query = plan(text)
            if isinstance(query, str) and query.strip() and len(query) <= 240 and '@' not in query and '://' not in query:
                token = os.environ.get('BRAVE_SEARCH_API_KEY', '').strip()
                if token:
                    _, _, body = _fetch('https://api.search.brave.com/res/v1/web/search?' + urlencode({'q': query, 'count': 5}),
                                        {'X-Subscription-Token': token, 'Accept': 'application/json'})
                    rows = json.loads(body).get('web', {}).get('results', [])
                else:
                    _, _, body = _fetch('https://lite.duckduckgo.com/lite/?' + urlencode({'q': query}))
                    parser = SearchLinks()
                    parser.feed(body.decode('utf-8', errors='replace'))
                    rows = parser.rows
                result['search_query'] = query.strip()
                result['search_results'] = [{key: str(row.get(key, ''))[:700] for key in ('title', 'url', 'description')}
                                            for row in rows[:5] if str(row.get('url', '')).startswith('https://')]
                if read and not urls and result['search_results']:
                    read_page(result['search_results'][0]['url'])
                if not result['search_results']:
                    result.setdefault('errors', []).append('No usable search results were returned.')
        except (OSError, ValueError, RuntimeError, http.client.HTTPException) as error:
            if __package__:
                from .cli_diagnostics import describe_error
            else:
                from cli_diagnostics import describe_error
            result.setdefault('errors', []).append('Public search was unavailable. ' + describe_error(error, 'web_search', include_detail=False))
    return result or None
