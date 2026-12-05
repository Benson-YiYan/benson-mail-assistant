import sys
from pathlib import Path
sys.path.insert(0,str(Path(__file__).resolve().parents[1]/'Runtime'))
import mail_agent_rules as rules
import json
import tempfile
import unittest
from pathlib import Path
from unittest.mock import patch

class RuleExecutionTests(unittest.TestCase):
    def test_attachment_rule_does_not_prevent_reply_and_no_duplicate_send(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            condition = dict(enabled=True, field='sender', comparison='equals', value='sender@example.com', remind=False)
            rows = [dict(condition, action='attachments', destination=directory),
                    dict(condition, action='reply', reply_mode='custom', reply_body='Thanks')]
            (root/'mail_agent_rules.json').write_text(json.dumps(rows))
            message = dict(mailbox_key='box', uidvalidity='1', uid='2', mailbox_account='me@example.com', sender='sender@example.com')
            raw = b'From: sender@example.com\r\nTo: me@example.com\r\nSubject: test\r\n\r\nhello'
            with patch.object(rules.chat, '_config', return_value={}), patch.object(rules, 'send') as send:
                for _ in range(2):
                    rules.apply(root, message, raw, lambda *a: None, lambda: None)
                self.assertEqual(send.call_count, 1)
            records=[json.loads(f.read_text()) for f in (root/'mail_agent_rules').glob('*.json')]
            self.assertEqual({r['action'] for r in records}, {'attachments','reply'})
            self.assertTrue(all(r['status']=='done' for r in records))

    def test_send_error_is_recorded_as_failure(self):
        with tempfile.TemporaryDirectory() as directory:
            root=Path(directory)
            row=dict(enabled=True, field='sender', comparison='equals', value='sender@example.com', remind=False, action='reply', reply_mode='custom', reply_body='Thanks')
            (root/'mail_agent_rules.json').write_text(json.dumps([row]))
            message=dict(mailbox_key='box',uidvalidity='1',uid='2',mailbox_account='me@example.com',sender='sender@example.com')
            with patch.object(rules.chat,'_config',return_value={}), patch.object(rules,'send',side_effect=RuntimeError('SMTP rejected [550]')):
                rules.apply(root,message,b'From: sender@example.com\r\n\r\nhello',lambda *a:None,lambda:None)
            record=json.loads(next((root/'mail_agent_rules').glob('*.json')).read_text())
            self.assertEqual(record['status'],'failed')
            self.assertIn('550',record['error'])
