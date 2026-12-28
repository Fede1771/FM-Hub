import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import {reconcile,preferenceKey,contextKey,filteredPlayers} from '../web/modulos/session.js';
import {RequestGate} from '../web/modulos/api.js';
import {date,esc} from '../web/modulos/format.js';
import {matchesObservedContext} from '../web/modulos/instruction-context.js';
import {supportRunsRecovery,rolePlan} from '../web/modulos/tactics-view.js';
import {storedDraft,reconcileCurrentDraft,draftPitch,currentView,CURRENT_READER_VERSION,actionKey,isActionChecked} from '../web/modulos/current-view.js';
import {companionView} from '../web/modulos/views.js';
import {historyView,observationPair,comparisonResult,defaultComparison} from '../web/modulos/planning-view.js';
import {interpolateCoords,buildArrowGeometry,buildTransitionFrames,capturePitchCoords,animatePitchPhaseTransition} from '../web/modulos/tactical-board.js';

const data={id:'save1',career_id:'career',default_primary_slot:0,slots:[0,1],styles:{possession:{},press:{}},players:[{uid:1,name:'Álvarez',team_slot:0,natural_positions:['STC'],age:23},{uid:2,name:'Gómez',team_slot:1,natural_positions:['MC'],age:18}],formations_catalog:[{id:'352'}],instruction_options:{tempo:[{value:'Lower'}]}};

test('history handles first navigation, missing attributes and mixed engine versions',()=>{
  const observations=[{dataset_id:'old',date:'2026-10-01',filename:'Old.fm',engine_version:12,players:[{uid:1,name:'<Player>',attributes:{passing:12},positions:{mc:20}}]},
    {dataset_id:'new',date:'2026-11-01',filename:'New.fm',engine_version:13,players:[{uid:1,name:'<Player>',attributes:{passing:13},positions:{mc:20}}]}];
  const state={data:{players:[{uid:1}],attributes:{passing:'Pases',pace:'Velocidad'}},planning:{history:observations},historySelection:null};
  const html=historyView(state);
  assert.ok(html.includes('+1,0'));
  assert.ok(html.includes('versiones del motor son distintas'));
  assert.ok(html.includes('&lt;Player&gt;'));
  assert.equal(html.includes('NaN'),false);
  assert.equal(observationPair(observations,2,null).observations.length,0);
  assert.doesNotThrow(()=>historyView({...state,planning:{history:[]}}));
});

test('comparison preserves the current-tactic style and exposes a defensive cost',()=>{
  const plan={id:'role',position:'MC'};
  const state={data:{...data,loans:[],tactic_editor:{roles:{}}},prefs:{style:'press'},currentResult:{style:'possession',lineup:[{uid:1,in_possession:plan,out_of_possession:plan}]}};
  assert.equal(defaultComparison(state,1,2).style,'possession');
  const html=comparisonResult({players:[{name:'A',ip:70,oop:80,overall:72},{name:'B',ip:80,oop:70,overall:78}],delta:{ip:10,oop:-10,overall:6},specs:{ip:{position:'MC',role:'Rol'},oop:{position:'MC',role:'Rol'}}});
  assert.ok(html.includes('+6,0'));
  assert.ok(html.includes('-10,0'));
  assert.ok(html.includes('pierde encaje en al menos una fase'));
});

test('preferences survive a new save, prune removed players and keep stable career key',()=>{
  const saved={primary_slot:0,labels:{0:'Titulares',99:'Old'},style:'press',excluded:[1,999],prompt:'Presión alta',formation:'352',overrides:{tempo:'Lower',bad:'bad'}};
  const next={...data,id:'save2'};
  assert.equal(preferenceKey(data),preferenceKey(next));
  const prefs=reconcile(next,saved);
  assert.deepEqual(prefs.excluded,[1]);assert.equal(prefs.labels[99],undefined);assert.deepEqual(prefs.overrides,{tempo:'Lower'});
  assert.equal(prefs.prompt,saved.prompt);assert.equal(prefs.style,'press');
  assert.notEqual(contextKey(data,prefs),contextKey(next,prefs));
});

