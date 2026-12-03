"""Local CommonMark renderer with tables, no raw HTML or remote images."""
import re
import sys
from markdown_it import MarkdownIt
from markdown_it.common.utils import escapeHtml
from mail_links import convert_legacy_report_html, html_markdown, url_matches

def linked_text(text):
    fragments, offset = [], 0
    for start, end, url in url_matches(text):
        fragments.extend((escapeHtml(text[offset:start]), '<a href="' + escapeHtml(url) + '">',
                          escapeHtml(text[start:end]), '</a>'))
        offset = end
    fragments.append(escapeHtml(text[offset:]))
    return ''.join(fragments)


def render(text, mode='markdown'):
    if mode == 'plain':
        return '<div style="white-space:pre-wrap">' + linked_text(text) + '</div>'
    if mode == 'email-html':
        text = html_markdown(text)

    lines = convert_legacy_report_html(text).splitlines()
    if lines and lines[0].startswith('邮件编号：'):
        lines.pop(0)
        if lines and lines[0].startswith('邮箱标识：'):
            lines.pop(0)
    parser = MarkdownIt('commonmark', {'html': False}).enable('table').enable('strikethrough')
    parser.renderer.rules['image'] = lambda tokens, index, options, env: '<span>' + escapeHtml(tokens[index].content) + '</span>'
    def task_lists(state):
        for index, token in enumerate(state.tokens):
            if (index >= 2 and token.type == 'inline' and token.children
                    and state.tokens[index - 1].type == 'paragraph_open'
                    and state.tokens[index - 2].type == 'list_item_open'
                    and token.children[0].type == 'text'
                    and (match := re.match(r'^\[([ xX])\]\s+', token.children[0].content))):
                item = token.children[0]
                item.content = ('☐ ' if match[1] == ' ' else '☑ ') + item.content[match.end():]
    def link_text(state):
        for token in state.tokens:
            depth = 0
            for child in token.children or ():
                if child.type == 'link_open':
                    depth += 1
                elif child.type == 'link_close':
                    depth -= 1
                elif child.type == 'text' and depth == 0:
                    child.meta['linkify'] = True

    parser.core.ruler.after('inline', 'task_lists', task_lists)
    parser.core.ruler.after('task_lists', 'link_text', link_text)
    parser.renderer.rules['text'] = lambda tokens, index, options, env: (
        linked_text(tokens[index].content) if tokens[index].meta.get('linkify') else escapeHtml(tokens[index].content)
    )
    if re.search(r'^## (?:被屏蔽邮件原文|Blocked email original|Correo bloqueado: original)$', text, re.M):
        parser.renderer.rules['fence'] = lambda tokens, index, options, env: (
            '<pre><code>' + linked_text(tokens[index].content) + '</code></pre>')

    return parser.render('\n'.join(lines))

if __name__ == '__main__':
    print(render(sys.stdin.read()), end='')
