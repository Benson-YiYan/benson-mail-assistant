"""Structured, privacy-safe diagnostics for the mailbox checker and its workers."""
from contextlib import contextmanager
import errno
import re
import socket
import ssl
from subprocess import TimeoutExpired
from urllib.error import URLError


PHASES = {
    'check': ('检查邮箱', 'Check mailbox', 'Comprobar buzón'),
    'settings': ('读取邮箱设置', 'Read mailbox settings', 'Leer la configuración del buzón'),
    'credentials': ('读取邮箱凭据', 'Load mailbox credentials', 'Leer las credenciales del buzón'),
    'folder_list': ('获取邮箱文件夹列表', 'List mailbox folders', 'Listar carpetas del buzón'),
    'connect': ('连接或打开邮箱', 'Connect or open mailbox', 'Conectar o abrir el buzón'),
    'scan': ('扫描邮件列表', 'Scan message list', 'Revisar la lista de mensajes'),
    'fetch': ('下载邮件', 'Fetch message', 'Descargar mensaje'),
    'message_read': ('解析邮件或附件', 'Read message or attachments', 'Leer mensaje o adjuntos'),
    'queue': ('读取或保存本地查信进度', 'Read or save local check progress', 'Leer o guardar el progreso local'),
    'rules': ('执行来信规则', 'Apply incoming rules', 'Aplicar reglas de correo'),
    'ai_consent': ('检查 Gmail 的 AI 授权', 'Check Gmail AI consent', 'Comprobar el consentimiento de Gmail para IA'),
    'ai_analysis': ('调用 AI 分析邮件', 'Analyze message with AI', 'Analizar mensaje con IA'),
    'report_save': ('保存本地邮件报告', 'Save local email report', 'Guardar el informe de correo'),
    'ack': ('记录邮件已处理', 'Mark message processed', 'Registrar mensaje procesado'),
    'status': ('写入后台运行状态', 'Write background status', 'Escribir el estado del servicio'),
}
REASONS = {
    'UNCLASSIFIED': ('程序在此阶段失败，未提供更具体的错误原因。', 'The program failed at this stage without a more specific diagnostic.', 'El programa falló en esta fase sin un diagnóstico más específico.'),
    'MAIL_UIDVALIDITY_CHANGED': ('邮箱服务器更换了文件夹的 UIDVALIDITY；为避免混淆邮件，保留本地进度并停止处理此文件夹。', 'The server changed the folder UIDVALIDITY. Processing stopped for this folder and local progress was preserved to avoid confusing messages.', 'El servidor cambió el UIDVALIDITY de la carpeta. Se detuvo su procesamiento y se conservó el progreso local para evitar confundir mensajes.'),
    'MAIL_UIDVALIDITY_INVALID': ('服务器没有返回有效的文件夹 UIDVALIDITY。', 'The server did not return a valid folder UIDVALIDITY.', 'El servidor no devolvió un UIDVALIDITY de carpeta válido.'),
    'MAIL_PROFILE_STATE_MISMATCH': ('本地进度属于另一个邮箱连接；请核对已配置的邮箱和文件夹。', 'Local progress belongs to another mailbox connection. Check the configured account and folder.', 'El progreso local pertenece a otra conexión. Comprueba la cuenta y carpeta configuradas.'),
    'MAIL_CREDENTIALS_MISSING': ('未找到该邮箱的登录凭据。请在邮箱设置中重新保存或登录。', 'No credentials were found for this mailbox. Save them or sign in again in mailbox settings.', 'No se encontraron credenciales. Guárdalas o vuelve a iniciar sesión en la configuración.'),
    'MAIL_NO_FOLDERS': ('服务器没有返回可读取的邮件文件夹。', 'The server did not return any readable mail folders.', 'El servidor no devolvió carpetas de correo que se puedan leer.'),
    'MAIL_FETCH_REJECTED': ('服务器拒绝读取这封邮件。', 'The server rejected the request to fetch this message.', 'El servidor rechazó la solicitud de descargar este mensaje.'),
    'MAIL_FETCH_EMPTY': ('服务器没有返回邮件内容；邮件可能已被移动或删除。', 'The server returned no message content. The message may have been moved or deleted.', 'El servidor no devolvió contenido. Es posible que el mensaje se haya movido o eliminado.'),
    'MAIL_FETCH_DATE_MISSING': ('服务器没有在邮件响应中提供收件时间。', 'The server did not include the received time in the message response.', 'El servidor no incluyó la fecha de recepción en la respuesta.'),
    'MAIL_IMAP_REJECTED': ('邮箱服务器拒绝 IMAP 操作。', 'The mailbox server rejected the IMAP operation.', 'El servidor rechazó la operación IMAP.'),
    'MAIL_CONNECTION_FAILED': ('邮箱连接或服务器操作失败。具体服务器诊断见应用提示。', 'The mailbox connection or server operation failed. See the app alert for the server diagnostic.', 'Falló la conexión o la operación del servidor. Consulta el aviso de la aplicación.'),
    'MAIL_READER_RESPONSE_INVALID': ('邮件读取进程没有返回有效结果。', 'The mail reader process did not return a valid result.', 'El proceso de lectura no devolvió un resultado válido.'),
    'MAIL_EXPORT_RESPONSE_INVALID': ('报告保存进程没有返回有效结果。', 'The report writer process did not return a valid result.', 'El proceso de escritura del informe no devolvió un resultado válido.'),
    'GMAIL_AI_CONSENT_REQUIRED': ('该 Gmail 邮箱尚未同意把邮件内容交给 AI 分析。请在该邮箱的设置中开启授权。', 'This Gmail account has not agreed to share message content with AI. Enable consent in its mailbox settings.', 'Esta cuenta de Gmail no ha autorizado el envío de contenido a la IA. Activa el consentimiento en la configuración del buzón.'),
    'AI_CREDENTIALS_MISSING': ('没有找到所选 AI 地址的 API 密钥。请在 AI 服务中重新保存。', 'No API key was found for the selected AI address. Save it again in AI Services.', 'No se encontró la clave API para la dirección de IA seleccionada. Guárdala de nuevo en Servicios de IA.'),
    'AI_SERVICE_ERROR': ('AI 服务返回错误。具体服务诊断见应用提示。', 'The AI service returned an error. See the app alert for the service diagnostic.', 'El servicio de IA devolvió un error. Consulta el aviso de la aplicación.'),
    'AI_INVALID_CONFIGURATION': ('AI 服务配置无效。请核对 AI 服务中的地址、模型或登录设置。', 'The AI service configuration is invalid. Check its address, model, or sign-in in AI Services.', 'La configuración de IA no es válida. Comprueba la dirección, el modelo o el inicio de sesión.'),
    'AI_CLI_EXIT': ('AI 命令行工具未成功完成。请检查该工具的登录状态与模型设置。', 'The AI command line tool did not complete successfully. Check its sign-in and model settings.', 'La herramienta de línea de comandos de IA no terminó correctamente. Comprueba el acceso y el modelo.'),
    'AI_CLI_MISSING': ('找不到配置的 AI 命令行工具。请在 AI 服务中核对安装位置。', 'The configured AI command line tool was not found. Check its installation path in AI Services.', 'No se encontró la herramienta de línea de comandos configurada. Comprueba su ruta de instalación.'),
    'AI_NO_REPORT': ('AI 没有生成可保存的邮件报告。', 'AI did not generate a report to save.', 'La IA no generó un informe para guardar.'),
    'CANCELLED': ('分析已停止，邮件保持待处理。', 'Analysis was stopped; mail remains pending.', 'El análisis se detuvo; el correo sigue pendiente.'),
    'HTTP_ERROR': ('服务器返回了 HTTP 错误。请根据阶段和状态码排查。', 'A server returned an HTTP error. Use the stage and status code to identify the source.', 'Un servidor devolvió un error HTTP. Usa la fase y el código para identificar el origen.'),
    'OS_DISK_FULL': ('磁盘或存储配额没有剩余空间；请腾出空间后重试。', 'The disk is full or its storage quota was exceeded. Free some space and try again.', 'El disco está lleno o se superó la cuota. Libera espacio y vuelve a intentarlo.'),
    'OS_PERMISSION': ('系统拒绝访问所需文件或资源；请检查应用权限。', 'The operating system denied access to a required resource. Check app permissions.', 'El sistema denegó el acceso a un recurso necesario. Comprueba los permisos.'),
    'OS_NOT_FOUND': ('找不到所需的本地文件或目录。', 'A required local file or folder was not found.', 'No se encontró un archivo o carpeta local necesario.'),
    'OS_READ_ONLY': ('目标磁盘或文件系统为只读，无法写入。', 'The destination filesystem is read only and cannot be written to.', 'El sistema de archivos de destino es de solo lectura y no se puede escribir.'),
    'OS_ERROR': ('系统操作失败，详见系统错误码。', 'An operating system operation failed. See the system error code.', 'Falló una operación del sistema. Consulta el código de error.'),
    'DNS_ERROR': ('无法解析服务器域名。', 'The server hostname could not be resolved.', 'No se pudo resolver el nombre del servidor.'),
    'TLS_ERROR': ('TLS 加密连接或证书验证失败。', 'The TLS connection or certificate verification failed.', 'Falló la conexión TLS o la validación del certificado.'),
    'NETWORK_REFUSED': ('服务器或代理拒绝连接。', 'The server or proxy refused the connection.', 'El servidor o el proxy rechazaron la conexión.'),
    'TIMEOUT': ('等待此步骤完成时超时。', 'This step timed out.', 'Se agotó el tiempo de espera de esta fase.'),
    'INVALID_DATA': ('此阶段读取到的数据无效或损坏。', 'The data read at this stage was invalid or damaged.', 'Los datos leídos en esta fase no eran válidos o estaban dañados.'),
}

