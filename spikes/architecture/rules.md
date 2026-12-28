| Finding | Where | How many | What would replace it |
|---|---|---|---|
| Different test names reach exactly the same decision with the same data | AssignabilityDecisionTests, AssignabilityRefusalTests, PatternRefusalTests | 184 cases give 112 different calls with expectations. 72 repeat | Keep one row per call and expected answer. Exercise the different paths where they are actually walked |
| Two readers discover which type a value must meet | ValueTargets and Rules/ClosingSites | 6 functions in 2 files, including identical lambda result logic | Describe each destination once, then check conversion and proof separately |
| Two readers discover the same member uses | Rules/AccessibilityAnalyzer and Rules/AccessorAnalyzer | 7 common kinds of use, including 3 ways to get implicit reads | Share the source use with its receiver and direction |
| A write has an order already, yet rules open the exchange again | Flow/FlowWrites, definite assignment, result errors and positions | 6 consumer functions in 3 files to review | Give each rule the old reads, destinations and incoming values together |
| Property and indexer checks run in parallel | Rules/ConformanceAnalyzer and ConformanceAnswers | 2 tails in one function and 2 overloads, 9 changes associated with MIST0188 | Check a single description of a filled slot |
| Two questions about switch arms repeatedly interpret patterns | Rules/PatternAnalyzer, NarrowedArms, ExhaustivenessAnalyzer, ConstituentCoverage, FiniteCoverage | 6 first targets in 5 files, 315 reachability and 232 completeness cases | Describe what a pattern accepts once for a given input |
| Several loops select slightly different sets of named declarations | Rules/DeclarationShapeAnalyzer and Rules/DuplicateNames | 3 functions in 2 files | Enumerate names with their role and visibility to each check |
| A graph answer depends on who is constructing another answer | Flow/FlowGraphs | 4 members in 1 file, 5 cases in FlowGraphReadingsTests | Make availability of checked ownership explicit when asking for exits or tiers |

# Rules and the flow graph

Read at `0afa3276c87148052655caf60382d25e0a147c84`. Paths below start at
`Source/Mist/ProgramAnalysis` for code and `Test/Mist.Tests/ProgramAnalysis` for tests.
[The inventory](rules.tsv) gives the source and test lists, locations, counts and commit subjects.
The clearest saving in the suite comes from inspecting the arguments a test actually supplies.
The clearest change in the compiler is sharing the destination of a value.

## 1. Who makes each decision

The runner has 3 special analyzers and 50 entries in its list (`ProgramAnalysisRunner.cs:21–77`).
Of the 52 under Rules, 42 are here. Leave AbstractDefaultCall, Constraint and Refinement to proofs,
Context, Purity and Readonly to effects, Escape, OwnedComposite, OwnedFieldType and OwnedTypeArgument
to ownership. The remaining runner entry is OwnershipCheckAnalyzer in Ownership.
Include the answers produced by all 70 Flow and 42 Content files, including lifetime and loan
information. Ownership decides what is allowed. Follow shared answers outside these directories
as far as the rules need them, including the slot destinations used by proofs.

Use the test prefixes and folders in METHOD.md. The `outside` rows give further handoffs,
including binding fixtures to model, effects and ownership checks with other names, proof helpers
and files of test support. `other` separates 56 constraint cases in DeclarationShapeDecisionTests.
A few shared producers appear only for their part here, such as the receiver level reports
in Ownership/OwnershipReports and the slot views in Rules/AbstractSlotViews.

Read the inventory by `family`. It gives 67 questions, grouped by the fact needed or the reason for refusal.
For example, start with `MIST0199`, follow `covered` for the earlier arms and tests, then
`pattern` for the walk to the test. MIST0148 asks about values still missing and has its own group.

- `group` gives the question's inputs, way of deciding, case counts by tier and history count.
- `analyzer` and `answer` give file, function, line and parameter names, or the type for a data record.
  The analyzer ID is the producer passed to reporting. The context list records direct reads and calls
  on `context` in that file. Other inputs come through the named parameters, family and shared readers.
