"""Render blocked mail as a readable local report without invoking AI."""
import email
import email.policy
import re


LABELS = {
    'zh': ('被屏蔽邮件原文', '屏蔽原因', '黑名单', '不在白名单', '垃圾邮件',
           '发件人', '收件人', '主题', '日期', '收件邮箱', '正文', '附件', '无文字正文'),
    'en': ('Blocked email original', 'Blocked because', 'Blocklist', 'Not on allowlist', 'Spam',
           'From', 'To', 'Subject', 'Date', 'Mailbox', 'Body', 'Attachments', 'No text body'),
    'es': ('Correo bloqueado: original', 'Motivo del bloqueo', 'Lista de bloqueo',
           'Fuera de la lista de permitidos', 'Correo no deseado', 'Remitente',
           'Destinatario', 'Asunto', 'Fecha', 'Buzón', 'Cuerpo', 'Adjuntos', 'Sin cuerpo de texto'),
}


def render_original(message, reason, language='zh', raw=None):
    labels = LABELS.get('en' if language == 'chinglish' else language, LABELS['zh'])
    title, why, blacklist, allowlist, spam, sender, recipient, subject, date, mailbox, body, attachments, empty = labels
    parsed = email.message_from_bytes(raw, policy=email.policy.default) if raw else None
    lines = [
        f"{sender}: {parsed.get('From', '') if parsed else message.get('from') or message.get('sender', '')}",
        f"{recipient}: {parsed.get('To', '') if parsed else message.get('to', '')}",
        f"{subject}: {parsed.get('Subject', '') if parsed else message.get('subject', '')}",
        f"{date}: {parsed.get('Date', '') if parsed else message.get('date') or message.get('received_at') or message.get('received', '')}",
        f"{mailbox}: {message.get('mailbox_account', '')}",
    ]
    bodies = []
    names = []
    if parsed:
        for part in parsed.walk():
            if part.is_multipart():
                continue
            name = part.get_filename()
            if name or part.get_content_disposition() == 'attachment':
                names.append(name or 'attachment')
            elif part.get_content_type() in ('text/plain', 'text/html'):
                try:
                    text = part.get_content()
                except (LookupError, UnicodeError, ValueError):
                    text = (part.get_payload(decode=True) or b'').decode('utf-8', errors='replace')
                bodies.append((part.get_content_type(), str(text)))
    else:
        for item in message.get('bodies', []):
            bodies.append((item.get('type', 'text/plain'), str(item.get('text', ''))))
        if not bodies and message.get('body') is not None:
            bodies.append(('text/plain', str(message['body'])))
        names = [str(item.get('filename') or item.get('name') or 'attachment')
                 for item in message.get('attachments', [])]
    if __package__:
        from .mail_chat import readable_body
    else:
        from mail_chat import readable_body
    text = readable_body({'bodies': [{'type': kind, 'text': text} for kind, text in bodies],
                          'body': message.get('body')})
    lines.extend(('', f'{body}:', text or empty))
    if names:
        lines.extend(('', f'{attachments}:'))
        lines.extend(f'- {name}' for name in names)
    content = '\n'.join(lines)
    fence = '`' * max(3, max((len(run) for run in re.findall(r'`+', content)), default=0) + 1)
    reason_label = {'blacklist': blacklist, 'not_whitelisted': allowlist, 'spam': spam}.get(reason, reason)
    return f'## {title}\n\n{why}: {reason_label}\n\n{fence}text\n{content}\n{fence}\n'


def readable_saved_report(text):
    """Clean the HTML blocks written by older versions, for the report viewer."""
    from .mail_chat import _readable_html
    return re.sub(
        r'(?ms)^(正文|Body|Cuerpo) \(text/html\):\r?\n(.*?)(?=\r?\n(?:\r?\n(?:正文|Body|Cuerpo) \(text/(?:plain|html)\):|\r?\n(?:附件|Attachments|Adjuntos):|`{3,}[ \t]*$)|\Z)',
        lambda match: match[1] + ':\n' + _readable_html(match[2]),
        text,
    )
