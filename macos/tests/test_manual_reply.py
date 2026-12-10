import sys
from pathlib import Path
sys.path.insert(0,str(Path(__file__).resolve().parents[1]/'Runtime'))
import assistant_tools as tools
import json
import tempfile
import unittest
from pathlib import Path
from unittest.mock import patch

class ManualReplyTests(unittest.TestCase):
    def setUp(self):
        self.temp=tempfile.TemporaryDirectory();self.root=Path(self.temp.name)
        self.report=self.root/'report.md';self.report.write_text('report')
        chat=tools._chat()
        self.patches=[patch.object(chat,'_config',return_value={}),
                      patch.object(chat,'_report',return_value=self.report),
                      patch.object(chat,'read_metadata',return_value={'sender':'Sender <sender@example.com>','reply_to':'reply@example.com','subject':'Question'}),
                      patch.object(chat,'_complete',side_effect=AssertionError('Manual reply must not call AI'))]
        for p in self.patches:p.start()
    def tearDown(self):
        for p in reversed(self.patches):p.stop()
        self.temp.cleanup()
    def test_reply_headers_available_without_ai(self):
        result=tools.reply_context(self.root,{'path':str(self.report)})
        self.assertEqual(result['recipient'],'reply@example.com')
        self.assertEqual(result['subject'],'Re: Question')
    def test_manual_draft_can_be_created_saved_and_prepared_for_send(self):
        request={'report_path':str(self.report),'draft_path':'','draft':'Handwritten reply',
                 'recipient':'recipient@example.com','subject':'My subject','attachments':[]}
        result=tools.draft_save(self.root,request)
        self.assertTrue(Path(result['path']).is_file())
        self.assertTrue(result['interactive_compose'])
        self.assertEqual(result['draft'],'Handwritten reply')
        saved=tools.draft_save(self.root,{**request,'draft_path':result['path'],'draft':'Edited'})
        self.assertEqual(saved['path'],result['path'])
        self.assertEqual(saved['draft'],'Edited')
    def test_cannot_rewrite_sent_draft(self):
        request={'report_path':str(self.report),'draft_path':'','draft':'Reply','recipient':'recipient@example.com','subject':'Subject'}
        result=tools.draft_save(self.root,request)
        path=Path(result['path']);data=json.loads(path.read_text());data['sent']=True;path.write_text(json.dumps(data))
        with self.assertRaisesRegex(ValueError,'already sent'):
            tools.draft_save(self.root,{**request,'draft_path':str(path)})
    def test_blank_body_does_not_create_a_draft(self):
        with self.assertRaises(ValueError):
            tools.draft_save(self.root,{'report_path':str(self.report),'draft':'   '})
        self.assertFalse(list((self.root/'reply_drafts').glob('*.json')))
