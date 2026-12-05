"""Offline disaster recovery. No provider calls, no automatic task dispatch."""
import argparse, contextlib, json, os, shutil, sqlite3, sys, tempfile, time
from pathlib import Path
from .data_lock import DataDirectoryBusyError, acquire_data_lock
from .storage import HEX, SCHEMA_VERSION, backup_db, quick_check, sha_file, sync_dir

DEFAULT=Path.home()/'.voicebench-v07'
@contextlib.contextmanager
def locked_root(root):
    root=Path(root).expanduser().resolve()
    if not (root/'voicebench.sqlite3').is_file():raise ValueError('数据目录没有 Voicebench 数据库')
    try:
        lock = acquire_data_lock(root)
    except DataDirectoryBusyError as exc:
        raise ValueError('数据目录正被使用，请停止服务或等待其他运维操作完成') from exc
    with lock:
        yield root

def files_in(root):
    for folder,ext in [('audio','.wav'),('checkpoints','.voicepack')]:
        base=root/folder
        if not base.exists():continue
        if base.is_symlink() or not base.is_dir():raise ValueError('非法媒体目录')
        for p in sorted(base.iterdir()):
            if p.name.startswith('.upload-'):continue
            if p.is_symlink() or not p.is_file() or p.suffix!=ext or not HEX.fullmatch(p.stem):
                # Staging files from interrupted atomic writes aren't referenced; do not include them.
                if p.is_file() and not p.is_symlink() and folder=='audio' and p.name.startswith('tmp'):continue
                raise ValueError('媒体目录有不识别的文件：'+folder)
            yield p,folder+'/'+p.name

def db_references(db,root,verify=True):
    with contextlib.closing(sqlite3.connect(db)) as c:
        quick_check(c);version=c.execute('PRAGMA user_version').fetchone()[0]
        if version not in (0,SCHEMA_VERSION):raise ValueError('数据库版本不受支持')
        tables={r[0] for r in c.execute("SELECT name FROM sqlite_master WHERE type='table'")}
        if 'jobs' not in tables:raise ValueError('不是 Voicebench 数据库')
        checks=[('audio','.wav',r[0],None) for r in c.execute('SELECT DISTINCT blob FROM jobs WHERE blob IS NOT NULL')]
        if 'project_checkpoints' in tables:checks.extend(('checkpoints','.voicepack',r[0],r[1]) for r in c.execute('SELECT DISTINCT digest,size FROM project_checkpoints'))
        for folder,ext,digest,size in checks:
            if not isinstance(digest,str) or not HEX.fullmatch(digest):raise ValueError('数据库存在非法文件索引')
            p=root/folder/(digest+ext)
            if p.is_symlink() or not p.is_file() or (size is not None and p.stat().st_size!=size):raise ValueError('数据库引用的文件缺失或损坏：'+folder+'/'+digest[:12])
            if verify and sha_file(p)!=digest:raise ValueError('媒体哈希错误：'+folder+'/'+digest[:12])
        return {'schema':version,'jobs':c.execute('SELECT COUNT(*) FROM jobs').fetchone()[0],'references':len(checks)}

def safe_target(path,source=None):
    dest=Path(path).expanduser().resolve()
    if dest.exists() or dest.is_symlink():raise ValueError('目标目录已存在；不会覆盖')
    if source is not None and (dest==source or source in dest.parents):raise ValueError('目标不能位于源数据目录内')
    if not dest.parent.is_dir():raise ValueError('请先创建目标的上级目录')
    return dest

def copy_sync(src,dst):
    dst.parent.mkdir(parents=True,exist_ok=True)
    with open(src,'rb') as a,open(dst,'xb') as b:
        shutil.copyfileobj(a,b,1024**2);b.flush();os.fsync(b.fileno())
    os.chmod(dst,0o600)

def publish(stage,dest):
    if os.name == 'nt':
        # Windows rename atomically rejects an existing destination.
        os.rename(stage, dest)
        return
    # Reserve the final pathname; never overwrite an existing directory even if another process races.
    dest.mkdir(mode=0o700)
    # POSIX rename over our own empty placeholder, with all files already durable.
    try:os.replace(stage,dest)
    except BaseException:
        dest.rmdir();raise
    sync_dir(dest.parent)

def backup(root,dest):
    with locked_root(root) as root:
        dest=safe_target(dest,root);stage=Path(tempfile.mkdtemp(prefix='.voicebench-backup-',dir=dest.parent))
        try:
            db=stage/'voicebench.sqlite3'
            with contextlib.closing(sqlite3.connect(root/'voicebench.sqlite3')) as c:quick_check(c);backup_db(c,db)
            manifest=[]
            for p,rel in files_in(root):
                target=stage/rel;copy_sync(p,target);digest=sha_file(target)
                if digest!=p.stem:raise ValueError('媒体哈希不一致：'+rel)
                manifest.append({'path':rel,'sha256':digest,'size':target.stat().st_size})
            manifest.append({'path':db.name,'sha256':sha_file(db),'size':db.stat().st_size})
            info=db_references(db,stage,False)
            # SQLite read connections may create WAL/SHM. The backup DB contains all committed pages;
            # close connection, then hash final bytes and reject nonempty WAL.
            for suffix in ('-wal','-shm'):
                p=Path(str(db)+suffix)
                if suffix=='-wal' and p.exists() and p.stat().st_size:raise ValueError('备份 WAL 尚未合并')
                p.unlink(missing_ok=True)
            manifest[-1].update(sha256=sha_file(db),size=db.stat().st_size)
            m={'format':'voicebench.disk-backup','version':1,'created':time.time(),'db':info,'files':manifest}
            with (stage/'backup.json').open('x',encoding='utf-8') as f:json.dump(m,f,ensure_ascii=False,indent=2);f.flush();os.fsync(f.fileno())
            for folder in ('audio','checkpoints'):
                if (stage/folder).exists():sync_dir(stage/folder)
            sync_dir(stage);verify(stage);publish(stage,dest);return m
        finally:
            if stage.exists():shutil.rmtree(stage)

