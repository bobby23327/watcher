import tempfile, threading, time, unittest, sqlite3, json, os, urllib.request
from contextlib import closing
from pathlib import Path
from http.server import BaseHTTPRequestHandler,ThreadingHTTPServer
from voicebench import providers, scheduling as sc
from voicebench.queue import Queue
from test_core import REFERENCE_WAV,WAV,snap,item


def local(rid,p='sovits',**kw):
    config={'endpoint':'http://127.0.0.1:9880/tts','ref_audio_path':REFERENCE_WAV,'prompt_text':'参考'} if p=='sovits' else {'endpoint':'http://127.0.0.1:9879/v1/audio/speech','model':'local-test'}
    return snap(rid,p,config=config,**kw)

def wait(q,timeout=4):
    deadline=time.monotonic()+timeout
    while q.active and time.monotonic()<deadline:time.sleep(.01)
    if q.active:raise AssertionError('workers did not finish')

def cfg(q,**kw):
    p=q.policy('p')['policy'];x={'global_cap':p['global_cap'],'local_cap':p['local_cap'],'adaptive':p['adaptive'],'caps':{k:v['cap'] for k,v in p['providers'].items()}};x.update(kw);return x

class Scheduler(unittest.TestCase):
    def test_explicit_start_dispatches_only_new_jobs_during_pause(self):
        with tempfile.TemporaryDirectory() as d:
            called = []
            q = Queue(d, start=False, runner=lambda s: (called.append(s['line_id']) or WAV, {}))
            try:
                old = item('old', snap('old'), 100)
                q.submit('p', [old], 0, 0)
                q.submit('p', [old, item('new', snap('new'))], 0, 0, start=True)
                self.assertTrue(q.paused)
                q.dispatch()
                wait(q)
                self.assertEqual(called, ['new'])
                self.assertEqual(q.get('old')['status'], 'queued')
                recent = q.latest_jobs('p', ['new', 'old'])
                self.assertEqual({x['rendition']: x['status'] for x in recent}, {'new':'done', 'old':'queued'})
                q.submit('p', [item('manual', snap('manual'))], 0, 0, start=True)
                q.set_paused(True)
                q.dispatch()
                self.assertEqual(q.get('manual')['status'], 'queued')
            finally:
                q.shutdown()

    def test_budget_lower_and_no_silent_raise(self):
        with tempfile.TemporaryDirectory() as d:
            calls=[];q=Queue(d,start=False,runner=lambda s:(calls.append(s['line_id']) or WAV,{'elapsed_seconds':.1}))
            try:
                self.assertEqual(len(q.submit('p',[item('a',snap('a','fish'),100),item('b',snap('b','fish'),80)],.10,2)['accepted']),2)
                q.configure('p',cfg(q,budget=0,cloud_limit=0))
                self.assertFalse(q.submit('p',[item('c',snap('c','fish'))],200,100)['accepted'])
                q.submit('p',[item('local',snap('local'))],200,100);q.paused=False;q.dispatch();wait(q)
                self.assertEqual(calls,['local']);self.assertEqual(q.get('a')['status'],'queued');self.assertEqual(q.policy('p')['project_budget']['budget'],0)
                q.configure('p',cfg(q,budget=.05,cloud_limit=1));q.dispatch();wait(q);q.dispatch();wait(q)
                self.assertEqual(calls,['local','a']);self.assertEqual(q.get('b')['status'],'queued');self.assertEqual(q.policy('p')['ledger']['committed_attempts'],1)
                self.assertEqual(q.cancel_queued('p','fish'),1);self.assertEqual(q.policy('p')['ledger']['queued_estimate'],0)
            finally:q.shutdown()
    def test_local_shared_and_provider_cap(self):
        with tempfile.TemporaryDirectory() as d:
            gate=threading.Event();q=Queue(d,start=False,runner=lambda s:(gate.wait(2) and WAV or WAV,{'elapsed_seconds':.1}))
            try:
                q.submit('p',[item('s',local('s'),90),item('v',local('v','voxcpm'),80),item('f',snap('f'),30)],0,0);q.paused=False;q.dispatch()
                self.assertEqual(set(q.active),{'s','f'});self.assertEqual(q.get('v')['status'],'queued')
                p=cfg(q);p['caps']['voxcpm']=0;q.configure('p',p);gate.set();wait(q);q.dispatch();self.assertEqual(q.get('v')['status'],'queued')
                p['caps']['voxcpm']=1;q.configure('p',p);q.dispatch();wait(q);self.assertEqual(q.get('v')['status'],'done')
            finally:gate.set();q.shutdown()
    def test_rate_limit_persists_recovers_and_never_resends(self):
        with tempfile.TemporaryDirectory() as d:
            calls=[]
            def runner(s):calls.append(s['line_id']);raise providers.Failure('429',False,True,90)
            q=Queue(d,start=False,runner=runner)
            q.submit('p',[item('a',snap('a','fish'))],1,5);q.paused=False;q.dispatch();wait(q);self.assertEqual(q.get('a')['status'],'failed');p=q.policy('p')['policy']['providers']['fish'];self.assertEqual(p['effective'],1);self.assertGreaterEqual(p['cooldown_seconds'],89);q.shutdown()
            q=Queue(d,start=False,runner=runner)
            try:
                self.assertGreater(q.policy('p')['policy']['providers']['fish']['cooldown_seconds'],0)
                q.submit('p',[item('b',snap('b','fish'))],1,5);q.paused=False;q.dispatch();self.assertEqual(calls,['a']);self.assertEqual(q.get('b')['status'],'queued')
                with q.conn() as c:
                    c.execute("UPDATE provider_policy SET cooldown=0 WHERE provider='fish'")
                    for _ in range(5):sc.record_success(c,'fish')
                self.assertEqual(q.policy('p')['policy']['providers']['fish']['effective'],2)
            finally:q.shutdown()
    def test_idempotency_reprioritize_cancel_and_fairness(self):
        with tempfile.TemporaryDirectory() as d:
            q=Queue(d,start=False,runner=lambda s:(WAV,{'elapsed_seconds':.1}))
            try:
                x=item('a',snap('a'),10);q.submit('p',[x,item('b',snap('b'),100),item('c',snap('c'),100)],0,0)
                self.assertEqual(q.reprioritize('p',['a'],100),1);self.assertEqual(q.submit('p',[x],0,0)['accepted'],['a']);self.assertFalse(q.submit('p',[item('a',snap('a',text='different'),10)],0,0)['accepted']);self.assertEqual(q.reprioritize('other',['a'],0),0)
                with q.conn() as c:c.execute("UPDATE jobs SET priority=1,created=? WHERE id='a'",(time.time()-150,))
                q.claims=3;q.configure('p',cfg(q,global_cap=1,local_cap=1));q.paused=False;q.dispatch();wait(q);self.assertEqual(q.get('a')['status'],'done');self.assertEqual(q.cancel_queued('p'),2)
            finally:q.shutdown()
    def test_opt_in_cache_reference_and_retry(self):
        with tempfile.TemporaryDirectory() as d:
            ref=Path(d)/'ref.wav';ref.write_bytes(WAV);calls=[]
            def runner(s):calls.append(s['line_id']);return WAV,{'elapsed_seconds':.1,'transcript':s['text']}
            q=Queue(d,start=False,runner=runner)
            def submit(j,r,parent=None,revision='v1'):
                s=local(r,reuse=True,cache_revision=revision);s['config']['ref_audio_path']=str(ref);x=item(j,s);x['parent']=parent;q.submit('p',[x],0,0);q.dispatch();wait(q);return q.get(j)
            try:
                q.paused=False;first=submit('a','a');self.assertTrue(first['cache_key']);second=submit('b','b');self.assertEqual(second['cache_hit'],1);self.assertEqual(second['blob'],first['blob']);self.assertEqual(calls,['a']);self.assertEqual(second['meta']['reused_from'],'a')
                third=submit('c','c',parent='b');self.assertEqual(third['cache_hit'],0);self.assertEqual(calls,['a','c'])
                ref.write_bytes(WAV+b'x');fourth=submit('d','d');self.assertEqual(fourth['cache_hit'],0);self.assertEqual(calls,['a','c','d']);fifth=submit('e','e',revision='v2');self.assertEqual(fifth['cache_hit'],0)
                self.assertEqual(q.policy('p')['policy']['providers']['sovits']['recent']['hits'],1)
                # A deleted/corrupt cached file must be regenerated, never falsely succeed.
                q.blobs.path(fifth['blob']).unlink();sixth=submit('f','f',revision='v2');self.assertEqual(sixth['cache_hit'],0);self.assertTrue(q.blobs.path(sixth['blob']).exists());q.blobs.path(sixth['blob']).write_bytes(b'corrupt');seventh=submit('g','g',revision='v2');self.assertEqual(seventh['cache_hit'],0);self.assertEqual(q.blobs.read(seventh['blob']),WAV)
            finally:q.shutdown()
    def test_lock_and_old_schema_migration(self):
        with tempfile.TemporaryDirectory() as d:
            db=Path(d)/'voicebench.sqlite3'
            with closing(sqlite3.connect(db)) as c, c:
                c.execute('CREATE TABLE jobs(id TEXT PRIMARY KEY,project TEXT NOT NULL,rendition TEXT NOT NULL,provider TEXT NOT NULL,priority INTEGER NOT NULL,status TEXT NOT NULL,created REAL NOT NULL,updated REAL NOT NULL,snapshot TEXT NOT NULL,error TEXT,blob TEXT,qc TEXT,meta TEXT,parent TEXT,est REAL NOT NULL DEFAULT 0)')
                t=time.time();s=snap('old','fish');c.execute('INSERT INTO jobs(id,project,rendition,provider,priority,status,created,updated,snapshot,est) VALUES(?,?,?,?,?,?,?,?,?,?)',('old','p','old','fish',50,'queued',t,t,json.dumps(s),.05))
            q=Queue(d,start=False)
            try:
                self.assertTrue(q.paused);self.assertEqual(q.get('old')['status'],'queued');self.assertEqual(q.policy('p')['project_budget']['budget'],.05)
                with self.assertRaises(RuntimeError):Queue(d,start=False)
                self.assertEqual(q.reprioritize('p',['old'],100),1);self.assertEqual(q.submit('p',[item('old',s)],.05,1)['accepted'],['old'])
            finally:q.shutdown()
            q=Queue(d,start=False);self.assertEqual(q.get('old')['priority'],100);q.shutdown()
    def test_retry_after_http(self):
        class H(BaseHTTPRequestHandler):
            def log_message(self,*a):pass
            def do_POST(self):self.send_response(429);self.send_header('Retry-After','120');self.end_headers()
        server=ThreadingHTTPServer(('127.0.0.1',0),H);threading.Thread(target=server.serve_forever,daemon=True).start()
        try:
            with self.assertRaises(providers.Failure) as e:providers.post(f'http://127.0.0.1:{server.server_port}/tts',{},local=True)
            self.assertTrue(e.exception.rate_limited);self.assertEqual(e.exception.retry_after,120)
        finally:server.shutdown();server.server_close()
    def test_5000_jobs(self):
        with tempfile.TemporaryDirectory() as d:
            q=Queue(d,start=False)
            try:
                t=time.monotonic()
                for j in range(5):self.assertEqual(len(q.submit('p',[item(f'j{j}_{i}',snap(f'r{j}_{i}')) for i in range(1000)],0,0)['accepted']),1000)
                elapsed=(time.monotonic()-t)*1000;t=time.monotonic();m=q.policy('p');m_ms=(time.monotonic()-t)*1000
                self.assertEqual(m['policy']['providers']['fixture']['counts']['queued'],5000);self.assertEqual(q.list('p',4950,50)['total'],5000);self.assertEqual(q.cancel_queued('p'),5000);print(f'5000 jobs: submit {elapsed:.1f} ms, metrics {m_ms:.1f} ms (synthetic, no inference)')
            finally:q.shutdown()
if __name__=='__main__':unittest.main()
