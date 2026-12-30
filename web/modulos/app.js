const SIDEBAR_COLLAPSED_KEY = 'touchline:sidebar_collapsed';

function applySidebarCollapsed(collapsed) {
  document.body.classList.toggle('sidebar-collapsed', collapsed);
  const btn = $('#sidebar-toggle');
  if (btn) {
    btn.setAttribute('aria-expanded', collapsed ? 'false' : 'true');
    btn.querySelector('use')?.setAttribute('href','/fluent/sprite.svg#'+(collapsed?'panelLeftExpand':'panelLeftContract'));
    btn.setAttribute('title', collapsed ? 'Expandir menú' : 'Colapsar menú (ganar espacio)');
  }
}

try {
  if (localStorage.getItem(SIDEBAR_COLLAPSED_KEY) === '1') {
    document.body.classList.add('sidebar-collapsed');
  }
} catch (_) {}

import {api, upload, RequestGate} from './api.js';
import {comparisonView,scenariosView,historyView} from './planning-view.js';
import {planningController} from './planning.js';
import {scoutTools} from './scout-tools.js';
import {footballController} from './football.js';
import {clubThemeController} from './club-theme.js';
import {nextView,performanceView,marketView} from './football-view.js';
import {disposeWidgets,mountWidgets,toggleColumn} from './widgets.js';
import {currentView, freshDraft, storedDraft, reconcileCurrentDraft, isDraftComplete} from './current-view.js';
import {reconcile, preferenceKey, contextKey} from './session.js';
import {esc, date} from './format.js';
import {navigation, navIcons, welcome, overview, tactics, contractsView, companionView, roster, methodology, playerRows, playerDialog, groupDialog, syncDialog} from './views.js';
import {capturePitchCoords, animatePitchPhaseTransition, openTacticalBoard} from './tactical-board.js';

const $ = selector => document.querySelector(selector);
const gate = new RequestGate();
const currentAuditGate = new RequestGate();
const state = {data:null, analysis:null, simulation:null, byId:new Map(), prefs:null,
  view:'overview', phase:'ip', busy:false, uploadBusy:false, pendingUpload:false, error:'', connectionError:'',
  currentDraft:null, currentResult:null, currentBusy:false, currentError:'', currentVersion:0, promptDraft:'', overrideDraft:{}, contractsFilter:{urgency:'all',query:''}, filters:{query:'',group:'all',order:'score'}, job:null, sync:null};
let trackedJob=null, loadVersion=0, saveQueue=Promise.resolve(), stopped=false;
const handledJobs=new Set();
let renderScheduled = false, pendingFocusHeading = false, renderRafId = 0;
const planning=planningController({state,render:scheduleRender,toast,showDialog,refresh,saveCurrentDraft,loadDataset});
const football=footballController({state,render:scheduleRender,toast,download});
const scout=scoutTools({state,render:scheduleRender,toast,download});
const appearance=clubThemeController({state,render:scheduleRender,toast,showDialog});
window.addEventListener('storage',event=>appearance.storage(event));

function toast(message, error=false) {
  const el=$('#toast');
  el.textContent=message; el.className='toast visible'+(error?' error':'');
  clearTimeout(toast.timer); toast.timer=setTimeout(()=>el.classList.remove('visible'),7000);
}

function progress() {
  const banner=$('#activity');
  const job=state.job;
  banner.hidden=!(state.uploadBusy||state.busy||state.connectionError);
  const message=state.connectionError || (state.uploadBusy?job?.message||'Preparando importación…':'Actualizando propuesta táctica…');
  if($('#activity-text').textContent!==message)$('#activity-text').textContent=message;
  const bar=$('#activity-progress');
  bar.hidden=!state.uploadBusy;
  if(job?.progress==null) bar.removeAttribute('value'); else bar.value=job.progress;
  $('#snapshot-note').textContent=state.uploadBusy&&state.analysis?'Podés seguir consultando el último análisis mientras se actualiza.':'';
  const sync=$('#sync-button'), s=state.sync;
  const labels={watching:'Monitoreando guardados',paused:'Sincronización pausada',folder_not_found:'Revisar carpeta',idle:'Esperando guardado',syncing:'Sincronizando',error:'Error de sincronización'};
  sync.querySelector('span').textContent=labels[s?.state]||'Sincronización';
  sync.dataset.status=s?.state||'idle';
}

function scheduleRender({focusHeading=false}={}) {
  pendingFocusHeading = pendingFocusHeading || focusHeading;
  if (renderScheduled) return;
  renderScheduled = true;
  const flush = () => {
    const focus = pendingFocusHeading;
    renderScheduled = false;
    pendingFocusHeading = false;
    renderRafId = 0;
    render({focusHeading: focus});
  };
  if (typeof requestAnimationFrame === 'function' && !document.hidden) {
    renderRafId = requestAnimationFrame(flush);
  } else {
    queueMicrotask(flush);
  }
}

