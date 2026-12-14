"""API transport for the existing mail prompt; local attachments stay read-only."""
from runtime_i18n import text as _t, localized, localized_method, localized_from_root
import io
import json
from pathlib import Path
import re
import shutil
import subprocess
import sys
import zipfile
from xml.etree import ElementTree
from ai_api import complete, endpoint
from mail_prompt import analysis_prompt
from runtime_paths import data_home

BASE = data_home()
LIMIT = 20 * 1024 * 1024

@localized
def limited(text):
    return text if len(text) <= 100000 else text[:100000] + _t('\n【部分读取：超过文字长度上限，后续内容未提供】')

@localized
def attachment_text(path, folder):
    try:
        path = Path(path).resolve()
        if not path.is_relative_to(folder.resolve()):
            return _t('【未读取：附件路径不在本封邮件目录内】')
        if path.stat().st_size > LIMIT:
            return _t('【未读取：附件超过20MB】')
        from attachment_reader import enhanced_text
        enhanced = enhanced_text(path.name, path.read_bytes())
        if enhanced is not None:
            if '[Attachment extraction failed' in enhanced or (enhanced.startswith('[image:1]') and '[OCR text;' not in enhanced):
                return _t('【未读取：附件缺失、损坏、加密或解析失败】') + '\n' + enhanced
            return enhanced
        suffix = path.suffix.lower()
        if suffix in ('.txt', '.csv', '.md', '.json', '.xml', '.html'):
            raw = path.read_bytes()
            for encoding in ('utf-8-sig', 'gb18030', 'utf-16'):
                try: return limited(raw.decode(encoding))
                except UnicodeError: pass
            return _t('【未读取：无法识别文字编码】')
        if suffix in ('.docx', '.pptx', '.xlsx'):
            with zipfile.ZipFile(path) as archive:
                names = [n for n in archive.namelist() if re.fullmatch(
                    r'(word/(document|header\d+|footer\d+)|ppt/slides/slide\d+|xl/(sharedStrings|workbook|worksheets/sheet\d+))\.xml', n)]
                if sum(archive.getinfo(n).file_size for n in names) > LIMIT:
                    return _t('【未读取：解压后的附件文字过大】')
                shared = []
                if suffix == '.xlsx' and 'xl/sharedStrings.xml' in names:
                    root = ElementTree.fromstring(archive.read('xl/sharedStrings.xml'))
                    shared = [''.join(t.text or '' for t in item.iter() if t.tag.endswith('}t')) for item in root]
                parts = [_t('【Office仅提取文字，不含图片、图表和宏；Excel不计算公式，日期数字保留原值】')]
                for name in names:
                    if suffix == '.xlsx' and not name.startswith('xl/worksheets/'): continue
                    root = ElementTree.fromstring(archive.read(name))
                    parts.append(name)
                    if suffix == '.xlsx':
                        for row in root.iter():
                            if row.tag.split('}')[-1] != 'row': continue
                            values = []
                            for cell in row:
                                raw = next((v.text or '' for v in cell if v.tag.endswith('}v')), '')
                                if cell.get('t') == 's':
                                    try: raw = shared[int(raw)] if int(raw) >= 0 else _t('【无效索引】')
                                    except (ValueError, IndexError): raw = _t('【无效索引】')
                                elif cell.get('t') == 'inlineStr':
                                    raw = ''.join(t.text or '' for t in cell.iter() if t.tag.endswith('}t'))
                                if any(v.tag.endswith('}f') for v in cell): raw += _t('【公式缓存值，未计算】')
                                values.append(cell.get('r', '?') + '=' + raw)
                            parts.append(' | '.join(values))
                    else:
                        parts.append(' '.join(t.text for t in root.iter() if t.text and t.tag.split('}')[-1] == 't'))
                return limited('\n'.join(parts))
        if suffix == '.pdf':
            try:
                from pypdf import PdfReader
                text = '\n'.join(page.extract_text() or '' for page in PdfReader(io.BytesIO(path.read_bytes())).pages)
            except ImportError:
                executable = shutil.which('pdftotext') or next((p for p in ('/opt/homebrew/bin/pdftotext', '/usr/local/bin/pdftotext') if Path(p).exists()), None)
                if not executable: return _t('【未读取：本机缺少PDF文字解析器】')
                result = subprocess.run([executable, str(path), '-'], capture_output=True, timeout=30)
                if result.returncode: return _t('【未读取：PDF损坏或加密】') + ' [stage=attachment_read; EXIT=' + str(result.returncode) + ']'
                text = result.stdout.decode('utf-8', errors='replace')
            return limited(text) if text.strip() else _t('【未读取：扫描PDF没有文字层】')
        return _t('【未读取：暂不支持此格式；图片、宏和嵌入对象未执行或识别】')
    except Exception as error:
        from cli_diagnostics import describe_error
        return _t('【未读取：附件缺失、损坏、加密或解析失败】') + ' ' + describe_error(error, 'attachment_read', include_detail=False)

