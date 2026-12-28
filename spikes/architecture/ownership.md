| What | Where | How many | What would replace it |
|---|---|---|---|
| The core answers “may I do this?” from the state and holder. Ordinary calls use signatures. | O/OwnershipTable:12–65, O/OwnershipWalk:19, O/UsesTable.Calling:41 | 5 states, 6 holders, 10 actions | Keep it. Give it better inputs. |
| Ordered handling follows other members again to learn what a stored function sees. | H/HandlingSignatures:96–116, H/HeldValues.Sure:176 | 8 functions across 6 files to change, 9 single-case commits on runs | Prove the order of effects once in the member that performs them. |
| Several passes pick out the value held across a later exit. | F/HeldOperands:39, F/LentValues:30, F/LocalLifetimes.Changes:20 | 9 selectors in 3 files, 20 temporary and 9 operand follow-ups | Record when a value is produced, held and taken on the flow steps. |
| A pattern row predicts which conversion C# will select. | O/UsesTable.PatternEntries:10–54, O/UsesTable.Patterns:33–45 | 20 helpers in the first file, 17 contract names in the second, 137 cases | Give the row the possible union members from the conversion itself. |
| Retained storage adds a second set of duties to the walk. | O/Call:21–39, O/UsesTable.RetainedElements:125, O/OwnershipWalk:78 | 10 properties, 16 evaluate forms and 2 run forms exempted | Track what a slot proof depends on and pass explicit storage operations. |
| Deciding what holds a task and naming its escape both walk up the syntax. | O/UsesTable.Calling:160, O/UsesTable.TaskReports:21, TaskHomes:61 | 4, 16 and 7 branches respectively, 38 escape wording cases | Describe the use once, then apply the appropriate task rule. |
| Selecting the source of an expression recurs in separate checks. | Origins:93, OriginSurvey:77, H/HeldValues:173, FrameScopes:24 | 31, 19, 20 and 15 entries respectively | Share the selected inputs. Keep the different escape, holding and frame rules. |

# Ownership, lifetimes and handling

Read at `0afa3276c87148052655caf60382d25e0a147c84`. Paths in this report start at
`Source/Mist/ProgramAnalysis`. O, H, F and R stand for Ownership, Handling, Flow and Rules.
Source references omit `.cs`. Test IDs and all inventories are in [ownership.tsv](ownership.tsv).

## Where the intended design holds

* **The permission tables are the rule.** Read the keys and the Live row in O/OwnershipTable:12–28.
  Exchange needs Live. A borrowed holder can exchange a field but cannot exchange its root.
  A dropping holder may move its own direct field. The extra tables at :31–65 need only path depth.
  O/OwnershipWalk:19–65 checks overlapping moved places and grants. A freeze of `h.Inner` leaves
  `h.Other` available but blocks a write to all of `h`. A call needing that write gets the same
  refusal even if its implementation happens to touch only Other (§21.10 of `specs/ownership-v3/requirements.md`).
  The walk compares uses in a call in both orders (:177). Keep T058, T049 and T059 for these distinctions.
* **One place translates syntax.** O/UsesTable:15–37 registers 88 rows, 62 active and 26 inert.
  Calls, Stores, Nested, Declarations, Patterns and Others contribute 18, 23, 7, 11, 14 and 15.
  Count with `rg -c 'Row\.(For|Inert)<' Source/Mist/ProgramAnalysis/Ownership/UsesTable.*.cs`
  and substitute each alternative alone for the split. Registering each construct once is useful (T087).
  The trouble starts when a row must rediscover how a child got there or how another stage will represent it.
* **One flow check.** At a join O/OwnershipState:41 keeps possible moves and grants, and keeps
  definite absence and slot guarantees only where both paths agree. O/BodyCheck:155–191 solves
  the flow and replays reachable steps to report. It separately collects forbidden captures even
  in unreachable code. Preserve the difference between an illegal capture and an unreachable use.
