"""Local bounded diagnostics. Never log request bodies, URLs, keys or dialogue text."""
import logging, logging.handlers, os, shutil, sys, time
from . import credentials, storage
log=logging.getLogger('voicebench')
def configure(root):
    folder=root/'logs';folder.mkdir(mode=0o700,exist_ok=True)
    file=folder/'service.log'
    h=logging.handlers.RotatingFileHandler(file,maxBytes=2*1024**2,backupCount=3,encoding='utf-8');os.chmod(file,0o600)
    h.setFormatter(logging.Formatter('%(asctime)s %(levelname)s %(message)s'));log.setLevel(logging.INFO);log.propagate=False
    for old in list(log.handlers):log.removeHandler(old);old.close()
    log.addHandler(h)
    log.info('service_start schema=%s',storage.SCHEMA_VERSION)
def diagnostics(q):
    with q.conn() as c:
        version=c.execute('PRAGMA user_version').fetchone()[0];mode=c.execute('PRAGMA journal_mode').fetchone()[0];counts={r[0]:r[1] for r in c.execute('SELECT status,COUNT(*) FROM jobs GROUP BY status')};cp=c.execute('SELECT COUNT(*),COUNT(DISTINCT digest),COALESCE(SUM(size),0) FROM project_checkpoints').fetchone()
    space=shutil.disk_usage(q.root)
    return {'version':'0.10','schema':version,'journal':mode,'paused':q.paused,'jobs':counts,'checkpoints':cp[0],'distinct_archives':cp[1],'logical_checkpoint_bytes':cp[2],'disk_free':space.free,'disk_total':space.total,'database_bytes':q.db.stat().st_size,'ffmpeg':bool(shutil.which('ffmpeg')),'python':sys.version.split()[0],'credentials':credentials.status(),'storage_authority':'browser editor + disk checkpoints; real jobs and generated WAV on disk'}
