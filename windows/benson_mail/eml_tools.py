"""Bounded MIME templates and exact original-message caches; no AI involved."""
import hashlib
import html
import os
import tempfile
from pathlib import Path
import re
from email import policy
from email.parser import BytesParser
from email.utils import formatdate, make_msgid
from html.parser import HTMLParser

MAX_EML_BYTES = 25 * 1024 * 1024
MAX_ORIGINAL_BYTES = 64 * 1024 * 1024
MAX_ATTACHMENT_BYTES = 18 * 1024 * 1024


class _Text(HTMLParser):
    def __init__(self):
        super().__init__(); self.parts=[]; self.hidden=0
    def handle_starttag(self, tag, attrs):
        if tag in ('script','style'): self.hidden += 1
        elif tag in ('p','br','div','li','tr'): self.parts.append('\n')
    def handle_endtag(self, tag):
        if tag in ('script','style'): self.hidden=max(0,self.hidden-1)
    def handle_data(self,data):
        if not self.hidden:self.parts.append(data)


def read_eml(path, *, template=True):
    path=Path(path).expanduser()
    if not path.is_absolute() or path.suffix.lower()!='.eml' or not path.is_file():
        raise ValueError('Choose an existing .eml file.')
    maximum=MAX_EML_BYTES if template else MAX_ORIGINAL_BYTES
    with path.open('rb') as source: raw=source.read(maximum+1)
    if not raw or len(raw)>maximum:
        raise ValueError('EML files must contain data and be no larger than 25 MiB.')
    message=BytesParser(policy=policy.default).parsebytes(raw)
    if not any(message.get(key) is not None for key in ('From','To','Subject','MIME-Version','Content-Type')):
        raise ValueError('This file does not contain a valid email message.')
    parts=list(message.walk())
    if len(parts)>1000:raise ValueError('The EML MIME structure is too complex.')
    attachments=[part for part in parts if part.get_content_disposition() in ('attachment','inline') or part.get_filename() or part.get('Content-ID')]
    if template and (len(attachments)>10 or sum(len(part.get_payload(decode=True) or b'') for part in attachments)>MAX_ATTACHMENT_BYTES):
        raise ValueError('EML attachments must total at most 18 MiB and 10 files.')
    return raw,message


def body_preview(message):
    part=message.get_body(preferencelist=('plain','html'))
    if part is None:return ''
    try:text=part.get_content(errors='replace')
    except (LookupError,UnicodeError,TypeError):text=(part.get_payload(decode=True) or b'').decode('utf-8','replace')
    if not isinstance(text,str):return ''
    if part.get_content_type()=='text/html':
        parser=_Text();parser.feed(text);text=''.join(parser.parts)
    return text.strip()


def _cache_folder(root, name):
    folder=Path(root).resolve()/name
    if folder.is_symlink():raise ValueError('EML cache folders cannot be symbolic links.')
    folder.mkdir(parents=True,exist_ok=True,mode=0o700)
    return folder


def _immutable(target, raw):
    if target.is_symlink():raise ValueError('EML cache files cannot be symbolic links.')
    fd,temporary=tempfile.mkstemp(prefix='.eml-',dir=target.parent)
    try:
        with os.fdopen(fd,'wb') as output:
            output.write(raw);output.flush();os.fsync(output.fileno())
        try:os.link(temporary,target)
        except FileExistsError:
            if hashlib.sha256(target.read_bytes()).digest()!=hashlib.sha256(raw).digest():
                raise ValueError('The cached EML failed its integrity check.')
    finally:Path(temporary).unlink(missing_ok=True)


def snapshot(root,path):
    raw,message=read_eml(path)
    folder=_cache_folder(root,'eml_templates')
    target=folder/(hashlib.sha256(raw).hexdigest()+'.eml')
    if target.is_symlink():raise ValueError('EML template cache cannot be a symbolic link.')
    _immutable(target,raw)
    return str(target),message


def cached_template(root,path):
    folder=(Path(root).resolve()/'eml_templates').resolve()
    file=Path(path).resolve()
    if file.parent!=folder or Path(path).is_symlink():raise ValueError('Choose a saved EML template.')
    raw,message=read_eml(file)
    if file.stem!=hashlib.sha256(raw).hexdigest():raise ValueError('The cached EML failed its integrity check.')
    return message


