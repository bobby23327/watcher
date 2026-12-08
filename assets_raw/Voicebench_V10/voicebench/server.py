"""Loopback-only API and static frontend. No dependency for local TTS / offline editing."""
import argparse, json, os, sys, time, threading, signal, re, uuid, sqlite3, socket, webbrowser
from . import storage, observability
from pathlib import Path
from http.server import ThreadingHTTPServer
from urllib.parse import urlsplit,parse_qs
from . import probe, audio, director, credentials, providers
from .queue import Queue

ROOT=Path(__file__).resolve().parents[1]
PORT=8765

def read_html():
    web = ROOT / 'web'
    base = (web / 'base.html').read_text(encoding='utf-8')
    production = (web / 'production.js').read_text(encoding='utf-8')
    scripts = ('director_core.js', 'director_studio.js', 'scheduler.js', 'backend.js', 'recording_sheet.js', 'studio.js')
    styles = ('production.css', 'director_studio.css', 'scheduler.css', 'backend.css', 'studio.css')
    studio = '\n'.join((web / name).read_text(encoding='utf-8') for name in scripts)
    css = '\n'.join((web / name).read_text(encoding='utf-8') for name in styles)
    return (base.replace('/* VB07_EXTENSION */', production)
            .replace('/* VB08_DIRECTOR */', studio)
            .replace('</style>', css + '\n</style>', 1).encode('utf-8'))

class BoundedServer(ThreadingHTTPServer):
    daemon_threads=False
    block_on_close=True
    allow_reuse_address = os.name != 'nt'

    def server_bind(self):
        if os.name == 'nt':
            # Winsock's SO_REUSEADDR can bind a second instance to the live service port.
            self.socket.setsockopt(socket.SOL_SOCKET, socket.SO_EXCLUSIVEADDRUSE, 1)
        super().server_bind()

    def __init__(self,*a,**kw):
        self.request_slots=threading.BoundedSemaphore(24);super().__init__(*a,**kw)
    def process_request(self,request,addr):
        if not self.request_slots.acquire(False):
            try:request.settimeout(1);request.sendall(b'HTTP/1.1 503 Service Unavailable\r\nContent-Length: 0\r\nConnection: close\r\n\r\n')
            except OSError:pass
            self.shutdown_request(request);return
        try:super().process_request(request,addr)
        except BaseException:self.request_slots.release();raise
    def process_request_thread(self,*a):
        try:super().process_request_thread(*a)
        finally:self.request_slots.release()
    def handle_error(self,request,addr):observability.log.warning('http_worker_error')