TYPES = frozenset('CLIError Error error abort TimeoutError ConnectionError ConnectionResetError ConnectionRefusedError BrokenPipeError SSLError SSLCertVerificationError gaierror MailConnectionError GmailAPIError GmailNetworkError HTTPError URLError AIDiagnosticError AIConfigurationError ContextLengthError OAuthDiagnosticError ValueError RuntimeError TypeError OSError PermissionError FileNotFoundError FileExistsError JSONDecodeError CancelledError TimeoutExpired UnicodeDecodeError AttributeError KeyError LookupError StopIteration MailCheckError'.split())
CODES = frozenset('CODEX_MODEL_LIST_FAILED CODEX_MODEL_UNSUPPORTED CODEX_AUTH_FAILED CODEX_RATE_LIMIT CODEX_ARGUMENT_INVALID CODEX_TLS CODEX_NETWORK CODEX_OUTPUT_MISSING CODEX_EXIT_NONZERO CODEX_START_FAILED HARNESS_MODEL_UNSUPPORTED HARNESS_AUTH_FAILED HARNESS_RATE_LIMIT HARNESS_ARGUMENT_INVALID HARNESS_TLS HARNESS_NETWORK HARNESS_OUTPUT_MISSING HARNESS_EXIT_NONZERO HARNESS_START_FAILED MAIL_PROXY MAIL_LOCAL_FILE_MISSING MAIL_LOCAL_PERMISSION MAIL_TLS_CERTIFICATE MAIL_TLS MAIL_DNS MAIL_TIMEOUT MAIL_CONNECTION_REFUSED MAIL_AUTH_REJECTED MAIL_OPERATION MAIL_READER_RESPONSE_INVALID GMAIL_PROXY GMAIL_OAUTH GMAIL_LABEL GMAIL_MESSAGES_LIST GMAIL_MESSAGES_GET AI_NETWORK AI_LOCAL_FILE_MISSING AI_LOCAL_PERMISSION AI_TLS_CERTIFICATE AI_DNS AI_TIMEOUT AI_CONNECTION_REFUSED AI_RESPONSE_LIMIT AI_REQUEST_LIMIT AI_RESPONSE_JSON_INVALID AI_OUTPUT_TRUNCATED AI_RESPONSE_EMPTY AI_CONTEXT_LENGTH AI_STREAM_PROVIDER AI_STREAM_INVALID AI_STREAM_LIMIT AI_STREAM_INCOMPLETE AI_HARNESS_FAILED AI_CANCELLED'.split())
SAFE_DETAILS = {'CLIError', 'MailConnectionError', 'AIDiagnosticError', 'AIConfigurationError', 'ContextLengthError', 'OAuthDiagnosticError', 'GmailAPIError', 'GmailNetworkError'}


