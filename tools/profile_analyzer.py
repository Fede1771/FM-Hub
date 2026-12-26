"""Measure reproducible synthetic analyzer work; optional Pyinstrument is dev-only."""
import argparse
import json
from pathlib import Path
import platform
import statistics
import sys
import time

ROOT = Path(__file__).resolve().parents[1]
sys.path[:0] = [str(ROOT), str(ROOT / 'tests')]
from football_fixtures import football_dataset
from fixtures import player
from fm_app.analysis import analyze
from fm_app.matchday import plan_matches
from fm_app.market import plan_recruitment


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--output', type=Path, default=ROOT / 'build/performance/analyzer')
    parser.add_argument('--profile', action='store_true', help='Write a Pyinstrument HTML/text call profile.')
    args = parser.parse_args()
    args.output.mkdir(parents=True, exist_ok=True)
    data = football_dataset()
    data['players'] += [dict(player(1000+i, position), condition=96, sharpness=92) for i, position in enumerate(('dl','dr','aml','amr'))]
    work = {
        'analyze_possession': lambda: analyze(data, 'possession'),
        'three_match_rotation': lambda: plan_matches(data, {'formation':'433','count':3,'max_starts':2,'include_youth':True,'youth_starts':2}),
        'joint_recruitment': lambda: plan_recruitment(data, {'formation':'433','budget':2200,'max_signings':2,'positions':['MC','DC']}),
        'json_roundtrip': lambda: json.loads(json.dumps(data, ensure_ascii=False)),
    }
    # Warm native imports separately; measure steady work, not installation/import noise.
    for operation in work.values(): operation()
    measurements = {}
    for name, operation in work.items():
        samples = []
        for _ in range(7):
            start = time.perf_counter(); operation(); samples.append((time.perf_counter() - start) * 1000)
        ordered = sorted(samples)
        p95 = ordered[min(len(ordered) - 1, int(len(ordered) * 0.95))]
        measurements[name] = {'median_ms': statistics.median(samples), 'p95_ms': p95, 'samples_ms': samples}
    profile_written = False
    if args.profile:
        from pyinstrument import Profiler
        profiler = Profiler(interval=.001)
        profiler.start()
        for _ in range(4):
            for operation in work.values(): operation()
        profiler.stop()
        (args.output / 'analyzer-profile.html').write_text(profiler.output_html(), encoding='utf-8')
        (args.output / 'analyzer-profile.txt').write_text(profiler.output_text(unicode=True, color=False, show_all=True), encoding='utf-8')
        profile_written = True
    result = {'synthetic_only':True,'python':platform.python_version(),'samples_per_operation':7,
              'pyinstrument_profile':profile_written,'measurements':measurements,
              'scope':'Synthetic steady workloads; excludes real .fm extraction and complete application startup.'}
    (args.output / 'analyzer-benchmark.json').write_text(json.dumps(result,indent=2)+'\n',encoding='utf-8')
    print(json.dumps(result,ensure_ascii=False))


if __name__ == '__main__': main()