* **Signature proof and consumption are separate.** O/UsesTable.Calling:41,214,287 uses the target
  signature, actual receiver and parameter mapping. O/Levels:42 translates the argument demand
  (7 arms). O/BodyCheck:206 proves from this body's uses. O/SignaturePass:114–176 raises demands,
  removes unproved freshness and checks again when the tried answer or a requested answer changes.
  O/SignaturePass.Bodies:153,221 handles promises and combined answers. §21.5 permits the
  abstract context calculation of §20.3 and distinguishes inferred purity from a written receiver level.
  O/UsesTable.Context:283 and O/UsesTable.Ends:171 bring in drop calls and their signatures.
  Deciding freshness still needs expression knowledge (O/UsesTable.Fresh:52, 8 arms).
  O/OwnershipResults:37–95,116–153 makes the answers available to later consumers.
  Keep this arrangement and the dependency tests T066–T072. Keep the final release plan too
  (F/LifetimePlan:167,256–296). Consumers can ask which release, flag or gate they need.

## What the tests protect

I count **2,560 source cases in 1,156 methods in 119 classes**. Tier 1 has 894, Tier 2 has
1,654 and Tier 3 has 12. No case lacks a declared tier. This is a source count, with theory
rows expanded. No build, discovery or execution was needed. The largest primary groups follow.

| Primary question | Cases | Varying the input while keeping the same decision? |
|---|---:|---|
| Which arguments and elements can a type take? | 200 | Partly. T023 has 168 alone. Packs, storage positions and task results have different obligations. Many alias and wrapper rows exercise the same admission. |
| Which finding, location and remedy? | 198 | Partly. T098 has 16 consuming destinations. Keep distinct locations, missing evidence, related moves and remedies. |
| Who takes a store or an assignment result? | 190 | Partly. T026 has 75. Projected storage, a ref alias and using the result can change the answer. |
| What remains usable on this path? | 169 | Yes in T118's move grid. Joins and the order of conflicting operands still matter. |
| Which types carry an obligation? | 148 | Partly. T019's 76 compare judgments, T025's 72 exercise the type rules. Keep agreement where the consumers can disagree. |
| Can an ordinary pattern name receive the owned part? | 137 | Yes. T102 contributes 71 and T103 contributes 66. Much of the variation is conversion selection. |
| Can a value or reference live that long? | 135 | Partly. T003 and T004 have 57 each and T005 has 21. A span, its referent and a writable destination can have different lifetimes. |
| Which receiver or parameter level? | 97 | Mostly real distinctions. T040 tests translation, T068 proves the level from uses. |

My estimate is **about 46 distinct questions** with primary tests here, counting a decision once
across syntax, tiers and message variants. This is the distinct primary group count less `rules`
and `effects`. Those groups collect mixed declaration, refusal, conformance and effect tests better
reviewed with those surveys. The finer inventory distinguishes 64 answers including dependencies
tested mainly outside this selection, and separately names 50 diagnostic outcomes. Adding the
outcomes would count many decisions twice. For example, a moved place can be refused in a walk,
in a simultaneous call or through a context read.

* T118:17–65 builds 48 cases of a move followed by a refused read, crossing 4 shapes, 2 disciplines
  and 6 operations. Once the shapes and disciplines are proved to yield the same move, 6 examples
  could guard the operations here, retiring up to 42 repeated checks of MIST0227. Keep the separate
  replacement and pre-move admissions.
* T114:39–45 varies 7 ways to pass a new task with the same action and noun. After a shared
  classification, one message example could replace those 7. T114:49–54 also illustrates why a
  switch result and a switch guard must remain distinguishable.
* T058's 42 cases check actual permissions. T006's 12 bound the work of following functions.
  Neither is a good target for a cut based on the number of rows.

## What grew a case at a time

The inventory attributes 167 different commit subjects to narrow extensions or corrections.
The following runs illustrate why the same question keeps coming back. The `case` rows quote
all the attributed subjects, including the examples for each decision with at least three.

* `6a9c7331e` “Hold owned array literals across later operand exits”, then `31546da35`
  “Hold selected owned array literals across later operand exits (MIST-4061)”, then `d35a9afc6`
  “MIST-4419 Hold a fresh linear payload of an owned Result until its call takes it”.
  The same timing problem reappears for a selection and a payload. The binding group adds 13
  changes about who owns the value when matching or leaving a pattern.
