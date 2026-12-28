| What the tests guard | Where | How many | What would replace the repetition |
|---|---|---:|---|
| The suite asks many distinct questions | Four test assemblies | 29,354 cases, about 972 decisions | Give each decision one home and keep separate evidence for different answers |
| Different labels can send exactly the same inputs to the judge | AssignabilityDecision and AssignabilityRefusal | 175 rows, 105 distinct calls with expectations | Keep one row per call and test actual source positions separately |
| One ownership fault is repeated for every combination of spelling, type and position | DeclarationTierDecision | 100 rows in one method | Test the branches of DeclarationTiers.Judge and keep separate site checks |
| A later switch arm can already be covered | Seven classes, led by NarrowedArm and ArmContainment | 314 cases, including 226 direct examples in four classes | Check small sets of values independently, keep tests for guards and reporting |
| A single rule check can rebuild a program from text | RefinementDecision and FlowDecision | 273 cases in 31 methods, all without a tier | Hand the decision a value or the analyzer a body, keep only genuine boundary tests |
| A round of fixes can cover many different rules | Four numbered purity classes | 181 cases across 23 decisions | Organize by effect and use typed inputs, retain independent outcomes |
| A tier can be absent or misleading | Whole solution | 3,446 cases without a tier, another 20 labelled Tier 1 run the parser in ClosingQualifierParse | Audit the helper chain before assigning tiers |

# What the suite guards

**29,354 passed cases cover an estimated 972 distinct decisions.** [The class inventory](tests.tsv) accounts for every case. I would start with the 70 repeated calls above. The evidence for those is stronger than the evidence for deleting any whole group. A passing and a failing input, two sides of a boundary, the location of a refusal and the absence of a second complaint can all matter independently.

The largest group accounts for 314 cases. The first 30 together account for 5,259. At the other end, 487 decisions appear in just one class. There is no single change like retiring an old emitter that would explain away most of this suite. Even removing every case classified as spelling or construction would leave 27,378.

## What I counted

I measured `0afa3276c87148052655caf60382d25e0a147c84` with Storm at `b71f605438263e820b6271123f1eb703af458563`. The solution includes the submodule's own test project. The first three rows below give the narrower `Test/` population of 28,419 cases, 941 decisions and 2,790 cases without a tier.

| Assembly | Classes | Methods | Cases | No tier |
|---|---:|---:|---:|---:|
| Mist.Tests | 1,757 | 11,072 | 28,040 | 2,746 |
| Mist.CLI.Tests | 42 | 212 | 333 | 44 |
| Storm.ConsumerIntegration.Tests | 4 | 46 | 46 | 0 |
| Storm.SourceGenerator.Tests | 77 | 686 | 935 | 656 |
| **Solution** | **1,880** | **12,016** | **29,354** | **3,446** |

I joined TRX results to the compiled class and method, then to the test declarations, calls, assertions and theory data. I followed selected helpers to distinguish what the test actually observes. For example, `Backend/AsyncBindingTests.cs:31` checks the bound result type. It belongs with Model. The path `Test/Mist.Tests/ProgramAnalysis/` alone contains 734 classes and 17,121 cases, including 887 without a tier. The Analysis row below also includes rules and facts tested elsewhere.

| Primary assertion of class | Classes | Methods | Cases | No tier |
|---|---:|---:|---:|---:|
| A fact returned to other code | 962 | 6,343 | 13,694 | 1,554 |
| A rule admits, refuses or reports | 486 | 3,526 | 12,443 | 1,025 |
| Spelling or construction of a tree, model or output | 245 | 1,285 | 1,976 | 740 |
| Plumbing, including test infrastructure | 183 | 855 | 1,234 | 127 |
| Behaviour of a compiled Mist program | 4 | 7 | 7 | 0 |