function render({focusHeading=false}={}) {
  if (renderScheduled) {
    renderScheduled = false;
    pendingFocusHeading = false;
    if (renderRafId && typeof cancelAnimationFrame === 'function') cancelAnimationFrame(renderRafId);
    renderRafId = 0;
  }
  appearance.apply(state.data);
  const content=$('#content');
  scout.capture(content.querySelector('#staff-import-form'));
  disposeWidgets();
  const active=document.activeElement;
  const focus=content.contains(active)&&active.id?{id:active.id,start:active.selectionStart,end:active.selectionEnd}:null;
  const open=new Map([...content.querySelectorAll('details')].map(d=>[d.id||d.querySelector('summary')?.textContent,d.open]));
  if(new URLSearchParams(location.search).get('companion')==='1') {
    $('#sidebar').hidden=true;
    const top=$('header.topbar'); if(top) top.style.display='none';
    const foot=$('footer'); if(foot) foot.style.display='none';
    document.body.classList.add('companion-standalone');
    content.innerHTML=companionView(state);
    return;
  }
  $('#sidebar').hidden=!state.data;
  $('#menu-open-button').hidden=!state.data;
  document.body.classList.toggle('has-dataset',!!state.data);
  const navFocus=active.closest?.('#nav a')?.getAttribute('href');
  const navLink=key=>{
    const label=navigation[key];
    const icon = navIcons[key] || '';
    const active = key===state.view ? 'aria-current="page"' : '';
    return `<a href="#${key}" ${active} title="${label}"><span class="nav-icon" aria-hidden="true">${icon}</span><span class="nav-label">${label}</span></a>`;
  };
  $('#nav').innerHTML=[['Juego',['overview','next','performance','current','tactics','scenarios']],['Plantel',['squad','academy','loans','comparison','history']],['Gestión',['contracts','scouting','staff','live']],['Ayuda',['method']]].map(([label,keys])=>`<div class="nav-group"><p class="workspace-label">${label}</p>${keys.map(navLink).join('')}</div>`).join('');
  if(navFocus&&document.body.classList.contains('menu-open'))[...$('#nav').querySelectorAll('a')].find(a=>a.getAttribute('href')===navFocus)?.focus();
  $('#source-label').textContent=state.data?`${state.data.source.filename} · ${date(state.data.date)}`:'Análisis local · Football Manager 27';
  $('#groups-button').hidden=!state.data;
  const compBtn=$('#companion-button'); if(compBtn) compBtn.hidden=!state.data;
  let html;
  if(['staff','live'].includes(state.view)) html=scout.view();
  else if(!state.data) html=welcome(state);
  else if(state.view==='overview') html=overview(state);
  else if(state.view==='current') html=currentView(state);
  else if(state.view==='tactics') html=tactics(state);
  else if(state.view==='contracts') html=contractsView(state);
  else if(state.view==='scouting') html=marketView(state);
  else if(state.view==='next') html=nextView(state);
  else if(state.view==='performance') html=performanceView(state);
  else if(state.view==='method') html=methodology(state);
  else if(state.view==='comparison') html=comparisonView(state);
  else if(state.view==='scenarios') html=scenariosView(state);
  else if(state.view==='history') html=historyView(state);
  else html=roster(state,state.view);
  content.innerHTML=html;
  if(state.data)mountWidgets(state);
  if(state.data&&state.error&&state.view!=='tactics') {
    const notice=document.createElement('div');notice.className='notice warning';notice.setAttribute('role','alert');
    notice.innerHTML=`${esc(state.error)} <button class="text-button" data-action="retry">Reintentar análisis</button>`;
    content.prepend(notice);
  }
  if(state.data&&['current','tactics'].includes(state.view)) {
    const toolbar=document.createElement('div');toolbar.className='planning-shortcuts';
    toolbar.innerHTML=`<button class="text-button" data-view="scenarios">Escenarios guardados</button><button class="text-button" data-view="comparison">Comparar jugadores</button>${state.scenarioUndo?'<button class="text-button" data-action="undo-scenario">Volver a la configuración anterior</button>':''}`;
    content.querySelector('.page-heading')?.after(toolbar);
  }
  content.setAttribute('aria-busy',String(state.busy));
  if(state.data?.warnings.length) {
    const warning=document.createElement('details'); warning.className='notice warning';
    warning.innerHTML=`<summary>${state.data.warnings.length} advertencias de lectura</summary><ul>${state.data.warnings.map(x=>`<li>${esc(x)}</li>`).join('')}</ul>`;
    content.prepend(warning);
  }
  for(const d of content.querySelectorAll('details')) {const key=d.id||d.querySelector('summary')?.textContent;if(open.has(key))d.open=open.get(key);}
  if(focus) {
    const target=document.getElementById(focus.id);
    target?.focus({preventScroll:true});
    if(target?.setSelectionRange&&focus.start!=null) {try{target.setSelectionRange(focus.start,focus.end);}catch{}}
  }
  if(focusHeading) {const h=content.querySelector('h1');h?.setAttribute('tabindex','-1');h?.focus({preventScroll:true});window.scrollTo(0,0);}
  progress();
  const toggleBtn = $('#sidebar-toggle');
  if (toggleBtn) {
    const isCollapsed = document.body.classList.contains('sidebar-collapsed');
    toggleBtn.setAttribute('aria-expanded', isCollapsed ? 'false' : 'true');
    toggleBtn.querySelector('use')?.setAttribute('href','/fluent/sprite.svg#'+(isCollapsed?'panelLeftExpand':'panelLeftContract'));
    toggleBtn.setAttribute('title', isCollapsed ? 'Expandir menú' : 'Colapsar menú (ganar espacio)');
  }
}