class MailCheckError(RuntimeError):
    def __init__(self, phase, reason, *, exit_code=None):
        super().__init__(reason)
        self.mail_check_phase = phase
        self.mail_check_reason = reason
        self.returncode = exit_code


@contextmanager
def check_stage(phase):
    """Add the innermost phase without changing the existing exception type."""
    try:
        yield
    except Exception as error:
        if not getattr(error, 'mail_check_phase', None):
            error.mail_check_phase = phase
        raise


def _bounded_int(value):
    return value if type(value) is int and -(2**31) <= value < 2**32 else None


def safe_facts(data):
    if not isinstance(data, dict):
        return {}
    result = {}
    for field, choices in (('phase', PHASES), ('reason', REASONS), ('type', TYPES)):
        value = data.get(field)
        if isinstance(value, str) and value in choices:
            result[field] = value
    for field in ('http_code', 'os_code', 'windows_code', 'tls_code', 'exit_code'):
        value = _bounded_int(data.get(field))
        if value is not None and (field != 'http_code' or 100 <= value <= 599):
            result[field] = value
    source = data.get('source_code')
    if isinstance(source, str) and (source in CODES or re.fullmatch(r'AI_HTTP_[1-5]\d{2}', source)):
        result['source_code'] = source
    return result


def _chain(error):
    examined = set()
    pending = [error]
    while pending:
        item = pending.pop()
        if isinstance(item, BaseException) and id(item) not in examined:
            examined.add(id(item))
            yield item
            if item.__cause__ or not item.__suppress_context__:
                pending.append(item.__cause__ or item.__context__)
            if isinstance(item, URLError):
                pending.append(item.reason)