test('request gate rejects stale simulations and old datasets',()=>{
  const gate=new RequestGate();const first=gate.begin('save1'),second=gate.begin('save1');
  assert.ok(first.signal.aborted);assert.equal(first.current('save1'),false);assert.equal(second.current('save1'),true);
  assert.equal(second.current('save2'),false);gate.invalidate();assert.equal(second.current('save1'),false);
});

test('all roster filters work on loans and accents',()=>{
  assert.equal(filteredPlayers(data.players,{query:'alvarez',group:'all',order:'name'}).length,1);
  assert.equal(filteredPlayers(data.players,{query:'',group:'1',order:'age'})[0].uid,2);
  assert.deepEqual(filteredPlayers(data.players,{query:'',group:'all',order:'age'}).map(p=>p.uid),[2,1]);
});

test('invalid dates and unsafe text remain presentable',()=>{
  assert.equal(date('invalid'),'Sin fecha');assert.equal(esc('<script>'),'&lt;script&gt;');
});

test('role evidence checks position, scope, side and number of same-position players',()=>{
  const observed={requirements:{position:'DC',scope:'position',side:'right',count:3}};
  const rows=Array.from({length:3},()=>({ip_position:'DC',instruction_scope:'Posición'}));
  assert.equal(matchesObservedContext(observed,rows,2,'ip'),true);
  assert.equal(matchesObservedContext(observed,rows,0,'ip'),false);
  assert.equal(matchesObservedContext(observed,rows.slice(1),1,'ip'),false);
  rows[2].instruction_scope='Personalizada';
  assert.equal(matchesObservedContext(observed,rows,2,'ip'),false);
  assert.equal(matchesObservedContext({},rows,2,'ip'),false);
});

test('legacy desdobles remain editable without a calculated proposal and preserve unrelated settings',()=>{
  const prefs={overrides:{tempo:'Lower',overlap_ip:'Overlap - Left',underlap_ip:'Underlap - Left'}};
  const original=structuredClone(prefs);
  const options={overlap_ip:['Overlap - Balanced','Overlap - Left','Overlap - Right'],underlap_ip:['Underlap - Balanced','Underlap - Left','Underlap - Right']};
  const recoveryData={tactic_editor:{team_properties:{overlap_ip:'Doblar por banda',underlap_ip:'Doblar por dentro'}},instruction_options:Object.fromEntries(Object.entries(options).map(([id,values])=>[id,values.map(value=>({value,label:value}))]))};
  const html=supportRunsRecovery(recoveryData,prefs);
  assert.ok(html.includes('id="override-overlap_ip"'));
  assert.ok(html.includes('id="override-underlap_ip"'));
  assert.ok(html.includes('data-action="apply-overrides"'));
  assert.deepEqual(prefs,original);
});

function brightonData() {
  const formations=[['433','4-3-3',['GK','DL','DC','DC','DR','DM','MC','MC','AML','STC','AMR']],['4231','4-2-3-1',['GK','DL','DC','DC','DR','DM','DM','AMC','AML','STC','AMR']]]
    .map(([id,name,positions])=>({id,name,slots:positions.map(p=>({ip_position:p,oop_position:p}))}));
  return {...data,club:'Brighton & Hove Albion',liverpool_reference:null,
    players:Array.from({length:11},(_,i)=>({uid:i+1,name:['Bart Verbruggen','Yasin Ayari','Adam Wharton'][i]||'Jugador '+(i+1)})),
    stored_tactics:{schema_version:2,records:formations.map((f,i)=>({id:i?'first':'reserves',name:i?'Plan personalizado':'4-3-3',team_slot:i?0:1,positions_available:true,formation_ip:f.name,formation_oop:f.name,lineup:f.slots.map((s,index)=>({...s,uid:i?index+1:null,ip_role:'',oop_role:'',instructions:{}}))}))},
    tactic_editor:{formations,roles:{},positions:['GK','DL','DC','DR','DM','MC','AMC','AML','AMR','STC'],player_options:{}}};
}

