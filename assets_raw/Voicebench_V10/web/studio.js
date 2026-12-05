const studio = {
    project: '', role: '', cast: '', locale: '', query: '', offset: 0,
    jobs: new Map(), options: null, submitting: false, refreshing: false, optionRequest: false,
};
const studioPageSize = 32;
const studioProviders = {live: 'OpenAI GPT-Live', fish: 'Fish Audio', sovits: 'GPT-SoVITS', voxcpm: '本地 Speech API'};
const studioCloud = provider => provider === 'live' || provider === 'fish';
const studioLocale = line => A(line.assetId)?.locale === 'en' ? 'en' : 'zh-CN';
const studioLanguage = locale => locale === 'en' ? '英文' : '中文';

function studioLines() {
    const query = studio.query.trim().toLowerCase();
    return state.renditions.filter(line => canGenerate(line) && line.text.trim() &&
        (!studio.cast || studio.cast === line.voice) && (!studio.locale || studioLocale(line) === studio.locale) &&
        (!query || [line.text, line.id, A(line.assetId).title, ...(A(line.assetId).tags || [])]
            .some(value => value.toLowerCase().includes(query))));
}

function studioFocusImport(items) {
    studioResetProject();
    const casts = new Set(items.map(item => item.cast));
    studio.cast = casts.size === 1 ? items[0].cast : '';
    studio.role = items[0].cast;
    studio.locale = items[0].cue.locale;
    studio.query = '';
    studio.offset = 0;
}

function studioResetProject() {
    if (studio.project === state.projectId) return;
    Object.assign(studio, {project: state.projectId, role: '', cast: '', locale: '', query: '', offset: 0, jobs: new Map()});
}

function studioRender() {
    studioResetProject();
    const casts = state.voices.map(v => [v.id, v.name]);
    $('#mainView').innerHTML = `<div class="studio-page">
        <header class="studio-heading"><div><h1>配音工作台</h1><p>${esc(state.name)}</p></div><div class="studio-heading-actions">
            ${b('高级工作区','page:work','','small')}${b('导入配音表','import','upload','primary small')}
        </div></header>
        <div class="studio-layout"><section class="studio-panel studio-script" aria-label="台词与录音">
            <div class="studio-filters"><input id="studioQuery" type="search" placeholder="搜索台词或通联 ID" aria-label="搜索台词或通联 ID" value="${esc(studio.query)}">
                ${select('cast',[['','全部角色'],...casts],studio.cast,'id="studioCast" aria-label="按角色筛选"')}
                ${select('locale',[['','全部语言'],['en','英文'],['zh-CN','中文']],studio.locale,'id="studioLocale" aria-label="按语言筛选"')}
            </div><div id="studioSelection" class="studio-selection"></div>
            <p id="studioPollError" class="studio-hint studio-warning" role="status" hidden></p><div id="studioLines"></div>
        </section><aside class="studio-panel studio-setup" id="studioSetup" aria-label="配音配置"></aside></div>
    </div>`;
    studioPaintSetup();
    studioPaintLines();
    void studioReadOptions();
}

function studioPaintSetup() {
    const host = $('#studioSetup');
    if (!host) return;
    if (!lookup(state,'voices',studio.role)) studio.role = studio.cast || current()?.voice || state.voices[0]?.id || '';
    if (!studio.role) {
        host.innerHTML = '<h2>配音配置</h2><p>导入配音表后可为角色选择音色。</p>';
        return;
    }
    const v = role(studio.role), provider = Object.hasOwn(studioProviders,v.provider) ? v.provider : 'live';
    host.innerHTML = `<h2>配音配置</h2><form id="studioProfile">
        ${field('角色',select('role',state.voices.map(x=>[x.id,x.name]),v.id,'id="studioRole"'))}
        ${field('引擎',select('provider',Object.entries(studioProviders),provider,'id="studioProvider"'))}
        <div id="studioFields"></div><button class="primary" type="submit">保存配置</button>
        <span id="studioProfileStatus" class="studio-hint" aria-live="polite"></span>
    </form>`;
    studioPaintFields();
}

function studioInput(label, name, value, placeholder = '', required = false) {
    return `<label class="studio-field">${label}<input name="${name}" value="${esc(value)}"
        placeholder="${esc(placeholder)}" ${required ? 'required' : ''}></label>`;
}

function studioCredentials(provider) {
    if (!studioCloud(provider)) return '';
    const name = provider === 'live' ? 'OPENAI_API_KEY' : 'FISH_API_KEY';
    const status = studio.options?.credentials?.[name];
    const configured = status === 'environment' || status === 'keychain_on_demand';
    return `<p class="studio-hint ${status && !configured ? 'studio-warning' : ''}">${configured ? 'API Key 已配置' :
        status ? `启动终端需要 ${name}` : '正在读取密钥状态'}</p>`;
}

