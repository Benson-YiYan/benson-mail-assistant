import sys
from pathlib import Path
sys.path.insert(0,str(Path(__file__).resolve().parents[1]/'Runtime'))
import assistant_tools as tools
import unittest
from unittest.mock import Mock,patch

class SmtpTlsTests(unittest.TestCase):
    def test_ssl_wraps_direct_socket_once(self):
        raw=Mock();context=Mock()
        with patch.object(tools.socket,'create_connection',return_value=raw):
            _,cls=tools._proxy_smtp_classes(None,context)
            result=object.__new__(cls)._get_socket('smtp.163.com',465,10)
        context.wrap_socket.assert_called_once_with(raw,server_hostname='smtp.163.com')
        self.assertIs(result,context.wrap_socket.return_value)

    def test_tls_failure_closes_socket(self):
        raw=Mock();context=Mock();context.wrap_socket.side_effect=OSError('TLS failed')
        with patch.object(tools.socket,'create_connection',return_value=raw):
            _,cls=tools._proxy_smtp_classes(None,context)
            with self.assertRaises(OSError):object.__new__(cls)._get_socket('smtp.163.com',465,10)
        raw.close.assert_called_once()
