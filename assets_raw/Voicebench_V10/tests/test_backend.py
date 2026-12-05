from contextlib import closing
import io, json, sqlite3, tempfile, threading, unittest, zipfile, urllib.request, urllib.error, os, hashlib, shutil
from pathlib import Path
from unittest.mock import patch
from voicebench import storage, maintenance, credentials
from voicebench.queue import Queue
from voicebench.server import Handler, BoundedServer, read_html
from voicebench.audio import encode
import array

def pack(project='p',text='hello',mutate=None,extra=None):
    b=io.BytesIO();body={'schema':2,'projectId':project,'name':'test','assets':[{'id':'a','type':'dialogue','characterId':'v','text':text}],'renditions':[{'id':'r','assetId':'a','context':[]}],'takes':[{'id':'t','renditionId':'r','audioFileId':'f'}],'audioFiles':[{'id':'f','source':{'packPath':'audio/f.wav'}}],'voices':[{'id':'v'}],'scenes':[],'refs':[],'dialogues':[],'events':[],'pools':[]}
    wav=encode(24000,1,array.array('h',[10]*100))
    import zlib
    man={'format':'voicebench.voicepack','version':1,'kind':'production','projectId':project,'project':'project.json','audio':[{'id':'f','path':'audio/f.wav','size':len(wav),'crc32':zlib.crc32(wav)}],'jobs':'jobs.json'}
    if mutate:mutate(man,body)
    with zipfile.ZipFile(b,'w',compression=zipfile.ZIP_STORED) as z:
        for n,o in [('manifest.json',man),('project.json',body),('jobs.json',{'version':1,'paused':True,'queue':[]})]:z.writestr(n,json.dumps(o))
        z.writestr('audio/f.wav',wav)
        if extra:z.writestr(extra,b'bad')
    return b.getvalue()

