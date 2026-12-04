import unittest

import sys
from pathlib import Path
sys.path.insert(0, str(Path(__file__).resolve().parents[1] / 'Runtime'))
from mail_agent_rules import matches


class SenderAddressRulesTests(unittest.TestCase):
    def rule(self, comparison, value):
        return {'enabled': True, 'field': 'sender', 'comparison': comparison,
                'value': value, 'action': 'reply'}

    def test_exact_address_ignores_display_name_and_case(self):
        message = {'sender': 'OpenAI Support <Support@Example.com>'}
        self.assertTrue(matches(self.rule('equals', 'support@example.com'), message))
        self.assertTrue(matches(self.rule('equals', 'Old Name <support@example.com>'), message))
        self.assertFalse(matches(self.rule('equals', 'OpenAI Support'), message))

    def test_partial_rules_check_only_the_address(self):
        message = {'sender': '"support@example.com" <other@different.com>'}
        self.assertFalse(matches(self.rule('contains', 'support@example.com'), message))
        self.assertTrue(matches(self.rule('not_contains', 'support@example.com'), message))
        self.assertTrue(matches(self.rule('contains', '@different.com'), message))

    def test_plain_address_and_original_header_fallback(self):
        self.assertTrue(matches(self.rule('equals', 'support@example.com'), {'sender': 'support@example.com'}))
        self.assertTrue(matches(self.rule('equals', 'support@example.com'), {'from': 'Name <support@example.com>'}))
        self.assertFalse(matches(self.rule('not_contains', 'support'), {'sender': 'Unknown Sender'}))
