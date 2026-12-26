"""python3 measure.py closed.families lowered.tsv both.tsv [limit]"""
from collections import Counter, defaultdict
from pathlib import Path
import sys


def rows(path):
    return [line.split("\t") for line in Path(path).read_text(encoding="utf-8").splitlines()]


def census(families, column):
    totals = defaultdict(Counter)
    for row in families:
        for key in (row[column], "total"):
            totals[key].update(declarations=1, closed=int(row[2]), open=int(row[3]))
    for key in sorted(totals, key=lambda key: -totals[key]["declarations"]):
        print(key, *totals[key].values(), sep="\t")


def bodies(lines, origins=False):
    groups = defaultdict(list)
    for row in lines:
        owner, method = row[9:11] if origins else row[:2]
        groups[owner, method, row[2]].append(row)
    return groups


def lowered(rows):
    return all(row[5] == "lowered" for row in rows)


def share(groups):
    taken = [rows for rows in groups if lowered(rows)]
    return len(taken), len(groups), statements(taken), statements(groups)


def statements(groups):
    return sum(int(group[0][4]) for group in groups)


def blockers(groups):
    counts = defaultdict(Counter)
    for body in groups:
        reasons = {r.split(" (")[0] if r.startswith("type:") else r
                   for row in body for r in row[7].split(" | ") if r}
        for reason in reasons:
            counts[reason].update(bodies=1, statements=int(body[0][4]), sole=int(len(reasons) == 1))
    return counts


families = rows(sys.argv[1])
census(families, 4)
census([f for f in families if f[4] == "closed"], 0)
before, both = rows(sys.argv[2]), rows(sys.argv[3])
base, distinct, sources = bodies(before), bodies(both), bodies(both, True)
copies = [row for row in both if row[:2] != row[9:11]]
print("lowered bodies, all bodies, lowered statements, all statements")
for label, groups in (("before", base), ("both", distinct), ("by origin", sources),
                      ("copies", bodies(copies)), ("copy origins", bodies(copies, True))):
    print(label, *share(groups.values()))
for label, lines in (("before", before), ("both", both)):
    print(label, len(lines), Counter(row[5] for row in lines))
print("different source keys", len(base.keys() ^ sources.keys()))
for change in (True, False):
    changed = [sources[k] for k in base.keys() & sources.keys()
               if lowered(sources[k]) == change and lowered(base[k]) != change]
    print("gained" if change else "lost", len(changed), statements(changed))
for key, group in bodies(copies, True).items():
    if len(base.get(key, [])) > 1:
        print("repeated before", *key, len(base[key]), "now", len(group), "lowered", sum(lowered([r]) for r in group))
if all(len(row) >= 17 for row in before + both):
    originals = [row for key in bodies(copies, True) for row in base.get(key, [])]
    for label, lines in (("before", before), ("both", both), ("originals", originals), ("copies", copies)):
        print(label, "plan, type copy, method copy, width, receiver",
              *(sum(row[i] == "True" for row in lines) for i in range(12, 17)))
    active = {tuple(row[:3]) for row in originals if "True" in row[13:16]}
    from_active = [row for row in copies if (row[9], row[10], row[2]) in active]
    print("copies with previously active scopes", *share(bodies(from_active).values()))
    print("new bodies outside the copies")
    for key in sorted(base.keys() & sources.keys() - bodies(copies, True).keys()):
        if lowered(sources[key]) and not lowered(base[key]):
            print(*key, sources[key][0][4])
left, right = blockers(base.values()), blockers(distinct.values())
print("distinct blockers", len(left), len(right))
limit = int(sys.argv[4]) if len(sys.argv) > 4 else 20
for reason in sorted(left.keys() | right.keys(), key=lambda r: (-max(left[r]["bodies"], right[r]["bodies"]), r))[:limit]:
    print(reason, *(counts[reason][key] for counts in (left, right) for key in ("bodies", "statements", "sole")), sep="\t")