class BackendTests(unittest.TestCase):
    def setUp(self):self.tmp=tempfile.TemporaryDirectory();self.root=Path(self.tmp.name)/'data';self.q=Queue(self.root,start=False)
    def tearDown(self):self.q.shutdown();self.tmp.cleanup()
    def save(self,p=None,expected=0):
        p=pack() if p is None else p;return self.q.checkpoints.receive(io.BytesIO(p),len(p),'p',expected)
    def test_checkpoint_history_and_idempotency(self):
        a=self.save();self.assertEqual(a['revision'],1);self.assertTrue(self.save(expected=1)['unchanged']);b=self.save(pack(text='new'),1);self.assertEqual(b['revision'],2)
        self.assertEqual(self.q.checkpoints.get('p',1)[0].read_bytes(),pack());self.assertEqual(len(self.q.checkpoints.projects()),1)
        with self.assertRaises(storage.Conflict):self.save(pack(text='stale'),1)
        self.assertEqual(self.q.checkpoints.list('p')['head'],2)
    def test_concurrent_compare_and_swap(self):
        results=[];lock=threading.Lock();barrier=threading.Barrier(2);old=storage.validate_pack
        def check(p):r=old(p);barrier.wait(timeout=5);return r
        def worker(i):
            try:r=self.save(pack(text=str(i)))['revision']
            except storage.Conflict:r='conflict'
            with lock:results.append(r)
        with patch.object(storage,'validate_pack',check):
            ts=[threading.Thread(target=worker,args=(i,)) for i in range(2)]
            for t in ts:t.start()
            for t in ts:t.join(6)
        self.assertCountEqual(results,[1,'conflict']);self.assertEqual(self.q.checkpoints.list('p')['head'],1)
    def test_invalid_archives_do_not_publish(self):
        data=pack();bad=bytearray(data);p=bad.find(b'RIFF');bad[p+10]^=1
        cases=[bytes(bad),data[:-10],pack(project='other'),pack(mutate=lambda m,p:p['takes'][0].update(audioFileId='missing')),pack(mutate=lambda m,p:p.update(apiKey='not-a-real-secret')),pack(extra='../escape')]
        for b in cases:
            with self.subTest(size=len(b)):
                with self.assertRaises(ValueError):self.save(b)
        self.assertEqual(self.q.checkpoints.list('p')['head'],0);self.assertFalse(list(self.q.checkpoints.root.iterdir()))
    def test_truncated_upload(self):
        with self.assertRaises(ValueError):self.q.checkpoints.receive(io.BytesIO(b'short'),100,'p',0)
        self.assertEqual(self.q.checkpoints.list('p')['head'],0);self.assertFalse(list(self.q.checkpoints.root.iterdir()))
    def test_disk_backup_restore_and_corruption(self):
        self.save();blob=self.q.blobs.put(encode(24000,1,array.array('h',[100]*100)))
        from test_core import item,snap
        self.q.submit('p',[item('j',snap('r'))],0,0)
        with self.q.conn() as c:c.execute("UPDATE jobs SET status='done',blob=? WHERE id='j'",(blob,))
        dest=Path(self.tmp.name)/'backup';out=Path(self.tmp.name)/'restored'
        with self.assertRaises(ValueError):maintenance.backup(self.root,dest)
        self.q.shutdown();m=maintenance.backup(self.root,dest);self.assertEqual(m['db']['jobs'],1);self.assertEqual(maintenance.verify(dest)['references'],2)
        maintenance.restore(dest,out);restored=Queue(out,start=False)
        try:self.assertTrue(restored.paused);self.assertEqual(restored.get('j')['blob'],blob);self.assertEqual(restored.checkpoints.list('p')['head'],1)
        finally:restored.shutdown()
        with self.assertRaises(ValueError):maintenance.restore(dest,out)
        (dest/'audio'/(blob+'.wav')).write_bytes(b'bad')
        with self.assertRaises(ValueError):maintenance.restore(dest,Path(self.tmp.name)/'bad')
        self.assertFalse((Path(self.tmp.name)/'bad').exists())
    def test_migration_backup_rollback_and_future(self):
        self.q.shutdown();db=self.root/'voicebench.sqlite3'
        with closing(sqlite3.connect(db)) as c:c.execute('PRAGMA user_version=0');c.execute('DROP TABLE schema_history');c.execute('DROP TABLE project_checkpoints');c.commit()
        from voicebench import scheduling
        real=scheduling.migrate
        def fail(c):real(c);c.execute('CREATE TABLE deliberately_uncommitted(x)');raise RuntimeError('injected')
        with patch.object(scheduling,'migrate',fail):
            with self.assertRaises(RuntimeError):Queue(self.root,start=False)
        with closing(sqlite3.connect(db)) as c:
            self.assertEqual(c.execute('PRAGMA user_version').fetchone()[0],0);self.assertFalse(c.execute("SELECT 1 FROM sqlite_master WHERE name='deliberately_uncommitted'").fetchone())
        self.assertTrue(list((self.root/'migration_backups').glob('*.sqlite3')))
        self.q=Queue(self.root,start=False);self.q.shutdown()
        with closing(sqlite3.connect(db)) as c:c.execute('PRAGMA user_version=99');c.commit()
        with self.assertRaises(RuntimeError):Queue(self.root,start=False)
    def test_credentials_no_secret_status(self):
        with patch.dict(os.environ,{'OPENAI_API_KEY':'fake-key-test','FISH_API_KEY':''},clear=True):
            self.assertEqual(credentials.get('OPENAI_API_KEY'),'fake-key-test');self.assertNotIn('fake-key-test',json.dumps(credentials.status()));self.assertEqual(credentials.status()['OPENAI_API_KEY'],'environment')
    def test_service_port_cannot_be_shared(self):
        with BoundedServer(('127.0.0.1', 0), Handler) as server:
            with self.assertRaises(OSError):
                with BoundedServer(server.server_address, Handler):
                    pass
    def test_http_range_origin_and_checkpoint(self):
        server=BoundedServer(('127.0.0.1',0),Handler);server.queue=self.q;server.html=read_html();server.audio_limit=threading.BoundedSemaphore(2);server.upload_limit=threading.BoundedSemaphore(1);threading.Thread(target=server.serve_forever,daemon=True).start();base=f'http://127.0.0.1:{server.server_port}'
        def request(path,data=None,headers=None):return urllib.request.urlopen(urllib.request.Request(base+path,data=data,headers=headers or {}),timeout=5)
        try:
            self.assertEqual(json.load(request('/api/v10/diagnostics'))['schema'],10)
            data=pack();path='/api/v10/checkpoint?project=p&expected=0';headers={'Content-Type':'application/octet-stream','Origin':base}
            with self.assertRaises(urllib.error.HTTPError) as e:request(path,data,{'Content-Type':'application/octet-stream','Origin':'http://other'});self.assertEqual(e.exception.code,403)
            self.assertEqual(json.load(request(path,data,headers))['revision'],1)
            with self.assertRaises(urllib.error.HTTPError) as e:request(path,data,headers)
            self.assertEqual(e.exception.code,409)
            r=request('/api/v10/checkpoint?project=p&revision=1',headers={'Range':'bytes=5-14'});self.assertEqual(r.status,206);self.assertEqual(r.read(),data[5:15]);self.assertEqual(r.headers['Content-Range'],f'bytes 5-14/{len(data)}')
            with self.assertRaises(urllib.error.HTTPError) as e:request('/api/v10/checkpoint?project=p&revision=1',headers={'Range':'bytes=999999999-'} )
            self.assertEqual(e.exception.code,416)
            self.assertEqual(request('/api/v10/checkpoint?project=p&revision=1').read(),data)
        finally:server.shutdown();server.server_close()
