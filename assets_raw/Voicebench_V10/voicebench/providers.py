"""Provider contracts. No automatic retries of uncertain network requests."""
import array, base64, json, os, time, math, email.utils, urllib.request, urllib.error, socket, hashlib
from pathlib import Path
from urllib.parse import urlsplit
from .audio import MAX_AUDIO,encode,normalize_text
from .probe import NoRedirect
from . import credentials

class Failure(Exception):
    def __init__(self,message,uncertain=False,rate_limited=False,retry_after=None):super().__init__(message);self.uncertain=uncertain;self.rate_limited=rate_limited;self.retry_after=retry_after

CLOUD={'live','fish'}
LIMITS={'live':2,'fish':3,'sovits':1,'voxcpm':1,'fixture':2}

def token(env):
    t=credentials.get(env)
    if not t or not t.isascii() or len(t)>4096 or any(ord(x)<33 or ord(x)>126 for x in t):raise Failure('请在启动终端配置 '+env)
    return t

def local_url(value,path):
    u=urlsplit(value)
    if u.scheme!='http' or u.hostname not in ('127.0.0.1','localhost') or not u.port or u.port==8765 or u.username or u.password or u.query or u.fragment or u.path.rstrip('/') not in ('',path):raise ValueError('本地合成仅允许 127.0.0.1 的指定 TTS 路由')
    return f'http://127.0.0.1:{u.port}{path}'

def validate(s):
    p=s.get('provider');t=s.get('text','');c=s.get('config',{})
    if p not in LIMITS or not isinstance(t,str) or not t.strip() or len(t)>5000 or not isinstance(c,dict):raise ValueError('无效生成参数')
    if s.get('asset_type')!='dialogue' and p!='fixture' and p not in ('live','fish'):raise ValueError('此适配器只支持对白；非语言人声需使用支持的模型或导入录音')
    if s.get('mode')!='independent':raise ValueError('生产适配器目前只支持独立请求，接续会话尚未实现')
    if s.get('audio_refs'):raise ValueError('本版未实现历史音频参考传输，请改成文本参考；SoVITS 使用角色音色样本路径')
    if p=='live' and not s.get('voice_id'):raise ValueError('需要真实 Voice ID 或预设音色')
    if p=='fish' and not s.get('voice_id'):raise ValueError('需要 Fish reference_id')
    if p in CLOUD and str(s.get('voice_id','')).startswith('demo_'):raise ValueError('演示音色 ID 不能用于真实 API')
    if p=='sovits':
        local_url(c.get('endpoint',''),'/tts')
        if not isinstance(c.get('ref_audio_path'),str) or not c['ref_audio_path'] or not Path(c['ref_audio_path']).expanduser().is_absolute():raise ValueError('SoVITS 需要服务端可读取的绝对参考音频路径')
        if not 1<=int(c.get('sample_steps',4))<=64:raise ValueError('采样步数必须为 1–64')
        if c.get('text_lang','zh') not in ('zh','en','ja','ko','yue','auto','all_zh','all_ja','all_ko','all_yue','auto_yue'):raise ValueError('不支持的文本语言')
    if p=='voxcpm':local_url(c.get('endpoint',''),'/v1/audio/speech')
    if p in CLOUD and s.get('cloud_confirmed') is not True:raise ValueError('需明确确认付费调用')
    if p=='live' and not 8<=int(c.get('max_seconds',30))<=90:raise ValueError('Live 会话时间限制 8–90 秒')
    if not isinstance(s.get('direction',''),str) or len(s.get('direction',''))>24000:raise ValueError('导演指令过长')
    return s

