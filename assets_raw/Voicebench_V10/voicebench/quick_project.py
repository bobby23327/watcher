"""File-backed recording project and immediate GPT-Live batches."""

from concurrent.futures import ThreadPoolExecutor
from contextlib import contextmanager
from pathlib import Path
from tempfile import NamedTemporaryFile
from threading import Event, Lock, Thread
import json
import os
import time

from . import audio, credentials, providers, quick_sheet

DEFAULT_VOICE = 'marin'
DEFAULT_MODEL = providers.LIVE_MODELS[0]
MAX_NOTES = 4000


@contextmanager
def stage_file(path, data):
    path.parent.mkdir(parents=True, exist_ok=True)
    file = NamedTemporaryFile(dir=path.parent, delete=False)
    temporary = Path(file.name)
    try:
        with file:
            file.write(data)
        yield temporary
    finally:
        temporary.unlink(missing_ok=True)


def write_file(path, data):
    with stage_file(path, data) as temporary:
        os.replace(temporary, path)


def notes(value):
    if not isinstance(value, str) or len(value) > MAX_NOTES:
        raise ValueError(f'导演文字最多 {MAX_NOTES} 字符')
    return value.strip()


def load_settings(path):
    settings = dict(model=DEFAULT_MODEL, characters={}, guidance='', cues={})
    if path.exists():
        settings.update(json.loads(path.read_text(encoding='utf-8')))
    for cast, voice in settings.pop('voices', {}).items():
        settings['characters'].setdefault(cast, {}).setdefault('voice', voice)
    settings['cues'] = {key: {'context': value['context']} for key, value in settings['cues'].items()
                        if 'context' in value}
    return settings


def snapshot(cue, settings):
    custom = settings['cues'].get(cue['id'], {})
    character = settings['characters'].get(cue['cast'], {})
    direction = [settings['guidance']]
    if character.get('personality'):
        direction.append('角色性格与说话习惯（仅供表演参考，不要朗读）：\n' + character['personality'])
    context = custom.get('context', cue['context'])
    if context:
        direction.append('以下是情境参考。只用它理解语气与衔接，禁止朗读或复述其中的文字：\n' + context)
    return dict(text=cue['text'], direction='\n\n'.join(filter(None, direction)), asset_type='dialogue',
                voice_id=character.get('voice', DEFAULT_VOICE), config={'model': settings['model']})


