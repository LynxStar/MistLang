#!/usr/bin/env python3
"""Summarise a MIST_SPIKE_LOWERED_REPORT file (MIST-4566 spike).

One input line per emitted body: type, member, body offset, kind, statements, outcome, number, reasons, releases,
and from this spike on: the copy the body was emitted for (empty when it is no copy) and what the type arguments decided.

usage: measure.py report.tsv [top] [all|copies|plain]
The third argument restricts the ranked blockers to emissions that are copies, or to those that are not.
"""
import collections
import sys

path = sys.argv[1]
limit = int(sys.argv[2]) if len(sys.argv) > 2 else 30
scope = sys.argv[3] if len(sys.argv) > 3 else "all"

emissions = []
for line in open(path, encoding="utf-8"):
    parts = line.rstrip("\n").split("\t")
    if len(parts) < 8:
        continue
    parts += [""] * (11 - len(parts))
    owner, name, offset, kind, statements, outcome, _, reasons, _, copy, decided = parts[:11]
    emissions.append({
        "key": (owner, name, offset), "kind": kind, "statements": int(statements), "lowered": outcome == "lowered",
        "reasons": [r for r in reasons.split(" | ") if r], "copy": copy, "decided": [d for d in decided.split(" | ") if d],
    })


def share(part, whole):
    return f"{part} of {whole} ({100 * part / whole:.1f}%)" if whole else "0 of 0"


def group(reason):
    # "type: optional (value)" and "type: optional (local)" are one construct.
    return reason.split(" (")[0] if reason.startswith("type:") else reason


def summary(title, rows):
    print(f"== {title}")
    print("emissions lowered:", share(sum(e["lowered"] for e in rows), len(rows)))
    print("statements lowered, by emission:",
          share(sum(e["statements"] for e in rows if e["lowered"]), sum(e["statements"] for e in rows)))
    bodies = collections.defaultdict(list)
    for e in rows:
        bodies[e["key"]].append(e)
    every = [k for k, v in bodies.items() if all(e["lowered"] for e in v)]
    some = [k for k, v in bodies.items() if any(e["lowered"] for e in v)]
    total = sum(v[0]["statements"] for v in bodies.values())
    print("distinct bodies, every emission lowered:", share(len(every), len(bodies)))
    print("distinct bodies, some emission lowered:", share(len(some), len(bodies)))
    print("statements in distinct bodies, every emission lowered:", share(sum(bodies[k][0]["statements"] for k in every), total))
    kinds = collections.Counter(v[0]["kind"] for v in bodies.values())
    lowered = collections.Counter(bodies[k][0]["kind"] for k in every)
    print("by member kind:", ", ".join(f"{kind} {lowered[kind]} of {count}" for kind, count in kinds.most_common()))
    return bodies


bodies = summary("all emissions", emissions)
copies = [e for e in emissions if e["copy"]]
if copies:
    print()
    summary("emissions that are a copy", copies)
    print()
    summary("emissions that are no copy", [e for e in emissions if not e["copy"]])
    decided = collections.Counter(d for e in copies for d in e["decided"])
    lowered = collections.Counter(d for e in copies if e["lowered"] for d in e["decided"])
    with_decision = sum(1 for e in copies if e["decided"])
    print(f"\ndecided by the type arguments: {with_decision} copy emissions, "
          f"{len({e['key'] for e in copies if e['decided']})} distinct bodies")
    for what, count in decided.most_common():
        print(f"  {count:5d} (in lowered emissions {lowered[what]:4d})  {what}")

chosen = [e for e in emissions if scope == "all" or (scope == "copies") == bool(e["copy"])]
rows = {}
for e in chosen:
    row = rows.setdefault(e["key"], [e["statements"], True, set()])
    row[1] = row[1] and e["lowered"]
    row[2].update(group(r) for r in e["reasons"])

appears, only, weight = collections.Counter(), collections.Counter(), collections.Counter()
for count, taken, groups in rows.values():
    if taken:
        continue
    for g in groups:
        appears[g] += 1
        weight[g] += count
    if len(groups) == 1:
        only[next(iter(groups))] += 1

print(f"\nblocking constructs over {scope} (bodies blocked, statements in them, bodies where it is the only blocker), top {limit}:")
for g, count in appears.most_common(limit):
    print(f"  {count:5d} {weight[g]:6d} {only[g]:5d}  {g}")
blocked = [r for r in rows.values() if not r[1]]
print(f"\ndistinct blocking constructs: {len(appears)}")
histogram = collections.Counter(min(len(r[2]), 6) for r in blocked)
print("blocked bodies by number of distinct blockers (6 = six or more):", dict(sorted(histogram.items())))