test('Brighton loads the saved shape and eleven players regardless of tactic name, without Liverpool data',()=>{
  const club=brightonData();
  for(const draft of [storedDraft(club),reconcileCurrentDraft(club,null),reconcileCurrentDraft(club,{...storedDraft(club),reader_version:0})]) {
    assert.equal(draft.formation,'stored');assert.equal(draft.formation_ip,'4-2-3-1');assert.equal(draft.name,'Plan personalizado');assert.equal(draft.stored_id,'first');
    assert.equal(draft.confirmed,false);assert.deepEqual(draft.team,{});
    assert.deepEqual(draft.lineup.map(r=>r.uid),Array.from({length:11},(_,i)=>i+1));
    assert.ok(draft.lineup.every(r=>!r.ip_role&&!r.oop_role&&Object.keys(r.instructions).length===0));
  }
  assert.equal(storedDraft(club,'reserves').formation_ip,'4-3-3');
  assert.ok(storedDraft(club,'reserves').lineup.every(r=>!r.uid));
  club.stored_tactics.records=[];
  assert.equal(storedDraft(club).stored_id,'');
});

test('draft pitch renders eleven editable slots before an audit, including missing players and phase changes',()=>{
  const club=brightonData(),draft=storedDraft(club),byId=new Map([[1,club.players[0]]]);
  draft.lineup[0].uid=1;draft.lineup[7].oop_position='MC';
  const ip=draftPitch(draft,'ip',byId,club.tactic_editor),oop=draftPitch(draft,'oop',byId,club.tactic_editor);
  assert.equal((ip.match(/data-current-slot=/g)||[]).length,11);
  assert.match(ip,/Verbruggen/);assert.match(ip,/Elegí jugador/);assert.match(ip,/Sin rol/);
  assert.notEqual(ip,oop);
  const dc=Array.from(ip.matchAll(/style="left:([\d.]+)%;top:76%"/g),m=>m[1]);
  assert.deepEqual(dc,['38','62']);
});

test('storedDraft and reconcileCurrentDraft load decoded instructions, preserve manual overrides across upgrades/saves, and never mix careers',()=>{
  const club=brightonData();
  club.slot_labels={0:'Titulares',1:'Suplentes'};
  club.instruction_options={tempo:[{value:'Lower',label:'Bajo'},{value:'Higher',label:'Alto'}],passing_directness:[{value:'Shorter',label:'Corto'}]};
  club.tactic_editor.roles={
    goalkeeper_ip:{phase:'in_possession',positions:['GK'],name:'Portero',abbreviation:'POR'},
    goalkeeper_oop:{phase:'out_of_possession',positions:['GK'],name:'Portero',abbreviation:'POR'},
  };
  club.tactic_editor.player_options={
    passing_directness_ip:{phase:'in_possession',label:'Pases',options:[{value:'Shorter',label:'Más cortos'},{value:'Standard',label:'Estándar'}]},
  };
  club.stored_tactics.records[1].team_instructions={tempo:'Higher',passing_directness:'Shorter'};
  club.stored_tactics.records[1].lineup[0].ip_role='goalkeeper_ip';
  club.stored_tactics.records[1].lineup[0].oop_role='goalkeeper_oop';
  club.stored_tactics.records[1].lineup[0].instructions={passing_directness_ip:'Standard'};
  club.stored_tactics.records[1].lineup[0].instruction_sources={passing_directness_ip:'role'};

  const initial=storedDraft(club);
  assert.equal(initial.reader_version,CURRENT_READER_VERSION);
  assert.deepEqual(initial.team,{tempo:'Higher',passing_directness:'Shorter'});
  assert.deepEqual(initial.team_sources,{tempo:'save',passing_directness:'save'});
  assert.equal(initial.lineup[0].instructions.passing_directness_ip,'Standard');
  assert.equal(initial.lineup[0].instruction_sources.passing_directness_ip,'role');

  // Legacy v2 draft from same career with manual overrides preserves manual edits while loading newly decoded fields
  const v2Saved={
    ...initial,
    reader_version:2,
    team:{tempo:'Lower'},
    lineup:initial.lineup.map((r,i)=>i===0?{...r,instructions:{passing_directness_ip:'Shorter'}}:{...r,instructions:{}}),
  };
  const upgraded=reconcileCurrentDraft(club,v2Saved);
  assert.equal(upgraded.reader_version,CURRENT_READER_VERSION);
  assert.equal(upgraded.team.tempo,'Lower');
  assert.equal(upgraded.team_sources.tempo,'manual');
  assert.equal(upgraded.team.passing_directness,'Shorter');
  assert.equal(upgraded.team_sources.passing_directness,'save');
  assert.equal(upgraded.lineup[0].instructions.passing_directness_ip,'Shorter');
  assert.equal(upgraded.lineup[0].instruction_sources.passing_directness_ip,'manual');

  // Newer save of the same career preserves manual overrides
  const nextSave={...club,id:'save2'};
  const afterNewSave=reconcileCurrentDraft(nextSave,upgraded);
  assert.equal(afterNewSave.source_dataset_id,'save2');
  assert.equal(afterNewSave.team.tempo,'Lower');
  assert.equal(afterNewSave.team_sources.tempo,'manual');
  assert.equal(afterNewSave.lineup[0].instructions.passing_directness_ip,'Shorter');
  assert.equal(afterNewSave.lineup[0].instruction_sources.passing_directness_ip,'manual');

  // Different career_id or unrelated player UIDs never mix careers
  const otherCareerDraft={...upgraded,career_id:'other-career',team:{tempo:'Lower'}};
  const fromOtherCareer=reconcileCurrentDraft(club,otherCareerDraft);
  assert.equal(fromOtherCareer.team.tempo,'Higher');
  assert.equal(fromOtherCareer.team_sources.tempo,'save');
});