function studioLiveFields(v, c) {
    const names = studio.options?.live_voices ?? [], models = studio.options?.live_models ?? ['gpt-live-1.1'];
    const custom = /^voice_[A-Za-z0-9_-]+$/.test(v.voiceId ?? '');
    return field('模型',select('model',models,c.model||models[0])) +
        field('音色',select('preset',[['','选择预设音色'],...names,['custom','自定义 Voice ID']],custom?'custom':names.includes(v.voiceId)?v.voiceId:'',
            'id="studioPreset" required')) +
        `<div id="studioCustomVoice" ${custom ? '' : 'hidden'}>${studioInput('自定义 Voice ID','customVoice',custom?v.voiceId:'','voice_…',custom)}</div>` +
        studioCredentials('live');
}

function studioPaintFields() {
    const p = $('#studioProvider').value, currentRole = role(studio.role);
    // Provider changes never carry a different provider's voice into the new profile.
    const v = currentRole.provider === p ? currentRole : {};
    const c = vbConfig(p,studio.role), endpoint = c.endpoint || (p==='voxcpm'?'http://127.0.0.1:8000/v1/audio/speech':probeEndpoint(p));
    let fields;
    if (p === 'live') fields = studioLiveFields(v,c);
    else if (p === 'fish') fields = studioInput('音色 reference_id','voice',v.voiceId,'Fish 音色 ID',true) + studioCredentials(p);
    else if (p === 'sovits') fields = studioInput('TTS 地址','endpoint',endpoint,'http://127.0.0.1:9880/tts',true) +
        studioInput('参考音频路径','reference',c.ref_audio_path,'本地 WAV 的绝对路径',true) +
        `<label class="studio-field">参考音频原文<textarea name="prompt" rows="2">${esc(c.prompt_text)}</textarea></label>` +
        field('参考音频语言',select('promptLang',['zh','en','ja','ko','yue','auto'],c.prompt_lang||'zh'));
    else fields = studioInput('TTS 地址','endpoint',endpoint,'http://127.0.0.1:8000/v1/audio/speech',true) +
        studioInput('模型','model',c.model,'服务端模型',true) + studioInput('音色','voice',v.voiceId,'服务端音色名称',true);
    $('#studioFields').innerHTML = fields;
    $('#studioProfileStatus').textContent = currentRole.provider === p && studioProfileReady(currentRole) ? '已配置' : '';
}

function studioProfileReady(v) {
    const p = v.provider;
    if (!Object.hasOwn(studioProviders,p)) return false;
    const c = vbConfig(p,v.id);
    if (p === 'live') return studio.options?.live_voices.includes(v.voiceId) || /^voice_[A-Za-z0-9_-]{1,122}$/.test(v.voiceId ?? '');
    if (p === 'fish') return !!v.voiceId?.trim() && !v.voiceId.startsWith('demo_');
    if (p === 'sovits') return !!c.endpoint && !!c.ref_audio_path;
    return !!v.voiceId?.trim() && !!c.endpoint && !!c.model;
}

function studioSaveProfile(data) {
    const v = lookup(state,'voices',data.role), p = data.provider;
    const c = {...vbConfig(p,v.id)};
    let voiceId;
    if (p === 'live') {
        voiceId = data.preset === 'custom' ? data.customVoice?.trim() : data.preset;
        if (data.preset === 'custom' && !/^voice_[A-Za-z0-9_-]{1,122}$/.test(voiceId)) {
            throw Error('请输入以 voice_ 开头的自定义音色 ID');
        }
        c.model = data.model;
    } else if (p === 'sovits') {
        Object.assign(c,{endpoint:data.endpoint.trim(),ref_audio_path:data.reference.trim(),prompt_text:data.prompt,prompt_lang:data.promptLang});
        voiceId = '';
    } else {
        voiceId = data.voice.trim();
        if (p === 'voxcpm') Object.assign(c,{endpoint:data.endpoint.trim(), model:data.model.trim()});
    }
    v.provider = p;
    v.voiceId = voiceId;
    vbSaveConfig(p,v.id,c);
    saveSoon();
    $('#studioProfileStatus').textContent = '已保存';
    studioPaintLines();
}

function studioSelected(lines = studioLines()) {
    return lines.filter(line => checked.has(line.id));
}

function studioPaintSelection(lines) {
    const selection = studioSelected(lines), cloud = selection.some(line => studioCloud(role(line.voice).provider));
    $('#studioSelection').innerHTML = `<label><input id="studioCheckAll" type="checkbox" ${lines.length&&selection.length===lines.length?'checked':''}> 选择当前筛选</label>
        <span class="studio-hint">已选 ${selection.length} / ${lines.length} 条</span>
        <button type="button" data-action="studioGenerate" class="primary" ${!selection.length||studio.submitting?'disabled':''}>
            ${studio.submitting?'正在提交…':cloud?'生成所选（含云端计费）':'生成所选'}</button>`;
    $('#studioCheckAll').indeterminate = selection.length>0 && selection.length<lines.length;
}

