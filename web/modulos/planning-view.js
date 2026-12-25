import {esc, number, date, pos} from './format.js';

export const delta = value => value == null ? '—' : `${value > 0 ? '+' : ''}${number(value)}`;
const option = (value, label, selected) => `<option value="${esc(value)}" ${String(value)===String(selected)?'selected':''}>${esc(label)}</option>`;
const header = (title, text) => `<div class="page-heading"><div><h1>${title}</h1><p>${text}</p></div></div>`;

export function defaultComparison(state, leftId, rightId) {
  const pool = [...state.data.players, ...state.data.loans];
  const left = pool.find(p=>p.uid===leftId) || pool[0];
  const right = pool.find(p=>p.uid===rightId) || pool.find(p=>p.uid!==left.uid && p.natural_positions.some(x=>left.natural_positions.includes(x))) || pool.find(p=>p.uid!==left.uid) || left;
  const current = state.currentResult?.lineup.find(p=>p.uid===left.uid);
  const profile = current || state.analysis?.profiles[left.uid];
  const roles = state.data.tactic_editor.roles;
  const specs = {};
  for (const [phase,key] of [['ip','in_possession'],['oop','out_of_possession']]) {
    const plan = profile?.[key];
    const fallback = Object.entries(roles).find(([,r])=>r.phase===key && r.positions.includes('MC'));
    specs[phase+'_role'] = plan?.id || fallback?.[0];
    specs[phase+'_position'] = plan?.position || 'MC';
  }
  return {left:left.uid,right:right.uid,style:current?state.currentResult.style:state.prefs.style,...specs};
}

export function comparisonView(state) {
  const c = state.comparison;
  if (!c) return header('Comparar jugadores','Preparando la comparación…');
  const pool = [...state.data.players,...state.data.loans];
  const result = state.comparisonResult;
  return header('Comparar jugadores','Dos jugadores evaluados en los mismos puestos, roles y estilo.') + `
    <section class="panel comparison-controls"><div class="planning-controls">
      ${['left','right'].map((side,i)=>`<label>Jugador ${i+1}<select id="compare-${side}" data-compare="${side}">${pool.map(p=>option(p.uid,p.name,c[side])).join('')}</select></label>`).join('')}
      <label>Estilo<select id="compare-style" data-compare="style">${Object.entries(state.data.styles).map(([id,s])=>option(id,s.name,c.style)).join('')}</select></label>
    </div><div class="comparison-phases">${[['ip','Con posesión'],['oop','Sin posesión']].map(([phase,label])=>`<fieldset><legend>${label}</legend><div class="planning-controls">
      <label>Puesto<select id="compare-${phase}-position" data-compare="${phase}_position">${state.data.tactic_editor.positions.map(p=>option(p,pos(p),c[phase+'_position'])).join('')}</select></label>
      <label>Rol<select id="compare-${phase}-role" data-compare="${phase}_role">${Object.entries(state.data.tactic_editor.roles).filter(([,r])=>r.phase===(phase==='ip'?'in_possession':'out_of_possession')&&r.positions.includes(c[phase+'_position'])).map(([id,r])=>option(id,r.name,c[phase+'_role'])).join('')}</select></label>
    </div></fieldset>`).join('')}</div><small>Los requisitos de línea de tres o doble pivote se verifican al revisar el once completo. El encaje no contempla disponibilidad física ni inscripción.</small></section>
    ${state.comparisonBusy?'<p class="notice" role="status">Calculando los dos jugadores con el mismo criterio…</p>':''}
    ${state.comparisonError?`<p class="notice warning" role="alert">${esc(state.comparisonError)} <button class="text-button" data-action="retry-comparison">Reintentar</button></p>`:''}
    ${result?comparisonResult(result):''}
    ${result?attributeTable(state.data.attributes,pool.find(p=>p.uid===c.left),pool.find(p=>p.uid===c.right),new Set([...result.specs.ip.key_attributes,...result.specs.oop.key_attributes])):''}`;
}

