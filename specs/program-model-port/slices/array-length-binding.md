# Slice: array length erasure and returned captures

MIST-4953, under [requirements](../requirements.md) and [design](../design.md).
The contract is runtime-dependent-values requirements 2 and 8 (including 8.7),
method-overloading requirement 3 and the sized-array contracts.

## Path and mapping

The path starts with closed overload candidates, an optional unsizing question,
or a selected call whose placed arguments close its return type. CallForm,
SlotInference, array literals, shared overload callers, PostfixBinder and proof
rules remain outside the slice.

| Source form | Mist signature / responsibility | Ownership, lifetime and equality | Failure, order and allocation |
|---|---|---|---|
| `HasLength`, `ErasesLength` | `LengthErasure.HasLength(type, facts)`, `Erases(argument, parameter, facts)` | Borrowed entity contracts; normalized unrefined types; unknown kinds read through facts | Supported two-argument definitions only; unknown and unknown-value lengths refused, including refinements derived from unknown-value. No projection for rejected arguments |
| `UnsizedArray.Of` | `IMistType? LengthErasure.Unsized(type, facts)` | Interner owns constructed/union results; element, domain and exact void constituents borrowed | Optional inner first, recursively; preserve voids only after successful unsizing. Exact two-slot declaration and non-null domain required |
| `UnsizedArray.IsWithin` | `bool LengthErasure.IsWithin(from, to, facts)` | No retained state | Original IsWithin short circuit precedes all normalization and projection |
| `ErasingLengths`: applicant `with { Form, ErasesLengths }` | `bool LengthErasure.NeedsRetry(candidate, arguments, facts)` | The existing C# generic applicant and CallForm own their representation; Mist decides whether the new form is used | Close form first, inspect arguments in order, implicit relation before erasure; keep the original record when no argument drops length. Record copy remains in the ordinary generic adapter; remove it when applicants and CallForm move |
| `DropsKeptLength` and nested LINQ `Any`/`Exists` | `bool LengthErasure.DropsKeptLength(candidate, applicable, arguments, facts)` | Borrowed ranked applicants; targets read from each actual call form | Each known-length position checks this candidate then rivals in order; no materialized list, stop at the first keeper. Params forms stay in CallForm |
| `ReturnLengths.Close` tuple and dictionary `TryGetValue(out once)` | `IMistType ReturnLengthSelection.Close(type, steps)` | Per-call reference-keyed dictionary of exact held values; returned types interned; captures owned by the call adapter | Search before rewrite. No held value leaves the return reference-identical. CLR dictionary out lookup is interop, restated as ContainsKey/indexing in Mist |
| `Captured` parameter FindIndex and fallback | `ReturnLengthSelection` internal selection | Names compare ordinally; held values compare by reference, never name or structural equality | Find first parameter by name, intern unknown from held domain, check placed argument bounds, obtain written spelling or held name, resolve exactly two array slots with dependent second, capture converted argument. Refusal returns unknown. Cache successes and refusals; first-use order, once per repeated held object |
| `Holds`, `Replace` callbacks | `IReturnLengthSteps.AnyHeld`, `Rewrite(type, replace)` | Borrowed graph, delegates live for one rewrite | TypeParts boundary stays Arguments plus Constituent; no enclosing, tuple, function or qualification traversal added. Interner/rewrite and capture execution remain adapters |

There are no source iterator methods or source out parameters on this path.
LINQ enumeration is replaced with bounded indexed loops; optional void filtering
remains lazy in the interning adapter. No diagnostics or source anchors are
created here. Expression access, spelling and capture execution keep their
original syntax and entity references. Mutable dictionaries and capture lists
belong to one construction call; no finished model gains mutable state.

## Bridges and removal

| Files | Role | Remove when |
|---|---|---|
| `LengthErasure.ProgramModelSeed.cs`, `ReturnLengthSelection.ProgramModelSeed.cs` | Default C# twins, excluded by existing glob on Mist builds | Default bootstrap starts from Mist |
| `LengthBindingFacts.cs` | Normalization, kind/definition facts, interning, expression types and conversion relations | Entities, interner and conversion services are Mist's |
| `OverloadResolution.Lengths.cs` | Generic applicant copies and CallForm closure | Generic applicants and CallForm are Mist's |
| `UnsizedArray.cs` | Stable caller interface | Callers use Mist helper directly |
| `ReturnLengths.cs` | Stable tuple interface, TypeParts boundary, spelling, resolver and converted capture execution | Those entities and services are Mist's |

## Cost and proof

Allocation measurements and verification results are recorded after the port is
built. Measure warmed calls with GC.GetAllocatedBytesForCurrentThread in an
external harness, comparing the original, seed and Mist builds. The adapter adds
one per-question object; the return cache is allocated only when a held value is
found. No unbounded eager sequence replaces a lazy consumer.

Direct Tier 1 tests cover decision eligibility, optional/domain identities,
retry/keeper short circuits, ordinal capture selection, identity caching and
refusals with stub services. Existing Tier 2 tests cover actual return rewriting,
placed arguments, capture execution and overload selection. Assembly probes must
show the selected helper in MistProgramModel with no copy in Mist.Core, and
existing real-consumer tests run on both builds. Full ledgers, zero-warning
builds and format verification are required on the integrated checkpoint.
