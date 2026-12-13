import sys
from pathlib import Path
sys.path.insert(0,str(Path(__file__).resolve().parents[1]/'Runtime'))
import agent_memory as memory
import mail_agent as agent
import json
import tempfile
import unittest
from pathlib import Path
from unittest.mock import patch

class AgentMemoryTests(unittest.TestCase):
    def setUp(self):
        self.temp=tempfile.TemporaryDirectory();self.root=Path(self.temp.name).resolve()/'data';self.root.mkdir()
        self.workspace=self.root.parent/'workspace'
        self.documents_patch=patch.object(agent,'_documents',return_value=self.root.parent);self.documents_patch.start()
    def tearDown(self):self.documents_patch.stop();self.temp.cleanup()
    def test_defaults_and_existing_notes_are_preserved(self):
        notes=memory.read(self.workspace)
        self.assertIn('memory.md',notes)
        p=self.workspace/'agent.md';p.write_text('Use concise answers.')
        self.assertEqual(memory.read(self.workspace)['agent.md'],'Use concise answers.')
    def test_save_detects_concurrent_edit(self):
        notes=memory.read(self.workspace)
        (self.workspace/'memory.md').write_text('external change')
        with self.assertRaisesRegex(ValueError,'changed'):
            memory.save(self.workspace,'memory.md','my text',notes['memory.md_revision'])
    def test_forbid_does_not_apply_model_update(self):
        notes=memory.read(self.workspace)
        self.assertFalse(memory.update(self.workspace,json.dumps({'memory_update':'changed'}),'forbid',notes))
        self.assertEqual(memory.read(self.workspace)['memory.md'],notes['memory.md'])
    def test_auto_persists_without_modifying_custom_instructions(self):
        notes=memory.read(self.workspace)
        self.assertTrue(memory.update(self.workspace,json.dumps({'memory_update':'User prefers Spanish.'}),'auto',notes))
        loaded=memory.read(self.workspace)
        self.assertEqual(loaded['memory.md'],'User prefers Spanish.')
        self.assertEqual(loaded['agent.md'],notes['agent.md'])
    def test_invalid_utf8_can_be_repaired_but_not_auto_overwritten(self):
        memory.ensure(self.workspace);(self.workspace/'memory.md').write_bytes(b'bad\xff')
        notes=memory.read(self.workspace)
        self.assertIn('memory.md',notes['errors'])
        with self.assertRaises(ValueError):memory.update(self.workspace,'{"memory_update":"replace"}','auto',notes)
        repaired=memory.save(self.workspace,'memory.md','repaired',notes['memory.md_revision'])
        self.assertEqual(repaired['errors'],{})
    def test_symlink_rejected(self):
        memory.ensure(self.workspace);p=self.workspace/'memory.md';p.unlink()
        outside=self.root/'outside';outside.write_text('private');p.symlink_to(outside)
        with self.assertRaises(ValueError):memory.read(self.workspace)
    def config(self):return {'ai_provider':'api','ui_language':'en','workspace_dir':str(self.workspace),'mailboxes':[],'mail_agent_auto_web':False}
    def test_notes_dispatch_and_migration_conflict(self):
        with patch.object(agent.chat,'_config',return_value=self.config()):
            notes=agent.dispatch(self.root,{'op':'agent_notes'})
            target=self.root.parent/'target';target.mkdir();(target/'memory.md').write_text('other memory')
            with self.assertRaisesRegex(ValueError,'already contains'):
                agent.dispatch(self.root,{'op':'workspace_migrate','destination':str(target)})
            self.assertEqual(memory.read(self.workspace)['memory.md'],notes['memory.md'])
    def test_every_new_chat_receives_memory_and_custom_instructions(self):
        notes=memory.read(self.workspace)
        notes=memory.save(self.workspace,'memory.md','User prefers short replies.',notes['memory.md_revision'])
        memory.save(self.workspace,'agent.md','Answer in Spanish.',notes['agent.md_revision'])
        captured=[]
        def complete(root,config,messages,**kwargs):
            captured.append(messages)
            return json.dumps({'answer':'Hola','proposal':None,'title':'Hello','memory_update':'User prefers concise Spanish.'})
        with patch.object(agent.chat,'_config',return_value=self.config()),patch.object(agent.chat,'_complete',side_effect=complete):
            for index in range(2):
                chat=agent.dispatch(self.root,{'op':'create'})
                agent.dispatch(self.root,{'op':'send','id':chat['id'],'text':'Hello','web_mode':'forbid','workspace_mode':'forbid','generation_mode':'forbid','memory_mode':'forbid'})
        self.assertEqual(len(captured),2)
        for messages in captured:
            self.assertIn('User prefers short replies.',messages[0]['content'])
            self.assertIn('Answer in Spanish.',messages[0]['content'])
        self.assertEqual(memory.read(self.workspace)['memory.md'],'User prefers short replies.')
    def test_forbidden_updates_cannot_hide_in_workspace_alias_paths(self):
        notes=memory.read(self.workspace)
        for path in ('memory.md','./memory.md','MEMORY.md','./agent.md'):
            response={'answer':'Proposed change','proposal':{'kind':'workspace_delete','path':path},'memory_update':'wrong'}
            with patch.object(agent.chat,'_config',return_value=self.config()),patch.object(agent.chat,'_complete',return_value=json.dumps(response)):
                state=agent.dispatch(self.root,{'op':'create'})
                result=agent.dispatch(self.root,{'op':'send','id':state['id'],'text':'Delete this workspace file','web_mode':'forbid','workspace_mode':'forbid','memory_mode':'forbid'})
            self.assertIsNone(result.get('proposal'))
        self.assertEqual(memory.read(self.workspace)['memory.md'],notes['memory.md'])
    def test_required_mode_retries_memory_channel_without_repeating_actions(self):
        replies=[json.dumps({'answer':'I will remember.','proposal':None}),json.dumps({'memory_update':'User prefers brief replies.'})]
        with patch.object(agent.chat,'_config',return_value=self.config()),patch.object(agent.chat,'_complete',side_effect=replies) as complete:
            state=agent.dispatch(self.root,{'op':'create'})
            result=agent.dispatch(self.root,{'op':'send','id':state['id'],'text':'Remember that I prefer brief replies','web_mode':'forbid','workspace_mode':'forbid','generation_mode':'forbid','memory_mode':'require'})
        self.assertEqual(complete.call_count,2)
        self.assertIn('Long-term memory updated',result['answer'])
        self.assertEqual(memory.read(self.workspace)['memory.md'],'User prefers brief replies.')