class Handler(probe.Handler):
    def setup(self):
        super().setup();self.reqid=uuid.uuid4().hex[:12];self.started=time.monotonic()
    def send_response(self,code,message=None):
        try:p=urlsplit(self.path).path if hasattr(self,'path') else ''
        except ValueError:p=''
        route=p if p in ('/','/api/connection-check') or re.fullmatch(r'/api/v7/(health|scheduler|jobs|job|backup|projects|submit|prioritize|cancel-queued|pause|cancel|director|edit|audio)',p) or re.fullmatch(r'/api/v10/(diagnostics|checkpoints|checkpoint|projects|generation-options|latest-jobs)',p) else 'media' if p.startswith('/api/v7/media/') else 'other'
        observability.log.info('http id=%s route=%s status=%s ms=%d',self.reqid,route,code,(time.monotonic()-self.started)*1000)
        super().send_response(code,message);self.send_header('X-Request-ID',self.reqid)
    def content_length(self,limit):
        vals=self.headers.get_all('Content-Length') or []
        if len(vals)!=1 or self.headers.get('Transfer-Encoding') or not re.fullmatch(r'[0-9]{1,12}',vals[0]):raise ValueError('无效请求长度')
        n=int(vals[0]);
        if not 0<n<=limit:raise ValueError('请求为空或超过大小限制')
        return n
    def file_response(self,path,mime,download=None):
        with path.open('rb') as f:
            size=os.fstat(f.fileno()).st_size;start=0;end=size-1;code=200;range_=self.headers.get('Range')
            if range_:
                m=re.fullmatch(r'bytes=([0-9]{0,18})-([0-9]{0,18})',range_)
                if not m or not size or not any(m.groups()):return self.range_error(size)
                a,b=m.groups()
                if a:start=int(a);end=min(size-1,int(b)) if b else size-1
                else:start=max(0,size-int(b))
                if not 0<=start<=end<size:return self.range_error(size)
                code=206
            length=max(0,end-start+1);self.send_response(code);self.send_header('Content-Type',mime);self.send_header('Content-Length',str(length));self.send_header('Accept-Ranges','bytes');self.send_header('Cache-Control','no-store');self.send_header('X-Content-Type-Options','nosniff');self.send_header('Referrer-Policy','no-referrer');self.send_header('X-Frame-Options','DENY')
            if download:self.send_header('Content-Disposition','attachment; filename="'+download+'"')
            if code==206:self.send_header('Content-Range',f'bytes {start}-{end}/{size}')
            self.end_headers();f.seek(start)
            try:
                while length:
                    data=f.read(min(storage.CHUNK,length))
                    if not data:break
                    self.wfile.write(data);length-=len(data)
            except (BrokenPipeError,ConnectionResetError,TimeoutError):pass
    def range_error(self,size):
        self.send_response(416);self.send_header('Content-Range',f'bytes */{size}');self.send_header('Content-Length','0');self.end_headers()

    def valid_host(self):return self.headers.get('Host')==f'127.0.0.1:{self.server.server_port}'
    def same_origin(self):return self.valid_host() and self.headers.get('Origin')==f'http://127.0.0.1:{self.server.server_port}' and self.headers.get('Sec-Fetch-Site','same-origin')=='same-origin'
    def payload(self,limit=32*1024*1024,ctype='application/json'):
        if self.headers.get_content_type()!=ctype:raise ValueError('请求类型不匹配')
        n=self.content_length(limit)
        b=self.rfile.read(n)
        if len(b)!=n:raise ValueError('请求不完整')
        return json.loads(b) if ctype=='application/json' else b
    def do_GET(self):
        if not self.valid_host() or self.headers.get('Sec-Fetch-Site','same-origin') not in ('same-origin','none'):self.send_error(403);return
        path=urlsplit(self.path);p=path.path;q=parse_qs(path.query);get=lambda k,d='':q.get(k,[d])[0];svc=self.server.queue
        try:
            if p in ('/','/Voicebench_Prototype_V07.html'):return self.reply(200,self.server.html,'text/html; charset=utf-8')
            if p=='/favicon.ico':return self.reply(204,b'')
            if p=='/api/v7/health':return self.as_json(200,{'version':'0.10','backend':'sqlite','available':True,'paused':svc.paused})
            if p=='/api/v7/scheduler':return self.as_json(200,svc.policy(get('project')))
            if p=='/api/v7/jobs':return self.as_json(200,svc.list(get('project'),get('offset',0),get('limit',50),get('status','all')))
            if p=='/api/v7/job':
                job=svc.get(get('id'))
                if job and job['project']==get('project'):return self.as_json(200,job)
                return self.as_json(404,{'error':'任务不存在'})
            if p.startswith('/api/v7/media/'):
                return self.file_response(svc.blobs.path(p.rsplit('/',1)[-1]),'audio/wav')
            if p=='/api/v10/diagnostics':return self.as_json(200,observability.diagnostics(svc))
            if p=='/api/v10/generation-options':return self.as_json(200,{'live_voices':providers.LIVE_VOICES,'live_models':providers.LIVE_MODELS,'credentials':credentials.status()})
            if p=='/api/v10/latest-jobs':return self.as_json(200,{'jobs':svc.latest_jobs(get('project'), q.get('rendition', []))})
            if p=='/api/v10/checkpoints':return self.as_json(200,svc.checkpoints.list(get('project')))
            if p=='/api/v10/projects':return self.as_json(200,{'projects':svc.checkpoints.projects()})
            if p=='/api/v10/checkpoint':
                f,meta=svc.checkpoints.get(get('project'),get('revision'));return self.file_response(f,'application/zip','Voicebench-rev-'+str(meta['revision'])+'.voicepack')
            if p=='/api/v7/backup':return self.as_json(200,svc.get_backup(get('project')) or {'project':None})
            if p=='/api/v7/projects':return self.as_json(200,{'projects':svc.projects()})
            self.send_error(404)
        except (ValueError,FileNotFoundError):self.as_json(400,{'error':'请求参数无效或资源缺失'})
        except Exception as e:observability.log.error('get_error id=%s type=%s',self.reqid,type(e).__name__);self.as_json(500,{'error':'本地服务读取失败','request_id':self.reqid})
    def do_POST(self):
        if not self.same_origin():self.send_error(403);return
        if self.path=='/api/connection-check':return super().do_POST()
        svc=self.server.queue
        try:
            url=urlsplit(self.path)
            if url.path=='/api/v10/checkpoint':
                if self.headers.get_content_type()!='application/octet-stream':raise ValueError('请求类型不匹配')
                if not self.server.upload_limit.acquire(False):return self.as_json(429,{'error':'已有完整检查点正在写入'})
                try:
                    q=parse_qs(url.query);project=q.get('project',[''])[0];expected=q.get('expected',[''])[0]
                    return self.as_json(200,svc.checkpoints.receive(self.rfile,self.content_length(storage.MAX_PACK),project,expected))
                finally:self.server.upload_limit.release()
            if self.path=='/api/v7/audio':
                if not self.server.audio_limit.acquire(False):return self.as_json(429,{'error':'音频处理繁忙'})
                try:
                    data=audio.convert(self.payload(32*1024*1024,'application/octet-stream'));q=audio.qc(data);return self.as_json(200,{'blob':svc.blobs.put(data),'qc':q})
                finally:self.server.audio_limit.release()
            d=self.payload();
            if not isinstance(d,dict):raise ValueError('无效请求')
            p=self.path
            if p=='/api/v7/submit':return self.as_json(200,svc.submit(d['project'],d['items'],d['budget'],d['cloud_limit'],d.get('start',False)))
            if p=='/api/v7/scheduler':return self.as_json(200,svc.configure(d['project'],d['settings']))
            if p=='/api/v7/prioritize':return self.as_json(200,{'changed':svc.reprioritize(d['project'],d['ids'],d['priority'])})
            if p=='/api/v7/cancel-queued':return self.as_json(200,{'cancelled':svc.cancel_queued(d['project'],d.get('provider'))})
            if p=='/api/v7/pause':
                svc.set_paused(d.get('paused'))
                return self.as_json(200,{'paused':svc.paused})
            if p=='/api/v7/cancel':return self.as_json(200,{'cancelled':svc.cancel(d['project'],d['id'])})
            if p=='/api/v7/director':
                items=d.get('items',[])
                if not isinstance(items,list) or not 1<=len(items)<=500 or not all(isinstance(x,dict) for x in items):raise ValueError('每次最多 500 条导演分析')
                mode=d.get('mode','rules')
                if mode=='rules':suggestions=[director.suggest(x) for x in items]
                elif mode=='model':suggestions=director.model_suggest(items,d.get('model',''),d.get('endpoint',''),d.get('confirmed',False))
                else:raise ValueError('未知导演模式')
                return self.as_json(200,{'suggestions':suggestions})
            if p=='/api/v7/edit':
                if not self.server.audio_limit.acquire(False):return self.as_json(429,{'error':'音频处理繁忙'})
                try:
                    data=svc.blobs.read(d['blob']);params=d.get('params',{});result=audio.process(data,**params);return self.as_json(200,{'blob':svc.blobs.put(result),'qc':audio.qc(result)})
                finally:self.server.audio_limit.release()
            if p=='/api/v7/backup':svc.backup(d['project'],d['body']);return self.as_json(200,{'saved':True})
            self.send_error(404)
        except storage.Conflict as e:self.as_json(409,{'error':str(e)})
        except (ValueError,KeyError,TypeError,FileNotFoundError) as e:self.as_json(400,{'error':str(e)[:300]})
        except Exception as e:observability.log.error('post_error id=%s type=%s',self.reqid,type(e).__name__);self.as_json(500,{'error':'本地服务处理失败；请检查存储空间和服务日志','request_id':self.reqid})

