# Checking code that cannot run

MIST-4724 applies the owner's whole-program ruling. A statement still owes all its proofs when control cannot reach it. As the brief directs, code after a statement that always leaves gets the facts from immediately **before** that statement. A condition contributes what following the written branch would establish. Literal `false` adds no fact.

## One entry policy

Previously there were three different answers to how to enter a disconnected block. Ordinary replay skipped it. Site replay could walk a chain of preceding sites for a hoisted declaration. Result error analysis visited skipped local functions separately. Refinement planning also stopped scanning a disconnected block after finding a request, and replay could skip a nested lambda unless a reachable site launched it. An uninitialized refined local had one special request just to trigger replay.

There is now **one** source of checking entries, **nine** direct callers of `FlowSolution.Check`, and **zero** requests just to trigger replay. The following files are under [ProgramAnalysis](../../../Source/Mist/ProgramAnalysis).

1. [FlowGraphBuilder.Sites](../../../Source/Mist/ProgramAnalysis/Flow/FlowGraphBuilder.Sites.cs) records a source block and step offset for a destination in `FlowGraph.CheckingEntries`. The builder marks untaken exits of constant conditions and irrefutable patterns, the site before a statement that may cut off its continuation, and the equivalent entry for a loop iterator. These are separate from executable successors.
2. [FlowSolution](../../../Source/Mist/ProgramAnalysis/Flow/FlowSolution.cs) settles executable paths first. For destinations still missing an entry, it replays the source up to the recorded offset and solves the next region. Equally distant alternatives settle together so they can join. Edges cannot feed an earlier region or overwrite a fresh continuation. Loops still use the lattice's widening. Both step and site replay read these same entries in the existing order. `Checks` includes the extra regions. `Reaches` and `ReachesExit` retain execution semantics.
3. [FactFlow.Checking](../../../Source/Mist/ProgramAnalysis/Rules/FactFlow.Checking.cs) handles the other way a path can disappear. A written assumption can contradict the fact bag even on a connected edge. Reapply the step on an empty bag and restore compatible facts and alternatives. If the step alone is impossible, keep the incoming facts. An impossible bag cannot discharge every proof. At joins the shallower path wins. Three readers now share `ClosureEntries` to keep real call sites authoritative while still checking closures seen only in unreachable code.

| Reader | What it reads |
|---|---|
| `FactFlow.Solve` | Checking states for refinement proofs, optional reads, result tags, `ProvenOffsets` and ownership slot indices. |
| `RefinementAnalyzer` | All requests and all nested bodies. Written closings and uncalled function signatures use site replay. `ReplacementFacts` can start at a checked evaluation and follows its actual continuation. |
| `RefinementAnalyzer.NestedEntries`, `FactFlow.OptionalReads`, `ResultTagFlow` | The shared closure entries supply lending and immutable facts, optional presence and payload case respectively. A dead call cannot weaken a live call's input. Capture invalidations respect checking depth. |
| `DefiniteAssignmentAnalyzer`, `Ownership.BodyCheck` | Assignment and move state at each checked step. Actual exits still decide constructor obligations and outgoing holdings. |
| `ResultErrorFlow` | Error identities and nested declarations at their checked site, including hoisted functions. |
| `EscapeAnalyzer.Frames`, `PatternSuspensions` | Storage lifetime and bindings held across suspension. |
| `PlaceBindings.Collect` | Alias identity at an exchange. |
| `ValueFlow`, `Handling.HeldValues` | Which bindings may hold a value at a use, including indirect writes through aliases. |
| Purity, readonly, position, capture and context checks | Their existing node walks already see the written operations. They need no separate reachability exception. |

The execution-only queries keep their purpose. Lifetimes and construction, task replacement and handover, member waits, callable reachability, transitive launches, captured write effects and `PlaceBindings.MayWriteThrough` describe what may happen to an executing caller. A hypothetical write must not change that answer. `Solve` remains available for those computations. The test for a switch arm that cannot run still follows the original successors. A value written inside such an arm owes its own independent proof. No new diagnostic or message text is needed.

## Compiler probes

Compared the built CLI before and after the Stage 5 change, first on `5822dbcaa` and then for every linked program on `65989dfd2` against `8cefec06e`. In the tables, **OK** means exit 0 with no error. A diagnostic means exit 1. The two columns give the result before → after. Follow either program name for the full source. Each final refusal below uses the diagnostic of the corresponding executable operation.

