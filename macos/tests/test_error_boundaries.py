"""Exercise actionable user-facing error facts without exposing server text."""
import json
from pathlib import Path
import smtplib
import sys
import tempfile
import unittest
from unittest.mock import Mock, patch

WINDOWS = Path(__file__).resolve().parents[1].name == 'windows'
if WINDOWS:
    sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
    from benson_mail import assistant_tools as tools, cli_diagnostics, mail_check_diagnostics
else:
    sys.path.insert(0, str(Path(__file__).resolve().parents[1] / 'Runtime'))
    import assistant_tools as tools, cli_diagnostics, mail_check_diagnostics


class ErrorBoundaryTests(unittest.TestCase):
    def test_http_exception_numeric_code_is_not_lost(self):
        from urllib.error import HTTPError
        error = HTTPError('https://example.invalid', 503, 'unavailable', {}, None)
        try: detail = cli_diagnostics.describe_error(error, 'api')
        finally: error.close()
        self.assertIn('HTTP=503', detail)

    def test_smtp_recipient_numeric_codes_do_not_expose_addresses(self):
        detail = cli_diagnostics.describe_error(smtplib.SMTPRecipientsRefused({'private@example.invalid': (551, b'private response')}), 'reply_send')
        self.assertIn('SMTP=551', detail)
        self.assertNotIn('private', detail)

    def test_cli_codes_survive_check_summary_and_saved_diagnostic(self):
        error = cli_diagnostics.codex_failure(1, 'HTTP 429 quota exceeded')
        facts = mail_check_diagnostics.check_facts(error, 'ai_analysis')
        self.assertEqual(facts['source_code'], 'CODEX_RATE_LIMIT')
        self.assertEqual(facts['exit_code'], 1)
        self.assertEqual(facts['http_code'], 429)
        with tempfile.TemporaryDirectory() as root:
            tools.record_diagnostic(root, 'test_ai', error)
            saved = json.loads((Path(root) / 'last-diagnostic.json').read_text())
        self.assertEqual(saved['stage'], 'test_api')
        self.assertEqual(saved['error_code'], 'CODEX_RATE_LIMIT')
        self.assertEqual(saved['exit_code'], 1)

    def test_saved_diagnostic_preserves_nested_machine_facts(self):
        inner = OSError(13, 'private server text'); inner.winerror = 5
        outer = RuntimeError('operation failed'); outer.__cause__ = inner
        with tempfile.TemporaryDirectory() as root:
            tools.record_diagnostic(root, 'reply_send', outer)
            saved = json.loads((Path(root) / 'last-diagnostic.json').read_text())
        self.assertEqual(saved['os_code'], 13)
        self.assertEqual(saved['windows_code'], 5)
        self.assertNotIn('private', json.dumps(saved))

    def send_failure(self, point, error):
        temporary = tempfile.TemporaryDirectory(); self.addCleanup(temporary.cleanup)
        root = Path(temporary.name); path = root / 'draft.json'
        request = {'recipient':'recipient@example.invalid','subject':'Synthetic subject','draft':'Synthetic body','mailbox_id':'fixture'}
        path.write_text(json.dumps(request))
        client = Mock(); client.__enter__ = Mock(return_value=client); client.__exit__ = Mock(return_value=False)
        getattr(client, point).side_effect = error
        chat = Mock(); chat._config.return_value = {}
        chat._atomic.side_effect = lambda location, text: Path(location).write_text(text)
        connection = {'host':'imap.gmail.com','account':'owner@example.invalid','mail_auth':'password','proxy_mode':'direct'}
        with patch.object(tools, '_selected_mailbox', return_value=(connection,'secret')), \
             patch.object(tools, '_proxy_smtp_classes', return_value=(Mock(return_value=client),Mock(return_value=client))):
            with self.assertRaises(RuntimeError) as caught:
                tools._reply_send_locked(root,request,None,path,chat)
        return caught.exception, json.loads(path.read_text())

    def test_auth_failure_reports_stage_and_smtp_code_without_server_echo(self):
        failure, draft = self.send_failure('login', smtplib.SMTPAuthenticationError(535,b'secret recipient@example.invalid'))
        self.assertIn('stage=authentication',str(failure))
        self.assertIn('SMTP=535',str(failure))
        self.assertNotIn('secret',str(failure))
        self.assertEqual(draft['send_state'],'not_sent')
        self.assertEqual(failure.smtp_code,535)

    def test_recipient_rejection_reports_status_and_allows_retry(self):
        failure,draft = self.send_failure('send_message',smtplib.SMTPRecipientsRefused({'recipient@example.invalid':(550,b'secret rejected')}))
        self.assertIn('stage=submission',str(failure))
        self.assertIn('SMTP=550',str(failure))
        self.assertNotIn('recipient@example.invalid',str(failure))
        self.assertNotIn('secret',str(failure))
        self.assertEqual(draft['send_state'],'not_sent')

    def test_starttls_failure_is_distinct_from_authentication(self):
        failure,draft = self.send_failure('starttls',OSError(54,'private provider text'))
        self.assertIn('stage=starttls',str(failure))
        self.assertIn('OS=54',str(failure))
        self.assertNotIn('private provider text',str(failure))
        self.assertEqual(draft['send_state'],'not_sent')