async function persist() {
  if(!state.data) return;
  const data=state.data, prefs=structuredClone(state.prefs);
  try {localStorage.setItem(preferenceKey(data),JSON.stringify(prefs));} catch {}
  saveQueue=saveQueue.catch(()=>{}).then(()=>api('/api/preferences',{method:'POST',body:{...prefs,career_id:data.career_id}}));
  try {await saveQueue;} catch(error) {toast('No pudimos guardar tus preferencias: '+error.message,true);}
}

async function refresh() {
  if(!state.data) return;
  const data=state.data, prefs=structuredClone(state.prefs), request=gate.begin(data.id);
  const syncView=()=>{if(['staff','live','scouting','next','performance'].includes(state.view)){$('#content').setAttribute('aria-busy',String(state.busy));progress();}else scheduleRender();};
  state.busy=true;state.error='';syncView();
  const body={dataset_id:data.id,...prefs};
  try {
    const analysisPromise=api('/api/analyze',{method:'POST',body,signal:request.signal});
    const simulationPromise=prefs.formation!=='auto'
      ? api('/api/simulate',{method:'POST',body:{...body,formation:prefs.formation},signal:request.signal})
      : Promise.resolve(null);
    const [analysis,simulation]=await Promise.all([analysisPromise,simulationPromise]);
    if(!request.current(state.data?.id)) return;
    state.analysis=analysis;state.simulation=simulation;state.prefs.style=analysis.style;
    state.busy=false;state.overrideDraft={};syncView();await persist();
  } catch(error) {
    if(!request.current(state.data?.id)) return;
    state.busy=false;state.error=error.message;syncView();
    if(state.view!=='tactics')toast(error.message,true);
    if(error.status===409) await loadDataset();
  }
}

async function loadDataset(provided, providedPrefs) {
  const version=++loadVersion;
  gate.invalidate();
  const data=provided===undefined?await api('/api/data'):provided;
  if(version!==loadVersion) return;
  if(!data) {state.data=null;appearance.load(null);state.analysis=null;state.simulation=null;state.planning=null;state.scenarioUndo=null;state.comparison=null;state.comparisonResult=null;render();return;}
  const sameCareer=state.data?.career_id===data.career_id;
  state.comparisonResult=null;state.comparisonBusy=false;state.comparisonError='';state.scenarioResults=null;state.scenariosBusy=false;
  if(!sameCareer) {
    state.planning=null;state.planningError='';state.comparison=null;state.historySelection=null;state.scenarioSelection=null;state.scenarioUndo=null;state.loadedScenario=null;
    try {const undo=JSON.parse(localStorage.getItem('touchline:scenario-undo:'+data.career_id)||'null');if(undo?.career_id===data.career_id)state.scenarioUndo=undo;}catch{}
  }
  let saved=sameCareer?state.prefs:null;
  if(!saved) {
    if(providedPrefs!==undefined) saved=providedPrefs;
    else { try {saved=await api('/api/preferences');} catch {} }
    if(!saved) {try {saved=JSON.parse(localStorage.getItem(preferenceKey(data))||localStorage.getItem('touchline:'+data.id)||'null');}catch{}}
  }
  if(version!==loadVersion) return;
  state.currentVersion++;state.currentResult=null;state.currentBusy=false;
  if(!sameCareer) {
    try {state.currentDraft=JSON.parse(localStorage.getItem('touchline:current:'+data.career_id)||'null');}catch {state.currentDraft=null;}
  }
  const hadSavedDraft = !sameCareer ? Boolean(localStorage.getItem('touchline:current:'+data.career_id)) : Boolean(state.currentDraft);
  const savedConfirmed = state.currentDraft?.confirmed;
  state.currentDraft=reconcileCurrentDraft(data,state.currentDraft);
  state.data=data;state.byId=new Map([...data.players,...data.loans].map(p=>[p.uid,p]));
  appearance.load(data);
  state.prefs=reconcile(data,saved);state.promptDraft=state.prefs.prompt;
  state.analysis=null;state.simulation=null;state.overrideDraft={};state.filters.group='all';
  const dialog=$('#dialog');if(dialog.open)dialog.close();
  if(isDraftComplete(state.currentDraft)&&(!hadSavedDraft||savedConfirmed)) {
    state.currentDraft.confirmed=true;
    auditCurrent();
  } else {
    state.currentDraft.confirmed=false;
  }
  state._loadedSections=new Set();
  const initialTasks=[refresh()];
  if(['planning','evolution','comparison','scenarios','history'].includes(state.view)){state._loadedSections.add('planning');initialTasks.push(planning.load(data));}
  if(['scouting','performance','next','strategy'].includes(state.view)){state._loadedSections.add('football');initialTasks.push(football.load(data));}
  if(['staff','live'].includes(state.view)){state._loadedSections.add('scout');initialTasks.push(scout.load().catch(error=>toast(error.message,true)));}
  scheduleRender();
  await Promise.all(initialTasks);
  if(version===loadVersion&&state.view==='comparison')planning.enterComparison();
}

function ensureViewLoaded(view) {
  if(!state.data)return;
  if(!state._loadedSections)state._loadedSections=new Set();
  if(['planning','evolution','comparison','scenarios','history'].includes(view)&&!state._loadedSections.has('planning')){
    state._loadedSections.add('planning');planning.load(state.data);
  }
  if(['scouting','performance','next','strategy'].includes(view)&&!state._loadedSections.has('football')){
    state._loadedSections.add('football');football.load(state.data);
  }
  if(['staff','live'].includes(view)&&!state._loadedSections.has('scout')){
    state._loadedSections.add('scout');scout.load().catch(error=>toast(error.message,true));
  }
}

