"""Probe the saved AI configuration using the same request path as conversations."""
if __package__:
    from . import mail_chat as chat
else:
    import mail_chat as chat


def test_connection(root, config):
    provider = config.get('ai_provider', 'codex')
    answer = chat._complete(root, config, [
        {'role':'system','content':'This is a connection test. Do not use tools, read files, or access email. Reply briefly.'},
        {'role':'user','content':'Reply with OK.'},
    ], on_delta=lambda _: None)
    if not isinstance(answer,str) or not answer.strip():
        raise RuntimeError('[AI_PROBE_EMPTY_RESPONSE] The AI returned no response to the actual test request.')
    model = config.get('api_model' if provider == 'api' else 'cli_model', '') or '(tool default)'
    effort = config.get('cli_reasoning_effort', '') if provider != 'api' else ''
    language = chat._language(config)
    text={'zh':'AI 实际请求成功（使用已保存配置）。','en':'The actual AI request succeeded using the saved configuration.','es':'La solicitud real de IA se completó con la configuración guardada.'}[language]
    return text+' [provider='+provider+'; model='+model+('; effort='+effort if effort else '')+']'
