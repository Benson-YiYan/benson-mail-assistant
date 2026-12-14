import json
from pathlib import Path
import tempfile
import unittest
import subprocess
import sys
from concurrent.futures import ThreadPoolExecutor
from unittest.mock import patch, Mock
from benson_mail.bridge import Controller


class BridgeTests(unittest.TestCase):
    def test_navigation_responds_while_a_chat_answer_is_running(self):
        self.assert_navigation_responds_during('chat_send')

    def test_navigation_responds_while_testing_ai_or_loading_models(self):
        for command in ('test_ai', 'codex_models'):
            with self.subTest(command=command):
                self.assert_navigation_responds_during(command)

    def assert_navigation_responds_during(self, generation_command):
        import threading
        from benson_mail.bridge import run
        started, release, finished = (threading.Event() for _ in range(3))
        replies = []

        def inputs():
            yield json.dumps({'id': 1, 'command': generation_command, 'data': {'path': 'report.md'}})
            self.assertTrue(started.wait(2))
            yield json.dumps({'id': 2, 'command': 'chat_history'})
            self.assertEqual([reply['id'] for reply in replies], [2])
            release.set()
            self.assertTrue(finished.wait(2))
            yield json.dumps({'id': 3, 'command': 'shutdown'})

        def command(_, name, data):
            if name == generation_command:
                started.set()
                if not release.wait(3):
                    raise RuntimeError('Navigation was blocked')
            return name

        def capture(line, **kwargs):
            reply = json.loads(line)
            replies.append(reply)
            if reply['id'] == 1:
                finished.set()

        stream = Mock()
        stream.__iter__ = lambda _: inputs()
        with patch('sys.stdin', stream), patch('sys.stdout', Mock()), \
             patch('builtins.print', side_effect=capture), patch.object(Controller, 'command', command), \
             patch('benson_mail.bridge.platform.set_autostart'), \
             patch('benson_mail.bridge.platform.app_dir', return_value=self.root):
            run()
        self.assertEqual([reply['id'] for reply in replies], [2, 1, 3])
        self.assertTrue(all(reply['ok'] for reply in replies))

    def test_runtime_log_is_bounded_and_excludes_subjects_and_credentials(self):
        for _ in range(505):
            self.controller.emit({'event': {'status': '正在分析', 'detail': 'private@example.com secret subject'}})
        text = self.controller.command('runtime_log', {})['text']
        self.assertEqual(len(text.splitlines()), 500)
        self.assertIn('正在分析', text)
        self.assertNotIn('private', text)
        self.assertNotIn('secret', text)
        self.controller.emit({'event': {'status': 'secret unsupported status'}})
        self.assertEqual(self.controller.command('runtime_log', {})['text'], text)

    def test_codex_detect_does_not_save_or_require_pause(self):
        original=dict(self.controller.config)
        with patch('benson_mail.bridge.platform.discover_codex',return_value=['C:/Codex/resources/codex.exe']), patch('benson_mail.bridge.platform.verify_codex',return_value=True), patch.object(self.controller,'persist') as persist, patch.object(self.controller,'paused') as paused:
            self.assertEqual(self.controller.command('codex_detect',{}),'C:/Codex/resources/codex.exe')
            self.assertEqual(self.controller.config,original)
            persist.assert_not_called(); paused.assert_not_called()

    def test_migration_failure_keeps_controller_available_with_warning(self):
        with patch('benson_mail.report_layout.migrate_reports', side_effect=OSError('synthetic denied')):
            controller = Controller(self.root, lambda event: None)
        controller.config['output_dir'] = str(self.root / 'reports')
        result = controller.command('config', {})
        self.assertEqual(result['report_migration']['errors'][0]['error'], 'OSError')
        self.assertEqual(controller.command('reports', {}), [])

    def test_report_tree_view_preference_persists_without_saving_page_settings(self):
        before = self.controller.path.read_bytes() if self.controller.path.exists() else None
        self.assertFalse(self.controller.command('report_view', {})['report_tree'])
        self.assertTrue(self.controller.command('report_view', {'report_tree': True})['report_tree'])
        fresh = Controller(self.root, lambda event: None)
        self.assertTrue(fresh.command('report_view', {})['report_tree'])
        self.assertFalse(fresh.command('report_view', {'report_tree': False})['report_tree'])
        after = self.controller.path.read_bytes() if self.controller.path.exists() else None
        self.assertEqual(before, after)
        with self.assertRaises(ValueError): fresh.command('report_view', {'report_tree': 'yes'})

    def test_sender_policy_bridge_persists_global_settings_and_known_senders(self):
        from benson_mail.mail_policy import DEFAULT_SPAM_FOLDERS
        service = Mock()
        service.config = {}
        self.controller.service = service
        day = self.root / 'reports' / 'day'
        day.mkdir(parents=True)
        from benson_mail.report_metadata import write_metadata
        report=day/'mail.md'; report.write_text('Synthetic report',encoding='utf-8')
        write_metadata(self.root,report,{'sender': 'Known Sender <known@example.invalid>'})
        self.controller.config['output_dir'] = str(day.parent)
        result = self.controller.command('policy_save', {'mode': 'whitelist', 'addresses': ['Benson <allowed@example.invalid>'], 'skip_spam': True})
        expected = {'mode': 'whitelist', 'addresses': ['allowed@example.invalid'], 'skip_spam': True,
                    'save_blocked_original': False,
                    'spam_folders': DEFAULT_SPAM_FOLDERS, 'spam_folder_options': DEFAULT_SPAM_FOLDERS}
        self.assertEqual(result['policy'], expected)
        self.assertEqual(self.controller.config['mail_policy'], expected)
        self.assertEqual(service.config['mail_policy'], expected)
        self.assertEqual(json.loads(self.controller.path.read_text(encoding='utf-8'))['mail_policy'], expected)
        self.assertIn('known@example.invalid', result['senders'])
        fresh = Controller(self.root, lambda event: None)
        self.assertEqual(fresh.command('policy_status', {})['policy'], expected)

    def test_sender_policy_bridge_queues_without_ai_and_deletes_only_local_records(self):
        from benson_mail.mail_policy import intercept
        self.controller.fixture = True
        self.controller.command('policy_save', {'mode': 'blacklist', 'addresses': ['skip@example.invalid'], 'skip_spam': False})
        self.assertTrue(intercept(self.root, {'subject': 'Synthetic skipped mail', 'sender': 'skip@example.invalid', 'attachments': []},
                                  'fixture-mailbox', 'fixture-validity', '1'))
        status = self.controller.command('policy_status', {})
        identifier = status['records'][0]['id']
        with patch('benson_mail.ai_api.complete') as complete, patch('benson_mail.bridge.IMAPMailbox') as mailbox:
            queued = self.controller.command('policy_summarize_records', {'ids': [identifier]})
            self.assertEqual(queued['records'][0]['state'], 'queued')
            removed = self.controller.command('policy_remove_records', {'ids': [identifier]})
            self.assertEqual(removed['records'], [])
            complete.assert_not_called()
            mailbox.assert_not_called()
        service = Mock()
        service.thread.is_alive.return_value = True
        service.cancel.is_set.return_value = False
        self.controller.service = service
        self.controller.fixture = False
        self.assertTrue(intercept(self.root, {'subject': 'Second synthetic skipped mail', 'sender': 'skip@example.invalid', 'attachments': []},
                                  'fixture-mailbox', 'fixture-validity', '2'))
        identifier = self.controller.command('policy_status', {})['records'][0]['id']
        with patch('benson_mail.ai_api.complete') as complete, patch('benson_mail.bridge.IMAPMailbox') as mailbox:
            self.controller.command('policy_summarize_records', {'ids': [identifier]})
            service.request_check.assert_called_once()
            complete.assert_not_called()
            mailbox.assert_not_called()

    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.root = Path(self.temp.name)
        self.controller = Controller(self.root, lambda event: None, launcher='C:/app/BensonMail.exe')

    def tearDown(self):
        self.temp.cleanup()

    def test_conversation_fixture_isolated_persistent_and_current_language(self):
        day = self.root / 'reports' / '2026-10-20'
        day.mkdir(parents=True)
        report = day / 'synthetic.md'
        report.write_text('original', encoding='utf-8')
        other = day / 'other.md'
        other.write_text('other report', encoding='utf-8')
        attachment = self.root / 'notes.txt'
        attachment.write_text('SYNTHETIC FILE', encoding='utf-8')
        self.controller.config.update(output_dir=str(day.parent), ui_language='es')
        self.controller.fixture = True
        updated = self.controller.command('report_retry', {'path': str(report)})
        self.assertIn('Correo nuevo', updated['text'])
        self.assertEqual(report.read_text(encoding='utf-8'), updated['text'])
        first = self.controller.command('chat_send', {'path': str(report), 'text': 'SYNTHETIC QUESTION', 'files': [str(attachment)]})
        self.assertEqual(len(first['messages']), 2)
        self.assertEqual(first['messages'][0]['files'], ['notes.txt'])
        self.assertIn('Respuesta sintética', first['answer'])
        self.assertEqual(self.controller.command('chat_history', {'path': str(report)})['messages'], first['messages'])
        self.assertEqual(self.controller.command('chat_history', {'path': str(other)})['messages'], [])
        for name in ('report_retry', 'chat_send', 'chat_history'):
            with self.assertRaises(ValueError):
                self.controller.command(name, {'path': str(attachment), 'text': 'bad'})

    def test_report_retry_waits_for_active_processing_and_updates_pending_cache(self):
        import threading
        report = self.root / 'reports' / 'day' / 'sample.md'
        report.parent.mkdir(parents=True)
        report.write_text('Original report', encoding='utf-8')
        self.controller.config['output_dir'] = str(report.parent.parent)
        service = Mock()
        service.activity = threading.Lock()
        service.state = {'pending': {'42': {'target': str(report), 'answer': 'old cached answer'}}}
        self.controller.service = service
        service.activity.acquire()
        try:
            with patch('benson_mail.mail_chat.report_retry') as retry:
                with self.assertRaisesRegex(ValueError, '当前任务'):
                    self.controller.command('report_retry', {'path': str(report)})
                retry.assert_not_called()
        finally:
            service.activity.release()
        with patch('benson_mail.mail_chat.report_retry', return_value={'path': str(report), 'text': 'new answer'}):
            result = self.controller.command('report_retry', {'path': str(report)})
        self.assertEqual(result['text'], 'new answer')
        self.assertEqual(service.state['pending']['42']['answer'], 'new answer')
        service.persist.assert_called_once()
        self.assertTrue(service.activity.acquire(blocking=False))
        service.activity.release()

    def test_interval_persists_and_validates(self):
        self.controller.command('interval', {'seconds': 37})
        self.assertEqual(json.loads((self.root / 'config.json').read_text())['interval'], 37)
        with self.assertRaises(ValueError):
            self.controller.command('interval', {'seconds': 0})

    def test_report_cache_reuses_and_invalidates_content_and_metadata(self):
        from benson_mail.report_metadata import write_metadata
        from benson_mail.bridge import report_entry
        folder = self.root / 'reports'
        folder.mkdir()
        report = folder / 'cached.md'
        report.write_text('before', encoding='utf-8')
        self.controller.config['output_dir'] = str(folder)
        with patch('benson_mail.bridge.report_entry', wraps=report_entry) as load:
            self.controller.command('reports', {})
            self.assertFalse(load.call_args.kwargs['include_search'])
            self.assertEqual(len(self.controller.command('reports', {'query': 'before'})), 1)
            self.controller.command('reports', {'query': 'before'})
            self.assertEqual(load.call_count, 2)
            report.write_text('after edit', encoding='utf-8')
            self.assertEqual(len(self.controller.command('reports', {'query': 'after'})), 1)
            self.assertEqual(load.call_count, 3)
            write_metadata(self.root, report, {'subject': 'new subject'})
            self.assertEqual(self.controller.command('reports', {})[0]['title'], 'new subject')
            self.assertEqual(load.call_count, 4)
            report.unlink()
            self.assertEqual(self.controller.command('reports', {}), [])
            self.assertEqual(self.controller.report_entry_cache, {})

    def test_report_removed_during_scan_does_not_hide_other_reports(self):
        folder = self.root / 'reports'
        folder.mkdir()
        kept = folder / 'kept.md'
        kept.write_text('searchable text', encoding='utf-8')
        self.controller.config['output_dir'] = str(folder)
        removed = folder / 'removed.md'
        removed.write_text('previously listed', encoding='utf-8')
        self.assertEqual(len(self.controller.command('reports', {})), 2)
        removed.unlink()

        with patch('benson_mail.bridge.report_paths', return_value=[removed, kept]):
            entries = self.controller.command('reports', {'query': 'searchable'})

        self.assertEqual([entry['path'] for entry in entries], [str(kept)])
        self.assertNotIn(removed, self.controller.report_entry_cache)

    def test_reports_search_metadata_and_containment(self):
        day = self.root / 'reports' / '2026-10-17'
        day.mkdir(parents=True)
        report = day / '标题-09-15.txt'
        report.write_text('模拟六项报告', encoding='utf-8')
        from benson_mail.report_metadata import write_metadata
        write_metadata(self.root,report,{
            'subject': '原始标题', 'sender': 'demo@example.invalid', 'body': '合同正文',
            'received': '2026-10-17T01:15:00+00:00', 'attachments': [{'name': '合同.pdf'}]})
        self.controller.config['output_dir'] = str(day.parent)
        entries = self.controller.command('reports', {'query': '合同.pdf', 'attachments': '有附件'})
        self.assertEqual(len(entries), 1)
        self.assertEqual(entries[0]['title'], '原始标题')
        self.assertTrue(entries[0]['original_available'])
        self.assertEqual(entries[0]['time'], '2026-10-17 09:15')
        self.assertEqual(self.controller.command('reports', {'start': '2026-10-18'}), [])
        self.assertEqual(self.controller.command('read_report', {'path': str(report)}), '模拟六项报告')
        with self.assertRaises(ValueError):
            self.controller.command('read_report', {'path': str(self.root / 'config.txt')})

    def test_original_read_uses_saved_mail_not_report_and_never_extracts_attachments(self):
        from benson_mail.report_metadata import write_metadata
        folder = self.root / 'reports' / '2026-11-16'
        folder.mkdir(parents=True)
        report = folder / 'sample.md'
        report.write_text('AI-generated text is not the original', encoding='utf-8')
        self.controller.config['output_dir'] = str(folder.parent)
        write_metadata(self.root, report, {'subject': 'Actual title', 'sender': 'sender@example.invalid',
            'mailbox_account': 'recipient@example.invalid', 'body': 'Actual original body',
            'attachments': [{'name': 'contract.pdf', 'path': '/private/unread.pdf'}]})
        with patch('benson_mail.mail_chat._extract') as extract:
            result = self.controller.command('read_original', {'path': str(report)})
        self.assertTrue(result['available'])
        self.assertEqual(result['body'], 'Actual original body')
        self.assertEqual(result['attachments'], ['contract.pdf'])
        extract.assert_not_called()
        self.assertNotIn('/private/unread.pdf', json.dumps(result))
        old = folder / 'legacy.txt'; old.write_text('Old AI report', encoding='utf-8')
        self.assertFalse(self.controller.command('read_original', {'path': str(old)})['available'])
        with self.assertRaises(ValueError):
            self.controller.command('read_original', {'path': str(self.root / 'config.json')})

    def test_mail_secret_omitted_and_native_startup_used(self):
        with patch('benson_mail.bridge.platform.save_secret') as save, patch(
                'benson_mail.bridge.platform.set_autostart') as auto:
            self.controller.command('save_mail', {'account': 'synthetic@163.com', 'secret': 'DUMMY',
                'output_dir': str(self.root / 'reports'), 'autostart': True})
        save.assert_called_once()
        auto.assert_called_once_with(True, launcher='C:/app/BensonMail.exe')
        text = (self.root / 'config.json').read_text()
        self.assertNotIn('DUMMY', text)

    def test_oauth_secret_refresh_uses_dpapi_file_and_existing_binding(self):
        profile = {
            'account': 'oauth@example.invalid',
            'host': 'imap.gmail.com',
            'secret_binding': 'mailbox:synthetic-id',
            'mail_secret_file': 'mail-secrets/synthetic-id.bin',
        }
        updated = '{"schema":1,"provider":"google","refresh_token":"ROTATED"}'
        callback = self.controller.oauth_secret_update_callback(profile)
        with patch('benson_mail.bridge.platform.save_secret') as save:
            callback(updated)
        save.assert_called_once_with(
            self.root / 'mail-secrets/synthetic-id.bin',
            'mailbox:synthetic-id',
            updated,
        )

    def test_oauth_secret_provider_reloads_dpapi_value_each_time(self):
        profile = {
            'account': 'oauth@example.invalid',
            'secret_binding': 'mailbox:synthetic-id',
            'mail_secret_file': 'mail-secrets/synthetic-id.bin',
        }
        secret_path = self.root / profile['mail_secret_file']
        secret_path.parent.mkdir(parents=True, exist_ok=True)
        secret_path.write_bytes(b'ENCRYPTED')
        values = iter(('OLD_BUNDLE', 'ROTATED_BUNDLE'))
        with patch('benson_mail.bridge.platform.load_secret', side_effect=lambda *args: next(values)) as load:
            provider = self.controller.oauth_secret_provider_callback(profile)
            self.assertEqual(provider(), 'OLD_BUNDLE')
            self.assertEqual(provider(), 'ROTATED_BUNDLE')
        self.assertEqual(load.call_count, 2)
        expected = (
            self.root / 'mail-secrets/synthetic-id.bin',
            'mailbox:synthetic-id',
        )
        self.assertEqual(load.call_args_list[0].args, expected)
        self.assertEqual(load.call_args_list[1].args, expected)

    def test_background_mailbox_receives_dpapi_refresh_callback(self):
        from benson_mail.mailbox_config import mailbox_id, normalize
        profile = {
            **normalize({
                'account': 'oauth@example.invalid',
                'host': 'imap.gmail.com',
                'mail_provider': 'gmail',
                'mail_auth': 'oauth2',
                'oauth_mode': 'managed',
                'oauth_client_id': 'demo.apps.googleusercontent.com',
            }),
            'monitor_enabled': True,
            'secret_binding': 'mailbox:oauth-id',
            'mail_secret_file': 'mail-secrets/oauth-id.bin',
        }
        identifier = mailbox_id(profile)
        self.controller.config['mailboxes'] = [profile]
        service = Mock()
        updated = '{"schema":1,"provider":"google","refresh_token":"ROTATED"}'
        secret_values = iter(('old-bundle', 'old-bundle', updated))
        with patch.object(self.controller, 'mailbox_secret',
                          side_effect=lambda _profile: next(secret_values)), \
             patch('benson_mail.bridge.Service', return_value=service) as construct, \
             patch('benson_mail.bridge.platform.save_secret') as save:
            self.controller.start_profile(profile, '')
            runtime_config = construct.call_args.args[0]
            self.assertEqual(mailbox_id(runtime_config), identifier)
            self.assertEqual(runtime_config['oauth_mode'], 'managed')
            secret_provider = construct.call_args.kwargs['secret_provider']
            self.assertEqual(secret_provider(), 'old-bundle')
            runtime_config['_oauth_secret_update'](updated)
            self.assertEqual(secret_provider(), updated)
        service.start.assert_called_once()
        save.assert_called_once_with(
            self.root / 'mail-secrets/oauth-id.bin',
            'mailbox:oauth-id',
            updated,
        )

    def test_test_mail_draft_persists_rotated_managed_secret_with_dpapi(self):
        from benson_mail.mailbox_config import mailbox_id, normalize
        connection = normalize({
            'account': 'oauth@example.invalid',
            'host': 'imap.gmail.com',
            'mail_provider': 'gmail',
            'mail_auth': 'oauth2',
            'oauth_mode': 'managed',
            'oauth_client_id': 'demo.apps.googleusercontent.com',
        })
        identifier = mailbox_id(connection)
        profile = {
            **connection,
            'id': identifier,
            'monitor_enabled': True,
            'mail_secret_file': 'mail-secrets/' + identifier + '.bin',
            'secret_binding': 'mailbox:' + identifier,
        }
        self.controller.config['mailboxes'] = [profile]
        self.controller.persist()
        credential = '{"schema":1,"provider":"google","access_token":"old"}'
        rotated = '{"schema":1,"provider":"google","access_token":"new","refresh_token":"ROTATED"}'

        class Mailbox:
            def __init__(self, config, _secret):
                config['_oauth_secret_update'](rotated)
            def snapshot(self): return ('1', [])
            def close(self): pass

        with patch.object(self.controller, 'mailbox_secret', return_value=credential), \
             patch('benson_mail.bridge.platform.save_secret') as save, \
             patch('benson_mail.bridge.IMAPMailbox', Mailbox):
            result = self.controller.command('test_mail_draft', {
                'values': {
                    'mailboxes': [{**profile, 'secret': ''}],
                    'selected_mailbox_id': identifier,
                },
            })
        self.assertEqual(result['status'], '邮箱连接正常。设置尚未保存。')
        self.assertEqual(result['updated_secret'], rotated)
        save.assert_called_once_with(
            self.root / profile['mail_secret_file'],
            profile['secret_binding'],
            rotated,
        )

    def test_edited_address_default_and_custom_login_persist_without_network(self):
        with patch('benson_mail.bridge.platform.save_secret'), patch('benson_mail.bridge.platform.set_autostart'):
            base={'secret':'SYNTHETIC', 'output_dir':str(self.root/'reports'), 'host':'imap.example.invalid'}
            self.controller.command('save_mail', {**base, 'account':'old@example.invalid', 'username':''})
            self.assertEqual(self.controller.config['username'], 'old@example.invalid')
            self.controller.command('save_mail', {**base, 'account':'new@example.invalid', 'username':''})
            self.assertEqual(self.controller.config['username'], 'new@example.invalid')
            self.controller.command('save_mail', {**base, 'account':'custom@example.invalid', 'username':r'DOMAIN\custom-user'})
            self.assertEqual(self.controller.config['username'], r'DOMAIN\custom-user')
            profiles=self.controller.profiles()
            self.assertEqual(len(profiles), 1)
            self.assertEqual(profiles[0]['account'], 'custom@example.invalid')
            self.assertEqual(profiles[0]['username'], r'DOMAIN\custom-user')

    def test_endpoint_bound_api_key_and_no_plaintext(self):
        with patch('benson_mail.bridge.platform.save_secret') as save:
            self.controller.command('save_ai', {'ai_provider': 'api', 'api_base': 'https://example.invalid/v1',
                'api_model': 'synthetic', 'key': 'DUMMY-API'})
        self.assertEqual(save.call_args.args[1], 'https://example.invalid/v1/chat/completions')
        self.assertNotIn('DUMMY-API', (self.root / 'config.json').read_text())
        self.assertEqual(self.controller.config['api_model'], 'synthetic')

    def test_requires_pause_and_credentials(self):
        with self.assertRaises(ValueError):
            self.controller.command('start', {})
        with patch.object(self.controller, 'active', return_value=True):
            with self.assertRaises(ValueError):
                self.controller.command('save_ai', {'ai_provider': 'codex'})

    def test_start_waits_for_previous_worker_to_stop(self):
        self.controller.service = Mock()
        self.controller.service.thread.is_alive.return_value = True
        self.controller.service.cancel.is_set.return_value = True
        with self.assertRaisesRegex(ValueError, '正在停止'):
            self.controller.command('start', {})

    def test_pipe_protocol_with_fixture_and_error_recovery(self):
        requests = [
            {'id': 1, 'command': 'config'},
            {'id': 2, 'command': 'interval', 'data': {'seconds': 0}},
            {'id': 3, 'command': 'reports', 'data': {'query': '合同.pdf'}},
            {'id': 4, 'command': 'shutdown'}]
        process = subprocess.run([sys.executable, 'main.py', '--bridge', '--fixture', str(self.root)],
            input='\n'.join(json.dumps(request) for request in requests) + '\n',
            encoding='utf-8', capture_output=True, timeout=15,
            cwd=Path(__file__).resolve().parent.parent)
        self.assertEqual(process.returncode, 0, process.stderr)
        replies = [json.loads(line) for line in process.stdout.splitlines()]
        self.assertEqual([reply['id'] for reply in replies], [1, 2, 3, 4])
        self.assertFalse(replies[1]['ok'])
        self.assertEqual(replies[2]['result'][0]['title'], '模拟合同检查')

    def test_status_events_and_settings_can_persist_together(self):
        with ThreadPoolExecutor(max_workers=2) as pool:
            def status_events():
                for _ in range(25):
                    self.controller.event({'status': '已暂停'})
            future = pool.submit(status_events)
            for seconds in range(10, 35):
                self.controller.command('interval', {'seconds': seconds})
            future.result()
        config = json.loads(self.controller.path.read_text(encoding='utf-8'))
        self.assertEqual(config['interval'], 34)
        self.assertFalse(config['enabled'])