function studioPaintLines() {
    if (!$('#studioLines')) return;
    const lines = studioLines();
    studio.offset = Math.min(studio.offset,Math.max(0,Math.ceil(lines.length/studioPageSize)-1));
    const start = studio.offset*studioPageSize, visible = lines.slice(start,start+studioPageSize);
    studioPaintSelection(lines);
    $('#studioLines').innerHTML = visible.length ? `<div class="studio-table-scroll"><table class="studio-table"><thead><tr>
        <th scope="col"><span class="studio-sr">选择</span></th><th scope="col">台词</th><th scope="col">生成与试听</th>
        </tr></thead><tbody>${visible.map(studioRow).join('')}</tbody></table></div>` + (lines.length>studioPageSize ?
        `<div class="studio-pages"><button class="small" data-action="studioPrev" ${start?'':'disabled'}>上一页</button>
            <span>${start+1}–${start+visible.length} / ${lines.length}</span>
            <button class="small" data-action="studioNext" ${start+visible.length<lines.length?'':'disabled'}>下一页</button></div>` : '') :
        '<div class="studio-empty">没有匹配的台词。可导入配音表或调整筛选。</div>';
    void studioRefresh();
}

function studioRow(line) {
    const cue = A(line.assetId).recordingCue?.row;
    const detail = [role(line.voice).name, studioLanguage(studioLocale(line)), cue?.transmission_id, cue && `Cue ${cue.cue_idx}`].filter(Boolean).join(' · ');
    return `<tr><td><input type="checkbox" data-studio-check="${esc(line.id)}" aria-label="选择 ${esc(cue?.text_key||line.id)}" ${checked.has(line.id)?'checked':''}></td>
        <td><p>${esc(line.text)}</p><small>${esc(detail)}</small></td>
        <td data-studio-result="${esc(line.id)}">${studioResult(line)}</td></tr>`;
}

function studioResult(line) {
    const job = studio.jobs.get(line.id), v = role(line.voice);
    const active = job?.status === 'queued' || job?.status === 'running';
    const status = job && ({queued:'排队中',running:'生成中',done:'已生成',failed:'失败',uncertain:'结果未知',cancelled:'已取消'})[job.status];
    const button = active ? (job.status==='queued'?b('取消','studioCancel:'+job.id,'','small'):'') :
        b(studioCloud(v.provider)?'生成（计费）':'生成','studioOne:'+line.id,'','small');
    const result = job?.status === 'done' && job.blob ? studioAudio(line,job) : '';
    return `<div class="studio-result-status"><span>${esc(status || (line.takes.length?'有录音':'待生成'))}</span>${button}</div>` +
        (job?.error ? `<p class="studio-warning studio-hint">${esc(job.error)}</p>` : '') + result;
}

function studioAudio(line, job) {
    const url = '/api/v7/media/' + encodeURIComponent(job.blob);
    const stored = line.takes.some(t=>t.id==='vbjob_'+job.id);
    return `<audio controls preload="none" src="${url}" aria-label="试听生成录音"></audio><div class="studio-audio-actions">
        <a href="${url}" download="${esc(safeName(line.id))}.wav">下载 WAV</a>
        ${stored?'<span>已收入候选</span>':b('收入候选','studioApply:'+job.id,'','ghost small')}
    </div>`;
}

async function studioReadOptions() {
    if (studio.options || studio.optionRequest || !vbOrigin()) return;
    studio.optionRequest = true;
    try {
        studio.options = await (await v10API('generation-options')).json();
        if (page==='studio' && $('#studioProvider')?.value==='live') studioPaintFields();
    } catch (error) {
        toast('读取引擎配置失败：'+error.message);
    } finally {
        studio.optionRequest = false;
    }
}

async function studioRefresh() {
    if (page!=='studio' || !vbOrigin() || studio.refreshing) return;
    const project = state.projectId, nodes = $$('[data-studio-result]');
    if (!nodes.length) return;
    const params = new URLSearchParams({project});
    for (const node of nodes) params.append('rendition',node.dataset.studioResult);
    studio.refreshing = true;
    try {
        const reply = await (await v10API('latest-jobs?'+params)).json();
        if (project !== state.projectId || page!=='studio') return;
        $('#studioPollError').hidden = true;
        const updated = new Map(reply.jobs.map(job=>[job.rendition,job]));
        for (const node of nodes) {
            const id = node.dataset.studioResult, job = updated.get(id), old = studio.jobs.get(id);
            if (job) studio.jobs.set(id,job); else studio.jobs.delete(id);
            if (node.isConnected && JSON.stringify(job)!==JSON.stringify(old)) node.innerHTML = studioResult(R(id));
        }
    } catch (error) {
        const notice = $('#studioPollError');
        if (notice) { notice.textContent='读取任务进度失败：'+error.message; notice.hidden=false; }
    } finally {
        studio.refreshing = false;
    }
}