* `17c232b4f` “Follow a tuple into the union member its conversion selects (MIST-3147, MIST-2975-F3)”,
  `aec663e6e` “Follow a tuple into the union member the emitted C# selects (MIST-3147, MIST-2975-F3)”,
  `aa5388daa` “Leave undecided what a Standard type written as a .NET type converts to (MIST-3147, MIST-2975-F3)”.
  These are 3 of the 8 route changes.
* `93c8b3e5b` “MIST-4161: Judge a function kept in a field where the constructor runs it” and
  `86cf29564` “MIST-4108, MIST-4161: Judge a stored function only by what is sure where it runs”.
  Then `939fa7a4f`, `11f253873`, `8b32a5b0e` and `c6b98f5cd` separate ordered, ordinary and nested reads.
* `3fac99842` “Report a context read refused after a move” and `675b57460` “Report a context read
  refused by an outstanding grant” recur for conflicts beside a move and beside a grant in the same
  call (`e0a1965db`, `4c706ee63`). Preserve the witnesses even if the reporting paths converge.

## Where answers travel outside the arguments

* H/HandlingSignatures:67–116 makes two paths available. `signatureOf` records a dependency
  and returns the current published answer. The local `bodyOf` uses a per-proof dictionary,
  puts null in it while following a call and constructs another HeldValues from the callee's roots.
  Ordered replay is enabled for context or for a constructor with moves and stored values.
  H/HeldValues.Order:66–80 applies another instance member's intermediate and final writes.
  H/HeldValues.Kept:39–48 walks the bodies reached from the instance. H/HeldValues.Functions:152
  asks where a handed function runs. Even the fallback at :236–251 can walk other bodies
  through H/HeldValues.Sure:176–211. This is a concrete departure from the single-body design
  in handling. Compare `specs/readonly-contexts/requirements.md` §22.4 and §22.12, which
  separates this check from owned tiers. I found no equivalent field inspection in the ordinary
  ownership call rule.
* The callback pass saves and restores execution flags in 6 places. Search `var outer` in
  H/HeldValues.Flow:48, .Functions:264, .Kept:107, .Reads:208, .Summaries:270 and .Sure:117.
  The last two illustrate the cost of adding another mode. The solver has to know which of
  `here`, `isLive`, `isRunningOthers`, `isUnfollowed`, `isSure` and `isApart` to restore.
  Fake locals carry field and pending facts. Field names ending in `!` mean certain,
  `?!` means uncertain (H/HeldValues.Order:106, .Sure:20–49, .Summaries:24–29).
  The summary limits there are 32 levels, 256 states and 16 for certainty. Preserve bounded work.
* O/Signatures:41–60 temporarily records reads in `asking`, then clears it in finally.
  O/SignaturePass:164–176 uses that list to skip unchanged proofs. This is local to the pass
  and useful. An explicit read recorder would protect it if checks ever nest.
* F/FlowGraphs:107–131 caches the ownership check and returns null when asked again on the
  thread making it. The cycle is ownership → purity → drops → lifetime plan → local tiers.
  Origins.Referents:114 falls back to the declared level or None and F/LentValues:102–105
  can see only Drop and the written level without signatures. This makes the available evidence
  depend on who asks. T042 is a starting point for checking the two paths.
* F/PassedTasks:94–117 puts a callee body in a TaskReceiver. F/HandoverJudgments:22–63
  groups the parameters, F/TaskHandovers:38–52,74–105 traverses each member and solves its flow.
  This crosses the body boundary, but the caller gets a cached per-parameter answer. There
  is a good split here between whether a task is handed on and whether it is read.
  This is task lifetime planning. It does not authorize passing a task carrying a lease.

## Proposals in order of what they retire

