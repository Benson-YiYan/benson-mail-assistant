"""Finite CLI diagnostics: preserve codes without forwarding prompts or raw logs."""
import re

class CLIError(RuntimeError):
    def __init__(self, code, detail, *, exit_code=None, http_status=None, os_code=None, model='', stage='codex_request'):
        self.code=code;self.exit_code=self.returncode=exit_code
        self.http_status=http_status;self.errno=os_code;self.stage=stage
        fields=[code,'stage='+stage]
        if exit_code is not None:fields.append('EXIT='+str(exit_code))
        if http_status is not None:fields.append('HTTP='+str(http_status))
        if os_code is not None:fields.append('OS='+str(os_code))
        if model and re.fullmatch(r'[A-Za-z0-9][A-Za-z0-9._:/ -]{0,150}',model) and not model.startswith(('sk-','Bearer ')):
            fields.append('model='+model)
        super().__init__(detail+' ['+'; '.join(fields)+']')


def codex_failure(returncode, diagnostics='', *, model='', language='en', missing_output=False):
    text=str(diagnostics).lower()
    status=re.search(r'\b(?:http(?:/\d(?:\.\d)?)?(?:\s+status)?|status(?: code)?)[=: ]+([1-5]\d{2})\b',text)
    http=int(status[1]) if status else None
    code='CODEX_EXIT_NONZERO'
    messages=('Codex exited without a usable response; inspect CLI sign-in, configuration and network.','Codex 未返回可用回复，请检查 CLI 配置与网络；具体退出码见下方。','Codex no devolvió una respuesta válida; revisa su configuración y red.')
    if ('model' in text and any(x in text for x in ('not supported','unsupported','does not exist','not found','invalid model','unknown model'))):
        code='CODEX_MODEL_UNSUPPORTED'
        messages=('Codex rejected the configured model. Enter an available model ID, not its display name, or leave it blank to use the CLI default.','Codex 拒绝了当前模型。请填写可用的模型 ID，而不是显示名称；也可留空使用 CLI 默认模型。','Codex rechazó el modelo configurado. Usa un ID disponible, no su nombre visible, o deja el campo vacío para usar el predeterminado.')
    elif http in (401,403) or any(x in text for x in ('not logged in','please log in','please login','authentication failed','refresh token','token expired')):
        code='CODEX_AUTH_FAILED';messages=('Codex authentication or access was rejected. Sign in to the CLI and check account permissions.','Codex 登录或访问权限被拒绝，请检查 CLI 登录状态和账号权限。','Se rechazó la autenticación o el acceso de Codex; revisa la sesión y los permisos.')
    elif http==429 or any(x in text for x in ('usage limit','rate limit','quota exceeded')):
        code='CODEX_RATE_LIMIT';messages=('Codex usage or rate limit reached.','Codex 达到用量或请求频率限制。','Se alcanzó el límite de uso o solicitudes de Codex.')
    elif any(x in text for x in ('unexpected argument','unrecognized argument','unknown option','invalid value')):
        code='CODEX_ARGUMENT_INVALID';messages=('This Codex CLI rejected a launch argument or configuration value.','当前 Codex CLI 拒绝了启动参数或配置值。','La CLI de Codex rechazó un argumento o valor de configuración.')
    elif any(x in text for x in ('certificate','tls','ssl')):
        code='CODEX_TLS';messages=('Codex TLS or certificate validation failed.','Codex TLS 连接或证书验证失败。','Falló la conexión TLS o validación del certificado de Codex.')
    elif any(x in text for x in ('connection','network','timed out','timeout','dns','resolve host','stream disconnected')) or (http and http>=500):
        code='CODEX_NETWORK';messages=('Codex network request or response stream failed.','Codex 网络请求或响应流失败。','Falló la solicitud de red o el flujo de respuesta de Codex.')
    elif missing_output and not returncode:
        code='CODEX_OUTPUT_MISSING';messages=('Codex exited successfully but produced no response file.','Codex 已退出但没有生成回复文件。','Codex terminó pero no creó el archivo de respuesta.')
    index=0 if language not in ('zh','es') else (1 if language=='zh' else 2)
    return CLIError(code,messages[index],exit_code=returncode,http_status=http,model=model)