def verify(root):
    root=Path(root).expanduser().resolve();p=root/'backup.json'
    if p.is_symlink() or not p.is_file() or p.stat().st_size>32*1024**2:raise ValueError('备份清单缺失或无效')
    m=json.loads(p.read_text(encoding='utf-8'))
    if m.get('format')!='voicebench.disk-backup' or m.get('version')!=1 or not isinstance(m.get('files'),list):raise ValueError('不支持的备份格式')
    seen=set();total=0
    for x in m['files']:
        name=x['path'];rel=Path(name)
        if name!='voicebench.sqlite3':
            if len(rel.parts)!=2 or rel.parts[0] not in ('audio','checkpoints') or not HEX.fullmatch(rel.stem) or rel.suffix!=('.wav' if rel.parts[0]=='audio' else '.voicepack'):raise ValueError('非法备份路径')
        if name in seen or not HEX.fullmatch(x['sha256']):raise ValueError('备份清单重复或哈希无效')
        seen.add(name);f=root/rel
        if f.is_symlink() or f.parent.is_symlink() or not f.is_file() or f.stat().st_size!=x['size'] or sha_file(f)!=x['sha256']:raise ValueError('备份文件损坏：'+name)
        if name!='voicebench.sqlite3' and x['sha256']!=rel.stem:raise ValueError('媒体内容地址不匹配')
        total+=x['size']
    actual={'voicebench.sqlite3'}|{rel for _,rel in files_in(root)}
    if actual!=seen or 'voicebench.sqlite3' not in seen:raise ValueError('备份清单与文件不匹配')
    # Open the completed DB read-only, immutable; no WAL/SHM mutation of verified artifact.
    info=verify_database(root/'voicebench.sqlite3',root)
    return {'files':len(seen),'bytes':total,**info}

def verify_database(db,root):
    uri=db.resolve().as_uri()+'?mode=ro&immutable=1'
    with contextlib.closing(sqlite3.connect(uri,uri=True)) as c:
        quick_check(c);version=c.execute('PRAGMA user_version').fetchone()[0]
        if version not in (0,SCHEMA_VERSION):raise ValueError('数据库版本不受支持')
        tables={r[0] for r in c.execute("SELECT name FROM sqlite_master WHERE type='table'")}
        if 'jobs' not in tables:raise ValueError('不是 Voicebench 数据库')
        refs=[('audio','.wav',r[0],None) for r in c.execute('SELECT DISTINCT blob FROM jobs WHERE blob IS NOT NULL')]
        if 'project_checkpoints' in tables:refs.extend(('checkpoints','.voicepack',r[0],r[1]) for r in c.execute('SELECT DISTINCT digest,size FROM project_checkpoints'))
        for folder,ext,key,size in refs:
            if not isinstance(key,str) or not HEX.fullmatch(key):raise ValueError('非法数据库媒体索引')
            p=root/folder/(key+ext)
            if not p.is_file() or (size is not None and p.stat().st_size!=size):raise ValueError('数据库引用缺失或大小错误')
        return {'schema':version,'jobs':c.execute('SELECT COUNT(*) FROM jobs').fetchone()[0],'references':len(refs)}

def restore(src,dest):
    src=Path(src).expanduser().resolve();verify(src);dest=safe_target(dest,src);stage=Path(tempfile.mkdtemp(prefix='.voicebench-restore-',dir=dest.parent))
    try:
        m=json.loads((src/'backup.json').read_text(encoding='utf-8'))
        # Copy then verify again, so source changing during transfer cannot publish bad data.
        for x in m['files']:copy_sync(src/x['path'],stage/x['path'])
        copy_sync(src/'backup.json',stage/'backup.json');info=verify(stage);(stage/'backup.json').unlink()
        for folder in ('audio','checkpoints'):
            if (stage/folder).exists():sync_dir(stage/folder)
        sync_dir(stage);publish(stage,dest);return info
    finally:
        if stage.exists():shutil.rmtree(stage)

def doctor(root):
    with locked_root(root) as root:
        info=db_references(root/'voicebench.sqlite3',root)
        return {**info,'free_bytes':shutil.disk_usage(root).free,'ffmpeg':bool(shutil.which('ffmpeg')),'python':sys.version.split()[0]}

def main(argv=None):
    p=argparse.ArgumentParser(description='Voicebench 离线运维（不调用任何模型）');sub=p.add_subparsers(dest='command',required=True)
    for command in ('doctor','backup'):
        a=sub.add_parser(command);a.add_argument('--data',default=os.environ.get('VOICEBENCH_DATA',str(DEFAULT)))
        if command=='backup':a.add_argument('destination')
    a=sub.add_parser('verify');a.add_argument('backup');a=sub.add_parser('restore');a.add_argument('backup');a.add_argument('destination')
    x=p.parse_args(argv)
    try:
        r={'doctor':lambda:doctor(x.data),'backup':lambda:backup(x.data,x.destination),'verify':lambda:verify(x.backup),'restore':lambda:restore(x.backup,x.destination)}[x.command]()
        if x.command=='backup':r={'files':len(r['files']),'bytes':sum(f['size'] for f in r['files']),**r['db']}
        print(json.dumps(r,ensure_ascii=False,indent=2));return 0
    except (OSError,ValueError,RuntimeError,sqlite3.Error,KeyError,TypeError) as e:print('操作失败：'+str(e),file=sys.stderr);return 1
if __name__=='__main__':sys.exit(main())
