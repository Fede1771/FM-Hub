import {esc} from './format.js';
import {api} from './api.js';

// Visual palettes, not kit data read from FM. Match complete aliases to avoid
// confusing clubs such as Manchester United/City or Barcelona/Barcelona SC.
const PALETTES = [
  ['Chelsea|Chelsea FC', '#034694', '#ffffff'],
  ['Liverpool|Liverpool FC', '#c8102e', '#f6eb61'],
  ['Arsenal|Arsenal FC', '#db0007', '#ffffff'],
  ['Manchester United|Man Utd', '#da291c', '#ffe500'],
  ['Manchester City|Man City', '#6cabdd', '#ffffff'],
  ['Tottenham|Tottenham Hotspur|Spurs', '#ffffff', '#132257'],
  ['Brighton|Brighton & Hove Albion', '#0057b8', '#ffffff'],
  ['Newcastle|Newcastle United', '#ffffff', '#272727'],
  ['Everton', '#003399', '#ffffff'],
  ['Aston Villa|West Ham|West Ham United|Burnley', '#7a263a', '#95bfe5'],
  ['Brentford|Sunderland|Southampton', '#d71920', '#ffffff'],
  ['Fulham', '#ffffff', '#202020'],
  ['Crystal Palace', '#1b458f', '#c41230'],
  ['Nottingham Forest|Nottm Forest|Bournemouth|AFC Bournemouth', '#df1626', '#ffffff'],
  ['Wolves|Wolverhampton Wanderers', '#fdb913', '#202020'],
  ['Leeds|Leeds United', '#ffffff', '#ffcd00'],
  ['Leicester|Leicester City', '#003090', '#fdbb30'],
  ['Real Madrid|Real Madrid C.F.', '#ffffff', '#d8b558'],
  ['Barcelona|FC Barcelona|F.C. Barcelona', '#004d98', '#a50044'],
  ['Atlético de Madrid|Atlético Madrid|Atletico Madrid|Atlético', '#cb3524', '#ffffff'],
  ['Real Betis|Betis', '#00954c', '#ffffff'],
  ['Sevilla|Sevilla FC|Athletic Club|Athletic Bilbao', '#d71920', '#ffffff'],
  ['Real Sociedad', '#0067b1', '#ffffff'],
  ['Valencia|Valencia CF', '#ffffff', '#e87722'],
  ['Villarreal|Villarreal CF', '#ffe600', '#005ca9'],
  ['Bayern|Bayern Munich|Bayern München|FC Bayern München', '#dc052d', '#0066b2'],
  ['Dortmund|Borussia Dortmund', '#fde100', '#202020'],
  ['Bayer Leverkusen|Bayer 04 Leverkusen', '#e32221', '#202020'],
  ['Schalke|Schalke 04|FC Schalke 04', '#004b9c', '#ffffff'],
  ['Juventus', '#ffffff', '#222222'],
  ['Milan|AC Milan|A.C. Milan', '#d71920', '#222222'],
  ['Inter|Inter Milan|Internazionale', '#0068a8', '#222222'],
  ['Napoli|SSC Napoli', '#008cce', '#ffffff'],
  ['Roma|AS Roma', '#8e1f2f', '#f0bc42'],
  ['Lazio|SS Lazio', '#87d8f7', '#ffffff'],
  ['Fiorentina', '#6c2a8c', '#ffffff'],
  ['Atalanta', '#1e71b8', '#222222'],
  ['Paris Saint-Germain|Paris Saint Germain|PSG', '#004170', '#da291c'],
  ['Marseille|Olympique de Marseille|OM', '#009fda', '#ffffff'],
  ['Lyon|Olympique Lyonnais|OL', '#1746a2', '#da291c'],
  ['Monaco|AS Monaco', '#e51b22', '#ffffff'],
  ['Ajax|AFC Ajax', '#d2122e', '#ffffff'],
  ['PSV|PSV Eindhoven|Feyenoord', '#da291c', '#ffffff'],
  ['Porto|FC Porto', '#0050a4', '#ffffff'],
  ['Benfica|SL Benfica', '#e83030', '#ffffff'],
  ['Sporting|Sporting CP', '#008057', '#ffffff'],
  ['Boca|Boca Juniors|Club Atlético Boca Juniors', '#003c87', '#f7ca18'],
  ['River|River Plate|Club Atlético River Plate', '#e21b2d', '#ffffff'],
  ['Racing|Racing Club|Racing Club de Avellaneda', '#6cace4', '#ffffff'],
  ['Independiente|Club Atlético Independiente', '#d71920', '#ffffff'],
  ['San Lorenzo|San Lorenzo de Almagro', '#174a8b', '#c72035'],
  ['Vélez|Vélez Sarsfield', '#ffffff', '#174a8b'],
  ['Estudiantes|Estudiantes de La Plata', '#d71920', '#ffffff'],
  ['Gimnasia|Gimnasia y Esgrima La Plata|Gimnasia y Esgrima de La Plata', '#ffffff', '#123c76'],
  ['Rosario Central', '#174a8b', '#f4ca23'],
  ["Newell's|Newell's Old Boys|Newells Old Boys", '#d71920', '#222222'],
  ['Talleres|Talleres de Córdoba', '#174a8b', '#ffffff'],
  ['Belgrano|Belgrano de Córdoba', '#69bfe8', '#ffffff'],
  ['Lanús', '#7c263a', '#ffffff'],
  ['Banfield', '#008057', '#ffffff'],
  ['Defensa y Justicia', '#008057', '#f4ca23'],
  ['Huracán|Argentinos Juniors|Unión|Unión de Santa Fe', '#da291c', '#ffffff'],
  ['Peñarol', '#f4ca23', '#222222'],
  ['Nacional|Club Nacional de Football', '#ffffff', '#194b93'],
  ['Flamengo|CR Flamengo', '#ce1b2a', '#222222'],
  ['Palmeiras|SE Palmeiras', '#00804a', '#ffffff'],
  ['Corinthians|Santos|Santos FC|Botafogo', '#ffffff', '#222222'],
  ['Fluminense', '#7c263a', '#00804a'],
  ['São Paulo|São Paulo FC', '#e5222c', '#ffffff'],
  ['Grêmio', '#009fe3', '#222222'],
];
const normalize = name => String(name||'').normalize('NFD').replace(/[\u0300-\u036f]/g,'').toLowerCase().replace(/[^\p{L}\p{N}]/gu,'');
const colorsByName = new Map(PALETTES.flatMap(([names,primary,secondary])=>names.split('|').map(name=>[normalize(name),{primary,secondary}])));
const PREFIX = 'touchline:club-colors:';
const ONLINE = PREFIX+'online';
const RESOLVED = 'touchline:club-palette:';
const colorsById = new Map([[93, colorsByName.get(normalize('Racing Club'))]]);
const validColor = value => typeof value==='string'&&/^#[0-9a-f]{6}$/i.test(value);
const rgb = hex => [1,3,5].map(i=>parseInt(hex.slice(i,i+2),16));
const mix = (a,b,amount) => '#'+rgb(a).map((v,i)=>Math.round(v*(1-amount)+rgb(b)[i]*amount).toString(16).padStart(2,'0')).join('');
function luminance(hex) {
  const [r,g,b]=rgb(hex).map(v=>{v/=255;return v<=.04045?v/12.92:((v+.055)/1.055)**2.4;});
  return .2126*r+.7152*g+.0722*b;
}
export function contrast(a,b) {const x=luminance(a),y=luminance(b);return (Math.max(x,y)+.05)/(Math.min(x,y)+.05);}
function readable(color,background) {
  for(let i=0;i<=20;i++){const candidate=mix(color,'#ffffff',i/20);if(contrast(candidate,background)>=7)return candidate;}
  return '#ffffff';
}
export function knownPalette(data) {return colorsById.get(data?.club_uid)||colorsByName.get(normalize(data?.club))||null;}
export function automaticPalette(data) {
  if(!data?.club)return null;
  const known=knownPalette(data);if(known)return {...known,source:'local'};
  let hash=2166136261;for(const c of String(data.club_uid??normalize(data.club))){hash^=c.charCodeAt(0);hash=Math.imul(hash,16777619)>>>0;}
  const h=hash%360,s=.6,l=.4,a=s*Math.min(l,1-l);
  const primary='#'+[0,8,4].map(n=>{const k=(n+h/30)%12;return Math.round(255*(l-a*Math.max(-1,Math.min(k-3,9-k,1)))).toString(16).padStart(2,'0');}).join('');
  return {primary,secondary:'#ffffff',source:'generated'};
}
export function clubKey(data) {return data?.club?(PREFIX+(Number.isSafeInteger(data.club_uid)?data.club_uid:normalize(data.club))):null;}
export function themeTokens(palette) {
  if(!palette||!validColor(palette.primary)||!validColor(palette.secondary))return null;
  const p=palette.primary,bg=mix('#090f17',p,.08),panel=mix('#14202b',p,.13);
  // Account for selected navigation and brighter raised controls, too.
  const selected=mix(panel,p,.14),raised=mix('#233344',p,.16);
  const brightest=luminance(selected)>luminance(raised)?selected:raised;
  const accent=readable(p,brightest);
  // Leave contrast headroom for secondary labels on tinted surfaces.
  const muted=contrast('#adbbc9',brightest)>=5.5?'#adbbc9':readable('#adbbc9',brightest);
  return {'--club-primary':p,'--club-secondary':palette.secondary,'--bg':bg,'--panel':panel,
    '--club-primary-ink':contrast(p,'#ffffff')>contrast(p,'#102030')?'#ffffff':'#102030',
    '--surface':mix('#15222f',p,.14),'--raised':raised,'--line':mix('#425262',p,.22),'--border':mix('#425262',p,.22),
    '--muted':muted,'--text-muted':muted,'--accent':accent,'--accent-ink':contrast(accent,'#102030')>=4.5?'#102030':'#ffffff',
    '--club-accent-hover':mix(accent,'#ffffff',.14),'--club-accent-active':mix(accent,bg,.08),
    '--club-selected':selected,'--club-input':mix(bg,panel,.45),'--club-aside':mix(bg,panel,.4),
    '--club-secondary-ink':readable(palette.secondary,panel)};
}

