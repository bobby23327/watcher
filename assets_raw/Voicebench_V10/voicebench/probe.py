"""Voicebench local, read-only connection diagnostics. Standard library only."""
import json, os, sys, ssl, socket, time, threading, subprocess, urllib.request, urllib.error
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path
from . import credentials
from urllib.parse import urlsplit

PORT = 8765
ORIGIN = f'http://127.0.0.1:{PORT}'
MAX_RESPONSE = 2 * 1024 * 1024
LIMIT = threading.BoundedSemaphore(4)
DEFAULTS = {
    'live': 'wss://api.openai.com/v1/live/sessions',
    'fish': 'https://api.fish.audio/v1/tts',
    'sovits': 'http://127.0.0.1:9880/tts',
    'voxcpm': 'http://127.0.0.1:8000/tts',
}

class NoRedirect(urllib.request.HTTPRedirectHandler):
    def redirect_request(self, *args, **kwargs):
        return None

def result(status, message, *, network='unknown', auth='unknown', route='unknown', http=None, probe='', elapsed=None):
    return dict(status=status, message=message, network=network, auth=auth, route=route,
                http=http, probe=probe, latency_ms=elapsed)

def plan(provider, endpoint):
    """Build a fixed read-only probe; never request the configured synthesis route."""
    if not isinstance(provider, str) or provider not in DEFAULTS:
        raise ValueError('不支持的引擎')
    if not isinstance(endpoint, str) or len(endpoint)>2048 or any(ord(c)<32 for c in endpoint):
        raise ValueError('地址格式无效')
    u = urlsplit(endpoint.strip() or DEFAULTS[provider])
    if u.username is not None or u.password is not None or u.query or u.fragment:
        raise ValueError('连接测试地址不能包含账号、密码、查询参数或片段')
    path = u.path.rstrip('/')
    if provider == 'live':
        if u.hostname != 'api.openai.com' or u.scheme not in ('wss','https') or u.port not in (None,443) or path not in ('','/v1','/v1/live/sessions'):
            raise ValueError('GPT-Live 快速检查仅支持官方 api.openai.com 地址')
        return 'https://api.openai.com/v1/models/gpt-live-1.1', False, 'model', 'OPENAI_API_KEY'
    if provider == 'fish':
        if u.hostname != 'api.fish.audio' or u.scheme != 'https' or u.port not in (None,443) or path not in ('','/v1','/v1/tts'):
            raise ValueError('Fish 快速检查仅支持官方 api.fish.audio 地址')
        return 'https://api.fish.audio/wallet/self/api-credit', False, 'wallet', 'FISH_API_KEY'
    if u.scheme != 'http' or u.hostname not in ('127.0.0.1','localhost') or not u.port or u.port == PORT:
        raise ValueError('本地探测只允许 http://127.0.0.1:端口（或 localhost），不可指向工作台自身')
    allowed = ('','/tts','/v1/audio/speech','/health','/healthz','/ready','/readyz','/openapi.json','/v1/models')
    if path not in allowed:
        raise ValueError('仅支持 /tts、/v1/audio/speech、/openapi.json、/v1/models 或常见 health/ready 路径')
    if provider == 'sovits':
        # Never call /tts or /control; FastAPI schema suffices to verify route presence.
        return f'http://127.0.0.1:{u.port}/openapi.json', True, 'sovits_schema', None
    if path in ('/health','/healthz','/ready','/readyz'):
        return f'http://127.0.0.1:{u.port}{path}', True, 'health', None
    if path == '/v1/models':
        return f'http://127.0.0.1:{u.port}/v1/models', True, 'local_models', None
    return f'http://127.0.0.1:{u.port}/openapi.json', True, {'/tts':'local_schema_tts','/v1/audio/speech':'local_schema_speech'}.get(path,'local_schema'), None

def classify_http(code, kind, probe, elapsed):
    msg = {401:'鉴权失败：检查 API Key 是否正确或已失效。',403:'访问被拒绝：检查项目权限、模型权限或服务访问策略。',402:'账户可能需要充值或开通对应服务。',404:'服务已响应，但探测路径或模型不存在／不可见。',429:'请求受限：可能是限流或账户额度问题。稍后手动重试。',405:'探测方法不支持：检查 API 版本及端口。'}.get(code)
    if 300<=code<400: msg='服务返回重定向。为防止密钥转发，未跟随。请检查地址。'
    if code>=500: msg='服务端或网关异常，检查服务日志后重试。'
    return result('warn' if code in (402,404,405,429) else 'error',msg or f'服务返回 HTTP {code}。',network='pass',auth='fail' if code in (401,403) else 'unknown',route='unknown',http=code,probe=probe,elapsed=elapsed)

