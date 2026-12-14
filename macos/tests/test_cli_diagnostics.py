import sys
from pathlib import Path
sys.path.insert(0,str(Path(__file__).resolve().parents[1]/'Runtime'))
import cli_diagnostics as diagnostics
import cli_stream as streams
import subprocess
import tempfile
import unittest
from pathlib import Path
from unittest.mock import patch

class CLIDiagnosticsTests(unittest.TestCase):
    def test_rejected_display_name_reports_model_and_exit(self):
        error=diagnostics.codex_failure(1,"ERROR: The 'GPT-6.1 Sol' model is not supported when using Codex with a ChatGPT account.",model='GPT-6.1 Sol',language='zh')
        self.assertEqual(error.code,'CODEX_MODEL_UNSUPPORTED')
        self.assertIn('EXIT=1',str(error));self.assertIn('GPT-6.1 Sol',str(error))
        self.assertIn('模型 ID',str(error))
    def test_sensitive_raw_error_is_not_forwarded(self):
        error=diagnostics.codex_failure(1,'HTTP 403 Authorization: Bearer secret-value user@example.com private email body')
        self.assertEqual(error.http_status,403)
        self.assertIn('HTTP=403',str(error))
        for private in ('secret-value','user@example.com','private email body'):self.assertNotIn(private,str(error))
    def test_success_without_file_is_not_success(self):
        self.assertEqual(diagnostics.codex_failure(0,missing_output=True).code,'CODEX_OUTPUT_MISSING')
    def test_jsonl_error_is_separate_from_answer_text(self):
        answers=[];errors=[]
        receive=streams.codex_events(answers.append,errors.append)
        receive({'type':'turn.failed','error':{'message':'model not supported'}})
        receive({'type':'item.updated','item':{'type':'agent_message','text':'hello','id':'one'}})
        self.assertEqual(answers,['hello']);self.assertEqual(errors,['model not supported'])
    def test_real_process_stderr_reaches_diagnostic_callback(self):
        import sys
        with tempfile.TemporaryDirectory() as directory:
            errors=[]
            code=streams.run_jsonl([sys.executable,'-c','import sys;sys.stderr.write("ERROR: model not supported\\n");sys.exit(1)'],'',directory,lambda _:None,on_diagnostic=errors.append)
        self.assertEqual(code,1);self.assertIn('model not supported',''.join(errors))
    def test_nonstream_chat_preserves_rejected_model_error(self):
        import importlib
        chat=importlib.import_module((diagnostics.__package__+'.' if diagnostics.__package__ else '')+'mail_chat')
        config={'ai_provider':'codex','codex_command':['synthetic-codex'],'cli_model':'GPT-6.1 Sol','ui_language':'en'}
        manager=patch.object(chat.subprocess,'run',return_value=subprocess.CompletedProcess([],1,stderr='The model is not supported.'))
        with tempfile.TemporaryDirectory() as root,manager:
            if diagnostics.__package__:
                with self.assertRaisesRegex(diagnostics.CLIError,'CODEX_MODEL_UNSUPPORTED'):chat._complete(Path(root),config,[{'role':'user','content':'synthetic'}])
            else:
                with patch('runtime_paths.codex_executable',return_value='synthetic-codex'):
                    with self.assertRaisesRegex(diagnostics.CLIError,'CODEX_MODEL_UNSUPPORTED'):chat._complete(Path(root),config,[{'role':'user','content':'synthetic'}])