async function poll() {
  if(stopped)return;
  try {
    const status=await api('/api/status',{timeout:8000});
    state.connectionError='';state.sync=status.sync;
    if(status.active_job) {
      trackedJob=status.active_job.job_id;state.job=status.active_job;state.uploadBusy=true;
    } else if(!state.pendingUpload) {
      const latest=status.last_job;
      const id=trackedJob||(!handledJobs.has(latest?.job_id)?latest?.job_id:null);
      if(id) {
        const job=latest?.job_id===id?latest:await api('/api/jobs/'+id);
        if(['done','error','cancelled'].includes(job.status)) {
          handledJobs.add(id);trackedJob=null;state.uploadBusy=false;state.job=null;
          if(job.status==='done') {await loadDataset();toast('Partida actualizada: '+state.data.club+'.');}
          else toast(job.message,true);
        }
      }
      if(status.dataset_id&&status.dataset_id!==state.data?.id&&!state.uploadBusy) await loadDataset();
    }
  } catch(error) {
    state.connectionError='No podemos conectar con FM Hub. Reintentando automáticamente.';
  } finally {
    progress();if(!stopped)setTimeout(poll,2500);
  }
}

async function startImport(file) {
  if(!file)return;
  if(state.uploadBusy)return toast('Ya hay una importación en curso.');
  if(!file.name.toLowerCase().endsWith('.fm')||file.size<1000||file.size>400*1024**2)return toast('Elegí una partida .fm de hasta 400 MB.',true);
  state.uploadBusy=true;state.pendingUpload=true;state.job={message:'Cargando '+file.name+'…',progress:0};progress();
  try {
    const result=await upload(file,percent=>{state.job={message:'Cargando '+file.name+'…',progress:percent};progress();});
    trackedJob=result.job_id;state.job={message:'Leyendo la partida…',progress:18};
  } catch(error) {state.uploadBusy=false;toast(error.message,true);}
  finally {state.pendingUpload=false;progress();}
}

function showDialog(html) {
  const dialog=$('#dialog');
  $('#dialog-body').innerHTML=html;
  if(!dialog.open)dialog.showModal();
}

function download(name, value, type='application/json') {
  const url=URL.createObjectURL(new Blob([typeof value==='string'?value:JSON.stringify(value,null,2)],{type}));
  const link=document.createElement('a');link.href=url;link.download=name;document.body.append(link);link.click();link.remove();setTimeout(()=>URL.revokeObjectURL(url),1000);
}

function navigate(view) {
  closeMenu();
  state.view=navigation[view]?view:'overview';state.filters={query:'',group:'all',order:'score'};state.error='';
  if(state.view==='current'&&!state.currentResult&&!state.currentBusy&&isDraftComplete(state.currentDraft)) {
    state.currentDraft.confirmed=true;
    auditCurrent();
  }
  render({focusHeading:true});
  ensureViewLoaded(state.view);
  if(state.view==='comparison'&&state.data)planning.enterComparison();
  if(state.view==='live')scout.loadPresets();
}

function closeMenu({focusButton=false}={}) {
  const wasOpen=document.body.classList.contains('menu-open');
  document.body.classList.remove('menu-open');
  $('#menu-open-button').setAttribute('aria-expanded','false');
  $('.menu-backdrop').hidden=true;
  $('.main-shell').inert=false;
  if(wasOpen&&focusButton)$('#menu-open-button').focus();
}
window.addEventListener('resize',()=>{if(!matchMedia('(max-width:800px)').matches)closeMenu();});

function saveCurrentDraft({clearResult=true}={}) {
  if(clearResult) {
    state.currentResult=null;
    state.currentError='';
    if(state.currentDraft) state.currentDraft.confirmed=false;
  }
  state.currentVersion++;
  try {localStorage.setItem('touchline:current:'+state.data.career_id,JSON.stringify(state.currentDraft));}catch{}
}

async function auditCurrent() {
  if(!state.data)return;
  const version=state.currentVersion, id=state.data.id;
  const request=currentAuditGate.begin(id);
  state.currentBusy=true;state.currentError='';if(!['staff','live'].includes(state.view))render();
  try {
    const result=await api('/api/current-tactic',{method:'POST',signal:request.signal,body:{...state.currentDraft,dataset_id:id}});
    if(request.current(state.data?.id)&&version===state.currentVersion)state.currentResult=result;
  } catch(error) {
    if(request.current(state.data?.id)&&version===state.currentVersion)state.currentError=error.message;
  } finally {
    if(request.current(state.data?.id)) {
      state.currentBusy=false;if(!['staff','live'].includes(state.view))render();
      if(state.currentResult&&state.view==='current'){const result=$('#current-result');result?.scrollIntoView({block:'start'});result?.querySelector('h2')?.focus({preventScroll:true});}
    }
  }
}

