import subprocess, re, collections, hashlib, json, sys
R = sys.argv[2]
M = sys.argv[1]
OUT = sys.argv[3]
def git(*a): return subprocess.run(["git", "-C", R, *a], capture_output=True, text=True).stdout
files = [l for l in git("ls-tree", "-r", "--name-only", M, "--", "Test").splitlines() if l.endswith(".cs")]
NEW = re.compile(r"new (?:Mist\.Lexing\.)?MistLexer\(\)|new (?:Mist\.Parsing\.)?MistParser\(\)")
SIG = re.compile(r"^\s*(?:private|internal|public|protected)?\s*static\s+([\w<>\[\]?(), .]+?)\s+(\w+)\s*\(([^)]*)\)")
STR = re.compile(r'\$?"(?:\\.|[^"\\\n])*"')
def body_from(lines, i):
    k = i; depth = 0; started = False; buf = []
    while k < len(lines):
        l2 = lines[k]; buf.append(l2)
        for ch in STR.sub("S", l2):
            if ch == "{": depth += 1; started = True
            elif ch == "}": depth -= 1
        if started and depth <= 0: break
        if not started and l2.rstrip().endswith(";") and "=>" in "".join(buf): break
        k += 1
    return "\n".join(buf), k
rows = []; perfile = {}
for f in files:
    if "/Helpers/" in f: continue
    text = git("show", f"{M}:{f}")
    if not NEW.search(text): continue
    lines = text.split("\n"); helpers = []; i = 0
    uses_field = bool(re.search(r"(Lexer|Parser|lexer|parser)\s*=\s*new", text))
    while i < len(lines):
        m = SIG.match(lines[i])
        if m and "[" not in lines[i-1].strip()[:1]:
            full, k = body_from(lines, i)
            if re.search(r"\.Lex\(|\.Parse\(|MistPrettyPrinter\.Print|ParseOrFail\(|ParseSource\(", full) and not re.search(r"\[(Fact|Theory|Property)", "\n".join(lines[max(0,i-4):i])):
                norm = re.sub(r"\s+", "", STR.sub("S", re.sub(r"//[^\n]*", "", full[full.find(")")+1:])))
                helpers.append({"ret": m.group(1).strip(), "name": m.group(2), "params": re.sub(r"\s+", " ", m.group(3)).strip(), "lines": k - i + 1, "shape": hashlib.md5(norm.encode()).hexdigest()[:8]})
                i = k + 1; continue
        i += 1
    perfile[f] = helpers
    for h in helpers: rows.append((f, h))
json.dump(perfile, open(OUT + "/perfile.json", "w"), indent=1)
print("files constructing lexer/parser outside Helpers:", len(perfile), "| with at least one private parse helper:", sum(1 for v in perfile.values() if v), "| helper methods:", len(rows), "| helper lines:", sum(h["lines"] for _, h in rows))
byname = collections.Counter(h["name"] for _, h in rows)
print("by name:", byname.most_common(30))
bysig = collections.Counter((h["ret"], h["name"], h["params"]) for _, h in rows)
print("by signature:")
for (r, n, p), c in bysig.most_common(25): print(f"  {c:3d}  {r} {n}({p})")
byshape = collections.defaultdict(list)
for f, h in rows: byshape[h["shape"]].append((f, h["name"]))
print("distinct bodies:", len(byshape), "| bodies shared by 2+ files:", sum(1 for v in byshape.values() if len(v) > 1), "covering", sum(len(v) for v in byshape.values() if len(v) > 1), "methods")
for s, v in sorted(byshape.items(), key=lambda x: -len(x[1]))[:8]: print(f"  {len(v):3d}x {v[0][1]}  e.g. {v[0][0].split('/',2)[2]}")
nohelper = [f for f, v in perfile.items() if not v]
print("files with no detected helper:", len(nohelper)); 
for f in nohelper[:40]: print("   ", f.split("/",1)[1])
folder = collections.Counter(f.split("/")[2] if f.count("/") > 2 else "(root)" for f in perfile)
print("by folder:", folder.most_common())
