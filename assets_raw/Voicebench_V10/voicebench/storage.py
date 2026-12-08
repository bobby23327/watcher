"""Versioned SQLite migration and immutable complete project checkpoints."""
import hashlib, json, os, re, sqlite3, stat, tempfile, time, zipfile, shutil
from contextlib import closing
from pathlib import Path, PurePosixPath

SCHEMA_VERSION=10
MAX_PACK=1024**3
MAX_JSON=32*1024**2
MAX_FILE=256*1024**2
CHUNK=1024**2
HEX=re.compile(r'^[a-f0-9]{64}$')
TABLES=('assets','renditions','takes','audioFiles','voices','scenes','refs','dialogues','events','pools')
SECRET_NAMES={'apikey','accesstoken','authorization','password','secret','credential'}

class Conflict(ValueError):pass

def sync_dir(path):
    if os.name == 'nt':
        # Windows flushes the file handles before publication. Directory fsync is POSIX-only.
        return
    fd=os.open(path,os.O_RDONLY)
    try:os.fsync(fd)
    finally:os.close(fd)

def sha_file(path):
    h=hashlib.sha256()
    with open(path,'rb') as f:
        for b in iter(lambda:f.read(CHUNK),b''):h.update(b)
    return h.hexdigest()

def quick_check(c):
    if [r[0] for r in c.execute('PRAGMA quick_check')]!=['ok']:raise RuntimeError('SQLite 完整性检查失败；请保留原目录并从备份恢复')

def backup_db(c,path):
    with closing(sqlite3.connect(path)) as dest:
        c.backup(dest);quick_check(dest);dest.commit()
    with open(path,'r+b') as f:os.fsync(f.fileno())

def exec_ddl(c,script):
    # executescript commits pending transactions; execute complete statements instead.
    pending=''
    for line in script.splitlines(keepends=True):
        pending+=line
        # SQL here contains multiple statements on a single line; split at complete statements.
        while ';' in pending:
            end=pending.index(';')+1;sql=pending[:end]
            if not sqlite3.complete_statement(sql):break
            c.execute(sql);pending=pending[end:]
    if pending.strip():c.execute(pending)

BASE_DDL='''CREATE TABLE IF NOT EXISTS jobs(id TEXT PRIMARY KEY,project TEXT NOT NULL,rendition TEXT NOT NULL,provider TEXT NOT NULL,priority INTEGER NOT NULL,status TEXT NOT NULL,created REAL NOT NULL,updated REAL NOT NULL,snapshot TEXT NOT NULL,error TEXT,blob TEXT,qc TEXT,meta TEXT,parent TEXT,est REAL NOT NULL DEFAULT 0);
CREATE INDEX IF NOT EXISTS job_dispatch ON jobs(status,priority DESC,created);
CREATE INDEX IF NOT EXISTS job_project ON jobs(project,created DESC);
CREATE UNIQUE INDEX IF NOT EXISTS job_unique_active ON jobs(project,rendition) WHERE status IN ('queued','running');
CREATE TABLE IF NOT EXISTS project_backups(project TEXT PRIMARY KEY,updated REAL NOT NULL,body TEXT NOT NULL);'''
CHECKPOINT_DDL='''CREATE TABLE IF NOT EXISTS project_checkpoints(project TEXT NOT NULL,revision INTEGER NOT NULL,created REAL NOT NULL,digest TEXT NOT NULL,size INTEGER NOT NULL,name TEXT NOT NULL,assets INTEGER NOT NULL,takes INTEGER NOT NULL,media INTEGER NOT NULL,PRIMARY KEY(project,revision));
CREATE INDEX IF NOT EXISTS checkpoint_digest ON project_checkpoints(digest);
CREATE TABLE IF NOT EXISTS schema_history(version INTEGER PRIMARY KEY,applied REAL NOT NULL);'''

def migrate(c,root):
    from . import scheduling
    v=c.execute('PRAGMA user_version').fetchone()[0]
    if v>SCHEMA_VERSION:raise RuntimeError('数据库由更新版本创建，拒绝降级打开')
    if v not in (0,SCHEMA_VERSION):raise RuntimeError('未知数据库版本；请使用匹配版本')
    if v==SCHEMA_VERSION:return
    quick_check(c)
    # Existing databases get a consistent SQLite-only copy BEFORE changing schema.
    exists=c.execute("SELECT 1 FROM sqlite_master WHERE type='table' AND name='jobs'").fetchone()
    if exists:
        folder=Path(root)/'migration_backups';folder.mkdir(mode=0o700,exist_ok=True)
        fd,tmp=tempfile.mkstemp(prefix='pre-',suffix='.sqlite3',dir=folder);os.close(fd)
        try:
            backup_db(c,tmp);os.replace(tmp,folder/('pre-v10-'+str(time.time_ns())+'.sqlite3'));sync_dir(folder)
        finally:Path(tmp).unlink(missing_ok=True)
    c.execute('BEGIN IMMEDIATE')
    try:
        exec_ddl(c,BASE_DDL);scheduling.migrate(c);exec_ddl(c,CHECKPOINT_DDL)
        c.execute('INSERT INTO schema_history VALUES(?,?)',(SCHEMA_VERSION,time.time()))
        c.execute(f'PRAGMA user_version={SCHEMA_VERSION}');c.commit()
    except BaseException:c.rollback();raise

