# Which Mist tests follow the same compiler path?

At `3dd9fcccb3ea028bf6e0a9c0c2f2b0bf32755154`, **23,741 of 27,883 cases (85.1%)** had a stable path unique among stable cases. Another 4,107 shared 1,531 paths. The other 35 changed paths between recordings.

| Tier | Cases | Unique | One theory | One class | Several classes | Unstable | Empty |
|---|---:|---:|---:|---:|---:|---:|---:|
| 1 | 11,094 | 8,623 | 1,983 | 302 | 184 | 2 | 38 |
| 2 | 16,789 | 15,118 | 1,291 | 240 | 107 | 33 | 3 |
| Both | 27,883 | 23,741 | 3,274 | 542 | 291 | 35 | 41 |

Empty is a subset of several classes. The 133-case group in Lexing ran just 64 blocks. The generated scanner looks up transitions and accepted token kinds in tables. It can misclassify a keyword and still run exactly the same blocks. Conversely, the two readonly tests for writing an allocated array call the very same fixture with the same argument and require an empty diagnostic list.

## Reading the results

* [cases.tsv](cases.tsv) gives each execution unit a case ID. It includes the xUnit argument suffix, effective tier, repository-relative test file, kind, and the number and ID of the places reached in each recording. `union` identifies the union of its two sets. The three `pick_` flags mark membership in the corresponding whole-suite coverage selections.
* [groups.tsv](groups.tsv) links paths to case IDs, largest first with ties by path ID. All rows of one method form **one theory**. Other groups confined to a class are **one class**. The rest span **several classes**. Grouping is global, including six groups crossing tier boundaries. Only stable cases participate. For example C10112 coincided with C10111 in pass one alone, so C10111 counts as unique.
* [summary.tsv](summary.tsv) counts cases by tier, top test directory, and their intersection. `(root)` means a file directly under `Test/Mist.Tests`. The last column shows how many cases in the scope belong to each global group size. A dash means none. Coverage is recalculated within each scope.
* [sample.md](sample.md) records the manual reading. Using Python's `Random(4869)`, sample 30 groups without replacement from each kind in table order, sorting each population by its list of case IDs before drawing. The sampling unit is a group. The 32 cross-class groups thus receive much more weight than the 1,306 single-theory groups. The other 193 groups stay within one class.

| Groups read | Same check | Different data | Unsure |
|---|---:|---:|---:|
| One theory | 10 | 17 | 3 |
| One class | 5 | 25 | 0 |
| Several classes | 14 | 14 | 2 |

For each draw I compared the fixtures, assertions and relevant implementation. **Same check** means one representative can retain the check, including the stronger case where one assertion subsumes another. **Different data** means collapsing to one would discard an independently testable value, condition or assertion. A large group can still contain duplicate pairs. **Unsure** identifies the remaining ambiguity. These counts describe the draw only.

## Reproduction

Run from the spike repository root on macOS or Linux with Bash, the .NET 10 runtime, a compatible SDK and Python 3.9 or later. This run used macOS arm64, SDK 11.0.101, runtime 10.0.13, Python 3.9.6 and Storm `32b5cc6518f68cabcf9f795c3f233f0b17b71fcb`. Allow several GB for the checkout, build and recordings. Use fresh paths. Keep the runner beneath the measured checkout because some cases locate `Mist.slnx` from the assembly directory.

```bash
tool="$PWD/spikes/architecture/audit/test-paths"
tree="$(dirname "$PWD")/measured"
git worktree add --detach "$tree" 3dd9fcccb3ea028bf6e0a9c0c2f2b0bf32755154
cd "$tree"
git submodule update --init --recursive
DOTNET_USE_POLLING_FILE_WATCHER=1 tools/test-ledger/run.sh &
run=$!
wait "$run"
cat TestResults/ledger/latest/summary.txt TestResults/ledger/latest/failures.txt
```

Check for a passing suite before proceeding. The ledger builds Debug and restores the xUnit and Coverlet packages. The runner references the built xUnit 2.9.3 assemblies and the Mono.Cecil libraries from Coverlet collector 6.0.4 in the NuGet package cache.

```bash
scratch="$tree/TestResults/paths"
mkdir "$scratch"
"$tool/run.sh" "$tree" "$scratch"
cd "$scratch"
python3 "$tool/summarize.py" "$scratch"
```

The summary script writes the three result TSVs to the current directory. It also writes `sample.tsv` and `greedy.tsv` to scratch. Compare the new draw with the published reading before reusing any verdicts. The runner leaves the copied binaries, the two JSONL recordings and `blocks.tsv` in scratch. The block map lists zero-based probe number, method, original IL offset in hex and any sequence point line at the leader. All TSVs use literal tabs, UTF-8, no CSV quoting and backslash escapes for embedded control delimiters. xUnit itself abbreviates long arguments.

## What ran