- `diagnostic` gives the code, descriptor and locations where it is selected, passed on or checked.
  There are 206 family entries for 196 different codes. A code can have several producers.
  For instance, `Rules/Assignability.cs:114` chooses NoImplicitConversion or RefStructBoxed.
  The same choice feeds `Rules/CastAnalyzer.cs:34,39` and
  `Rules/RefStructPositionAnalyzer.cs:204,250`. The inventory indexes the decision at its source.
  References include policy and suppression checks. A reference alone need not emit anything.
  The `failure` path can also publish an earlier stage's pending error without naming its code here.
- `test` gives the class, file, method, first attribute line, case count, declared tier and codes
  mentioned directly. Use the family's classes for shared decisions, then the mentions for more specific
  evidence. One theory can cover several diagnostics and success. Counting it in full for each code
  would inflate the suite. `inputs` is a separate look inside selected methods.
- `history` gives the commit, touched file stems and subject. The lists under `commits` support the
  counts in `added_cases`. A dash means absent or inapplicable, including an undeclared tier.

### Running and reporting

`ProgramAnalysisRunner.Run:79–170` checks project entry first. A base cycle stops the layout check.
Either cycle stops consumers which follow those chains. The runner registers bodies and constructors,
walks each distinct root once for scoped nodes, then judges clone conversions in isolated diagnostic
bags, the program without clones, and each clone with its own boundary. The shared model and the
restricted view matter when locating an error in a generated member.

`Analyze:172–215` builds a list of nodes, maps each to its root and uses `SourceWrite.Record` to
index assignments. The analyzers run in array order with a fresh AnalysisContext per analyzer.
`Runs:217` consults policy for optional rules, here `Rules/ExhaustivenessAnalyzer.cs:30`.
This keeps a disabled completeness check from also disabling the unreachable arm check.

`SourceBodies.cs:30–181,220` selects declarations with executable work, including accessors and
defaults. `BodyWalker.cs:17–42,84` supplies child order and scoped descent. Most rules filter those
nodes. Of the 42 analyzer files, 28 use Nodes directly, 19 Types, 9 Extensions, 8 Bodies, 4 GraphOf
and 1 Namings. A file can read several. Types and member lists still get walked independently.
For example `Rules/DeclarationPlacementAnalyzer.cs:70` selects parameters, while
`DeclarationSites.cs:15,101,135,155` already presents sites to several checks including tiers.

40 call Report directly. `AnalysisContext.cs:148–182` checks failed or error inputs and the source
boundary, records the site and reports typed arguments under the analyzer ID. Recording alone
doesn't suppress another report. A caller can ask HasReported, as in `Rules/ClrDeclarationAnalyzer.cs:16`.
Conformance has its own boundary check. Related, caused and wrapped findings preserve attribution
(`:183,199,221`). Refuse and ResolveFailure (`:240,256`) also affect what later checks can see.

## 2. How much is a list of cases?

The inventory classifies the main decision of each family. **General** means one operation on
the supplied facts, such as following base edges to a cycle. **Shapes** means the answer is largely
in the enumeration, as with loop boundaries. **Mixed** means a rule selects input forms and then
uses a shared decision. A file can contribute to more than one part of that work.

`switches` gives each switch as function, line and number of explicit labels or arms.
Count separate labels even on the same body, count an `or` pattern once, skip default and bare
discard arms, and count inner switches separately. The `if lines` list locates conditional branches.
It includes guards. Only the specific lists described below are candidates for merging.
For instance `Flow/FlowGraphBuilder.cs:67,294,346,463` has 14 statement, 5 condition, 10 pattern
and 14 expression choices. Their job is to define the order and paths of execution. A new form
with different control flow should have a place there.

Compare `Rules/AccessorAnalyzer.cs:46` with `Rules/AccessibilityAnalyzer.cs:29`.
Their 8 and 11 labels hide nearly the same walk. It is the agreement on the inputs, including
where an implicit count comes from, that makes these a candidate. The different decisions about
those inputs are useful. Section 7 gives the matching cases and the boundaries to keep.

## 3. Where the history repeats

