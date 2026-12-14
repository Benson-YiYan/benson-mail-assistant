import sys
from pathlib import Path
sys.path.insert(0,str(Path(__file__).resolve().parents[1]/"Runtime"))
import ai_probe as probe
import codex_models as models
import cli_diagnostics as diagnostics
import json
import subprocess
import os
import signal
import threading
import time
import sys
import tempfile
import unittest
from pathlib import Path
from unittest.mock import Mock, patch


class CodexModelProtocolTests(unittest.TestCase):
    def run_server(self, script, timeout=2):
        real_popen = subprocess.Popen
        with tempfile.TemporaryDirectory() as directory:
            child = Path(directory)/'server.py'
            child.write_text(script)
            requests = Path(directory)/'requests.jsonl'
            processes = []
            def spawn(command, **kwargs):
                if command[-1] != 'app-server': return real_popen(command, **kwargs)
                self.assertEqual(command[-1], 'app-server')
                kwargs.pop('creationflags', None)
                process = real_popen([sys.executable, '-u', str(child), str(requests)], **kwargs)
                processes.append(process)
                return process
            with patch.object(models.subprocess, 'Popen', side_effect=spawn), patch.object(models.subprocess, 'CREATE_NO_WINDOW', 0, create=True):
                if models.__package__:
                    result = models.list_models({'codex_command':['synthetic-codex'],'ui_language':'en'}, timeout=timeout, allow_wrapper=True)
                else:
                    with patch('runtime_paths.codex_executable', return_value='synthetic-codex'):
                        result = models.list_models({'ui_language':'en'}, timeout=timeout, allow_wrapper=True)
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
        with self.assertRaisesRegex(TimeoutError, 'model list timed out'):
            self.run_server('import time; time.sleep(100)', timeout=.15)

    def test_server_exit_does_not_return_empty_success(self):
        with self.assertRaisesRegex(diagnostics.CLIError, 'CODEX_MODEL_LIST_FAILED'):
            self.run_server('import sys; sys.exit(7)')

    def test_wrapper_descendant_cannot_hold_catalog_timeout_open(self):
        self.assert_wrapper_timeout('time.sleep(60)')

    def test_early_wrapper_exit_still_cleans_its_descendant(self):
        if os.name == 'nt':
            self.skipTest('Windows production requires the native codex.exe instead of a racing script wrapper')
        self.assert_wrapper_timeout('sys.exit(0)')

    def test_windows_rejects_script_wrapper_before_spawning(self):
        if not models.__package__:
            self.skipTest('Windows packaged-module behavior')
        with patch.object(models.os, 'name', 'nt'), patch.object(models.subprocess, 'Popen') as popen:
            with self.assertRaisesRegex(ValueError, 'native codex.exe'):
                models.list_models({'codex_command':['python.exe', 'codex.py'],'ui_language':'en'})
        popen.assert_not_called()

    def assert_wrapper_timeout(self, wrapper_tail):
        real_popen = subprocess.Popen
        with tempfile.TemporaryDirectory() as directory:
            child_pid = Path(directory)/'child.pid'
            wrapper = Path(directory)/'wrapper.py'
            wrapper.write_text("import subprocess,sys,time\nfrom pathlib import Path\nchild=subprocess.Popen([sys.executable,'-c','import time;time.sleep(60)'])\nPath(sys.argv[1]).write_text(str(child.pid))\n" + wrapper_tail + '\n')
            processes = []; errors = []; completed = threading.Event()
            def spawn(command, **kwargs):
                if command[-1] != 'app-server': return real_popen(command, **kwargs)
                kwargs.pop('creationflags', None)
                process = real_popen([sys.executable, '-u', str(wrapper), str(child_pid)], **kwargs)
                processes.append(process)
                return process
            def invoke():
                try:
                    if models.__package__:
                        models.list_models({'codex_command':['synthetic-codex'],'ui_language':'en'}, timeout=.5, allow_wrapper=True)
                    else:
                        with patch('runtime_paths.codex_executable', return_value='synthetic-codex'):
                            models.list_models({}, timeout=.5, allow_wrapper=True)
                except Exception as error: errors.append(error)
                finally: completed.set()
            with patch.object(models.subprocess, 'Popen', side_effect=spawn):
                worker = threading.Thread(target=invoke, daemon=True); worker.start()
                try:
                    self.assertTrue(completed.wait(4), 'A descendant holding stdout blocked model-list timeout cleanup')
                    self.assertEqual(len(errors), 1)
                    self.assertIsInstance(errors[0], TimeoutError)
                    self.assertTrue(child_pid.exists(), 'The wrapper must spawn a descendant for this regression')
                    pid = child_pid.read_text()
                    if os.name == 'nt':
                        state = subprocess.run(['tasklist', '/FI', 'PID eq '+pid, '/FO', 'CSV', '/NH'], capture_output=True, text=True, timeout=3)
                        self.assertNotIn('"'+pid+'"', state.stdout, 'The request descendant was left running')
                    else:
                        state = subprocess.run(['ps', '-o', 'stat=', '-p', pid], capture_output=True, text=True, timeout=3)
                        self.assertTrue(not state.stdout.strip() or state.stdout.strip().startswith('Z'), 'The request descendant was left running')
                finally:
                    # Own synthetic child only; also clean up if this regression fails.
                    if child_pid.exists():
                        pid = int(child_pid.read_text())
                        if os.name == 'nt':
                            subprocess.run(['taskkill', '/PID', str(pid), '/T', '/F'], capture_output=True, timeout=3)
                        else:
                            try: os.kill(pid, signal.SIGKILL)
                            except ProcessLookupError: pass
                    for process in processes:
                        if process.poll() is None: process.kill(); process.wait(timeout=2)
                    worker.join(timeout=2)

    def test_windows_job_sets_kill_on_close_and_assigns_only_request_process(self):
        api, jobs = Mock(), Mock()
        job, process_handle = Mock(), Mock()
        jobs.CreateJobObject.return_value = job
        jobs.JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE = 0x2000
        limits = {'BasicLimitInformation': {'LimitFlags': 0}}
        jobs.QueryInformationJobObject.return_value = limits
        api.OpenProcess.return_value = process_handle
        with patch.dict(sys.modules, {'win32api':api, 'win32job':jobs}):
            self.assertIs(models._windows_job(Mock(pid=321)), job)
        self.assertEqual(limits['BasicLimitInformation']['LimitFlags'], 0x2000)
        api.OpenProcess.assert_called_once_with(0x0101, False, 321)
        jobs.AssignProcessToJobObject.assert_called_once_with(job, process_handle)
        process_handle.Close.assert_called_once()
        job.Close.assert_not_called()

    def test_windows_job_assignment_failure_closes_handle_and_allows_fallback(self):
        api, jobs = Mock(), Mock()
        job, process_handle = Mock(), Mock()
        jobs.CreateJobObject.return_value = job
        jobs.JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE = 0x2000
        jobs.QueryInformationJobObject.return_value = {'BasicLimitInformation': {'LimitFlags': 0}}
        api.OpenProcess.return_value = process_handle
        jobs.AssignProcessToJobObject.side_effect = OSError('synthetic host job restriction')
        with patch.dict(sys.modules, {'win32api':api, 'win32job':jobs}):
            self.assertIsNone(models._windows_job(Mock(pid=321)))
        process_handle.Close.assert_called_once()
        job.Close.assert_called_once()
