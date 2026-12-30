import {esc,number,date} from './format.js';
import {loadScript,loadStylesheet} from './vendor-loader.js';

let mountToken=0,charts=[],grid=null,gridReady=false,observer=null,owner=null,mountedId=null,mountedCareer=null,mountedLayout=null,extraGrid=null,extraReady=false,extraKey=null;
function themePalette() {
  const styles=globalThis.getComputedStyle?getComputedStyle(document.documentElement):null;
  const read=(name,fallback)=>styles?.getPropertyValue(name)?.trim()||fallback;
  const accent=read('--accent','#75dba8');
  return {
    accent,
    text:read('--text','#edf4f8'),
    muted:read('--muted','#adbbc9'),
    line:read('--line','#314b54'),
    panel:read('--panel','#11222b'),
    colors:[accent,'#fbac79','#92b7ff','#c7a4fb'],
    reduced:Boolean(globalThis.matchMedia?.('(prefers-reduced-motion: reduce)')?.matches),
  };
}
export function gridConfig() {
  if(!grid||!gridReady)return owner?.marketLayout||null;
  return {columns:grid.getColumnLayout(),sorters:grid.getSorters().map(s=>({column:s.field,dir:s.dir})),filters:grid.getFilters(),headers:headerValues(grid)};
}
function headerValues(table) {return table.getColumns().map(c=>({field:c.getField(),value:c.getElement().querySelector('.tabulator-header-filter input')?.value||''})).filter(x=>x.value);}
export function disposeWidgets() {
  mountToken++;
  if(owner&&gridReady&&owner.data?.id===mountedId&&owner.data?.career_id===mountedCareer&&owner.marketLayout===mountedLayout)owner.marketLayout=gridConfig();
  observer?.disconnect();observer=null;
  for(const c of charts)c.dispose();charts=[];
  gridReady=false;grid?.destroy();grid=null;owner=null;
  if(extraGrid&&extraReady){try{localStorage.setItem(extraKey,JSON.stringify({columns:extraGrid.getColumnLayout(),sorters:extraGrid.getSorters().map(s=>({column:s.field,dir:s.dir})),filters:extraGrid.getFilters(),headers:headerValues(extraGrid)}));}catch{}}
  extraReady=false;extraGrid?.destroy();extraGrid=null;
}
function chart(id,options) {
  const el=document.getElementById(id);if(!el||!globalThis.echarts)return;
  const theme=themePalette();
  const instance=echarts.init(el,null,{renderer:'svg'});charts.push(instance);
  instance.setOption({
    backgroundColor:'transparent',
    color:theme.colors,
    animationDuration:theme.reduced?0:320,
    animationEasing:'cubicOut',
    textStyle:{color:theme.text,fontFamily:'Segoe UI, Inter, Arial, sans-serif'},
    tooltip:{
      trigger:'axis',
      renderMode:'richText',
      backgroundColor:'rgba(13, 23, 33, 0.94)',
      borderColor:theme.line,
      borderWidth:1,
      textStyle:{color:theme.text},
      axisPointer:{type:'line',lineStyle:{color:theme.muted,type:'dashed',width:1}},
    },
    legend:{textStyle:{color:theme.muted},itemWidth:12,itemHeight:8},
    ...options,
  });
}
function line(x,series,extra={}) {
  const theme=themePalette();
  const splitLine={lineStyle:{color:'rgba(173, 187, 201, 0.14)',type:'dashed'}};
  return {
    grid:{left:55,right:20,top:55,bottom:80},
    xAxis:{type:'category',data:x,axisLine:{lineStyle:{color:theme.line}},axisLabel:{color:theme.muted,hideOverlap:true}},
    yAxis:{type:'value',min:0,axisLabel:{color:theme.muted},splitLine},
    dataZoom:[{type:'inside'},{type:'slider',height:20,bottom:12,borderColor:theme.line,fillerColor:'rgba(174, 240, 209, 0.12)',textStyle:{color:theme.muted}}],
    series:series.map(s=>({type:'line',smooth:false,symbol:'rect',symbolSize:6,showSymbol:true,connectNulls:false,...s})),
    ...extra,
  };
}
function usageScatter(xName,yName,points,yLimits={},xMin=0,weighted=false) {
  const theme=themePalette();
  const axis={axisLabel:{color:theme.muted},axisLine:{lineStyle:{color:theme.line}},splitLine:{lineStyle:{color:'rgba(173, 187, 201, 0.14)',type:'dashed'}}};
  return {tooltip:{trigger:'item'},grid:{left:52,right:18,top:20,bottom:63,containLabel:true},
    xAxis:{...axis,type:'value',name:xName,nameLocation:'middle',nameGap:32,nameTextStyle:{color:theme.muted},min:xMin},
    yAxis:{...axis,...yLimits,type:'value',name:yName,nameLocation:'middle',nameGap:38,nameTextStyle:{color:theme.muted}},
    series:[{type:'scatter',data:points,symbolSize:weighted?(_,params)=>Math.min(22,7+4*Math.sqrt(params.data.ratingSample||1)):10,itemStyle:{color:theme.accent,opacity:0.85}}]};
}
const safeText=cell=>{const span=document.createElement('span');span.textContent=cell.getValue()??'—';return span;};
function supportFilterInput(element) {
  // Tabulator listens to keyup/change. Also support paste and mobile input events.
  element.addEventListener('input',event=>{
    if(event.target.closest('.tabulator-header-filter'))event.target.dispatchEvent(new KeyboardEvent('keyup',{bubbles:true,key:'Unidentified'}));
  });
}
export async function mountWidgets(state) {
  const token=++mountToken;
  owner=state;
  mountedId=state.data.id;mountedCareer=state.data.career_id;mountedLayout=state.marketLayout;
  if(['squad','academy','loans','contracts'].includes(state.view))advancedRoster(state,token);
  const needsCharts=(state.view==='performance'&&state.performance)||(state.view==='scouting'&&state.marketResult)||(state.view==='comparison'&&state.comparisonResult)||(state.view==='history');
  const needsMarketGrid=state.view==='scouting'&&state.marketResult&&document.getElementById('market-grid');
  try {
    const loads=[];
    if(needsCharts&&!globalThis.echarts)loads.push(loadScript('/vendor/echarts.min.js'));
    if(needsMarketGrid&&!globalThis.Tabulator){loads.push(loadStylesheet('/vendor/tabulator.min.css'));loads.push(loadScript('/vendor/tabulator.min.js'));}
    if(loads.length)await Promise.all(loads);
  } catch { return; }
  if(token!==mountToken||!state.data)return;
  const theme=themePalette();
  if(state.view==='performance'&&state.performance) {
    const rows=state.performance.matches;
    chart('performance-chart',line(rows.map(r=>`${date(r.date)} · ${r.opponent}`),[
      {name:'xG a favor',data:rows.map(r=>r.metrics.xg_for)},
      {name:'xG rival',data:rows.map(r=>r.metrics.xg_against)},
      {name:'Goles a favor',data:rows.map(r=>r.goals_for),lineStyle:{type:'dashed'}}],{legend:{data:['xG a favor','xG rival','Goles a favor'],top:0,left:0,right:0,type:'scroll',textStyle:{color:theme.muted}}}));
    const players=state.performance.players||[];
    const rated=players.filter(p=>p.minutes>0&&p.rating!=null);
    const minRating=rated.length?Math.max(0,Math.floor(Math.min(...rated.map(p=>p.rating))*2)/2-0.5):0;
    const maxRating=rated.length?Math.min(10,Math.ceil(Math.max(...rated.map(p=>p.rating))*2)/2+0.5):10;
    chart('rating-minutes-chart',usageScatter('Minutos','Nota media /10',rated.map(p=>({name:`${p.name} · ${p.rating_sample} notas`,ratingSample:p.rating_sample,value:[p.minutes,p.rating]})),{min:minRating,max:maxRating},0,true));
    chart('age-minutes-chart',usageScatter('Edad (años)','Minutos',players.filter(p=>p.minutes>0&&Number.isInteger(p.age)&&p.age>=12&&p.age<=65).map(p=>({name:p.name,value:[p.age,p.minutes]})),{},12));
  }
  if(state.view==='scouting'&&state.marketResult) {
    const rows=state.marketResult.rows;
    const numericCols=['age','score','similarity','transfer_value','wage','uid'];
    if(document.getElementById('market-grid')&&globalThis.Tabulator) {
      supportFilterInput(document.getElementById('market-grid'));
      const fields=[['uid','ID FM',100],['name','Jugador',190],['club_name','Club',170],['age','Edad',90],['position_primary','Puesto',100],['best_role','Rol',190],['score','Encaje CP',110],['similarity','Similitud /100',130],['transfer_value','Valor',145],['wage','Salario semanal',150]];
      const config=state.marketLayout||{};
      grid=new Tabulator('#market-grid',{data:rows,index:'uid',layout:'fitDataFill',height:450,movableColumns:true,
        placeholder:'No hay perfiles para estos filtros.',pagination:true,paginationMode:'local',paginationSize:30,
        columnDefaults:{headerFilter:'input',headerFilterPlaceholder:'Filtrar…',formatter:safeText},
        initialSort:config.sorters||[{column:state.marketResult.similarity?'similarity':'score',dir:'desc'}],initialFilter:config.filters||[],initialHeaderFilter:config.headers||[],
        columns:fields.map(([field,title,width])=>({field,title,width,visible:field==='uid'?false:state.marketColumns?.[field]!==false,
          hozAlign:numericCols.includes(field)?'right':'left',
          headerHozAlign:numericCols.includes(field)?'right':'left',
          sorter:numericCols.includes(field)?'number':'string',
          formatter:['score','similarity','transfer_value','wage'].includes(field)?cell=>number(cell.getValue(),field==='score'?1:0):safeText}))});
      grid.on('tableBuilt',()=>{gridReady=true;if(config.columns?.length)grid.setColumnLayout(config.columns);});
    }
    const points=rows.filter(r=>r.wage!=null&&r.score!=null).map(r=>({name:r.name,value:[r.wage,r.score]}));
    const currency=state.data?.currency||'';
    chart('market-chart',{tooltip:{trigger:'item',renderMode:'richText',backgroundColor:'rgba(13, 23, 33, 0.94)',borderColor:theme.line,textStyle:{color:theme.text}},grid:{left:60,right:20,bottom:65,top:20},
      xAxis:{type:'value',name:currency?`Salario semanal (${currency})`:'Salario semanal',nameLocation:'middle',nameGap:35,nameTextStyle:{color:theme.muted},axisLabel:{color:theme.muted},splitLine:{lineStyle:{color:'rgba(173, 187, 201, 0.12)',type:'dashed'}}},
      yAxis:{type:'value',name:'Encaje CP /100',min:0,max:100,nameTextStyle:{color:theme.muted},axisLabel:{color:theme.muted},splitLine:{lineStyle:{color:'rgba(173, 187, 201, 0.12)',type:'dashed'}}},
      dataZoom:[{type:'inside',xAxisIndex:0},{type:'slider',xAxisIndex:0,height:18,bottom:8,borderColor:theme.line,fillerColor:'rgba(174, 240, 209, 0.12)',textStyle:{color:theme.muted}}],series:[{type:'scatter',data:points,symbolSize:9,itemStyle:{opacity:0.85}}]});
  }
  if(state.view==='comparison'&&state.comparisonResult) {
    const result=state.comparisonResult;
    const attrs=[...new Set([...result.specs.ip.key_attributes,...result.specs.oop.key_attributes])].slice(0,8);
    const container=document.createElement('section');container.className='panel';container.innerHTML='<h2>Atributos clave del rol</h2><figure class="comparison-chart"><div id="role-radar" class="football-chart" role="img" aria-label="Comparación horizontal de atributos visibles"></div><figcaption>Escala 0–20. Atributos ponderados en al menos uno de los roles elegidos.</figcaption></figure>';
    document.querySelector('#content')?.append(container);
    chart('role-radar',{tooltip:{trigger:'axis',axisPointer:{type:'shadow'},renderMode:'richText',backgroundColor:'rgba(13, 23, 33, 0.94)',borderColor:theme.line,textStyle:{color:theme.text}},
      legend:{data:result.players.map(p=>p.name),textStyle:{color:theme.muted},top:0},
      grid:{left:12,right:24,top:36,bottom:24,containLabel:true},
      xAxis:{type:'value',min:0,max:20,axisLabel:{color:theme.muted},splitLine:{lineStyle:{color:'rgba(173, 187, 201, 0.14)',type:'dashed'}}},
      yAxis:{type:'category',data:attrs.map(k=>state.data.attributes[k]||k).reverse(),axisLabel:{color:theme.text},axisLine:{lineStyle:{color:theme.line}}},
      series:result.players.map(p=>({name:p.name,type:'bar',barMaxWidth:14,data:attrs.map(k=>state.byId.get(p.uid)?.attributes[k]??null).reverse()}))});
  }
  if(state.view==='history') {
    const uid=state.historySelection?.uid??state.data.players[0]?.uid,key=state.historySelection?.attribute||'passing';
    const rows=(state.planning?.history||[]).filter(h=>h.players.some(p=>p.uid===uid)).sort((a,b)=>a.date.localeCompare(b.date));
    if(rows.length&&document.getElementById('attribute-zoom-chart')) {
      chart('attribute-zoom-chart',line(rows.map(h=>date(h.date)),[{name:state.data.attributes[key]||key,data:rows.map(h=>h.players.find(p=>p.uid===uid)?.attributes[key]??null)}],{yAxis:{type:'value',min:1,max:20,interval:1,axisLabel:{color:theme.muted},splitLine:{lineStyle:{color:'rgba(173, 187, 201, 0.14)',type:'dashed'}}}}));
    }
  }
  if(charts.length&&globalThis.ResizeObserver){observer=new ResizeObserver(()=>charts.forEach(c=>c.resize()));charts.forEach(c=>observer.observe(c.getDom()));}
}