| Rule and operation | Inside `if (false)` | After `return;` |
|---|---|---|
| Refinement of `0` | [DeadLiteral](../programs/DeadLiteral/Program.mist) OK → MIST0271 | [AfterLiteral](../programs/AfterLiteral/Program.mist) OK → MIST0271 |
| Refinement of `args.Length` via a local | [DeadLength](../programs/DeadLength/Program.mist) OK → MIST0272 | [AfterLength](../programs/AfterLength/Program.mist) OK → MIST0272 |
| Lambda after `Pos x = 1;` | [DeadInitialized](../programs/DeadInitialized/Program.mist) OK → MIST0271 | [AfterInitialized](../programs/AfterInitialized/Program.mist) OK → MIST0271 |
| Lambda after `Pos x;` | [DeadLocal](../programs/DeadLocal/Program.mist) OK → MIST0271 | [AfterLocal](../programs/AfterLocal/Program.mist) OK → MIST0271 |
| Definite assignment of a local | [DeadAssignment](../programs/DeadAssignment/Program.mist) OK → MIST0220 | [AfterAssignment](../programs/AfterAssignment/Program.mist) OK → MIST0220 |
| Move the same token twice | [DeadMove](../programs/DeadMove/Program.mist) OK → MIST0227 | [AfterMove](../programs/AfterMove/Program.mist) OK → MIST0227 |
| Result error bound by a pattern | [DeadError](../programs/DeadError/Program.mist) OK → MIST0482 | [AfterError](../programs/AfterError/Program.mist) OK → MIST0482 |
| Result payload under `!r.IsSuccess` | [DeadTag](../programs/DeadTag/Program.mist) OK → MIST0482 | [AfterTag](../programs/AfterTag/Program.mist) OK → MIST0482 |
| Read after a possible clearing write on a loop | [DeadOptional](../programs/DeadOptional/Program.mist) OK → MIST0639 | [AfterOptional](../programs/AfterOptional/Program.mist) OK → MIST0639 |
| Mutate a readonly object through an alias | [DeadHandling](../programs/DeadHandling/Program.mist) OK → MIST0710 | [AfterHandling](../programs/AfterHandling/Program.mist) OK → MIST0710 |
| Take a location into its own alias | [DeadExchange](../programs/DeadExchange/Program.mist) OK → MIST0519 | [AfterExchange](../programs/AfterExchange/Program.mist) OK → MIST0519 |
| Store stack memory in a wider local | [DeadEscape](../programs/DeadEscape/Program.mist) MIST0003 → MIST0266 | [AfterEscape](../programs/AfterEscape/Program.mist) OK → MIST0266 |
| Hold a relevant ref struct pattern binding across an await | [DeadSuspension](../programs/DeadSuspension/Program.mist) MIST0736 → MIST0679 | [AfterSuspension](../programs/AfterSuspension/Program.mist) OK → MIST0679 |

Two false branches already failed later in compilation. The escape reached C# and the suspension reached the backend. Both now fail in Stage 5 at the offending operation.

Five more corrections test where the checking facts come from.

| Program | Decision tested | Before → after |
|---|---|---|
| [AfterLengthRead](../programs/AfterLengthRead/Program.mist) | Assign `n = args.Length` before returning, then require a positive `n` | OK → MIST0272 |
| [DeadKnown](../programs/DeadKnown/Program.mist) | A local flag holds false | OK → MIST0271 |
| [DeadContradiction](../programs/DeadContradiction/Program.mist) | Given `n = 0`, the written guard `n > 0` proves `n` positive. Only the separate literal zero fails. | OK → MIST0271 |
| [DeadNested](../programs/DeadNested/Program.mist) | Inner `n <= 0` contradicts outer `n > 0` | OK → MIST0271 |
| [DeadAlternatives](../programs/DeadAlternatives/Program.mist) | Two untaken alternatives supply positive and zero at the same use | OK → MIST0272 |

### Programs with unchanged answers

For each row below the two programs use this skeleton with **BODY** replaced by the given statements. The first wraps them in `if (false) { BODY }`. The second uses `return; BODY`. For the narrowing row put the wrapper inside the indicated outer guard.

```mist
using Standard;
public class Program
{
    public static void Main(string[] args)
    {
        BODY
    }
}
```

