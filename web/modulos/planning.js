import {api} from './api.js';
import {esc} from './format.js';
import {reconcile} from './session.js';
import {reconcileCurrentDraft,isDraftComplete} from './current-view.js';
import {defaultComparison,legacyScoutingDialog} from './planning-view.js';

export function planningController({state,render,toast,showDialog,refresh,saveCurrentDraft,loadDataset}) {
  let comparisonVersion=0, scenariosVersion=0;
  const post=(path,body,data=state.data)=>api(path,{method:'POST',body:{...body,dataset_id:data.id,career_id:data.career_id}});
  const current=data=>state.data?.id===data.id&&state.data?.career_id===data.career_id;
  async function load(data) {
    try {
      const value=await post('/api/planning',{action:'record_snapshot'},data);
      if(!current(data))return;
      state.planning=value;state.planningError='';
    } catch(error) {if(current(data))state.planningError='No se pudo cargar o guardar la planificación: '+error.message;}
    if(current(data)&&!['staff','live','scouting','next'].includes(state.view))render();
  }
  async function compare() {
    if(!state.data||!state.comparison)return;
    const version=++comparisonVersion,data=state.data,settings={...state.comparison};
    state.comparisonBusy=true;state.comparisonResult=null;state.comparisonError='';render();
    try {
      const result=await post('/api/compare',settings,data);
      if(version===comparisonVersion&&current(data))state.comparisonResult=result;
    } catch(error){if(version===comparisonVersion&&current(data))state.comparisonError=error.message;}
    finally{if(version===comparisonVersion&&current(data)){state.comparisonBusy=false;render();}}
  }
  function enterComparison(left,right) {
    if(left!=null||!state.comparison)state.comparison=defaultComparison(state,left,right);
    compare();
  }
  async function compareScenarios() {
    const data=state.data,version=++scenariosVersion,scenarios=state.planning?.scenarios||[];
    const selection=state.scenarioSelection||{};
    const chosen=['left','right'].map((side,i)=>scenarios.find(s=>s.id===selection[side])||scenarios[i]);
    if(chosen.some(s=>!s))return;
    state.scenariosBusy=true;state.scenarioResults=null;render();
    const results=await Promise.all(chosen.map(async scenario=>{
      try {
        let result;
        if(scenario.draft){
          const draft=restoreDraft(scenario.draft,data);
          if(!isDraftComplete(draft))throw new Error('Once incompleto: revisá jugadores y roles.');
          result=await post('/api/current-tactic',{...draft,confirmed:true},data);
        }else{
          const prefs=reconcile(data,scenario.preferences);
          if(prefs.formation==='auto')result=(await post('/api/analyze',prefs,data)).tactics[0];
          else result=await post('/api/simulate',prefs,data);
        }
        return {name:scenario.name,result,names:Object.fromEntries(data.players.map(p=>[p.uid,p.name]))};
      }catch(error){return {name:scenario.name,error:error.message};}
    }));
    if(version===scenariosVersion&&current(data)){state.scenarioResults=results;state.scenariosBusy=false;render();}
  }
  function restoreDraft(draft,data) {
    // A saved scenario is an independent plan. It must never silently turn into the
    // newly imported tactic just because the same stored tactic ID still exists.
    const value=structuredClone(draft);
    value.source='scenario';value.stored_id='';value.career_id=data.career_id;
    return reconcileCurrentDraft(data,value);
  }
  async function saveScenario(values) {
    const data=state.data;
    state.planningBusy=true;render();
    try {
      const value=await post('/api/planning',{action:'save_scenario',...values},data);
      if(current(data)){state.planning=value;state.scenarioResults=null;toast('Escenario guardado en esta carrera.');}
    } finally {if(current(data)){state.planningBusy=false;render();}}
  }
  async function applyConfiguration(config) {
    const data=state.data;
    state.prefs=reconcile(data,config.preferences);state.promptDraft=state.prefs.prompt;state.overrideDraft={};
    if(config.draft){state.currentDraft=restoreDraft(config.draft,data);saveCurrentDraft();}
    state.currentResult=null;state.comparisonResult=null;state.scenarioResults=null;
    await refresh();
  }
  async function action(name,button) {
    if(name==='retry-planning'){await load(state.data);return true;}
    if(name==='retry-comparison'){await compare();return true;}
    if(name==='compare-player'){
      document.querySelector('#dialog').close();
      state.comparison=defaultComparison(state,Number(button.dataset.uid),button.dataset.other?Number(button.dataset.other):undefined);
      if(location.hash==='#comparison'){state.view='comparison';enterComparison();}else location.hash='comparison';
      return true;
    }
    if(name==='player-history'){
      document.querySelector('#dialog').close();state.historySelection={uid:Number(button.dataset.uid)};
      if(location.hash==='#history'){state.view='history';render();}else location.hash='history';
      return true;
    }
    const scenario=(state.planning?.scenarios||[]).find(s=>s.id===button?.dataset.id);
    if(name==='load-scenario'&&scenario){
      state.scenarioUndo={career_id:state.data.career_id,preferences:structuredClone(state.prefs),draft:structuredClone(state.currentDraft)};
      try{localStorage.setItem('touchline:scenario-undo:'+state.data.career_id,JSON.stringify(state.scenarioUndo));}catch{}
      await applyConfiguration(scenario);state.loadedScenario=scenario.name;
      location.hash=scenario.draft?'current':'tactics';render();toast('Escenario cargado. Podés volver a la configuración anterior.');return true;
    }
    if(name==='undo-scenario'&&state.scenarioUndo){
      const undo=state.scenarioUndo;
      if(undo.career_id!==state.data.career_id)throw new Error('La configuración anterior pertenece a otra carrera.');
      await applyConfiguration(undo);state.scenarioUndo=null;state.loadedScenario=null;
      try{localStorage.removeItem('touchline:scenario-undo:'+state.data.career_id);}catch{}
      render();toast('Configuración anterior recuperada.');return true;
    }
    if(name==='rename-scenario'&&scenario){
      showDialog(`<h2 id="dialog-title">Renombrar escenario</h2><form id="scenario-rename-form"><input type="hidden" name="scenario_id" value="${esc(scenario.id)}"><label>Nombre<input name="name" required maxlength="60" value="${esc(scenario.name)}"></label><button class="button primary">Guardar nombre</button></form>`);return true;
    }
    if(name==='delete-scenario'&&scenario){
      showDialog(`<h2 id="dialog-title">Quitar escenario</h2><p>Se quitará ${esc(scenario.name)} de los escenarios guardados.</p><div class="actions"><button class="button danger" data-action="confirm-delete-scenario" data-id="${esc(scenario.id)}">Quitar escenario</button><button class="button" data-action="close-dialog">Cancelar</button></div>`);return true;
    }
    if(name==='confirm-delete-scenario'&&scenario){
      const data=state.data,value=await post('/api/planning',{action:'delete_scenario',scenario_id:scenario.id},data);
      if(current(data)){state.planning=value;state.scenarioResults=null;document.querySelector('#dialog').close();render();}return true;
    }
    if(name==='compare-scenarios'){await compareScenarios();return true;}
    if(name==='review-scouting'){
      const data=state.data,value=await api('/api/scouting/legacy');
      if(current(data)&&value.dataset_id===data.id)showDialog(legacyScoutingDialog(value));return true;
    }
    if(name==='link-scouting'){
      const data=state.data,value=await post('/api/scouting/link',{source_id:button.dataset.source},data);
      if(current(data)){document.querySelector('#dialog').close();await loadDataset(value);toast('Ojeo vinculado a esta carrera con origen manual.');}return true;
    }
    return false;
  }
  async function submit(form) {
    const fd=new FormData(form);
    if(form.id==='scenario-form'){
      await saveScenario({name:fd.get('name'),preferences:structuredClone(state.prefs),draft:fd.get('kind')==='current'?structuredClone(state.currentDraft):null});
    }else{
      const scenario=state.planning?.scenarios.find(s=>s.id===fd.get('scenario_id'));
      if(!scenario)throw new Error('El escenario ya no existe.');
      await saveScenario({...scenario,scenario_id:scenario.id,name:fd.get('name'),preferences:reconcile(state.data,scenario.preferences),draft:scenario.draft?restoreDraft(scenario.draft,state.data):null});
      document.querySelector('#dialog').close();
    }
  }
  function change(input) {
    if(input.dataset.compare){
      const key=input.dataset.compare;
      state.comparison[key]=['left','right'].includes(key)?Number(input.value):input.value;
      if(key.endsWith('_position')){
        const phase=key.startsWith('ip_')?'ip_':'oop_',role=Object.entries(state.data.tactic_editor.roles).find(([,r])=>r.phase===(phase==='ip_'?'in_possession':'out_of_possession')&&r.positions.includes(input.value));
        state.comparison[phase+'role']=role?.[0];
      }
      compare();return true;
    }
    if(input.dataset.history){
      const key=input.dataset.history;
      state.historySelection={...state.historySelection,[key]:key==='uid'?Number(input.value):input.value};
      if(key==='uid'){delete state.historySelection.from;delete state.historySelection.to;}
      render();return true;
    }
    if(input.dataset.scenarioSide){state.scenarioSelection={...state.scenarioSelection,[input.dataset.scenarioSide]:input.value};state.scenarioResults=null;render();return true;}
    return false;
  }
  return {load,action,submit,change,enterComparison};
}
