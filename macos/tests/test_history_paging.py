import json
from pathlib import Path
from tempfile import TemporaryDirectory
import unittest
from unittest.mock import patch
import sys

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "Runtime"))
import mail_chat as chat

class HistoryPagingTests(unittest.TestCase):
    def test_index_reuses_lf_and_crlf_histories_and_recovers_from_corruption(self):
        original = {
            'schema_version': 1, 'report': 'history', 'title': 'private title',
            'summary': 'private summary', 'summarized_count': 3,
            'messages': [
                {'role': 'user', 'content': f'你好 {i}',
                 'files': [{'name': 'fixture.txt', 'text': 'private attachment'}]}
                for i in range(4)
            ],
        }
        for newline in ('\n', '\r\n'):
            with self.subTest(newline=newline), TemporaryDirectory() as directory:
                path = Path(directory) / 'history.json'
                raw = json.dumps(original, ensure_ascii=False, indent=2).replace('\n', newline).encode()
                path.write_bytes(raw)

                expected = {**original, 'messages': original['messages'][-2:], 'message_count': 4}
                self.assertEqual(chat._history_page(path, 'history', 2), expected)
                index = path.with_suffix('.pages')
                indexed = json.loads(index.read_text())
                self.assertEqual(set(indexed), {'signature', 'array', 'offsets'})

                # Validate the warm path independently of the legacy JSON fallback.
                with patch.object(chat, '_load_history', side_effect=AssertionError('used full history')), \
                     patch.object(chat, '_validate_history', wraps=chat._validate_history) as validate:
                    self.assertEqual(chat._history_page(path, 'history', 2), expected)
                    self.assertEqual(len(validate.call_args.args[0]['messages']), 2)

                indexed['offsets'][-1] = indexed['offsets'][-2]
                index.write_text(json.dumps(indexed))
                self.assertEqual(chat._history_page(path, 'history', 2), expected)
                self.assertEqual(path.read_bytes(), raw)

                updated = {**original, 'messages': original['messages'] + [{'role': 'assistant', 'content': 'new reply'}]}
                chat._save_history(path, updated)
                self.assertEqual(chat._history_page(path, 'history', 1)['messages'], updated['messages'][-1:])
                self.assertEqual(chat._history_page(path, 'history', 0)['message_count'], 5)
                self.assertEqual(chat._load_history(path, 'history'), updated)

    def test_view_window_leaves_full_history_and_attachment_text_intact(self):
        messages = [
            {'role': 'assistant', 'content': 'First'},
            {'role': 'user', 'content': 'Read this', 'files': [{'name': 'document.txt', 'text': 'Private text'}]},
        ]
        state = {'messages': messages}
        view = chat._view(state, 1)
        self.assertEqual(view['message_count'], 2)
        self.assertEqual(view['messages'], [{'role': 'user', 'content': 'Read this', 'files': [{'name': 'document.txt'}]}])
        self.assertEqual(state['messages'][-1]['files'][0]['text'], 'Private text')
