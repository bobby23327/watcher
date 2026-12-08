const recordingSheet = (() => {
    const required = [
        'seq', 'priority', 'act', 'transmission_id', 'cue_idx', 'text_key', 'cast_batch',
        'speaker_zh', 'speaker_en', 'channel_bus', 'zh_cn_script', 'en_script_directed',
        'en_subtitle', 'est_start_s', 'est_end_s', 'takes', 'delivery_notes_zh',
        'avoid_notes_zh', 'target_wav_zh', 'target_wav_en',
    ];
    const optional = ['time_window', 'trigger_event', 'interrupt_mode', 'replaces_old_id'];
    const priorities = Object.freeze({P0: 100, P1: 70, P2: 40});
    const languages = Object.freeze({en: '英文', 'zh-CN': '中文'});

    function matches(columns) {
        return columns.includes('en_script_directed') || columns.includes('zh_cn_script') ||
            ['text_key', 'transmission_id', 'cast_batch'].every(key => columns.includes(key));
    }

    function requiredValue(row, field) {
        const value = row[field];
        if (!value) throw Error(`缺少 ${field}`);
        return value;
    }

    function numberField(row, field, integer = false) {
        const value = Number(requiredValue(row, field));
        if (!Number.isFinite(value) || (integer ? !Number.isSafeInteger(value) || value < 1 : value < 0)) {
            throw Error(`${field} 不是有效的${integer ? '正整数' : '时间'}`);
        }
        return value;
    }

    function identifier(row, field, limit = 180) {
        const value = requiredValue(row, field);
        if (value.length > limit || !/^[a-zA-Z0-9_.-]+$/.test(value)) throw Error(`${field} 无效`);
        return value;
    }

    function readRow(row) {
        for (const field of ['text_key', 'transmission_id', 'cast_batch']) identifier(row, field);
        for (const field of ['act', 'speaker_zh', 'speaker_en', 'channel_bus']) requiredValue(row, field);
        for (const field of ['seq', 'cue_idx', 'takes']) row[field] = numberField(row, field, true);
        for (const field of ['est_start_s', 'est_end_s']) row[field] = numberField(row, field);
        if (row.est_end_s <= row.est_start_s) throw Error('Cue 的结束时间必须大于开始时间');
        if (!Object.hasOwn(priorities, row.priority)) throw Error('priority 必须为 P0、P1 或 P2');
        return row;
    }

    function parse({columns, rows}) {
        if (new Set(columns).size !== columns.length) throw Error('配音表有重复的列名');
        const missing = required.filter(key => !columns.includes(key));
        if (missing.length) throw Error('配音表缺少列：' + missing.join('、'));
        if (!rows.length) throw Error('配音表没有数据行');
        const fields = [...required, ...optional];
        const indexes = fields.map(key => columns.indexOf(key));
        const seen = {seq: new Set(), text_key: new Set(), cue: new Set()};
        return rows.map((cells, index) => {
            try {
                if (cells.length !== columns.length) throw Error('字段数量与表头不一致');
                const row = readRow(Object.fromEntries(fields.map((key, i) => [key, cells[indexes[i]]?.trim() || ''])));
                const identities = {seq: row.seq, text_key: row.text_key, cue: `${row.transmission_id} #${row.cue_idx}`};
                for (const [key, value] of Object.entries(identities)) {
                    if (seen[key].has(value)) throw Error(`重复的 ${key}：${value}`);
                    seen[key].add(value);
                }
                return row;
            } catch (error) {
                throw Error(`配音表第 ${index + 1} 条记录：${error.message}`, {cause: error});
            }
        }).sort((a, b) => a.seq - b.seq);
    }

    function englishScript(source) {
        const notes = [], emphasis = [];
        const text = source.replace(/\[([^\[\]]+)\]|_([^_\n]+)_/g, (_, note, stress) => {
            if (note !== undefined) {
                notes.push(note);
                return '';
            }
            emphasis.push(stress);
            return stress;
        }).trim().replace(/[ \t]{2,}/g, ' ');
        if (/[\[\]_]/.test(text)) throw Error('英文演出稿有未配对的导演标记');
        return {text, notes, emphasis};
    }

    function toCue(row, locale) {
        if (!Object.hasOwn(languages, locale)) throw Error('请选择配音语言');
        const english = locale === 'en';
        try {
            const script = english ? englishScript(row.en_script_directed) : {text: row.zh_cn_script, notes: [], emphasis: []};
            if (!script.text || script.text.length > 5000) throw Error('台词正文须为 1–5000 字符');
            requiredValue(row, english ? 'target_wav_en' : 'target_wav_zh');
            const direction = ['保留干声。无线电、磁带与环境效果由游戏处理。'];
            if (script.notes.length) direction.push('演法：' + script.notes.join('；'));
            if (script.emphasis.length) direction.push('重读：' + script.emphasis.join('、'));
            if (row.delivery_notes_zh) direction.push(row.delivery_notes_zh);
            if (row.avoid_notes_zh) direction.push('避免：' + row.avoid_notes_zh);
            return {
                id: `sheet_${locale}_${row.text_key}`,
                cast: `sheet_cast_${row.cast_batch}`,
                scene: `sheet_act_${encodeURIComponent(row.act)}`,
                text: script.text,
                direction: direction.join('\n'),
                cue: {locale, row},
            };
        } catch (error) {
            throw Error(`${row.text_key}：${error.message}`, {cause: error});
        }
    }

    return {languages, matches, parse, priorities, toCue};
})();