A fact includes a selected overload, an inferred effect or a storage location. Construction includes contracts worth retaining, such as child order or metadata. A successful build alone goes with plumbing. The behaviour count measures runner cases. The entire composed stdout baseline is one of them. Each project has its own scope here, so Storm testing its generated parser belongs with Storm. Three `PlaceholderTests.ProjectCompiles` bodies in the respective `UnitTest1.cs` files assert `true` and contribute no decision.

### How to read a row

- `class` is fully qualified. `area` is the main stage exercised and `asserts` the principal observation. I used one of each per class, even for mixed fixtures. The final column gives the source paths from the root.
- `tier` gives cases by effective xUnit trait. `none` means absent. `tier_methods` lists the corresponding methods. Number just test methods from 1 in declaration order, files in the order shown. A dash alone means no selection. Ranges include both ends.
- A decision is one question that can be answered at its owner. “Can the value enter the target?” differs from “Where do I point if it cannot?” A second type, call site or test tier by itself does not add a question. I counted the answer once across classes. For example, `ArmFinding` answers reachability, while a missing witness answers exhaustiveness.
- The three `decision` columns line up across ` | `. The first names the questions, the second assigns cases and the third lists method numbers. A plus joins selections. `1@MIST0156` selects only rows of method 1 expecting that diagnostic. All selections within a class together cover its cases once. Read the decision column as an estimate of the primary contracts, with 37 classes split explicitly. Some broad fixtures still group related checks, and one assertion can witness several things. Finer distinctions would change the estimate and the ranking.
- `shape_methods`, `shape_cases` and `shape_inputs` describe the input variations identified below. `repeated_labels` records only the two measured assignability repetitions. Zero elsewhere makes no claim of uniqueness.

### Declared tiers

| Tier | Classes containing it | Methods | Cases |
|---|---:|---:|---:|
| 1 | 739 | 4,078 | 11,166 |
| 2 | 822 | 5,221 | 13,549 |
| 3 | 99 | 418 | 909 |
| 4 | 50 | 163 | 275 |
| 5 | 6 | 8 | 8 |
| 6 | 1 | 1 | 1 |
| None | 302 | 2,127 | 3,446 |

132 classes mix tiers or mix marked and unmarked methods. Of the 302 with missing metadata, 277 have none at all. To locate every affected class and method, filter `tier_methods` for `none=`. Looking at one file at a time would miss the class traits at `ProgramAnalysis/CloneSlotPurityTests.cs:20` and `Semantics/StorageWriteSummaryTests.cs:22` for methods in their other partial declarations. I used compiled metadata. These are declared tiers, with selective checks on their cost.

## The thirty decisions with the most cases

The last column gives an example class to inspect under `Test/Mist.Tests`. All contributing classes and their shares are in the TSV. Ties use decision text.