async function action(name, button) {
  if(name==='club-theme'){closeMenu();return appearance.open();}
  if(name==='reset-club-theme')return appearance.save(null,true);
  if(name==='refresh-club-theme')return appearance.refresh();
  if(await scout.action(name,button))return;
  if(await football.action(name,button))return;
  if(await planning.action(name,button))return;
  if(name==='refresh-football') {
    if(state.uploadBusy)return;
    const result=await api('/api/tactics/refresh',{method:'POST',body:{dataset_id:state.data.id}});
    trackedJob=result.job_id;state.uploadBusy=true;state.job={message:'Actualizando calendario, rendimiento y mercado…'};scheduleRender();return;
  }
  if(name==='edit-current-slot') {
    $('#dialog').close();$('#current-editor-accordion').open=true;const input=$('#current-player-'+button.dataset.index);input?.scrollIntoView({block:'center'});input?.focus({preventScroll:true});return;
  }
  if(name==='companion')return showDialog(companionView(state));
  if(name==='open-tactical-board') {
    const activeTactic = state.view==='current'
      ? state.currentResult
      : (state.prefs?.formation==='auto' ? state.analysis?.requested_tactic||state.analysis?.tactics?.[0] : state.simulation);
    if(!activeTactic) { toast('No hay un once activo para mostrar en la pizarra.', true); return; }
    openTacticalBoard(activeTactic, state.phase, state.byId, showDialog);
    return;
  }
  if(name==='copy-match-instructions') {
    const isCurrent = state.view === 'current' && state.currentResult;
    const tactic = state.prefs?.formation==='auto' ? state.analysis?.requested_tactic||state.analysis?.tactics?.[0] : state.simulation;
    const nameLabel = isCurrent ? state.currentResult.name : (tactic?.name || state.prefs?.formation || '4-3-3');
    const styleLabel = isCurrent ? (state.data?.styles?.[state.currentResult.style]?.name || state.currentResult.style) : (state.data?.styles?.[state.prefs?.style]?.name || 'Posesión');
    const sourceAdvice = isCurrent ? (state.currentResult?.advice || []) : (tactic?.tactical_recommendations || []);
    const acts = sourceAdvice
      .filter(a => a.action)
      .map(a => `• ${a.title}: ${a.action} (${a.phase_label || (a.phase==='ip'?'Con posesión':a.phase==='oop'?'Sin posesión':'Equipo')})`);
    const text = [
      `FM Hub FM27 - Ajustes para el partido (${state.data?.club || 'Club'}):`,
      `Esquema: ${nameLabel} | Estilo: ${styleLabel}`,
      '',
      ...(acts.length ? acts : ['• Confirmá el once titular y roles en FM.']),
      '',
      `Generado por FM Hub · ${date(state.data?.date)}`
    ].join('\n');
    try {
      await navigator.clipboard.writeText(text);
      toast('¡Ajustes copiados al portapapeles!');
    } catch(e) {
      download('ajustes-partido-fm.txt', text, 'text/plain;charset=utf-8');
      toast('Ajustes descargados.');
    }
    return;
  }
  if(name==='close-dialog') { $('#dialog').close(); return; }
  if(name==='audit-current') {
    if(state.currentDraft) state.currentDraft.confirmed = true;
    return auditCurrent();
  }
  if(name==='load-stored-current') {
    if(state.data.stored_tactics?.schema_version!==2) {
      if(state.uploadBusy)return;
      const result=await api('/api/tactics/refresh',{method:'POST',body:{dataset_id:state.data.id}});
      trackedJob=result.job_id;state.uploadBusy=true;state.currentError='';render();await poll();return;
    }
    state.currentDraft=storedDraft(state.data,state.currentDraft?.stored_id);
    if(isDraftComplete(state.currentDraft)) {
      state.currentDraft.confirmed=true;
      saveCurrentDraft({clearResult:false});
      await auditCurrent();
    } else {
      saveCurrentDraft();
      render();
      $('#current-preview')?.scrollIntoView({block:'start'});
    }
    return;
  }
  if(name==='export-current') {if(state.currentResult)download('fmhub-mi-tactica.json',{draft:state.currentDraft,result:state.currentResult});return;}
  if(name==='shutdown') { await api('/api/shutdown',{method:'POST',body:{}}); stopped=true;gate.invalidate();$('#content').innerHTML='<h1>FM Hub se cerró</h1><p>Podés cerrar esta pestaña.</p>';return; }
  if(name==='import')return $('#save-file').click();
  if(name==='reload')return bootstrap();
  if(name==='retry')return refresh();
  if(name==='groups')return showDialog(groupDialog(state));
  if(name==='sync') {
    const [status,retention]=await Promise.all([api('/api/sync/status'),api('/api/retention')]);
    state.sync=status;showDialog(syncDialog(status,retention));return;
  }
  if(name==='force-sync') {
    const form=$('#sync-form');
    const fd=new FormData(form), filename=fd.get('target_save');
    // Save edited folder/mode before triggering so the operation follows the visible controls.
    state.sync=await api('/api/sync/config',{method:'POST',body:{enabled:fd.get('enabled')==='on',watch_folder:fd.get('watch_folder'),target_save:filename}});
    const result=await api('/api/sync/trigger',{method:'POST',body:{filename:filename==='auto'?null:filename}});
    trackedJob=result.job_id;state.uploadBusy=true;state.job={message:'Preparando sincronización…'};$('#dialog').close();progress();return;
  }
  if(name==='apply-prompt') {
    state.prefs.prompt=state.promptDraft.trim();state.prefs.overrides={};return refresh();
  }
  if(name==='clear-prompt') {state.prefs.prompt='';state.promptDraft='';state.prefs.overrides={};return refresh();}
  if(name==='apply-overrides') {Object.assign(state.prefs.overrides,state.overrideDraft);return refresh();}
  if(name==='clear-overrides') {state.prefs.overrides={};state.overrideDraft={};return refresh();}
  if(name==='export') {
    if(!state.analysis||state.busy)return toast('Esperá a que termine el análisis.');
    download('fmhub-analisis.json',{club:state.data.club,date:state.data.date,dataset_id:state.data.id,preferences:state.prefs,analysis:state.analysis,simulation:state.simulation,methodology:state.data.methodology});toast('Análisis exportado en JSON.');
  }
}

