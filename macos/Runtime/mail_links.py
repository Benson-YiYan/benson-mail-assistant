"""Extract browser links from saved mail without loading remote resources."""
import re
from urllib.parse import urlsplit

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
        for match in _URL.finditer(text):
            value = match.group().rstrip('.,;!?]>')
            while value.endswith(')') and value.count(')') > value.count('('):
                value = value[:-1]
            if url := _browser_url(value):
                found[url] = None
    return list(found)
