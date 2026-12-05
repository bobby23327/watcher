"""Optional offline whisper.cpp ASR. Explicit local environment config, no cloud upload."""
import os, shutil, subprocess, tempfile
from pathlib import Path

def transcribe(path):
    binary=os.environ.get('VB_WHISPER_BIN','').strip();model=os.environ.get('VB_WHISPER_MODEL','').strip()
    if not binary or not model:return None,'未配置本地 whisper.cpp'
    bin_path=shutil.which(binary) or (binary if Path(binary).is_file() else None)
    if not bin_path or not Path(model).expanduser().is_file():return None,'whisper.cpp 或模型文件不可用'
    try:
        with tempfile.TemporaryDirectory() as tmp:
            prefix=str(Path(tmp)/'transcript');run=subprocess.run([bin_path,'-m',str(Path(model).expanduser()),'-f',str(path),'-l','auto','-otxt','-of',prefix,'-nt'],stdout=subprocess.DEVNULL,stderr=subprocess.DEVNULL,timeout=90)
            txt=Path(prefix+'.txt')
            if run.returncode or not txt.is_file() or txt.stat().st_size>100000:return None,'本地 ASR 执行失败'
            return txt.read_text(encoding='utf-8').strip(),None
    except (OSError,subprocess.TimeoutExpired,UnicodeError):return None,'本地 ASR 失败或超时'