export function clubThemeController({state,render,toast,showDialog}) {
  const cache=new Map(),remote=new Map(),requests=new Map();let applied=[],onlineMemory=true;
  const identity=data=>clubKey(data)+':'+normalize(data?.club);
  function onlineEnabled(){try{return localStorage.getItem(ONLINE)!=='0';}catch{return onlineMemory;}}
  function remembered(data){
    const key=identity(data);if(remote.has(key))return remote.get(key);
    try{const value=JSON.parse(localStorage.getItem(RESOLVED+key)||'null');if(value?.status==='found'&&validColor(value.primary)&&validColor(value.secondary)){remote.set(key,value);return value;}}catch{}
    return null;
  }
  function automatic(data){const result=remembered(data);return result?.status==='found'&&validColor(result.primary)&&validColor(result.secondary)?result:automaticPalette(data);}
  function read(data) {
    const key=clubKey(data);if(!key)return null;
    if(cache.has(key))return cache.get(key);
    let value=null;try{value=JSON.parse(localStorage.getItem(key)||'null');}catch{}
    if(!value||!['classic','custom'].includes(value.mode)||(value.mode==='custom'&&(!validColor(value.primary)||!validColor(value.secondary))))value=null;
    cache.set(key,value);return value;
  }
  let lastAppliedSig=null;
  function apply(data) {
    const choice=read(data),palette=choice?.mode==='classic'?null:choice?.mode==='custom'?choice:automatic(data);
    const tokens=data?themeTokens(palette):null,root=document.documentElement;
    const mode=tokens?(choice?.mode==='custom'?'custom':'auto'):'';
    const sig=tokens?mode+'|'+JSON.stringify(tokens):'';
    if(sig===lastAppliedSig)return;
    lastAppliedSig=sig;
    for(const key of applied)root.style.removeProperty(key);applied=[];
    delete root.dataset.clubTheme;
    if(tokens){for(const [key,value] of Object.entries(tokens))root.style.setProperty(key,value);applied=Object.keys(tokens);root.dataset.clubTheme=mode;}
  }
  function preview(form) {
    const mode=form.elements.mode.value;
    for(const name of ['primary','secondary'])form.elements[name].disabled=mode!=='custom';
    const palette=mode==='classic'?{primary:'#aef0d1',secondary:'#edf4f8'}:mode==='custom'?{primary:form.elements.primary.value,secondary:form.elements.secondary.value}:automatic(state.data);
    if(mode==='auto'){form.elements.primary.value=palette.primary;form.elements.secondary.value=palette.secondary;}
    const swatch=form.querySelector('.club-theme-preview');
    swatch.style.setProperty('--preview-primary',palette.primary);swatch.style.setProperty('--preview-secondary',palette.secondary);
    const result=remote.get(identity(state.data)),loading=requests.has(identity(state.data));
    const note=mode!=='auto'?'Tu elección se conserva sólo para este club.':loading?'Buscando los colores reales en Internet…':palette.source==='generated'?'Paleta provisional generada para este club. '+(result?.status==='unavailable'?'No se pudo completar la consulta.':result?.status==='not_found'?'No se encontró una coincidencia inequívoca con colores disponibles.':'Todavía no hay colores consultados.'):'Colores de '+(palette.source==='local'?'la referencia local':palette.source)+(palette.secondary_adapted?' · color secundario adaptado para contraste':'')+'.';
    form.querySelector('.club-theme-help').textContent=note+(palette.stale?' Se conservan los últimos colores guardados porque no se pudo actualizarlos.':'')+' El fondo permanece oscuro y los avisos conservan sus colores.';
    const source=form.querySelector('.club-theme-source');source.replaceChildren();
    if(mode==='auto'&&palette.status==='found'){
      try{const url=new URL(palette.source_url);if(url.protocol==='https:'&&['www.espn.com','www.thesportsdb.com'].includes(url.hostname)){const link=document.createElement('a');link.href=url.href;link.textContent='Ver fuente: '+palette.source;link.target='_blank';link.rel='noreferrer';source.append(link);}}catch{}
    }
    form.querySelector('[data-action="refresh-club-theme"]').disabled=loading||!form.elements.online.checked;
  }
  function open() {
    if(!state.data)return;
    const choice=read(state.data),palette=choice?.mode==='custom'?choice:automatic(state.data);
    showDialog(`<h2 id="dialog-title">Colores de ${esc(state.data.club)}</h2><p>Personalizá la apariencia de este club. La elección se conserva al volver a abrir la app y al importar otro guardado del mismo equipo.</p><form id="club-theme-form"><label>Apariencia<select name="mode" id="club-theme-mode">${[['auto','Automática según el club'],['custom','Elegir los colores'],['classic','FM Hub clásico']].map(([id,label])=>`<option value="${id}" ${(choice?.mode||'auto')===id?'selected':''}>${label}</option>`).join('')}</select></label><div class="club-theme-fields"><label>Color principal<input type="color" name="primary" id="club-theme-primary" value="${palette.primary}"></label><label>Color secundario<input type="color" name="secondary" id="club-theme-secondary" value="${palette.secondary}"></label></div><div class="club-theme-preview" aria-hidden="true"><span></span><span></span></div><p class="club-theme-help"></p><div class="actions"><button class="button primary" type="submit">Guardar colores</button><button class="text-button" type="button" data-action="reset-club-theme">Volver a automático</button></div></form>`);
    const form=document.getElementById('club-theme-form');
    const controls=document.createElement('div');controls.className='club-theme-network';
    controls.innerHTML=`<label class="check"><input type="checkbox" name="online" ${onlineEnabled()?'checked':''}> Buscar colores reales en Internet</label><p class="muted">Se consulta únicamente el nombre público del club. No se envían partidas, jugadores, rutas ni datos del manager. Los resultados se guardan en esta PC.</p><button class="button" type="button" data-action="refresh-club-theme">Buscar colores en Internet</button><p class="club-theme-source"></p>`;
    form.querySelector('.club-theme-help').after(controls);preview(form);
  }
  function save(form,reset=false) {
    const key=clubKey(state.data);if(!key)return;
    const mode=reset?'auto':form.elements.mode.value;
    if(!['auto','classic','custom'].includes(mode))return;
    const choice=mode==='auto'?null:mode==='classic'?{mode}:{mode,primary:form.elements.primary.value,secondary:form.elements.secondary.value};
    if(choice?.mode==='custom'&&(!validColor(choice.primary)||!validColor(choice.secondary)))return;
    let persisted=true;onlineMemory=reset?onlineEnabled():form.elements.online.checked;
    try{if(choice)localStorage.setItem(key,JSON.stringify(choice));else localStorage.removeItem(key);if(!reset)localStorage.setItem(ONLINE,onlineMemory?'1':'0');}catch{persisted=false;}
    cache.set(key,choice);apply(state.data);document.getElementById('dialog').close();render();
    if(!onlineMemory)stop();else lookup(state.data);
    toast(persisted?'Colores aplicados a '+state.data.club+'.':'Colores aplicados. No se pudieron guardar en este dispositivo.',!persisted);
  }
  function storage(event) {
    if(event.key===null){cache.clear();render();}
    else if(event.key===ONLINE){if(!onlineEnabled())stop();else lookup(state.data);}
    else if(event.key.startsWith(RESOLVED)){remote.delete(event.key.slice(RESOLVED.length));if(event.key===RESOLVED+identity(state.data)&&state.data)update(state.data);}
    else if(event.key.startsWith(PREFIX)){cache.delete(event.key);if(event.key===clubKey(state.data))render();}
  }
  function update(data){if(state.data?.id===data.id&&identity(state.data)===identity(data)){apply(state.data);const form=document.getElementById('club-theme-form');if(form)preview(form);}}
  async function lookup(data,force=false,permit=false){
    if(!data||(!permit&&!onlineEnabled())||(!force&&(read(data)||knownPalette(data))))return;
    const key=identity(data),saved=remembered(data);
    if(requests.has(key)||(!force&&saved&&saved.expires_at*1000>Date.now()))return;
    const controller=new AbortController();requests.set(key,{controller,dataset:data.id});update(data);
    try{
      const result=await api('/api/club-colors',{method:'POST',body:{dataset_id:data.id,career_id:data.career_id,refresh:force},signal:controller.signal,timeout:20000});
      if(!controller.signal.aborted&&result.dataset_id===data.id&&result.club_uid===data.club_uid){
        const value=result.status!=='found'&&saved?.status==='found'?{...saved,stale:true,expires_at:Date.now()/1000+300}:result;
        remote.set(key,value);
        if(value.status==='found'&&validColor(value.primary)&&validColor(value.secondary)){try{localStorage.setItem(RESOLVED+key,JSON.stringify(value));}catch{}}
      }
    }catch(error){if(!controller.signal.aborted&&error.status!==409)remote.set(key,saved?.status==='found'?{...saved,stale:true,expires_at:Date.now()/1000+300}:{status:'unavailable',expires_at:Date.now()/1000+300});}
    finally{if(requests.get(key)?.controller===controller)requests.delete(key);update(data);}
  }
  function load(data){for(const [key,r] of requests)if(!data||key!==identity(data)||r.dataset!==data.id){r.controller.abort();requests.delete(key);}if(data)lookup(data);}
  function refresh(){const form=document.getElementById('club-theme-form');if(form?.elements.online.checked)lookup(state.data,true,true);}
  function stop(){for(const r of requests.values())r.controller.abort();requests.clear();}
  return {apply,open,save,preview,storage,load,refresh,stop};
}
