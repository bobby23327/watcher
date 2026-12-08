"""Non-blocking, process-wide access to a Voicebench data directory."""

import errno
import os
from pathlib import Path
from typing import BinaryIO

if os.name == 'nt':
    import msvcrt
else:
    import fcntl


class DataDirectoryBusyError(RuntimeError):
    pass


def acquire_data_lock(root: Path) -> BinaryIO:
    """Keep the returned handle open for as long as exclusive access is needed."""
    lock = (root / 'scheduler.lock').open('a+b')
    try:
        if os.name == 'nt':
            lock.seek(0)
            msvcrt.locking(lock.fileno(), msvcrt.LK_NBLCK, 1)
        else:
            fcntl.flock(lock, fcntl.LOCK_EX | fcntl.LOCK_NB)
    except OSError as exc:
        lock.close()
        if exc.errno in (errno.EACCES, errno.EAGAIN):
            raise DataDirectoryBusyError('该数据目录已被另一个 Voicebench 实例占用') from exc
        raise
    return lock
