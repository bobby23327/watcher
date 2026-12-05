"""Lossless source retention, PCM technical QC and non-destructive edits."""
import array, hashlib, io, math, os, shutil, subprocess, tempfile, threading, wave
from pathlib import Path
from .storage import sha_file, sync_dir
MAX_AUDIO=32*1024*1024

def wav_pcm(data):
    if len(data)>MAX_AUDIO: raise ValueError('音频超过 32 MiB')
    try:
        with wave.open(io.BytesIO(data),'rb') as w:
            if w.getsampwidth()!=2 or w.getcomptype()!='NONE' or w.getnchannels() not in (1,2): raise ValueError('需要 16-bit PCM WAV')
            sr=w.getframerate(); n=w.getnframes(); ch=w.getnchannels(); raw=w.readframes(n)
        if sr<8000 or sr>192000 or n<1 or len(raw)!=n*ch*2: raise ValueError('WAV 格式不完整')
        a=array.array('h'); a.frombytes(raw)
        if __import__('sys').byteorder!='little':a.byteswap()
        return sr,ch,a
    except (wave.Error,EOFError) as e: raise ValueError('不是有效的 PCM WAV') from e

def encode(sr,ch,a):
    raw=array.array('h',a)
    if __import__('sys').byteorder!='little':raw.byteswap()
    out=io.BytesIO()
    with wave.open(out,'wb') as w:w.setnchannels(ch);w.setsampwidth(2);w.setframerate(sr);w.writeframes(raw.tobytes())
    return out.getvalue()

def convert(data):
    try:wav_pcm(data);return data
    except ValueError:pass
    # No URL or user-supplied process flags; only local bytes. Limit output/time.
    ff=shutil.which('ffmpeg')
    if not ff:raise ValueError('需要 FFmpeg 将非 PCM16 音频转换为 WAV')
    with tempfile.TemporaryDirectory() as d:
        src=Path(d)/'input';dest=Path(d)/'out.wav';src.write_bytes(data)
        r=subprocess.run([ff,'-nostdin','-v','error','-protocol_whitelist','file,pipe','-i',str(src),'-t','301','-ac','1','-ar','48000','-c:a','pcm_s16le',str(dest)],timeout=40,capture_output=True)
        if r.returncode or not dest.exists() or dest.stat().st_size>MAX_AUDIO:raise ValueError('FFmpeg 转换失败或音频过大')
        out=dest.read_bytes();sr,ch,samples=wav_pcm(out)
        if len(samples)/ch/sr>300:raise ValueError('音频超过 5 分钟转换限制；请先离线切分')
        return out

def normalize_text(s):return ''.join(c.casefold() for c in s if c.isalnum())
def edit_distance(a,b):
    if len(a)>5000 or len(b)>5000:return None
    prev=list(range(len(b)+1))
    for i,x in enumerate(a,1):
        cur=[i]
        for j,y in enumerate(b,1):cur.append(min(cur[-1]+1,prev[j]+1,prev[j-1]+(x!=y)))
        prev=cur
    return prev[-1]

def qc(data,text='',transcript=None):
    sr,ch,a=wav_pcm(data);n=len(a);duration=n/ch/sr;peak=max(abs(x) for x in a);clip=sum(abs(x)>=32760 for x in a);rms=math.sqrt(sum(x*x for x in a)/n)
    # 20 ms RMS-based approximate silence, not a neural VAD or LUFS.
    block=max(1,int(sr*.02)*ch);active=[]
    for i in range(0,n,block):
        x=a[i:i+block];active.append(sum(v*v for v in x)/len(x)> (32768*10**(-45/20))**2)
    speech=sum(active);first=next((i for i,x in enumerate(active) if x),len(active));last=next((i for i,x in enumerate(reversed(active)) if x),len(active))
    lead=min(duration,first*.02);tail=min(duration,last*.02);flags=[]
    if not speech:flags.append('近似全静音')
    if clip/n>.001:flags.append('疑似削波')
    if lead>.5 or tail>.8:flags.append('首尾静音偏长')
    if rms<32768*10**(-35/20):flags.append('RMS 偏低')
    cer=None
    if transcript is not None and text:
        ref=normalize_text(text);hyp=normalize_text(transcript);dist=edit_distance(ref,hyp)
        if ref and dist is not None:
            cer=dist/len(ref)
            if cer>0:flags.append('转录与台词不一致')
    return {'duration':round(duration,3),'sample_rate':sr,'channels':ch,'peak_dbfs':round(20*math.log10(max(peak,1)/32768),2),'rms_dbfs':round(20*math.log10(max(rms,1)/32768),2),'clipped_ratio':round(clip/n,5),'leading_silence':round(lead,3),'trailing_silence':round(tail,3),'silence_ratio':round(1-speech/len(active),3),'cer':cer,'transcript':transcript,'flags':flags,'verdict':'review' if flags else 'technical_pass','unverified':['音色一致性','表演符合度']+(['台词准确性（未转录）'] if cer is None else [])}

def process(data, start=0,end=None,gain=0,fade_in=0,fade_out=0,trim=False):
    sr,ch,a=wav_pcm(data);duration=len(a)/ch/sr
    if trim:
        q=qc(data);start=max(start,q['leading_silence']-.04);end=min(duration if end is None else end,duration-q['trailing_silence']+.08)
    end=duration if end is None else end
    if not all(math.isfinite(x) for x in (start,end,gain,fade_in,fade_out)) or not 0<=start<end<=duration+.001 or abs(gain)>24 or not 0<=fade_in<=5 or not 0<=fade_out<=5:raise ValueError('编辑参数越界或没有有效保留区间')
    a=a[int(start*sr)*ch:int(end*sr)*ch];frames=len(a)//ch
    if frames<1:raise ValueError('编辑后没有样本')
    mult=10**(gain/20);fi=fade_in*sr;fo=fade_out*sr
    for i in range(frames):
        scale=mult*min(1,i/fi if fi else 1,(frames-1-i)/fo if fo else 1)
        for c in range(ch):a[i*ch+c]=max(-32768,min(32767,round(a[i*ch+c]*scale)))
    return encode(sr,ch,a)

class BlobStore:
    def __init__(self,root):
        self.root = Path(root)
        self.root.mkdir(parents=True, exist_ok=True)
        self.publish_lock = threading.Lock()

    def put(self,data):
        if not data or len(data)>MAX_AUDIO:raise ValueError('文件大小无效')
        key = hashlib.sha256(data).hexdigest()
        path = self.path(key)
        with self.publish_lock:
            if self._matches(path, len(data), key):
                return key

        fd, name = tempfile.mkstemp(dir=self.root)
        staged = Path(name)
        try:
            with os.fdopen(fd, 'wb') as f:
                f.write(data)
                f.flush()
                os.fsync(f.fileno())
            with self.publish_lock:
                # Another worker may have published this WAV while the file was being flushed.
                if not self._matches(path, len(data), key):
                    os.replace(staged, path)
                    sync_dir(self.root)
        finally:
            staged.unlink(missing_ok=True)
        return key

    @staticmethod
    def _matches(path, size, key):
        try:
            return path.stat().st_size == size and sha_file(path) == key
        except FileNotFoundError:
            return False

    def path(self,key):
        if not isinstance(key,str) or len(key)!=64 or any(c not in '0123456789abcdef' for c in key):raise ValueError('无效音频索引')
        return self.root/(key+'.wav')
    def read(self,key):return self.path(key).read_bytes()
