"""Extract browser links from saved mail without loading remote resources."""
import http.client
import re
from concurrent.futures import ThreadPoolExecutor
from html.parser import HTMLParser
from urllib.parse import quote, urlsplit

if __package__:
    from .mail_chat import _ReadableHTML
else:
    from mail_chat import _ReadableHTML


_URL = re.compile(r"""(?i)\b(?:https?://|www\.)[^\s<>"'，。；！？、]+""")


def _browser_url(value):
    value = value.strip()
    if value.lower().startswith('www.'):
        value = 'https://' + value
    try:
        parsed = urlsplit(value)
        if parsed.scheme in ('http', 'https') and parsed.hostname and not parsed.username and not parsed.password:
            if not any(char.isspace() or ord(char) < 32 or char == '\\' for char in value):
                return value
    except ValueError:
        pass
    return None


def url_matches(text):
    for match in _URL.finditer(text):
        value = match.group().rstrip('.,;!?]>')
        while value.endswith(')') and value.count(')') > value.count('('):
            value = value[:-1]
        if url := _browser_url(value):
            yield match.start(), match.start() + len(value), url


def _escape_markdown(text):
    return re.sub(r'([\\`*_[\]{}<>#|~!+\-=.&])', r'\\\1', text)


class _MailMarkdown(_ReadableHTML):
    def __init__(self):
        super().__init__()
        self.anchor = None

    def handle_starttag(self, tag, attrs):
        super().handle_starttag(tag, attrs)
        if self.suppressed or tag != 'a':
            return
        self._finish_anchor()
        href = dict(attrs).get('href') or ''
        if url := _browser_url('https:' + href if href.startswith('//') else href):
            self.anchor = (len(self.parts), url)

    def _finish_anchor(self):
        if self.anchor is None:
            return
        start, url = self.anchor
        label = ' '.join(''.join(self.parts[start:]).split()) or _escape_markdown(url)
        self.parts[start:] = ['[' + label + '](<' + quote(url, safe=":/?#[]@!$&'()*+,;=%") + '>)']
        self.anchor = None

    def handle_endtag(self, tag):
        super().handle_endtag(tag)
        if tag == 'a':
            self._finish_anchor()

    def handle_data(self, data):
        if not self.suppressed:
            self.parts.append(_escape_markdown(data))

    def close(self):
        super().close()
        self._finish_anchor()


def html_markdown(text):
    parser = _MailMarkdown()
    parser.feed(text)
    parser.close()
    return '\n'.join(line.strip() for line in ''.join(parser.parts).splitlines()).strip()


def body_markdown(message):
    parts = message.get('bodies', [])
    html = [html_markdown(part['text']) for part in parts
            if isinstance(part, dict) and part.get('type') == 'text/html' and isinstance(part.get('text'), str)]
    if any(html):
        return '\n\n'.join(filter(None, html))
    plain = [part['text'] for part in parts
             if isinstance(part, dict) and isinstance(part.get('text'), str) and part['text'].strip()]
    text = '\n\n'.join(plain) or (message.get('body') or '')
    return html_markdown(text) if re.search(r'<(?:a|area|html|body|div|p)\b[^>]*>', text, re.I) else text


class _EmailLinks(_ReadableHTML):
    def __init__(self):
        super().__init__()
        self.rows = []
        self.anchor = None
        self.part_offset = 0

    def flush_text(self):
        text = ''.join(self.parts[self.part_offset:])
        self.rows.extend(('', text[start:end], url) for start, end, url in url_matches(text))
        self.part_offset = len(self.parts)

    def handle_starttag(self, tag, attrs):
        super().handle_starttag(tag, attrs)
        href = dict(attrs).get('href')
        if self.suppressed or tag not in ('a', 'area') or not href:
            return
        if url := _browser_url('https:' + href if href.startswith('//') else href):
            self.handle_endtag('a')
            self.flush_text()
            self.anchor = (url, dict(attrs).get('alt') or '')
            if tag == 'area':
                self.handle_endtag('a')

    def handle_endtag(self, tag):
        super().handle_endtag(tag)
        if tag == 'a' and self.anchor:
            url, alt = self.anchor
            title = ' '.join(''.join(self.parts[self.part_offset:]).split()) or alt.strip()
            ordinary = _browser_url(title) == url
            self.rows.append(('' if ordinary else title, title if ordinary else url, url))
            self.part_offset = len(self.parts)
            self.anchor = None

    def close(self):
        super().close()
        self.handle_endtag('a')
        self.flush_text()