test('currentView and rolePlan separate value provenance badges from control availability badges',()=>{
  const club=brightonData();
  club.slot_labels={0:'Titulares',1:'Suplentes'};
  club.instruction_options={tempo:[{value:'Higher',label:'Alto'}]};
  club.tactic_editor.team_properties={tempo:'Ritmo de juego'};
  club.tactic_editor.roles={
    goalkeeper_ip:{phase:'in_possession',positions:['GK'],name:'Portero',abbreviation:'POR'},
    goalkeeper_oop:{phase:'out_of_possession',positions:['GK'],name:'Portero',abbreviation:'POR'},
  };
  club.tactic_editor.player_options={
    passing_directness_ip:{phase:'in_possession',label:'Pases',options:[{value:'Shorter',label:'Más cortos'},{value:'Standard',label:'Estándar'}]},
    shooting_distance_ip:{phase:'in_possession',label:'Disparo',options:[{value:'Standard',label:'Estándar'}]},
  };
  club.stored_tactics.records[1].team_instructions={tempo:'Higher'};
  club.stored_tactics.records[1].lineup[0].ip_role='goalkeeper_ip';
  club.stored_tactics.records[1].lineup[0].oop_role='goalkeeper_oop';
  club.stored_tactics.records[1].lineup[0].instructions={passing_directness_ip:'Shorter',shooting_distance_ip:'Standard'};
  club.stored_tactics.records[1].lineup[0].instruction_sources={passing_directness_ip:'save',shooting_distance_ip:'role'};

  const draft=storedDraft(club);
  const byId=new Map(club.players.map(p=>[p.uid,p]));
  const html=currentView({data:club,currentDraft:draft,currentResult:null,phase:'ip',byId,uploadBusy:false,currentBusy:false});
  assert.ok(html.replace(/<[^>]*>/g, '').includes('Leído del guardado'));
  assert.ok(html.replace(/<[^>]*>/g, '').includes('Definido por el rol'));
  assert.ok(html.replace(/<[^>]*>/g, '').includes('Disponibilidad no verificada'));

  const planHtml=rolePlan({
    phase:'in_possession',position:'GK',name:'Portero',english:'Goalkeeper',score:75,
    reasons:['Buen encaje'],warnings:[],comparison:'',spanish_status:'',source:'https://example.com',
    instructions:[
      {property:'Pases',value:'Más cortos',origin:'save',availability_status:'unverified',reason:'Leído del guardado'},
      {property:'Disparo',value:'Estándar',origin:'adjustment',availability_status:'editable_verified',reason:'Recomendado'},
    ],
  });
  assert.ok(planHtml.replace(/<[^>]*>/g, '').includes('Leído del guardado'));
  assert.ok(planHtml.replace(/<[^>]*>/g, '').includes('Disponibilidad no verificada'));
  assert.ok(planHtml.replace(/<[^>]*>/g, '').includes('Recomendación'));
  assert.ok(planHtml.replace(/<[^>]*>/g, '').includes('Editable comprobado'));
});