document.addEventListener('click',event=>{
  const menuAction=event.target.closest('[data-action="open-menu"],[data-action="close-menu"]');
  if(menuAction) {
    if(menuAction.dataset.action==='close-menu')closeMenu({focusButton:true});
    else {document.body.classList.add('menu-open');$('.main-shell').inert=true;$('.menu-backdrop').hidden=false;$('#menu-open-button').setAttribute('aria-expanded','true');$('#nav a[aria-current]')?.focus();}
    return;
  }
  if(event.target.closest('#nav a'))closeMenu({focusButton:true});
  const toggle = event.target.closest('#sidebar-toggle');
  if (toggle) {
    const isCollapsed = !document.body.classList.contains('sidebar-collapsed');
    applySidebarCollapsed(isCollapsed);
    try {
      localStorage.setItem(SIDEBAR_COLLAPSED_KEY, isCollapsed ? '1' : '0');
    } catch (_) {}
    return;
  }
  const button=event.target.closest('[data-action],[data-view],[data-player],[data-current-slot],[data-formation],[data-phase],[data-download-player],[data-contract-filter],[data-scout-pos]');
  if(!button)return;
  Promise.resolve().then(async()=>{
    if(button.dataset.contractFilter) {state.contractsFilter.urgency=button.dataset.contractFilter;scheduleRender();return;}
    if(button.dataset.scoutPos) {
      state.marketFilters = { ...(state.marketFilters || {query:'',position:'all',age_min:16,age_max:40,max_wage:'',max_value:'',style:state.prefs.style,similar_uid:'',similar_mode:'level'}), position: button.dataset.scoutPos };
      state.view='scouting';
      location.hash='scouting';
      render({focusHeading:true});
      football.submit?.(document.getElementById('market-form'))?.catch(()=>{});
      return;
    }
    if(button.dataset.action)return action(button.dataset.action,button);
    if(button.dataset.view) {location.hash=button.dataset.view;if(state.view===button.dataset.view)navigate(button.dataset.view);return;}
    if(button.dataset.player)return showDialog(playerDialog(state,button.dataset.player));
    if(button.dataset.currentSlot!==undefined) {
      $('#current-editor-accordion').open=true;
      const input=$('#current-player-'+button.dataset.currentSlot);
      input?.scrollIntoView({block:'center'});input?.focus({preventScroll:true});return;
    }
    if(button.dataset.phase) {
      const prevCoords = capturePitchCoords($('#content'));
      state.phase=button.dataset.phase;
      render();
      animatePitchPhaseTransition(prevCoords, $('#content'));
      return;
    }
    if(button.dataset.formation) {state.prefs.formation=button.dataset.formation;if(state.view!=='tactics'){state.view='tactics';location.hash='tactics';}return refresh();}
    if(button.dataset.downloadPlayer) {
      const p=state.byId.get(Number(button.dataset.downloadPlayer));
      const tactic=state.prefs.formation==='auto'?state.analysis.requested_tactic||state.analysis.tactics[0]:state.simulation;
      const plan=state.view==='current'?state.currentResult?.lineup.find(x=>x.uid===p.uid)||state.analysis.profiles[p.uid]:state.view==='tactics'?tactic?.lineup.find(x=>x.uid===p.uid)||state.analysis.profiles[p.uid]:state.analysis.profiles[p.uid];
      const text=[p.name,state.data.club,date(state.data.date),...['in_possession','out_of_possession'].flatMap(key=>{const r=plan[key];return ['',r.phase==='in_possession'?'CON POSESIÓN':'SIN POSESIÓN',r.name,...r.reasons,...r.instructions.map(i=>i.property+': '+i.value),r.source];})].join('\n');
      download('FMHub-'+p.uid+'.txt',text,'text/plain;charset=utf-8');
    }
  }).catch(error=>toast(error.message,true));
});

let searchDebounceTimer = null;
let contractsDebounceTimer = null;
document.addEventListener('input',event=>{
  const input=event.target;
  if(input.closest('#club-theme-form')){appearance.preview(input.closest('form'));return;}
  football.capture(input.closest('form'));
  scout.capture(input.closest('form'));
  if(input.id==='prompt-input')state.promptDraft=input.value;
  if(input.id==='contracts-search') {
    state.contractsFilter.query=input.value;
    clearTimeout(contractsDebounceTimer);
    contractsDebounceTimer=setTimeout(()=>scheduleRender(),180);
  }
  if(input.id==='search') {
    state.filters.query=input.value;
    clearTimeout(searchDebounceTimer);
    searchDebounceTimer=setTimeout(()=>{
      const results=$('#results');
      if(results)results.innerHTML=playerRows(state,state.view);
    },180);
  }
});