export function comparisonResult(result) {
  const [a,b] = result.players;
  const phaseCost = result.delta.ip<0 || result.delta.oop<0;
  return `<section class="panel comparison-result" aria-label="Resultado de la comparación"><div class="section-heading"><h2>${esc(a.name)} <span class="muted">→</span> ${esc(b.name)}</h2><strong class="delta ${result.delta.overall>0?'positive':result.delta.overall<0?'negative':''}">${delta(result.delta.overall)} puntos de encaje</strong></div>
    <div class="table-scroll"><table><caption>Mismo puesto y rol en cada fase · índice propio /100</caption><thead><tr><th scope="col">Criterio</th><th scope="col" class="num">${esc(a.name)}</th><th scope="col" class="num">${esc(b.name)}</th><th scope="col" class="num">Cambio al elegir al segundo</th></tr></thead><tbody>
    ${[['ip','Con posesión · 80 %'],['oop','Sin posesión · 20 %'],['overall','Encaje combinado']].map(([key,label])=>`<tr><th scope="row">${label}${key!=='overall'?`<small>${esc(pos(result.specs[key].position))} · ${esc(result.specs[key].role)}</small>`:''}</th><td class="num">${number(a[key])}</td><td class="num">${number(b[key])}</td><td class="num ${result.delta[key]>0?'positive':result.delta[key]<0?'negative':''}">${delta(result.delta[key])}</td></tr>`).join('')}
    <tr><th scope="row">Familiaridad CP / SP</th><td class="num">${a.ip_familiarity} / ${a.oop_familiarity}</td><td class="num">${b.ip_familiarity} / ${b.oop_familiarity}</td><td class="num">Escala 1–20</td></tr></tbody></table></div>
    <p class="notice ${phaseCost?'warning':''}">${phaseCost?'El segundo jugador pierde encaje en al menos una fase. Revisá ambos valores antes de reemplazar al jugador.':result.delta.overall===0?'Los dos jugadores tienen el mismo encaje combinado con estos criterios.':'La tabla muestra el cambio de encaje en cada fase. Contrastalo con lo que necesitás en el partido.'}</p>
    </section>`;
}

function attributeTable(labels,a,b,keys=new Set()) {
  if(!a||!b) return '';
  return `<section class="panel"><h2>Atributos visibles</h2><p><strong>*</strong> Atributos ponderados en al menos uno de los roles elegidos. Diferencia: segundo menos primero.</p><div class="table-scroll"><table><thead><tr><th scope="col">Atributo</th><th scope="col" class="num">${esc(a.name)}</th><th scope="col" class="num">${esc(b.name)}</th><th scope="col" class="num">Diferencia</th></tr></thead><tbody>${Object.entries(labels).map(([key,label])=>{const av=a.attributes?.[key],bv=b.attributes?.[key],diff=av==null||bv==null?null:bv-av;return `<tr data-attribute="${esc(key)}"><th scope="row">${esc(label)}${keys.has(key)?' <span title="Atributo clave del rol">*</span>':''}</th><td class="num">${number(av,0)}</td><td class="num">${number(bv,0)}</td><td class="num ${diff>0?'positive':diff<0?'negative':''}">${delta(diff)}</td></tr>`;}).join('')}</tbody></table></div></section>`;
}

export function scenariosView(state) {
  const scenarios = state.planning?.scenarios || [];
  return header('Escenarios guardados','Conservá una alternativa, comparala y recuperá tu configuración anterior.')+`
    ${state.planningError?`<p class="notice warning" role="alert">${esc(state.planningError)} <button class="text-button" data-action="retry-planning">Reintentar</button></p>`:''}
    <section class="panel"><h2>Guardar configuración</h2><form id="scenario-form" class="scenario-form"><label>Nombre<input name="name" id="scenario-name" maxlength="60" required placeholder="Mi once, Rotación, Alternativa…"></label><label>Contenido<select name="kind" id="scenario-kind"><option value="current">Mi táctica: once e instrucciones</option><option value="proposal">Propuestas: formación y preferencias</option></select></label><button class="button primary" ${state.planningBusy?'disabled':''}>Guardar escenario</button></form><small>Hasta 20 escenarios por carrera. Se guardan en tu PC y se recalculan al compararlos.</small></section>
    ${state.scenarioUndo?'<p class="notice">Cargaste un escenario. <button class="text-button" data-action="undo-scenario">Volver a la configuración anterior</button></p>':''}
    ${scenarios.length?`<div class="scenario-grid">${scenarios.map(s=>`<article class="panel scenario-card"><h2>${esc(s.name)}</h2><p>${s.draft?'Once e instrucciones':'Propuesta táctica'} · ${esc(date(s.date))}</p><small>${s.dataset_id===state.data.id?'Mismo guardado':'Guardado anterior: se reconciliarán los jugadores disponibles'}</small><div class="actions"><button class="button" data-action="load-scenario" data-id="${esc(s.id)}">Cargar</button><button class="button" data-action="rename-scenario" data-id="${esc(s.id)}">Renombrar</button><button class="text-button" data-action="delete-scenario" data-id="${esc(s.id)}">Quitar</button></div></article>`).join('')}</div>`:'<section class="panel empty"><h2>Todavía no guardaste escenarios</h2><p>Prepará tu once o elegí una propuesta y guardala desde el formulario.</p></section>'}
    ${scenarios.length>=2?`<section class="panel"><h2>Comparar dos escenarios</h2><div class="planning-controls">${['left','right'].map((side,i)=>`<label>Escenario ${i+1}<select id="scenario-${side}" data-scenario-side="${side}">${scenarios.map((s,index)=>option(s.id,s.name,state.scenarioSelection?.[side]||scenarios[i]?.id)).join('')}</select></label>`).join('')}<button class="button" data-action="compare-scenarios" ${state.scenariosBusy?'disabled':''}>${state.scenariosBusy?'Recalculando…':'Comparar con la partida actual'}</button></div><p>Los dos escenarios usan el guardado actual. Un once incompleto queda pendiente y no recibe una puntuación inventada.</p>${scenarioComparison(state.scenarioResults)}</section>`:''}`;
}