I read the history by path and selected changes which added or corrected a particular case of
an existing question. Count a commit once per question even if it also changed another question.
The inventory records 248 such links to 232 commits. These are conservative counts.
I excluded general introductions, moves and rewrites where I couldn't isolate a case.
Zero means I didn't identify a separate case with confidence. Source rows narrow the list by touched
file, diagnostic rows by attributable change. File touches can include supporting edits.
Use the commit lists rather than adding those overlapping counts.

For example, successive fixes for MIST-3047 supply a destination one form at a time in `slots`.

- `ccf5f57fc` “Prove an expression-bodied lambda's result against its refined return type”
- `4027c2f5a` “Prove an array literal's elements against a refined element type”
- `eec68c450` “Prove a field's and a property's initializer against a refined type”
- `2a3e190c2` “Prove a switch expression's arm values against a refined result type”

Other runs are worth distinguishing.

- MIST-4502 follows tuple leaves through writes (`1f2a0faac`), reads before writing
  (`7b56f3645`), early reads (`a109c3048`), which writes complete a field (`257ebe3bf`)
  and which calls imply reads (`13c3730ef`). This crosses graph construction and assignment.
- A counted read (`7df5f58e7`) and a protected receiver (`d36b28887`) reached both access
  checks. Referenced indexer init (`75b17f233`) reached accessors and conformance.
- Among 9 changes tied to MIST0188, private accessors (`08255550b`) and automatic setters on
  readonly structs (`f8ba82dbd`) lead to setters which store the argument (`27ad155c4`).
  These are different promises to keep even if properties and indexers share the implementation.
- Among 18 for MIST0148, `11f4a7858` handles constants on unbounded tuple elements and
  `081b536ab` follows for optional elements. `1dfeed378` and `0a6083fc3` both deal with
  absence, first for optional tuples and later for property and list patterns.

## 4. What the tests buy

7,266 cases in 337 classes across 334 files. The declared tiers give 3,558 at Tier 1,
3,171 at Tier 2, 60 at Tier 3 and 26 at Tier 4. **451 have no declared tier.**
For example, comments in FlowDecisionTests and DeclarationShapeDecisionTests do not classify a test.
These are source counts. They say nothing about passing, or whether fixtures obey the cost of a tier.

| Largest primary groups | Cases | What varies |
|---|---:|---|
| conform | 554 | Kinds of filler, promises and substitutions, including parallel property and indexer examples |
| lifetime | 439 | What is held and which exit or replacement ends it |
| assigned | 427 | Paths to a read and how much of a value has been filled |
| assign | 416 | Many site names for identical type checks, also genuine site walks |
| position | 396 | Direction, writable storage, capture and receiver |
| shape | 372 | Several independent faults in names, modifiers and signatures |
| pattern | 333 | Real subpatterns and some names that never reach a subpattern |
| covered | 315 | Prior arms for one refusal, MIST0199 |
| stack | 275 | How a ref struct is stored or crosses a boundary |
| operator | 266 | Selection, ambiguity and operand types |
| access | 252 | Many spellings of one hidden name alongside real differences in access |
| tier | 247 | Includes 100 combinations asking for one fault |
| missing | 232 | Missing values and witnesses for MIST0148 |
| loans | 231 | What is held across which use |
| defaults | 205 | Constructor, storage and base requirements |

I estimate **about 200 distinct decisions** at the level of a reason for refusal or a shared
answer. The tests mention 177 of the inventoried codes directly. Another 24 families have cases
and no local descriptor. That gives 201 as a first approximation. A mention can assert silence or
appear as setup. Helpers can hide the actual check and one code can cover several obligations.
For instance `static` has no primary test row here. That doesn't establish a coverage hole across
other areas. This estimate is too coarse to set a target suite size.

`DeclarationTierDecisionTests.cs:15–40` crosses 4 written tiers with 5 type forms and 5 site
kinds. All expect TierOnOrdinaryType from `DeclarationTiers.cs:47–64`. The arguments really do
vary. `AccessibilityRefusalTests.cs:19–76,158` has 46 naming examples. Labels such as a private
type in a creation or a default end at DecideNaming on the first naming. Several construct the
same Hidden inside Gauge viewed from Probe. Preserve differences in owner, derivation and access.
Neither set contributes to the 72 exact repeats below.