def api_config():
    config = json.loads((BASE / 'settings.json').read_text())
    if config.get('ai_provider') == 'deepseek_harness':
        return config, ''
    address = endpoint(config.get('api_base', ''), language=config.get('ui_language', 'zh'))
    result = subprocess.run(['/usr/bin/security', 'find-generic-password', '-s', 'BensonMail-AI-API', '-a', address, '-w'],
                            capture_output=True, text=True, timeout=30)
    if result.returncode or not result.stdout.strip():
        from mail_check_diagnostics import MailCheckError
        raise MailCheckError('ai_analysis', 'AI_CREDENTIALS_MISSING', exit_code=result.returncode)
    return config, result.stdout.strip()

@localized
def analyze_api(message, folder):
    config, key = api_config()
    content = dict(message)
    attachment_folder = folder
    identifier = message.get('_policy_record_id', '')
    if (re.fullmatch(r'[a-f0-9]{64}', str(identifier)) and folder.name == 'work'
            and folder.parent == BASE / 'blocked_mail' / identifier):
        attachment_folder = folder.parent
    content['attachments'] = [dict(filename=a.get('filename', ''), type=a.get('type', ''),
        text=attachment_text(a.get('path', ''), attachment_folder, language=config.get('ui_language', 'zh'))) for a in message.get('attachments', [])]
    transport = complete
    if config.get('ai_provider') == 'deepseek_harness':
        from deepseek_harness_ai import complete as transport
    options = {'cli_path': config.get('harness_path', ''), 'reasoning_effort': config.get('cli_reasoning_effort', '')} if config.get('ai_provider') == 'deepseek_harness' else {}
    answer = transport(config.get('api_base', ''), config.get('cli_model', '') if config.get('ai_provider') == 'deepseek_harness' else config.get('api_model', ''), key,
                    [{'role': 'system', 'content': analysis_prompt(config.get('ui_language'), config.get('summary_prompt'))},
                     {'role': 'user', 'content': json.dumps(content, ensure_ascii=False)}], language=config.get('ui_language', 'zh'), **options)
    if config.get('ai_provider') == 'deepseek_harness':
        from assistant_tools import record_usage
        try: record_usage('deepseek_harness', config.get('cli_model', ''))
        except Exception: pass
    return answer

def test_connection(root=None):
    """Probe the saved provider through the same model/effort/streaming path as chat."""
    from mail_chat import _config
    from ai_probe import test_connection as probe
    home = Path(root) if root is not None else BASE
    return probe(home, _config(home))


if __name__ == '__main__':
    try:
        print(test_connection())
    except Exception as error:
        # Only the provider adapter's sanitized diagnostic reaches the interface.
        from cli_diagnostics import describe_error
        print(describe_error(error, 'test_api'))
        sys.exit(1)
