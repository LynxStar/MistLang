# Slice: merging method groups during name lookup

The [requirements](../requirements.md) say what a slice owes and the [design](../design.md) how one is built. This
document is the contract table for the merge that `CandidateSet.Resolve` runs (MIST-4886).

**Path.** A lookup gathers one method group for each scope or base type that answers the name, each at a depth. The
merge turns them into one overload set: it orders the groups, drops what a conformer or a native override answers,
groups the rest by signature, keeps one declaration for each group and gives each the path of constructions it was
reached through. Choosing between the overload set and a field, property or type is `NearestCandidates`, which is
already Mist. Ranking overloads at a call is `OverloadResolution`, which is not in this slice.

## Mapping

"Borrowed" means the helper stores the reference it was given, never copies or changes it, and drops it when the
lookup ends.

| C# helper | Form | Mist contract | Ownership and lifetime | Identity and equality | Errors | Evaluation and allocation |
|---|---|---|---|---|---|---|
| `List<(MethodGroupResult Group, int Depth)>` | tuple list | `class MethodGroups`: `Count`, `NearestDepth`, `Open(depth)`, `Merge(facts, receiver, closesSignatures, readsNativeSlots)` | One `CandidateSet` owns it for one lookup | Keeps an empty group, because its depth counts as the nearest | `NearestDepth` is the greatest `int` without a group | One object and its list for each set that meets a method |
| The projection of a group | LINQ iterator | `class MethodCandidateGroup`: `Depth`, `Add(...)` | The `MethodGroups` that opened it owns it | In the order declared | None | Rows are made when the group is added, not when the set is resolved |
| `CandidateSet.MethodCandidate` | record struct | `class MethodCandidate`: `Method`, `Owner`, `Depth`, `Path`, `HasBody`, `IsDeclared`, `IsDerivedClone`, `HasNativeSlot`, `HasConstraintName` | Entities and path are borrowed | By reference. The record compared method, depth and path, which only differs for a method added twice at one depth along one path object. No lookup does that | None | One object for each method |
| `MergeMethods` returning `(List<Method>, Dictionary<Method, IReadOnlyList<ConstructedType>>?)` | tuple | `IReadOnlyList<MergedMethod> Merge(...)`; `class MergedMethod`: `Method`, `Path` | Caller owns the list; entities and paths are borrowed | The winning entity and the path object it was added with, in the order its signature was first met | Empty when nothing stands | Eager, as before. One object for each overload kept. The adapter fills the `Dictionary` that `MethodGroupResult` still carries |
| The key `(string Signature, int? Closing, string? Alternate)` and its value | tuples in a `Dictionary` | `class StandingMethod`, held in a list for each signature | The merge owns it | Signature by ordinal text, then closing number and alternate by value | A signature that names an unresolved type gets a text no other has, so it is always kept | One object for each overload kept and one list for each signature |
| `DefaultOverloadClosings` returning `Dictionary<MethodCandidate, (IMistType, int?)>?` | tuple, nullable | `class DefaultOrigin`: `Closing`, `Index`, in a dictionary by candidate; absent when no default needs its closing | The merge owns it; closings are borrowed | Closings by `AreSameClosing`, numbered in the order met | Absent, not empty | Only for a concrete receiver with an abstract default, as before |
| The receiver tests (`is null`, `ConcreteType`, `TypeParameter or AbstractType`) | type patterns | `enum LookupReceiverKind`: `None`, `Concrete`, `Open`, `Other` | Value | Value | None | Read once for each merge. The C# read it up to three times |
| `FilledSignatures`, `NativeSlotsByFiller`, and the overloaded-default filter | LINQ | Loops in `FilledSignatures()`, `NativeSlotsByFiller()`, and `NamedClosings(defaults, closing)` | The merge owns the sets and maps | Signatures by ordinal text, methods and types by reference | Sets and maps with no matches are empty. The named-closing map is absent when no default needs it | Visits the same eligible candidates, keeping at most one filler entry per visible method and one default entry per candidate |
| Merge-local `Dictionary.TryGetValue(..., out ...)` | CLR `out` | `Run()`, `Place(candidate, origin)`, and `DropSupersededSlots()` use membership checks and indexers. `List.Find` gives a nullable `StandingMethod` | All tables live for one merge | Uses the table's key equality and matches both alternate and closing in the standing group | A missing entry skips slot suppression, passes an absent origin, or starts a new reached-signature set or standing entry | A successful membership check may look up the key again. The standing match scans one signature group and allocates only when a new candidate stands |
| `NativeSlotFills.Of` and its `Fill` record | iterator over records | `IReadOnlyList<NativeFill> NativeFillsOf(MethodCandidate candidate)`. `class NativeFill` carries `Filler` and `Slot` | One temporary list of borrowed methods per eligible concrete owner | Keeps iterator order and uses method identity. Ancestor and substitution stay in C# | Empty for no method fills. A duplicate visible filler still fails dictionary insertion | Consumes the owner-wide iterator and materializes one row per successful method fill, including names outside the lookup. The list is bounded by the owner's declared method count because each method can fill at most its nearest slot. The merge then filters by visible method identity |
| `NativeSlotFills.HiddenProjectedMethods` | iterator | `IReadOnlyList<IMethod> HiddenBy(MethodCandidate candidate)` | One temporary list of borrowed methods per candidate in the native-slot pass | By reference, in projected ancestor and member order | Empty for no matches or an unresolved chain | The old union consumed the iterator to the end. The new list holds the same matches, bounded by the sum of method counts of the distinct projected ancestors on the base chain |
| `OverloadSignature.Conditions` | iterator | `IReadOnlyList<string> ConditionsOf(MethodCandidate candidate)`, `IReadOnlyList<string> ConditionsAlongPath(MethodCandidate candidate)` | One temporary list per question, using strings rendered by the existing service | Distinct ordinal text, in sorted order. The path form substitutes through the receiver and path | Empty for no conditions | Each list holds at most one entry per constraint on the method's own type parameters and enclosing conditions. Signature joins consume all entries as before. Presence checks for repeated closed paths, competing abstract slots, and concrete default closings now keep the list through the count check |

