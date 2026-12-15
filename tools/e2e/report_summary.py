"""Prints a one-screen summary of an E2E report (e2e-<id>.json). Shared by the PC and the Mac runner.
Usage: python3 tools/e2e/report_summary.py <report.json>
"""
import json
import sys

r = json.load(open(sys.argv[1], encoding="utf-8-sig"))
print(f"{r['Id']}  {r['Phase']}  plugin {r['PluginVersion']}  {r['Language']}  {r['StartedUtc']} -> {r['FinishedUtc']}")
for s in r["Stages"]:
    print(f"  {s['Outcome']:<8} {s['Id']:<16} {s['DurationMs']:>8} ms  {s['Detail']}")
print(sys.argv[1])
