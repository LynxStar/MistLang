#!/usr/bin/env python3
"""Summarise a MIST_SPIKE_LOWERED_REPORT file (MIST-4560 spike).

One input line per emitted body: type, member, body offset, kind, statements, outcome, number, reasons.
A body emitted more than once (struct absorption, per-closing copies) is counted once; it counts as lowered
only if every emission was lowered.
"""
import collections
import sys

rows = {}
for line in open(sys.argv[1], encoding="utf-8"):
    parts = line.rstrip("\n").split("\t")
    if len(parts) < 8:
        continue
    owner, name, offset, kind, statements, outcome, _, reasons = parts[:8]
    key = (owner, name, offset)
    reasons = [r for r in reasons.split(" | ") if r]
    previous = rows.get(key)
    if previous is None:
        rows[key] = [kind, int(statements), outcome == "lowered", set(reasons)]
    else:
        previous[2] = previous[2] and outcome == "lowered"
        previous[3].update(reasons)

total = len(rows)
statements = sum(r[1] for r in rows.values())
lowered = [r for r in rows.values() if r[2]]
print(f"bodies: {total}, lowered: {len(lowered)} ({100 * len(lowered) / total:.1f}%)")
print(f"statements: {statements}, lowered: {sum(r[1] for r in lowered)} ({100 * sum(r[1] for r in lowered) / statements:.1f}%)")

by_kind = collections.Counter()
lowered_by_kind = collections.Counter()
for kind, _, taken, _ in rows.values():
    by_kind[kind] += 1
    lowered_by_kind[kind] += taken
print("\nby member kind (bodies, lowered):")
for kind, count in by_kind.most_common():
    print(f"  {kind}: {count}, {lowered_by_kind[kind]}")

def group(reason):
    # "type: optional (value)" and "type: optional (local)" are one construct.
    return reason.split(" (")[0] if reason.startswith("type:") else reason

appears = collections.Counter()
only = collections.Counter()
weight = collections.Counter()
for kind, count, taken, reasons in rows.values():
    if taken:
        continue
    groups = {group(r) for r in reasons}
    for g in groups:
        appears[g] += 1
        weight[g] += count
    if len(groups) == 1:
        only[next(iter(groups))] += 1

limit = int(sys.argv[2]) if len(sys.argv) > 2 else 40
print(f"\nblocking constructs (bodies blocked, statements in them, bodies where it is the only blocker), top {limit}:")
for g, count in appears.most_common(limit):
    print(f"  {count:5d} {weight[g]:6d} {only[g]:5d}  {g}")
print(f"\ndistinct blocking constructs: {len(appears)}")
blocked = [r for r in rows.values() if not r[2]]
histogram = collections.Counter(min(len({group(x) for x in r[3]}), 6) for r in blocked)
print("blocked bodies by number of distinct blockers (6 = six or more):", dict(sorted(histogram.items())))