def _reason_from_item(item, details, source):
    if source in ('MAIL_DNS', 'AI_DNS') or isinstance(item, socket.gaierror):
        return 'DNS_ERROR'
    if source in ('MAIL_TIMEOUT', 'AI_TIMEOUT') or isinstance(item, (TimeoutError, TimeoutExpired)):
        return 'TIMEOUT'
    if source in ('MAIL_TLS_CERTIFICATE', 'MAIL_TLS', 'AI_TLS_CERTIFICATE') or isinstance(item, ssl.SSLError):
        return 'TLS_ERROR'
    if source in ('MAIL_CONNECTION_REFUSED', 'AI_CONNECTION_REFUSED') or isinstance(item, ConnectionRefusedError):
        return 'NETWORK_REFUSED'
    native, windows = details.get('os_code'), details.get('windows_code')
    if native in (errno.ENOSPC, getattr(errno, 'EDQUOT', 122)) or windows in (39, 112):
        return 'OS_DISK_FULL'
    if native in (errno.EACCES, errno.EPERM) or windows == 5 or isinstance(item, PermissionError):
        return 'OS_PERMISSION'
    if native == errno.EROFS or windows == 19:
        return 'OS_READ_ONLY'
    if native == errno.ENOENT or windows in (2, 3) or isinstance(item, FileNotFoundError):
        return 'OS_NOT_FOUND'
    if details.get('http_code') is not None:
        return 'HTTP_ERROR'
    if type(item).__name__ == 'AIConfigurationError':
        return 'AI_INVALID_CONFIGURATION'
    if type(item).__name__ in ('AIDiagnosticError', 'ContextLengthError', 'CLIError'):
        return 'AI_SERVICE_ERROR'
    if source == 'MAIL_AUTH_REJECTED' or type(item).__name__ in ('MailConnectionError', 'GmailNetworkError', 'OAuthDiagnosticError'):
        return 'MAIL_CONNECTION_FAILED'
    if isinstance(item, ValueError):
        return 'INVALID_DATA'
    if isinstance(item, OSError) or native is not None or windows is not None:
        return 'OS_ERROR'
    return 'UNCLASSIFIED'


