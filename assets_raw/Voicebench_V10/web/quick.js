'use strict';

const $ = id => document.getElementById(id);
const checked = new Set();
const statusLabel = {queued: '等待', running: '生成中', error: '失败', done: '已生成'};
let project, byId, focused = '', busy = false, updateTimer, saving = Promise.resolve();
let state = {jobs: {}, files: {}, active: false};

function escapeHtml(value) {
    const symbols = {'&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;'};
    return String(value ?? '').replace(/[&<>"']/g, character => symbols[character]);
}

async function request(path, values, mime = 'application/json') {
    const options = values === undefined ? {} : {
        method: 'POST', headers: {'Content-Type': mime},
        body: mime === 'application/json' ? JSON.stringify(values) : values,
    };
    const response = await fetch(`/api/${path}`, options);
    const data = await response.json();
    if (!response.ok) throw Error(data.error);
    return data;
}

function message(text = '', error = false) {
    $('feedback').textContent = text;
    $('feedback').classList.toggle('error', error);
    $('feedback').hidden = !text;
}

function options(items) {
    return items.map(([value, label]) => `<option value="${escapeHtml(value)}">${escapeHtml(label)}</option>`).join('');
}

function characterCard(cast, speaker) {
    const key = escapeHtml(cast), name = escapeHtml(speaker);
    const card = project.settings.characters[cast] || {};
    const voice = escapeHtml(card.voice || project.default_voice);
    return `<article class="character-card" id="character-${key}" data-cast="${key}">
      <div><h3>${name}</h3><span class="cue">角色 ID ${key}</span></div>
      <label class="field">GPT‑Live 音色 ID<input name="voice" value="${voice}" list="voice-presets" spellcheck="false" autocomplete="off"></label>
      <label class="field">性格与说话习惯<textarea name="personality" rows="3" maxlength="4000" placeholder="例如，沉着寡言，着急时语速会加快。">${escapeHtml(card.personality)}</textarea></label>
      <small class="card-status" role="status" hidden></small>
    </article>`;
}

function showCharacters(open, cast) {
    $('show-characters').setAttribute('aria-expanded', String(open));
    $('character-panel').hidden = !open;
    if (cast) $(`character-${cast}`).querySelector('[name=voice]').focus();
}

function syncCueVoice() {
    if (!focused) return;
    const card = project.settings.characters[byId.get(focused).cast];
    $('cue-voice').textContent = card?.voice || project.default_voice;
}

function filtered() {
    const locale = $('locale').value, cast = $('cast').value, query = $('search').value.trim().toLowerCase();
    return project.cues.filter(cue => cue.locale === locale && (!cast || cue.cast === cast) &&
        [cue.text, cue.key, cue.speaker, cue.transmission, cue.scene].join(' ').toLowerCase().includes(query));
}

function row(cue) {
    const id = escapeHtml(cue.id), status = state.jobs[cue.id]?.status || (state.files[cue.id] ? 'done' : '');
    const disabled = busy || state.active ? 'disabled' : '';
    const showPlay = state.files[cue.id] ? `<button data-play="${id}">试听</button>` : '';
    const regenerate = Boolean(state.files[cue.id]);
    return `<article class="row${focused === cue.id ? ' active' : ''}">
      <input type="checkbox" data-check="${id}" aria-label="选择 ${escapeHtml(cue.key)}" ${checked.has(cue.id) ? 'checked' : ''}>
      <button class="line-detail" data-focus="${id}" aria-pressed="${focused === cue.id}">
        <span class="cue">${escapeHtml([cue.priority, cue.speaker, cue.key].filter(Boolean).join(' · '))}</span>
        <span class="line-text">${escapeHtml(cue.text)}</span>
      </button>
      <div class="row-actions">
        <span class="row-status ${status}" title="${escapeHtml(state.jobs[cue.id]?.message)}">${statusLabel[status] || ''}</span>
        ${showPlay}<button data-record="${id}" ${disabled}>${regenerate ? '重生成' : '生成'}</button>
      </div>
    </article>`;
}

function renderList(visible = filtered()) {
    const count = visible.filter(cue => checked.has(cue.id)).length;
    $('rows').innerHTML = visible.length ? visible.map(row).join('') : '<p class="empty">没有匹配的台词。</p>';
    $('all').checked = visible.length > 0 && count === visible.length;
    $('all').indeterminate = count > 0 && count < visible.length;
    $('all').disabled = !visible.length;
    $('selection-count').textContent = `${visible.length} 句 · 已选 ${count} 句`;
    $('generate').disabled = !count || busy || state.active;
    $('generate').textContent = count ? `生成所选 (${count})` : '生成所选';
    $('stop').hidden = !state.active;
}

function renderTake() {
    if (!focused) return;
    const version = state.files[focused], job = state.jobs[focused];
    const player = $('player');
    const url = version ? `/api/wav?cue=${encodeURIComponent(focused)}&v=${version}` : '';
    if (url && player.getAttribute('src') !== url) player.src = url;
    if (!url && player.hasAttribute('src')) {
        player.removeAttribute('src');
        player.load();
    }
    $('take').hidden = !url;
    if (url) $('download').href = url + '&download=1';
    $('cue-status').textContent = job?.message || statusLabel[job?.status] || (version ? 'WAV 已保存' : '');
    $('cue-status').classList.toggle('error', job?.status === 'error');
    $('record-line').disabled = busy || state.active;
    $('record-line').textContent = version ? '重新生成本句' : '生成本句';
}

function focusCue(id) {
    const cue = byId.get(id);
    focused = cue ? id : '';
    $('director-form').hidden = !cue;
    $('director-empty').hidden = Boolean(cue);
    $('cue-key').textContent = cue?.key || '';
    if (!cue) return;
    $('speaker').textContent = cue.speaker;
    $('line').textContent = cue.text;
    syncCueVoice();
    $('context').value = project.settings.cues[id]?.context ?? cue.context;
    renderTake();
}

function filter() {
    const visible = filtered();
    if (!visible.some(cue => cue.id === focused)) focusCue(visible[0]?.id);
    renderList(visible);
}

function install(data) {
    project = data;
    byId = new Map(data.cues.map(cue => [cue.id, cue]));
    checked.clear();
    state = {jobs: {}, files: {}, active: false};
    const actors = new Map(data.cues.map(cue => [cue.cast, cue.speaker]));
    $('cast').innerHTML = options([['', '全部演员'], ...actors]);
    $('voice-presets').innerHTML = options(data.presets.map(voice => [voice, voice]));
    $('character-cards').innerHTML = actors.size ? Array.from(actors, ([id, name]) => characterCard(id, name)).join('') :
        '<p class="empty">导入配音表后，会为每个演员批次建立角色卡。</p>';
    $('model').innerHTML = options(data.models.map(model => [model, model]));
    $('model').value = data.settings.model;
    $('guidance').value = data.settings.guidance;
    $('key').placeholder = data.ready ? '本次运行已配置' : '粘贴一次，本次运行可用';
    $('sheet-count').textContent = data.cues.length ? `${data.cues.length / 2} 条 Cue · ${actors.size} 个演员批次` : '导入 Watcher 配音表开始生成。';
    $('open-output').title = data.output;
    focusCue(filtered()[0]?.id);
    renderList();
}

function save(values, reportError = true) {
    saving = saving.catch(() => {}).then(() => request('settings', values));
    if (reportError) saving.catch(error => message(error.message, true));
    return saving;
}

function saveCue(reset = false) {
    if (!focused) return;
    const update = reset ? {} : {context: $('context').value};
    if (Object.hasOwn(byId.get(focused), 'direction')) update.direction = '';
    project.settings.cues[focused] = update;
    save({cue: focused, ...update});
    if (reset) focusCue(focused);
}

function saveCharacter(input) {
    if (!['voice', 'personality'].includes(input.name)) return;
    const element = input.closest('[data-cast]');
    const {cast} = element.dataset;
    const status = element.querySelector('.card-status');
    const value = input.value.trim();
    const update = {[input.name]: value};
    const settings = project.settings;
    input.removeAttribute('aria-invalid');
    status.textContent = '保存中…';
    status.classList.remove('error');
    status.hidden = false;
    save({cast, ...update}, false).then(() => {
        settings.characters[cast] = {...settings.characters[cast], ...update};
        status.textContent = '已保存';
        syncCueVoice();
    }, error => {
        if (input.value.trim() === value) input.setAttribute('aria-invalid', 'true');
        status.classList.add('error');
        status.textContent = error.message;
    });
}

async function refresh() {
    clearTimeout(updateTimer);
    state = await request('results');
    renderList();
    renderTake();
    const jobs = Object.values(state.jobs);
    const failure = jobs.find(job => job.status === 'error');
    const saved = jobs.filter(job => job.status === 'done').length;
    if (failure) message(failure.message, true);
    else if (state.stopped) message(`已停止后续请求 · 已保存 ${saved} 句`);
    else if (state.active) message(`已生成 ${saved} / ${jobs.length} 句`);
    else if (jobs.length) message(`已生成 ${saved} 句 · WAV 已存到 Output`);
    if (state.active) updateTimer = setTimeout(() => refresh().catch(error => message(error.message, true)), 650);
}

async function clearLegacyDirections(ids) {
    // An open server can still have the previous backend loaded.
    for (const id of ids) {
        const saved = project.settings.cues[id] || {};
        if (!(saved.direction ?? byId.get(id).direction)) continue;
        const update = {...saved, direction: ''};
        await request('settings', {cue: id, ...update});
        project.settings.cues[id] = update;
    }
}

async function generate(ids) {
    if (!ids.length || busy || state.active) return;
    busy = true;
    renderList();
    renderTake();
    try {
        await saving;
        const invalid = ids.map(id => $(`character-${byId.get(id).cast}`).querySelector('[aria-invalid=true]')).find(Boolean);
        if (invalid) {
            showCharacters(true);
            invalid.focus();
            throw Error('请先修正所选台词的角色卡。');
        }
        await clearLegacyDirections(ids);
        const key = $('key').value.trim();
        await request('generate', {ids, key});
        $('key').value = '';
        $('key').placeholder = '本次运行已配置';
        message('已提交给 GPT‑Live');
        await refresh();
    } catch (error) {
        message(error.message, true);
        if (error.message.includes('API Key')) $('key').focus();
    } finally {
        busy = false;
        renderList();
        renderTake();
    }
}

function handleRow(event) {
    const {focus, play, record} = event.target.closest('button')?.dataset || {};
    if (record) return generate([record]);
    if (focus || play) {
        focusCue(focus || play);
        renderList();
        if (play) $('player').play().catch(error => message(error.message, true));
        if (matchMedia('(max-width: 650px)').matches) $('directive-anchor').scrollIntoView();
    }
}

async function importFile() {
    const file = $('import').files[0];
    if (!file) return;
    try {
        await saving;
        install(await request('import', file, 'text/csv'));
        message(`已导入 ${file.name}`);
        await refresh();
    } catch (error) {
        message(error.message, true);
    } finally {
        $('import').value = '';
    }
}

function bind() {
    for (const field of ['locale', 'cast']) $(field).onchange = filter;
    $('search').oninput = filter;
    $('all').onchange = () => {
        for (const cue of filtered()) $('all').checked ? checked.add(cue.id) : checked.delete(cue.id);
        renderList();
    };
    $('rows').onchange = event => {
        const {check} = event.target.dataset;
        if (check) event.target.checked ? checked.add(check) : checked.delete(check);
        renderList();
    };
    $('rows').onclick = handleRow;
    $('model').onchange = () => save({model: $('model').value});
    $('guidance').onchange = () => save({guidance: $('guidance').value});
    $('show-characters').onclick = () => showCharacters($('character-panel').hidden);
    $('edit-character').onclick = () => showCharacters(true, byId.get(focused).cast);
    $('character-cards').onchange = event => saveCharacter(event.target);
    $('context').onchange = () => saveCue();
    $('reset').onclick = () => saveCue(true);
    $('record-line').onclick = () => generate([focused]);
    $('generate').onclick = () => generate(filtered().filter(cue => checked.has(cue.id)).map(cue => cue.id));
    $('stop').onclick = () => request('stop', {}).catch(error => message(error.message, true));
    $('open-output').onclick = () => request('output', {}).catch(error => message(error.message, true));
    $('import').onchange = importFile;
}

request('project').then(data => {
    install(data);
    bind();
    return refresh();
}).catch(error => message(error.message, true));