1. The only Mist compiler assembly in the test output is `Mist.Core.dll`. The CLI is a build-order dependency. Cecil rewrites a copy, skipping types under `Storm.Runtime.`, including nested types. Mist's generated lexer, AST, parser, other generated methods and accessors count. Test code, fixtures, SnippetEmitter, Storm's generator and framework code have no probes.
2. A place is an IL basic block entry. Leaders include method entry, branch and switch destinations, instructions following transfers, returns and throws, and exception-region boundaries. The rewriter expands short branches, inserts a call setting one byte per leader and retargets jumps and handlers to the probes. The measured build has 238,052 such places. Each snapshot lists the set bits in ascending order. Path IDs are the first 16 hex digits of SHA-256 over those unsigned 32-bit little-endian indices, checking equality of the full bytes on ID reuse.
3. xUnit discovery combines traits on the class and method. The runner selects Tier 1 or 2, disables theory pre-enumeration and runs 11,438 methods in process. Rows expand during execution. A property is one xUnit test encompassing its draws. Kind follows the method attribute, so a fact using FsCheck internally remains a fact. Test source comes from the method's portable PDB, following state machines back to the declaring method.
4. One complete warm-up runs without saving paths, then two full recordings run in the same process. xUnit parallelization is disabled and reporting is synchronous. Each test-start event clears the shared hit array and the matching test-finish event snapshots it. The sink checks for overlap and unmatched events. Each pass finished with 27,883 cases, zero failures and zero skips. The unmodified ledger passed 28,458 Mist.Tests cases and 1,393 cases in the other three assemblies. All 27,883 selected displays matched its results with multiplicity.
5. Match by class, method, xUnit display, tier, source, kind and occurrence within identical displays. Sorting those keys assigns the case IDs. There were 16 extra occurrences across 15 repeated displays. Matching assumes stable enumeration within each repeated display. The two passes must have identical key sets. Any change of block set marks the case unstable, even if its size stayed constant.

## What coverage can tell us

For each recording and the per-case union, greedily take the case adding the most uncovered blocks, breaking ties by lowest case ID. Then walk the picks backwards and remove a pick whenever every block still has another witness. The first recording needs 5,372 picks for 175,065 blocks by this procedure. The second uses 5,371 for 175,068. Combining observations gives 5,371 picks for 175,068 blocks, including 14 unstable picks. This is an upper bound. A later execution of the selected cases can reach different blocks.

Block sets ignore order, frequency, data, exact branch edges, generic instantiations and assertions. An exception can prevent completion of a block. Compiler calls during case construction and disposal inside the event window count. Discovery, shared fixture setup, theory data enumeration outside that window, other processes and native code are outside the observation. An empty path can still check projections prepared by a fixture, metadata, test helpers, generator output or files.

The array covers all threads in the window. Work escaping the test could be misattributed. Warm-up reduces first-use differences but caches can hide work on subsequent calls. Two equal runs cannot establish determinism. Random inputs, iteration order, scheduling and instrumentation itself can all affect the observed sets. Block IDs depend on this build and its IL layout. Neither uniqueness nor greedy coverage measures the value of a regression assertion.

## Largest shared paths

| Path | Tier 1 | Tier 2 | Blocks | What the cases check |
|---|---:|---:|---:|---|
| `8bd6b141cc1d6851` | 72 | 61 | 64 | Single tokens for keywords, identifiers, operators and numeric literals |
| `e3b0c44298fc1c14` | 38 | 3 | 0 | Metadata, generator output, task helpers, snippets, sample consistency and other checks outside the probes |
| `953f929fe39c18e4` | 28 | 0 | 88 | Regex predicates, full consumption and inline options |
| `9cd9ae294dedeeff` | 24 | 0 | 134 | Inaccessible private nested types in different naming positions |
| `728f69e83fcb469e` | 14 | 0 | 152 | Endpoints of integral domains used as slot values |
| `433d2cc92d1a637d` | 0 | 13 | 384 | CLR literal field values and their primitive types |
| `4c5021eddb955a92` | 0 | 13 | 65 | Invalid digit separators and double-question-mark tokenization |
| `b1de8395193ba0c2` | 13 | 0 | 70 | MIST0215 for writes without an applicable setter |
| `3c03c7e8040f5fec` | 0 | 11 | 7,585 | Binding refined locals and retaining the written regex subject |
| `ba452700c9be7198` | 11 | 0 | 66 | Compound assignment, increment, decrement and exchange operators |
| `ed2c7946e7d8bae5` | 11 | 0 | 497 | Refusing ownership tiers on ordinary types |
| `1cec27b057d6fad2` | 10 | 0 | 118 | Highest legal flag and first illegal bit at each packed enum width |
| `3b8869c63fbaf063` | 10 | 0 | 401 | Assignability of matching source and target types |
| `07270934008ab968` | 9 | 0 | 223 | Array size nullability on nonoptional types |
| `50f622398a7db939` | 9 | 0 | 134 | MIST0217 for disallowed init-only property writes |
| `5c3f5052fb89f987` | 9 | 0 | 25 | Referenced project file selection, exclusions and ordering |
| `8605892aa6896c15` | 9 | 0 | 547 | Accepted numeric widening conversions |
| `c5f84b479bec0a5e` | 9 | 0 | 91 | Exact integral bounds including unsigned and character ranges |
| `ceebb2e3f3d16476` | 0 | 9 | 141 | CLR enum extremes, sparse values and aliases |
| `f4d23a78af167f0f` | 9 | 0 | 59 | SDK reference path cache misses for malformed or unqualified entries |
