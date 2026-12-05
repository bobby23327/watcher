import array,base64,io,json,math,os,sqlite3,tempfile,threading,time,unittest,urllib.request
from http.server import ThreadingHTTPServer,BaseHTTPRequestHandler
from pathlib import Path
from unittest.mock import patch
from voicebench import audio,director,providers
from voicebench.queue import Queue

WAV=audio.encode(24000,1,array.array('h',[0]*2400+[int(5000*math.sin(i*.05)) for i in range(24000)]+[0]*2400))
REFERENCE_WAV = str(Path(__file__).resolve().with_name('参考录音.wav'))
def snap(rid='r',provider='fixture',**kw):
    s=dict(line_id=rid,asset_id=rid,asset_type='dialogue',voice='keeper',voice_id='marin',text='测试台词',direction='保持平静',performance='平静',speed=1,provider=provider,mode='independent',audio_refs=False,cloud_confirmed=provider in providers.CLOUD,config={})
    s.update(kw);return s
def item(id,s,priority=50,est=.05):return {'id':id,'snapshot':s,'priority':priority,'estimate':est}
class Core(unittest.TestCase):
    def test_pcm_quality(self):
        q=audio.qc(WAV,'测试台词','测试台词');self.assertEqual(q['cer'],0);self.assertAlmostEqual(q['duration'],1.2);self.assertAlmostEqual(q['leading_silence'],.1,places=2)
        self.assertGreater(audio.qc(WAV,'测试台词','错读')['cer'],0)
        self.assertIn('近似全静音',audio.qc(audio.encode(24000,1,[0]*24000))['flags'])
    def test_non_destructive_and_dedup(self):
        with tempfile.TemporaryDirectory() as d:
            b=audio.BlobStore(d);first=b.put(WAV);self.assertEqual(first,b.put(WAV));edited=audio.process(WAV,.1,1.1,-3,.02,.03);second=b.put(edited);self.assertNotEqual(first,second);self.assertEqual(b.read(first),WAV);self.assertAlmostEqual(audio.qc(edited)['duration'],1)
            with self.assertRaises(ValueError):b.path('../secret')
            with self.assertRaises(ValueError):audio.process(WAV,1,.2)
    def test_director(self):
        x=director.suggest({'id':'a','text':'等等！它正在朝我们过来！','role':'守望者'});self.assertEqual(x['emotion'],'恐惧');self.assertTrue(x['director']['beats']);self.assertTrue(all(b['anchor'] in '等等！它正在朝我们过来！' for b in x['director']['beats']))
    def test_queue_budget_and_recovery(self):
        with tempfile.TemporaryDirectory() as d:
            q=Queue(d,start=False)
            a=item('a',snap('a','fish'));b=item('b',snap('b','fish'));c=item('c',snap('c','fish'))
            r=q.submit('p',[a,b,c],.10,2);self.assertEqual(len(r['accepted']),2);self.assertEqual(len(r['skipped']),1)
            self.assertEqual(q.submit('p',[a],.10,2)['accepted'],['a'])
            self.assertEqual(q.submit('p',[item('dup',snap('a','fish'))],1,100)['accepted'],[])
            with q.conn() as db:db.execute("UPDATE jobs SET status='running' WHERE id='a'")
            q.shutdown();q2=Queue(d,start=False);self.assertTrue(q2.paused);self.assertEqual(q2.get('a')['status'],'uncertain');self.assertEqual(q2.get('b')['status'],'queued');self.assertTrue(q2.cancel('p','b'))
            q2.backup('p',{'schema':2,'projectId':'p','name':'Test','api_key':'DO NOT SAVE'});self.assertNotIn('api_key',q2.get_backup('p')['project']);self.assertEqual(q2.projects()[0]['id'],'p');q2.shutdown()
    def test_1000_enqueue(self):
        with tempfile.TemporaryDirectory() as d:
            q=Queue(d,start=False);t=time.monotonic();r=q.submit('load',[item('job'+str(i),snap('line'+str(i))) for i in range(1000)],0,0);elapsed=time.monotonic()-t;self.assertEqual(len(r['accepted']),1000);self.assertEqual(q.list('load',950,50)['total'],1000);self.assertEqual(len(q.list('load',950,50)['jobs']),50);print(f'1000 jobs inserted in {elapsed*1000:.1f} ms (test fixture, SQLite)');q.shutdown()
    def test_scheduler_priority_and_cap(self):
        with tempfile.TemporaryDirectory() as d:
            gate=threading.Event();order=[];lock=threading.Lock()
            def runner(s):
                with lock:order.append(s['line_id'])
                gate.wait(3);return WAV,{'elapsed_seconds':.1}
            q=Queue(d,runner=runner,start=False);q.submit('p',[item('low',snap('low'),1),item('high',snap('high'),100),item('mid',snap('mid'),50)],0,0);q.paused=False;q.dispatch()
            deadline=time.monotonic()+2
            while len(order)<2 and time.monotonic()<deadline:time.sleep(.02)
            self.assertEqual(set(order),{'high','mid'});self.assertEqual(q.get('low')['status'],'queued');gate.set()
            deadline=time.monotonic()+3
            while q.active and time.monotonic()<deadline:time.sleep(.02)
            q.dispatch();deadline=time.monotonic()+3
            while q.active and time.monotonic()<deadline:time.sleep(.02)
            self.assertEqual(q.list('p')['counts'].get('done'),3);q.shutdown()
    def test_local_http_tts_and_director(self):
        class Mock(BaseHTTPRequestHandler):
            def log_message(self,*a):pass
            def do_POST(self):
                x=json.loads(self.rfile.read(int(self.headers['Content-Length'])))
                if self.path=='/tts':
                    assert x['ref_audio_path']==REFERENCE_WAV;assert x['media_type']=='wav';out=WAV;typ='audio/wav'
                else:
                    obj={'suggestions':[{'id':'a','emotion':'恐惧','intensity':70,'speed':110,'energy':60,'direction':'警告','sceneState':'风暴','listener':'同伴','objective':'提醒','beats':[{'anchor':'测试','delivery':'短促','pause':'natural'}]}]};out=json.dumps({'choices':[{'message':{'content':json.dumps(obj,ensure_ascii=False)}}]}).encode();typ='application/json'
                self.send_response(200);self.send_header('Content-Type',typ);self.send_header('Content-Length',str(len(out)));self.end_headers();self.wfile.write(out)
        server=ThreadingHTTPServer(('127.0.0.1',0),Mock);threading.Thread(target=server.serve_forever,daemon=True).start()
        try:
            endpoint=f'http://127.0.0.1:{server.server_port}';s=snap(provider='sovits',config={'endpoint':endpoint+'/tts','ref_audio_path':REFERENCE_WAV,'text_lang':'zh','prompt_text':'参考','sample_steps':4});providers.validate(s);data,meta=providers.synth(s);self.assertEqual(data,WAV);self.assertIn('limitations',meta)
            x=director.model_suggest([{'id':'a','text':'测试台词'}],'mock',endpoint+'/v1/chat/completions');self.assertEqual(x[0]['method'],'local_model');self.assertEqual(x[0]['director']['beats'][0]['anchor'],'测试')
            with self.assertRaises(ValueError):director.model_suggest([{'id':'a','text':'不含锚点'}],'mock',endpoint+'/v1/chat/completions')
            with self.assertRaises(ValueError):providers.local_url('https://example.org/tts','/tts')
        finally:server.shutdown();server.server_close()
    def test_live_protocol_fixture(self):
        try:import websocket
        except ImportError:self.skipTest('optional websocket-client not installed')
        class Fake:
            def __init__(self):self.sent=[];self.events=[{'type':'session.started'},{'type':'session.output_audio.delta','delta':base64.b64encode(array.array('h',[1000]*24000).tobytes()).decode()},{'type':'session.output_transcript.delta','delta':'测试台词'}]
            def send(self,s):
                x=json.loads(s);self.sent.append(x)
                if x['type']=='session.close':self.events.append({'type':'session.closed','usage':{'fixture':True}})
            def settimeout(self,t):pass
            def recv(self):
                if self.events:return json.dumps(self.events.pop(0))
                time.sleep(.025);raise websocket.WebSocketTimeoutException()
            def close(self):pass
        f=Fake();s=snap(provider='live',config={'max_seconds':8});providers.validate(s)
        with patch.object(websocket,'create_connection',return_value=f):data,meta=providers.live(s,'fake-key')
        self.assertEqual(audio.qc(data)['duration'],1);self.assertEqual(meta['transcript'],'测试台词');self.assertTrue(meta['usage_confirmed']);self.assertEqual(f.sent[0]['type'],'session.start');self.assertTrue(any(x['type']=='session.input_audio.append' for x in f.sent));self.assertEqual(f.sent[-1]['type'],'session.close')

    def test_live_voice_and_error_before_start(self):
        with self.assertRaisesRegex(ValueError, '预设音色'):
            providers.validate(snap(provider='live', voice_id='演员名称'))
        s = snap(provider='live', voice_id='voice_fixture', config={'model':'gpt-live-1'})
        providers.validate(s)
        event = providers.live_start_event(s)
        self.assertEqual(event['session']['model'], 'gpt-live-1')
        self.assertEqual(event['session']['audio']['output']['voice'], {'id':'voice_fixture'})
        error = {'error':{'code':'voice_not_found','param':'session.audio.output.voice','message':'private provider message'}}
        failure = providers.live_event_failure(error, False)
        self.assertFalse(failure.uncertain)
        self.assertIn('voice_not_found', str(failure))
        self.assertNotIn('private provider message', str(failure))
        self.assertTrue(providers.live_event_failure(error, True).uncertain)
if __name__=='__main__':unittest.main()
