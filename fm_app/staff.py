"""Explicit weighted staff ratings. Unknown values are never treated as zero."""
import csv, io, json, math, re
from pathlib import Path
from fm_app.storage import atomic_json,read_json
from fm_app.market import normalized,amount

LABELS={'attacking':'Ataque','defending':'Defensa','fitness':'Forma física','possession':'Posesión','technical':'Técnica','tactical':'Entrenamiento táctico','set_pieces':'Balón parado','determination':'Determinación','man_management':'Gestión de personal','motivating':'Motivación','judging_ability':'Juzgar habilidad','judging_potential':'Juzgar potencial','tactical_knowledge':'Conocimientos tácticos','physiotherapy':'Fisioterapia','sports_science':'Ciencia deportiva','analysing_data':'Análisis de datos','youngsters':'Trabajo con juveniles','authority':'Disciplina','goalkeeping':'Porteros'}
DUTCH=dict(zip(['Aanvallen','Verdedigen','Fitheid','Balbezit','Technisch','Tactisch','Standaardsituaties','Vastberadenheid','Man-management','Motiveren','Oordeel_vermogen','Oordeel_potentie','Tactische_kennis','Fysiotherapie','Sportwetenschap','Data_analyse','Jeugd','KV_distributie','KV_reflexen'],LABELS))
MENTALS={'authority':2,'determination':2,'motivating':2,'man_management':1,'youngsters':1}
ROLES={
 'manager':('Entrenador',{'judging_ability':4,'motivating':4,'man_management':4,'tactical_knowledge':4,'attacking':3,'defending':3,'determination':3,'judging_potential':3,'possession':3,'tactical':3,'technical':3,'youngsters':1}),
 'assistant':('Segundo entrenador',{'judging_ability':4,'motivating':4,'man_management':4,'determination':3,'judging_potential':3,'tactical_knowledge':3,'attacking':2,'defending':2,'possession':2,'tactical':2,'technical':2,'youngsters':1}),
 'director':('Director deportivo',{'judging_ability':4,'judging_potential':4,'man_management':1,'determination':1,'motivating':1,'tactical_knowledge':1}),
 'youth':('Jefe de desarrollo juvenil',{'judging_ability':2,'judging_potential':4,'youngsters':4,'attacking':1,'defending':1,'determination':1,'motivating':1,'man_management':1,'possession':1,'tactical':1,'technical':1,'fitness':1,'tactical_knowledge':1}),
 'scout':('Ojeador',{'judging_ability':4,'judging_potential':4,'tactical_knowledge':2,'determination':2}),
 'analyst':('Analista',{'analysing_data':4,'judging_ability':3,'tactical_knowledge':2,'determination':1}),
 'physio':('Fisioterapeuta',{'physiotherapy':4,'determination':2,'motivating':2,'man_management':2,'sports_science':2}),
 'scientist':('Científico deportivo',{'sports_science':4,'determination':2,'fitness':2,'motivating':2,'man_management':2,'physiotherapy':2}),
 'keeper':('Preparador de porteros',{'goalkeeping':4,'motivating':3,'authority':2,'determination':2,'man_management':2,'possession':2,'youngsters':1}),
 'fitness':('Preparador físico',{'fitness':4,'motivating':3,'authority':2,'determination':2,'man_management':2,'youngsters':1}),
 'set_pieces':('Preparador de balón parado',{'set_pieces':4,'authority':2,'determination':2,'motivating':2,'tactical':2,'man_management':1,'technical':1,'youngsters':1})}
for a,label in [('attacking','Ataque'),('defending','Defensa'),('possession','Posesión')]:
 for b,blabel in [('tactical','táctico'),('technical','técnico')]:ROLES[a+'_'+b]=(f'Preparador: {label} {blabel}',{a:4,b:4,**MENTALS})

def valid_attribute(v):
    if v in (None,'','-','—'):return None
    try:n=float(v)
    except (ValueError,TypeError):raise ValueError('Atributo de empleado inválido.') from None
    if not math.isfinite(n) or not 1<=n<=20:raise ValueError('Los atributos de empleados deben estar entre 1 y 20.')
    return n

def parse_staff_csv(text):
    if not isinstance(text,str) or len(text)>50000:raise ValueError('El CSV admite hasta 50.000 caracteres por importación.')
    delimiter=';' if text.splitlines() and text.splitlines()[0].count(';')>text.splitlines()[0].count(',') else ','
    reader=csv.DictReader(io.StringIO(text.lstrip('\ufeff')),delimiter=delimiter)
    aliases={normalized(k):k for k in LABELS}|{normalized(v):k for k,v in LABELS.items()}
    rows=[];seen=set()
    for raw in reader:
        if len(rows)>=500:raise ValueError('El CSV admite hasta 500 empleados.')
        raw={normalized(k or '').strip():v for k,v in raw.items() if k}
        name=(raw.get('name',raw.get('nombre','')) or '').strip()
        if not name or len(name)>160:raise ValueError('Cada empleado necesita un nombre de hasta 160 caracteres.')
        uid=(raw.get('uid') or str(len(rows)+1)).strip()
        if not uid.isdigit() or int(uid)<=0 or int(uid) in seen:raise ValueError('Los UID de empleados deben ser positivos y únicos.')
        seen.add(int(uid))
        salary=raw.get('wage',raw.get('salario',''))
        try:salary=float(salary) if salary not in (None,'') else None
        except (TypeError,ValueError):raise ValueError('Salario de empleado inválido.') from None
        rows.append({'uid':int(uid),'name':name,'club_name':(raw.get('club',raw.get('club_name','')) or '')[:160],
          'wage':amount(salary,'Salario',True),
          'attributes':{aliases[k]:valid_attribute(v) for k,v in raw.items() if k in aliases}})
    if not rows:raise ValueError('El CSV no contiene empleados.')
    return rows