function studioItem(line) {
    const v = role(line.voice), provider = v.provider, cloud = studioCloud(provider), config = {...vbConfig(provider,v.id)};
    if (!studioProfileReady(v)) {
        studio.role = v.id;
        studioPaintSetup();
        $('#studioSetup')?.scrollIntoView({block:'nearest'});
        throw Error(`先保存 ${v.name} 的配音配置`);
    }
    const credential = studio.options?.credentials?.[provider==='live'?'OPENAI_API_KEY':'FISH_API_KEY'];
    if (cloud && credential!=='environment' && credential!=='keychain_on_demand') {
        throw Error('请在启动终端配置 '+(provider==='live'?'OPENAI_API_KEY':'FISH_API_KEY'));
    }
    if (provider==='sovits') config.text_lang=studioLocale(line)==='en'?'en':'zh';
    return {id:uid(),priority:vbPriority(line,'',50),estimate:cloud?(state.settings.rate||.05):0,snapshot:{
        line_id:line.id,asset_id:line.assetId,asset_type:A(line.assetId).type,voice:v.id,voice_id:v.voiceId||'',text:line.text,
        direction:compile(line),performance:[line.emotion,line.direction].filter(Boolean).join('；'),speed:line.params.speed/100,
        provider,mode:actualMode(line),audio_refs:resolvedContext(line).some(x=>x.audio_requested),cloud_confirmed:cloud,config,
    }};
}

async function studioGenerate(lines) {
    if (!lines.length || studio.submitting) return;
    const project = state.projectId;
    if (lines.length>1000) throw Error('单批最多 1000 条，请缩小选择范围');
    const items = lines.map(studioItem), body = copyData(state), budget = state.settings.budget;
    scrubSecrets(body);
    studio.submitting = true;
    studioPaintSelection(studioLines());
    try {
        await vbAPI('backup',{project,body});
        const result = await vbAPI('submit',{project,items,start:true,budget,cloud_limit:Math.max(100,items.length)});
        toast(result.skipped.length ? `已提交 ${result.accepted.length} 条。${result.skipped[0].reason}` : `已提交 ${result.accepted.length} 条生成任务`);
        await studioRefresh();
    } finally {
        studio.submitting = false;
        if (page==='studio') studioPaintSelection(studioLines());
    }
}

function studioAction(cmd,arg) {
    if (!cmd.startsWith('studio')) return false;
    const run = async () => {
        if (cmd==='studioGenerate') await studioGenerate(studioSelected());
        if (cmd==='studioOne') await studioGenerate([R(arg)]);
        if (cmd==='studioApply') { await vbApply(arg,false); studioPaintLines(); }
        if (cmd==='studioCancel') { await vbAPI('cancel',{id:arg,project:state.projectId}); await studioRefresh(); }
        if (cmd==='studioPrev' || cmd==='studioNext') {
            studio.offset+=cmd==='studioNext'?1:-1;
            studioPaintLines();
        }
    };
    void run().catch(error=>toast(error.message));
    return true;
}

document.addEventListener('input',e=>{
    if (e.target.id==='studioQuery') { studio.query=e.target.value; studio.offset=0; studioPaintLines(); }
});
document.addEventListener('change',e=>{
    const t=e.target;
    if (t.id==='studioCast' || t.id==='studioLocale') {
        if (t.id==='studioCast') {
            studio.cast=t.value;
            if (t.value) { studio.role=t.value; studioPaintSetup(); }
        } else studio.locale=t.value;
        studio.offset=0; studioPaintLines();
    } else if (t.id==='studioCheckAll') {
        for (const line of studioLines()) t.checked?checked.add(line.id):checked.delete(line.id);
        studioPaintLines();
    } else if (t.dataset.studioCheck) {
        t.checked?checked.add(t.dataset.studioCheck):checked.delete(t.dataset.studioCheck);
        studioPaintSelection(studioLines());
    } else if (t.id==='studioRole') { studio.role=t.value; studioPaintSetup(); }
    else if (t.id==='studioProvider') studioPaintFields();
    else if (t.id==='studioPreset') {
        const custom=t.value==='custom', field=$('#studioCustomVoice');
        field.hidden=!custom;
        field.querySelector('input').required=custom;
    }
});
document.addEventListener('submit',e=>{
    if (e.target.id!=='studioProfile') return;
    e.preventDefault();
    try { studioSaveProfile(Object.fromEntries(new FormData(e.target))); }
    catch (error) { toast(error.message); }
});
setInterval(()=>{ if(page==='studio') void studioRefresh(); },1500);