document.addEventListener('change',event=>{
  const input=event.target;
  if(input.closest('#club-theme-form')){appearance.preview(input.closest('form'));return;}
  football.capture(input.closest('form'));
  scout.capture(input.closest('form'));
  if(input.dataset.gridColumn){toggleColumn(input.dataset.gridColumn,input.checked,state);return;}
  Promise.resolve().then(async()=>{
    if(planning.change(input))return;
    if(input.dataset.current) {
      const draft=state.currentDraft, field=input.dataset.current;
      if(field==='confirmed'){draft.confirmed=input.checked;return;}
      if(field==='formation') {
        const before=draft.lineup;const fresh=freshDraft(state.data,input.value);
        fresh.lineup.forEach((row,i)=>row.uid=before[i]?.uid||'');state.currentDraft={...fresh,name:draft.name,stored_id:draft.stored_id};
      } else if(field==='stored_id') {
        state.currentDraft=input.value?storedDraft(state.data,input.value):freshDraft(state.data);
        if(isDraftComplete(state.currentDraft)) {
          state.currentDraft.confirmed=true;
          saveCurrentDraft({clearResult:false});
          await auditCurrent();
          return;
        }
      } else if(input.dataset.row!==undefined) {
        const row=draft.lineup[Number(input.dataset.row)];
        row.instruction_sources=row.instruction_sources||{};
        if(input.dataset.pi){
          if(input.value){row.instructions[input.dataset.pi]=input.value;row.instruction_sources[input.dataset.pi]='manual';}
          else{delete row.instructions[input.dataset.pi];delete row.instruction_sources[input.dataset.pi];}
        }
        else {row[field]=field==='uid'?Number(input.value)||'':input.value;
          if(field.endsWith('_position')){row[field.replace('_position','_role')]='';row[field.replace('_position','_side')]=null;}
          if(field.endsWith('_role')) {
            const phase=field==='ip_role'?'in_possession':'out_of_possession';
            for(const key of Object.keys(row.instructions))if(state.data.tactic_editor.player_options[key]?.phase===phase){delete row.instructions[key];delete row.instruction_sources[key];}
          }
        }
      } else if(input.dataset.team) {
        const key = input.dataset.team;
        const val = input.value;
        draft.team_sources = draft.team_sources || {};
        if(val) { draft.team[key] = val; draft.team_sources[key] = 'manual'; }
        else { delete draft.team[key]; delete draft.team_sources[key]; }
      }
      else draft[field]=input.value;
      saveCurrentDraft({clearResult:true});
      scheduleRender();return;
    }
    if(input.dataset.companionCheck || input.dataset.auditCheck) {
      const key = input.dataset.companionCheck || input.dataset.auditCheck;
      const isChecked = input.checked;
      try { localStorage.setItem('touchline:chk:' + key, isChecked ? '1' : '0'); } catch {}

      document.querySelectorAll(`input[data-companion-check="${key}"], input[data-audit-check="${key}"]`).forEach(el => {
        el.checked = isChecked;
        el.closest('.companion-check-item')?.classList.toggle('checked', isChecked);
        const label = el.closest('label.checklist-item');
        if (label) {
          label.classList.toggle('checked', isChecked);
          const badge = label.querySelector('.check-state-badge');
          if (badge) {
            badge.className = 'check-state-badge ' + (isChecked ? 'state-done' : 'state-pending');
            badge.textContent = isChecked ? 'Marcado como aplicado' : 'Pendiente en FM';
          }
        }
      });

      const allChecks = document.querySelectorAll('input[data-audit-check]');
      if (allChecks.length) {
        const checkedCount = Array.from(allChecks).filter(c => c.checked).length;
        const counter = $('#checklist-counter');
        if (counter) counter.textContent = `${checkedCount} de ${allChecks.length} aplicados por vos`;
        const pill = counter?.closest('.checklist-status-pill');
        if (pill) pill.className = 'checklist-status-pill ' + (checkedCount === allChecks.length ? 'status-ready' : 'status-pending');
        const banner = $('#checklist-complete-banner');
        if (banner) banner.hidden = (checkedCount !== allChecks.length);
      }
      return;
    }
    if(input.id==='style-select') {state.prefs.style=input.value;state.prefs.prompt='';state.prefs.overrides={};await refresh();}
    if(input.id==='formation-select') {state.prefs.formation=input.value;await refresh();}
    if(input.dataset.override) {
      const key = input.dataset.override;
      const val = input.value;
      if(val===input.dataset.applied) delete state.overrideDraft[key];
      else state.overrideDraft[key] = val;
      scheduleRender();
    }
    if(input.dataset.available) {const id=Number(input.dataset.available);state.prefs.excluded=input.checked?state.prefs.excluded.filter(x=>x!==id):[...new Set([...state.prefs.excluded,id])];await refresh();}
    if(input.id==='group-filter'||input.id==='sort-order') {state.filters[input.id==='group-filter'?'group':'order']=input.value;$('#results').innerHTML=playerRows(state,state.view);}
  }).catch(error=>toast(error.message,true));
});