## 5. State passed between steps

- **Refusals are ordered.** Six analyzer files call Refuse, five call HasFailure.
  `ExpressionFailures.cs:13–50` holds refused and resolving expressions, follows input failures
  and replays a pending error only if its fallback inputs allow it. Operator precedes
  FailedExpression, which precedes Assignability. Position can refuse a tuple target
  (`Rules/PositionAnalyzer.cs:180–188`) before `Rules/DefiniteAssignmentAnalyzer.cs:302–306`
  asks about it. Reordering by analyzer ID would lose this contract. The ID can even be shared.
  `Rules/AccessibilityAnalyzer.cs:115–132` also consults the bag's HasErrors before reporting
  extensions through hidden types. An unrelated earlier error can matter there. Changing
  suppression policy would need an owner's decision.
- **An answer under construction.** `Flow/FlowGraphs.cs:41–57,90–131,209–240` remembers the
  thread making the ownership check and clears it in a finally block. Ownership can ask purity
  about an exit which asks for a local tier. On that thread Check returns no answer and Tiers
  uses the declared tier. Exits are cached separately by member and whether checking is available.
  Sharing the provisional answer with a later checked query would be unsafe.
- **Which step a node means.** `Flow/FlowContent.cs:18–64,84–121` indexes a graph, preferring
  Run for a node with several steps. Of falls back to a synthetic step when no site is indexed.
  At remembers answers by node identity, step kind and variable within that content instance.
  `Flow/FlowWrites.cs:13–14` keeps receiving places and updates, `Flow/FlowPatterns.cs:15`
  keeps subjects, and `Flow/FlowControl.cs:11` keeps loop rounds. A detached node cannot
  supply all the information the indexing pass supplies.
- **Time within a step.** `Rules/ResultTagFlow.cs:27–55` saves the state before a transfer in a
  variable shared by the replay callbacks. `Rules/ResultErrorFlow.cs:15,69–85` gives a replace
  expression a stand-in local for its old value. The real local already holds the new value.
- **Shared tables.** The runner reuses analyzer instances. Per-run state belongs in their arguments.
  `Flow/QueriedLambdas.cs:16–19` takes operator names and query return flags from reflection.
  `Rules/SuppliedInterfaces.cs:17–29` lists 10 interface entries for text. These encode facts about
  the host. They deserve review with a change in supported host types. I found no thread-static
  field in the surveyed files.

## 6. Wrong answers

Reading these paths did not establish a Mist input with a wrong observable answer. I have no
reproduction to report. In particular, the differences between provisional and checked exits
are deliberate. I did not search for failures or run compiler probes.

## 7. What to retire, in order

The ranking favors work that removes a demonstrated repeat or a second source of the same answer.
Counts below name the functions containing work to replace, even when part of the function stays.
Only the first proposal claims a reduction in cases. The other case counts identify existing
examples to check during a change. They overlap and are **not** deletion estimates.
All proposals preserve the current language and reporting behavior. Task estimates count the
pieces named in each proposal.

### 1. Keep one example for each actual call to a decision

Three Tier 1 methods in three files give a directly checkable saving. See the `inputs` rows
for every group of source lines, including singletons.

| Method | Cases | Different calls with expected answer | Repeats |
|---|---:|---:|---:|
| AssignabilityDecisionTests.cs:121–229 AdmittedSlotRemainsSilent | 102 | 67 | 35 |
| AssignabilityRefusalTests.cs:10–91 RefusedSlotKeepsItsDiagnostic | 73 | 38 | 35 |
| PatternRefusalTests.cs:18–35 ImpossibleTypeKeepsItsDiagnostic | 9 | 7 | 2 |

The first method discards the example text except on assertion failure. Compare source type,
target type and constant. For refusals keep the expected code too. The four ambiguous names
select the same JudgeSelection(2) call. **21** other rows feed String, Int32 and no constant to
Judge and expect MIST0157. None constructs the named return, argument or initializer.
In the third method, lines 20 and 24 both build one plain type test of Int32 against String.
Lines 22 and 23 both test Dog against Cat, even though their names suggest different patterns.