function showRecordingImport(rows) {
    const project = state;
    const casts = new Map(rows.map(row => [row.cast_batch, `${row.cast_batch} · ${row.speaker_zh}`]));
    const body = `<p>${rows.length} 条 Cue · ${casts.size} 个演员批次</p>` +
        field('生成语言', select('locale', Object.entries(recordingSheet.languages), 'en')) +
        field('导入范围', select('cast', [['', '全部演员'], ...casts], '')) +
        '<p class="hintline">台词按 Cue 导入。相同语种和台词键的素材保留现有编辑与候选。</p>';
    showModal('导入配音表', body, '导入并选中台词', data => {
        try {
            if (state !== project || packBusy || mediaBusy || storageConflict) throw Error('项目当前不可写，请恢复后重试');
            const items = rows.filter(row => !data.cast || row.cast_batch === data.cast)
                .map(row => recordingSheet.toCue(row, data.locale));
            applyRecordingImport(items);
        } catch (error) {
            toast('导入失败：' + error.message);
            return false;
        }
    });
}

function pendingRecordingCues(items) {
    return items.filter(item => {
        const existing = A(item.id), rendition = R(item.id);
        if (!existing && !rendition) return true;
        if (existing?.recordingCue?.locale !== item.cue.locale || rendition?.assetId !== existing.id) {
            throw Error(`台词键与现有资产冲突：${item.cue.row.text_key}`);
        }
        if (JSON.stringify(existing.recordingCue.row) !== JSON.stringify(item.cue.row)) {
            throw Error(`${item.cue.row.text_key} 的源表内容已变化，请在已有资产中核对并编辑`);
        }
        return false;
    });
}

function addRecordingCue(item) {
    const {row, locale} = item.cue;
    if (!lookup(state, 'voices', item.cast)) {
        state.voices.push({id: item.cast, name: row.speaker_zh, mark: row.speaker_zh[0],
            provider: 'sovits', voiceId: '', color: 'third', tone: '', ref: null});
    }
    if (!lookup(state, 'scenes', item.scene)) state.scenes.push({id: item.scene, name: row.act});
    const line = newLine({id: item.id, voice: item.cast, scene: item.scene, text: item.text,
        direction: item.direction, provider: role(item.cast).provider});
    addLegacy(state, line, {locale, title: row.text_key, tags: [row.transmission_id, row.cast_batch,
        row.priority, row.channel_bus], name: recordingSheet.languages[locale]});
    A(item.id).recordingCue = item.cue;
}

function applyRecordingImport(items) {
    if (!items.length) throw Error('没有符合所选演员批次的台词');
    const pending = pendingRecordingCues(items);
    if (pending.length > Math.min(MAX_ROWS - state.assets.length, MAX_ROWS - state.renditions.length)) {
        throw Error('剩余资产容量不足，请选择单个演员批次');
    }
    pending.forEach(addRecordingCue);
    checked.clear();
    items.forEach(item => checked.add(item.id));
    if (page === 'studio') studioFocusImport(items);
    else page = 'work';
    scene = typeFilter = filter = voiceFilter = 'all';
    search = '';
    selectedId = items[0].id;
    activeTake = null;
    pages.assets = Math.floor(state.renditions.indexOf(R(selectedId)) / pageSize);
    renderAll();
    toast(`已导入 ${pending.length} 条，选中 ${items.length} 条，可提交真实配音。`);
}

function recordingCueDetails(line) {
    const cue = A(line.assetId)?.recordingCue;
    if (!cue?.row) return '';
    const {row, locale} = cue;
    const target = locale === 'en' ? row.target_wav_en : row.target_wav_zh;
    return `<details id="recordingCueDetails" class="setting-card"><summary>配音表 · ${esc(row.cast_batch)} · Cue ${esc(String(row.cue_idx))}</summary>
        <p class="hintline">${esc(row.transmission_id)} · ${esc(row.priority)} · ${esc(String(row.est_start_s))}–${esc(String(row.est_end_s))} 秒 · 建议 ${esc(String(row.takes))} 版</p>
        <p class="hintline" style="overflow-wrap:anywhere">${esc(target)}</p></details>`;
}