def post(url,body,key=None,headers=None,local=False,timeout=120):
    h={'Content-Type':'application/json','Accept':'audio/wav','User-Agent':'Voicebench/0.7'};h.update(headers or {})
    if key:h['Authorization']='Bearer '+key
    op=urllib.request.build_opener(NoRedirect(),urllib.request.ProxyHandler({}) if local else urllib.request.ProxyHandler())
    try:
        with op.open(urllib.request.Request(url,json.dumps(body,ensure_ascii=False).encode(),h,method='POST'),timeout=timeout) as r:
            data=r.read(MAX_AUDIO+1)
            if len(data)>MAX_AUDIO:raise Failure('返回音频超过大小上限',not local)
            return data
    except urllib.error.HTTPError as e:
        code=e.code;raw=e.headers.get('Retry-After');retry_after=None
        if raw:
            try:retry_after=float(raw)
            except ValueError:
                try:retry_after=email.utils.parsedate_to_datetime(raw).timestamp()-time.time()
                except (ValueError,TypeError,OverflowError,AttributeError):pass
            if retry_after is not None and not math.isfinite(retry_after):retry_after=None
        e.close();raise Failure(f'HTTP {code}：'+('限流，请稍后手动重试' if code==429 else '服务拒绝请求或异常；检查配置'),code>=500,code==429,retry_after) from None
    except (OSError,urllib.error.URLError,TimeoutError):raise Failure('请求中断或超时，远端是否执行未知；请核对后手动重试',True) from None

def synth(s):
    p=s['provider'];c=s['config'];text=s['text'];voice=s.get('voice_id','');direction=s.get('direction','');start=time.monotonic();meta={}
    if p=='fixture':
        # Explicit non-speech fixture used only for testing the pipeline.
        import math
        sr=24000;length=min(8,max(.5,len(text)/10));a=array.array('h',(int(4500*math.sin(2*math.pi*330*i/sr)) for i in range(int(sr*length))));data=encode(sr,1,a);meta={'fixture':True}
    elif p=='sovits':
        data=post(local_url(c['endpoint'],'/tts'),{'text':text,'text_lang':c.get('text_lang','zh'),'ref_audio_path':str(Path(c['ref_audio_path']).expanduser()),'prompt_text':c.get('prompt_text',''),'prompt_lang':c.get('prompt_lang','zh'),'media_type':'wav','streaming_mode':False,'batch_size':1,'speed_factor':max(.5,min(1.5,float(s.get('speed',1)))),'sample_steps':int(c.get('sample_steps',4))},local=True)
        meta={'limitations':['仅传递文本、参考音频和语速；不支持自由导演指令']}
    elif p=='voxcpm':
        data=post(local_url(c['endpoint'],'/v1/audio/speech'),{'model':c.get('model',''),'input':text,'voice':voice,'response_format':'wav'},local=True);meta={'limitations':['要求 OpenAI 兼容本地接口；风格参数未传递']}
    elif p=='fish':
        # Only explicit performance instruction, not the whole prompt containing dialogue/context.
        perf=s.get('performance','').replace('[','').replace(']','')[:500]
        payload={'text':('['+perf+'] ' if perf else '')+text,'reference_id':voice,'format':'wav'}
        data=post('https://api.fish.audio/v1/tts',payload,token('FISH_API_KEY'),{'model':'drama-3'});meta={'limitations':['仅传递总体表演指令；逐段指导与历史音频未接入']}
    elif p=='live':data,meta=live(s,token('OPENAI_API_KEY'))
    else:raise Failure('未知 Provider')
    meta['elapsed_seconds']=round(time.monotonic()-start,3);return data,meta