First remove the need to follow bodies, then the repeated work to discover timing and conversions,
then the smaller repeated decisions. Each estimate names the functions whose special cases would
move or disappear, counting a constructor once and overloads separately. Test counts are the
named groups to recheck or move to the new decision. Only explicit reductions are proposed cuts.
X cases belong to other test selections. The task estimates count the work items listed in each paragraph.

### 1. Record ordered effects with the handling signature

Have each member describe which input can replace which part of its instance, where it can run
a parameter or stored function, the context there and what survives the call. Keep separate answers
for what might be there and what is certain. Publish changes to existing dependents
(H/HandlingSignatures:139). Carry the current run in an explicit argument and give certainty and
pending status their own fields. Put the 6 foreign type names in H/CalledMember:47–56
(4 named arms plus fallback) with the foreign callback contracts.

Suppose a constructor stores a function that reads a field, calls a helper that replaces the
field, then calls a helper that runs the function. Apply the replacement before the run.
If only one branch replaces the field, keep both sources possible. Using everything ever stored
would give the wrong account of the first example. X135 has 34 cases in
`FunctionKeptInAFieldIsJudgedWhereAMethodRunsIt` alone.

* Replace the body-following parts of **8 functions in 6 H files** — HandlingSignatures.Prove
  (including bodyOf), HeldValues constructor (:37), .Order.Move and BodyOnInstance,
  .Kept.OnInstance, .Functions.Run and RunOthers, .Sure.MayReplace. Recheck X135–X137
  (127 cases) and retain T006 (12). The separate state sites above are supporting changes.
* Risk comes from recursion, unknown foreign effects and a later run inheriting an earlier run's
  certainty. Restructuring under §22, without adding an inferred ownership fact to §21.5.
  Estimate **5 tasks** for the effect record, publication through cycles, callback substitution,
  explicit run state and removal of the second body traversal.

### 2. Describe a handoff once where evaluation is ordered

Extend the existing step descriptions with the selected value, who takes or borrows it, when
that happens and the last evaluation that can exit before it happens. F/HeldOperands:56–76
already shares F/LocalLifetimes.Changes:233,294 for parameter demand and the last risky argument.
The surrounding selectors still differ. F/LifetimeOwners:554, F/LocalLifetimes.YieldedLeaves:7,
O/UsesTable.Selections:33 and O/UsesTable.Ends:24 have to relate the chosen value to its end.

For an owned array literal selected by a switch in the first argument, record a pending transfer
only for the chosen literal. A throw in the next argument leaves that temporary with the caller.
Entering the taking call completes the transfer. A loan can last through the statement or declaration
instead. A failed pattern guard must resume the original temporary (O/OwnershipState:67).
Pass provisional signatures explicitly while constructing these descriptions to break the hidden
dependency on when the completed check is available.

* Replace the selection parts of **9 functions in 3 F files** — HeldOperands.Taken, HeldValue,
  ElementLeaves (6, 4, 3 entries), LentValues.Of, HeldReceiver, InitializerReceiver, Fresh
  (8, 5, 5, 6) and Changes and Taken in LocalLifetimes.Changes (10 each). See switches at
  :41,83,104, :32,72,208,292 and :38,243 respectively. Keep the different release policies.
  Review T007–T009 (61 cases), especially T008's 15 fresh argument and 7 Result payload cases,
  plus X140, X141, X144 and X161 (93). Keep T036's 39 guard cases through migration.
* Risk is an early release, double release or losing per-iteration timing. Restructuring.
  Estimate **5 tasks** for call inputs, selection and payloads, failure edges, loan ends and
  replacing implicit check lookups.

### 3. Put union entry with the conversion

O/UsesTable.Patterns:155–205 follows leaves through 6 parent arms and 6 expression arms.
It already reads a tuple literal's `UnionEntry` at :197. For other routes O/UsesTable.PatternEntries:25
asks which members have the same emitted spelling, which accept a conversion and which is narrowest.
It reasons about constants, substituted types, bases and variance (:71,88,158,184,208,223,233).
O/UsesTable.Patterns:33–45 also names 6 tuple and 11 array interfaces.

