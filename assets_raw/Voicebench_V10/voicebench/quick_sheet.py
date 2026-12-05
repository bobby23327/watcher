"""Read Watcher's bilingual cue sheet for the Windows recording tool."""

import csv
import hashlib
import io
import re
from collections import defaultdict
from pathlib import PurePosixPath

LANGUAGES = ('en', 'zh-CN')
COLUMNS = {'text_key', 'cue_idx', 'cast_batch', 'speaker_zh', 'en_script_directed',
           'zh_cn_script', 'target_wav_en', 'target_wav_zh'}
IDENTIFIER = re.compile(r'[a-zA-Z0-9][a-zA-Z0-9_.-]{0,119}')
DIRECTOR_MARK = re.compile(r'\[([^\[\]]+)\]|_([^_\n]+)_')


def english_script(source):
    notes, emphasis = [], []

    def remove_mark(match):
        note, stress = match.groups()
        if note is not None:
            notes.append(note)
            return ''
        emphasis.append(stress)
        return stress

    spoken = re.sub(r'[ \t]{2,}', ' ', DIRECTOR_MARK.sub(remove_mark, source)).strip()
    if any(char in spoken for char in '[]_'):
        raise ValueError('英文表演标记未配对')
    direction = []
    if notes:
        direction.append('演法：' + '；'.join(notes))
    if emphasis:
        direction.append('重读：' + '、'.join(emphasis))
    return spoken, direction


def make_cue(row, locale):
    key = row['text_key']
    cast = row['cast_batch']
    index = int(row['cue_idx'])
    english = locale == 'en'
    text, notes = english_script(row['en_script_directed']) if english else (row['zh_cn_script'], [])
    target = row['target_wav_en' if english else 'target_wav_zh']
    stem = PurePosixPath(target).stem
    if not all(IDENTIFIER.fullmatch(value) for value in (key, cast, stem)) or index < 1:
        raise ValueError('台词键、演员批次、Cue 序号或 WAV 文件名无效')
    if not 0 < len(text) <= 5000 or not target.lower().endswith('.wav'):
        raise ValueError('台词为空、过长或缺少目标 WAV')
    avoid = row.get('avoid_notes_zh')
    # Keep the source-based filename so earlier WAVs remain discoverable.
    source_notes = '\n'.join(filter(None, [*notes, row.get('delivery_notes_zh'), '避免：' + avoid if avoid else '']))
    revision = hashlib.sha256((text + '\0' + source_notes).encode()).hexdigest()[:10]
    return dict(id=f'{locale}/{key}', locale=locale, cast=cast, speaker=row['speaker_zh'] or cast,
                key=key, priority=row.get('priority', ''), scene=row.get('act', ''),
                transmission=row.get('transmission_id', ''), index=index, text=text,
                target=target, file=f'{locale}/wav_{stem}/{index:03d}-{key}-{revision}.wav')


def add_context(cues):
    groups = defaultdict(list)
    for cue in cues:
        cue['context'] = ''
        if cue['transmission']:
            groups[cue['locale'], cue['transmission']].append(cue)
    for group in groups.values():
        group.sort(key=lambda cue: cue['index'])
        for count, cue in enumerate(group):
            context = []
            if count > 0:
                previous = group[count - 1]
                context.append(f"上一句 ({previous['speaker']})：{previous['text']}")
            if count + 1 < len(group):
                after = group[count + 1]
                context.append(f"下一句 ({after['speaker']})：{after['text']}")
            cue['context'] = '\n'.join(context)


def read(data):
    reader = csv.DictReader(io.StringIO(data.decode('utf-8-sig'), newline=''), strict=True)
    fields = [field.strip().lower() for field in reader.fieldnames or ()]
    if len(set(fields)) != len(fields):
        raise ValueError('配音表包含重复列名')
    missing = COLUMNS.difference(fields)
    if missing:
        raise ValueError('配音表缺少列：' + '、'.join(sorted(missing)))
    reader.fieldnames = fields
    cues = {}
    for row in reader:
        try:
            if None in row or None in row.values():
                raise ValueError('字段数量与表头不同')
            values = {key: value.strip() for key, value in row.items()}
            for locale in LANGUAGES:
                cue = make_cue(values, locale)
                if cue['id'].casefold() in cues:
                    raise ValueError('台词键重复：' + cue['key'])
                cues[cue['id'].casefold()] = cue
        except ValueError as error:
            raise ValueError(f'CSV 第 {reader.line_num} 行：{error}') from error
    if not cues:
        raise ValueError('配音表没有台词')
    add_context(cues.values())
    return {cue['id']: cue for cue in cues.values()}