def live(s,key):
    """Experimental bounded independent session, never guesses final billing or exact speech completion."""
    try:import websocket
    except ImportError:raise Failure('Live 可选依赖缺失：python3 -m pip install websocket-client')
    c=s['config'];cap=int(c.get('max_seconds',30));start=time.monotonic();sock=None;started=False;closed=False;chunks=[];audio_bytes=0;transcripts=[];last_audio=None;last_voice=None;usage=None;sent_close=False;started_at=None
    silence=base64.b64encode(bytes(4800)).decode();deadline=start+cap
    try:
        sock=websocket.create_connection('wss://api.openai.com/v1/live/sessions',header=['Authorization: Bearer '+key,'OpenAI-Safety-Identifier: '+hashlib.sha256(b'voicebench-local').hexdigest()],timeout=min(8,cap),redirect_limit=0,suppress_origin=True)
        def send(obj):sock.send(json.dumps(obj,ensure_ascii=False))
        v=s['voice_id'];voice={'id':v} if v.startswith('voice_') else v
        instr='你是专业游戏配音演员，不要交谈或解释。只表演指定台词；表演结束后保持安静。不要朗读表演说明。\n'+s.get('direction','')
        greeting='立即开始表演。逐字朗读以下台词，不添加说明；完成后保持安静：<say>'+s['text']+'</say>'
        if s.get('asset_type')=='vocalization':greeting='立即只演绎以下非语言人声，不朗读描述；完成后保持安静：'+s['text']
        send({'type':'session.start','event_id':'vb_start','session':{'model':'gpt-live-1.1','instructions':instr,'input':[{'type':'message','role':'developer','content':[{'type':'input_text','text':greeting}]}],'audio':{'format':{'type':'audio/pcm','rate':24000},'output':{'voice':voice}},'store':False}})
        next_send=0;close_deadline=None
        while True:
            now=time.monotonic()
            if now>=deadline and not sent_close:
                if not started:raise Failure('Live 启动超时，会话状态未知',True)
                send({'type':'session.close'});sent_close=True;close_deadline=now+5
            if sent_close and now>=close_deadline:break
            if started and not sent_close:
                if now>=next_send:send({'type':'session.input_audio.append','audio':silence});next_send=now+.1
                spoken=''.join(transcripts);target=normalize_text(s['text']);matched=bool(target and target==normalize_text(spoken))
                # Audio may include silence. use PCM activity and transcript evidence, not packet arrival alone.
                if chunks and last_voice is not None and now-last_voice>(1.4 if matched else 3.0):
                    send({'type':'session.close'});sent_close=True;close_deadline=now+5
            sock.settimeout(min(.05,max(.005,next_send-time.monotonic())) if started and not sent_close else .05)
            try:raw=sock.recv()
            except websocket.WebSocketTimeoutException:continue
            if not raw:break
            e=json.loads(raw);typ=e.get('type')
            if typ=='session.started':started=True;started_at=time.monotonic()
            elif typ=='session.output_audio.delta':
                b=base64.b64decode(e['delta'],validate=True)
                if len(b)%2:raise Failure('Live PCM 数据异常',True)
                chunks.append(b);audio_bytes+=len(b);last_audio=time.monotonic();a=array.array('h');a.frombytes(b)
                if any(abs(x)>250 for x in a):last_voice=last_audio
                if audio_bytes>MAX_AUDIO-44:raise Failure('Live 音频超过安全上限',True)
            elif typ=='session.output_transcript.delta':transcripts.append(e.get('delta',''))
            elif typ=='session.closed':closed=True;usage=e.get('usage');break
            elif typ=='error':raise Failure('Live 返回错误事件；请检查模型、音色权限和接口配置',True)
        if not chunks:raise Failure('Live 未生成可保存音频，可能已经产生费用；不要盲目重试',True)
        a=array.array('h');a.frombytes(b''.join(chunks));return encode(24000,1,a),{'transcript':''.join(transcripts) or None,'usage':usage,'usage_confirmed':closed and usage is not None,'session_closed':closed,'termination':'heuristic_or_timeout','session_seconds':round(time.monotonic()-(started_at or start),2),'limitations':['离线截断为启发式，需试听；不保证逐字或完整结束']}
    except Failure:raise
    except Exception:raise Failure('Live 会话连接/协议异常；远端状态及费用可能未知',True) from None
    finally:
        if sock:
            try:
                if started and not sent_close:sock.send(json.dumps({'type':'session.close'}))
                sock.close()
            except Exception:pass
