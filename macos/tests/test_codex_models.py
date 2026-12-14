import sys
from pathlib import Path
sys.path.insert(0,str(Path(__file__).resolve().parents[1]/"Runtime"))
import ai_probe as probe
import codex_models as models
import cli_diagnostics as diagnostics
import json
import subprocess
import sys
import tempfile
import unittest
from pathlib import Path
from unittest.mock import patch


class CodexModelProtocolTests(unittest.TestCase):
    def run_server(self, script, timeout=2):
        real_popen = subprocess.Popen
        with tempfile.TemporaryDirectory() as directory:
            child = Path(directory)/'server.py'
            child.write_text(script)
            requests = Path(directory)/'requests.jsonl'
            processes = []
            def spawn(command, **kwargs):
                self.assertEqual(command[-1], 'app-server')
                kwargs.pop('creationflags', None)
                process = real_popen([sys.executable, '-u', str(child), str(requests)], **kwargs)
                processes.append(process)
                return process
            with patch.object(models.subprocess, 'Popen', side_effect=spawn), patch.object(models.subprocess, 'CREATE_NO_WINDOW', 0, create=True):
                if models.__package__:
                    result = models.list_models({'codex_command':['synthetic-codex']}, timeout=timeout)
                else:
                    with patch('runtime_paths.codex_executable', return_value='synthetic-codex'):
                        result = models.list_models({}, timeout=timeout)
            captured = [json.loads(line) for line in requests.read_text().splitlines()] if requests.exists() else []
            self.assertTrue(all(process.poll() is not None for process in processes))
            return result, captured

    def test_initialize_paginate_filter_and_preserve_model_ids_efforts(self):
        result, requests = self.run_server('''
import json,sys
for line in sys.stdin:
    request=json.loads(line)
    with open(sys.argv[1],'a') as target: target.write(line)
    method=request['method']
    if method=='initialize':
        print(json.dumps({'id':request['id'],'result':{}}),flush=True)
    elif method=='model/list':
        cursor=request['params'].get('cursor')
        if cursor is None:
            entries=[{'model':'model-one','displayName':'Model One','supportedReasoningEfforts':[{'reasoningEffort':'low'},{'reasoningEffort':'max'}]}, {'model':'secret-hidden','hidden':True}]
            next_cursor='page-two'
        else:
            entries=[{'model':'model-one','displayName':'Duplicate'}, {'model':'model-two','displayName':'Model Two','supportedReasoningEfforts':[{'reasoningEffort':'high'}]}]
            next_cursor=None
        print(json.dumps({'method':'catalog/progress','params':{}}),flush=True)
        print(json.dumps({'id':request['id'],'result':{'data':entries,'nextCursor':next_cursor}}),flush=True)
''')
        self.assertEqual(result, {'models':[{'id':'model-one','name':'Model One','efforts':['low','max']}, {'id':'model-two','name':'Model Two','efforts':['high']}]})
        self.assertEqual([request['method'] for request in requests], ['initialize','initialized','model/list','model/list'])
        self.assertIsNone(requests[2]['params']['cursor'])
        self.assertEqual(requests[3]['params']['cursor'], 'page-two')
        self.assertFalse(requests[2]['params']['includeHidden'])

    def test_unsupported_protocol_preserves_rpc_code_without_raw_message(self):
        with self.assertRaises(diagnostics.CLIError) as raised:
            self.run_server('''
import json,sys
for line in sys.stdin:
    request=json.loads(line)
    if request['method']=='initialize':
        print(json.dumps({'id':request['id'],'result':{}}),flush=True)
    elif request['method']=='model/list':
        print(json.dumps({'id':request['id'],'error':{'code':-32601,'message':'private-token user@example.com'}}),flush=True)
''')
        self.assertIn('RPC=-32601', str(raised.exception))
        self.assertIn('CODEX_MODEL_LIST_FAILED', str(raised.exception))
        self.assertNotIn('private-token', str(raised.exception))
        self.assertNotIn('user@example.com', str(raised.exception))

    def test_unresponsive_server_times_out_and_is_terminated(self):
        with self.assertRaisesRegex(TimeoutError, 'model/list timed out'):
            self.run_server('import time; time.sleep(100)', timeout=.15)

    def test_server_exit_does_not_return_empty_success(self):
        with self.assertRaisesRegex(diagnostics.CLIError, 'CODEX_MODEL_LIST_FAILED'):
            self.run_server('import sys; sys.exit(7)')