| Rank | Decision | Cases | Classes | Example |
|---:|---|---:|---:|---|
| 1 | Switch arm already covered | 314 | 7 | `NarrowedArmTests` |
| 2 | Value proves required refinement | 259 | 7 | `RefinedPositionProofTests` |
| 3 | Temporary held until last use | 236 | 13 | `LentTemporaryTests` |
| 4 | Operation allowed in readonly context | 229 | 14 | `ReadonlyContextBodyTests` |
| 5 | Value assignable to target | 215 | 5 | `AssignabilityDecisionTests` |
| 6 | Constraints met by supplied arguments | 214 | 4 | `ConstraintRefusalTests` |
| 7 | Operation permitted by purity level | 206 | 7 | `PurityJudgeTests` |
| 8 | Owned value permitted as type argument | 201 | 3 | `OwnedTypeArgumentDecisionTests` |
| 9 | Ownership tier allowed on declaration | 199 | 2 | `DeclarationTierDecisionTests` |
| 10 | Pattern coverage and missing witness | 189 | 5 | `ExhaustivenessRefusalTests` |
| 11 | Exit release obligations | 187 | 13 | `LocalLifetimeTests` |
| 12 | Purity required of selected clone | 184 | 3 | `CloneSlotPurityTests` |
| 13 | Expression supplies a referenceable location | 177 | 4 | `ReferenceReceiverTests` |
| 14 | Token kind and boundaries | 170 | 12 | `LexerTokenKindTests` |
| 15 | Literal satisfies predicate | 162 | 3 | `LiteralPredicateVerdictTests` |
| 16 | Stored range bounds and length | 162 | 5 | `RangeCaptureDecisionTests` |
| 17 | Ownership violation diagnostic and site | 155 | 7 | `OwnershipReportsTests` |
| 18 | Type requires ownership | 148 | 2 | `OwnedTypeJudgmentTests` |
| 19 | Use after move or loan | 146 | 3 | `OwnershipRefusalTests` |
| 20 | Ownership permits pattern binding | 142 | 3 | `UsesTablePatternDecisionTests` |
| 21 | A default exists for this storage | 139 | 4 | `DefaultabilityTests` |
| 22 | Inferred readonly effects | 139 | 7 | `ReadonlyInferenceReachTests` |
| 23 | Write to readonly storage | 138 | 9 | `ReadonlyExchangeWriteRefusalTests` |
| 24 | Accessibility from the use site | 137 | 4 | `AccessibilityRefusalTests` |
| 25 | Choice of target or deferral to C# in generic construction | 137 | 2 | `TypeParameterConstructionBindingTests` |
| 26 | Mutation through readonly parameter | 137 | 3 | `ReadonlyParameterReceiverTests` |
| 27 | Applicable extension member selection | 136 | 9 | `ExtensionRankingTests` |
| 28 | Readonly value protected through aliases | 135 | 1 | `ReadonlyValueUseTests` |
| 29 | Noninteger primitive facts in flow | 133 | 2 | `OtherPrimitiveFlowTests` |
| 30 | Operator allowed for operand types | 133 | 4 | `OperatorPositionRefusalTests` |

## If each decision had one proof at its owner

At exactly one runner case per named question the suite would have **972 cases**, of which 447 would be analysis checks and 226 model checks. That would remove 28,382 entries including the three placeholders. I would use the 972 as an inventory of proofs to organize, not a target for deleting tests. Even a single proof of the ownership table needs examples of each permitted and forbidden action. Combining rows in a loop saves runner entries without necessarily saving work.

| Main stage exercised today | Classes | Cases | No tier | One proof per decision at owner |
|---|---:|---:|---:|---:|
| Analysis | 793 | 17,906 | 934 | 447 |
| Model | 502 | 6,412 | 918 | 226 |
| Parsing | 146 | 1,149 | 558 | 73 |
| Storm | 77 | 935 | 656 | 31 |
| Driver | 109 | 756 | 111 | 48 |
| CLR import | 59 | 590 | 21 | 26 |
| Emission | 61 | 434 | 7 | 49 |
| Common | 33 | 418 | 30 | 13 |
| CLI | 42 | 333 | 44 | 21 |
| Lexing | 16 | 190 | 76 | 5 |
| Integration | 24 | 164 | 90 | 19 |
| Tooling | 14 | 60 | 1 | 7 |
| System | 4 | 7 | 0 | 7 |

Two questions appear in both Integration and Analysis. I assigned allocation stampability and the declaration guarantee to Analysis. The other questions stay with the area of their class. A direct rule or fact gets Tier 1, a walk of a hand-built body gets Tier 2, and facts requiring the entire phase get Tier 3. Reserve Tier 4 for the handoff itself, such as suppression of a second complaint across binding and analysis. Keep runtime claims at their genuine boundary, including the one Tier 6 composition. I would preserve separately observable results even where the table groups them.

## Which cases change the shape