def attachment_names(message):
    return [part.get_filename() or ('inline '+part.get_content_type() if part.get('Content-ID') or part.get_content_disposition()=='inline' else 'attachment') for part in message.walk()
            if part.get_content_disposition() in ('attachment','inline') or part.get_filename() or part.get('Content-ID')]


def compose(root,template,sender,recipient,subject,body,attachments=()):
    message=cached_template(root,template)
    original=body_preview(message)
    if body.strip()!=original:
        for part in message.walk():
            if part.is_multipart() or part.get_content_disposition() in ('attachment','inline') or part.get_filename() or part.get('Content-ID'):continue
            subtype=part.get_content_subtype()
            if part.get_content_maintype()=='text' and subtype in ('plain','html'):
                content=body if subtype=='plain' else '<html><body>'+html.escape(body).replace('\n','<br>')+'</body></html>'
                part.set_content(content,subtype=subtype,charset='utf-8')
    keep={'mime-version','content-type','content-transfer-encoding','content-disposition','content-id','content-description','references','in-reply-to'}
    for name in list(message.keys()):
        if name.lower() not in keep:del message[name]
    message['From']=sender;message['To']=recipient;message['Subject']=subject
    message['Date']=formatdate(localtime=False);message['Message-ID']=make_msgid();message['Auto-Submitted']='auto-generated'
    existing=[part for part in message.walk() if part.get_content_disposition() in ('attachment','inline') or part.get_filename() or part.get('Content-ID')]
    total=sum(len(part.get_payload(decode=True) or b'') for part in existing)
    additions=list(attachments)
    if len(existing)+len(additions)>10 or total+sum(len(content) for _,content in additions)>MAX_ATTACHMENT_BYTES:
        raise ValueError('Attachments must total at most 18 MiB and 10 files, including imported EML attachments.')
    for name,content in additions:
        message.add_attachment(content,maintype='application',subtype='octet-stream',filename=name)
    return message


def cache_original(root,raw):
    if not isinstance(raw,bytes) or not raw or len(raw)>MAX_ORIGINAL_BYTES:
        raise ValueError('The original email is empty or larger than 25 MiB.')
    folder=_cache_folder(root,'original_eml')
    target=folder/(hashlib.sha256(raw).hexdigest()+'.eml')
    if target.is_symlink():raise ValueError('Original-email cache cannot be a symbolic link.')
    _immutable(target,raw)
    return str(target)


def original_bytes(root,metadata):
    root=Path(root).resolve()
    candidates=[]
    if metadata.get('raw_eml_path'):candidates.append(Path(metadata['raw_eml_path']))
    uid=str(metadata.get('uid') or '');key=str(metadata.get('mailbox_key') or '')
    if uid.isascii() and uid.isdigit():
        candidates.append(root/'mail_watch'/uid/'message.eml')
        if re.fullmatch('[a-fA-F0-9]{64}',key):candidates.append(root/'mailboxes'/key/'mail_watch'/uid/'message.eml')
    identity=str(metadata.get('message_id') or '').strip().strip('<>').casefold()
    for candidate in candidates:
        absolute=candidate.resolve()
        if not absolute.is_relative_to(root) or candidate.is_symlink() or not absolute.is_file():continue
        raw,message=read_eml(absolute,template=False)
        # New immutable cache records are bound by SHA256 filename; old UID caches
        # are reusable only when Message-ID proves that the UID was not reused.
        cached=absolute.parent.name=='original_eml' and absolute.stem==hashlib.sha256(raw).hexdigest()
        if cached or identity and str(message.get('Message-ID') or '').strip().strip('<>').casefold()==identity:
            return raw
    return None


def export_bytes(raw,destination, *, overwrite=False):
    destination=Path(destination).expanduser()
    if not destination.is_absolute() or destination.suffix.lower()!='.eml' or not destination.parent.is_dir():
        raise ValueError('Choose an existing destination folder and an .eml filename.')
    # Never silently overwrite a previous export.
    if destination.is_symlink():raise ValueError('The export destination cannot be a symbolic link.')
    with destination.open('wb' if overwrite else 'xb') as output:output.write(raw)
    return str(destination)


def export_name(subject,index=1):
    safe=re.sub(r'[\\/:*?"<>|\x00-\x1f]','_',str(subject or 'email')).strip(' .')[:100] or 'email'
    return safe+('' if index==1 else '-'+str(index))+'.eml'
