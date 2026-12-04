"""Install data-only language packs from verified sources with detailed diagnostics."""
import hashlib
from http.client import HTTPException, IncompleteRead
import json
import os
from pathlib import Path
import re
import socket
import ssl
import sys
import tempfile
import urllib.error
import urllib.parse
import urllib.request

CODES = ('zh', 'en', 'es', 'chinglish')
PLATFORMS = ('windows', 'macos')
MANIFEST_URL = 'https://raw.githubusercontent.com/Benson-YiYan/benson-mail-assistant/main/distribution/manifest.json'
API_URL = 'https://api.github.com/repos/Benson-YiYan/benson-mail-assistant/contents/distribution/manifest.json?ref=main'
MAX_BYTES = 2 * 1024 * 1024

class LanguagePackError(RuntimeError):
    def __init__(self, message, *, code='LANG_PACK_INVALID', http_status=None):
        super().__init__(message)
        self.error_code = code
        self.http_status = http_status


def _source_failures(message, code, failures):
    details = '\n'.join(f'{number}. {error} [{error.error_code}]'
                        for number, error in enumerate(failures, 1))
    http_status = next((error.http_status for error in reversed(failures)
                        if error.http_status is not None), None)
    return LanguagePackError(f'{message}\n{details}', code=code, http_status=http_status)


def _system_codes(error):
    return ''.join(f'; {label}={value}' for label, field in (
        ('OS', 'errno'), ('WIN', 'winerror'), ('TLS', 'verify_code'))
        if type(value := getattr(error, field, None)) is int)


def _http_error(status):
    return LanguagePackError(f'Language download server returned an error [HTTP={status}]',
                             code='LANG_HTTP', http_status=status)


def _network_error(error):
    reason = error.reason if isinstance(error, urllib.error.URLError) else error
    if isinstance(reason, ssl.SSLCertVerificationError):
        code, detail = 'LANG_TLS_CERTIFICATE', 'TLS certificate verification failed'
    elif isinstance(reason, ssl.SSLError):
        code, detail = 'LANG_TLS', 'TLS connection failed'
    elif isinstance(reason, socket.gaierror):
        code, detail = 'LANG_DNS', 'DNS lookup failed'
    elif isinstance(reason, TimeoutError):
        code, detail = 'LANG_TIMEOUT', 'Connection or read timed out'
    elif isinstance(reason, ConnectionRefusedError):
        code, detail = 'LANG_CONNECTION_REFUSED', 'Connection refused'
    elif isinstance(reason, IncompleteRead):
        code, detail = 'LANG_INCOMPLETE', 'Language download was incomplete'
    else:
        code, detail = 'LANG_NETWORK', 'Language download connection failed'
    return LanguagePackError(f'{detail} [HTTP=none{_system_codes(reason)}]', code=code)

def safe_url(url):
    if not isinstance(url, str): raise LanguagePackError('Invalid language-pack URL')
    try:
        parsed = urllib.parse.urlsplit(url)
        if parsed.scheme != 'https' or not parsed.hostname or parsed.username is not None or parsed.password is not None or parsed.fragment:
            raise ValueError()
        if parsed.port not in (None,443): raise ValueError()
    except ValueError:
        raise LanguagePackError('Language downloads require HTTPS without credentials or fragments') from None
    return url

def fetch_bytes(url, limit=MAX_BYTES):
    safe_url(url)
    import certifi
    import truststore
    context = truststore.SSLContext(ssl.PROTOCOL_TLS_CLIENT)
    context.load_verify_locations(certifi.where())
    request = urllib.request.Request(url, headers={
        'User-Agent':'BensonMail-LanguagePacks/1', 'Cache-Control':'no-cache',
        'Accept':'application/vnd.github.raw+json' if 'api.github.com' == urllib.parse.urlsplit(url).hostname else 'application/json'})
    try:
        with urllib.request.urlopen(request,context=context,timeout=25) as response:
            safe_url(response.geturl())
            if response.status != 200: raise _http_error(response.status)
            length=response.headers.get('Content-Length')
            if length and (not length.isdigit() or int(length)>limit): raise LanguagePackError('Language pack exceeds size limit')
            data=response.read(limit+1)
            if len(data)>limit: raise LanguagePackError('Language pack exceeds size limit')
            if length and len(data)!=int(length): raise LanguagePackError('Language download was incomplete')
            return data
    except urllib.error.HTTPError as error:
        raise _http_error(error.code) from None
    except (OSError, HTTPException) as error:
        # Never echo a URL, proxy credential, response body or raw exception text.
        raise _network_error(error) from None

def validate_pack(data, code, platform):
    if code not in CODES or platform not in PLATFORMS: raise LanguagePackError('Unsupported language or platform')
    if len(data)>MAX_BYTES: raise LanguagePackError('Language pack exceeds size limit')
    try:
        value=json.loads(data)
        assert isinstance(value,dict) and value.get('schema_version')==1
        assert value.get('language')==code and value.get('platform')==platform
        exact=value['exact']; templates=value['templates']; guides=value['guides']
        assert isinstance(exact,dict) and all(isinstance(k,str) and isinstance(v,str) for k,v in exact.items())
        assert code=='zh' or len(exact)>0
        assert isinstance(templates,list) and len(templates)<=1000
        for row in templates:
            assert isinstance(row,dict) and isinstance(row.get('pattern'),str) and isinstance(row.get('en'),str)
            assert len(row['pattern'])<=4096
            re.compile(row['pattern'])
        assert isinstance(guides,dict) and all(isinstance(guides.get(k),str) and guides[k] for k in ('mail_account','quick_start'))
        return value
    except (ValueError,TypeError,KeyError,AssertionError,re.error):
        raise LanguagePackError('Invalid or incompatible language pack') from None