Keep representative names and every distinct expectation. Check actual site coverage separately,
including the 30 Tier 2 cases at `AssignabilitySiteTests.cs:18` and 7 at
`PatternRefusalTests.cs:572`. Losing a real traversal test is the main risk.
Restructuring only, about 2 tasks, one for conversion rows and one for pattern rows.

### 2. Describe the value and its destination together

`ValueTargets.cs:28–137` has 20 choices. `Rules/ClosingSites.cs:47–104` starts with 8.
Both handle switch arm results, the right of coalescing, array elements, expression lambda
results and with-block values. Compare Declared (`:139`) with Declaration (`:414`) for
field and property initializers and expression getters on properties and indexers.
Both ResultTarget functions (`:375` and `:402`) have the same body.

For an async expression lambda, read the bound function result once, take the task result
when present, and omit a void destination. Pass the expression, expected type, kind of entry
and declaration site to both clients. `Rules/TupleRefinementSites.cs:25–31` already consumes
ValueTargets this way. Let the conversion check adjust borrowed array entries and the proof
check retain the declared element type. Keep slot captures and the exclusions for what binding
already inferred (`ClosingSites.cs:136–160,429`). Requiring a second proof against an open
inferred parameter would change the answer.

Scope is those 6 functions in 2 files. Check the 30 cases above and 9 in
ClosingSiteValuePositionTests. Restructuring only, about 3 tasks for the lambda result,
expression destinations and declaration destinations.

### 3. Read each source member use once

The two Analyze switches in section 2 both find member property access, named property
references, indexers, slices, list patterns, initializer assignments and property subpatterns.
They each build UseReceivers from the nodes. For an index from the end, both use
IndexCalls.FromEnd to find the implicit count. The other shared routes are
CountedReads.Declared on a slice and on the reads and slice of a list.
Compare JudgeCounted in `Rules/AccessibilityAnalyzer.cs:305` and
`Rules/AccessorAnalyzer.cs:112`. One checks property, indexer and method, the other checks
the first two for a readable accessor.

Give both checks the selected member, effective receiver, read or write direction, source
site, failure inputs and any implicit use. Check visibility of the count and then its getter
from that same description. Preserve distinct checks for initialization through this and
for protected access. A missing getter must still be visible to the rule even if there is
no getter to execute. `Flow/FlowAccessors.cs` describes execution and cannot replace source uses
in unreachable code either.

Scope is 4 functions in 2 files. Check the 6 and 4 Tier 2 cases at `CountedReadRuleTests.cs:17,35`
and 35 cases in AccessorSiteTests. Restructuring only, about 3 tasks for source uses,
implicit reads and switching the consumers.

### 4. Let rules ask about one ordered write

`Content/SourceWrite.cs:75–138` already reads source forms. `Flow/FlowWrites.cs:127,174`
has 8 choices each for direct and evaluated writes. WriteOrder (`:258`) knows a swap
acquires both places, reads both old values, stores both and then transfers state.
It skips recovery writes. Preserve that distinction between steps.

Use the ordered actions in StepContent to supply the old reads and all destination and
incoming value pairs together. For a swap of two locals where just one carries a result
error, read both from the state before either store. For replace, also identify the returned
old value. Supply the same destination description to the position check even when it
has only a source site.

Start with Transfer and JudgeExchanged in `Rules/DefiniteAssignmentAnalyzer.cs:129,281`,
Transfer and Exchanged in `Rules/ResultErrorFlow.cs:56,69`, and Analyze and JudgeExchanged in
`Rules/PositionAnalyzer.cs:74,192`. The first two transfers recognize 6 and 4 explicit cases.
Position repeats readonly local, readonly reference and holder checks with different priorities.
These are 6 functions in 3 files. Avoid inferring assignment to a whole tuple from one leaf
or losing an unfilled output. Keep the different joins at `:119` and `:46` in the first two files.
Assignment must hold on every incoming path. A result error can arrive on any one.

Check FlowWriteContentTests (16), ResultExchangeProvenanceTests (4), ExchangeWriteTests (7)
and ConstructorStorageAssignmentTests (106). Restructuring only, about 4 tasks for the shared
write description, assignment, error tracking and position checks.

