"""Pools the request durations of several k6 runs and prints p50 / p95 / p99.

Why: one 60 s run of the slow setup has only about 100 requests, so its p99 is close to the single
slowest request. Pooling 5 runs gives 500+ requests per percentile, and for the fast setups several
thousand. k6 must be started with --out json=<file> for every run.

Usage: python pool_p99.py <label> <durations.csv> <k6-json-output> [<k6-json-output> ...]
Writes one request duration (milliseconds) per line to <durations.csv> as evidence.
Percentile method: linear interpolation between the two nearest values, the same as k6.
"""
import json
import sys


def percentile(sorted_values, fraction):
    position = (len(sorted_values) - 1) * fraction
    low = int(position)
    high = min(low + 1, len(sorted_values) - 1)
    return sorted_values[low] + (sorted_values[high] - sorted_values[low]) * (position - low)


def read_durations(path):
    durations = []
    with open(path, encoding="utf-8") as file:
        for line in file:
            if '"http_req_duration"' not in line:
                continue
            entry = json.loads(line)
            if entry.get("type") == "Point" and entry.get("metric") == "http_req_duration":
                durations.append(entry["data"]["value"])
    return durations


def main():
    label, csv_path, *run_files = sys.argv[1:]
    per_run = [read_durations(path) for path in run_files]
    pooled = sorted(value for run in per_run for value in run)
    with open(csv_path, "w", encoding="utf-8") as out:
        out.write("http_req_duration_ms\n")
        for value in pooled:
            out.write(f"{value:.2f}\n")
    print(f"{label}: {len(run_files)} runs, {len(pooled)} requests ({', '.join(str(len(r)) for r in per_run)} per run)")
    print(f"  pooled p50={percentile(pooled, 0.50):.0f} ms  p95={percentile(pooled, 0.95):.0f} ms  "
          f"p99={percentile(pooled, 0.99):.0f} ms  max={pooled[-1]:.0f} ms")
    for index, run in enumerate(per_run, 1):
        run = sorted(run)
        print(f"  run {index}: n={len(run)} p50={percentile(run, 0.50):.0f} ms  p99={percentile(run, 0.99):.0f} ms")


main()
