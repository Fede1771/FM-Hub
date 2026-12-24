import json
from copy import deepcopy
from datetime import time
from pathlib import Path
from tempfile import TemporaryDirectory
import unittest

from football_fixtures import football_dataset
from fm_app.contracts import clean_player
from fm_app.football_data import json_value, load_football
from fm_app.matchday import plan_matches, readiness
from fm_app.market import plan_recruitment, search_market
from fm_app.performance import PerformanceStore, observations, squad_usage
from fm_app.strategy import StrategyStore


class FootballTest(unittest.TestCase):
    def setUp(self):
        self.data=football_dataset();self.temp=TemporaryDirectory();self.root=Path(self.temp.name)

    def tearDown(self):self.temp.cleanup()

    def test_unknown_and_zero_condition_are_distinct(self):
        p=self.data['players'][0]
        self.assertIsNone(clean_player(p)['condition'])
        p['raw_condition']=0;p['raw_match_sharpness']=10000
        self.assertEqual(clean_player(p)['condition'],0)
        self.assertEqual(clean_player(p)['sharpness'],100)
        self.assertEqual(json_value(time(15,30)),'15:30:00')

    def test_legacy_import_and_other_snapshot_do_not_adopt_football(self):
        report={'save_sha256':'a'*64,'club':{'uid':11}}
        self.assertFalse(load_football(self.root,report)['available'])
        (self.root/'football.json').write_text(json.dumps({'schema_version':1,'dataset_id':'b'*16,'club_uid':11}))
        self.assertFalse(load_football(self.root,report)['available'])

    def test_injury_history_is_not_a_current_injury(self):
        p=self.data['players'][0];f=self.data['football']['fixtures'][3]
        injuries=self.data['football']['injuries']
        injuries.append({'player_uid':p['uid'],'kind':'history','date':'2026-12-01'})
        self.assertTrue(readiness(self.data,p,f)['available'])
        injuries.append({'player_uid':p['uid'],'kind':'typed','date':'2026-12-01'})
        self.assertFalse(readiness(self.data,p,f)['available'])
        self.assertTrue(readiness(self.data,p,f,{str(p['uid']):'available'})['available'])

    def test_bans_only_block_matching_competition_and_can_be_confirmed(self):
        p=self.data['players'][0];f=self.data['football']['fixtures'][3]
        bans=self.data['football']['suspensions'];bans.append({'player_uid':p['uid'],'competition_id':900})
        self.assertTrue(readiness(self.data,p,f)['available'])
        bans[0]['competition_id']=100
        self.assertFalse(readiness(self.data,p,f)['available'])

    def test_match_plan_unique_positions_and_manual_unavailability(self):
        result=plan_matches(self.data,{'formation':'433','count':1,'required':[3], 'availability':{'1':'unavailable'}})
        lineup=result['games'][0]['lineup'];ids=[p['uid'] for p in lineup]
        self.assertEqual(len(set(ids)),11);self.assertIn(3,ids);self.assertNotIn(1,ids)

    def test_joint_rotation_obeys_maximum_and_youth_quota(self):
        from fixtures import player
        self.data['players'] += [dict(player(1000+i,p),condition=96,sharpness=92) for i,p in enumerate(('dl','dr','aml','amr'))]
        result=plan_matches(self.data,{'formation':'433','count':3,'max_starts':2,'include_youth':True,'youth_starts':2})
        self.assertEqual(len(result['games']),3)
        self.assertTrue(all(p['starts']<=2 for p in result['participation']))
        ages={p['uid']:p['age'] for p in self.data['players']}
        self.assertGreaterEqual(sum(p['starts'] for p in result['participation'] if ages[p['uid']]<=21),2)

    def test_contradictory_or_infeasible_constraints_fail_clearly(self):
        for params in ({'required':[3],'rested':[3]},{'count':3,'max_starts':1},{'count':True}):
            with self.subTest(params=params),self.assertRaises(ValueError):plan_matches(self.data,params)

    def test_performance_retains_missing_reports_and_zero_with_provenance(self):
        store=PerformanceStore(self.root);store.ingest(self.data)
        self.data['id']='later';self.data['football']['team_stats']=[]
        view=store.view(self.data,{'cutoff':'2026-10-08'})
        self.assertEqual(view['summary']['matches'],3)
        self.assertEqual(view['before']['matches'],1);self.assertEqual(view['after']['matches'],2)
        self.assertEqual(view['matches'][0]['metrics']['xg_against'],0)
        self.assertEqual(view['coverage']['retained'],3)
        self.assertTrue(view['matches'][0]['retained_metrics'])

    def test_changed_result_new_career_and_future_do_not_reuse_reports(self):
        store=PerformanceStore(self.root);store.ingest(self.data)
        self.data['football']['team_stats']=[]
        self.data['football']['fixtures'][0]['home_goals']=3
        self.assertIsNone(store.view(self.data)['matches'][0]['metrics']['xg_for'])
        self.data['career_id']='other'
        self.assertEqual(store.view(self.data)['coverage']['retained'],0)
        self.data['date']='2026-10-02'
        self.assertEqual(store.view(self.data)['summary']['matches'],1)

    def test_market_search_and_joint_budget_no_double_assignment(self):
        result=search_market(self.data,{'position':'MC','age_min':16,'age_max':30})
        self.assertEqual(result['count'],1)
        plan=plan_recruitment(self.data,{'formation':'433','budget':2200,'wage_budget':200,'max_signings':2,'positions':['MC','DC']})
        self.assertLessEqual(plan['spent'],2200);self.assertLessEqual(plan['additional_wages'],200)
        self.assertEqual(len({r['uid'] for r in plan['changes']}),len(plan['changes']))
        self.assertGreater(plan['lineup_gain'],0)

    def test_unknown_prices_and_zero_budget_do_not_spend(self):
        self.data['scouting'][0]['transfer_value']=None
        plan=plan_recruitment(self.data,{'budget':0,'positions':['MC']})
        self.assertEqual(plan['spent'],0);self.assertEqual(plan['purchases'],[])
        self.assertGreater(plan['unknown_prices'],0)
        with self.assertRaises(ValueError):plan_recruitment(self.data,{'budget':True,'positions':['MC']})

    def test_strategy_preserves_existing_preferences_and_expires_manual_confirmations(self):
        original=b'{"old":"settings"}';(self.root/'preferences.json').write_bytes(original)
        store=StrategyStore(self.root)
        store.update(self.data,{'action':'match_settings','settings':{'availability':{'1':'available'},'max_starts':2}})
        self.assertIn('1',store.read(self.data)['match_settings']['availability'])
        self.data['id']='new-snapshot'
        self.assertNotIn('availability',store.read(self.data)['match_settings'])
        self.assertEqual((self.root/'preferences.json').read_bytes(),original)
        store.update(self.data,{'action':'record_change','name':'Nuevo plan','date':self.data['date']})
        self.data['career_id']='other';self.assertEqual(store.read(self.data)['interventions'],[])

    def test_corrupt_history_is_preserved(self):
        store=PerformanceStore(self.root);path=store.path(self.data);path.parent.mkdir(parents=True)
        path.write_text('{broken')
        with self.assertRaises(ValueError):store.ingest(self.data)
        self.assertEqual(path.read_text(),'{broken')

    def test_player_performance_joins_own_fixture_and_preserves_unknown_rating(self):
        from fm_app.performance import player_performance
        self.data['football']['player_matches']=[
            {'player_uid':1,'competition_id':100,'date':'2026-10-01','opponent_team_id':200,'has_stats':True,'minutes':90,'rating':7.5,'goals':0,'assists':0},
            {'player_uid':1,'competition_id':100,'date':'2026-10-08','opponent_team_id':201,'has_stats':True,'minutes':10,'rating':None,'goals':0,'assists':None},
            {'player_uid':1,'competition_id':900,'date':'2026-10-01','opponent_team_id':200,'has_stats':True,'minutes':90,'rating':10}]
        rows=player_performance(self.data,observations(self.data))
        self.assertEqual(rows[0]['minutes'],100);self.assertEqual(rows[0]['rating'],7.5)
        self.assertEqual(rows[0]['rating_sample'],1);self.assertEqual(rows[0]['goals'],0)

    def test_usage_uses_only_filtered_observed_minutes_and_known_ages(self):
        store=PerformanceStore(self.root)
        view=store.view(self.data)
        self.assertEqual(view['usage']['observed_minutes'],225)
        self.assertEqual(view['usage']['rated_players'],2)
        self.assertEqual(view['report_coverage'],{'linked':3,'with_minutes':3,'with_rating':3,
                                                  'matches_with_reports':2,'minimum_missing':30})
        self.assertIsNone(view['usage']['top11_share'])
        self.assertEqual(view['players'][0]['age'],self.data['players'][0]['age'])
        self.assertEqual(store.view(self.data,{'limit':1})['usage']['observed_minutes'],0)
        players=[{'minutes':100,'age':20,'rating':7}, {'minutes':50,'age':None,'rating':None}]
        self.assertEqual(squad_usage(players)['weighted_age'],20)
        self.assertEqual(squad_usage(players)['age_minutes'],100)
        self.assertEqual(squad_usage(players)['under21_share'],100)
        self.assertIsNone(squad_usage([])['top11_share'])
        self.assertEqual(squad_usage([{'minutes':10,'age':20,'rating':7} for _ in range(12)])['top11_share'],91.7)

    def test_retained_metric_origin_survives_multiple_imports(self):
        store=PerformanceStore(self.root);store.ingest(self.data);origin=self.data['id']
        self.data['football']['team_stats']=[];self.data['id']='second';store.ingest(self.data)
        self.data['id']='third';store.ingest(self.data)
        self.assertEqual(store.view(self.data)['matches'][0]['metric_sources']['xg_for'],origin)


if __name__=='__main__':unittest.main()