Add `type Pos = int > 0;` before the class for the refinement examples. The lambda alone is also [DeadOnly](../programs/DeadOnly/Program.mist). For pure calls use `public static pure void Main`. For the ownership row add `public linear class Token { public int N; public void Drop() {} }` before the class. For context add `public static void Need() with int n {}` in the class.

| Rule | BODY | False branch before → after | After return before → after |
|---|---|---|---|
| Lambda result | `func<Pos> f = () => 0;` | MIST0271 → MIST0271 | MIST0271 → MIST0271 |
| Local function result | `Pos F() { return 0; }` | MIST0271 → MIST0271 | MIST0271 → MIST0271 |
| Pure call | `Console.WriteLine(1);` | MIST0139 → MIST0139 | MIST0139 → MIST0139 |
| Readonly assignment | `readonly int x = 1; x = 2;` | MIST0207 → MIST0207 | MIST0207 → MIST0207 |
| Storage position | `ref int x = 1;` | MIST0209 → MIST0209 | MIST0209 → MIST0209 |
| Owned capture | `var x = new Token(); func<int> f = () => x.N;` | MIST0269 → MIST0269 | MIST0269 → MIST0269 |
| Missing context | `Need();` | MIST0129 → MIST0129 | MIST0129 → MIST0129 |
| Valid constant | `Pos y = 1;` | OK → OK | OK → OK |
| Narrowing inside `int n = args.Length; if (n > 0) { … }` | `Pos y = n;` | OK → OK | OK → OK |

For each of 20 bodies I compared a direct use, a false branch and a continuation after return. All three forms agreed on exit status and diagnostic text on the changed compiler. The direct uses also matched the original compiler byte for byte. In particular, all three lambda forms now flag the same result literal. Both `false && n > 0` and `n > 0 && false` allow `Pos y = n;`. A previously positive local still proved positive after a two-arm return, after an always-taken return branch and after an infinite loop inside a false branch. In each case the statement itself could write zero before leaving or looping.

## Tests and verification

- **Tier 2** gained 15 hand-built cases. The 13 in `UnreachableProofTests` cover literal and unknown values, outer and short-circuit guards, return and break, conflicting bounds, writes confined to checking paths and joins. Two in `OptionalNarrowingTests` protect live captures and calls. Five existing fixtures now check the new ruling for lambdas, nested arms, local functions, and definite assignment including pattern bindings. No case was removed. All other tier counts for this task are unchanged.
- The full suite used `tools/test-ledger/run.sh` with `LEDGER_NO_BUILD=1` after a solution build. The original base `5822dbcaa` passed **29,152 in 138 s**. With this change on that base it passed **29,167 in 168 s**. After rebasing onto `65989dfd2`, which added five parser cases, the suite passed **29,172 in 161 s**. These are elapsed times with other checks running, so they do not isolate compiler cost.
- The .NET 10 solution build had zero warnings and errors. `dotnet format Mist.slnx --verify-no-changes` passed. All 495 book snippet pairs compiled in scratch. No sample, baseline, Standard, book, owner document, diagnostic definition or Storm source changed.
- CLI verification compared exit status, stdout and stderr byte for byte. Executables used `mist run --quiet` and libraries used `mist build --quiet`.
- The original sweep covered 125 sample projects, 293 staged programs, 39 staged facts programs and 35 existing architecture programs. Of these 492, only `DeadInitialized` and `DeadLocal` changed.
- The rebased sweep reran all projects. I used the original comparison for samples and staged programs and rebuilt the unmodified CLI at `65989dfd2` to compare all 70 architecture projects, including 29 new programs and six concurrent parser probes. `LambdaField` and `NestedLambda` retained the parser corrections from MIST-4726. Of 527 projects, 496 matched. The 31 changes are the 29 previously accepted programs now refused and two programs now refused earlier in compilation.
- The separate `mist test samples/Testing --quiet` runs passed all five cases with timing differences. The four standalone sample attempts without entry points (`ClrRefReadonly`, `Tuples`, `TypeAliases`, `TypeUnions`) retained MIST0108. The other 121 sample projects exited 0. `AllFeaturesV2` printed the 112,314-byte baseline exactly.

## State and boundaries

No new field or settable property is assigned outside initialization or construction. The graph gets its checking entries at construction. Checking depth travels with immutable fact state. No thread-static, thread-local or async-local compiler field exists in checked-in source. No frontend reference to a backend was added.

## For the owner

None. No sample, Standard source or book snippet needed an exception. The continuation rule produced no questionable result in the programs checked.