def http_probe(url, local, kind, key):
    headers={'Accept':'application/json','User-Agent':'Voicebench-ConnectionCheck/0.6','Accept-Encoding':'identity'}
    if key: headers['Authorization']='Bearer '+key
    start=time.monotonic()
    elapsed=lambda: round((time.monotonic()-start)*1000)
    # Disable proxies for localhost; cloud honors OS/environment proxy configuration.
    opener=urllib.request.build_opener(NoRedirect(), urllib.request.ProxyHandler({}) if local else urllib.request.ProxyHandler())
    try:
        with opener.open(urllib.request.Request(url,headers=headers,method='GET'), timeout=6) as r:
            code=r.status
            body=r.read(MAX_RESPONSE+1)
            if len(body)>MAX_RESPONSE:
                return result('warn','服务有响应，但响应超过诊断读取上限。',network='pass',http=code,probe=url,elapsed=elapsed())
        try: data=json.loads(body)
        except (ValueError, UnicodeError): data=None
        if kind=='model':
            if isinstance(data,dict) and data.get('id')=='gpt-live-1.1':
                return result('ok','鉴权通过，GPT-Live 1.1 模型可见。未建立语音会话，推理能力未验证。',network='pass',auth='pass',route='pass',http=code,probe=url,elapsed=elapsed())
            msg='收到响应，但未确认目标模型信息。'
        elif kind=='wallet':
            if isinstance(data,dict) and 'credit' in data and 'user_id' in data:
                return result('ok','Fish 账户鉴权通过。未验证 Drama 3 权限、余额是否足够或语音生成。',network='pass',auth='pass',http=code,probe=url,elapsed=elapsed())
            msg='收到响应，但未确认 Fish 账户接口格式。'
        elif kind in ('sovits_schema','local_schema','local_schema_tts','local_schema_speech'):
            paths=data.get('paths') if isinstance(data,dict) else None
            if isinstance(paths,dict):
                choices=('/tts',) if kind in ('sovits_schema','local_schema_tts') else ('/v1/audio/speech',) if kind=='local_schema_speech' else ('/tts','/v1/audio/speech')
                found=[p for p in choices if isinstance(paths.get(p),dict) and ('post' in paths[p] or 'get' in paths[p])]
                if found:
                    return result('ok','已发现 TTS 路由 '+', '.join(found)+'。未实际生成音频。',network='pass',auth='na',route='pass',http=code,probe=url,elapsed=elapsed())
                msg='服务在线，但未发现目标 TTS 路由。可能填入了 Gradio WebUI 端口，或不是预期 API。'
            else: msg='端口有响应，但未返回有效 OpenAPI 文档。检查是否使用了正确的 API 端口。'
        elif kind=='health':
            # A health endpoint is not a synthesis endpoint. Check explicit unhealthy indications.
            flag=str(data.get('status','')).lower() if isinstance(data,dict) else ''
            if (isinstance(data,dict) and (data.get('ready') is False or data.get('healthy') is False or data.get('ok') is False)) or flag in ('error','unhealthy','not_ready','failed','down','starting','degraded'):
                return result('warn','服务已响应，但健康接口报告未就绪或降级。',network='pass',auth='na',http=code,probe=url,elapsed=elapsed())
            msg='健康接口返回成功；仅确认该接口可达，未验证 TTS 路由或推理。'
        else:
            msg='模型列表接口有响应；未确认目标 TTS 路由或模型推理。'
        return result('warn',msg,network='pass',auth='na' if local else 'unknown',http=code,probe=url,elapsed=elapsed())
    except urllib.error.HTTPError as e:
        try: return classify_http(e.code,kind,url,elapsed())
        finally: e.close()
    except (urllib.error.URLError, OSError, TimeoutError, ssl.SSLError) as e:
        reason=getattr(e,'reason',e)
        if isinstance(reason,(TimeoutError,socket.timeout)): msg='连接超时：检查网络、代理或本地服务是否正在加载。'
        elif isinstance(reason,ssl.SSLError): msg='TLS / 证书验证失败：检查系统证书与代理。未关闭证书校验。'
        elif isinstance(reason,socket.gaierror): msg='DNS 解析失败：检查网络或代理。'
        elif isinstance(reason,ConnectionRefusedError): msg='连接被拒绝：服务可能未启动，或端口配置错误。'
        else: msg='网络连接失败：检查 API 地址、服务日志及代理设置。'
        return result('error',msg,network='fail',auth='na' if local else 'unknown',probe=url,elapsed=elapsed())