def pack_paths(root, platform, installed=None):
    roots=[Path(root)/'languages']
    if installed:
        roots.append(Path(installed)/'languages')
    elif getattr(sys,'frozen',False):
        base=Path(sys.executable).parent
        roots.append((base.parent if platform=='macos' else base)/'languages')
    result={}
    for code in CODES:
        for directory in roots:
            path=directory/(code+'.json')
            try:
                if path.is_symlink() or path.stat().st_size>MAX_BYTES: continue
                validate_pack(path.read_bytes(),code,platform)
                result[code]=str(path)
                break
            except (OSError,LanguagePackError): pass
    return result

def status(root,platform,installed=None):
    paths=pack_paths(root,platform,installed)
    return {'ok':True,'available':list(paths),'paths':paths}

def load_manifest(fetch=None):
    fetch=fetch or fetch_bytes
    failures = []
    for url in (MANIFEST_URL,API_URL):
        try:
            value=json.loads(fetch(url))
            if isinstance(value,dict) and value.get('schema_version')==1 and isinstance(value.get('language_packs'),dict): return value
            raise ValueError('Invalid language manifest schema')
        except LanguagePackError as error:
            failures.append(error)
        except ValueError:
            failures.append(LanguagePackError('Invalid language-pack manifest', code='LANG_MANIFEST_INVALID'))
    raise _source_failures('Could not retrieve language-pack metadata.', 'LANG_MANIFEST_UNAVAILABLE', failures)


def _bundled_pack(code, platform):
    bundle = getattr(sys, '_MEIPASS', None) if getattr(sys, 'frozen', False) else None
    if not bundle or platform != 'windows':
        return None
    source = Path(bundle) / 'BensonMailLanguagePacks' / (code + '.json')
    try:
        if source.is_symlink():
            raise LanguagePackError('Bundled language pack is a symbolic link')
        with source.open('rb') as stream:
            data = stream.read(MAX_BYTES + 1)
        validate_pack(data, code, platform)
        return data
    except FileNotFoundError:
        return None
    except LanguagePackError:
        raise LanguagePackError('Bundled language pack is damaged. Reinstall Email Assistant.',
                                code='LANG_BUNDLE_INVALID') from None
    except OSError as error:
        raise LanguagePackError(f'Cannot read the bundled language pack [HTTP=none{_system_codes(error)}]',
                                code='LANG_BUNDLE_READ') from None


def _save_pack(root, code, data):
    directory = Path(root) / 'languages'
    target = directory / (code + '.json')
    try:
        directory.mkdir(parents=True, exist_ok=True, mode=0o700)
        if directory.is_symlink() or target.is_symlink():
            raise LanguagePackError('Language pack path must not be a symbolic link', code='LANG_SAVE_PATH')
        descriptor, name = tempfile.mkstemp(prefix='.' + code + '-', suffix='.part', dir=directory)
        try:
            with os.fdopen(descriptor, 'wb') as stream:
                stream.write(data)
                stream.flush()
                os.fsync(stream.fileno())
            os.replace(name, target)
        finally:
            Path(name).unlink(missing_ok=True)
    except OSError as error:
        raise LanguagePackError(f'Cannot save the language pack. Check free space and folder permissions. '
                                f'[{type(error).__name__}; HTTP=none{_system_codes(error)}]',
                                code='LANG_SAVE_FAILED') from None
    return {'ok': True, 'code': code, 'path': str(target)}


def download(root,code,platform,manifest=None,fetch=None,*,offline=False):
    if code not in CODES or platform not in PLATFORMS: raise LanguagePackError('Unsupported language or platform')
    if manifest is None:
        data = _bundled_pack(code, platform)
        if data is not None:
            return _save_pack(root, code, data)
    if offline:
        raise LanguagePackError('No bundled language pack was found.', code='LANG_BUNDLE_MISSING')
    fetch=fetch or fetch_bytes
    manifest=manifest if manifest is not None else load_manifest(fetch)
    try:
        entry=manifest['language_packs'][platform+'-'+code]
        digest=entry['sha256']; size=entry['size']
        assert isinstance(digest,str) and re.fullmatch('[0-9a-f]{64}',digest)
        assert isinstance(size,int) and not isinstance(size,bool) and 0<size<=MAX_BYTES
        urls=[entry['url'],*entry.get('mirrors',[])]
        assert len(urls)<=8
        for url in urls: safe_url(url)
    except (KeyError,TypeError,AssertionError):
        raise LanguagePackError('Language pack is not available in the official manifest') from None
    failures = []
    for url in dict.fromkeys(urls):
        try:
            data=fetch(url)
            if len(data)!=size or hashlib.sha256(data).hexdigest()!=digest:
                raise LanguagePackError('Language pack failed integrity verification', code='LANG_CHECKSUM')
            validate_pack(data,code,platform)
        except LanguagePackError as error:
            failures.append(error)
        else:
            return _save_pack(root, code, data)
    raise _source_failures('Could not install the language pack from its listed sources.', 'LANG_SOURCES_FAILED', failures)
