#!/usr/bin/env python3
"""What the lowering of optionals and unions covers (MIST-4577), read from a MIST_SPIKE_LOWERED_REPORT file.

usage: measure.py report.tsv [list]
Prints coverage with the bodies of 20 statements or more, then the bodies an optional or a union still keeps out.
`list` names the bodies that nothing else keeps out. The ranking of every blocker is ../../lowered-copies/measure.py.
"""
import collections
import sys

MINE = ("type: optional", "type: union", "pattern: type test from optional", "pattern: type test through", "absence:",
        "access: conditional", "call: conditional", "local: narrowed", "assignment: coalescing", "coalescing:",
        "printer: union", "printer: payload", "printer: argument lent", "backend: parameter that is the lent",
        "pattern: comparison of optional", "pattern: comparison of union", "pattern: binding of the unit",
        "printer: conversion", "printer: test")


def mine(reason):
    return reason.startswith(MINE) or (reason.startswith("conversion:") and ("optional" in reason or "union" in reason))


def group(reason):
    return reason.split(" (")[0] if reason.startswith("type:") else reason


def share(part, whole):
    return f"{part} of {whole} ({100 * part / whole:.1f}%)" if whole else "0 of 0"


emissions = lowered = 0
bodies = {}
for line in open(sys.argv[1], encoding="utf-8"):
    parts = line.rstrip("\n").split("\t")
    if len(parts) < 8:
        continue
    emissions += 1
    lowered += parts[5] == "lowered"
    body = bodies.setdefault((parts[0], parts[1], parts[2]), [int(parts[4]), True, set()])
    body[1] = body[1] and parts[5] == "lowered"
    body[2].update(group(reason) for reason in parts[7].split(" | ") if reason)

done = [body for body in bodies.values() if body[1]]
large = [body for body in bodies.values() if body[0] >= 20]
print("emissions lowered:", share(lowered, emissions))
print("distinct bodies lowered:", share(len(done), len(bodies)))
print("statements in them:", share(sum(body[0] for body in done), sum(body[0] for body in bodies.values())))
print("bodies of 20 statements or more lowered:", share(sum(body[1] for body in large), len(large)))

held = {key: body for key, body in bodies.items() if not body[1] and any(mine(reason) for reason in body[2])}
alone = {key: body for key, body in held.items() if all(mine(reason) for reason in body[2])}
print(f"bodies an optional or a union keeps out: {len(held)}, and nothing else: {len(alone)} "
      f"({sum(body[0] for body in alone.values())} statements)")
every = collections.Counter(reason for body in held.values() for reason in body[2] if mine(reason))
only = collections.Counter(reason for body in alone.values() for reason in body[2])
print("bodies  alone  reason")
for reason, count in every.most_common():
    print(f"{count:6d} {only[reason]:6d}  {reason}")
if len(sys.argv) > 2:
    for key, body in sorted(alone.items()):
        print(key[0], key[1], body[0], sorted(body[2]))
