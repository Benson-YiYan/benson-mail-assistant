"""Local CommonMark renderer with tables, no raw HTML or remote images."""
import re
import sys
from markdown_it import MarkdownIt
from markdown_it.common.utils import escapeHtml

def render(text):
    lines = text.splitlines()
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
    parser.core.ruler.after('inline', 'task_lists', task_lists)
    return parser.render('\n'.join(lines))

if __name__ == '__main__':
    print(render(sys.stdin.read()), end='')
