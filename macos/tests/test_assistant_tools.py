"""Tools preserve mailbox state and never export credentials or guess unknown usage."""
import io
import json
from pathlib import Path
import ssl
import sys
import tempfile
import unittest
from unittest.mock import Mock, patch
import zipfile

WINDOWS = Path(__file__).resolve().parents[1].name == 'windows'
if WINDOWS:
    sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
    from benson_mail import assistant_tools as tools, mail_chat as chat, attachment_reader as reader
else:
    sys.path.insert(0, str(Path(__file__).resolve().parents[1] / 'Runtime'))
    import assistant_tools as tools
    import mail_chat as chat
    import attachment_reader as reader

class AssistantToolTests(unittest.TestCase):
    def setUp(self):
        self.temporary = tempfile.TemporaryDirectory()
        self.root = Path(self.temporary.name)
        self.output = self.root / 'reports'; self.output.mkdir()
        self.report = self.output / 'mail.md'; self.report.write_text('Original saved report')
        self.config = {'output_dir': str(self.output), 'ui_language': 'en', 'ai_provider': 'api', 'account':'owner@example.invalid', 'host':'imap.example.invalid'}
        self.config_path = self.root / ('config.json' if WINDOWS else 'settings.json')
        self.save_config()
        self.mail = {'uid':'8','uidvalidity':'12','mailbox_key':'fixture', 'subject':'Question', 'sender':'Sender <sender@example.invalid>', 'body':'Original body fact.', 'attachments':[{'name':'document.pdf','text':'[page:1]\nFirst page fact.\n[page:2]\nSecond page fact.'}]}
        self.report.with_suffix('.mail.json').write_text(json.dumps(self.mail))
    def save_config(self): self.config_path.write_text(json.dumps(self.config))
    def tearDown(self): self.temporary.cleanup()

    def test_reply_send_validation_and_provider_endpoints(self):
        self.assertEqual(tools.smtp_endpoint({'host': 'imap.163.com'}), ('smtp.163.com', 465, 'ssl'))
        self.assertEqual(tools.smtp_endpoint({'host': 'imap.gmail.com'}), ('smtp.gmail.com', 587, 'starttls'))
        with self.assertRaises(ValueError): tools.smtp_endpoint({'host': 'imap.example.invalid'})
        with self.assertRaises(ValueError):
            tools._validate_send_fields('not-an-address', 'Subject', 'Body')
        with self.assertRaises(ValueError):
            tools._validate_send_fields('a@example.invalid', 'Subject\nInjected', 'Body')
        with self.assertRaises(ValueError):
            tools.reply_send(self.root, {'confirmed': False})

    def test_reply_send_requires_confirmation_and_uses_selected_mailbox(self):
        draft_folder = self.root / 'reply_drafts'; draft_folder.mkdir()
        draft_path = draft_folder / 'fixture.json'
        draft_path.write_text(json.dumps({'draft': 'Reply body', 'recipient': 'person@example.invalid', 'subject': 'Re: Question', 'sent': False}))
        request = {'confirmed': False, 'draft_path': str(draft_path), 'draft': 'Reply body',
                   'recipient': 'person@example.invalid', 'subject': 'Re: Question', 'mailbox_id': 'selected-id'}
        with patch.object(tools, '_selected_mailbox') as selected, patch.object(tools, '_proxy_smtp_classes') as transports:
            with self.assertRaisesRegex(ValueError, 'Confirm the sender'):
                tools.reply_send(self.root, request)
            selected.assert_not_called(); transports.assert_not_called()

        class FakeSMTP:
            def __init__(self, *args, **kwargs): self.sent = []
            def __enter__(self): return self
            def __exit__(self, *args): return False
            def ehlo(self): pass
            def starttls(self, context=None): self.tls_context = context
            def login(self, user, password): self.login_args = (user, password)
            def send_message(self, message, from_addr=None, to_addrs=None):
                self.sent.append((message, from_addr, to_addrs))
        transport = FakeSMTP()
        request['confirmed'] = True
        with patch.object(tools, '_selected_mailbox', return_value=({'account': 'owner@example.invalid', 'username': 'owner@example.invalid', 'host': 'imap.gmail.com', 'mail_auth': 'password'}, 'secret')), \
             patch.object(tools, '_proxy_smtp_classes', return_value=(lambda *a, **k: transport, lambda *a, **k: transport)), \
             patch('mailbox_config.resolve_proxy', return_value=None):
            result = tools.reply_send(self.root, request)
        self.assertTrue(result['sent'])
        self.assertEqual(transport.login_args, ('owner@example.invalid', 'secret'))
        self.assertEqual(transport.sent[0][1:], ('owner@example.invalid', ['person@example.invalid']))
        self.assertEqual(transport.sent[0][0].get_content(), 'Reply body\n')
        self.assertIsInstance(transport.tls_context, ssl.SSLContext)
        self.assertEqual(transport.tls_context.verify_mode, ssl.CERT_REQUIRED)
        self.assertTrue(json.loads(draft_path.read_text())['sent'])
        with patch.object(tools, '_selected_mailbox') as selected:
            with self.assertRaisesRegex(ValueError, 'already sent'):
                tools.reply_send(self.root, request)
            selected.assert_not_called()

    def test_managed_browser_oauth_can_send_after_smtp_scope_refresh(self):
        draft_folder = self.root / 'reply_drafts'; draft_folder.mkdir()
        draft_path = draft_folder / 'fixture.json'
        draft_path.write_text(json.dumps({'draft': 'Reply body', 'recipient': 'person@example.invalid', 'subject': 'Re: Question', 'sent': False}))
        request = {'confirmed': True, 'draft_path': str(draft_path), 'draft': 'Reply body',
                   'recipient': 'person@example.invalid', 'subject': 'Re: Question', 'mailbox_id': 'selected-id'}
        connection = {'account': 'owner@example.invalid', 'username': 'owner@example.invalid',
                      'host': 'outlook.office365.com', 'mail_provider': 'outlook',
                      'mail_auth': 'oauth2', 'oauth_mode': 'managed',
                      '_oauth_secret_provider': lambda: '{"schema":1}',
                      '_oauth_secret_update': lambda _value: None}
        class FakeSMTP:
            def __init__(self, *args, **kwargs): self.sent = []
            def __enter__(self): return self
            def __exit__(self, *args): return False
            def ehlo(self): pass
            def starttls(self, context=None): pass
            def auth(self, mechanism, callback):
                self.auth_mechanism = mechanism; self.auth_response = callback()
            def send_message(self, message, from_addr=None, to_addrs=None):
                self.sent.append((message, from_addr, to_addrs))
        transport = FakeSMTP()
        with patch.object(tools, '_selected_mailbox', return_value=(connection, '{"schema":1}')), \
             patch.object(tools, '_proxy_smtp_classes', return_value=(lambda *a, **k: transport, lambda *a, **k: transport)), \
             patch('mailbox_config.managed_oauth_token', return_value='outlook-smtp-access') as refresh, \
             patch('mailbox_config.resolve_proxy', return_value=None):
            result = tools.reply_send(self.root, request)
        self.assertTrue(result['sent'])
        refresh.assert_called_once()
        self.assertTrue(refresh.call_args.kwargs['force_refresh'])
        self.assertEqual(transport.auth_mechanism, 'XOAUTH2')
        self.assertIn('Bearer outlook-smtp-access', transport.auth_response)
        self.assertEqual(len(transport.sent), 1)

    def test_paused_mailbox_can_be_selected_without_exposing_keychain_values(self):
        if WINDOWS: self.skipTest('macOS Keychain lookup only')
        import mailbox_config
        raw = {'account': 'owner@example.invalid', 'host': 'imap.gmail.com', 'mail_provider': 'gmail',
               'secret_service': 'BensonMail-IMAP', 'secret_account': 'synthetic-binding', 'enabled': False}
        identity = mailbox_config.mailbox_id(raw)
        config = {'mailboxes': [{'connection': raw, 'enabled': False}]}
        class Chat:
            @staticmethod
            def _config(_root): return config
        with patch.object(tools, '_chat', return_value=Chat), \
             patch('mail_connection_io._keychain_helper', return_value=self.root / 'SaveKeychainSecret'), \
             patch('subprocess.run', return_value=type('Result', (), {'returncode': 0, 'stdout': 'synthetic-secret\n'})()) as keychain:
            connection, secret = tools._selected_mailbox(self.root, config, identity)
        self.assertEqual(secret, 'synthetic-secret')
        self.assertEqual(connection['account'], 'owner@example.invalid')
        self.assertIn('synthetic-binding', keychain.call_args.args[0])
        self.assertNotIn(secret, json.dumps(connection))

    def test_reply_send_rejects_external_draft_before_loading_mailbox(self):
        outside = self.root / 'outside.json'; outside.write_text('{}')
        request = {'confirmed': True, 'draft_path': str(outside), 'draft': 'Reply body',
                   'recipient': 'person@example.invalid', 'subject': 'Re: Question', 'mailbox_id': 'selected-id'}
        with patch.object(tools, '_selected_mailbox') as selected:
            with self.assertRaisesRegex(ValueError, 'existing local reply draft'):
                tools.reply_send(self.root, request)
            selected.assert_not_called()

    def test_reply_send_sanitizes_smtp_errors_and_marks_uncertain_result(self):
        draft_folder = self.root / 'reply_drafts'; draft_folder.mkdir()
        draft_path = draft_folder / 'fixture.json'
        draft_path.write_text(json.dumps({'draft': 'Reply body', 'recipient': 'person@example.invalid', 'subject': 'Re: Question', 'sent': False}))
        request = {'confirmed': True, 'draft_path': str(draft_path), 'draft': 'Reply body',
                   'recipient': 'person@example.invalid', 'subject': 'Re: Question', 'mailbox_id': 'selected-id'}

        class BrokenSMTP:
            def __init__(self, *args, **kwargs): self.submitted = False
            def __enter__(self): return self
            def __exit__(self, *args): return False
            def ehlo(self): pass
            def starttls(self, context=None): pass
            def login(self, user, password): pass
            def send_message(self, *args, **kwargs):
                self.submitted = True
                raise TimeoutError('secret recipient@example.invalid Reply body')
        transport = BrokenSMTP()
        with patch.object(tools, '_selected_mailbox', return_value=({'account': 'owner@example.invalid', 'username': 'owner@example.invalid', 'host': 'imap.gmail.com', 'mail_auth': 'password'}, 'secret')), \
             patch.object(tools, '_proxy_smtp_classes', return_value=(lambda *a, **k: transport, lambda *a, **k: transport)), \
             patch('mailbox_config.resolve_proxy', return_value=None):
            with self.assertRaisesRegex(RuntimeError, 'check Sent mail') as caught:
                tools.reply_send(self.root, request)
        self.assertNotIn('secret', str(caught.exception))
        self.assertNotIn('recipient@example.invalid', str(caught.exception))
        self.assertEqual(json.loads(draft_path.read_text())['send_state'], 'unknown')
        with patch.object(tools, '_selected_mailbox') as selected:
            with self.assertRaisesRegex(ValueError, 'result is uncertain'):
                tools.reply_send(self.root, request)
            selected.assert_not_called()
    def test_usage_database_commits_and_closes_on_success(self):
        with tools._db(self.root) as connection:
            connection.execute("INSERT INTO calls VALUES ('now', 'api', 'sample', 1, 2, NULL, 'USD')")
        with self.assertRaises(tools.sqlite3.ProgrammingError):
            connection.execute('SELECT COUNT(*) FROM calls')
        with tools._db(self.root) as reopened:
            self.assertEqual(reopened.execute('SELECT COUNT(*) FROM calls').fetchone()[0], 1)
        database = self.root / 'usage.sqlite3'
        moved = database.with_suffix('.moved')
        database.rename(moved)
        moved.unlink()
    def test_usage_database_rolls_back_and_closes_on_failure(self):
        with self.assertRaisesRegex(RuntimeError, 'synthetic failure'):
            with tools._db(self.root) as connection:
                connection.execute("INSERT INTO calls VALUES ('now', 'api', 'sample', 1, 2, NULL, 'USD')")
                raise RuntimeError('synthetic failure')
        with self.assertRaises(tools.sqlite3.ProgrammingError):
            connection.execute('SELECT COUNT(*) FROM calls')
        with tools._db(self.root) as reopened:
            self.assertEqual(reopened.execute('SELECT COUNT(*) FROM calls').fetchone()[0], 0)
    def test_usage_database_closes_if_schema_creation_fails(self):
        connection = Mock()
        connection.__enter__ = Mock(return_value=connection)
        connection.__exit__ = Mock(return_value=False)
        connection.execute.side_effect = tools.sqlite3.OperationalError('schema failure')
        with patch.object(tools.sqlite3, 'connect', return_value=connection):
            with self.assertRaisesRegex(tools.sqlite3.OperationalError, 'schema failure'):
                with tools._db(self.root):
                    self.fail('Schema failure must prevent entry')
        connection.close.assert_called_once_with()
    def test_usage_unknown_is_not_zero_and_configured_prices_apply_prospectively(self):
        tools.record_usage('api', 'sample', {'prompt_tokens':100,'completion_tokens':50}, root=self.root)
        before = tools.usage_summary(self.root)
        self.assertIsNone(before['estimated_cost'])
        tools.usage_rates(self.root, {'input_per_million':2,'output_per_million':6,'currency':'USD'})
        tools.record_usage('api', 'sample', {'prompt_tokens':1000000,'completion_tokens':500000}, root=self.root)
        tools.record_usage('codex', '', root=self.root)
        after = tools.usage_summary(self.root)
        self.assertEqual(after['calls'],3); self.assertEqual(after['unknown_usage_calls'],1)
        self.assertEqual(after['estimated_cost'],5)
        self.assertEqual(len(after['groups']),2)
        self.assertIsNone(after['records'][0]['input_tokens'])
        self.assertEqual(json.loads(self.config_path.read_text()),self.config)
    def test_rates_bind_to_configured_provider_base_and_model(self):
        self.config.update(api_model='model-A',api_base='https://api-A.invalid/v1');self.save_config()
        tools.usage_rates(self.root,{'input_per_million':2,'output_per_million':6,'currency':'USD'})
        tools.record_usage('api','model-A',{'prompt_tokens':1000000,'completion_tokens':0},root=self.root,base='https://api-A.invalid/v1')
        tools.record_usage('api','model-B',{'prompt_tokens':1000000,'completion_tokens':0},root=self.root,base='https://api-A.invalid/v1')
        tools.record_usage('api','model-A',{'prompt_tokens':1000000,'completion_tokens':0},root=self.root,base='https://api-B.invalid/v1')
        result=tools.usage_summary(self.root)
        self.assertEqual(result['estimated_cost'],2)
        self.assertIsNone(result['records'][0]['cost']);self.assertIsNone(result['records'][1]['cost'])
    def test_api_records_actual_tokens_without_request_or_response_content(self):
        if WINDOWS:
            from benson_mail import ai_api
        else:
            import ai_api
        response=Mock();response.read.return_value=json.dumps({'choices':[{'message':{'content':'PRIVATE_RESPONSE'}}], 'usage':{'prompt_tokens':12,'completion_tokens':4}}).encode()
        response.__enter__=Mock(return_value=response);response.__exit__=Mock(return_value=False)
        opener=Mock();opener.open.return_value=response
        with patch.object(tools,'_root',return_value=self.root),patch.object(ai_api.urllib.request,'build_opener',return_value=opener):
            result=ai_api.complete('http://localhost/v1','sample','PRIVATE_KEY',[{'role':'user','content':'PRIVATE_BODY'}])
        self.assertEqual(result,'PRIVATE_RESPONSE')
        usage=tools.usage_summary(self.root)
        self.assertEqual(usage['input_tokens'],12);self.assertEqual(usage['output_tokens'],4)
        database=(self.root/'usage.sqlite3').read_bytes()
        for private in (b'PRIVATE_KEY',b'PRIVATE_BODY',b'PRIVATE_RESPONSE'): self.assertNotIn(private,database)
    def test_usage_rejects_negative_nan_and_currency(self):
        for rate in (-1, float('nan'), float('inf'), True, 'bad'):
            with self.subTest(rate=rate), self.assertRaises(ValueError): tools.usage_rates(self.root, {'input_per_million':rate})
        with self.assertRaises(ValueError): tools.usage_rates(self.root, {'currency':'private-code'})
    def test_usage_does_not_sum_different_currencies(self):
        for currency in ('CNY','USD'):
            tools.usage_rates(self.root, {'input_per_million':1,'currency':currency})
            tools.record_usage('api','sample',{'prompt_tokens':1000000,'completion_tokens':0},root=self.root)
        result=tools.usage_summary(self.root)
        self.assertIsNone(result['estimated_cost']); self.assertEqual(len(result['by_currency']),2)
    def test_reply_draft_is_saved_locally_without_changing_mail_or_report(self):
        report_before = self.report.read_bytes(); metadata_before=self.report.with_suffix('.mail.json').read_bytes()
        with patch.object(chat,'_complete',return_value='Dear Sender,\nThank you.') as complete:
            result=tools.dispatch(self.root, {'action':'reply_draft','path':str(self.report),'tone':'brief','language':'es'})
        self.assertFalse(result['sent']);self.assertEqual(result['recipient'],'sender@example.invalid')
        self.assertEqual(result['subject'],'Re: Question'); self.assertTrue(Path(result['path']).is_file())
        system=complete.call_args.args[2][0]['content']
        self.assertIn('Spanish',system);self.assertIn('Never send',system)
        self.assertEqual(self.report.read_bytes(),report_before);self.assertEqual(self.report.with_suffix('.mail.json').read_bytes(),metadata_before)
    def test_multi_summary_joins_titles_in_selection_order_and_preserves_private_sources(self):
        second = self.output / 'second.md'
        second.write_text('Second report')
        second_mail = {**self.mail, 'uid':'9', 'subject':'Second mail', 'mailbox_account':'second@example.invalid', 'body':'Second original body.'}
        second.with_suffix('.mail.json').write_text(json.dumps(second_mail))
        self.config['ui_language'] = 'chinglish'
        self.config['summary_prompt'] = 'Include the shared deadline.'
        self.save_config()
        with patch.object(chat, '_complete', return_value='Combined report') as complete:
            result = tools.dispatch(self.root, {'action':'multi_summary','paths':[str(self.report),str(second)]})
        target = Path(result['path'])
        self.assertEqual(target.relative_to(self.output.resolve()).parts[:2], ('全部邮箱','多选总结'))
        self.assertRegex(target.parent.name, r'^\d{4}-\d{2}-\d{2}$')
        self.assertEqual(target.stem, 'Question,Second mail')
        self.assertEqual(target.read_text(), 'Combined report\n')
        messages = complete.call_args.args[2]
        self.assertIn('Include the shared deadline.', messages[0]['content'])
        self.assertIn('Output language for this report: Chinglish', messages[0]['content'])
        supplied = json.loads(messages[1]['content'])['selected_emails']
        self.assertEqual([item['subject'] for item in supplied], ['Question','Second mail'])
        if WINDOWS:
            from benson_mail.report_metadata import read_metadata
        else:
            from report_metadata import read_metadata
        metadata = read_metadata(self.root, target)
        self.assertTrue(metadata['multi_summary'])
        self.assertEqual(metadata['subject'], target.stem)
        self.assertEqual([source['mailbox_account'] for source in metadata['sources']],
                         ['owner@example.invalid','second@example.invalid'])
        self.assertEqual([source['original_mail']['body'] for source in metadata['sources']],
                         ['Original body fact.','Second original body.'])
    def test_large_multi_summary_uses_model_budget_and_keeps_complete_originals(self):
        second = self.output / 'second.md'
        second.write_text('Second report')
        self.mail['body'] = 'Original complete body ' + 'x' * 70000
        self.report.with_suffix('.mail.json').write_text(json.dumps(self.mail))
        second_mail = {**self.mail, 'uid': '9', 'subject': 'Second mail', 'body': 'Second complete body ' + 'y' * 70000}
        second.with_suffix('.mail.json').write_text(json.dumps(second_mail))
        self.config['summary_prompt'] = 'Keep all dates and amounts.'
        self.save_config()
        original = self.report.with_suffix('.mail.json').read_bytes()
        for advertised in (128000, None):
            with self.subTest(advertised=advertised), patch.object(chat.context_budget, 'advertised_input_budget', return_value=advertised), patch.object(chat, '_complete', return_value='Combined report') as complete:
                result = tools.multi_summary(self.root, {'paths': [str(self.report), str(second)]})
            messages = complete.call_args.args[2]
            self.assertGreater(sum(len(m['content']) for m in messages), 60000)
            self.assertIn('Keep all dates and amounts.', messages[0]['content'])
            supplied = json.loads(messages[1]['content'])['selected_emails']
            self.assertEqual([m['original_mail']['body'] for m in supplied], [self.mail['body'], second_mail['body']])
            self.assertEqual(Path(result['path']).read_text(), 'Combined report\n')
            self.assertEqual(self.report.with_suffix('.mail.json').read_bytes(), original)

    def test_multi_summary_known_model_overflow_does_not_call_ai_or_create_folder(self):
        second = self.output / 'second.md'
        second.write_text('Second report')
        self.mail['body'] = 'x' * 70000
        self.report.with_suffix('.mail.json').write_text(json.dumps(self.mail))
        second.with_suffix('.mail.json').write_text(json.dumps({**self.mail, 'uid': '9', 'subject': 'Second mail'}))
        before = {path: path.read_bytes() for path in self.output.iterdir()}
        with patch.object(chat.context_budget, 'advertised_input_budget', return_value=1000), patch.object(chat, '_complete') as complete:
            with self.assertRaises(ValueError):
                tools.multi_summary(self.root, {'paths': [str(self.report), str(second)]})
        complete.assert_not_called()
        self.assertFalse((self.output / '全部邮箱').exists())
        self.assertEqual({path: path.read_bytes() for path in self.output.iterdir()}, before)

    def test_large_reply_draft_has_no_fixed_character_input_cap(self):
        self.mail['body'] = 'Original complete body ' + 'x' * 70000
        self.report.with_suffix('.mail.json').write_text(json.dumps(self.mail))
        before = self.report.with_suffix('.mail.json').read_bytes()
        for advertised in (64000, None):
            with self.subTest(advertised=advertised), patch.object(chat.context_budget, 'advertised_input_budget', return_value=advertised), patch.object(chat, '_complete', return_value='Reply draft') as complete:
                result = tools.reply_draft(self.root, {'path': str(self.report)})
            supplied = json.loads(complete.call_args.args[2][1]['content'])
            self.assertEqual(supplied['original_mail']['body'], self.mail['body'])
            self.assertFalse(result['sent'])
            self.assertEqual(self.report.with_suffix('.mail.json').read_bytes(), before)

    def test_multi_summary_filename_caps_joined_titles_at_64_characters(self):
        self.assertEqual(
            tools._multi_summary_filename(['1日的安排', '2日的安排', '午饭前买菜', '3日的安排']),
            '1日的安排,2日的安排,午饭前买菜,3日的安排')
        value = tools._multi_summary_filename(['A'*40, 'B'*40])
        self.assertEqual(len(value),64)
        self.assertTrue(value.endswith('-'))
        self.assertIn(',', value)
    def test_multi_summary_rejects_missing_original_before_calling_ai(self):
        second = self.output / 'second.md'; second.write_text('Missing metadata report')
        with patch.object(chat, '_complete') as complete:
            with self.assertRaises(ValueError):
                tools.dispatch(self.root, {'action':'multi_summary','paths':[str(self.report),str(second)]})
        complete.assert_not_called()
    def test_multi_summary_rejects_linked_output_folder_before_calling_ai(self):
        second = self.output / 'second.md'; second.write_text('Second report')
        second.with_suffix('.mail.json').write_text(json.dumps({**self.mail, 'uid':'9', 'subject':'Second'}))
        outside = self.root / 'outside'; outside.mkdir()
        (self.output / '全部邮箱').symlink_to(outside, target_is_directory=True)
        with patch.object(chat, '_complete') as complete:
            with self.assertRaisesRegex(ValueError, 'symbolic links or junctions'):
                tools.dispatch(self.root, {'action':'multi_summary','paths':[str(self.report),str(second)]})
        complete.assert_not_called()
    def test_edited_reply_draft_persists_but_cannot_write_arbitrary_files(self):
        with patch.object(chat,'_complete',return_value='Initial draft'):
            draft=tools.reply_draft(self.root,{'path':str(self.report)})
        result=tools.draft_save(self.root,{'draft_path':draft['path'],'draft':'Edited reply'})
        self.assertEqual(result['draft'],'Edited reply');self.assertFalse(result['sent'])
        self.assertEqual(json.loads(Path(draft['path']).read_text())['draft'],'Edited reply')
        with self.assertRaises(ValueError): tools.draft_save(self.root,{'draft_path':str(self.config_path),'draft':'cannot overwrite config'})
    def test_reply_missing_original_and_oversized_context_do_not_call_ai(self):
        self.report.with_suffix('.mail.json').unlink()
        with patch.object(chat,'_complete') as complete, self.assertRaises(ValueError): tools.reply_draft(self.root, {'path':str(self.report)})
        complete.assert_not_called()
        self.mail['body']='x'*61000;self.report.with_suffix('.mail.json').write_text(json.dumps(self.mail))
        with patch.object(chat.context_budget, 'advertised_input_budget', return_value=1000), patch.object(chat,'_complete') as complete, self.assertRaises(ValueError):
            tools.reply_draft(self.root, {'path':str(self.report)})
        complete.assert_not_called()
        self.assertFalse((self.root / 'reply_drafts').exists())
    def test_sources_have_real_pages_and_translated_labels(self):
        for language, expected in (('zh','原邮件正文'),('en','Original email body'),('es','Cuerpo del correo original')):
            self.config['ui_language']=language;self.save_config()
            result=tools.report_sources(self.root,str(self.report))
            self.assertEqual(result['sources'][0]['label'],expected)
            self.assertEqual([source['id'] for source in result['sources']],['mail.body','attachment.1.p1','attachment.1.p2'])
            self.assertIn('Second page fact',result['sources'][2]['text'])
            self.assertIn('document.pdf',result['sources'][2]['label'])
    def test_question_context_uses_original_and_never_generated_report(self):
        self.report.write_text('WRONG_GENERATED_REPORT: invoice is 9999')
        self.mail['body']='Original invoice is 1500'
        self.report.with_suffix('.mail.json').write_text(json.dumps(self.mail))
        with patch.object(chat,'_complete',return_value='1500 [mail.body]') as complete:
            result=chat.chat_send(self.root,str(self.report),'What is the invoice amount?')
        messages=complete.call_args.args[2]
        supplied=json.dumps(messages)
        self.assertIn('Original invoice is 1500',supplied)
        self.assertNotIn('WRONG_GENERATED_REPORT',supplied)
        self.assertEqual(result['answer'],'1500')
    def test_chat_history_hides_legacy_internal_source_tags(self):
        result=chat._view({'messages':[{'role':'assistant','content':'Fact [mail.body] [attachment.1, page:2]'}],
                           'summary':'Earlier fact [mail.body]'})
        self.assertEqual(result['messages'][0]['content'],'Fact')
        self.assertEqual(result['summary'],'Earlier fact')
    def test_source_missing_original_requires_retrieval_not_report_fallback(self):
        self.report.with_suffix('.mail.json').unlink()
        result=tools.report_sources(self.root,str(self.report))
        self.assertFalse(result['available']);self.assertEqual(result['sources'],[])
        self.assertIn('Retrieve the original email',result['limitation'])
        self.assertNotIn('can be discussed',result['limitation'])
    def test_legacy_blocked_report_detection_only_checks_first_body_line(self):
        self.report.write_text('邮件编号：8\n邮箱标识：fixture\n\n## 被屏蔽邮件原文\n\n原始邮件', encoding='utf-8')
        self.assertTrue(tools._is_blocked_original_report(self.report, {}))
        self.report.write_text('邮件编号：8\n邮箱标识：fixture\n\n## 邮件报告\n\n引用内容：\n## 被屏蔽邮件原文', encoding='utf-8')
        self.assertFalse(tools._is_blocked_original_report(self.report, {}))
    def test_resummary_preserves_original_sidecar_and_unread_attachment_limits(self):
        self.config['ui_language'] = 'chinglish'
        self.save_config()
        self.mail['attachments']=[{'name':'scan.pdf','text':'[page:1]\n[Scanned page: no text layer. OCR unavailable; contents were not read.]'}]
        sidecar=self.report.with_suffix('.mail.json');sidecar.write_text(json.dumps(self.mail));before=sidecar.read_bytes()
        with patch.object(chat,'_complete',return_value='New report [mail.body]') as complete:
            chat.report_retry(self.root,str(self.report))
        self.assertNotIn('[mail.body]',self.report.read_text())
        self.assertEqual(sidecar.read_bytes(),before)
        prompt=complete.call_args.args[2]
        self.assertIn('contents were not read',json.dumps(prompt))
        self.assertIn('Do not expose internal source IDs',prompt[0]['content'])
        self.assertIn('Output language for this report: Chinglish',prompt[0]['content'])
        self.assertNotIn('cite factual claims',prompt[0]['content'])
    def test_empty_diagnostic_destination_does_not_create_cwd_export(self):
        for destination in ('','   '):
            with self.assertRaises(ValueError): tools.diagnostics_export(self.root,destination)
    def test_question_without_original_never_calls_ai(self):
        self.report.with_suffix('.mail.json').unlink()
        with patch.object(chat,'_complete') as complete, self.assertRaises(ValueError):
            chat.chat_send(self.root,str(self.report),'What does the original say?')
        complete.assert_not_called()
    def test_report_sources_reject_outside_paths(self):
        outside=self.root/'outside.md';outside.write_text('private')
        with self.assertRaises(ValueError): tools.report_sources(self.root,str(outside))
    def test_diagnostic_export_has_version_and_safe_structured_error_not_sensitive_content(self):
        self.config.update(api_key='PRIVATE_API_KEY',api_base='https://PRIVATE_HOST.invalid',mailboxes=[{'account':'PRIVATE_ACCOUNT'}]);self.save_config()
        (self.root/'log.txt').write_text('PRIVATE_MAIL_BODY PRIVATE_KEY')
        tools.record_diagnostic(self.root,'mail_check',TimeoutError('PRIVATE_ACCOUNT PRIVATE_TOKEN timed out /private/path'))
        result=tools.diagnostics_export(self.root,str(self.root/'export.zip'))
        self.assertEqual(Path(result['path']).resolve(),(self.root/'export.zip').resolve())
        with zipfile.ZipFile(result['path']) as archive:
            combined=''.join(archive.read(name).decode() for name in archive.namelist())
            summary=json.loads(archive.read('diagnostics.json'))
        for marker in ('PRIVATE_', 'sender@example.invalid', 'Original body fact', 'First page fact'):
            self.assertNotIn(marker,combined)
        self.assertIn('app_version',summary);self.assertEqual(summary['last_error']['category'],'timeout')
        self.assertEqual(summary['last_error']['type'],'TimeoutError')
    def test_diagnostic_export_revalidates_every_cached_error_value(self):
        private='PRIVATE_SECRET_TOKEN'
        (self.root/'last-diagnostic.json').write_text(json.dumps({'at':private,'stage':private,'type':private,'category':private,'http_code':private,'extra':private}))
        result=tools.diagnostics_export(self.root,str(self.root/'safe.zip'))
        with zipfile.ZipFile(result['path']) as archive:
            text=archive.read('diagnostics.json').decode()
        self.assertNotIn(private,text)
        value=json.loads(text)['last_error']
        self.assertEqual(value,{'stage':'operation','type':'Error','category':'other','http_code':None})
    def test_diagnostic_export_never_overwrites_existing_file(self):
        target=self.root/'existing.zip';target.write_bytes(b'existing')
        with self.assertRaises(FileExistsError): tools.diagnostics_export(self.root,str(target))
        self.assertEqual(target.read_bytes(),b'existing')
    def mailbox(self):
        client=Mock();client.response.return_value=('UIDVALIDITY',[b'12']);client.uid.return_value=('OK',[b'7 8 9'])
        return client
    def test_history_preview_count_has_no_ai_or_body_fetch_then_queue_is_confirmed(self):
        client=self.mailbox()
        client.uid.side_effect=[
            ('OK',[b'7 8 9']),
            ('OK',[
                (b'7 (UID 7 INTERNALDATE "01-Oct-2026 10:00:00 +0000" BODY[HEADER.FIELDS (SUBJECT FROM DATE)] {45}',
                 b'Subject: First historical message\r\nFrom: Sender <sender@example.invalid>\r\nDate: Thu, 01 Oct 2026 10:00:00 +0000\r\n\r\n'),
                (b'9 (UID 9 INTERNALDATE "03-Oct-2026 10:00:00 +0000" BODY[HEADER.FIELDS (SUBJECT FROM DATE)] {42}',
                 b'Subject: Second historical message\r\nFrom: Other <other@example.invalid>\r\n\r\n'),
            ]),
        ]
        profile={'account':'owner@example.invalid','host':'imap.example.invalid'}
        identifier='fixture'
        if WINDOWS:
            from benson_mail.mailbox_config import mailbox_id
            identifier=mailbox_id(profile);self.mail['mailbox_key']=identifier
            self.report.with_suffix('.mail.json').write_text(json.dumps(self.mail))
        with patch.object(tools,'_mailbox',return_value=(identifier,client)),patch.object(chat,'_complete') as complete:
            preview=tools.history_preview(self.root,{'from':'2026-10-01','to':'2026-10-10'})
            self.assertEqual(preview['count'],2);self.assertEqual(preview['already_summarized'],1)
            self.assertEqual([m['subject'] for m in preview['messages']],['First historical message','Second historical message'])
            self.assertEqual(preview['messages'][0]['sender'],'Sender <sender@example.invalid>')
            self.assertIn('2026-10-01',preview['messages'][0]['received_at'])
            self.assertFalse((self.root/'history_queue'/f'{identifier}.json').exists())
            result=tools.history_start(self.root,{'preview_id':preview['preview_id'],'selected_uids':[7]})
            complete.assert_not_called()
            self.assertEqual(result['queued'],1)
        self.assertEqual([call.args[0] for call in client.uid.call_args_list],['search','fetch'])
        saved=[]
        applied={}
        tools.consume_history(self.root,identifier,'12',lambda uids, policies:(saved.extend(uids),applied.update(policies)))
        self.assertEqual(saved,[7]);self.assertFalse((self.root/'history_queue'/f'{identifier}.json').exists())
        self.assertEqual(applied, {'7':True})

    def test_history_queue_roundtrips_apply_policy_for_each_uid(self):
        profile={'account':'owner@example.invalid','host':'imap.example.invalid'}
        from mailbox_config import mailbox_id
        identifier=mailbox_id(profile)
        for apply_policy in (True, False):
            client=self.mailbox()
            client.uid.side_effect=[
                ('OK',[b'7']),
                ('OK',[(b'7 (UID 7 INTERNALDATE "01-Oct-2026 10:00:00 +0000" BODY[HEADER.FIELDS (SUBJECT FROM DATE X-SPAM-FLAG X-SPAM-STATUS X-JUNK-STATUS)] {40}',
                        b'Subject: Queue policy\r\nFrom: Sender <sender@example.invalid>\r\n\r\n')]),
            ]
            with patch.object(tools,'_mailbox',return_value=(identifier,client)):
                preview=tools.history_preview(self.root,{'from':'2026-10-01','to':'2026-10-10','apply_mail_policy':apply_policy})
                tools.history_start(self.root,{'preview_id':preview['preview_id'],'selected_uids':[7]})
            queue=self.root/'history_queue'/f'{identifier}.json'
            self.assertEqual(json.loads(queue.read_text())['apply_mail_policy_by_uid'], {'7':apply_policy})
            received=[]
            tools.consume_history(self.root,identifier,'12',lambda uids, policies:received.append((uids,policies)))
            self.assertEqual(received, [([7], {'7':apply_policy})])
    def test_history_preview_applies_sender_rules_by_default_but_can_bypass(self):
        from mail_policy import policy_save
        policy_save(self.root, {'mode':'blacklist','addresses':['other@example.invalid'],'skip_spam':False})
        client=self.mailbox()
        client.uid.side_effect=[
            ('OK',[b'9']),
            ('OK',[(b'9 (UID 9 FLAGS () INTERNALDATE "03-Oct-2026 10:00:00 +0000" BODY[HEADER.FIELDS (SUBJECT FROM DATE X-SPAM-FLAG X-SPAM-STATUS X-JUNK-STATUS)] {58}',
                    b'Subject: Blocked subject\r\nFrom: Other <other@example.invalid>\r\n\r\n')]),
            ('OK',[b'9']),
            ('OK',[(b'9 (UID 9 FLAGS () INTERNALDATE "03-Oct-2026 10:00:00 +0000" BODY[HEADER.FIELDS (SUBJECT FROM DATE X-SPAM-FLAG X-SPAM-STATUS X-JUNK-STATUS)] {58}',
                    b'Subject: Blocked subject\r\nFrom: Other <other@example.invalid>\r\n\r\n')]),
        ]
        with patch.object(tools,'_mailbox',return_value=('fixture',client)):
            filtered=tools.history_preview(self.root,{'from':'2026-10-01','to':'2026-10-10'})
            self.assertTrue(filtered['apply_mail_policy'])
            self.assertEqual(filtered['count'],0)
            self.assertEqual(filtered['policy_skipped'],1)
            bypassed=tools.history_preview(self.root,{'from':'2026-10-01','to':'2026-10-10','apply_mail_policy':False})
            self.assertFalse(bypassed['apply_mail_policy'])
            self.assertEqual(bypassed['policy_skipped'],0)
            self.assertEqual([item['uid'] for item in bypassed['messages']],[9])
        self.assertIn('BODY.PEEK[HEADER.FIELDS',client.uid.call_args_list[3].args[2])

    def test_history_preview_applies_explicit_spam_flags(self):
        from mail_policy import policy_save
        policy_save(self.root, {'mode':'blacklist','addresses':[],'skip_spam':True})
        client=self.mailbox()
        client.uid.side_effect=[
            ('OK',[b'9']),
            ('OK',[(b'9 (UID 9 FLAGS (\\Seen \\Junk) INTERNALDATE "03-Oct-2026 10:00:00 +0000" BODY[HEADER.FIELDS (SUBJECT FROM DATE X-SPAM-FLAG X-SPAM-STATUS X-JUNK-STATUS)] {76}',
                    b'Subject: Spam subject\r\nFrom: Sender <sender@example.invalid>\r\nX-Spam-Flag: YES\r\n\r\n')]),
        ]
        with patch.object(tools,'_mailbox',return_value=('fixture',client)):
            preview=tools.history_preview(self.root,{'from':'2026-10-01','to':'2026-10-10'})
        self.assertEqual(preview['count'],0)
        self.assertEqual(preview['policy_skipped'],1)
        fetch_args=client.uid.call_args_list[1].args[2]
        self.assertIn('FLAGS',fetch_args)
        self.assertIn('BODY.PEEK[HEADER.FIELDS',fetch_args)
        self.assertNotIn('BODY.PEEK[]',fetch_args)
    def test_history_queue_rejects_empty_selection(self):
        client=self.mailbox()
        profile={'account':'owner@example.invalid','host':'imap.example.invalid'}
        identifier='fixture'
        if WINDOWS:
            from mailbox_config import mailbox_id
            identifier=mailbox_id(profile)
        else:
            from mailbox_config import mailbox_id
            identifier=mailbox_id(profile)
        with patch.object(tools,'_mailbox',return_value=(identifier,client)):
            preview_path=self.root/'history_previews';preview_path.mkdir()
            token='a'*32
            (preview_path/(token+'.json')).write_text(json.dumps({
                'preview_id':token,'mailbox_id':identifier,'uidvalidity':'12','uids':[7],
                'created_at':tools.datetime.now(tools.timezone.utc).isoformat()
            }))
            with self.assertRaisesRegex(ValueError,'Select at least one'):
                tools.history_start(self.root,{'preview_id':token,'selected_uids':[]})
        self.assertFalse((self.root/'history_queue').exists())
    def test_legacy_history_dedup_compares_contents_never_just_filename(self):
        original=dict(self.mail, received='2026-10-01T10:00:00+08:00')
        original.pop('uid',None);original.pop('uidvalidity',None);original.pop('mailbox_key',None)
        self.report.with_suffix('.mail.json').write_text(json.dumps(original))
        incoming=dict(original,historical=True,uid='8',uidvalidity='12',mailbox_key='fixture')
        self.assertEqual(Path(tools.existing_history_report(self.root,incoming)),self.report)
        incoming['body']='Different source body with same subject and timestamp'
        self.assertIsNone(tools.existing_history_report(self.root,incoming))
    def test_history_uidvalidity_change_cannot_queue_old_messages(self):
        client=self.mailbox()
        with patch.object(tools,'_mailbox',return_value=('fixture',client)):
            preview=tools.history_preview(self.root,{'from':'2026-10-01','to':'2026-10-10'})
            client.response.return_value=('UIDVALIDITY',[b'13'])
            with self.assertRaises(ValueError): tools.history_start(self.root,{'preview_id':preview['preview_id']})
        self.assertFalse((self.root/'history_queue').exists())
    def test_history_queue_retained_if_pending_progress_cannot_be_persisted(self):
        target=self.root/'history_queue'/'fixture.json';target.parent.mkdir();target.write_text('{"uidvalidity":"12","uids":[7]}')
        with self.assertRaises(OSError): tools.consume_history(self.root,'fixture','12',Mock(side_effect=OSError('disk full')))
        self.assertTrue(target.is_file())
    def test_history_reversed_dates_and_path_token_cannot_read_arbitrary_files(self):
        with patch.object(tools,'_mailbox') as mailbox, self.assertRaises(ValueError): tools.history_preview(self.root,{'from':'2026-10-10','to':'2026-10-01'})
        mailbox.assert_not_called()
        with self.assertRaises(ValueError): tools.history_start(self.root,{'preview_id':'../../config'})
    def test_pdf_actual_text_has_page_markers_and_scanned_pages_are_explicit(self):
        from pypdf import PdfWriter
        writer=PdfWriter();writer.add_blank_page(width=100,height=100)
        buffer=io.BytesIO();writer.write(buffer)
        with patch.object(reader,'_native_ocr',return_value=None),patch.object(reader,'_executable',return_value=None):
            result=reader.enhanced_text('scan.pdf',buffer.getvalue())
        self.assertIn('[page:1]',result);self.assertIn('no text layer',result)
    def test_image_uses_native_ocr_and_cannot_execute_attachments(self):
        with patch.object(reader,'_native_ocr',return_value='[OCR text; recognition may contain errors]\nHello') as native:
            result=reader.enhanced_text('photo.png',b'synthetic-image')
        self.assertIn('[image:1]',result);self.assertIn('Hello',result);native.assert_called_once()
        self.assertIsNone(reader.enhanced_text('program.exe',b'MZ'))

if __name__=='__main__': unittest.main()
