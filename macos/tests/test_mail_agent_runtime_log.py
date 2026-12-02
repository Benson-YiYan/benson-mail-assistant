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

    def test_mail_check_status_reaches_agent_and_diagnostics(self):
        from importlib import import_module
        from urllib.error import HTTPError
        tools = import_module((admin.__package__ + '.' if admin.__package__ else '') + 'assistant_tools')
        self.assertTrue(admin.requested_runtime_log('[MAIL_CHECK_FAILED; RuntimeError]'))
        self.assertIsNone(tools.diagnostic_http_status(RuntimeError('private text 403')))
        wrapped = RuntimeError('private detail')
        wrapped.__cause__ = HTTPError('https://example.invalid/', 503, 'unavailable', None, None)
        self.assertEqual(tools.diagnostic_http_status(wrapped), 503)
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            name = 'runtime.log' if admin.__package__ else 'daemon.log'
            (root / name).write_text('[MAIL_CHECK_FAILED; RuntimeError; HTTP=503]\n[MAIL_CHECK_FAILED; RuntimeError; HTTP=none]\n')
            tools.record_diagnostic(root, 'mail_check', wrapped)
            log = admin.runtime_log(root)
            self.assertEqual(log['last_diagnostic']['http_code'], 503)
            self.assertEqual([row[2] for row in log['sources'][name]['events']],
                             ['MAIL_CHECK_FAILED HTTP=none', 'MAIL_CHECK_FAILED HTTP=503'])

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
        documents = patch.object(self.agent, '_documents', return_value=self.root.resolve())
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

    def test_workspace_document_creation_and_stale_edit(self):
        from unittest.mock import patch
        root = self.root.resolve()
        space = root / 'MailAgent'
        (space / 'nested').mkdir(parents=True)
        operation = {'op': 'workspace_generate', 'confirmed': True, 'path': 'nested/report.docx', 'content': '# Title\nHello & world'}
        run = lambda args: self.agent._workspace(root, self.config, args)
        self.assertEqual(run(operation)['written_file'], 'nested/report.docx')
        self.assertEqual(run(operation)['written_file'], 'nested/report (2).docx')
        self.assertIn('Hello & world', self.agent.chat._extract(space / 'nested/report.docx'))
        result = run({**operation, 'path': 'nested/data.xlsx', 'content': [{'name': 'Jan', 'rows': [['Customer', 12], ['=1+1', True]]}]})
        self.assertIn('Customer', self.agent.chat._extract(space / result['written_file']))
        self.assertIn('=1+1', self.agent.chat._extract(space / result['written_file']))
        result = run({**operation, 'path': 'note.txt', 'content': 'old'})
        with patch.object(self.agent.chat, '_complete', return_value='{"ids":[0]}'):
            files, notices = self.agent._read_workspace(root, self.config, 'Read note', {'path': str(space), 'entries': [{'path': 'note.txt', 'is_dir': False}]})
        self.assertEqual(files['read.1']['text'], 'old')
        action = {'answer': 'update', 'proposal': {'kind': 'workspace_edit', 'source_id': 'read.1', 'content': 'new'}}
        _, proposal = self.agent._proposal(root, self.config, json.dumps(action), '', None, workspace_reads=files)
        run({**proposal, 'op': 'workspace_edit', 'confirmed': True})
        self.assertEqual((space / 'note.txt').read_text(), 'new')
        with self.assertRaisesRegex(ValueError, 'changed'):
            run({**proposal, 'op': 'workspace_edit', 'confirmed': True})
        with self.assertRaises(ValueError):
            run({**operation, 'path': '../outside.txt'})
        with self.assertRaises(ValueError):
            self.agent.dispatch(root, {**operation, 'path': 'unapproved.txt'})
        self.assertIsNone(self.agent._proposal(root, self.config, json.dumps(action), '', None, workspace_reads=files, write_allowed=False)[1])

    def test_workspace_powerpoint_generation(self):
        from io import BytesIO
        from pptx import Presentation
        data = self.agent.workspace_documents.render('客户简报.pptx', [
            {'title': '客户简报', 'bullets': ['确认交付日期']},
            {'title': '下一步', 'bullets': []},
        ])
        deck = Presentation(BytesIO(data))
        self.assertEqual(len(deck.slides), 2)
        self.assertEqual(deck.slides[0].shapes[0].text, '客户简报')
        self.assertIn('确认交付日期', deck.slides[0].shapes[1].text)

    def test_default_mailbox_body_and_turn_mode_enforcement(self):
        from unittest.mock import patch
        if admin.__package__:
            from benson_mail import mail_agent_mailbox, mail_agent_web
        else:
            import mail_agent_mailbox, mail_agent_web
        self.config.update({
            'mailboxes': [
                {'account': 'person@example.invalid', 'mail_provider': 'custom'},
                {'account': 'gmail@example.invalid', 'mail_provider': 'gmail',
                 'gmail_ai_consent': False},
            ],
        })

        def gather(question, accounts, history, open_account, plan, targets):
            self.assertEqual(accounts, ['person@example.invalid'])
            return {'status': 'available', 'results': [
                {'op': 'read', 'result': {'account': accounts[0],
                                          'mail': {'body': '未指定邮箱也能读取的正文'}}},
            ]}

        def complete(root, config, messages, **kwargs):
            self.assertIn('未指定邮箱也能读取的正文', str(messages))
            if messages[-1]['content'].startswith('The app requires a new file'):
                return json.dumps({
                    'answer': '已准备报告。',
                    'proposal': {'kind': 'workspace_generate', 'path': 'report.md',
                                 'content': '# 未指定邮箱也能读取的正文'},
                })
            return json.dumps({'answer': '先给文字。'})

        request = {
            'text': '把邮件正文存成报告',
            'workspace_mode': 'forbid',
            'generation_mode': 'require',
            'web_mode': 'forbid',
        }
        with (
            patch.object(mail_agent_mailbox, 'gather', side_effect=gather),
            patch.object(mail_agent_web, 'reference',
                         side_effect=AssertionError('web access bypass')),
            patch.object(self.agent, '_workspace',
                         side_effect=AssertionError('workspace read bypass')),
            patch.object(self.agent.chat, '_complete', side_effect=complete),
        ):
            result = self.agent._send(self.root, self.config, self.root, self.state, request)

        saved = self.agent.chat._load_history(self.root / 'conversation.json', 'conversation')
        self.assertIn('等待你确认', result['answer'])
        self.assertEqual(saved['proposal']['kind'], 'workspace_generate')
        self.assertEqual(saved['mailboxes_used'], ['person@example.invalid'])
        upload = self.root.resolve() / 'fixture.txt'
        upload.write_text('fixture')
        sources = self.agent._turn_sources(self.root, [], [upload], None)
        generate = {'answer': 'x', 'proposal': {'kind': 'workspace_generate',
                                                  'path': 'blocked.md', 'content': 'blocked'}}
        save = {'answer': 'x', 'proposal': {'kind': 'workspace_save',
                                             'path': '', 'source_ids': ['upload.1']}}
        self.assertIsNone(self.agent._proposal(
            self.root, self.config, json.dumps(generate), '', None,
            sources=sources, write_allowed=False)[1])
        self.assertIsNone(self.agent._proposal(
            self.root, self.config, json.dumps(save), '', None,
            sources=sources, write_allowed=False)[1])
