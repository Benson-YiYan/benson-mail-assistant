import json
from pathlib import Path
import sys
import tempfile
import unittest

ROOT = Path(__file__).resolve().parents[1]
if (ROOT / 'Runtime').is_dir():
    sys.path.insert(0, str(ROOT / 'Runtime'))
    import mail_agent_admin as admin
else:
    from benson_mail import mail_agent_admin as admin


class MailAgentRuntimeLogTests(unittest.TestCase):
    def test_reads_old_records_beyond_previous_tail_and_safe_diagnostics(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            name = 'runtime.log' if admin.__package__ else 'daemon.log'
            stamp = '2026-11-30T08:00:00+08:00'
            (root / name).write_text(
                f'{stamp}  邮箱连接失败：secret@example.com\n'
                '阶段：SSL/TLS 连接\n具体原因：TimeoutError: timed out [MAIL_TIMEOUT; OS=None]\n'
                + (f'{stamp}  mailbox check succeeded ' + 'x' * 80 + '\n') * 200,
                encoding='utf-8')
            (root / 'last-diagnostic.json').write_text(json.dumps({
                'at': stamp, 'stage': 'mail_check', 'type': 'TimeoutError',
                'category': 'timeout', 'message': 'secret@example.com',
            }))
            result = admin.runtime_log(root)
            rows = result['sources'][name]['events']
            self.assertEqual(len(rows), 203)
            self.assertIn([stamp, 'timeout', 'MAIL_TIMEOUT', ''], rows)
            self.assertIn([stamp, 'connection error', '', 'ssl/tls 连接'], rows)
            self.assertEqual(result['last_diagnostic']['type'], 'TimeoutError')
            self.assertNotIn('secret@example.com', json.dumps(result))

    def test_source_status_distinguishes_missing_empty_unreadable(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            name = 'runtime.log' if admin.__package__ else 'daemon.log'
            path = root / name
            def status():
                return admin.runtime_log(root)['sources'][name]['status']
            self.assertEqual(status(), 'missing')
            path.touch()
            self.assertEqual(status(), 'empty')
            path.unlink()
            path.mkdir()
            self.assertEqual(status(), 'unreadable')


class MailAgentTurnTests(unittest.TestCase):
    def setUp(self):
        from importlib import import_module
        self.agent = import_module((admin.__package__ + '.' if admin.__package__ else '') + 'mail_agent')
        home = tempfile.TemporaryDirectory()
        self.addCleanup(home.cleanup)
        self.root = Path(home.name)
        from unittest.mock import patch
        documents = patch.object(self.agent, '_documents', return_value=self.root)
        documents.start()
        self.addCleanup(documents.stop)
        self.config = {'mail_agent_auto_web': False, 'ui_language': 'zh'}
        self.state = {'report': 'conversation', 'title': 'Custom', 'messages': [], 'schema_version': 1}

    def send(self, text, response, check=None):
        from unittest.mock import patch
        def complete(root, config, messages, **kwargs):
            if check:
                check(messages)
            return json.dumps(response)
        with patch.object(self.agent.chat, '_complete', side_effect=complete):
            result = self.agent._send(self.root, self.config, self.root, self.state,
                                      {'text': text, 'workspace_context': False})
        self.state = self.agent.chat._load_history(self.root / 'conversation.json', 'conversation')
        return result

    def test_log_followup_fetches_fresh_log(self):
        name = 'runtime.log' if admin.__package__ else 'daemon.log'
        path = self.root / name
        path.write_text('2026-11-30T10:00:00+08:00  mailbox check succeeded\n')
        self.send('看看日志', {'answer': 'OK'})
        path.write_text('2026-11-30T10:05:00+08:00  Timeout\n')
        def check(messages):
            self.assertIn('10:05:00', str(messages))
            self.assertIn('runtime_log', str(messages))
        self.send('那为什么失败？', {'answer': 'timeout'}, check)

    def test_pending_action_and_auto_execution_use_app_reported_status(self):
        response = {'answer': '按日期分组', 'proposal': {'kind': 'report_grouping', 'levels': ['date']}}
        result = self.send('把报告树按日期分组', response)
        self.assertIn('等待你确认', result['answer'])
        self.assertFalse((self.root / 'mail_agent_report_tree.json').exists())
        self.config['mail_agent_approvals'] = {'report_grouping': False}
        result = self.send('直接把报告树按日期分组', response)
        self.assertNotIn('等待你确认', result['answer'])
        self.assertEqual(json.loads((self.root / 'mail_agent_report_tree.json').read_text())['levels'], ['date'])
        self.assertEqual(self.state['action_receipts'][-1]['status'], 'completed')

    def test_settings_do_not_expose_or_propose_credentials(self):
        config = {'api_key': 'secret', 'api_base': 'https://example.invalid',
                  'mail_agent_approvals': {}, 'ui_language': 'zh'}
        values = admin.preferences(config)
        for key in ('api_key', 'api_base', 'mail_agent_approvals'):
            self.assertNotIn(key, values)
            self.assertIsNone(admin.propose(self.root, config, {'kind': 'app_setting', 'key': key, 'value': 'other'}))
        self.assertEqual(admin.propose(self.root, config, {'kind': 'app_setting', 'key': 'ui_language', 'value': 'es'})['after'], 'es')

    def test_attachment_ids_and_workspace_save(self):
        source = self.root.resolve() / 'attachment.txt'
        source.write_text('copy me')
        workspace = self.root.resolve() / 'workspace'
        workspace.mkdir()
        self.config['workspace_dir'] = str(workspace)
        sources = self.agent._turn_sources(self.root, [], [source], None)
        send = {'answer': 'draft', 'proposal': {'kind': 'send', 'recipient': 'recipient@example.test',
                                               'subject': 'Subject', 'body': 'Body', 'attachment_ids': ['upload.1']}}
        _, draft = self.agent._proposal(self.root, self.config, json.dumps(send), 'sender@example.test', None, sources)
        self.assertEqual(draft['attachments'], [str(source)])
        send['proposal']['attachment_ids'] = [str(source)]
        self.assertIsNone(self.agent._proposal(self.root, self.config, json.dumps(send), 'sender@example.test', None, sources)[1])
        save = {'answer': 'save', 'proposal': {'kind': 'workspace_save', 'path': '', 'source_ids': ['upload.1']}}
        _, proposal = self.agent._proposal(self.root, self.config, json.dumps(save), '', None, sources)
        self.state['proposal'] = proposal
        self.agent._confirm(self.root, self.config, self.root / 'conversation.json', self.state,
                            {'proposal_id': proposal['id'], 'confirmed': True}, None)
        self.assertEqual((workspace / 'attachment.txt').read_text(), 'copy me')
        with self.assertRaises(ValueError):
            self.agent.dispatch(self.root, {**proposal, 'op': 'workspace_save', 'confirmed': True})