def project_id(value):
    if not isinstance(value,str) or not 1<=len(value)<=200 or any(ord(c)<32 for c in value):raise ValueError('无效项目 ID')
    return value

def no_secrets(x):
    todo=[x]
    while todo:
        v=todo.pop()
        if isinstance(v,dict):
            for k,b in v.items():
                if k.lower().replace('_','').replace('-','') in SECRET_NAMES:raise ValueError('项目包含敏感字段，请移除密钥后重试')
                todo.append(b)
        elif isinstance(v,list):todo.extend(v)

def safe_zip_name(n):
    p=PurePosixPath(n)
    return bool(n and not n.startswith('/') and '\\' not in n and '\x00' not in n and all(x not in ('','.','..') for x in n.split('/')) and ':' not in p.parts[0])

def validate_pack(path):
    """Only production VoicePack v1, STORE, exact manifest, streamed CRC validation."""
    try:
        if not 0<path.stat().st_size<=MAX_PACK:raise ValueError('配音包大小无效')
        with zipfile.ZipFile(path) as z:
            infos=z.infolist();files={i.filename:i for i in infos}
            if len(infos)!=len(files) or len(infos)>20000:raise ValueError('ZIP 重复文件或超出数量上限')
            total=0
            for i in infos:
                total+=i.file_size
                if not safe_zip_name(i.filename) or i.is_dir() or stat.S_ISLNK(i.external_attr>>16) or i.compress_type!=zipfile.ZIP_STORED or i.flag_bits&1 or i.file_size!=i.compress_size or i.file_size>(MAX_JSON if i.filename.endswith('.json') else MAX_FILE) or total>MAX_PACK:raise ValueError('不支持或不安全的 ZIP 条目')
            def read_json(n):
                if n not in files or files[n].file_size>MAX_JSON:raise ValueError('缺少有效 JSON：'+n)
                obj=json.loads(z.read(n),parse_constant=lambda _: (_ for _ in ()).throw(ValueError('JSON 非有限数值')))
                no_secrets(obj);return obj
            man=read_json('manifest.json');body=read_json('project.json')
            if man.get('format')!='voicebench.voicepack' or man.get('version')!=1 or man.get('kind')!='production' or man.get('project')!='project.json' or body.get('schema')!=2:raise ValueError('需要完整生产 VoicePack v1 / schema 2')
            pid=project_id(man.get('projectId'))
            if body.get('projectId')!=pid:raise ValueError('项目 ID 不一致')
            index={}
            for k in TABLES:
                rows=body.get(k)
                if not isinstance(rows,list) or len(rows)>(100000 if k in ('takes','audioFiles') else 20000):raise ValueError('无效数据表：'+k)
                m={}
                for row in rows:
                    i=project_id(row['id'])
                    if i in m:raise ValueError('重复 ID：'+k)
                    m[i]=row
                index[k]=m
            def ref(k,i):
                if i not in index[k]:raise ValueError('项目引用缺失：'+k)
            referenced=set()
            for a in index['assets'].values():
                if a.get('characterId'):ref('voices',a['characterId'])
                elif a.get('type') in ('dialogue','vocalization'):raise ValueError('人声资产缺少角色')
                if a.get('homeScene'):ref('scenes',a['homeScene'])
            for r in index['renditions'].values():
                ref('assets',r['assetId'])
                for ctx in r.get('context',[]):
                    if ctx.get('source')=='library':ref('refs',ctx['ref'])
                    else:
                        ref('renditions',ctx['ref'])
                        if ctx.get('source')=='take':
                            ref('takes',ctx['take'])
                            if index['takes'][ctx['take']]['renditionId']!=ctx['ref']:raise ValueError('候选引用不匹配')
            for t in index['takes'].values():
                ref('renditions',t['renditionId']);ref('audioFiles',t['audioFileId']);referenced.add(t['audioFileId'])
            for r in index['refs'].values():
                if r.get('kind')=='audio':ref('audioFiles',r['audioFileId']);referenced.add(r['audioFileId'])
            for v in index['voices'].values():
                if v.get('ref'):ref('refs',v['ref'])
            for d in index['dialogues'].values():
                if d.get('sceneId'):ref('scenes',d['sceneId'])
                for n in d['nodes']:
                    if n['type']=='play':ref('renditions',n['renditionId'])
            for p in index['pools'].values():
                for e in p['entries']:ref('renditions',e['renditionId'])
            for e in index['events'].values():ref({'rendition':'renditions','pool':'pools','dialogue':'dialogues'}[e['targetType']],e['targetId'])
            ids=set();paths=set();entries=man['audio']
            if not isinstance(entries,list):raise ValueError('无效音频索引')
            for e in entries:
                i=e['id'];p=e['path'];ref('audioFiles',i)
                if i in ids or p in paths or not p.startswith('audio/') or p not in files or index['audioFiles'][i].get('source')!={'packPath':p} or files[p].file_size!=e['size'] or files[p].CRC!=e['crc32'] or files[p].file_size<=0:raise ValueError('音频索引不一致')
                ids.add(i);paths.add(p)
                with z.open(p) as f:
                    while f.read(CHUNK):pass # zipfile verifies CRC on EOF
            if ids!=set(index['audioFiles']) or not referenced<=ids:raise ValueError('项目音频缺失')
            expected=paths|{'manifest.json','project.json'}
            if man.get('jobs'):
                if man['jobs']!='jobs.json':raise ValueError('任务索引无效')
                jobs=read_json('jobs.json');q=jobs.get('queue')
                if jobs.get('version')!=1 or not isinstance(q,list) or len(q)>10000:raise ValueError('模拟任务记录无效')
                seen=set()
                for job in q:
                    jid=project_id(job['id'])
                    if jid in seen or job['status'] not in ('queued','running','done','failed','cancelled'):raise ValueError('模拟任务记录无效')
                    seen.add(jid)
                expected.add('jobs.json')
            if expected!=set(files):raise ValueError('ZIP 含未声明文件')
            return dict(project=pid,name=str(body.get('name','未命名项目'))[:200],assets=len(index['assets']),takes=len(index['takes']),media=len(ids))
    except (zipfile.BadZipFile,KeyError,TypeError,AttributeError,UnicodeError,RecursionError,OverflowError) as e:raise ValueError('配音包格式或 CRC 损坏') from None

