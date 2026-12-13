import sys
from pathlib import Path
sys.path.insert(0,str(Path(__file__).resolve().parents[1]/'Runtime'))
import eml_tools as eml
import assistant_tools as tools
import mail_agent_rules as rules
import gmail_api as gmail
import base64
from email import policy
from email.message import EmailMessage
from email.parser import BytesParser
import json
from pathlib import Path
import tempfile
import unittest
from unittest.mock import Mock, patch


class EmlToolsTests(unittest.TestCase):
    def setUp(self):
        self.temp=tempfile.TemporaryDirectory();self.root=Path(self.temp.name)
        self.path=self.root/'template.eml'
        message=EmailMessage()
        message['From']='old@example.com';message['To']='old-to@example.com';message['Cc']='hidden@example.com';message['Bcc']='secret@example.com'
        message['Subject']='Template subject';message['Message-ID']='<original@example.com>'
        message.set_content('Plain body')
        message.add_alternative('<html><body><b>Rich body</b><img src="cid:logo"></body></html>',subtype='html')
        message.add_attachment(b'file-content',maintype='application',subtype='octet-stream',filename='test.bin')
        self.raw=message.as_bytes();self.path.write_bytes(self.raw)
    def tearDown(self):self.temp.cleanup()
    def test_snapshot_and_compose_preserve_mime_but_replace_envelope_headers(self):
        template,message=eml.snapshot(self.root,self.path)
        self.path.write_text('changed')
        composed=eml.compose(self.root,template,'sender@example.com','recipient@example.com','Reviewed subject','Plain body')
        self.assertEqual(composed['From'],'sender@example.com')
        self.assertEqual(composed['To'],'recipient@example.com')
        self.assertEqual(composed['Subject'],'Reviewed subject')
        self.assertIsNone(composed['Cc']);self.assertIsNone(composed['Bcc'])
        self.assertNotEqual(composed['Message-ID'],'<original@example.com>')
        self.assertIn('<b>Rich body</b>',composed.get_body(preferencelist=('html',)).get_content())
        attachment=next(composed.iter_attachments());self.assertEqual(attachment.get_payload(decode=True),b'file-content')
    def test_editing_body_replaces_html_and_plain_not_attachments(self):
        template,_=eml.snapshot(self.root,self.path)
        composed=eml.compose(self.root,template,'sender@example.com','recipient@example.com','Edited','New <body>')
        self.assertEqual(composed.get_body(preferencelist=('plain',)).get_content(),'New <body>\n')
        self.assertIn('New &lt;body&gt;',composed.get_body(preferencelist=('html',)).get_content())
        self.assertEqual(next(composed.iter_attachments()).get_payload(decode=True),b'file-content')
    def test_export_uses_exact_immutable_bytes_and_requires_explicit_overwrite(self):
        cache=eml.cache_original(self.root,self.raw)
        self.assertEqual(eml.original_bytes(self.root,{'raw_eml_path':cache}),self.raw)
        destination=self.root/'export.eml';eml.export_bytes(self.raw,destination)
        self.assertEqual(destination.read_bytes(),self.raw)
        with self.assertRaises(FileExistsError):eml.export_bytes(self.raw,destination)
        eml.export_bytes(self.raw,destination,overwrite=True)
    def test_old_uid_cache_is_not_exported_for_a_different_message(self):
        folder=self.root/'mail_watch'/'123';folder.mkdir(parents=True);(folder/'message.eml').write_bytes(self.raw)
        self.assertIsNone(eml.original_bytes(self.root,{'uid':'123','message_id':'different@example.com'}))
        self.assertEqual(eml.original_bytes(self.root,{'uid':'123','message_id':'original@example.com'}),self.raw)
    def test_mime_attachment_limits_include_added_files(self):
        template,_=eml.snapshot(self.root,self.path)
        with self.assertRaisesRegex(ValueError,'10 files'):
            eml.compose(self.root,template,'sender@example.com','recipient@example.com','Subject','Plain body',[(str(i),b'x') for i in range(10)])
    def test_import_and_manual_save_keep_template_without_ai(self):
        with patch.object(tools,'reply_context',return_value={'recipient':'reply@example.com','subject':'Re: Original','report':'report'}),patch.object(tools._chat(),'_complete',side_effect=AssertionError('No AI')):
            result=tools.reply_import_eml(self.root,{'eml_path':str(self.path),'report_path':'report'})
        self.assertEqual(result['recipient'],'reply@example.com')
        self.assertEqual(result['imported_attachments'],['test.bin'])
        self.assertEqual(result['attachments'],[])
        saved=tools.draft_save(self.root,{'draft_path':result['path'],'draft':'Edited body','recipient':'final@example.com','subject':'Final'})
        self.assertEqual(saved['eml_template'],result['eml_template'])
        self.assertEqual(saved['draft'],'Edited body')
    def test_imported_attachment_only_can_save_and_send_without_placeholder_body(self):
        message=EmailMessage();message['Subject']='Attachment only'
        message.add_attachment(b'only',maintype='application',subtype='octet-stream',filename='only.bin')
        self.path.write_bytes(message.as_bytes())
        result=tools.reply_import_eml(self.root,{'eml_path':str(self.path)})
        self.assertEqual(result['draft'],'')
        request={'draft_path':result['path'],'draft':'','recipient':'recipient@example.com','subject':'Attachment only'}
        tools.draft_save(self.root,request)
        transport=Mock();transport.__enter__=Mock(return_value=transport);transport.__exit__=Mock(return_value=False)
        connection={'host':'imap.163.com','account':'sender@example.com','mail_auth':'password','proxy_mode':'direct'}
        with patch.object(tools._chat(),'_config',return_value={}),patch.object(tools,'_selected_mailbox',return_value=(connection,'secret')),patch.object(tools,'_proxy_smtp_classes',return_value=(Mock(return_value=transport),Mock(return_value=transport))):
            sent=tools.reply_send(self.root,{**request,'mailbox_id':'fixture','confirmed':True})
        self.assertTrue(sent['sent'])
        actual=transport.send_message.call_args.args[0]
        self.assertEqual(next(actual.iter_attachments()).get_payload(decode=True),b'only')
    def test_gmail_sends_composed_mime_message(self):
        template,_=eml.snapshot(self.root,self.path)
        message=eml.compose(self.root,template,'sender@example.com','recipient@example.com','Subject','Plain body')
        with patch.object(gmail,'_request',return_value={'id':'1'}) as request:
            gmail.send_message('token','sender@example.com','recipient@example.com','Subject','Plain body',message=message)
        encoded=request.call_args.kwargs['body']['raw'];raw=base64.urlsafe_b64decode(encoded+'='*((4-len(encoded)%4)%4))
        parsed=BytesParser(policy=policy.default).parsebytes(raw)
        self.assertEqual(next(parsed.iter_attachments()).get_payload(decode=True),b'file-content')
    def test_rule_eml_mode_is_snapshotted_and_does_not_use_ai(self):
        row={'enabled':True,'field':'sender','comparison':'equals','value':'person@example.com','action':'reply',
             'reply_mode':'eml','reply_eml_path':str(self.path),'remind':False}
        result=rules.dispatch(self.root,{}, {'op':'rules_save','rules':[row]}, [])
        selected=result['rules'][0]
        self.assertNotEqual(selected['reply_eml_path'],str(self.path))
        self.path.unlink()
        message={'mailbox_key':'box','uidvalidity':'1','uid':'2','mailbox_account':'owner@example.com','sender':'person@example.com','subject':'Incoming'}
        with patch.object(rules.chat,'_config',return_value={}),patch.object(rules,'send') as send,patch.object(rules.chat,'_complete',side_effect=AssertionError('No AI')):
            rules.apply(self.root,message,b'From: person@example.com\r\n\r\nIncoming',lambda *a:None,lambda:None)
        entry=send.call_args.args[2]
        self.assertEqual(entry['subject'],'Template subject')
        self.assertEqual(entry['recipient'],'person@example.com')
        self.assertEqual(entry['imported_attachments'],['test.bin'])
    def test_report_export_batch_keeps_identical_titles_and_exact_bytes(self):
        cache=eml.cache_original(self.root,self.raw)
        metadata={'subject':'Same title','raw_eml_path':cache}
        chat=tools._chat()
        with patch.object(chat,'_config',return_value={}),patch.object(chat,'_report',side_effect=lambda root,path,config:Path(path)),patch.object(tools,'read_metadata',return_value=metadata):
            result=tools._dispatch(self.root,{'action':'batch_report_action','operation':'export_eml','paths':['first.md','second.md'],'directory':str(self.root)})
        self.assertEqual(len(result['completed']),2);self.assertEqual(result['failures'],[])
        self.assertEqual([Path(f).name for f in result['files']],['Same title.eml','Same title-2.eml'])
        self.assertTrue(all(Path(f).read_bytes()==self.raw for f in result['files']))

    def test_gmail_fetch_requests_complete_raw_message(self):
        mailbox=gmail.GmailMailbox('synthetic-token');mailbox._ids={'123':'7b'}
        response={'raw':base64.urlsafe_b64encode(self.raw).decode(),'internalDate':'0','labelIds':[]}
        with patch.object(gmail,'_request',return_value=response) as request:
            status,rows=mailbox.uid('fetch','123','(UID BODY.PEEK[])')
        self.assertEqual(status,'OK');self.assertEqual(rows[0][1],self.raw)
        self.assertEqual(request.call_args.args[2],{'format':'raw'})

    def test_gmail_header_fetch_uses_fields_argument_and_metadata(self):
        mailbox=gmail.GmailMailbox('synthetic-token');mailbox._ids={'123':'7b'}
        response={'payload':{'headers':[{'name':'Subject','value':'Header only'}]},'internalDate':'0','labelIds':[]}
        with patch.object(gmail,'_request',return_value=response) as request:
            status,rows=mailbox.uid('fetch','123','(UID BODY.PEEK[HEADER.FIELDS (SUBJECT FROM DATE)])')
        self.assertEqual(request.call_args.args[2]['format'],'metadata')
        self.assertEqual(BytesParser(policy=policy.default).parsebytes(rows[0][1])['Subject'],'Header only')
