"""Extract browser links from saved mail without loading remote resources."""
import re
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


class _LinksHTML(_ReadableHTML):
    def __init__(self):
        super().__init__()
        self.urls = []

    def handle_starttag(self, tag, attrs):
        super().handle_starttag(tag, attrs)
        href = dict(attrs).get('href')
        if not self.suppressed and tag in ('a', 'area') and href:
            self.urls.append('https:' + href if href.startswith('//') else href)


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


def email_links(message):
    parts = [(part.get('type') == 'text/html', part['text']) for part in message.get('bodies', [])
             if isinstance(part, dict) and isinstance(part.get('text'), str)]
    if isinstance(message.get('body'), str):
        parts.append((bool(re.search(r'<(?:a|area|html|body|div|p)\b[^>]*>', message['body'], re.I)), message['body']))
    found = {}
    for is_html, text in parts:
        if is_html:
            parser = _LinksHTML()
            parser.feed(text)
            parser.close()
            for value in parser.urls:
                if url := _browser_url(value):
                    found[url] = None
            text = ''.join(parser.parts)
        for _, _, url in url_matches(text):
            found[url] = None
    return list(found)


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