test('reconcileCurrentDraft preserves personal scope and marking targets bound to UID, not slot index, and resets empty slots', () => {
  const club = brightonData();
  club.tactic_editor.roles = {
    goalkeeper_ip: {phase: 'in_possession', positions: ['GK'], name: 'Portero'},
    centre_back_ip: {phase: 'in_possession', positions: ['DC'], name: 'Defensa Central'},
  };
  club.tactic_editor.player_options = {
    passing_directness_ip: {phase: 'in_possession', label: 'Pases', options: [{value: 'Shorter', label: 'Más cortos'}, {value: 'Standard', label: 'Estándar'}]},
  };

  const initial = storedDraft(club);
  const saved = {
    ...initial,
    lineup: initial.lineup.map((r, i) => {
      if (i === 0) {
        return {
          ...r,
          instruction_scope: 'Personalizada',
          marking_target_player: 'Rival Star',
          instructions: {passing_directness_ip: 'Shorter'},
          instruction_sources: {passing_directness_ip: 'manual'},
        };
      }
      return r;
    }),
  };

  const refreshedClub = brightonData();
  refreshedClub.id = 'save2';
  refreshedClub.tactic_editor = club.tactic_editor;
  const p1 = refreshedClub.stored_tactics.records[1].lineup[0];
  const p2 = refreshedClub.stored_tactics.records[1].lineup[1];
  refreshedClub.stored_tactics.records[1].lineup[0] = {...p2, uid: 2};
  refreshedClub.stored_tactics.records[1].lineup[1] = {...p1, uid: 1};

  const reconciled = reconcileCurrentDraft(refreshedClub, saved);

  const slotForP1 = reconciled.lineup.find(r => r.uid === 1);
  assert.equal(slotForP1.instruction_scope, 'Personalizada');
  assert.equal(slotForP1.marking_target_player, 'Rival Star');
  assert.equal(slotForP1.instructions.passing_directness_ip, 'Shorter');
  assert.equal(slotForP1.instruction_sources.passing_directness_ip, 'manual');

  const slotForP2 = reconciled.lineup.find(r => r.uid === 2);
  assert.equal(slotForP2.instruction_scope, 'Posición');
  assert.equal(slotForP2.marking_target_player, '');
  assert.equal(slotForP2.instructions.passing_directness_ip, undefined);

  const manualDraft = {
    ...initial,
    source: 'manual',
    lineup: initial.lineup.map((r, i) => i === 0 ? {...r, uid: 99999, instruction_scope: 'Personalizada', marking_target_player: 'Rival'} : r),
  };
  const reconciledManual = reconcileCurrentDraft(club, manualDraft);
  assert.equal(reconciledManual.lineup[0].uid, '');
  assert.equal(reconciledManual.lineup[0].instruction_scope, 'Posición');
  assert.equal(reconciledManual.lineup[0].marking_target_player, '');
});