### 5. Share the last part of checking a filled slot

`Rules/ConformanceAnalyzer.CheckSlots:102` selects methods, properties and indexers separately.
After selection, `:212–232` and `:257–276` repeat missing accessors, readonly getter,
accessor promises and getter level. `ConformanceAnswers.SetsElsewhere:268,290` repeats the
native and default setter tests. A property may also have a mapping or qualified implementation.

Pass the chosen slot and answer with their names, getters, setters, substitutions and source
sites to one check. For example, a private setter cannot satisfy a public setter just because
a setter exists. Run MissingAccessors (`:519`) once on this description. Keep the property
mapping exceptions and distinguish init from set, including automatic and storing setters
on readonly structs. The danger is changing which site gets the first refusal.

Scope is 3 functions in 2 files. Check 59 cases in ConformanceInitAccessorTests.
Restructuring only, about 2 tasks for the shared check and the native setter decision.

### 6. Give each pattern a reading for the current input

Start with `Rules/PatternAnalyzer.Covers:500` (3 shortcuts), `NarrowedArms.Read:263` (8),
`ConstituentCoverage.Of:28` (7), `FiniteCoverage.Read:147` (5),
`ExhaustivenessAnalyzer.Misses:83` and its Flatten (`:133`). These 6 functions in 5 files
include a special decision for a selected tuple inside Misses and a split of alternatives
also made by `NarrowedArms.Alternatives:155`.

For a property pattern on an optional input, record which part it can read and that absence
remains possible. Describe the value tested, any narrower type, the parts examined and whether
the pattern takes everything, nothing, or requires further checks. Keep an unknown answer
distinct from an empty one. Let the reachability check compare a later arm with earlier
unguarded arms. Let the completeness check ask what remains, including absence.

Keep the later catch-all rule at `PatternAnalyzer.ArmFinding:484`, where only a prior catch-all
suffices, and the work limits for examples at `FiniteCoverage.cs:25–28`. Preserve the difference
between the arm being judged and an arm used as evidence. A guard cannot guarantee coverage.
The walk for locating type errors (`PatternAnalyzer.Flatten:145`, 7 cases) and the projection
of actual reads (`Flow/FlowPatterns.Project:25`, 6) have different jobs.

Check all 315 `covered` and 232 `missing` cases. Restructuring only, about 4 tasks for alternatives,
input and part descriptions, reachability and completeness. Changing which arms are legal or
how much precision the language requires would be an owner decision.

### 7. Collect declared names with their role

`Rules/DeclarationShapeAnalyzer.DependentNameConflicts:142` takes fields, properties, methods
and nested types. Members (`:474`) takes methods, indexers, properties and fields, skipping
qualified methods and properties. `Rules/DuplicateNames.InType:15` omits type aliases and
qualified implementations and strips nested type arity.

Collect the name, original member, kind, qualification and site once. A field and a method
with the same name can clash while two methods go on to overload checking. Keep the filters
and source order explicit, or the related site could point at the wrong earlier declaration.
Scope is 3 functions in 2 files. Check DuplicateNameTests (35). Restructuring only, about
2 tasks for collection and migration of the filters.

### 8. Make provisional ownership visible at the point of use

The 4 members Check, Made, Tiers and ExitsOf in `Flow/FlowGraphs.cs:57,90,114,119` coordinate
the cycle described in section 5. Pass an explicit choice of declared or checked information
into the exit and local tier readers. An exit seen while making the check must be read again
when checked tiers become available. Keep the guard against re-entry and the member in the
cache key. Reusing the first answer forever or forcing the check recursively would break this.

Check the 5 Tier 2 cases in FlowGraphReadingsTests, especially `:34`. Restructuring only,
about 2 tasks to expose the choice and follow it through the caches. Lower priority because
the current distinction is deliberate and tested.

## 8. What to leave alone

Keep the single graph builder and the separation of solving from reporting.
`Flow/FlowSolution.cs:45,199,240` handles revisiting blocks and replaying sites. Each rule can
supply its own way of combining incoming answers and changing them at a step. Reporting during
the solve would confuse an intermediate loop result with the final one.

