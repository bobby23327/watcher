"""V0.9 durable dispatch policy, migration and scheduler telemetry.
No provider is changed automatically; all monetary values are user estimates.
"""
import hashlib, json, math, time, os, stat
from pathlib import Path
from . import providers
from .storage import exec_ddl

LOCAL={'sovits','voxcpm'}
MAX_CAP=12
DEFAULT_GLOBAL=6
DEFAULT_LOCAL=1
CACHE_SCHEMA='voicebench-v09-local-reuse-1'

def migrate(c):
    cols={r[1] for r in c.execute('PRAGMA table_info(jobs)')}
    for name,kind in [('started','REAL'),('finished','REAL'),('cache_key','TEXT'),('cache_hit','INTEGER NOT NULL DEFAULT 0'),('dispatch_ms','REAL'),('request_hash','TEXT')]:
        if name not in cols:c.execute(f'ALTER TABLE jobs ADD COLUMN {name} {kind}')
    exec_ddl(c,'''
    CREATE TABLE IF NOT EXISTS scheduler_settings(id INTEGER PRIMARY KEY CHECK(id=1),global_cap INTEGER NOT NULL,local_cap INTEGER NOT NULL,adaptive INTEGER NOT NULL);
    CREATE TABLE IF NOT EXISTS provider_policy(provider TEXT PRIMARY KEY,cap INTEGER NOT NULL,effective INTEGER NOT NULL,cooldown REAL NOT NULL DEFAULT 0,streak INTEGER NOT NULL DEFAULT 0,rate_failures INTEGER NOT NULL DEFAULT 0);
    CREATE TABLE IF NOT EXISTS project_budget(project TEXT PRIMARY KEY,budget REAL NOT NULL,cloud_limit INTEGER NOT NULL);
    CREATE INDEX IF NOT EXISTS dispatch_provider ON jobs(status,provider,priority DESC,created,id);
    CREATE INDEX IF NOT EXISTS project_status_provider ON jobs(project,status,provider);
    CREATE INDEX IF NOT EXISTS job_finished ON jobs(project,finished);
    CREATE INDEX IF NOT EXISTS reusable_job ON jobs(project,cache_key,finished DESC) WHERE status='done' AND cache_key IS NOT NULL;
    ''')
    c.execute('INSERT OR IGNORE INTO scheduler_settings VALUES(1,?,?,1)',(DEFAULT_GLOBAL,DEFAULT_LOCAL))
    for p,n in providers.LIMITS.items():c.execute('INSERT OR IGNORE INTO provider_policy(provider,cap,effective) VALUES(?,?,?)',(p,n,n))
    # Preserve old reservations rather than making pre-upgrade jobs ineligible.
    c.execute("""INSERT OR IGNORE INTO project_budget SELECT project,COALESCE(SUM(est),0),COUNT(*) FROM jobs WHERE provider IN ('live','fish') AND status!='cancelled' GROUP BY project""")

def integer(v,lo,hi,label):
    if isinstance(v,bool) or not isinstance(v,int) or not lo<=v<=hi:raise ValueError(label+'越界')
    return v

def budget_values(budget,limit):
    if isinstance(budget,bool) or isinstance(limit,bool):raise ValueError('预算无效')
    b=float(budget);n=int(limit)
    if not math.isfinite(b) or not 0<=b<=100000 or not 0<=n<=20000 or float(limit)!=n:raise ValueError('预算或次数上限无效')
    return b,n

def settings(c):
    r=c.execute('SELECT * FROM scheduler_settings WHERE id=1').fetchone();p={x['provider']:dict(x) for x in c.execute('SELECT * FROM provider_policy')}
    return {'global_cap':r['global_cap'],'local_cap':r['local_cap'],'adaptive':bool(r['adaptive']),'providers':p}

def update_settings(c,d):
    global_cap=integer(d['global_cap'],1,MAX_CAP,'全局并发');local_cap=integer(d['local_cap'],1,global_cap,'本地 GPU 并发');adaptive=d['adaptive'];caps=d['caps']
    if not isinstance(adaptive,bool) or not isinstance(caps,dict) or set(caps)!=set(providers.LIMITS):raise ValueError('引擎配置不完整')
    caps={p:integer(n,0,MAX_CAP,'引擎并发') for p,n in caps.items()}
    old=settings(c);c.execute('UPDATE scheduler_settings SET global_cap=?,local_cap=?,adaptive=? WHERE id=1',(global_cap,local_cap,int(adaptive)))
    for p,n in caps.items():
        prev=old['providers'][p];effective=n if not adaptive or not old['adaptive'] or prev['cap']!=n else min(n,prev['effective'])
        c.execute('UPDATE provider_policy SET cap=?,effective=? WHERE provider=?',(n,effective,p))

def set_budget(c,project,budget,limit):
    if not isinstance(project,str) or not 1<=len(project)<=200:raise ValueError('无效项目 ID')
    b,n=budget_values(budget,limit);c.execute('INSERT INTO project_budget VALUES(?,?,?) ON CONFLICT(project) DO UPDATE SET budget=excluded.budget,cloud_limit=excluded.cloud_limit',(project,b,n))