test('companionView resolves mentality correctly without hardcoded Positiva fallback', () => {
  const club = brightonData();

  const stateProposal = {
    data: club,
    view: 'tactics',
    prefs: {formation: 'auto', style: 'counter'},
    analysis: {
      tactics: [{
        name: '4-3-3 Contrataque',
        fm26_mentality: 'Cauta',
        tactical_recommendations: [{action: 'Probar rol alternativo', category: 'role_alt', title: 'Rol alternativo'}],
      }],
    },
    simulation: null,
    currentResult: null,
  };
  const htmlProp = companionView(stateProposal);
  assert.ok(htmlProp.includes('Mentalidad Cauta'));
  assert.ok(!htmlProp.includes('Mentalidad Positiva'));

  const stateUnknown = {
    data: club,
    view: 'tactics',
    prefs: {formation: 'auto', style: 'possession'},
    analysis: {
      tactics: [{
        name: '4-3-3 Posesión',
        fm26_mentality: null,
        tactical_recommendations: [],
      }],
    },
    simulation: null,
    currentResult: null,
  };
  const htmlUnknown = companionView(stateUnknown);
  assert.ok(htmlUnknown.includes('Mentalidad desconocida'));
  assert.ok(!htmlUnknown.includes('Mentalidad Positiva'));

  const stateCurrent = {
    data: club,
    view: 'current',
    prefs: {formation: '433', style: 'press'},
    currentResult: {
      name: 'Mi Once Titular',
      style: 'press',
      mentality: 'Ofensivo',
      advice: [{action: 'Presionar salida', category: 'press', title: 'Presión'}],
    },
  };
  const htmlCurr = companionView(stateCurrent);
  assert.ok(htmlCurr.includes('Mentalidad Ofensivo'));
});

test('checklist identity isolates phases and careers and migrates legacy marks', () => {
  const store = new Map();
  globalThis.localStorage = {
    getItem: (k) => store.get(k) || null,
    setItem: (k, v) => store.set(k, String(v)),
    removeItem: (k) => store.delete(k),
    clear: () => store.clear(),
  };

  const cpItem = {player_uid: 1, phase: 'ip', category: 'role_alt', action: 'Probar Interior'};
  const spItem = {player_uid: 1, phase: 'oop', category: 'role_alt', action: 'Probar Pivote'};

  const keyCp = actionKey(cpItem, 'career1');
  const keySp = actionKey(spItem, 'career1');
  const keyOtherCareer = actionKey(cpItem, 'career2');

  assert.notEqual(keyCp, keySp);
  assert.ok(keyCp.includes('_ip_'));
  assert.ok(keySp.includes('_oop_'));

  assert.notEqual(keyCp, keyOtherCareer);
  assert.ok(keyCp.startsWith('career1:'));
  assert.ok(keyOtherCareer.startsWith('career2:'));

  const legacyKey = '1_role_alt';
  localStorage.setItem('touchline:chk:' + legacyKey, '1');
  assert.equal(isActionChecked(keyCp, legacyKey), true);
  assert.equal(localStorage.getItem('touchline:chk:' + keyCp), '1');

  assert.equal(isActionChecked('non_existent_key', 'legacy_none'), false);
});

test('vendor manifest includes konva, ola, and gifenc with valid SHA-256 hashes',()=>{
  const manifest=JSON.parse(fs.readFileSync(new URL('../web/vendor/manifest.json',import.meta.url),'utf8'));
  for(const pkg of ['konva','ola','gifenc']){
    const entry=manifest.find(x=>x.package===pkg&&/\.(m?js)$/.test(x.file));
    assert.ok(entry,`missing bundle entry for ${pkg}`);
    assert.match(entry.sha256,/^[a-f0-9]{64}$/);
  }
});

test('tactical board pure helpers interpolate coordinates, build arrows, and emit CP-SP-CP frames',()=>{
  assert.deepEqual(interpolateCoords([20,80],[60,40],0),[20,80]);
  assert.deepEqual(interpolateCoords([20,80],[60,40],0.5),[40,60]);
  assert.deepEqual(interpolateCoords([20,80],[60,40],1),[60,40]);
  assert.deepEqual(interpolateCoords([20,80],[60,40],2),[60,40]);
  assert.deepEqual(interpolateCoords([20,80],[60,40],-1),[20,80]);

  assert.equal(buildArrowGeometry([50,50],[50.5,50.5],500,600),null);
  assert.deepEqual(buildArrowGeometry([20,80],[40,60],500,600),[100,480,200,360]);

  const frames=buildTransitionFrames([{number:1,name:'GK',ip:[50,90],oop:[50,88]},{number:9,name:'ST',ip:[50,20],oop:[50,40]}],4);
  assert.equal(frames.length,14);
  assert.deepEqual(frames[0][1].coords,[50,20]);
  assert.deepEqual(frames[7][1].coords,[50,40]);
  assert.deepEqual(frames.at(-1)[1].coords,[50,20]);
});

