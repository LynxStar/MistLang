import subprocess, re, collections, hashlib, json, sys
R = sys.argv[1]
M = sys.argv[2]
OUT = sys.argv[3]
def git(*a):
    return subprocess.run(["git", "-C", R, *a], capture_output=True, text=True).stdout
files = [l for l in git("ls-tree", "-r", "--name-only", M, "--", "Test/Mist.Tests", "Test/Mist.CLI.Tests").splitlines() if l.endswith(".cs")]
TIER = re.compile(r'Trait\("Tier",\s*"(\d)"\)')
CLASS = re.compile(r"^\s*(?:public|internal)?\s*(?:static\s+|sealed\s+|abstract\s+|partial\s+)*class\s+(\w+)")
METHOD = re.compile(r"^\s*public\s+(?:static\s+)?(?:async\s+)?[\w<>\[\], ?]+\s+([A-Z]\w*)\s*\(")
RAW = re.compile(r'\$*"""[\s\S]*?"""')
VERB = re.compile(r'\$?@\$?"(?:[^"]|"")*"')
STR = re.compile(r'\$?"(?:\\.|[^"\\\n])*"')
CHR = re.compile(r"'(?:\\.|[^'\\])'")
NUM = re.compile(r"(?<![\w.])\d[\d_]*(?:\.\d+)?[a-zA-Z]*\b")
BOOL = re.compile(r"\b(?:true|false)\b")
COM = re.compile(r"//[^\n]*")
def shape(body):
    b = RAW.sub("S", body); b = VERB.sub("S", b); b = STR.sub("S", b); b = CHR.sub("C", b)
    b = COM.sub("", b); b = NUM.sub("N", b); b = BOOL.sub("B", b)
    return re.sub(r"\s+", "", b)
class_tier = {}
src = {f: git("show", f"{M}:{f}") for f in files}
for f, text in src.items():
    block = []
    for ln in text.split("\n"):
        s = ln.strip()
        if s.startswith("["): block.append(s); continue
        mc = CLASS.match(ln)
        if mc:
            t = TIER.search(" ".join(block))
            if t: class_tier[mc.group(1)] = t.group(1)
        if s and not s.startswith("//"): block = []
methods = []
for f, text in src.items():
    lines = text.split("\n"); block = []; cls = None; i = 0
    while i < len(lines):
        ln = lines[i]; s = ln.strip()
        if s.startswith("["):
            block.append(s); i += 1; continue
        mc = CLASS.match(ln)
        if mc: cls = mc.group(1); block = []; i += 1; continue
        mm = METHOD.match(ln)
        if mm and block:
            j = " ".join(block)
            kind = "Property" if "[Property" in j else "Theory" if "[Theory" in j else "Fact" if "[Fact" in j else None
            if kind:
                # collect body by brace matching from the signature line
                k = i; depth = 0; started = False; buf = []
                while k < len(lines):
                    l2 = lines[k]; buf.append(l2)
                    cleaned = STR.sub("S", CHR.sub("C", l2))
                    for ch in cleaned:
                        if ch == "{": depth += 1; started = True
                        elif ch == "}": depth -= 1
                    if started and depth <= 0: break
                    if not started and l2.rstrip().endswith(";") and "=>" in "".join(buf): break
                    k += 1
                full = "\n".join(buf)
                sig_end = full.find(")")
                body = full[full.find("{") if "{" in full else full.find("=>"):]
                params = full[full.find("(") + 1: sig_end]
                t = TIER.search(j)
                tier = t.group(1) if t else class_tier.get(cls)
                rows = sum(1 for b in block if b.startswith("[InlineData"))
                methods.append({"file": f, "cls": cls, "name": mm.group(1), "kind": kind, "tier": tier, "rows": rows,
                                "shape": hashlib.md5((re.sub(r"\s+", "", params) + "|" + shape(body)).encode()).hexdigest(), "lines": len(buf)})
                i = k + 1; block = []; continue
            block = []; i += 1; continue
        if s and not s.startswith("//"): block = []
        i += 1
json.dump(methods, open(f"{OUT}/methods.json", "w"))
facts = [m for m in methods if m["kind"] == "Fact"]
print("test methods:", len(methods), " facts:", len(facts), " theories:", sum(1 for m in methods if m["kind"] == "Theory"))
def groups(ms, key):
    g = collections.defaultdict(list)
    for m in ms: g[key(m)].append(m)
    return [v for v in g.values() if len(v) > 1]
