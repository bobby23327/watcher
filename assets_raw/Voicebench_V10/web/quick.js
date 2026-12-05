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
    const voice = project.settings.voices[cue.cast] || project.default_voice;
    const customVoice = !project.presets.includes(voice);
    $('voice').value = customVoice ? '_custom' : voice;
    $('custom-field').hidden = !customVoice;
    $('custom-voice').value = customVoice ? voice : '';
    const director = project.settings.cues[id] || {};
    for (const field of ['direction', 'context']) $(field).value = director[field] ?? cue[field];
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
    $('voice').innerHTML = options([...data.presets.map(voice => [voice, voice]), ['_custom', '自定义音色 ID']]);
    $('model').innerHTML = options(data.models.map(model => [model, model]));
    $('model').value = data.settings.model;
    $('guidance').value = data.settings.guidance;
    $('key').placeholder = data.ready ? '本次运行已配置' : '粘贴一次，本次运行可用';
    $('sheet-count').textContent = data.cues.length ? `${data.cues.length / 2} 条 Cue · ${actors.size} 个演员批次` : '导入 Watcher 配音表开始生成。';
    $('open-output').title = data.output;
    focusCue(filtered()[0]?.id);
    renderList();
}

function save(values) {
    saving = saving.catch(() => {}).then(() => request('settings', values));
    saving.catch(error => message(error.message, true));
}

function saveCue(reset = false) {
    if (!focused) return;
    const director = reset ? {} : {direction: $('direction').value, context: $('context').value};
    project.settings.cues[focused] = director;
    save({cue: focused, ...director});
    if (reset) focusCue(focused);
}

function saveVoice(voice) {
    const cast = byId.get(focused).cast;
    project.settings.voices[cast] = voice;
    save({cast, voice});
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

async function generate(ids) {
    if (!ids.length || busy || state.active) return;
    if (focused && $('voice').value === '_custom' && !$('custom-voice').value.trim() &&
        ids.some(id => byId.get(id).cast === byId.get(focused).cast)) {
        message('请填写自定义音色 ID，或选择 GPT‑Live 预设音色', true);
        $('custom-voice').focus();
        return;
    }
    busy = true;
    renderList();
    renderTake();
    try {
        await saving;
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
    $('voice').onchange = () => {
        $('custom-field').hidden = $('voice').value !== '_custom';
        if ($('custom-field').hidden) saveVoice($('voice').value);
        else $('custom-voice').focus();
    };
    $('custom-voice').onchange = () => saveVoice($('custom-voice').value.trim());
    for (const field of ['direction', 'context']) $(field).onchange = () => saveCue();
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
