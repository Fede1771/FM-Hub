import {api} from './api.js';
import {defaultMatch,defaultMarket} from './football-view.js';
import {isDraftComplete} from './current-view.js';
import {gridConfig,exportMarketCSV} from './widgets.js';

export function footballController({state,render,toast,download}) {
  let generation=0;
  const current=d=>state.data?.id===d.id&&state.data?.career_id===d.career_id;
  const post=(path,body,d=state.data)=>api(path,{method:'POST',timeout:45000,body:{...body,dataset_id:d.id,career_id:d.career_id}});
  async function load(data) {
    ++generation;
    state.matchResult=null;state.recruitResult=null;state.marketResult=null;state.performance=null;state.footballBusy=false;state.footballError='';state.footballRetry=null;
    state.marketFilters=defaultMarket(state);state.recruitSettings=null;state.marketLayout=null;state.marketColumns={};
    state.performanceFilters={competition:'all',venue:'all',limit:20,cutoff:''};
    try {
      const [strategy,performance,market]=await Promise.all([
        api('/api/strategy'),
        post('/api/performance',state.performanceFilters,data),
        post('/api/market/search',{...state.marketFilters,compact:true},data)
      ]);
      if(!current(data))return;
      state.strategy=strategy;
      const valid=new Set(data.players.map(p=>p.uid));
      state.matchSettings={...defaultMatch(state),...strategy?.match_settings};
      for(const key of ['required','rested'])state.matchSettings[key]=(state.matchSettings[key]||[]).filter(uid=>valid.has(uid));
      state.matchSettings.availability=Object.fromEntries(Object.entries(state.matchSettings.availability||{}).filter(([uid])=>valid.has(Number(uid))));
      state.performance=performance;state.marketResult=market;
    }catch(e){if(current(data))state.footballError=e.message;}
    if(current(data)&&!['staff','live'].includes(state.view))render();
  }
  function capture(form) {
    if(!form)return;
    const fd=new FormData(form),obj=Object.fromEntries(fd);
    if(form.id==='match-form') {
      state.matchSettings={...state.matchSettings,...obj,count:Number(fd.get('count')),max_starts:Number(fd.get('max_starts')),youth_starts:Number(fd.get('youth_starts')),
        include_youth:fd.get('include_youth')==='on',required:fd.getAll('required').map(Number),rested:fd.getAll('rested').map(Number),
        availability:Object.fromEntries([...fd].filter(([k])=>k.startsWith('availability:')).map(([k,v])=>[k.slice(13),v])),
        importance:Object.fromEntries([...fd].filter(([k])=>k.startsWith('importance:')).map(([k,v])=>[k.slice(11),v]))};
      for(const k of Object.keys(state.matchSettings))if(k.includes(':'))delete state.matchSettings[k];
    } else if(form.id==='market-form')state.marketFilters={...obj,age_min:Number(obj.age_min),age_max:Number(obj.age_max),max_wage:obj.max_wage===''?'':Number(obj.max_wage),max_value:obj.max_value===''?'':Number(obj.max_value),similar_uid:obj.similar_uid?Number(obj.similar_uid):''};
    else if(form.id==='performance-form')state.performanceFilters={...obj,limit:Number(obj.limit)};
    else if(form.id==='recruit-form')state.recruitSettings={...obj,budget:obj.budget===''?'':Number(obj.budget),wage_budget:obj.wage_budget===''?'':Number(obj.wage_budget),max_signings:Number(obj.max_signings),positions:fd.getAll('positions')};
  }
  async function run(work, retryFormId = null) {
    if(state.footballBusy)return;
    const data=state.data,version=++generation;
    state.footballBusy=true;state.footballError='';state.footballRetry=null;render();
    try{await work(data,()=>version===generation&&current(data));}
    catch(e){if(version===generation&&current(data)) {
      state.footballError=e.message;
      const seconds=e.details?.retry_time_limit_seconds;
      state.footballRetry=e.code==='solver_timeout'&&e.details?.retryable===true&&retryFormId&&Number.isInteger(seconds)&&seconds>0&&seconds<=30
        ? {formId:retryFormId,seconds} : null;
    }}
    finally{if(version===generation&&current(data)){
      state.footballBusy=false;render();
      if(state.footballError&&retryFormId) {
        const focusNotice=()=>{
          if(document.getElementById(retryFormId)) {
            const notice=document.querySelector('#content [role="alert"]');
            notice?.focus({preventScroll:true});notice?.scrollIntoView({block:'center'});
          }
        };
        if(typeof requestAnimationFrame==='function')requestAnimationFrame(focusNotice);
        else queueMicrotask(focusNotice);
      }
    }}
  }
  async function updateStrategy(params,data) {
    const result=await post('/api/strategy',params,data);
    if(current(data))state.strategy=result;
  }
  async function submit(form, {timeLimitSeconds} = {}) {
    capture(form);
    const obj=Object.fromEntries(new FormData(form));
    return run(async(data,valid)=>{
      if(form.id==='match-form') {
        const settings=structuredClone(state.matchSettings);
        state.matchResult=null;
        const body={...settings,primary_slot:state.prefs.primary_slot,excluded:state.prefs.excluded||[],...(timeLimitSeconds?{time_limit_seconds:timeLimitSeconds}:{})};
        if(settings.source==='current') {
          if(!isDraftComplete(state.currentDraft))throw new Error('Completá los once puestos y roles de Mi táctica antes de usarla como base.');
          body.draft={...structuredClone(state.currentDraft),style:settings.style};
        }
        const result=await post('/api/matchday',body,data);
        if(valid())state.matchResult=result;
        await updateStrategy({action:'match_settings',settings},data);
      }else if(form.id==='performance-form') {
        const result=await post('/api/performance',state.performanceFilters,data);if(valid())state.performance=result;
      }else if(form.id==='market-form') {
        const result=await post('/api/market/search',state.marketFilters,data);if(valid())state.marketResult=result;
      }else if(form.id==='recruit-form') {
        state.recruitResult=null;
        const v=state.recruitSettings,quotes={};
        if(v.quote_uid||v.quote_value) {
          if(!v.quote_uid||v.quote_value==='')throw new Error('Indicá UID y precio para usar una cotización.');
          quotes[v.quote_uid]=Number(v.quote_value);
        }
        const result=await post('/api/market/plan',{...v,quotes,...(timeLimitSeconds?{time_limit_seconds:timeLimitSeconds}:{}),style:state.marketFilters.style,primary_slot:state.prefs.primary_slot,excluded:state.prefs.excluded||[]},data);
        if(valid())state.recruitResult=result;
      }else if(form.id==='market-preset-form') {
        await updateStrategy({action:'save_preset',name:obj.name,config:{filters:state.marketFilters,grid:gridConfig(),columns:state.marketColumns||{}}},data);
        if(valid())toast('Vista de mercado guardada en esta carrera.');
      }else if(form.id==='intervention-form') {
        await updateStrategy({action:'record_change',...obj},data);
        if(valid()) {
          state.performanceFilters.cutoff=obj.date;
          const result=await post('/api/performance',state.performanceFilters,data);if(valid())state.performance=result;
        }
      }
    }, ['match-form','recruit-form'].includes(form.id)?form.id:null);
  }
  async function action(name,button) {
    if(name==='retry-football') {
      const retry=state.footballRetry;
      const form=retry&&document.getElementById(retry.formId);
      if(form&&form.reportValidity())await submit(form,{timeLimitSeconds:retry.seconds});
      return true;
    }
    if(name==='export-match'){if(state.matchResult)download('fmhub-plan-partidos.json',state.matchResult);return true;}
    if(name==='market-csv'){exportMarketCSV(state,download);return true;}
    if(name==='compare-change') {
      state.performanceFilters={...state.performanceFilters,cutoff:button.dataset.date};
      await run(async(d,valid)=>{const r=await post('/api/performance',state.performanceFilters,d);if(valid())state.performance=r;});return true;
    }
    if(name==='delete-market-preset') {
      await run(d=>updateStrategy({action:'delete_preset',id:button.dataset.id},d));return true;
    }
    if(name==='load-market-preset') {
      const preset=state.strategy?.market_presets.find(p=>p.id===button.dataset.id);
      if(preset) {
        state.marketFilters={...defaultMarket(state),...preset.config.filters};state.marketLayout=preset.config.grid;state.marketColumns=preset.config.columns||{};
        await run(async(d,valid)=>{const r=await post('/api/market/search',state.marketFilters,d);if(valid())state.marketResult=r;});
      }
      return true;
    }
    return false;
  }
  return {load,capture,submit,action};
}
