"""Discover model IDs through Codex's documented app-server protocol."""
import json
import os
import signal
import queue
import subprocess
import threading
import time



def _windows_job(process):
    """Own this request's descendants even when its Node launcher exits early."""
    job = None
    try:
        import win32api
        import win32job
        job = win32job.CreateJobObject(None, None)
        limits = win32job.QueryInformationJobObject(job, win32job.JobObjectExtendedLimitInformation)
        limits['BasicLimitInformation']['LimitFlags'] |= win32job.JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE
        win32job.SetInformationJobObject(job, win32job.JobObjectExtendedLimitInformation, limits)
        handle = win32api.OpenProcess(0x0100 | 0x0001, False, process.pid)  # SET_QUOTA | TERMINATE
        try: win32job.AssignProcessToJobObject(job, handle)
        finally: handle.Close()
        return job
    except Exception:
        # Older/nested host jobs can deny assignment; bounded taskkill remains.
        if job is not None:
            try: job.Close()
            except Exception: pass
        return None

def list_models(config, timeout=25, allow_wrapper=False):
    language = config.get('ui_language', 'zh') if config.get('ui_language') in ('zh', 'en', 'es') else 'zh'
    messages = {
        'missing': ('尚未配置 Codex 命令行程序。', 'Codex command is not configured.', 'La CLI de Codex no está configurada.'),
        'wrapper': ('Windows 获取模型列表需选择原生 codex.exe；脚本包装器可能遗留子进程，请重新选择。', 'On Windows, select the native codex.exe for model discovery; script wrappers can leave child processes behind.', 'En Windows, selecciona el codex.exe nativo; los lanzadores de script pueden dejar procesos secundarios.'),
        'timeout': ('获取 Codex 模型列表超时。', 'Loading the Codex model list timed out.', 'Se agotó el tiempo para cargar la lista de modelos de Codex.'),
    }
    localized = tuple(item[{'zh': 0, 'en': 1, 'es': 2}[language]] for item in messages.values())
    if __package__:
        from .cli_diagnostics import CLIError
        command=config.get('codex_command') or []
        if config.get('codex_path'): command=[config['codex_path']]
    else:
        from cli_diagnostics import CLIError
        from runtime_paths import codex_executable
        command=[codex_executable(config.get('codex_path',''))]
    if not isinstance(command,list) or not command:
        raise ValueError(localized[0])
    if os.name == 'nt' and len(command) != 1 and not allow_wrapper:
        raise ValueError(localized[1])
    process=subprocess.Popen([*command,'app-server'],stdin=subprocess.PIPE,stdout=subprocess.PIPE,
                             stderr=subprocess.DEVNULL,text=True,encoding='utf-8',
                             creationflags=getattr(subprocess, 'CREATE_NO_WINDOW', 0),
                             start_new_session=(os.name != 'nt'))
    job = _windows_job(process) if os.name == 'nt' else None
    lines=queue.Queue()
    def receive():
        try:
            for line in process.stdout: lines.put(line)
        finally: lines.put(None)
    reader = threading.Thread(target=receive,daemon=True)
    reader.start()
    deadline=time.monotonic()+timeout
    def send(value):
        process.stdin.write(json.dumps(value)+'\n');process.stdin.flush()
    def response(identity):
        while True:
            remaining=deadline-time.monotonic()
            if remaining<=0: raise TimeoutError(localized[2])
            try: line=lines.get(timeout=remaining)
            except queue.Empty: raise TimeoutError(localized[2]) from None
            if line is None: raise CLIError('CODEX_MODEL_LIST_FAILED','Codex closed the model catalog connection.',exit_code=process.poll(),stage='model_list')
            try: value=json.loads(line)
            except ValueError: continue
            if value.get('id')!=identity:continue
            if 'error' in value:
                code=value['error'].get('code')
                reject = ('Codex 拒绝了模型列表请求。', 'Codex rejected the model-list request.', 'Codex rechazó la solicitud de la lista de modelos.')[{'zh': 0, 'en': 1, 'es': 2}[language]]
                raise CLIError('CODEX_MODEL_LIST_FAILED',reject+' (RPC='+str(code)+').',stage='model_list')
            return value.get('result',{})
    try:
        send({'id':1,'method':'initialize','params':{'clientInfo':{'name':'mail_assistant','version':'1.0'}}})
        response(1);send({'method':'initialized'})
        models=[];cursor=None
        for page in range(20):
            send({'id':page+2,'method':'model/list','params':{'cursor':cursor,'limit':100,'includeHidden':False}})
            result=response(page+2)
            for item in result.get('data',[]):
                model=item.get('model')
                if not isinstance(model,str) or not model or item.get('hidden'):continue
                if any(m['id']==model for m in models):continue
                efforts=[e['reasoningEffort'] for e in item.get('supportedReasoningEfforts',[]) if isinstance(e.get('reasoningEffort'),str)]
                models.append({'id':model,'name':item.get('displayName') or model,'efforts':efforts})
            cursor=result.get('nextCursor')
            if not cursor: return {'models':models}
        raise RuntimeError('Codex model catalog exceeded the pagination limit.')
    finally:
        # npm/Node launchers can spawn the actual server. Kill only this request's
        # process tree, or its inherited stdout can keep the reader blocked forever.
        if os.name == 'nt':
            if job is not None:
                try: job.Close()
                except Exception: pass
            if process.poll() is None:
                try:
                    subprocess.run(['taskkill', '/PID', str(process.pid), '/T', '/F'],
                                   stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL,
                                   creationflags=getattr(subprocess, 'CREATE_NO_WINDOW', 0), timeout=3)
                except (OSError, subprocess.TimeoutExpired):
                    pass
        else:
            try: os.killpg(process.pid, signal.SIGTERM)
            except (ProcessLookupError, PermissionError): pass
        try: process.wait(timeout=1)
        except subprocess.TimeoutExpired:
            process.kill()
            process.wait(timeout=1)
        if os.name != 'nt':
            # The wrapper may have exited while a descendant ignored SIGTERM.
            try: os.killpg(process.pid, signal.SIGKILL)
            except (ProcessLookupError, PermissionError): pass
        reader.join(timeout=.5)
        if process.stdin: process.stdin.close()
        # close() takes the reader's lock. Never wait on it if a descendant still
        # holds the pipe despite platform cleanup failing; this is a daemon thread.
        if process.stdout and not reader.is_alive(): process.stdout.close()
