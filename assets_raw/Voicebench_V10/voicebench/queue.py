"""Durable bounded task dispatch. SQLite is the source of truth for real jobs."""
import concurrent.futures, json, sqlite3, threading, time
from contextlib import contextmanager
from pathlib import Path
from . import audio, providers, asr, scheduling as sched, storage
from .data_lock import acquire_data_lock
import logging
log=logging.getLogger("voicebench")

def dump(x):return json.dumps(x,ensure_ascii=False,separators=(',',':'),allow_nan=False)
def load(x):return json.loads(x) if x else None
class Queue:
    def __init__(self,root,runner=providers.synth,start=True):
        self.root=Path(root).expanduser().resolve();self.root.mkdir(mode=0o700,parents=True,exist_ok=True);self.db=self.root/'voicebench.sqlite3';self.blobs=audio.BlobStore(self.root/'audio');self.runner=runner
        self.lock=threading.RLock();self.stop=threading.Event();self.wake=threading.Event();self.paused=True;self.active={};self.thread=None;self.claims=0;self.closed=False
        self.requested_jobs = set()
        # Single writer/scheduler per data directory. A second process must not recover live jobs.
        self.process_lock=acquire_data_lock(self.root)
        try:
            with self.conn() as c:
                c.execute('PRAGMA journal_mode=WAL');storage.migrate(c,self.root)
                c.execute("UPDATE jobs SET status='uncertain',error='服务上次停止时任务仍在运行。远端可能已执行；请核对后决定是否重试。',updated=?,finished=? WHERE status='running'",(time.time(),time.time()))
            self.checkpoints=storage.Checkpoints(self)
            self.pool=concurrent.futures.ThreadPoolExecutor(max_workers=sched.MAX_CAP)
        except Exception:
            self.process_lock.close();raise
        if start:self.thread=threading.Thread(target=self.loop,daemon=True);self.thread.start()
    @contextmanager
    def conn(self):
        c=sqlite3.connect(self.db,timeout=15);c.row_factory=sqlite3.Row;c.execute('PRAGMA busy_timeout=15000');c.execute('PRAGMA synchronous=FULL');c.execute('PRAGMA foreign_keys=ON')
        try:
            with c:yield c
        finally:c.close()
    @staticmethod
    def row(r):
        if not r:return None
        r=dict(r)
        for k in ('snapshot','qc','meta'):r[k]=load(r[k])
        return r
    def submit(self,project,items,budget,cloud_limit,start=False):
        if not isinstance(project,str) or not 1<=len(project)<=200 or not isinstance(items,list) or not 1<=len(items)<=1000:raise ValueError('每次提交 1–1000 条有效任务')
        if not isinstance(start, bool):raise ValueError('生成启动标记无效')
        budget,cloud_limit=sched.budget_values(budget,cloud_limit)
        accepted=[];skipped=[];inserted=[];now=time.time();has_cloud=False
        with self.lock,self.conn() as c:
            c.execute('BEGIN IMMEDIATE');used=c.execute("SELECT COALESCE(SUM(est),0),COUNT(*) FROM jobs WHERE project=? AND provider IN ('live','fish') AND status NOT IN ('cancelled')",(project,)).fetchone();reserved=used[0];count=used[1];total=c.execute('SELECT COUNT(*) FROM jobs WHERE project=?',(project,)).fetchone()[0]
            existing_budget=c.execute('SELECT budget,cloud_limit FROM project_budget WHERE project=?',(project,)).fetchone()
            if existing_budget:
                budget=min(budget,existing_budget['budget']);cloud_limit=min(cloud_limit,existing_budget['cloud_limit'])
            for item in items:
                try:
                    raw=item['snapshot'];rid=raw['line_id'];jid=item['id'];priority=int(item.get('priority',50));est=float(item.get('estimate',0));parent=item.get('parent')
                    if not isinstance(rid,str) or not rid or len(rid)>200 or not isinstance(jid,str) or len(jid)>100 or not jid or not 0<=priority<=100 or not 0<=est<=1000:raise ValueError('任务字段无效')
                    if parent is not None and (not isinstance(parent,str) or len(parent)>100):raise ValueError('父任务 ID 无效')
                    c0=raw.get('config') or {};s={k:raw[k] for k in ('line_id','asset_id','asset_type','voice','voice_id','text','direction','performance','speed','mode','provider','audio_refs','cloud_confirmed') if k in raw};s['config']={k:c0[k] for k in ('endpoint','ref_audio_path','prompt_text','text_lang','prompt_lang','sample_steps','model','max_seconds') if k in c0};providers.validate(s)
                    if raw.get('reuse') is True and not parent:
                        tag=raw.get('cache_revision','')
                        if s['provider'] not in sched.LOCAL or not isinstance(tag,str) or not tag.strip() or len(tag)>120:raise ValueError('复用仅支持本地引擎且必须填写模型版本标记')
                        s['reuse']=True;s['cache_revision']=tag.strip()
                    cloud=s['provider'] in providers.CLOUD;est=est if cloud else 0
                    fingerprint=sched.request_hash(s,priority,est,parent)
                    existing=c.execute('SELECT project,request_hash,snapshot,priority,est,parent FROM jobs WHERE id=?',(jid,)).fetchone()
                    if existing:
                        oldhash=existing['request_hash'] or sched.request_hash(load(existing['snapshot']),existing['priority'],existing['est'],existing['parent'])
                        if existing['project']!=project or oldhash!=fingerprint:raise ValueError('任务 ID 已存在但请求不同；请创建新的 ID')
                        accepted.append(jid);continue
                    if len(dump(s))>100000:raise ValueError('任务快照过大')
                    if cloud and (est<=0 or reserved+est>budget+1e-8 or count>=cloud_limit):raise ValueError('云端预估预算或任务数保护上限已达到')
                    if c.execute("SELECT 1 FROM jobs WHERE project=? AND rendition=? AND status IN ('queued','running')",(project,rid)).fetchone():raise ValueError('同一表演版本已有活动任务')
                    if total>=20000:raise ValueError('项目任务记录上限 20000')
                    c.execute('INSERT INTO jobs(id,project,rendition,provider,priority,status,created,updated,snapshot,parent,est,request_hash) VALUES(?,?,?,?,?,?,?,?,?,?,?,?)',(jid,project,rid,s['provider'],priority,'queued',now,now,dump(s),parent,est,fingerprint));accepted.append(jid);inserted.append(jid);total+=1
                    if cloud:reserved+=est;count+=1;has_cloud=True
                except (KeyError,ValueError,TypeError,AttributeError,OverflowError,sqlite3.IntegrityError) as e:
                    x=item.get('snapshot') if isinstance(item,dict) else None;skipped.append({'id':x.get('line_id','') if isinstance(x,dict) else '', 'reason':str(e)[:250]})
            # Local submissions and idempotent replays must not mutate existing cloud limits.
            if has_cloud and not existing_budget:sched.set_budget(c,project,budget,cloud_limit)
            if start and self.paused and inserted:
                # A click releases its new jobs without releasing any previously paused queue entries.
                c.commit()
                self.requested_jobs.update(inserted)
        self.wake.set();return {'accepted':accepted,'skipped':skipped,'reserved_estimate':round(reserved,4),'cloud_attempts':count}

    def set_paused(self, paused):
        if not isinstance(paused, bool):raise ValueError('暂停状态无效')
        with self.lock:
            self.paused = paused
            if paused:
                self.requested_jobs.clear()
        self.wake.set()

    def latest_jobs(self, project, renditions):
        if not project or len(project)>200 or not 1<=len(renditions)<=50 or any(not r or len(r)>200 for r in renditions):
            raise ValueError('无效的台词状态查询')
        with self.conn() as c:
            rows = c.execute('''WITH ranked AS (
                SELECT id,rendition,status,blob,error,provider,qc,
                       row_number() OVER (PARTITION BY rendition ORDER BY created DESC,rowid DESC) AS position
                FROM jobs WHERE project=? AND rendition IN (SELECT value FROM json_each(?))
            ) SELECT id,rendition,status,blob,error,provider,qc FROM ranked WHERE position=1''',
                             (project, dump(renditions)))
            return [{**dict(r), 'qc': load(r['qc'])} for r in rows]
    def policy(self,project):
        with self.lock,self.conn() as c:return sched.metrics(c,project,self.active)
    def configure(self,project,data):
        with self.lock,self.conn() as c:
            c.execute('BEGIN IMMEDIATE');sched.update_settings(c,data)
            if 'budget' in data:sched.set_budget(c,project,data['budget'],data['cloud_limit'])
        self.wake.set();return self.policy(project)
    def reprioritize(self,project,ids,priority):
        priority=sched.integer(priority,0,100,'优先级')
        if not isinstance(ids,list) or not 1<=len(ids)<=1000 or not all(isinstance(x,str) and len(x)<=100 for x in ids):raise ValueError('每次最多 1000 个任务 ID')
        with self.lock,self.conn() as c:
            c.execute('BEGIN IMMEDIATE')
            # Preserve the original idempotency fingerprint of migrated V0.8 rows.
            for r in c.execute("SELECT * FROM jobs WHERE project=? AND status='queued' AND request_hash IS NULL AND id IN ("+','.join('?' for _ in ids)+')',[project]+ids).fetchall():
                c.execute('UPDATE jobs SET request_hash=? WHERE id=?',(sched.request_hash(load(r['snapshot']),r['priority'],r['est'],r['parent']),r['id']))
            n=c.execute("UPDATE jobs SET priority=?,updated=? WHERE project=? AND status='queued' AND id IN ("+','.join('?' for _ in ids)+')',[priority,time.time(),project]+ids).rowcount
        self.wake.set();return n
    def cancel_queued(self,project,provider=None):
        if provider is not None and provider not in providers.LIMITS:raise ValueError('无效引擎')
        with self.lock:
            with self.conn() as c:
                where = " WHERE project=? AND status='queued'" + (' AND provider=?' if provider else '')
                args = [project] + ([provider] if provider else [])
                cancelled = [r[0] for r in c.execute('SELECT id FROM jobs'+where, args)] if self.requested_jobs else []
                n=c.execute("UPDATE jobs SET status='cancelled',updated=?,finished=?"+where,[time.time(),time.time(),*args]).rowcount
            self.requested_jobs.difference_update(cancelled)
        self.wake.set();return n
    def list(self,project,offset=0,limit=50,status='all'):
        offset=max(0,int(offset));limit=max(1,min(200,int(limit)))
        with self.conn() as c:
            counts={r[0]:r[1] for r in c.execute('SELECT status,COUNT(*) FROM jobs WHERE project=? GROUP BY status',(project,))};where='project=?';args=[project]
            if status!='all':where+=' AND status=?';args.append(status)
            total=c.execute(f'SELECT COUNT(*) FROM jobs WHERE {where}',args).fetchone()[0]
            rows=c.execute(f'SELECT * FROM jobs WHERE {where} ORDER BY created DESC,id DESC LIMIT ? OFFSET ?',args+[limit,offset]).fetchall()
            # Summary payload excludes full prompts; individual job endpoint exposes snapshot for explicit import/retry.
            data=[]
            for r in rows:
                obj=self.row(r);s=obj.pop('snapshot');obj['text']=s['text'];data.append(obj)
            est=c.execute("SELECT COALESCE(SUM(est),0),COUNT(*) FROM jobs WHERE project=? AND provider IN ('live','fish') AND status!='cancelled'",(project,)).fetchone()
            return {'jobs':data,'counts':counts,'total':total,'paused':self.paused,'estimated_reserved':round(est[0],4),'cloud_attempts':est[1],'limits':providers.LIMITS}
    def get(self,jid):
        with self.conn() as c:return self.row(c.execute('SELECT * FROM jobs WHERE id=?',(jid,)).fetchone())
    def cancel(self,project,jid):
        with self.lock:
            with self.conn() as c:
                n=c.execute("UPDATE jobs SET status='cancelled',updated=?,finished=? WHERE project=? AND id=? AND status='queued'",(time.time(),time.time(),project,jid)).rowcount
            if n:self.requested_jobs.discard(jid)
        self.wake.set();return n==1
    def projects(self):
        with self.conn() as c:
            rows=c.execute("SELECT project,updated,body FROM project_backups ORDER BY updated DESC LIMIT 200").fetchall();return [{'id':r['project'],'updated':r['updated'],'name':load(r['body']).get('name','未命名项目')} for r in rows]
    def backup(self,project,body):
        if body.get('schema')!=2 or body.get('projectId')!=project:raise ValueError('项目备份格式不匹配')
        def scrub(x):
            if isinstance(x,dict):return {k:scrub(v) for k,v in x.items() if k.lower().replace('_','').replace('-','') not in ('apikey','accesstoken','authorization','password','secret','credential')}
            if isinstance(x,list):return [scrub(v) for v in x]
            return x
        raw=dump(scrub(body))
        if len(raw.encode())>32*1024*1024:raise ValueError('备份超过 32 MiB')
        with self.conn() as c:c.execute('INSERT INTO project_backups(project,updated,body) VALUES(?,?,?) ON CONFLICT(project) DO UPDATE SET updated=excluded.updated,body=excluded.body',(project,time.time(),raw))
    def get_backup(self,project):
        with self.conn() as c:
            r=c.execute('SELECT updated,body FROM project_backups WHERE project=?',(project,)).fetchone();return {'updated':r[0],'project':load(r[1])} if r else None
    def dispatch(self):
        with self.lock:
            if self.stop.is_set() or self.paused and not self.requested_jobs:return
            claimed=[];now=time.time();start=time.monotonic()
            with self.conn() as c:
                c.execute('BEGIN IMMEDIATE');cfg=sched.settings(c);counts={p:sum(x==p for x in self.active.values()) for p in providers.LIMITS};local=sum(counts[p] for p in sched.LOCAL)
                slots=max(0,cfg['global_cap']-len(self.active))
                for _ in range(slots):
                    allowed=[p for p,r in cfg['providers'].items() if counts[p]<r['effective'] and now>=r['cooldown'] and (p not in sched.LOCAL or local<cfg['local_cap'])]
                    if not allowed:break
                    # Account for all already-started attempts, including failed and uncertain ones.
                    # Queued jobs are held rather than cancelled when budget is reduced.
                    base="""WITH spent AS (SELECT project,COALESCE(SUM(est),0) cost,COUNT(*) n FROM jobs WHERE provider IN ('live','fish') AND status NOT IN ('queued','cancelled') GROUP BY project)
                    SELECT j.* FROM jobs j LEFT JOIN project_budget b ON j.project=b.project LEFT JOIN spent s ON s.project=j.project
                    WHERE j.status='queued' AND j.provider IN (%s) AND (j.provider NOT IN ('live','fish') OR (b.project IS NOT NULL AND COALESCE(s.cost,0)+j.est<=b.budget+0.00000001 AND COALESCE(s.n,0)<b.cloud_limit))"""%(','.join('?' for _ in allowed))
                    # One starvation-prevention slot every four successful claims, for jobs waiting >120s.
                    if self.paused:
                        base += ' AND j.id IN (SELECT value FROM json_each(?))'
                        allowed.append(dump(list(self.requested_jobs)))
                    r=None
                    if self.claims%4==3:r=c.execute(base+' AND j.created<=? ORDER BY j.created,j.id LIMIT 1',allowed+[now-120]).fetchone()
                    if not r:r=c.execute(base+' ORDER BY j.priority DESC,j.created,j.id LIMIT 1',allowed).fetchone()
                    if not r:break
                    c.execute("UPDATE jobs SET status='running',updated=?,started=?,dispatch_ms=? WHERE id=?",(now,now,(time.monotonic()-start)*1000,r['id']));counts[r['provider']]+=1;local+=r['provider'] in sched.LOCAL;self.claims+=1;claimed.append(self.row(r))
            # Commit the whole claim set before workers start. No network under the DB transaction.
            for r in claimed:
                self.active[r['id']]=r['provider']
                try:
                    self.pool.submit(self.work,r)
                    self.requested_jobs.discard(r['id'])
                except RuntimeError:
                    self.active.pop(r['id'],None)
                    with self.conn() as c:c.execute("UPDATE jobs SET status='queued',started=NULL,updated=? WHERE id=? AND status='running'",(time.time(),r['id']))
    def work(self,r):
        jid=r['id'];p=r['provider'];s=r['snapshot'];attempted=False;key=None
        try:
            # No paid request can be served from, or written to, the local reuse cache.
            key=sched.cache_key(s)
            if key:
                with self.conn() as c:hit=c.execute("SELECT id,blob,qc,meta FROM jobs WHERE project=? AND cache_key=? AND status='done' AND cache_hit=0 ORDER BY finished DESC LIMIT 1",(r['project'],key)).fetchone()
                if hit:
                    try:
                        if self.blobs.path(hit['blob']).stat().st_size>audio.MAX_AUDIO:raise ValueError('oversized cache')
                        data=self.blobs.read(hit['blob']);q=load(hit['qc']);meta=load(hit['meta'])
                        import hashlib
                        if hashlib.sha256(data).hexdigest()!=hit['blob'] or not q or q.get('verdict')!='technical_pass':raise ValueError('invalid cache')
                    except (OSError,ValueError,TypeError,AttributeError):hit=None
                if hit:
                    meta={**meta,'cache_hit':True,'reused_from':hit['id'],'elapsed_seconds':0,'rtf':None}
                    with self.conn() as c:c.execute("UPDATE jobs SET status='done',blob=?,qc=?,meta=?,cache_key=?,cache_hit=1,updated=?,finished=? WHERE id=? AND status='running'",(hit['blob'],dump(q),dump(meta),key,time.time(),time.time(),jid))
                    return
            log.info("job_started provider=%s job=%s",p,__import__("hashlib").sha256(jid.encode()).hexdigest()[:12])
            attempted=True;data,meta=self.runner(s);wav=audio.convert(data);blob=self.blobs.put(wav);transcript=meta.get('transcript')
            if p!='fixture' and s.get('asset_type')=='dialogue' and transcript is None:
                transcript,why=asr.transcribe(self.blobs.path(blob));meta['asr']=why or 'whisper.cpp'
            q=audio.qc(wav,s['text'] if s.get('asset_type')=='dialogue' else '',transcript)
            if meta.get('fixture'):q['flags'].append('测试信号，不是人声');q['verdict']='review'
            if p=='live' and not meta.get('usage_confirmed'):q['flags'].append('会话最终用量未确认');q['verdict']='review'
            q['retry_hint']=('先试听并核对原文；强化逐字朗读约束' if q.get('cer') else '先检查参考音频、引擎输出或裁剪设置' if q['flags'] else '没有发现技术问题；人工判断音色与表演')
            meta['rtf']=round(meta.get('elapsed_seconds',0)/max(q['duration'],.001),3)
            # Reference file may change during inference. Never cache that result under an old hash.
            if key and (q['verdict']!='technical_pass' or key!=sched.cache_key(s)):key=None
            with self.conn() as c:
                c.execute("UPDATE jobs SET status='done',blob=?,qc=?,meta=?,cache_key=?,updated=?,finished=? WHERE id=? AND status='running'",(blob,dump(q),dump(meta),key,time.time(),time.time(),jid));sched.record_success(c,p)
        except Exception as e:
            log.warning("job_error provider=%s job=%s type=%s",p,__import__("hashlib").sha256(jid.encode()).hexdigest()[:12],type(e).__name__)
            known=isinstance(e,providers.Failure);uncertain=(known and e.uncertain) or (attempted and p in providers.CLOUD and not known)
            message=str(e) if known or isinstance(e,ValueError) else '生成或音频处理失败；检查服务和磁盘'
            with self.conn() as c:
                if known and e.rate_limited:sched.record_rate_limit(c,p,e.retry_after)
                c.execute("UPDATE jobs SET status=?,error=?,updated=?,finished=? WHERE id=? AND status='running'",('uncertain' if uncertain else 'failed',message[:400],time.time(),time.time(),jid))
        finally:
            with self.lock:self.active.pop(jid,None)
            self.wake.set()
    def loop(self):
        while not self.stop.is_set():
            self.wake.wait(1.0);self.wake.clear()
            if self.stop.is_set():break
            try:self.dispatch()
            except (sqlite3.Error,RuntimeError) as exc:log.error("dispatch_error type=%s",type(exc).__name__);self.stop.wait(.5)
    def shutdown(self):
        if self.closed:return
        self.closed=True;self.paused=True;self.stop.set();self.wake.set()
        if self.thread:self.thread.join()
        # Retain the process lock until all running workers actually finish.
        self.pool.shutdown(wait=True,cancel_futures=False);self.process_lock.close()