_MARKDOWN_LINK = re.compile(r'(?<!!)\[([^]\n]+)\]\(<?((?:https?://|www\.)[^\s<>()]+)>?\)', re.I)


def _text_links(text):
    offset = 0
    for match in _MARKDOWN_LINK.finditer(text):
        url = _browser_url(match[2])
        if not url:
            continue
        plain = text[offset:match.start()]
        yield from (('', plain[a:b], target) for a, b, target in url_matches(plain))
        yield match[1], match[2], url
        offset = match.end()
    text = text[offset:]
    yield from (('', text[a:b], url) for a, b, url in url_matches(text))


def _email_link_rows(message):
    parts = [(part.get('type') == 'text/html', part['text']) for part in message.get('bodies', [])
             if isinstance(part, dict) and isinstance(part.get('text'), str)]
    if isinstance(message.get('body'), str):
        body = message['body']
        parts.append((bool(re.search(r'<(?:a|area|html|body|div|p)\b[^>]*>', body, re.I)), body))
    return parts


def email_links(message):
    return list(dict.fromkeys(row['url'] for row in email_link_entries(message, lookup_titles=False)))


class _PageTitle(HTMLParser):
    def __init__(self):
        super().__init__()
        self.parts = []
        self.active = False
        self.done = False

    def handle_starttag(self, tag, attrs):
        if tag == 'title' and not self.done:
            self.active = True

    def handle_endtag(self, tag):
        if tag == 'title' and self.active:
            self.active = False
            self.done = True

    def handle_data(self, data):
        if self.active:
            self.parts.append(data)


def _site_title(host):
    if __package__:
        from .mail_agent_web import _fetch
    else:
        from mail_agent_web import _fetch
    # Request only the public HTTPS homepage, without email-specific paths or query data.
    try:
        _, mime, body = _fetch('https://' + host + '/', timeout=3, read_limit=65536)
        if mime.startswith(('text/html', 'application/xhtml+xml')):
            charset = re.search(r'charset\s*=\s*["\']?([a-zA-Z0-9_-]+)', mime)
            parser = _PageTitle()
            parser.feed(body.decode(charset[1] if charset else 'utf-8', errors='replace'))
            return ' '.join(''.join(parser.parts).split())[:250]
    except (OSError, ValueError, LookupError, http.client.HTTPException):
        pass
    return ''


def email_link_entries(message, *, lookup_titles=True):
    rows = {}
    for is_html, text in _email_link_rows(message):
        if is_html:
            parser = _EmailLinks()
            parser.feed(text)
            parser.close()
            links = parser.rows
        else:
            links = _text_links(text)
        for title, display, url in links:
            key = (url, title)
            rows.setdefault(key, {'title': title[:250], 'display': display, 'url': url})

    named_urls = {url for url, title in rows if title}
    entries = [row for (url, title), row in rows.items() if title or url not in named_urls]
    hosts = list(dict.fromkeys(urlsplit(row['url']).hostname for row in entries if not row['title']))[:8]
    titles = {}
    if lookup_titles and hosts:
        with ThreadPoolExecutor(max_workers=len(hosts)) as pool:
            titles.update(zip(hosts, pool.map(_site_title, hosts)))
    for row in entries:
        if not row['title']:
            host = urlsplit(row['url']).hostname
            row['title'] = titles.get(host) or host
    return entries


def convert_legacy_report_html(text):
    """Move old HTML body sections out of the report's literal text block."""
    if not re.search(r'^## (?:被屏蔽邮件原文|Blocked email original|Correo bloqueado: original)\r?$', text, re.M):
        return text
    fence = re.search(r'(?ms)^(?P<ticks>`{3,})text\r?\n(?P<body>.*?)^(?P=ticks)[ \t]*$', text)
    if not fence:
        return text
    converted = []

    def move(match):
        converted.append('**' + match[1] + '**\n\n' + html_markdown(match[2]))
        return ''

    body = re.sub(r'(?ms)^(正文|Body|Cuerpo) \(text/html\):\r?\n(.*?)(?=\r?\n\r?\n(?:正文|Body|Cuerpo) \(text/(?:plain|html)\):|\r?\n\r?\n(?:附件|Attachments|Adjuntos):|\Z)',
                  move, fence['body'])
    if not converted:
        return text
    return (text[:fence.start('body')] + body.rstrip() + '\n' + fence['ticks']
            + '\n\n' + '\n\n'.join(converted) + text[fence.end():])