There is a second consumer just outside this area. R/TupleEntry:26,65–104,176 already
compares candidate tuple types for refinement and ambiguity, including emitted identity.
Its Entered can return null when no single member is known. The pattern check must still
know which members are possible in that situation.

Give the bound conversion its possible runtime entries, preserving an unknown answer when the target
representation cannot settle it. Put representation knowledge with conversion planning where analysis
and emission can both read it. No call back from analysis to the emitter. In T103:60–85 a tuple
contains an owned Siren which implements ILoud, itself derived from a wider interface. Selecting the
narrower tuple means only that test can expose the owned part, in either declaration order.
With unrelated alternatives the check must consider both.

* Move the conversion part of **23 functions in 2 O files** — all 20 private static methods
  in UsesTable.PatternEntries (count with `rg -n '^    private static .*\(' Source/Mist/ProgramAnalysis/Ownership/UsesTable.PatternEntries.cs`)
  plus UsesTable.Patterns.Carried, CanBe and Covers (:201,228,302). Keep SharedBy as the
  ownership decision. Split the 137 cases of T102 and T103 described above at that boundary.
  In the 6 cases at T103:60–65 keep the order variations with conversion and check the 3
  distinct outcomes here — selected, excluded and possible.
* Risk is treating an unknown as impossible, particularly for a Standard type represented by
  a .NET type. Restructuring if current selection and uncertainty are preserved. Changing which
  union member wins needs the owner. Estimate **3 tasks** for runtime identities, conversion
  answers and consumption by patterns.

### 4. Make the slot proof and its dependencies explicit

O/UsesTable.RetainedElements:31–60 identifies an array and a literal or non-ref local for a
guard. Displacing a known lender can require a number instead (O/SlotIndices:12–48 replays
FactFlow for flagged replacements and swaps). O/UsesTable.RetainedElements:104–152 recognizes
a successful test, then lists which steps leave it valid. Count the top-level alternatives at
:145–149 and :150, treating the two member access patterns separately. There are also exceptions
for length, intrinsic comparisons and accessing the invoked member at :127–140.

Record the storage path, index identity, any proven number and the kind of proof. A successful
absence test for `a[i]` can justify a store through the same identities. Rebinding i must lose
the proof. A swap needs the specific lender. Growth must restore the right field on every path
(O/UsesTable.Relocation:13, O/OwnershipState.Slots:14,65). Unknown effects must still invalidate.
Use typed operations for proving, requiring, changing, carrying and restoring. O/Call:21–39
currently carries SlotChange, ProvenSlot, RequiredSlot, RequiredLoan, RequiresRestore, ForwardLoan,
ReturnToField, MayCarryFrom, Destination and InvalidatesStorage. O/OwnershipWalk constructs the
same refusal category at :88,101,125,157,196,202,211 with different missing proofs.

* Replace the special handling in **8 functions in 3 O files** — UsesTable.RetainedElements
  ElementLocation, SlotNumber, IndexKey, SlotFactsOnBranch, InvalidatesSlotFacts, SlotIndices.Resolve
  and OwnershipWalk.Run and Step. Recheck T027, T038, T061, T064, T065 (73 cases).
* Risks are a stale guard and a loan lost on one branch. Restructuring if invalidation stays as
  conservative as today. Ask the owner before allowing more intervening operations.
  Estimate **4 tasks** for slot identity, dependencies, transfer operations and restoration checks.

### 5. Give the task's use a role before asking if it is allowed

O/UsesTable.Calling:160–197 finds an immediate consumer, local, block or escape and can replay the
initializer row to identify the lender. O/UsesTable.TaskReports:21 walks parents to assign an action
(16 labels at :27). TaskHomes:61,85 has 7 home and 8 forwarding arms. F/TaskHandovers:175 adds
7 store arms. Describe the forwarding path and the consuming role at the use. A returned switch
arm can forward to a return. Its guard cannot. A plain task can be forwarded through the array
of a recognized WhenAll (TaskHomes:94–99). Keep §12.5's stricter rules for a pending lease.
For example, a lease-carrying call can be the entire initializer of a fresh task local.
Reaching that local through a switch arm is refused even though the arm forwards a result.