def check_facts(error, fallback='check'):
    """Extract machine data without storing unrestricted exception/provider text."""
    facts = {}
    reason = None
    chain = tuple(_chain(error))
    for item in chain:
        worker = safe_facts(getattr(item, 'mail_check_worker', None))
        for field, value in worker.items():
            facts.setdefault(field, value)
        phase = getattr(item, 'mail_check_phase', None)
        if phase in PHASES:
            facts.setdefault('phase', phase)
        explicit = getattr(item, 'mail_check_reason', None)
        if explicit in REASONS:
            facts.setdefault('reason', explicit)
        if type(item).__name__ in TYPES:
            facts.setdefault('type', type(item).__name__)
        details = {}
        for field, names in (
            ('http_code', ('http_status', 'status_code', 'code', 'status')),
            ('os_code', ('errno',)), ('windows_code', ('winerror',)),
            ('tls_code', ('verify_code',)), ('exit_code', ('returncode',)),
        ):
            for name in names:
                number = _bounded_int(getattr(item, name, None))
                if number is not None and (field != 'http_code' or 100 <= number <= 599):
                    details[field] = number
                    break
        if 'http_code' not in details:
            response = getattr(item, 'response', None)
            number = getattr(response, 'status_code', getattr(response, 'status', None))
            if type(number) is int and 100 <= number <= 599:
                details['http_code'] = number
        if type(item).__name__ in SAFE_DETAILS:
            text = str(item)
            for field, pattern in (
                ('http_code', r'\b(?:AI_HTTP_|HTTP(?:\s+|=))([1-5]\d{2})\b'),
                ('os_code', r'\b(?:OS|errno)=(-?\d{1,10})\b'),
                ('windows_code', r'\b(?:Win32|winerror)=(-?\d{1,10})\b'),
                ('tls_code', r'\b(?:TLS|verify_code)=(-?\d{1,10})\b'),
            ):
                match = re.search(pattern, text)
                if match:
                    details.setdefault(field, int(match[1]))
            for source in re.findall(r'\[((?:MAIL|GMAIL|AI|CODEX|HARNESS)_[A-Z0-9_]+)(?:[;\]])', text):
                if source in CODES or re.fullmatch(r'AI_HTTP_[1-5]\d{2}', source):
                    details.setdefault('source_code', source)
                    break
        for field, value in details.items():
            facts.setdefault(field, value)
        source = getattr(item, 'code', None)
        if source in CODES:
            details['source_code'] = source
            facts.setdefault('source_code', source)
        classified = _reason_from_item(item, details, details.get('source_code'))
        # A more specific underlying error outranks an outer wrapper's fallback.
        if classified != 'UNCLASSIFIED' and (reason is None or reason in ('MAIL_CONNECTION_FAILED', 'AI_SERVICE_ERROR', 'OS_ERROR', 'INVALID_DATA')):
            reason = classified
    facts.setdefault('phase', fallback if fallback in PHASES else 'check')
    facts.setdefault('reason', reason or 'UNCLASSIFIED')
    facts.setdefault('type', 'Error')
    return safe_facts(facts)


def check_marker(facts):
    fields = [('stage', facts.get('phase', 'check')), ('reason', facts.get('reason', 'UNCLASSIFIED')),
              ('HTTP', facts.get('http_code', 'none')), ('OS', facts.get('os_code', 'none'))]
    fields.extend((name, facts[key]) for name, key in [('WIN', 'windows_code'), ('TLS', 'tls_code'), ('EXIT', 'exit_code'), ('CODE', 'source_code')] if key in facts)
    return '[MAIL_CHECK_FAILED; ' + facts.get('type', 'Error') + '; ' + '; '.join(f'{key}={value}' for key, value in fields) + ']'


def check_message(error, facts, language):
    lang = {'en': 1, 'es': 2, 'chinglish': 1}.get(language, 0)
    phase = PHASES[facts['phase']][lang]
    reason = REASONS[facts['reason']][lang]
    retry = ('未完成邮件会重试。', 'Unfinished messages will be retried.', 'Se reintentará el procesamiento de los mensajes pendientes.')[lang]
    result = f'{phase}：{reason}' if lang == 0 else f'{phase}: {reason}'
    detail = str(error) if type(error).__name__ in SAFE_DETAILS else ''
    return '\n'.join(filter(None, (result, detail, retry, check_marker(facts))))


def worker_error(data, phase, fallback_reason, *, exit_code=None):
    """Restore a child failure without forwarding arbitrary child stdout/stderr."""
    error = MailCheckError(phase, fallback_reason, exit_code=exit_code)
    if isinstance(data, dict):
        facts = safe_facts(data)
        if facts:
            if exit_code is not None:
                facts['exit_code'] = exit_code
            error.mail_check_worker = facts
    return error