class Project:
    def __init__(self, root, default_sheet):
        self.config = root / 'Config'
        self.output = root / 'Output'
        self.sheet_path = self.config / 'recording-sheet.csv'
        self.settings_path = self.config / 'voicebench.json'
        self.settings = load_settings(self.settings_path)
        for directory in (self.config, self.output):
            directory.mkdir(parents=True, exist_ok=True)
            ignore = directory / '.gdignore'
            if not ignore.exists():
                ignore.touch()
        sheet = self.sheet_path if self.sheet_path.exists() else default_sheet
        self.lock = Lock()
        self.stop = Event()
        self.key = credentials.get('OPENAI_API_KEY')
        self.jobs = {}
        self.batch = None
        self.closing = False
        self.set_sheet(quick_sheet.read(sheet.read_bytes()) if sheet.is_file() else {})

    def set_sheet(self, cues):
        self.cues = cues
        self.files = {}
        for cue in cues.values():
            path = self.output / cue['file']
            if path.is_file():
                self.files[cue['id']] = str(path.stat().st_mtime_ns)
        self.jobs.clear()

    def import_sheet(self, data):
        cues = quick_sheet.read(data)
        with self.lock:
            if self.batch:
                raise ValueError('请在本批生成结束后导入表格')
            write_file(self.sheet_path, data)
            self.set_sheet(cues)

    def state(self):
        with self.lock:
            return dict(cues=list(self.cues.values()), settings=self.settings, ready=bool(self.key),
                        models=providers.LIVE_MODELS, presets=providers.LIVE_VOICES,
                        default_voice=DEFAULT_VOICE, output=str(self.output))

    def results(self):
        with self.lock:
            return dict(files=self.files.copy(), jobs=self.jobs.copy(), active=self.batch is not None,
                        stopped=self.stop.is_set() and self.batch is None)

    def audio_path(self, cue_id):
        with self.lock:
            cue = self.cues.get(cue_id)
            if cue and cue_id in self.files:
                return self.output / cue['file']
        raise FileNotFoundError('这句还没有生成 WAV')

    def character_settings(self, characters, patch):
        cast = patch['cast']
        if not any(cue['cast'] == cast for cue in self.cues.values()):
            raise ValueError('演员批次不存在')
        card = dict(characters.get(cast, {}))
        if 'voice' in patch:
            providers.live_voice(patch['voice'])
            card['voice'] = patch['voice']
        if 'personality' in patch:
            card['personality'] = notes(patch['personality'])
        return {**characters, cast: card}

    def update(self, patch):
        with self.lock:
            settings = dict(self.settings)
            if 'model' in patch:
                if patch['model'] not in providers.LIVE_MODELS:
                    raise ValueError('请选择 GPT-Live 模型')
                settings['model'] = patch['model']
            if 'guidance' in patch:
                settings['guidance'] = notes(patch['guidance'])
            if 'cast' in patch:
                settings['characters'] = self.character_settings(settings['characters'], patch)
            if 'cue' in patch:
                cue_id = patch['cue']
                if cue_id not in self.cues:
                    raise ValueError('台词不存在')
                overrides = dict(settings['cues'])
                if 'context' in patch:
                    overrides[cue_id] = {'context': notes(patch['context'])}
                else:
                    overrides.pop(cue_id, None)
                settings['cues'] = overrides
            write_file(self.settings_path, json.dumps(settings, ensure_ascii=False, indent=2).encode('utf-8'))
            self.settings = settings

    def start(self, ids, key):
        with self.lock:
            if self.closing:
                raise ValueError('录音台正在关闭')
            if self.batch:
                raise ValueError('正在生成这一批台词')
            if not isinstance(ids, list) or not ids or any(not isinstance(i, str) or i not in self.cues for i in ids):
                raise ValueError('请选择要生成的台词')
            if key:
                if not credentials.valid(key):
                    raise ValueError('API Key 的格式无效')
                self.key = key
            if not self.key:
                raise ValueError('请在页面填写 OpenAI API Key')
            work = [(self.cues[i], snapshot(self.cues[i], self.settings)) for i in dict.fromkeys(ids)]
            self.jobs = {cue['id']: {'status': 'queued'} for cue, _ in work}
            self.stop.clear()
            self.batch = Thread(target=self.record_batch, args=(work, self.key), daemon=True)
            self.batch.start()

    def stop_batch(self):
        with self.lock:
            if self.batch:
                self.stop.set()

    def shutdown(self):
        with self.lock:
            self.closing = True
            self.stop.set()
            batch = self.batch
        if batch is not None:
            batch.join()

    def record_batch(self, work, key):
        try:
            with ThreadPoolExecutor(max_workers=providers.LIMITS['live']) as pool:
                tasks = (pool.submit(self.record, cue, spec, key) for cue, spec in work)
                for task in list(tasks):
                    task.result()
        finally:
            with self.lock:
                self.jobs = {cue_id: job for cue_id, job in self.jobs.items() if job['status'] in ('done', 'error')}
                self.batch = None

    def record(self, cue, spec, key):
        cue_id = cue['id']
        with self.lock:
            if self.stop.is_set():
                return
            self.jobs[cue_id] = {'status': 'running'}
        try:
            data, _ = providers.live(spec, key)
            audio.wav_pcm(data)
            path = self.output / cue['file']
            with stage_file(path, data) as temporary, self.lock:
                if self.stop.is_set():
                    return
                os.replace(temporary, path)
                self.files[cue_id] = str(time.time_ns())
                self.jobs[cue_id] = {'status': 'done'}
        except (providers.Failure, ValueError, OSError) as error:
            with self.lock:
                self.stop.set()
                self.jobs[cue_id] = {'status': 'error', 'message': str(error)}