def main():
    ap=argparse.ArgumentParser();ap.add_argument('--data',default=os.environ.get('VOICEBENCH_DATA',str(Path.home()/'.voicebench-v07')));ap.add_argument('--no-open',action='store_true');args=ap.parse_args()
    try:server=BoundedServer(('127.0.0.1',PORT),Handler)
    except OSError as exc:print(f'无法监听 127.0.0.1:{PORT}：{exc}', file=sys.stderr);return 1
    try:
        server.html=read_html();server.queue=Queue(args.data);observability.configure(server.queue.root);server.audio_limit=threading.BoundedSemaphore(2);server.upload_limit=threading.BoundedSemaphore(1)
        signal.signal(signal.SIGTERM,lambda *_: (_ for _ in ()).throw(KeyboardInterrupt()))
        print(f'Voicebench V0.10: http://127.0.0.1:{PORT}\n数据目录: {args.data}\n真实任务恢复后默认暂停；云端调用需明确确认。关闭网页不会停止已运行的本地服务。',flush=True)
        if not args.no_open and sys.platform in ('win32', 'darwin'):
            webbrowser.open(f'http://127.0.0.1:{PORT}/')
        server.serve_forever()
    except (RuntimeError,sqlite3.Error,OSError) as e:print('启动失败：'+str(e));return 1
    except KeyboardInterrupt:print('\n正在关闭本地服务；已经发送的远端请求可能继续执行。')
    finally:
        if hasattr(server,'queue'):server.queue.paused=True
        server.server_close()
        if hasattr(server,'queue'):server.queue.shutdown();observability.log.info('service_stopped')
    return 0
if __name__=='__main__':sys.exit(main())
