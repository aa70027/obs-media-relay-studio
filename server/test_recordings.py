"""Archive lifecycle, permission and real media tests; no production state is used."""
import json
from pathlib import Path
import shutil
import subprocess
import tempfile
import time
from types import SimpleNamespace
import unittest
from recordings import Recordings, DEFAULTS

MAIN = {'id': 1, 'name': 'Main', 'role': 'admin_main'}
USER = {'id': 2, 'name': 'Viewer', 'role': 'user'}
SUB = {'id': 3, 'name': 'Sub', 'role': 'admin_sub'}

class ArchiveTests(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.TemporaryDirectory()
        self.root = Path(self.tmp.name)
        self.ffmpeg = shutil.which('ffmpeg')
        self.origin = SimpleNamespace(root=self.root, ffmpeg=self.ffmpeg, buffer=lambda:120)
        self.archive = Recordings(self.origin)
        self.raw = self.root/'input.ts'; self.raw.write_bytes(b'fixture')

    def tearDown(self): self.tmp.cleanup()
    def options(self, **kw): self.archive.configure(dict(DEFAULTS, **kw), MAIN)
    def send(self, stamp, duration=5):
        for track in ('video','audio'): self.archive.receive(track, stamp, duration, self.raw)
    def rows(self): return self.archive.list(MAIN)['items']
    def act(self, action, key, **kw): return self.archive.action(dict(action=action, id=key, actor=MAIN, **kw))
    def close(self):
        with self.archive.connection() as db: db.execute("UPDATE recordings SET state='ready'")

    def test_sessions_limit_gap_and_disabled(self):
        self.options(max_minutes=1)
        for stamp in range(1000,1120,5): self.send(stamp)
        rows=self.rows(); self.assertEqual(len(rows),2)
        self.assertEqual(sorted(r['ended']-r['started'] for r in rows),[60,60])
        self.send(1200); self.assertEqual(len(self.rows()),3)
        self.options(enabled=False); self.send(1400); self.assertEqual(len(self.rows()),3)

    def test_retention_pins_visibility_and_roles(self):
        self.options(show_users=True, keep_recent=5, user_recent=3)
        for stamp in range(1000,1800,100): self.send(stamp); self.close()
        pinned=self.rows()[-1]['id']; self.act('pin',pinned,declared_by='Declared',declared_at=1700000000)
        self.archive.prune(); self.assertEqual(len(self.rows()),6)
        item=next(r for r in self.rows() if r['id']==pinned)
        self.assertEqual(item['finalizer_id'],1); self.assertEqual(item['declared_by'],'Declared')
        self.assertEqual(len(self.archive.list(USER)['items']),4)
        self.act('visibility', pinned, visible=False)
        self.assertEqual(len(self.archive.list(USER)['items']),3)
        with self.assertRaises(PermissionError): self.archive.action(dict(action='unpin',id=pinned,actor=USER))
        with self.assertRaises(PermissionError): self.archive.configure(dict(DEFAULTS),SUB)
        self.options(show_subadmins=False)
        with self.assertRaises(PermissionError): self.archive.list(SUB)
        self.act('unpin',pinned); self.archive.prune(); self.assertEqual(len(self.rows()),5)

    def test_restart_recovery_and_source_isolation(self):
        self.send(1000); key=self.rows()[0]['id']
        self.options(source='legacy'); self.send(1010)
        self.assertEqual(len(self.rows()),1)
        self.archive.receive('audio',2000,5,self.raw,source='legacy')
        self.assertEqual(len(self.rows()),2)
        with self.archive.connection() as db: db.execute("UPDATE recordings SET state='processing' WHERE id=?",(key,))
        restarted=Recordings(self.origin)
        self.assertEqual(next(r for r in restarted.list(MAIN)['items'] if r['id']==key)['state'],'waiting')

    def test_active_counts_toward_retention_and_cannot_forge_actor(self):
        self.options(keep_recent=2,user_recent=1)
        for stamp in (1000,1100,1200): self.send(stamp); self.close()
        self.send(1300)
        self.archive.prune(); self.assertEqual(len(self.rows()),2)
        self.assertEqual(self.rows()[0]['state'],'recording')
        with self.assertRaises(PermissionError): self.archive.action({'action':'list','actor':{'id':1,'name':'Fake','role':'root'}})
        with self.assertRaises(ValueError): self.act('pin','../../etc/passwd')

    def test_folders_tags_permissions_and_detaching(self):
        self.options(show_users=True)
        self.send(1000);self.close();first=self.rows()[0]['id']
        folder=self.archive.action({'action':'folder_create','name':'Meetings','actor':MAIN})['id']
        self.act('organize',first,folder_id=folder,tags=['Public','PUBLIC'],title='Meeting one')
        item=self.rows()[0];self.assertEqual(item['folder_id'],folder);self.assertEqual(len(item['tags']),1)
        self.send(2000);self.close();second=self.rows()[0]['id']
        hidden=self.archive.action({'action':'folder_create','name':'Private','actor':MAIN})['id']
        self.act('organize',second,folder_id=hidden,tags=['Private tag']);self.act('visibility',second,visible=False)
        visible=self.archive.list(USER)
        self.assertEqual([f['name'] for f in visible['folders']],['Meetings'])
        self.assertEqual([t['name'] for t in visible['tags']],['Public'])
        with self.assertRaises(PermissionError): self.archive.action({'action':'folder_create','name':'No','actor':USER})
        self.archive.action({'action':'folder_rename','id':folder,'name':'Renamed','actor':MAIN})
        self.archive.action({'action':'folder_delete','id':folder,'actor':MAIN})
        self.assertIsNone(next(r for r in self.rows() if r['id']==first)['folder_id'])
        self.assertEqual(len(self.rows()),2)
        tag=next(r for r in self.rows() if r['id']==first)['tags'][0]['id']
        self.archive.action({'action':'tag_delete','id':tag,'actor':MAIN})
        self.assertEqual(next(r for r in self.rows() if r['id']==first)['tags'],[])
        with self.assertRaises(ValueError):self.act('organize',first,tags=['x']*13)
        with self.assertRaises(ValueError):self.act('organize',first,folder_id='../../bad',tags=[])

    def test_manual_delete_finalized_media_and_active_protection(self):
        self.send(1000);key=self.rows()[0]['id']
        with self.assertRaises(ValueError):self.act('delete',key)
        self.close();self.act('pin',key)
        for kind in ('video','audio'):self.archive.media_path(key,kind).write_bytes(b'archive fixture')
        self.act('organize',key,tags=['To remove'])
        self.act('delete',key)
        self.assertEqual(self.rows(),[])
        self.assertTrue(self.raw.exists(),'Live input must not be deleted')
        self.assertFalse((self.archive.raw/key).exists())
        self.assertFalse(self.archive.media_path(key,'video').exists())
        self.assertFalse(self.archive.media_path(key,'audio').exists())
        with self.archive.connection() as db:
            self.assertEqual(db.execute('SELECT COUNT(*) FROM recording_tags').fetchone()[0],0)
            self.assertTrue(db.execute("SELECT 1 FROM audit WHERE action='delete' AND actor_id=1").fetchone())

    def test_bulk_atomicity_add_remove_and_folder(self):
        for stamp in (1000,1100): self.send(stamp); self.close()
        keys=[r['id'] for r in self.rows()]
        folder=self.archive.action({'action':'folder_create','name':'Bulk folder','actor':MAIN})['id']
        def bulk(mode, **v): return self.archive.action(dict(action='bulk',actor=MAIN,ids=keys,mode=mode,**v))
        bulk('move',folder_id=folder)
        bulk('tags_add',tags=['Shared'])
        self.act('organize',keys[0],folder_id=folder,tags=['Shared','Keep'])
        bulk('tags_add',tags=['New','Shared'])
        self.assertEqual(len(self.rows()[0]['tags']),3)
        bulk('tags_remove',tags=['Shared','Missing'])
        self.assertEqual({t['name'] for t in self.rows()[0]['tags']},{'Keep','New'})
        self.assertEqual({t['name'] for t in self.rows()[1]['tags']},{'New'})
        bulk('move',folder_id=None)
        self.assertTrue(all(r['folder_id'] is None for r in self.rows()))
        self.act('organize',keys[0],tags=['tag'+str(i) for i in range(12)])
        before=self.rows()
        with self.assertRaises(ValueError): bulk('tags_add',tags=['Too many'])
        self.assertEqual(before,self.rows(),'Entire bulk update must roll back')
        with self.archive.connection() as db:
            self.assertFalse(db.execute('SELECT 1 FROM tags WHERE name=?',('Too many',)).fetchone())
        keys.append('a'*32)
        with self.assertRaises(FileNotFoundError):bulk('delete')
        self.assertEqual(before,self.rows())

    def test_bulk_delete_permissions_and_active_protection(self):
        self.send(1000);self.close();self.send(1100)
        keys=[r['id'] for r in self.rows()]
        payload=dict(action='bulk',actor=MAIN,ids=keys,mode='delete')
        with self.assertRaises(PermissionError):self.archive.action(dict(payload,actor=USER))
        with self.assertRaises(ValueError):self.archive.action(payload)
        self.assertEqual(len(self.rows()),2)
        self.close();self.act('pin',keys[0]);self.archive.action(payload)
        self.assertEqual(self.rows(),[]);self.assertTrue(self.raw.exists())

    def test_custom_permissions_read_only_and_settings_separation(self):
        self.send(1000);self.close()
        viewer=dict(USER,access_custom=True,archive_level=1,recordings_settings_level=0)
        manager=dict(USER,access_custom=True,archive_level=2,recordings_settings_level=0)
        config=dict(USER,access_custom=True,archive_level=0,recordings_settings_level=2)
        self.assertEqual(len(self.archive.list(viewer)['items']),1)
        with self.assertRaises(PermissionError):self.archive.action(dict(action='bulk',mode='delete',ids=[self.rows()[0]['id']],actor=viewer))
        self.assertTrue(self.archive.capabilities(manager)['manage'])
        with self.assertRaises(PermissionError):self.archive.list(config)
        self.assertTrue(self.archive.action(dict(action='settings_read',actor=config))['capabilities']['configure'])
        self.archive.configure(dict(DEFAULTS),config)
        with self.assertRaises(PermissionError):self.archive.configure(dict(DEFAULTS),manager)
        denied=dict(MAIN,archive_level=0)
        with self.assertRaises(PermissionError):self.archive.list(denied)

    def test_base_role_archive_grant_overrides_legacy_visibility_switch(self):
        self.options(show_users=False,show_subadmins=False,subadmins_manage=False)
        self.send(1000);self.close();key=self.rows()[0]['id']
        viewer=dict(USER,access_custom=False,archive_level=1,recordings_settings_level=0)
        self.assertTrue(self.archive.capabilities(viewer)['view'])
        self.assertFalse(self.archive.capabilities(viewer)['manage'])
        self.assertEqual(len(self.archive.list(viewer)['items']),1)
        with self.assertRaises(PermissionError):self.archive.action(dict(action='delete',id=key,actor=viewer))
        self.act('visibility',key,visible=False)
        self.assertEqual(self.archive.list(viewer)['items'],[])
        self.assertIsNone(self.archive.allowed(key,viewer),'Per-file hidden flag remains enforced')
        with self.assertRaises(PermissionError):self.archive.list(USER)
        sub=dict(SUB,access_custom=False,archive_level=2)
        self.assertTrue(self.archive.capabilities(sub)['manage'])

    @unittest.skipUnless(shutil.which('ffmpeg'), 'FFmpeg required')
    def test_real_muxed_and_raw_outputs(self):
        subprocess.run([self.ffmpeg,'-v','error','-y','-f','lavfi','-i','color=c=blue:s=320x180:r=25','-f','lavfi','-i','anullsrc=r=48000:cl=stereo','-t','2','-c:v','libx264','-threads','1','-c:a','aac','-f','mpegts',str(self.raw)],check=True)
        for raw_mode, stamp in ((False,1000),(True,2000)):
            self.send(stamp,2); key=self.rows()[0]['id']
            if not raw_mode: self.archive.published(stamp,2,self.raw)
            with self.archive.connection() as db:
                db.execute("UPDATE recordings SET state='processing' WHERE id=?",(key,))
                row=dict(db.execute('SELECT * FROM recordings WHERE id=?',(key,)).fetchone())
            row['_raw']=raw_mode; self.archive.convert(row)
            item=next(r for r in self.rows() if r['id']==key)
            self.assertEqual(item['state'],'ready',item.get('error'))
            probe=str(Path(self.ffmpeg).with_name('ffprobe'))
            for kind,expected in (('video',{'audio','video'}),('audio',{'audio'})):
                path=self.archive.media_path(key,kind)
                output=json.loads(subprocess.check_output([probe,'-v','error','-show_streams','-show_format','-of','json',str(path)]))
                self.assertEqual({s['codec_type'] for s in output['streams']},expected)
                self.assertTrue(1.8<float(output['format']['duration'])<2.5)
                self.assertGreater(self.act('resolve',key,kind=kind)['bytes'],100)
            self.assertFalse((self.archive.raw/key).exists())

if __name__=='__main__': unittest.main()
