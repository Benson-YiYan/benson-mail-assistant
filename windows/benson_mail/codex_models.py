"""Discover model IDs through Codex's documented app-server protocol."""
import json
import queue
import subprocess
import threading
import time


def list_models(config, timeout=25):
    if __package__:
        from .cli_diagnostics import CLIError
        command=config.get('codex_command') or []
        if config.get('codex_path'): command=[config['codex_path']]
    else:
        from cli_diagnostics import CLIError
        from runtime_paths import codex_executable
        command=[codex_executable(config.get('codex_path',''))]
    if not isinstance(command,list) or not command:
        raise ValueError('Codex command is not configured.')
    process=subprocess.Popen([*command,'app-server'],stdin=subprocess.PIPE,stdout=subprocess.PIPE,
                             stderr=subprocess.DEVNULL,text=True,encoding='utf-8',
                             **({'creationflags':subprocess.CREATE_NO_WINDOW} if __package__ else {}))
    lines=queue.Queue()
    def receive():
        try:
            for line in process.stdout: lines.put(line)
        finally: lines.put(None)
    threading.Thread(target=receive,daemon=True).start()
    deadline=time.monotonic()+timeout
    def send(value):
        process.stdin.write(json.dumps(value)+'\n');process.stdin.flush()
    def response(identity):
        while True:
            remaining=deadline-time.monotonic()
            if remaining<=0: raise TimeoutError('Codex model/list timed out.')
            try: line=lines.get(timeout=remaining)
            except queue.Empty: raise TimeoutError('Codex model/list timed out.') from None
            if line is None: raise CLIError('CODEX_MODEL_LIST_FAILED','Codex closed the model catalog connection.',exit_code=process.poll(),stage='model_list')
            try: value=json.loads(line)
            except ValueError: continue
            if value.get('id')!=identity:continue
            if 'error' in value:
                code=value['error'].get('code')
                raise CLIError('CODEX_MODEL_LIST_FAILED','Codex rejected model/list (RPC='+str(code)+').',stage='model_list')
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
        if process.poll() is None: process.terminate()
        try:process.wait(timeout=3)
        except subprocess.TimeoutExpired:process.kill();process.wait()
        for pipe in (process.stdin,process.stdout):
            if pipe:pipe.close()
