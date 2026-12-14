import sys
from pathlib import Path
sys.path.insert(0,str(Path(__file__).resolve().parents[1]/"Runtime"))
import ai_probe as probe
import codex_models as models
import cli_diagnostics as diagnostics
import tempfile
import unittest
from pathlib import Path
from unittest.mock import patch


class ActualAIProbeTests(unittest.TestCase):
    def test_all_providers_use_saved_configuration_and_real_chat_path(self):
        for provider in ('api', 'codex', 'deepseek_harness'):
            with self.subTest(provider=provider), tempfile.TemporaryDirectory() as directory:
                config = {'ai_provider': provider, 'cli_model': 'model-id', 'api_model': 'api-id',
                          'cli_reasoning_effort': 'high', 'ui_language': 'en',
                          'api_base': 'https://example.invalid/v1'}
                with patch.object(probe.chat, '_complete', return_value='OK') as complete:
                    result = probe.test_connection(Path(directory), config)
                args, kwargs = complete.call_args
                self.assertEqual(args[0], Path(directory))
                self.assertIs(args[1], config)
                self.assertEqual([message['role'] for message in args[2]], ['system', 'user'])
                self.assertEqual(args[2][-1]['content'], 'Reply with OK.')
                self.assertIn('Do not use tools', args[2][0]['content'])
                self.assertTrue(callable(kwargs['on_delta']))
                self.assertIn('provider='+provider, result)
                self.assertIn('model='+('api-id' if provider == 'api' else 'model-id'), result)
                if provider != 'api': self.assertIn('effort=high', result)

    def test_empty_response_is_not_success(self):
        for answer in ('', '   ', None):
            with self.subTest(answer=answer), patch.object(probe.chat, '_complete', return_value=answer):
                with self.assertRaisesRegex(RuntimeError, 'AI_PROBE_EMPTY_RESPONSE'):
                    probe.test_connection(Path('/unused'), {'ai_provider':'codex'})

    def test_provider_error_is_preserved_instead_of_success(self):
        failure = diagnostics.codex_failure(1, 'The model is not supported.', model='wrong model')
        with patch.object(probe.chat, '_complete', side_effect=failure):
            with self.assertRaises(diagnostics.CLIError) as raised:
                probe.test_connection(Path('/unused'), {'ai_provider':'codex','cli_model':'wrong model'})
        self.assertIs(raised.exception, failure)
        self.assertEqual(raised.exception.code, 'CODEX_MODEL_UNSUPPORTED')

    def test_default_model_does_not_change_configuration(self):
        config = {'ai_provider':'codex','cli_model':'','ui_language':'es'}
        original = dict(config)
        with patch.object(probe.chat, '_complete', return_value='OK'):
            result = probe.test_connection(Path('/unused'), config)
        self.assertIn('(tool default)', result)
        self.assertEqual(config, original)

    def test_cli_usage_records_selected_model_not_api_model(self):
        import importlib
        prefix = diagnostics.__package__ + '.' if diagnostics.__package__ else ''
        harness = importlib.import_module(prefix + 'deepseek_harness_ai')
        tools = importlib.import_module(prefix + 'assistant_tools')
        config = {'ai_provider':'deepseek_harness','cli_model':'cli-model','api_model':'api-model'}
        with tempfile.TemporaryDirectory() as directory, \
             patch.object(harness, 'complete', return_value='OK'), \
             patch.object(tools, 'record_usage') as record:
            result = probe.chat._complete(Path(directory), config, [{'role':'user','content':'synthetic'}])
        self.assertEqual(result, 'OK')
        record.assert_called_once_with('deepseek_harness', 'cli-model', root=Path(directory))