document.addEventListener('submit',event=>{
  if(event.target.id==='club-theme-form'){event.preventDefault();appearance.save(event.target);return;}
  if(['staff-form','staff-import-form','live-start-form','live-search-form','live-preset-form'].includes(event.target.id)){event.preventDefault();scout.submit(event.target).catch(error=>toast(error.message,true));return;}
  if(['match-form','performance-form','market-form','recruit-form','intervention-form','market-preset-form'].includes(event.target.id)){event.preventDefault();football.submit(event.target).catch(error=>toast(error.message,true));return;}
  if(['scenario-form','scenario-rename-form'].includes(event.target.id)){event.preventDefault();planning.submit(event.target).catch(error=>toast(error.message,true));return;}
  if(!['groups-form','sync-form','retention-form'].includes(event.target.id))return;
  event.preventDefault();const form=event.target,fd=new FormData(form);
  Promise.resolve().then(async()=>{
    if(form.id==='groups-form') {
      state.prefs.primary_slot=Number(fd.get('primary_slot'));state.prefs.labels=Object.fromEntries(state.data.slots.map(s=>[s,String(fd.get('label-'+s)).trim()]));
      state.filters.group='all';$('#dialog').close();await refresh();
    } else if(form.id==='sync-form') {
      state.sync=await api('/api/sync/config',{method:'POST',body:{watch_folder:fd.get('watch_folder'),target_save:fd.get('target_save'),enabled:fd.get('enabled')==='on'}});
      $('#dialog').close();progress();toast('Configuración guardada.');
    } else {
      await api('/api/retention',{method:'POST',body:{max_snapshots:Number(fd.get('max_snapshots')),max_total_mb:Number(fd.get('max_total_mb'))}});toast('Límites guardados. Se aplican después de la próxima importación exitosa.');
    }
  }).catch(error=>toast(error.message,true));
});

document.addEventListener('keydown',event=>{
  if(document.body.classList.contains('menu-open')) {
    if(event.key==='Escape'){closeMenu({focusButton:true});return;}
    if(event.key==='Tab') {
      const items=[...$('#sidebar').querySelectorAll('a,button')].filter(e=>e.getClientRects().length),first=items[0],last=items.at(-1);
      if(event.shiftKey&&document.activeElement===first){event.preventDefault();last.focus();}
      else if(!event.shiftKey&&document.activeElement===last){event.preventDefault();first.focus();}
    }
  }
  if ((event.ctrlKey || event.metaKey) && event.key.toLowerCase() === 'b') {
    event.preventDefault();
    const isCollapsed = !document.body.classList.contains('sidebar-collapsed');
    applySidebarCollapsed(isCollapsed);
    try { localStorage.setItem(SIDEBAR_COLLAPSED_KEY, isCollapsed ? '1' : '0'); } catch (_) {}
    return;
  }
if(event.target.id==='prompt-input'&&event.key==='Enter'&&(event.ctrlKey||event.metaKey)){event.preventDefault();action('apply-prompt').catch(error=>toast(error.message,true));}});
document.addEventListener('dragover',event=>{if(event.target.closest('.upload-drop')){event.preventDefault();event.target.closest('.upload-drop').classList.add('dragover');}});
document.addEventListener('dragleave',event=>event.target.closest('.upload-drop')?.classList.remove('dragover'));
document.addEventListener('drop',event=>{const drop=event.target.closest('.upload-drop');if(drop){event.preventDefault();drop.classList.remove('dragover');startImport(event.dataTransfer.files[0]);}});
$('#save-file').addEventListener('change',event=>{const file=event.target.files[0];event.target.value='';startImport(file);});
$('#dialog-close').addEventListener('click',()=>$('#dialog').close());
$('#dialog').addEventListener('click',event=>{if(event.target===$('#dialog'))$('#dialog').close();});
window.addEventListener('hashchange',()=>navigate(location.hash.slice(1)==='simulator'?'tactics':location.hash.slice(1)));
window.addEventListener('beforeunload',()=>{stopped=true;gate.invalidate();appearance.stop();});

async function waitForInitialRestore() {
  const content=$('#content');
  for(let seconds=0;seconds<90;seconds++) {
    const probe=await api('/api/status?probe=1',{timeout:8000});
    if(!probe.restoring) {content.removeAttribute('aria-busy');return;}
    if(seconds===0) {
      content.setAttribute('aria-busy','true');
      content.innerHTML='<section class="panel" role="status"><h1>Restaurando la última partida…</h1><p>El análisis local se está preparando. Esta pantalla se actualizará automáticamente.</p></section>';
    }
    await new Promise(resolve=>setTimeout(resolve,1000));
  }
  throw new Error('La restauración tardó demasiado. Cerrá FM Hub y volvé a abrirlo, o reintentá la carga.');
}

async function bootstrap() {
  try {
    state.error='';
    await waitForInitialRestore();
    const [status,data,savedPrefs]=await Promise.all([api('/api/status'),api('/api/data'),api('/api/preferences').catch(()=>null)]);
    state.sync=status.sync;
    if(status.active_job){trackedJob=status.active_job.job_id;state.uploadBusy=true;state.job=status.active_job;}
    else if(status.last_job)handledJobs.add(status.last_job.job_id);
    state.view=navigation[location.hash.slice(1)]?location.hash.slice(1):location.hash==='#simulator'?'tactics':'overview';
    await loadDataset(data,savedPrefs);
    if(status.restore_error)toast(status.restore_error,true);
  } catch(error) {
    state.error=error.message;
    if(state.data) render();
    else {
      const content=$('#content');
      content.removeAttribute('aria-busy');
      content.innerHTML=`<section class="panel notice warning" role="alert"><h1>No se pudo iniciar el Analizador</h1><p>${esc(error.message)}</p><button class="button" data-action="reload">Reintentar</button></section>`;
    }
  }
}

await bootstrap();
poll();