The exact list is the [TSV](tests.tsv) filtered to positive `shape_cases`. **174 classes, 287 methods and 2,824 cases** vary a form of input to ask the same question. In 10 of those classes every case is marked. For mixed classes the count includes only the named methods. The expected answer can change, for example a later arm can be covered or reachable. This is evidence of repetition in how a question is posed. It does not establish that each form reaches identical code.

I screened theories taking just a string called `shape`, `form` or `site` and reviewed other large theory lists and data builders for the same pattern. I included repeated syntax, position or wrapper choices around a fixed check. I excluded unrelated diagnostic tables such as `FlowRefusalTests.cs:85`, where a single method covers local assignment, constructor storage and stampability. I also excluded the independent action rows of the ownership table. The full list of marked methods is in the table, including the names of the inputs that vary. This is a conservative list. It can miss repetition across individual facts, in generated inputs and in loops. The label-only repetitions below are counted separately.

The ten classes marked throughout are `FactoryLocationBoundsTests`, `StaticInitAccessorRecoveryTests`, `FactLoopWriteTests`, `NarrowedArmTests`, `UsesTableTaskEscapeReportsTests`, `PuritySiteTests`, `RefStructCompoundPatternDecisionTests`, `StructAncestorArmTests`, `BodySiteClosingProofTests` and `ConditionalReceiverBindingTests`. For example, `Ownership/UsesTableTaskEscapeReportsTests.cs:60–77` varies the escape route while checking the action, wording and site of the same task escape. Those details would be easy to lose by retaining only one route.

## What I would change first

The order reflects how much redundant work can be identified with confidence. The amounts below count test methods, their files and the cases affected, with estimates of the work in tasks. They overlap the earlier counts. All proposals preserve language decisions. No change to the compiler or tests is part of this survey. Paths below are relative to `Test/Mist.Tests/` and `Source/Mist/`, with test classes in `ProgramAnalysis/` unless indicated.

### 1. Remove calls that differ only in their label

**Two Tier 1 methods in two files, 175 cases down to 105. One task.** In `AssignabilityDecisionTests.cs:224` the first string looks like a program but appears only in the failure message. `int` to `int` with no constant occurs nine times. In `AssignabilityRefusalTests.cs:83`, 21 rows send String, Int32 and no constant to the same judge expecting MIST0157. “argument” and “getter-block-return” never make it into the input. The four ambiguous labels all call `JudgeSelection(2)`.

Keep one entry for each distinct call and expected answer to `ProgramAnalysis/Rules/Assignability.cs:86,239`. The two theories shrink from 102 and 73 rows to 67 and 38. With just this change the suite would still run 29,284 cases. Preserve useful labels together in failure output. The risk is losing the record of a position nobody actually exercised. Check those separately against `AssignabilitySiteTests.cs:49,196`, which constructs 30 real positions and checks column 38. That method can catch a misplaced diagnostic.

### 2. Replace repeated combinations with checks on what each input changes

**One method in one file, 100 cases. One task.** `DeclarationTierDecisionTests.cs:15–39` takes four ownership keywords, five ordinary type shapes and five declaration positions. All expect `TierOnOrdinaryType`. The deciding branch in `ProgramAnalysis/DeclarationTiers.cs:47–66` asks whether a keyword was written and whether the type takes a tier. Prove those classifications directly. Hold a local and an ordinary class fixed while varying the keyword, then vary type and site separately. That takes 12 examples for this branch, retaining one common example and changing one input at a time. Preserve earlier branches, especially a borrowed field which must get the more specific lease fault. The risk is missing a special pair of inputs that takes an earlier branch. Keep `DeclarationTierSiteTests.cs:41,59` for attribution.

**One method in one file, 48 cases. One task.** `OwnershipRefusalTests.cs:17–65` puts four shapes through two disciplines and six operations. Every next read must produce MIST0227 at column 38. Keep a Tier 2 example per distinct route to a move, for example passing an owned argument, and verify the moved state directly against `Ownership/OwnershipTableTests.cs:15`. Preserve a control where replacement makes the next read valid. A drop and an argument can reach the same state through different code, so collapsing the operations themselves could hide a lost move.

