"""Offline install, integrity, retry and language-preservation gates."""
import hashlib
import json
from pathlib import Path
import ssl
import tempfile
import unittest
from unittest.mock import patch
from urllib.error import HTTPError, URLError
from benson_mail import language_packs as packs

class LanguagePackTests(unittest.TestCase):
    def payload(self,code='es',platform='windows'):
        return json.dumps({'schema_version':1,'language':code,'platform':platform,
            'exact':{'邮件小秘书':'Asistente de correo electrónico'},'templates':[],
            'guides':{'mail_account':'Pasos de configuración','quick_start':'Guía rápida'}},ensure_ascii=False).encode()
    def manifest(self,data):
        return {'schema_version':1,'language_packs':{'windows-es':{
            'url':'https://primary.example.invalid/es.json','mirrors':['https://mirror.example.invalid/es.json'],
            'size':len(data),'sha256':hashlib.sha256(data).hexdigest()}}}
    def test_missing_pack_is_not_installed_and_no_network_is_called(self):
        with tempfile.TemporaryDirectory() as root, patch.object(packs,'fetch_bytes') as fetch:
            self.assertEqual(packs.status(root,'windows')['available'],[])
            fetch.assert_not_called()
    def test_verified_install_and_account_settings_untouched(self):
        data=self.payload()
        with tempfile.TemporaryDirectory() as root:
            setting=Path(root)/'config.json'; setting.write_text('{"ui_language":"en","account":"synthetic@example.invalid"}')
            before=setting.read_bytes()
            result=packs.download(root,'es','windows',self.manifest(data),lambda _: data)
            self.assertTrue(result['ok']); self.assertEqual(Path(result['path']).read_bytes(),data)
            self.assertEqual(packs.status(root,'windows')['available'],['es'])
            self.assertEqual(setting.read_bytes(),before)
    def test_failed_primary_retries_mirror_with_independent_verified_bytes(self):
        data=self.payload(); calls=[]
        def fetch(url):
            calls.append(url)
            if 'primary' in url: raise packs.LanguagePackError('fixture transport failed')
            return data
        with tempfile.TemporaryDirectory() as root:
            self.assertTrue(packs.download(root,'es','windows',self.manifest(data),fetch)['ok'])
            self.assertEqual(len(calls),2)
            self.assertFalse(list(Path(root).rglob('*.part')))
    def test_wrong_hash_or_schema_does_not_replace_existing_pack(self):
        data=self.payload()
        with tempfile.TemporaryDirectory() as root:
            packs.download(root,'es','windows',self.manifest(data),lambda _:data)
            target=Path(root)/'languages/es.json'
            for damaged in (data+b' ',self.payload(platform='OTHER')):
                manifest=self.manifest(damaged) if b'OTHER' in damaged else self.manifest(data)
                with self.assertRaises(packs.LanguagePackError): packs.download(root,'es','windows',manifest,lambda _:damaged)
                self.assertEqual(target.read_bytes(),data)
                self.assertFalse(list(Path(root).rglob('*.part')))
    def test_unsupported_paths_and_http_urls_never_download(self):
        data=self.payload()
        with tempfile.TemporaryDirectory() as root:
            with self.assertRaises(packs.LanguagePackError): packs.download(root,'../es','windows',self.manifest(data),lambda _:self.fail('must not fetch'))
            manifest=self.manifest(data); manifest['language_packs']['windows-es']['url']='http://insecure.example.invalid/es.json'
            with self.assertRaises(packs.LanguagePackError): packs.download(root,'es','windows',manifest,lambda _:self.fail('must not fetch'))
    def test_native_installed_pack_and_corrupt_cache(self):
        data=self.payload()
        with tempfile.TemporaryDirectory() as root,tempfile.TemporaryDirectory() as installed:
            directory=Path(installed)/'languages'; directory.mkdir(); (directory/'es.json').write_bytes(data)
            cache=Path(root)/'languages'; cache.mkdir(); (cache/'es.json').write_text('broken')
            self.assertEqual(packs.status(root,'windows',installed)['paths']['es'],str(directory/'es.json'))
    def test_manifest_api_fallback_uses_canonical_single_repo(self):
        calls=[]
        def fetch(url):
            calls.append(url)
            if url==packs.MANIFEST_URL: raise packs.LanguagePackError('fixture')
            return json.dumps({'schema_version':1,'language_packs':{}}).encode()
        self.assertEqual(packs.load_manifest(fetch)['schema_version'],1)
        self.assertEqual(calls,[packs.MANIFEST_URL,packs.API_URL])
        self.assertIn('benson-mail-assistant/',packs.MANIFEST_URL)
        self.assertIn('/distribution/manifest.json',packs.API_URL)

    def test_packaged_languages_remain_optional_and_install_without_network(self):
        with tempfile.TemporaryDirectory() as root, tempfile.TemporaryDirectory() as frozen:
            bundled = Path(frozen) / 'BensonMailLanguagePacks'
            bundled.mkdir()
            for code in ('zh', 'en', 'es', 'chinglish'):
                (bundled / (code + '.json')).write_bytes(self.payload(code))
            with patch.object(packs.sys, 'frozen', True, create=True), \
                 patch.object(packs.sys, '_MEIPASS', frozen, create=True), \
                 patch.object(packs, 'fetch_bytes', side_effect=AssertionError('Offline install tried the network')):
                self.assertEqual(packs.status(root, 'windows', installed=root)['available'], [])
                for code in ('zh', 'en', 'es', 'chinglish'):
                    packs.download(root, code, 'windows')
                    self.assertEqual((Path(root) / 'languages' / (code + '.json')).read_bytes(), self.payload(code))
                self.assertEqual(packs.status(root, 'windows', installed=root)['available'], ['zh', 'en', 'es', 'chinglish'])

    def test_http_status_and_tls_failure_survive_mirror_and_metadata_wrappers(self):
        data = self.payload()
        for manifest, stage in ((self.manifest(data), 'pack'), (None, 'manifest')):
            with self.subTest(stage=stage), tempfile.TemporaryDirectory() as root:
                private_text = 'SYNTHETIC-PRIVATE-FROM-TRANSPORT'
                failures = [URLError(ssl.SSLCertVerificationError(1, private_text)),
                            HTTPError('https://private.example.invalid/?token=' + private_text, 404, private_text, {}, None)]
                with patch.object(packs.urllib.request, 'urlopen', side_effect=failures):
                    with self.assertRaises(packs.LanguagePackError) as failed:
                        packs.download(root, 'es', 'windows', manifest=manifest)
                error = failed.exception
                self.assertIn('HTTP=404', str(error))
                self.assertIn('certificate', str(error))
                self.assertNotIn(private_text, str(error))
                self.assertEqual(error.http_status, 404)
                self.assertFalse((Path(root) / 'languages' / 'es.json').exists())