export function scenarioComparison(results) {
  if(!results) return '';
  return `<div class="table-scroll"><table><caption>Resultados recalculados · las configuraciones pueden usar roles o estilos distintos</caption><thead><tr><th scope="col">Criterio</th>${results.map(r=>`<th scope="col">${esc(r.name)}</th>`).join('')}</tr></thead><tbody><tr><th scope="row">Encaje combinado /100</th>${results.map(r=>`<td>${r.error?esc(r.error):number(r.result.score)}</td>`).join('')}</tr>${[['in_possession','Con posesión /100'],['out_of_possession','Sin posesión /100']].map(([key,label])=>`<tr><th scope="row">${label}</th>${results.map(r=>`<td>${r.error?'—':number(r.result.lineup.reduce((sum,p)=>sum+p[key].score,0)/r.result.lineup.length)}</td>`).join('')}</tr>`).join('')}<tr><th scope="row">Jugadores del once</th>${results.map(r=>`<td>${r.error?'—':esc(r.result.lineup.map(p=>p.player_name||p.name||r.names?.[p.uid]||p.uid).join(', '))}</td>`).join('')}</tr></tbody></table></div>`;
}

export function observationPair(history, uid, selection={}) {
  selection ||= {};
  const observations = history.filter(h=>h.players.some(p=>p.uid===uid)).sort((a,b)=>String(a.date||'').localeCompare(String(b.date||''))||String(a.recorded_at).localeCompare(String(b.recorded_at)));
  const first = observations.find(h=>h.dataset_id===selection.from)||observations[0];
  const last = observations.find(h=>h.dataset_id===selection.to)||observations.at(-1);
  return {observations,first,last,left:first?.players.find(p=>p.uid===uid),right:last?.players.find(p=>p.uid===uid)};
}