* Replace the navigation in **6 functions in 4 files** — HoldOf and Lender, EscapingThrough,
  TaskHomes.Of and Forwarding, TaskHandovers.Stored. T114 (38) could retire the 6 repeated wording
  checks described above once the roles have tests. Recheck T000 method 9 (8) and X138 (11)
  for timing. Keep the per-parameter solver, with the lookup taking a declaration and the
  proof obtaining its own body.
* Risk is confusing suppressed await, capture or the first holder with ordinary forwarding.
  Restructuring. Estimate **3 tasks** for roles, consumers and handover lookup.

### 6. Share just the selection of inputs

Consider a switch arm yielding a local through a conversion. Origins:111–123 needs the worst origin,
OriginSurvey:254–265 needs possible local sources, H/HeldValues:232–252 needs what is held,
and FrameScopes:39–45 needs the shortest lifetime. Extend Operands:7–35, already used at
F/HeldOperands:87,106. Its Selected follows switches and coalescing but strips conversions.
Offer the conversion steps as well, keeping narrowing, a representation change and a call distinct.
A switch guard is evaluated but does not supply the result. The 19 labels at OriginSurvey:77
collect facts about the body. Only the source selection at :256 (7 arms) is a target there.

* Replace parts of **4 functions in 4 files** — Origins.Of, OriginSurvey.Sources,
  H/HeldValues.Reached and FrameScopes.Value. Review T003–T005 (135) and X123–X128 (75).
  Do not merge FrameScopes.Referent and Destination (:51,72, 12 and 9 arms) with Value.
* Risk is losing an alias or treating an operator as transparent. Restructuring.
  Estimate **2 tasks** for shared input selection and migrating the independent consumers.

### A smaller reporting change

O/OwnershipReports:151–212 reidentifies a moving type or tuple pattern after a refusal.
Carry the role and origin of the move from the row. For example, a borrowed root used as the
source of a moving pattern needs the pattern explanation, while moving a field needs the
slot remedy. Preserve the precedence and locations. Keep the descriptor table at :250 (19 arms)
and the location choices at :387 (20 arms) where they express distinct output.

* Change **2 functions in 2 O files** — UsesTable.Patterns.Moving (:78–91) and OwnershipReports.Held.
  Review T050 and T054 (81 cases) for the distinction. Risk is blaming the wrong use.
  Restructuring, **1 task** to carry and consume the role.

## Wrong answers

Reading did not establish a specific program with a wrong answer. The cross-body paths and
uncertain conversions above are design evidence. I have no observed miscompilation to report.

## Reading and reproducing the inventory

Run from the repository root with source and tests at the revision above and the TSV beside
this report. Paths starting outside O and H follow the filename prefixes in METHOD.
Purity, readonly rules and context obligations outside that selection belong to effects,
general flow and step descriptions to rules, fact inference to proofs and binding to model.
Their callers or collaborators are cited only to explain the boundary.

* `answer` gives each question, inputs, homes as file, function and line, and classification.
  `general` means one rule or table, `shapes` a decision made by recognizing forms, `mixed`
  a common rule with form-specific decisions. `diagnostic` names each descriptor and points to
  the decision and reporting sites. Its group leads to the corresponding answer. References
  before the slash in detail are descriptor occurrences including missing-evidence checks.
* `test_links` points to classes by ID, including admissions, indirect tests and adjacent steps.
  `test` assigns each method once to a primary question for totals. Sum split rows for the full
  class. `related` lists additional classes outside the test glob for reading, excluded from totals.
  Detail gives one-based method positions in source order or all, then each method's cases@tier.
  A link identifies a relevant class. Some cases in it can exercise different outcomes.
* After the slash on diagnostic rows, e.g. `T026@2=3(10)` means 3 cases at Tier 2 in method 10
  mention the number or descriptor. Search T classes plus X139 for the number or the qualified
  descriptor as below. Count rows mentioning it in InlineData, or all cases of a method if it
  occurs in the other attributes or body through its first method-level closing brace, skipping
  comment lines. This can include negative checks and miss helpers. MIST0625, MIST0680 and
  MIST0681 have no direct mentions by this measure. See T077, T113 and T064 for underlying rows.