test('animatePitchPhaseTransition uses GPU translate3d, cleans up on completion, and supports mid-flight interruption',()=>{
  const prevWindow=globalThis.window;
  const prevPerf=globalThis.performance;
  let nowMs=0;
  let nextRafId=1;
  const rafQueue=new Map();
  const cancelled=[];

  globalThis.window={
    Ola:undefined,
    matchMedia:()=>({matches:false}),
    requestAnimationFrame:(cb)=>{const id=nextRafId++;rafQueue.set(id,cb);return id;},
    cancelAnimationFrame:(id)=>{cancelled.push(id);rafQueue.delete(id);},
  };
  globalThis.performance={now:()=>nowMs};

  const makeMockBoard=(leftPct,topPct)=>{
    const pitch={clientWidth:400,clientHeight:500};
    const player={
      isConnected:true,
      dataset:{player:'9'},
      style:{left:`${leftPct}%`,top:`${topPct}%`,transform:'',willChange:''},
      closest:(sel)=>sel==='.pitch'?pitch:null,
    };
    return {
      player,
      root:{
        querySelectorAll:(sel)=>sel==='.pitch'?[pitch]:sel==='.pitch .pitch-player'?[player]:[],
      },
    };
  };

  try {
    const start=makeMockBoard(20,80);
    const prevCoords=capturePitchCoords(start.root);
    assert.deepEqual(prevCoords.get('p:9'),[20,80]);

    const first=makeMockBoard(60,40);
    animatePitchPhaseTransition(prevCoords,first.root,320);
    assert.equal(first.player.style.left,'60%');
    assert.equal(first.player.style.top,'40%');
    assert.equal(first.player.style.willChange,'transform');
    assert.match(first.player.style.transform,/translate3d\(-160\.00px, 200\.00px, 0\) translate\(-50%, -50%\)/);

    // Advance halfway (160ms of 320ms) -> easeOutCubic(0.5) = 0.875
    nowMs=160;
    const firstId=rafQueue.keys().next().value;
    const firstCb=rafQueue.get(firstId);
    rafQueue.delete(firstId);
    firstCb(nowMs);

    const midCoords=capturePitchCoords(first.root);
    const [midX,midY]=midCoords.get('p:9');
    assert.ok(midX>50&&midX<60,`expected intermediate X, got ${midX}`);
    assert.ok(midY>40&&midY<50,`expected intermediate Y, got ${midY}`);

    // Interrupt mid-flight with a second phase transition back toward [20, 80]
    const activeRafId=rafQueue.keys().next().value;
    const second=makeMockBoard(20,80);
    animatePitchPhaseTransition(midCoords,second.root,320);
    assert.ok(cancelled.includes(activeRafId),'expected previous animation frame to be cancelled');
    assert.equal(second.player.style.left,'20%');
    assert.equal(second.player.style.top,'80%');
    assert.match(second.player.style.transform,/translate3d\(.+px, .+px, 0\) translate\(-50%, -50%\)/);

    // Complete second transition
    nowMs=500;
    const finalId=rafQueue.keys().next().value;
    const finalCb=rafQueue.get(finalId);
    rafQueue.delete(finalId);
    finalCb(nowMs);
    assert.equal(second.player.style.transform,'');
    assert.equal(second.player.style.willChange,'');
    assert.equal(second.player._pitchAnimCoords,undefined);
  } finally {
    globalThis.window=prevWindow;
    globalThis.performance=prevPerf;
  }
});