## What the merge asks for

Signatures, conditions and slot answers need the substitution, the interner and the conformance rules, which are C#
over the C# classes. The merge asks for them through `IMethodGroupFacts` and decides nothing there. Each
answer is for one candidate or one pair, and nothing is cached or handed back as a graph.

| Question | Answered by |
|---|---|
| `SignatureOf(candidate)` | `OverloadSignature.Of` as declared, with exact passing when native slots are read |
| `ClosedSignatureOf(candidate)` | The same through the receiver and the path |
| `PathSignatureOf(candidate)` | The same through the path alone |
| `ConditionsOf`, `ConditionsAlongPath` | `OverloadSignature.Conditions` |
| `AreSetApart(left, right)` | `InheritedConditions.SetApart` or `ApartFromDefault` |
| `AreRelated(left, right)` | `OverloadResolution.Related` |
| `FillsSlot(candidate)` | `ConformanceAnswers.FillsSlot` |
| `ClosedOwnerOf(candidate)` | The last construction of the path, closed through the receiver |
| `AreSameClosing(left, right)` | `ContextKeys.Same` |
| `HasCompetingAnswers(candidate)` | `DefaultSlots.Answering` |
| `NeedsNamedClosing(candidate, closing)` | Whether the conformer overloads the default, or `AbstractDefaultCallAnalyzer.Ambiguous` |
| `NativeFillsOf(candidate)`, `HiddenBy`, `OverriddenBy` | `NativeSlotFills` |
| `AtClosing(method, closing)`, `ForConstraintPath(method)` | The copies `Method` makes of itself |

A signature that names an unresolved type is absent, as before. An exception from one of these services passes through
the merge unchanged.

## Rules the merge keeps

1. Groups are sorted by depth with `List.Sort`, the same call as before, so ties keep the order that call gives them.
2. An abstract's slot is dropped where a concrete type's method fills the same closed signature.
3. Of two declarations of one signature the nearer stands, whichever was added first at one depth. Between two
   classes or structs the inherited one stands instead. A derived `Clone` farther away never replaces a nearer
   derived one or one a struct declares.
4. The path returned is the winner's own, never the one of the declaration it replaced.
5. When lookup closes signatures through paths, it normally keeps a declaration once per closed signature. A repeated
   closed signature can still stand under a distinct alternate when the receiver is open, native slots are not being
   read, and the declaration has a condition.
6. Under the same competition rule, equal-signature slots on distinct, unrelated abstracts can both stand when
   either has a condition.
7. A method kept twice is copied, so each copy has its own path.

## The bridge

| File | Role | Removed when |
|---|---|---|
| `Model/Scopes/MethodGroupMerge.ProgramModelSeed.cs`, `Model/Scopes/MethodCandidates.ProgramModelSeed.cs` | Seed twins for the default build | The default build starts from a Mist compiler (MIST-1061 and the bootstrap) |
| `Model/Scopes/MethodGroupFacts.cs` | Answers the questions above from the C# classes | `Method`, the substitution and the conformance rules are Mist's |
| `Model/Scopes/CandidateSet.cs` | Splits what lookup adds between the two Mist helpers, and reads the merge back as a `MethodGroupResult` | `MethodGroupResult` and its callers are Mist's |