Keep the separation between source facts and actual execution in Content, and keep central
readers such as SourceWrite, DeclarationSites, UseReceivers and CountedReads. They make the
changes above smaller. Keep the early cycle checks, clone boundaries, typed diagnostic arguments
and the distinction between a finding and a failed input. They solve different problems even
when their callers look similar.

## Repeating the counts

From the repository root at the revision above, use the paths in `analyzer` and `answer` for
the history. For example, these show registrations, one source history and the changes behind it.

```sh
p=Source/Mist/ProgramAnalysis
rg -l ' : IProgramAnalyzer' "$p/Rules" | wc -l
rg -c 'new \w+Analyzer\(\)' "$p/ProgramAnalysisRunner.cs"
git log --format='%h %s' -- "$p/Rules/ClosingSites.cs"
git log --no-merges --no-renames -U0 -p -- "$p/Rules/ClosingSites.cs"
```

I read C# syntax trees with the .NET 10 SDK's Roslyn parser. Locations use the first source
line of the listed construct. Count a Fact once, each InlineData once, and expand MemberData
from its supplier. Use method and containing class Trait attributes. Code mentions count
literal MIST numbers and named diagnostic descriptors in the test itself, including attributes.
The two split methods in FlowRefusalTests assign allocation and stamp rows separately from
storage and read rows. The other methods have one primary family each. The tables are source inventories, without
test discovery or execution. The division into families and the selection of case additions
are judgments. The lists make both choices inspectable.

| MemberData supplier in test source | Cases |
|---|---:|
| ClonableNewtypeConversionDecisionTests.cs:200 AdmittedCasts, from Statements | 13 |
| ClosingSiteLookupTests.cs:85 StatingReceivers | 2 |
| ClosingSiteLookupTests.cs:237 ClosingsNotReceived | 2 |
| ClosingSiteValuePositionTests.cs:180 MemberRoots | 3 |
| DeclarationTierDecisionTests.cs:15 OrdinaryTiers | 100 |
| DisciplinedValueLifetimeTests.cs:15 Transfers | 24 |
| ResourceTransferDecisionTests.cs:23 TrackingCases | 32 |

Run this against the tab-separated lists. The class totals also give the case counts for the
named fixtures in section 7. Function counts there use the lists of names in each proposal.

```python
import collections, csv
with open("spikes/architecture/rules.tsv") as f:
    rows = list(csv.DictReader(f, delimiter="\t", quoting=csv.QUOTE_NONE))
def select(kind):
    return [r for r in rows if r["kind"] == kind and r["family"] != "other"]
def counts(items, key):
    result = collections.Counter()
    for r in items:
        result[r[key]] += int(r["cases"])
    return result
tests = select("test")
families = counts(tests, "family")
print(sum(families.values()), counts(tests, "tier"), families.most_common(15))
print(len({r["home"].split(":")[0] for r in tests}), len(counts(tests, "name")))
print(counts(tests, "name"))
print(len(select("group")), len(select("analyzer")), len(select("answer")))
for folder in ("Flow/", "Content/"):
    print(folder, sum(r["name"].startswith(folder) for r in select("answer")))
for key in "Nodes Types Bodies Extensions GraphOf Namings Report Refuse HasFailure".split():
    print(key, sum(key in r["reads_or_detail"].split("context.")[1].split(" /")[0].split(",")
                   for r in select("analyzer")))
diagnostics = select("diagnostic")
codes = {r["name"].split()[0] for r in diagnostics}
mentions = {code for r in tests for code in r["mentions"].split()}
print(len(diagnostics), len(codes), len(codes & mentions))
print(len(set(families) - {r["family"] for r in diagnostics}))
print(len(select("history")), len({r["name"] for r in select("history")}))
for r in select("group"):
    assert families[r["family"]] == int(r["cases"])
    assert int(r["added_cases"]) == sum(h["family"] == r["family"] for h in select("history"))
for name, n in counts(select("inputs"), "name").items():
    distinct = sum(r["name"] == name for r in select("inputs"))
    print(name, n, distinct, n - distinct)
```