function advancedRoster(state,token) {
  const section=document.createElement('details');section.className='panel';section.id='advanced-roster';
  section.innerHTML='<summary>Tabla avanzada: filtros, columnas y exportación</summary><p>Filtrá por columna, ordená con Shift y arrastrá los encabezados. La distribución se guarda para esta carrera.</p><div class="column-toggles"></div><div class="advanced-grid"></div><button class="button" type="button">Exportar esta tabla en CSV</button>';
  document.querySelector('#content')?.append(section);
  supportFilterInput(section);
  const alerts=new Map((state.data.contract_alerts||[]).map(r=>[r.player_uid,r]));
  const pool=state.view==='loans'?state.data.loans:state.data.players.filter(p=>state.view==='contracts'||(state.view==='squad'?p.team_slot===state.prefs.primary_slot:p.team_slot!==state.prefs.primary_slot));
  const rows=pool.map(p=>({uid:p.uid,name:p.name,age:p.age,group:state.prefs.labels[p.team_slot]||state.data.slot_labels[p.team_slot],
    positions:(p.natural_positions||[]).join(' / '),score:state.analysis?.profiles[p.uid]?.score??null,
    condition:p.condition,sharpness:p.sharpness,wage:p.contract?.wage,end:p.contract?.end,days:alerts.get(p.uid)?.days_remaining??null,value:p.transfer_value}));
  const fields=[['name','Jugador',190],['age','Edad',90],['group','Grupo',150],['positions','Puestos',120],['score','Encaje CP',115],['condition','Condición %',120],['sharpness','Ritmo %',110],['wage','Salario semanal',150],['end','Fin de contrato',145],['days','Días restantes',135],['value','Valor',140]];
  const numericFields=['age','score','condition','sharpness','wage','days','value'];
  extraKey=`touchline:grid:${state.data.career_id}:${state.view}`;
  let config={};try{config=JSON.parse(localStorage.getItem(extraKey)||'{}');}catch{}
  section.addEventListener('toggle',async()=>{
    if(!section.open||extraGrid)return;
    if(!globalThis.Tabulator){try{await loadScript('/vendor/tabulator.min.js');}catch{return;}}
    if(token!==mountToken||!section.isConnected||extraGrid)return;
    extraGrid=new Tabulator(section.querySelector('.advanced-grid'),{data:rows,index:'uid',height:420,layout:'fitDataFill',movableColumns:true,
      pagination:true,paginationSize:25,columnDefaults:{headerFilter:'input',headerFilterPlaceholder:'Filtrar…',formatter:safeText},
      initialSort:config.sorters||[],initialFilter:config.filters||[],initialHeaderFilter:config.headers||[],columns:fields.map(([field,title,width])=>({field,title,width,
        hozAlign:numericFields.includes(field)?'right':'left',
        headerHozAlign:numericFields.includes(field)?'right':'left',
        sorter:numericFields.includes(field)?'number':'string',
        formatter:field==='name'?cell=>{const b=document.createElement('button');b.className='text-button';b.dataset.player=cell.getRow().getData().uid;b.textContent=cell.getValue();return b;}:safeText}))});
    extraGrid.on('tableBuilt',()=>{extraReady=true;if(config.columns?.length)extraGrid.setColumnLayout(config.columns);});
    for(const [field,title] of fields.slice(1)) {
      const label=document.createElement('label'),box=document.createElement('input');box.type='checkbox';box.checked=config.columns?.find(c=>c.field===field)?.visible!==false;
      box.addEventListener('change',()=>{if(extraReady)box.checked?extraGrid.showColumn(field):extraGrid.hideColumn(field);});label.append(box,document.createTextNode(title));section.querySelector('.column-toggles').append(label);
    }
  });
  section.querySelector('button').addEventListener('click',()=>{
    if(!extraReady)return;
    const quote=v=>'"'+String(v??'').replace(/^[=+@-]/,"'"+'$&').replaceAll('"','""')+'"';
    const csv='\ufeff'+[fields.map(f=>f[1]),...extraGrid.getData('active').map(r=>fields.map(f=>r[f[0]]))].map(r=>r.map(quote).join(';')).join('\r\n');
    const url=URL.createObjectURL(new Blob([csv],{type:'text/csv;charset=utf-8'}));const link=document.createElement('a');link.href=url;link.download='fmhub-tabla.csv';link.click();setTimeout(()=>URL.revokeObjectURL(url),1000);
  });
}
export function toggleColumn(field,visible,state) {state.marketColumns={...state.marketColumns,[field]:visible};if(gridReady)visible?grid.showColumn(field):grid.hideColumn(field);}
export function exportMarketCSV(state,download) {
  const rows=grid&&gridReady?grid.getData('active'):state.marketResult?.rows||[];
  const fields=['uid','name','club_name','age','position_primary','best_role','score','similarity','transfer_value','wage'];
  const quote=v=>'"'+String(v??'').replace(/^[=+@-]/,"'"+'$&').replaceAll('"','""')+'"';
  download('fmhub-mercado.csv','\ufeff'+[fields,...rows.map(r=>fields.map(f=>r[f]))].map(row=>row.map(quote).join(';')).join('\r\n'),'text/csv;charset=utf-8');
}