### 3. Stop repeating the front end for a rule

**31 methods in two files, 273 unclassified cases across seven questions. Three to five tasks.** `RefinementDecisionTests.cs:505–512` and `FlowDecisionTests.cs:241–260` build a model and run analysis. `Helpers/ProgramModelProbe.cs:37,157,188,206–207` creates a directory, lexes, parses and builds. The cases can repeat all that work just to ask whether a read is safe. The comment at the top of either class cannot supply a tier.

For example, `RefinementDecisionTests.cs:248` reads element 2. Hand the analyzer a sequence of length 3 and reads at 2 and 3, as in `RefinementIndexRefusalTests.cs:15–29`. Check exactly one MIST0274. Use branch graphs for assignment and Tier 1 for pure value judgments. Retain a separate boundary check if what matters is whether the binder supplied the length. The risk is losing precisely that handoff. The proposed saving is rebuilding fewer whole programs, with no assumed saving in runner cases. The wider screen finds 17 direct subclasses of `ProgramModelProbe` in this folder covering 791 cases, 776 unclassified. Inheritance alone cannot tell which methods call the helper.

**Five methods in one more file, 20 cases. One task.** `ClosingQualifierParseTests.cs:11,22,79–82,100–104` declares Tier 1. All methods go through a real lexer and parser, and the five round trips parse twice. Keep the qualifier projection check on built nodes and a bounded grammar check where text really matters. The risk is losing the distinction between `IP.Count` and a qualified return type. Changing the trait alone leaves the cost in place.

### 4. Check switch coverage against the values that actually match

**Nine direct methods in four files, 226 Tier 1 cases. Two to four tasks.** The calls are in `ArmContainmentTests.cs:50,92` (65), `NarrowedArmTests.cs:54,88,117` (84), `StructAncestorArmTests.cs:44,62` (21) and `StructuralContainmentTests.cs:47,84` (56). They all ask `ProgramAnalysis/Rules/PatternAnalyzer.cs:484` for the same answer. Four more methods in those files give 18 cases about analysis, including guard handling and the reporting site.

Extend the independent check in `StructuralContainmentOracleTests.cs:22,39,64–85` to small tuples. If two earlier arms together match every pair the later arm accepts, the later arm is unreachable. Leave one pair uncovered and it must stay reachable. Compare the answer with `ArmFinding` for each combination. Keep the guard and column check at `ArmContainmentTests.cs:109`. The risk is assuming a small set of values covers open types, wide integers or unbounded lists. Keep those examples explicit. The 226 measure the candidates for review, not a promised saving.

### 5. Test source bounds once and retain the two delivery paths

**Four methods in two files, 116 cases. One or two tasks.** Under `Common/Diagnostics/`, `FactoryLocationBoundsTests.cs:15–69` supplies 42 invalid and 16 valid rows. `FactoryRelatedLocationBoundsTests.cs:16,46` reuses both lists. The factory forwards one overload to the other and calls the same placement function for primary and related locations (`DiagnosticFactory.cs:27,41,83`). Check the range limits at `DiagnosticHelper.cs:25,86`. For example, an empty range at the end of the file fits and one starting beyond it fails. Keep examples that a bad related location leaves the primary untouched and that several failures still produce one internal error. Repeating fewer boundaries is safe only if every location kind still reaches placement and preserves the right frames.

### 6. Retire the names of fix rounds and the second description of each input