`CandidateSet` keeps its constructor, `Add`, `AddTypeNames`, `IsEmpty` and `Resolve`, so no caller changes.

## Cost

Measured on Windows x64 with .NET 10.0.14 over Debug assemblies: the best of five rounds of 20,000 to 300,000 lookups
after warm-up, old and new code in one process. Each row builds a `CandidateSet` and resolves it.

| Lookup | Before | Seed twin | Mist |
|---|---|---|---|
| One method | 1.4 to 1.6 us, 3,032 B | 1.5 us, 3,240 B | 1.4 us, 3,280 B |
| Eight overloads in one type | 13.1 to 13.3 us, 18,944 B | 13.7 us, 20,472 B | 13.7 us, 21,384 B |
| One signature on three base classes | 3.4 us, 5,712 B | 3.5 us, 6,080 B | 3.5 us, 6,360 B |
| One default at two closings | 7.2 us, 13,296 B | 7.1 us, 13,704 B | 7.2 us, 14,256 B |

For these four shapes, the Mist build allocated 7 to 13 percent more memory per lookup.

### Materialized iterator paths

These probes use Debug assemblies from the destination base `b82bbb9fa` and the integrated port `bc9b9e59e`.
Each uses hand-built method groups and times creating a `CandidateSet`, adding the groups, and calling
`Resolve`. Fixture construction is outside the measurement. Before timing, the probes check the iterator
cardinalities and verify which methods stand, including the two path identities in the repeated-closing case.

Measurements are per lookup on Windows x64 with .NET 10.0.14 and tiered compilation disabled. Each build ran in
its own process, with 20,000 warm-up lookups and five rounds of 20,000 lookups per shape. A second pass reversed
the build order. The table gives the fastest round of ten and the current thread's allocated bytes per lookup.

| Lookup and nonempty iterator path | Before, µs / B | Seed twin, µs / B | Mist, µs / B |
|---|---|---|---|
| Native fills. A source class fills eight required methods on its projected base, with a single filler and its slot in the lookup. `NativeFillsOf` materializes all eight rows before filtering to one. | 19.24 / 20,328 | 20.62 / 21,144 | 18.73 / 20,664 |
| Hidden projected methods. Four successive projected classes declare the same native signature. The `HiddenBy` lists contain three, two, one and zero matches, and the nearest method stands. | 10.56 / 14,640 | 11.08 / 15,224 | 10.17 / 14,872 |
| Condition presence. An open receiver reaches one conditioned abstract declaration along two paths to the same closed signature. The second path calls `ConditionsOf` for a presence check with three conditions. | 7.77 / 11,000 | 8.38 / 11,616 | 8.27 / 12,000 |
| Path condition join. A derived class and its base declare the same signature with distinct conditions. They both stand, joining three and two entries from `ConditionsAlongPath`. | 14.02 / 17,480 | 13.69 / 18,248 | 14.03 / 18,520 |
| Declared condition join. A single candidate with a constraint overload name joins three entries from `ConditionsOf`. | 3.52 / 4,816 | 3.69 / 5,176 | 3.71 / 5,272 |

These figures cover the entire lookup, including the merge's other allocations. The Mist build adds
232 to 1,040 bytes per lookup in these cases. Round times varied on the shared machine, so the elapsed
times describe the measured runs.

## Proof

| Claim | Where |
|---|---|
| Group order, ties, the farthest class, the winner's own path, an empty group's depth | `MethodGroupMergeTests`, Tier 2 |
| A declaration kept once for each closing, with the copy's path; rivals with conditions; the nearest fill of a native slot | `MethodGroupMergeTests`, Tier 2, each with the case that must not keep both |
| Abstract and `Clone` precedence, paths, unresolved signatures, a field between overloads | `CandidateSetDecisionTests`, `CandidateSetSameSignaturePathTests`, `CandidateSetOverloadPathTests`, `CandidateSetMixedDepthOverloadTests`, Tier 1 |
| Filled slots, defaults that name their closing, conditioned rivals | `InheritedSlotLookupTests`, `ConstrainedRivalSelectionTests`, Tier 2; `ConformerOverloadLookupTests`, Tier 1 |
| The merge exists only in the selected assembly | `MethodGroupMergeTests.TheMergeExistsOnlyInTheSelectedTarget` |
| Everything else is unchanged | The full suite on both builds |