def check(payload):
    if not isinstance(payload,dict): return result('error','诊断请求格式错误。')
    try:
        url,local,kind,key_env=plan(payload.get('provider'),payload.get('endpoint',''))
    except (ValueError,TypeError):
        # Do not echo user-supplied URLs or arbitrary exception strings.
        try: plan(payload.get('provider'),payload.get('endpoint',''))
        except ValueError as e:
            msg=str(e)
            if not msg.startswith(('地址','连接','GPT-Live','Fish','本地','仅支持','不支持')): msg='地址格式无效，请检查端口与协议。'
            return result('error',msg)
        except Exception: pass
        return result('error','地址格式无效。')
    key=''
    if key_env:
        given=payload.get('key','')
        if not isinstance(given,str) or len(given)>4096: return result('error','API Key 格式无效。')
        key=given.strip() or credentials.get(key_env)
        if not key: return result('warn',f'请临时填写 API Key，或从终端设置 {key_env} 后启动工作台。',auth='missing',probe=url)
        if len(key)>4096 or not key.isascii() or any(ord(c)<33 or ord(c)>126 for c in key): return result('error','API Key 格式无效。',auth='fail')
    return http_probe(url,local,kind,key)

class Handler(BaseHTTPRequestHandler):
    def setup(self):
        super().setup(); self.connection.settimeout(12)
    def log_message(self,*args): pass
    def reply(self,code,body,content_type='application/json; charset=utf-8'):
        self.send_response(code); self.send_header('Content-Type',content_type)
        self.send_header('Content-Length',str(len(body))); self.send_header('Cache-Control','no-store')
        self.send_header('X-Content-Type-Options','nosniff'); self.send_header('Referrer-Policy','no-referrer')
        self.send_header('X-Frame-Options','DENY'); self.end_headers()
        try: self.wfile.write(body)
        except (BrokenPipeError,ConnectionResetError): pass
    def as_json(self,code,obj): self.reply(code,json.dumps(obj,ensure_ascii=False).encode('utf-8'))
    def valid_host(self): return self.headers.get('Host')==f'127.0.0.1:{PORT}'
    def do_GET(self):
        if not self.valid_host(): self.send_error(403); return
        if self.path=='/favicon.ico': self.reply(204,b''); return
        if self.path not in ('/','/Voicebench_Prototype_V06.html'): self.send_error(404); return
        try: self.reply(200,self.server.html,'text/html; charset=utf-8')
        except OSError: pass
    def do_POST(self):
        # Same-origin browser requests only. No permissive CORS, no remote binding.
        if not self.valid_host() or self.headers.get('Origin')!=ORIGIN or self.headers.get('Sec-Fetch-Site','same-origin')!='same-origin':
            self.send_error(403); return
        if self.path!='/api/connection-check': self.send_error(404); return
        if self.headers.get_content_type()!='application/json': self.send_error(415); return
        try: n=int(self.headers.get('Content-Length','0'))
        except ValueError: self.send_error(400); return
        if not 0<n<=8192: self.send_error(413); return
        if not LIMIT.acquire(blocking=False): self.as_json(429,result('warn','诊断并发已满，请稍后重试。')); return
        try:
            try: payload=json.loads(self.rfile.read(n))
            except (ValueError,UnicodeError,OSError): self.as_json(400,result('error','请求格式无效。')); return
            try: output=check(payload)
            except Exception: output=result('error','本地诊断组件异常，请检查配置。')
            self.as_json(200,output)
        finally: LIMIT.release()

def serve(path):
    html=Path(path).read_bytes()
    try: server=ThreadingHTTPServer(('127.0.0.1',PORT),Handler)
    except OSError as e: print(f'端口 {PORT} 无法绑定，请关闭旧版 Voicebench 服务：{e}',flush=True); return 1
    server.html=html
    print(f'Voicebench V0.6：{ORIGIN}/\n仅监听本机；只在手动点击测试时连接目标 API；语音生成仍为模拟。\n按 Ctrl+C 关闭服务。',flush=True)
    if os.environ.get('VOICEBENCH_NO_OPEN')!='1':
        try: subprocess.Popen(['open',ORIGIN+'/'],stdout=subprocess.DEVNULL,stderr=subprocess.DEVNULL)
        except OSError: pass
    try: server.serve_forever()
    except KeyboardInterrupt: print('\n服务已停止。')
    finally: server.server_close()
    return 0

if __name__=='__main__': sys.exit(serve(sys.argv[1]))