**145 methods in four files, 181 Tier 2 cases. Two to four tasks.** Count the distinct decisions across `PuritySoundnessRoundTwoTests`, `PurityRoundThreeTests`, `PurityRoundFourTests` and `PurityRoundFiveTests`. The result is 23, so deleting a round as redundant would be particularly risky. For example, `PurityRoundFiveTests.cs:25` passes a string to a helper, and `Helpers/PurityFragments.RoundFive.cs:17–26` switches on that name to create a clone returning its receiver. Let the test name the clone shape and destination directly. Group this with the checks for an alias escaping, separately from initialization and formatting. The other dispatchers are at `Helpers/PurityFragments.RoundThree.cs:20` and `Helpers/PurityFragments.RoundFour.cs:17`.

A similar opportunity affects four methods in one test file and one helper, 150 cases. `PurityJudgeTests.cs:71,128,177,187` supplies what looks like source. `Helpers/PurityJudgeFragments.cs:123–134,166` reads the header for the promise and switches on the remaining string to build a body. Give it a typed promise and a body directly. Keep the separate answers for pure, local and local readonly. The gain here is removing string dispatch and fixtures that can drift from the apparent program. I would assume no case savings for either change.

## State, limits and what to keep

- `Driver/CompilerDriverOrchestrationTests.cs:37–47` saves a process environment variable, overwrites it for the driver and restores it in `finally`. Another reader can see the temporary build chain. `Backend/LiteralCultureInvarianceTests.cs:89–98` saves and restores the current culture, which follows the execution context. Keep these boundary checks narrow. Pass the chain or culture directly to any lower-level decisions. I observed no interference in this run.
- Keep `Ownership/OwnershipTableTests.cs:15,37`. Each row specifies rights, including that a moved place can be replaced or ended. Removing a row would remove part of the rule. Keep the independent pattern check, the source location tests and direct tests of deliberate admissions as well as refusals.
- Keep the one composed output check and the separate test-command check for the library (`Integration/SamplesCompileAndMatchBaselineTest.cs:33–75`). A stdout comparison cannot see an omitted modifier or establish that a bad program is refused.
- Reading these tests yielded no demonstrated wrong compiler answer for a Mist program. This survey measured the suite and inspected selected implementation paths. The time savings of the proposed changes remain unmeasured.

## Reproduce the counts

From the repository root on macOS, with SDK 10.0.113 selected, initialize the pinned submodule and run the ledger at background priority. I selected that SDK with a temporary root `global.json` and removed it afterwards. My run was `TestResults/ledger/20261228-014858-1-LnGshj`. Build succeeded with zero warnings and errors. The ledger reported test exit 0, all four assemblies passed and `failures.txt` was empty.

```sh
git submodule update --init
DOTNET_USE_POLLING_FILE_WATCHER=1 taskpolicy -a tools/test-ledger/run.sh
```

Wait for completion. This checks all class and method totals against the fresh TRX files, then reads the decisions and selections from the inventory. Each runner result counts once, including each theory row. FsCheck trials and extra calls inside a test do not create results. To check the traits independently, read `TraitAttribute` with first argument `Tier` on each built test class and its method, combining both lists. I checked the assembly level too. No test had multiple effective tiers. I used Roslyn syntax trees for the method order and joined all 12,016 method keys without a missing or extra key.

