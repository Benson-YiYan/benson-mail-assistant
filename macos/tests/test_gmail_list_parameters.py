import sys
from pathlib import Path
sys.path.insert(0,str(Path(__file__).resolve().parents[1]/'Runtime'))
import gmail_api as gmail
import unittest
from unittest.mock import patch

class GmailListParametersTests(unittest.TestCase):
    def mailbox(self):
        box = gmail.GmailMailbox('synthetic-token')
        box.selected = 'Label_123'
        return box

    def test_all_uses_label_parameter_without_query(self):
        box=self.mailbox()
        with patch.object(gmail,'_request',return_value={'messages':[{'id':'abc'}]}) as request:
            status,ids=box.uid('search',None,'ALL')
        self.assertEqual(status,'OK')
        self.assertEqual(ids,[b'2748'])
        params=request.call_args.args[2]
        self.assertEqual(params['labelIds'],['Label_123'])
        self.assertNotIn('q',params)

    def test_dates_and_pagination_preserve_label(self):
        box=self.mailbox()
        pages=[{'messages':[{'id':'abc'}],'nextPageToken':'next'}, {'messages':[{'id':'abd'}]}]
        with patch.object(gmail,'_request',side_effect=pages) as request:
            box.uid('search',None,'SINCE','01-Dec-2026','BEFORE','11-Dec-2026')
        for call in request.call_args_list:
            params=call.args[2]
            self.assertEqual(params['labelIds'],['Label_123'])
            self.assertNotIn('labelId:',params['q'])
            self.assertIn('after:2026-12-01',params['q'])
            self.assertIn('before:2026-12-11',params['q'])
        self.assertEqual(request.call_args.args[2]['pageToken'],'next')

    def test_unselected_label_fails_without_network(self):
        box=gmail.GmailMailbox('synthetic-token')
        with patch.object(gmail,'_request') as request:
            with self.assertRaisesRegex(ValueError,'Select a Gmail label'):
                box.uid('search',None,'ALL')
        request.assert_not_called()

    def test_connection_test_uses_same_label_filter(self):
        box=self.mailbox()
        with patch.object(gmail,'_request',return_value={}) as request:
            box.verify_messages()
        self.assertEqual(request.call_args.args[2],{'labelIds':['Label_123'],'maxResults':1})