export function historyView(state) {
  const history = state.planning?.history || [];
  const known = new Map(history.flatMap(h=>h.players.map(p=>[p.uid,p.name])));
  const uid = state.historySelection?.uid ?? state.data.players[0]?.uid;
  const {observations,first,last,left,right} = observationPair(history,uid,state.historySelection);
  const attribute = state.historySelection?.attribute || 'passing';
  const filenameCounts = observations.reduce((acc, h) => { acc[h.filename] = (acc[h.filename] || 0) + 1; return acc; }, {});
  return header('Evolución de jugadores','Cambios observados entre guardados de esta carrera.')+`
    ${state.planningError?`<p class="notice warning" role="alert">${esc(state.planningError)} <button class="text-button" data-action="retry-planning">Reintentar</button></p>`:''}
    <section class="panel"><div class="planning-controls"><label>Jugador<select id="history-player" data-history="uid">${[...known].map(([id,name])=>option(id,name,uid)).join('')}</select></label><label>Atributo del gráfico<select id="history-attribute" data-history="attribute">${Object.entries(state.data.attributes).map(([id,label])=>option(id,label,attribute)).join('')}</select></label></div>
    ${observations.length?`<figure class="history-chart"><div id="attribute-zoom-chart" class="football-chart" role="img" aria-label="${esc(state.data.attributes[attribute]||attribute)} en ${observations.length} observaciones, escala de 1 a 20"></div><figcaption>${esc(state.data.attributes[attribute]||attribute)} /20. Cada punto representa un guardado; el espacio horizontal indica el orden de observación.</figcaption></figure>`:'<p class="empty">Todavía no hay observaciones de este jugador.</p>'}
    <p class="muted">${observations.length} observaciones · hasta 120 guardados por carrera. Se conservan atributos visibles y familiaridad; no se estima potencial. Los puntos se ordenan por fecha del juego.</p></section>
    ${observations.length<2?'<section class="panel empty"><h2>Falta un segundo guardado para comparar</h2><p>El historial se registra automáticamente al importar. Volvé a guardar en FM e importá la partida cuando quieras observar cambios.</p></section>':`
      <section class="panel"><h2>Comparar observaciones</h2><div class="planning-controls">${[['from','Desde',first],['to','Hasta',last]].map(([key,label,selected])=>`<label>${label}<select id="history-${key}" data-history="${key}">${observations.map(h=>option(h.dataset_id,`${date(h.date)} · ${h.filename}${filenameCounts[h.filename]>1?' ('+h.dataset_id.slice(0,6)+')':''}`,selected?.dataset_id)).join('')}</select></label>`).join('')}</div>
      ${first?.dataset_id===last?.dataset_id?'<p class="notice">Seleccionaste la misma observación. Las diferencias serán cero.</p>':''}
      ${first?.engine_version!==last?.engine_version?'<p class="notice">Las versiones del motor son distintas. Esta comparación usa atributos originales, sin mezclar puntuaciones calculadas con fórmulas diferentes.</p>':''}
      ${first?.date===last?.date&&first?.dataset_id!==last?.dataset_id?'<p class="notice warning">Estos guardados tienen la misma fecha del juego. Pueden pertenecer a ramas distintas de la carrera; verificá su origen.</p>':''}
      <p>${esc(date(first?.date))} → ${esc(date(last?.date))}. Las diferencias muestran el segundo guardado menos el primero.</p></section>
      ${attributeTable(state.data.attributes,left,right)}
      <section class="panel"><h2>Familiaridad posicional</h2><div class="table-scroll"><table><thead><tr><th scope="col">Puesto</th><th scope="col" class="num">Desde /20</th><th scope="col" class="num">Hasta /20</th><th scope="col" class="num">Cambio</th></tr></thead><tbody>${[...new Set([...Object.keys(left?.positions||{}),...Object.keys(right?.positions||{})])].map(key=>{const a=left?.positions[key],b=right?.positions[key];return `<tr><th scope="row">${esc(pos(key))}</th><td class="num">${number(a,0)}</td><td class="num">${number(b,0)}</td><td class="num">${delta(a==null||b==null?null:b-a)}</td></tr>`;}).join('')}</tbody></table></div></section>`}`;
}

export function historyChart(observations, uid, attribute, label) {
  const values = observations.map((h,index)=>({h,index,value:h.players.find(p=>p.uid===uid)?.attributes?.[attribute]})).filter(p=>Number.isFinite(p.value));
  if(!values.length) return '<p class="empty">Atributo no disponible en estas observaciones.</p>';
  const points=values.map(p=>({...p,x:48+(observations.length===1?.5:p.index/(observations.length-1))*664,y:220-(p.value-1)/19*184}));
  return `<figure class="history-chart"><svg viewBox="0 0 760 260" role="img" aria-label="${esc(label)} en ${points.length} observaciones, escala de 1 a 20"><title>${esc(label)} · atributos observados</title>${[1,5,10,15,20].map(v=>`<line x1="48" x2="712" y1="${220-(v-1)/19*184}" y2="${220-(v-1)/19*184}" class="chart-grid"/><text x="30" y="${224-(v-1)/19*184}">${v}</text>`).join('')}<polyline points="${points.map(p=>`${p.x},${p.y}`).join(' ')}" class="chart-series"/>${points.map(p=>`<circle cx="${p.x}" cy="${p.y}" r="4"><title>${esc(date(p.h.date))}: ${p.value}/20 · ${esc(p.h.filename)}</title></circle>`).join('')}<text x="48" y="246">${esc(date(observations[0].date))}</text><text x="712" y="246" text-anchor="end">${esc(date(observations.at(-1).date))}</text></svg><figcaption>${esc(label)} /20. Cada punto representa un guardado; el espacio horizontal indica el orden de observación.</figcaption></figure>`;
}

export function legacyScoutingDialog(value) {
  return `<h2 id="dialog-title">Revisar ojeo anterior</h2><p>Estos datos no tienen una carrera ni fecha verificables. Vinculalos solamente si reconocés que pertenecen a la carrera actual. Conservarán su origen como vinculación manual.</p><div class="table-scroll"><table><thead><tr><th scope="col">Jugador</th><th scope="col">Club registrado</th></tr></thead><tbody>${value.players.slice(0,30).map(p=>`<tr><td>${esc(p.name)}</td><td>${esc(p.club_name)}</td></tr>`).join('')}</tbody></table></div><p>${value.players.length} jugadores${value.players.length>30?' · se muestran los primeros 30':''}.</p>${value.players.length?`<button class="button primary" data-action="link-scouting" data-source="${esc(value.source_id)}">Vincular a esta carrera</button>`:'<p>No encontramos datos anteriores.</p>'}`;
}