```sh
python3 - <<'PY'
import csv, glob, re, xml.etree.ElementTree as ET
from collections import Counter, defaultdict
from pathlib import Path

rows = list(csv.DictReader(open("spikes/architecture/tests.tsv"), delimiter="\t"))
run = defaultdict(Counter)
for f in glob.glob("TestResults/ledger/latest/trx/*.trx"):
    root = ET.parse(f)
    methods = {u.get("id"): u.find("{*}TestMethod") for u in root.findall(".//{*}UnitTest")}
    for result in root.findall(".//{*}UnitTestResult"):
        m = methods[result.get("testId")]
        run[m.get("className")][m.get("name").split("(")[0]] += 1
assert len(rows) == len(run) == len({r["class"] for r in rows})
def size(s):
    if s == "-":
        return 0
    return sum(1 + int(p.split("-")[-1]) - int(p.split("-")[0]) for p in s.split(","))
def tiers(r):
    return Counter({k:int(v) for k,v in (p.split("=") for p in r["tier"].split(","))})
def summary(rs):
    print(len(rs), *(sum(int(r[k]) for r in rs) for k in ("methods","cases")),
          sum(tiers(r)["none"] for r in rs))
scores, classes, homes = Counter(), Counter(), defaultdict(set)
tier_methods, tier_cases, tier_classes = Counter(), Counter(), Counter()
for r in rows:
    results = run[r["class"]]
    assert len(results) == int(r["methods"])
    assert sum(results.values()) == int(r["cases"]) == sum(tiers(r).values())
    tier_cases.update(tiers(r))
    tier_classes.update(tiers(r).keys())
    for part in r["tier_methods"].split(" | "):
        k, v = part.split("=")
        tier_methods[k] += size(v)
    names = r["decision"].split(" | ")
    cases = list(map(int, r["decision_cases"].split(" | ")))
    assert len(names) == len(cases) == len(r["decision_methods"].split(" | "))
    assert sum(cases) == int(r["cases"])
    for name, n in zip(names, cases):
        if name != "None":
            scores[name] += n
            classes[name] += 1
            homes[name].add(r["area"])
summary(rows)
for field in ("area","asserts"):
    for k in sorted({r[field] for r in rows}):
        print(k, end=" ")
        summary([r for r in rows if r[field] == k])
for p in ("Test/","Test/Mist.Tests/","Test/Mist.CLI.Tests/","Test/Mist.StormIntegration.Tests/",
          "Source/","Test/Mist.Tests/ProgramAnalysis/"):
    subset = [r for r in rows if r["source"].startswith(p)]
    print(p, end=" ")
    summary(subset)
    print(len({d for r in subset for d in r["decision"].split(" | ")} - {"None"}))
print(tier_classes, tier_methods, tier_cases)
print(sum(len(tiers(r)) > 1 for r in rows), sum(list(tiers(r)) == ["none"] for r in rows))
print(len(scores), sum(v == 1 for v in classes.values()), sum(" | " in r["decision"] for r in rows))
print(Counter("Analysis" if "Analysis" in a else next(iter(a)) for a in homes.values()))
top = sorted(scores, key=lambda d: (-scores[d], d))[:30]
print(sum(scores[d] for d in top))
for d in top:
    print(d, scores[d], classes[d])
print(sum(int(r["shape_cases"]) > 0 for r in rows), sum(size(r["shape_methods"]) for r in rows),
      sum(int(r["shape_cases"]) for r in rows), sum(r["shape_cases"] == r["cases"] for r in rows))
base = Path("Test/Mist.Tests/ProgramAnalysis")
probes = {str(p) for p in base.rglob("*.cs") if re.search(r"class \w+ : ProgramModelProbe", p.read_text())}
summary([r for r in rows if r["source"] in probes])
for pattern in ("Purity(SoundnessRoundTwo|RoundThree|RoundFour|RoundFive)Tests",
                "(Flow|Refinement)DecisionTests", "(ArmContainment|NarrowedArm|StructAncestorArm|StructuralContainment)Tests"):
    selected = [r for r in rows if re.fullmatch(pattern, r["class"].split(".")[-1])]
    summary(selected)
    print(len({d for r in selected for d in r["decision"].split(" | ")}))
for stem, method in (("Decision","AdmittedSlotRemainsSilent"), ("Refusal","RefusedSlotKeepsItsDiagnostic")):
    text = (base / ("Assignability" + stem + "Tests.cs")).read_text()
    data = text.split("public void " + method)[0].rsplit("[Theory]",1)[1]
    keys = ["selection(2)" if stem == "Refusal" and "ambiguous" in s else s.split('", "',1)[1]
            for s in data.splitlines() if "[InlineData(" in s]
    print(stem, len(keys), len(set(keys)), Counter(keys).most_common(1))
PY
```