class Checkpoints:
    def __init__(self,queue):
        self.queue=queue;self.root=queue.root/'checkpoints';self.root.mkdir(mode=0o700,exist_ok=True)
        # A process-level queue lock already protects this directory.
        for f in self.root.glob('.upload-*'):f.unlink(missing_ok=True)
    def path(self,digest):
        if not isinstance(digest,str) or not HEX.fullmatch(digest):raise ValueError('无效检查点哈希')
        return self.root/(digest+'.voicepack')
    def list(self,project):
        project_id(project)
        with self.queue.conn() as c:
            rows=c.execute('SELECT * FROM project_checkpoints WHERE project=? ORDER BY revision DESC LIMIT 100',(project,)).fetchall()
        return {'head':rows[0]['revision'] if rows else 0,'items':[dict(r) for r in rows]}
    def projects(self):
        with self.queue.conn() as c:
            return [dict(r) for r in c.execute('SELECT a.* FROM project_checkpoints a JOIN (SELECT project,MAX(revision) rev FROM project_checkpoints GROUP BY project) b ON a.project=b.project AND a.revision=b.rev ORDER BY created DESC LIMIT 200')]
    def get(self,project,revision):
        project_id(project);revision=int(revision)
        with self.queue.conn() as c:r=c.execute('SELECT * FROM project_checkpoints WHERE project=? AND revision=?',(project,revision)).fetchone()
        if not r:raise FileNotFoundError('检查点不存在')
        p=self.path(r['digest'])
        if p.stat().st_size!=r['size']:raise ValueError('检查点大小不匹配')
        return p,dict(r)
    def receive(self,stream,n,project,expected):
        project_id(project);expected=int(expected)
        if not 0<n<=MAX_PACK or expected<0:raise ValueError('检查点大小或版本无效')
        # Fast fail stale writers; recheck under transaction after streaming/validation.
        if self.list(project)['head']!=expected:raise Conflict('检查点已更新，请刷新历史后重试')
        if shutil.disk_usage(self.root).free<n+64*1024**2:raise ValueError('可用磁盘空间不足')
        fd,tmp=tempfile.mkstemp(prefix='.upload-',dir=self.root);tmp=Path(tmp);h=hashlib.sha256()
        try:
            with os.fdopen(fd,'wb') as out:
                remain=n
                while remain:
                    b=stream.read(min(CHUNK,remain))
                    if not b:raise ValueError('上传未完成')
                    out.write(b);h.update(b);remain-=len(b)
                out.flush();os.fsync(out.fileno())
            meta=validate_pack(tmp)
            if meta['project']!=project:raise ValueError('上传项目不匹配')
            digest=h.hexdigest();target=self.path(digest)
            with self.queue.conn() as c:
                c.execute('BEGIN IMMEDIATE');head=c.execute('SELECT MAX(revision) FROM project_checkpoints WHERE project=?',(project,)).fetchone()[0] or 0
                if head!=expected:raise Conflict('另一个窗口已保存新版本，未覆盖')
                previous=c.execute('SELECT digest FROM project_checkpoints WHERE project=? AND revision=?',(project,head)).fetchone()
                if previous and previous[0]==digest and target.exists() and sha_file(target)==digest:return {'revision':head,'digest':digest,'unchanged':True}
                if not target.exists() or sha_file(target)!=digest:os.replace(tmp,target);sync_dir(self.root)
                created=time.time();c.execute('INSERT INTO project_checkpoints VALUES(?,?,?,?,?,?,?,?,?)',(project,head+1,created,digest,n,meta['name'],meta['assets'],meta['takes'],meta['media']))
            return {'revision':head+1,'digest':digest,'size':n,'created':created}
        finally:tmp.unlink(missing_ok=True)
