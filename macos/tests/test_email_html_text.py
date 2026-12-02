import unittest
from pathlib import Path
import sys

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "Runtime"))
from mail_chat import readable_body


class EmailHTMLTextTests(unittest.TestCase):
    def test_html_is_rendered_as_readable_text(self):
        message = {'bodies': [{
            'type': 'text/html',
            'text': '<html><style>.x{display:none}</style><body><p>你好 <strong>Benson</strong>。</p>'
                    '<p>合同 &amp; 发票</p><script>alert(1)</script></body></html>',
        }]}
        self.assertEqual(readable_body(message), '你好 Benson。\n\n合同 & 发票')

    def test_plain_text_is_preferred_without_duplication(self):
        message = {'bodies': [
            {'type': 'text/plain', 'text': 'Plain body'},
            {'type': 'text/html', 'text': '<p>HTML fallback</p>'},
        ]}
        self.assertEqual(readable_body(message), 'Plain body')