def harness_failure(returncode, diagnostic='', *, model='', language='en', missing_output=False):
    original=codex_failure(returncode,diagnostic,model=model,language=language,missing_output=missing_output)
    detail=str(original).split(' [',1)[0].replace('Codex','DeepSeek Harness')
    return CLIError(original.code.replace('CODEX_','HARNESS_'),detail,exit_code=returncode,
                    http_status=original.http_status,model=model,stage='harness_request')


def describe_error(error, stage='operation', *, include_detail=True):
    """Keep actionable machine data at UI boundaries, without dumping raw commands."""
    fields=['stage='+str(stage), 'type='+type(error).__name__]
    item=error;seen=set()
    for _ in range(6):
        if item is None or id(item) in seen:break
        seen.add(id(item))
        if item is not error:
            kind=type(item).__name__
            if re.fullmatch(r'[A-Za-z_][A-Za-z0-9_]{0,80}',kind):fields.append('cause='+kind)
        trace=item.__traceback__
        while trace is not None and trace.tb_next is not None:trace=trace.tb_next
        if trace is not None:
            filename=re.split(r'[/\\]',trace.tb_frame.f_code.co_filename)[-1]
            function=trace.tb_frame.f_code.co_name
            if re.fullmatch(r'[A-Za-z0-9_.-]{1,80}',filename) and re.fullmatch(r'[A-Za-z_][A-Za-z0-9_]{0,80}|<module>',function):
                fields.append('origin='+filename+':'+str(trace.tb_lineno)+':'+function)
        if type(item).__name__ == 'JSONDecodeError':
            for label,attribute in (('line','lineno'),('column','colno'),('position','pos')):
                number=getattr(item,attribute,None)
                if type(number) is int and 0<=number<2**31:fields.append(label+'='+str(number))
        if isinstance(item,TypeError):
            keyword=re.search(r"got an unexpected keyword argument '([A-Za-z_][A-Za-z0-9_]{0,63})'",str(item))
            if keyword:fields.append('unexpected_keyword='+keyword[1])
        if isinstance(item,TimeoutError) or type(item).__name__ == 'TimeoutExpired':
            if 'TIMEOUT=true' not in fields:fields.append('TIMEOUT=true')
        for label,names in (('HTTP',('http_status','status_code','status','code')),('OS',('errno',)),('WIN',('winerror',)),('EXIT',('exit_code','returncode')),('SMTP',('smtp_code',)),('TLS',('verify_code',))):
            for name in names:
                value=getattr(item,name,None)
                if type(value) is int and (label!='HTTP' or 100<=value<=599):
                    field=label+'='+str(value)
                    if field not in fields:fields.append(field)
                    break
        code=getattr(item,'code',None)
        if isinstance(code,str) and re.fullmatch('[A-Z][A-Z0-9_]{0,80}',code):
            value='CODE='+code
            if value not in fields:fields.append(value)
        recipients=getattr(item,'recipients',None)
        if isinstance(recipients,dict):
            for code in sorted({entry[0] for entry in recipients.values() if isinstance(entry,(tuple,list)) and entry and type(entry[0]) is int}):
                field='SMTP='+str(code)
                if field not in fields:fields.append(field)
        nested=item.__cause__ or (None if item.__suppress_context__ else item.__context__)
        if nested is None and isinstance(getattr(item,'reason',None),BaseException):nested=item.reason
        item=nested
    if isinstance(error,(ValueError,RuntimeError)):
        detail=str(error)
    elif isinstance(error,FileNotFoundError):detail='A required local file or executable was not found.'
    elif isinstance(error,PermissionError):detail='The operating system denied access to the requested file or resource.'
    elif isinstance(error,TimeoutError):detail='The operation exceeded its time limit.'
    elif isinstance(error,KeyError) and error.args and re.fullmatch(r'[A-Za-z_][A-Za-z0-9_.-]{0,63}',str(error.args[0])):
        detail='A required response field is missing: '+str(error.args[0])
    elif type(error).__module__ == 'smtplib':detail='The SMTP server rejected the operation.'
    elif isinstance(error,OSError):detail=error.strerror or 'An operating-system operation failed.'
    else:detail='The operation failed with '+type(error).__name__+'.'
    return (detail if include_detail else 'Operation failed.')+' ['+'; '.join(fields)+']'
