"""Group complete paths, draw a sample and compute coverage on the recorded cases."""
from array import array
from collections import Counter, defaultdict
from hashlib import sha256
from pathlib import Path
import heapq
import json
import random
import sys

scratch = Path(sys.argv[1])
paths = {}


def intern(ids):
    if sys.byteorder == 'big':
        ids.byteswap()
    raw = ids.tobytes()
    key = sha256(raw).hexdigest()[:16]
    if paths.setdefault(key, raw) != raw:
        raise ValueError(f"Path ID collision: {key}")
    return key


def read(n):
    rows = {}
    seen = Counter()
    with (scratch / f'pass{n}.jsonl').open() as stream:
        for line in stream:
            row = json.loads(line)
            ids = array('I', row.pop('ids'))
            key = intern(ids)
            identity = tuple(row[k] for k in ('type', 'method', 'display', 'tier', 'source', 'kind'))
            seen[identity] += 1
            rows[identity + (seen[identity],)] = key
    print(n, len(rows), 'repeated displays', sum(v - 1 for v in seen.values()))
    return rows


def blocks(key):
    data = array('I', paths[key])
    if sys.byteorder == 'big':
        data.byteswap()
    return data


def greedy(pool, field):
    # Gains can only decrease. Recount the leader until it beats every remaining bound.
    heap = [(-len(paths[key]) // 4, case) for key, case in
            {cases[c][field]: c for c in reversed(pool)}.items()]
    heapq.heapify(heap)
    covered = set()
    picked = []
    while heap:
        _, case = heapq.heappop(heap)
        gain = set(blocks(cases[case][field])) - covered
        if not gain:
            continue
        if heap and (-len(gain), case) > heap[0]:
            heapq.heappush(heap, (-len(gain), case))
        else:
            picked.append(case)
            covered.update(gain)
    counts = Counter()
    for case in picked:
        counts.update(blocks(cases[case][field]))
    kept = []
    for case in reversed(picked):
        ids = blocks(cases[case][field])
        if all(counts[i] > 1 for i in ids):
            counts.subtract(ids)
        else:
            kept.append(case)
    assert counts.keys() == covered and all(counts.values())
    return len(covered), sorted(kept)


def category(group):
    if len(group) == 1:
        return 'unique'
    if len({cases[c]['class'] for c in group}) > 1:
        return 'several classes'
    if len({cases[c]['method'] for c in group}) == 1 and all(cases[c]['kind'] == 'row' for c in group):
        return 'one theory'
    return 'one class'


def tsv(file, header, rows):
    with file.open('w') as stream:
        print(*header, sep='\t', file=stream)
        for row in rows:
            fields = [str(v).replace('\t', r'\t').replace('\r', r'\r').replace('\n', r'\n') for v in row]
            print(*fields, sep='\t', file=stream)


first, second = read(1), read(2)
if first.keys() != second.keys():
    raise ValueError(list(first.keys() ^ second.keys())[:5])
cases = {}
members = defaultdict(list)
pools = defaultdict(list)
for i, key in enumerate(sorted(first), 1):
    cls, method, display, tier, file, kind, index = key
    cid = f'C{i:05}'
    prefix = cls + '.' + method
    args = display[len(prefix):] if display.startswith(prefix) else display
    a, b = first[key], second[key]
    cases[cid] = dict(zip(('case', 'class', 'method', 'arguments', 'tier', 'file', 'kind', 'places', 'path',
                           'places2', 'path2', 'status'),
                          (cid, cls, method, args, tier, file, kind, len(paths[a]) // 4, a,
                           len(paths[b]) // 4, b, 'unstable')))
    cases[cid]['union'] = a if a == b else intern(array('I', sorted(set(blocks(a)).union(blocks(b)))))
    if a == b:
        members[a].append(cid)
    folder = Path(file).relative_to('Test/Mist.Tests')
    folder = folder.parts[0] if len(folder.parts) > 1 else '(root)'
    for name in ('all', tier, folder, tier + '/' + folder):
        pools[name].append(cid)

groups = []
for path, group in members.items():
    status = category(group)
    for case in group:
        cases[case]['status'] = status
    if len(group) > 1:
        groups.append((path, len(group), status, ' '.join(group)))
groups.sort(key=lambda g: (-g[1], g[0]))
header = ('path', 'size', 'kind', 'cases')
tsv(Path('groups.tsv'), header, groups)

rng = random.Random(4869)
kinds = ['one theory', 'one class', 'several classes']
sample = []
for kind in kinds:
    candidates = sorted((g for g in groups if g[2] == kind), key=lambda g: g[3])
    sample.extend(rng.sample(candidates, min(30, len(candidates))))
    print(kind, len(candidates), sorted(Counter(g[1] for g in candidates).items()))
tsv(scratch / 'sample.tsv', header, sample)

print('Cases', Counter((c['tier'], c['kind']) for c in cases.values()))
print('Unstable', Counter((c['tier'], c['kind']) for c in cases.values() if c['status'] == 'unstable'))
print('Empty', Counter((c['tier'], c['kind']) for c in cases.values() if c['places'] == 0))
summary = []
picks = []
for name, pool in sorted(pools.items()):
    status = Counter(cases[c]['status'] for c in pool)
    results = []
    stable = not status['unstable']
    for field in ('path', 'path2', 'union'):
        if not stable or field == 'path':
            n, picked = greedy(pool, field)
        picks.append((name, field, ' '.join(picked)))
        results.extend([n, len(picked)])
        if name == 'all':
            selected = set(picked)
            for cid in pool:
                cases[cid]['pick_' + field] = int(cid in selected)
    sizes = Counter(len(members[cases[c]['path']]) for c in pool
                    if cases[c]['status'] in kinds)
    summary.append((name, len(pool), *(status[k] for k in ['unique', *kinds, 'unstable']),
                    sum(cases[c]['places'] == 0 for c in pool), *results,
                    ' '.join(f'{size}={sizes[size]}' for size in sorted(sizes)) or '-'))
    print(name, *results)
tsv(Path('cases.tsv'), next(iter(cases.values())).keys(), (r.values() for r in cases.values()))
tsv(Path('summary.tsv'), ['scope', 'cases', 'unique', *kinds, 'unstable', 'empty', 'blocks1',
                          'greedy1', 'blocks2', 'greedy2', 'blocks_union', 'greedy_union',
                          'group size=cases'], summary)
tsv(scratch / 'greedy.tsv', ('scope', 'field', 'cases'), picks)