for label, ms in (("FACTS", facts), ("THEORIES", [m for m in methods if m["kind"] == "Theory"])):
    same_class = groups(ms, lambda m: (m["cls"], m["shape"]))
    any_class = groups(ms, lambda m: m["shape"])
    n1 = sum(len(g) for g in same_class); n2 = sum(len(g) for g in any_class)
    print(f"{label}: same code, different literals, within one class: {n1} methods in {len(same_class)} groups (would merge into {len(same_class)}); anywhere: {n2} methods in {len(any_class)} groups")
    sizes = collections.Counter("2" if len(g) == 2 else "3-4" if len(g) <= 4 else "5-9" if len(g) <= 9 else "10+" for g in same_class)
    print("   group sizes within a class:", dict(sizes), " methods in groups of 5+:", sum(len(g) for g in same_class if len(g) >= 5))
    if label == "FACTS":
        byf = collections.Counter(); tot = collections.Counter()
        for m in ms: tot[m["file"].split("/")[2] if m["file"].count("/") > 2 else "(root)"] += 1
        for g in same_class:
            for m in g: byf[m["file"].split("/")[2] if m["file"].count("/") > 2 else "(root)"] += 1
        print("   by folder (in groups / facts):", [(d, byf[d], tot[d]) for d, _ in tot.most_common(8)])
        bt = collections.Counter(m["tier"] for g in same_class for m in g)
        print("   by tier:", dict(bt))
        for g in sorted(same_class, key=lambda g: -len(g))[:12]:
            print(f"   {len(g):3d} x  {g[0]['file'].split('/',2)[2]} :: e.g. {g[0]['name']}, {g[1]['name']}  ({g[0]['lines']} lines each)")
        open(f"{OUT}/fact-clone-groups.json", "w").write(json.dumps([[{"file": m["file"], "cls": m["cls"], "name": m["name"]} for m in g] for g in sorted(same_class, key=lambda g: -len(g))]))

# ---- looser bound: same statement structure within a class, names ignored
KEY = set("var new return if else foreach for while switch case default await async using is not null and or throw try catch finally typeof nameof out ref in this base static void int string bool true false".split())
IDENT = re.compile(r"[A-Za-z_]\w*")
def loose(body):
    b = RAW.sub("S", body); b = VERB.sub("S", b); b = STR.sub("S", b); b = CHR.sub("C", b)
    b = COM.sub("", b); b = NUM.sub("N", b)
    b = IDENT.sub(lambda m: m.group(0) if m.group(0) in KEY or m.group(0) in ("S", "C", "N", "Assert") else "I", b)
    return re.sub(r"\s+", "", b)
loose_methods = []
for f, text in src.items():
    lines = text.split("\n"); block = []; cls = None; i = 0
    while i < len(lines):
        ln = lines[i]; s = ln.strip()
        if s.startswith("["):
            block.append(s); i += 1; continue
        mc = CLASS.match(ln)
        if mc: cls = mc.group(1); block = []; i += 1; continue
        mm = METHOD.match(ln)
        if mm and block:
            j = " ".join(block)
            if "[Fact" in j:
                k = i; depth = 0; started = False; buf = []
                while k < len(lines):
                    l2 = lines[k]; buf.append(l2)
                    cleaned = STR.sub("S", CHR.sub("C", l2))
                    for ch in cleaned:
                        if ch == "{": depth += 1; started = True
                        elif ch == "}": depth -= 1
                    if started and depth <= 0: break
                    if not started and l2.rstrip().endswith(";") and "=>" in "".join(buf): break
                    k += 1
                full = "\n".join(buf)
                body = full[full.find("{") if "{" in full else full.find("=>"):]
                stm = body.count(";")
                loose_methods.append((cls, loose(body), stm, f, mm.group(1)))
                i = k + 1; block = []; continue
            block = []; i += 1; continue
        if s and not s.startswith("//"): block = []
        i += 1
g = collections.defaultdict(list)
for cls, sh, stm, f, name in loose_methods:
    if stm >= 3: g[(cls, sh)].append((f, name))
lg = [v for v in g.values() if len(v) > 1]
print("LOOSE (facts with 3+ statements, same structure in one class, names ignored):", sum(len(v) for v in lg), "methods in", len(lg), "groups; in groups of 5+:", sum(len(v) for v in lg if len(v) >= 5), "; of", sum(1 for x in loose_methods if x[2] >= 3), "facts with 3+ statements")
byf = collections.Counter()
for v in lg:
    for f, n in v: byf[f.split("/")[2] if f.count("/") > 2 else "(root)"] += 1
print("   by folder:", byf.most_common(8))
for v in sorted(lg, key=lambda v: -len(v))[:8]:
    print(f"   {len(v):3d} x  {v[0][0].split('/',2)[2]} :: e.g. {v[0][1]}, {v[1][1]}")
