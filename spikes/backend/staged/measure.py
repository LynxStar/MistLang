#!/usr/bin/env python3
"""Print Markdown tables from a MIST_STAGED_CENSUS report."""
import argparse
from collections import Counter
from pathlib import Path


OUTCOMES = ("lowered", "refused", "rejected", "crashed")


def table(headers, rows):
    def line(cells):
        return "| " + " | ".join(str(cell).replace("|", r"\|") for cell in cells) + " |"

    print(line(headers))
    print(line(["---"] + ["---:"] * (len(headers) - 1)))
    for row in rows:
        print(line(row))
    print()


def construct(reason):
    if reason.startswith("type: generic construction "):
        return "type: generic construction"
    if reason.startswith("type:"):
        return reason.split(" (", 1)[0]
    if reason.startswith("property ") and reason.endswith(" without a standalone getter"):
        return "property without a standalone getter"
    if reason.startswith("missing body for "):
        return "missing getter body"
    if reason.startswith("pattern: type test through a union for "):
        return "pattern: type test for a non-constituent"
    return reason


def totals(bodies):
    outcomes = Counter()
    statements = Counter()
    for _, _, size, outcome, _ in bodies:
        outcomes[outcome] += 1
        statements[outcome] += size
    return [len(bodies), *(outcomes[k] for k in OUTCOMES),
            sum(statements.values()), *(statements[k] for k in OUTCOMES)]


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("report", type=Path)
    parser.add_argument("--top", type=int, default=40)
    args = parser.parse_args()

    bodies = []
    standard = Counter()
    definitions = set()
    declarations = set()
    crashes = []
    with args.report.open(encoding="utf-8") as report:
        if report.readline().rstrip("\n") != "kind\ttype\tmember\torigin\tstatements\toutcome\tdetails...":
            parser.error("expected a staged census TSV")
        for line in report:
            kind, owner, member, origin, size, outcome, *details = line.rstrip("\n").split("\t")
            if kind == "body":
                bodies.append((owner, origin, int(size), outcome, {construct(reason) for reason in details}))
            elif kind == "waits":
                waits = int(outcome)
            elif kind == "declaration":
                declarations.add((owner, member, origin, *details))
            elif kind == "crash":
                crashes.append((owner, member, origin, outcome, *details))
            elif origin == "Standard":
                standard[kind] += 1
                if kind == "type":
                    definitions.add(member)

    print("### Body coverage\n")
    groups = [("All", bodies)]
    for origin in ("User", "Standard", "Ambient"):
        group = [body for body in bodies if body[1] == origin]
        if group or origin != "Ambient":
            groups.append((origin, group))
    headers = ("Scope", "Bodies reached", "Lowered", "Refused", "Rejected", "Crashed",
               "Statements reached", "Lowered", "Refused", "Rejected", "Crashed")
    for label, minimum in (("All sizes", 0), ("20 or more statements", 20)):
        print(f"**{label}**\n")
        table(headers, [(name, *totals([body for body in group if body[2] >= minimum]))
                        for name, group in groups])

    print("### Standard reach\n")
    table(("Reached", "Count"), [
        ("Type instances", standard["type"]),
        ("Distinct type definitions", len(definitions)),
        ("Method and accessor keys", standard["member"]),
        ("Field slots", standard["field"]),
        ("Bound bodies", sum(body[1] == "Standard" for body in bodies)),
        ("Bound statements", sum(body[2] for body in bodies if body[1] == "Standard")),
    ])
    print(f"Stage 4 marked **{waits}** lowered members as waiting.\n")

    print("### Body blockers\n")
    blocked, weight, only = Counter(), Counter(), Counter()
    for _, _, size, outcome, reasons in bodies:
        if outcome != "refused":
            continue
        for reason in reasons:
            blocked[reason] += 1
            weight[reason] += size
            only[reason] += len(reasons) == 1
    ranked = sorted(blocked, key=lambda reason: (-blocked[reason], reason))
    print(f"Observed **{len(ranked)}** distinct body blockers.\n")
    table(("Construct", "Bodies blocked", "Statements in those bodies", "Only blocker"),
          [(reason, blocked[reason], weight[reason], only[reason]) for reason in ranked[:args.top]])

    print("### Declaration refusals\n")
    counts = Counter(details for _, _, _, details in declarations)
    print(f"Recorded **{len(declarations)}** distinct declaration refusals.\n")
    table(("Construct", "Declarations"),
          sorted(counts.items(), key=lambda entry: (-entry[1], entry[0]))[:args.top])

    print("### Bodies the check rejected\n")
    rejected = [(owner, size, reasons) for owner, _, size, outcome, reasons in bodies if outcome == "rejected"]
    if rejected:
        table(("Type", "Statements", "Findings"), [(owner, size, "; ".join(sorted(reasons))) for owner, size, reasons in rejected])
    else:
        print("The check accepted every lowered body.\n")

    print("### Crashes\n")
    if crashes:
        table(("Type", "Member", "Origin", "Stage", "Exception"), [row[:-1] for row in crashes])
    else:
        print("The four stages completed with no recorded crashes.\n")


if __name__ == "__main__":
    main()