def staff_view(rows,params,source):
    role=params.get('role','scout')
    if role not in ROLES:raise ValueError('Función del cuerpo técnico desconocida.')
    weights=params.get('weights') or ROLES[role][1]
    if not isinstance(weights,dict) or not weights or any(k not in LABELS or type(v) not in (int,float) or not math.isfinite(v) or not 0<=v<=10 for k,v in weights.items()) or not sum(weights.values()):raise ValueError('Ponderaciones inválidas: usá atributos conocidos y pesos entre 0 y 10.')
    weights={k:v for k,v in weights.items() if v>0};total=sum(weights.values())
    query=normalized(str(params.get('query',''))[:120]);max_wage=amount(params.get('max_wage'),'Salario máximo',True)
    results=[]
    for row in rows:
        if query and query not in normalized(row['name']+' '+(row.get('club_name') or '')):continue
        if max_wage is not None and (row.get('wage') is None or row['wage']>max_wage):continue
        attrs=row.get('attributes',{});known={k:v for k,v in weights.items() if attrs.get(k) is not None};coverage=sum(known.values())/total
        score=round(sum(attrs[k]*v for k,v in known.items())/sum(known.values())*5,2) if coverage>=.8 else None
        results.append({**row,'score':score,'coverage':round(coverage*100,1),'missing':[k for k in weights if k not in known]})
    results.sort(key=lambda r:(-(r['score'] if r['score'] is not None else -1),r['name']))
    team=staff_team(rows,params) if params.get('team_roles') else None
    offset=params.get('offset',0);limit=params.get('limit',500)
    if type(offset) is not int or offset<0:raise ValueError('Desplazamiento inválido.')
    if type(limit) is not int or not 1<=limit<=500:raise ValueError('Límite inválido.')
    return {'team':team,'rows':results[offset:offset+limit],'count':len(results),'offset':offset,'limit':limit,'has_more':offset+limit<len(results),'source':source,'roles':{k:v[0] for k,v in ROLES.items()},'labels':LABELS,'weights':weights,
      'limits':'Índice orientativo 0–100, no estrellas oficiales ni calidad garantizada de entrenamiento. Se exige 80 % del peso conocido. Los desconocidos no valen cero. Salarios y disponibilidad deben verificarse en FM.'}


def staff_team(rows,params):
    from ortools.sat.python import cp_model
    roles=params['team_roles']
    if not isinstance(roles,list) or not 1<=len(roles)<=8 or len(set(roles))!=len(roles) or any(r not in ROLES for r in roles):raise ValueError('Elegí entre una y ocho funciones diferentes.')
    budget=amount(params.get('team_budget'),'Presupuesto salarial del cuerpo técnico',True)
    model=cp_model.CpModel();edges=[];by_role={r:[] for r in roles};by_person={}
    for role in roles:
        ranked=staff_view(rows,{'role':role,'query':params.get('query',''),'max_wage':params.get('max_wage')},{})['rows']
        candidates=[p for p in ranked if p['score'] is not None and (budget is None or p.get('wage') is not None)][:200]
        for person in candidates:
            chosen=model.NewBoolVar(f"{role}:{person['uid']}");edges.append((role,person,chosen));by_role[role].append(chosen);by_person.setdefault(person['uid'],[]).append(chosen)
    for choices in [*by_role.values(),*by_person.values()]:model.Add(sum(choices)<=1)
    if budget is not None:model.Add(sum(round((p['wage'] or 0)*100)*x for _,p,x in edges)<=math.floor(budget*100))
    # First cover as many roles as possible, then maximize the weighted attribute ratings.
    model.Maximize(sum((1_000_000+round(p['score']*100))*x for _,p,x in edges))
    solver=cp_model.CpSolver();solver.parameters.max_time_in_seconds=3;solver.parameters.num_search_workers=1
    outcome=solver.Solve(model)
    if outcome not in (cp_model.OPTIMAL,cp_model.FEASIBLE):raise ValueError('No se completó el cálculo del cuerpo técnico. Revisá funciones y presupuesto.')
    selected=[{'role':ROLES[role][0],**p} for role,p,x in edges if solver.Value(x)]
    assigned={role for role,_,x in edges if solver.Value(x)}
    return {'selected':selected,'unfilled':[ROLES[r][0] for r in roles if r not in assigned],
      'wage':sum(p['wage'] for p in selected) if all(p.get('wage') is not None for p in selected) else None,
      'optimal':outcome==cp_model.OPTIMAL,'limits':'Una persona por función y una función por persona; hasta 200 candidatos con cobertura suficiente por función. Prioriza cubrir puestos y luego el índice de atributos. Usa perfiles predefinidos. No verifica plazas, permisos, interés ni negociación en FM.'}
