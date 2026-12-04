import sys
from pathlib import Path
import unittest
sys.path.insert(0,str(Path(__file__).resolve().parents[1]/'Runtime'))
from markdown_render import render

class MarkdownRenderingTests(unittest.TestCase):
    def test_commonmark_blocks_and_inline_literals(self):
        html=render('## Heading\n\n3. First\n   - Nested **bold**\n4. Second\n\n`**literal**`\n\n| A | B |\n| --- | --- |\n| C | D |\n\n```text\n**code**\n```')
        self.assertIn('<h2>Heading</h2>',html)
        self.assertIn('<ol start="3">',html)
        self.assertIn('<ul>\n<li>Nested <strong>bold</strong></li>',html)
        self.assertIn('<code>**literal**</code>',html)
        self.assertIn('<td>C</td>',html)
        self.assertIn('<pre><code class="language-text">**code**',html)

    def test_untrusted_html_links_and_images_remain_inert(self):
        html=render('<script>alert(1)</script>\n\n![remote](https://example.invalid/track)\n\n[bad](javascript:alert(1))\n\n[good](https://example.invalid)')
        self.assertNotIn('<script',html)
        self.assertNotIn('<img',html)
        self.assertNotIn('href="javascript:',html)
        self.assertIn('&lt;script&gt;',html)
        self.assertIn('href="https://example.invalid"',html)

    def test_links_in_plain_text_chat_and_original_reports(self):
        self.assertIn('<a href="https://example.org">https://example.org</a>.', render('https://example.org.', 'plain'))
        chat = render('[https://label.example](https://destination.example) and https://bare.example.')
        self.assertEqual(chat.count('<a '), 2)
        self.assertIn('href="https://destination.example">https://label.example</a>', chat)

        original = '<p>Visit <a href="https://destination.example?a=1&amp;b=2">Example</a></p>'
        expected = 'href="https://destination.example?a=1&amp;b=2">Example</a>'
        self.assertIn(expected, render(original, 'email-html'))
        legacy = '## Blocked email original\n\n```text\nBody (text/html):\n' + original + '\n```\n'
        self.assertIn(expected, render(legacy))


    def test_worker_batch_preserves_message_order_unicode_and_markdown(self):
        import json
        import subprocess
        texts = ["## 第一封\n\n**合同** [链接](https://example.org)",
                 "", "| A | B |\n|---|---|\n|一|二|", "<script>alert(1)</script>"]
        result = subprocess.run(
            [sys.executable, str(Path(__file__).resolve().parents[1] / "Runtime" / "worker_main.py"),
             "--render-markdown-batch"],
            input=json.dumps(texts), text=True, capture_output=True, check=True, timeout=10)
        self.assertEqual(json.loads(result.stdout), [render(text) for text in texts])