def record_rate_limit(c,p,retry_after=None,now=None):
    now=time.time() if now is None else now;row=c.execute('SELECT * FROM provider_policy WHERE provider=?',(p,)).fetchone();adaptive=settings(c)['adaptive'];failures=min(5,row['rate_failures']+1);delay=min(300,15*2**failures)
    # Respect Retry-After up to a seven-day protection bound.
    if retry_after is not None and math.isfinite(retry_after):delay=max(delay,min(7*86400,max(0,retry_after)))
    effective=max(1,row['effective']//2) if adaptive and row['cap'] else row['effective']
    c.execute('UPDATE provider_policy SET effective=?,cooldown=?,streak=0,rate_failures=? WHERE provider=?',(effective,max(row['cooldown'],now+delay),failures,p))

def record_success(c,p,now=None):
    now=time.time() if now is None else now;r=c.execute('SELECT * FROM provider_policy WHERE provider=?',(p,)).fetchone()
    if r['cooldown']>now:return
    if not settings(c)['adaptive']:return
    streak=r['streak']+1;effective=r['effective'];failures=r['rate_failures']
    if streak>=5:effective=min(r['cap'],effective+1);streak=0;failures=max(0,failures-1)
    c.execute('UPDATE provider_policy SET effective=?,streak=?,rate_failures=? WHERE provider=?',(effective,streak,failures,p))

def cache_key(s):
    """Explicit reuse only. A revision tag is required; reference bytes participate.
    Can't prove an external server's hidden model state: users must change the tag.
    """
    if s.get('provider') not in LOCAL or not s.get('reuse') or not s.get('cache_revision'):return None
    obj={k:v for k,v in s.items() if k not in ('line_id','asset_id','cloud_confirmed','reuse')}
    if s['provider']=='sovits':
        try:
            path=Path(s['config']['ref_audio_path']).expanduser();h=hashlib.sha256();n=0
            # POSIX opens non-blocking to reject FIFOs; Windows needs binary mode for byte hashes.
            flags = os.O_RDONLY | getattr(os, 'O_NONBLOCK', 0) | getattr(os, 'O_BINARY', 0)
            if os.name == 'nt' and not path.is_file():return None
            fd=os.open(path,flags)
            with os.fdopen(fd,'rb') as f:
                info=os.fstat(f.fileno())
                if not stat.S_ISREG(info.st_mode) or info.st_size>64*1024*1024:return None
                while True:
                    b=f.read(1024*1024)
                    if not b:break
                    n+=len(b)
                    if n>64*1024*1024:return None
                    h.update(b)
            obj['reference_sha256']=h.hexdigest()
        except (OSError,KeyError,ValueError):return None
    return hashlib.sha256((CACHE_SCHEMA+json.dumps(obj,sort_keys=True,ensure_ascii=False,separators=(',',':'))).encode()).hexdigest()

def request_hash(s,priority,est,parent):
    return hashlib.sha256(json.dumps([s,priority,est,parent],sort_keys=True,ensure_ascii=False,separators=(',',':')).encode()).hexdigest()

def metrics(c,project,active):
    cfg=settings(c);now=time.time();rows={}
    for r in c.execute('SELECT provider,status,COUNT(*) n,COALESCE(SUM(est),0) est FROM jobs WHERE project=? GROUP BY provider,status',(project,)):
        rows.setdefault(r['provider'],{})[r['status']]={'n':r['n'],'est':r['est']}
    recent={r['provider']:dict(r) for r in c.execute('''SELECT provider,COUNT(*) attempts,SUM(status='done') done,SUM(cache_hit) hits,AVG(CASE WHEN status='done' AND cache_hit=0 THEN finished-started END) mean_seconds,AVG(CASE WHEN started IS NOT NULL THEN started-created END) wait_seconds, SUM(CASE WHEN status='done' AND cache_hit=0 AND json_valid(qc) THEN COALESCE(json_extract(qc,'$.duration'),0) ELSE 0 END) audio_seconds FROM jobs WHERE project=? AND finished>=? AND status IN ('done','failed','uncertain') GROUP BY provider''',(project,now-300))}
    budget=c.execute('SELECT * FROM project_budget WHERE project=?',(project,)).fetchone();b=dict(budget) if budget else None
    spent=queued=0.;count=queued_count=0
    for p,r in rows.items():
        if p not in providers.CLOUD:continue
        for st,x in r.items():
            if st=='cancelled':continue
            if st=='queued':queued+=x['est'];queued_count+=x['n']
            else:spent+=x['est'];count+=x['n']
    for p,r in cfg['providers'].items():
        r['running_global']=sum(x==p for x in active.values());r['cooldown_seconds']=max(0,math.ceil(r['cooldown']-now));r['counts']={k:v['n'] for k,v in rows.get(p,{}).items()};r['recent']=recent.get(p,{})
    return {'policy':cfg,'project_budget':b,'ledger':{'committed_estimate':round(spent,6),'queued_estimate':round(queued,6),'committed_attempts':count,'queued_attempts':queued_count,'remaining_estimate':round(max(0,b['budget']-spent),6) if b else None},'running_global':len(active),'running_local':sum(p in LOCAL for p in active.values()),'window_seconds':300}
