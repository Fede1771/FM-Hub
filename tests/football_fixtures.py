"""Deterministic, anonymous football observations for domain and browser tests."""
from copy import deepcopy
from fixtures import dataset, player


def football_dataset():
    data = dataset()
    data['club_uid'] = 11
    for p in data['players']:
        p.update(condition=96.5, sharpness=92.0)
    fixtures, stats = [], []
    for i, day in enumerate(('2026-10-01','2026-10-08','2026-10-15','2026-10-25','2026-10-28','2026-11-01')):
        played = i < 3
        f = {'competition_id': 100,'competition_name':'Liga de prueba','date':day,'kick_off_time':'15:00:00',
             'home_team_id':110,'away_team_id':200+i,'home_club_uid':11,'away_club_uid':20+i,
             'home_team_slot':0,'away_team_slot':0,'home_club_name':'Club de prueba','away_club_name':f'Rival {i+1}',
             'played':played,'home_goals':2 if played else None,'away_goals':0 if played else None}
        fixtures.append(f)
        if played:
            for team, xg, shots in ((110,1.5+i*.2,14),(200+i,0 if i==0 else .7,5)):
                stats.append({**f,'team_id':team,'expected_goals':xg,'shots':shots,
                              'possession_percent':60 if team==110 else 40,'passes_attempted':500,'passes_completed':450})
    player_matches=[
        {'player_uid':1,'competition_id':100,'date':'2026-10-01','opponent_team_id':200,'has_stats':True,'minutes':90,'rating':7.5,'goals':1,'assists':0},
        {'player_uid':1,'competition_id':100,'date':'2026-10-08','opponent_team_id':201,'has_stats':True,'minutes':90,'rating':7.2,'goals':0,'assists':1},
        {'player_uid':2,'competition_id':100,'date':'2026-10-01','opponent_team_id':200,'has_stats':True,'minutes':45,'rating':6.8,'goals':0,'assists':0},
    ]
    data['football']={'available':True,'reader_version':'test','club_uid':11,'fixtures':fixtures,'team_stats':stats,
                      'injuries':[],'suspensions':[],'player_matches':player_matches,'readers':{}}
    scouts=[]
    for i,position in enumerate(('mc','dc','stc','dm','aml','amr')):
        p=player(900+i,position,value=19)
        p.update(transfer_value=1000+i*100,wage=100,position_primary=position.upper(),
                 scoring_style='possession',best_role='Rol de prueba',score=90)
        scouts.append(p)
    data['scouting']=scouts
    return deepcopy(data)