* `list` gives the line of each switch and the lines of its entries. Count one per arm or
  case label including fallback, grouped alternatives once and nested switches separately.
  For the other named lists in this report count the entries on the cited lines.
* `case_commits` counts the hashes listed on that row. Join to `case` for quoted subject and
  touched paths in scope. I read the path log and counted non-merge subjects that single out
  one more form, exception or correction to an existing decision, including witness corrections.
  I excluded initial general mechanisms, broad rewrites, bundled or unclear changes. This is
  a conservative reading of subjects on current paths, without following renames. A change
  can affect several answers. Zero means none identified. Older cases may have been superseded.
  For instance, an older array restriction in the generic group need not describe today's MIST0538.

```python
from pathlib import Path
from collections import Counter
import csv, re, subprocess

s = Path("Source/Mist/ProgramAnalysis")
t = Path("Test/Mist.Tests/ProgramAnalysis")
def files(root, dirs, names):
    return sorted(p for p in root.rglob("*.cs") if p.relative_to(root).parts[0] in dirs
                  or p.name.startswith(tuple(names.split())))
src = files(s, ["Ownership", "Handling"], "Held Owned Lifetime Local Task Drop Lent Frame Origin Escape")
tests = files(t, ["Ownership"], "Uses Owned Ownership Held Lifetime Drop Frame Escape")
print(len(src), len(tests))  # 110, 119
subprocess.run(["git", "log", "--format=%h %s", "0afa3276c", "--", *src], check=True)
refs = {k for p in src for k in re.findall(r"\b(?:D|ProgramAnalysisDiagnostics)\.(\w+)", p.read_text())}
numbers = dict(pair for p in Path("Source/Mist/Common/Diagnostics").rglob("ProgramAnalysisDiagnostics*.cs")
               for pair in re.findall(r'MistDiagnostic (\w+) = new\(\s*DiagnosticNumber.Mint\("MIST(\d+)"', p.read_text()))
data = list(csv.DictReader(open("spikes/architecture/ownership.tsv"), delimiter="\t", quoting=csv.QUOTE_NONE))
print(Counter(r["kind"] for r in data))
assert {"MIST"+numbers[k] for k in refs} == {r["key"] for r in data if r["kind"] == "diagnostic"}
print(Counter(r["method"] for r in data if r["kind"] == "answer"))
groups, tiers = Counter(), Counter()
for r in data:
    if r["kind"] != "test":
        continue
    groups[r["group"]] += int(r["count"])
    for pair in r["tiers"].split():
        tier, count = pair.split("=")
        tiers[tier] += int(count)
print(groups, len(groups), tiers, sum(tiers.values()))
ids = {r["key"] for r in data if r["kind"] in ("test", "related")}
subjects = {r["key"] for r in data if r["kind"] == "case"}
for row in data:
    if row["kind"] in ("answer", "diagnostic"):
        assert set(row["test_links"].split()) <= ids
        hashes = set(row["hashes"].split()) - {"-"}
        assert hashes <= subjects and len(hashes) == int(row["case_commits"])
        for home in row["home"].split():
            path, name, line = home.split(":")
            assert name in (s/path).read_text().splitlines()[int(line)-1]
    if row["kind"] == "list":
        assert len(row["detail"].split()) == int(row["count"])
for a in ["Fact", "Theory", "InlineData", "MemberData"]:
    print(a, sum(p.read_text().count("["+a) for p in tests))
```

For the source recount take the class or method `Trait("Tier", "…")` for each Fact or Theory.
The 776 Facts each count once. The 380 theories supply 1,684 InlineData rows and 100 rows
from 6 MemberData uses. T023:234–252 has 5 shapes times the 4 values in
`Source/Mist/ProgramModel/Model/Enums/SubstructuralDiscipline.cs`. T118:17–53 supplies 48
moves and 8 shapes used at :92,108,125,161, giving 20 + 48 + 32 member rows.
