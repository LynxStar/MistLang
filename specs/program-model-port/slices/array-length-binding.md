# Slice: array length erasure and returned captures

MIST-4953, under [requirements](../requirements.md) and [design](../design.md).
The contract is [runtime-dependent-values](../../runtime-dependent-values/requirements.md)
requirements 2 and 8 (including 8.7), [method-overloading](../../method-overloading/requirements.md)
requirement 3 and the sized-array contracts.

## Path and mapping

The path starts with closed overload candidates, an optional unsizing question,
or a selected call whose placed arguments close its return type. CallForm,
SlotInference, array literals, shared overload callers, PostfixBinder and proof
rules remain outside the slice.

| Source form | Mist signature / responsibility | Ownership, lifetime and equality | Failure, order and allocation |
|---|---|---|---|
| `HasLength`, `ErasesLength` | `bool LengthErasure.HasLength(IMistType argument, ILengthFacts facts)`, `bool Erases(IMistType argument, IMistType parameter, ILengthFacts facts)` | Borrowed entity contracts; normalized unrefined types; unknown kinds read through facts | Supported two-argument definitions only; unknown and unknown-value lengths refused, including refinements derived from unknown-value. No projection for rejected arguments |
| `UnsizedArray.Of` | `IMistType? LengthErasure.Unsized(IMistType subject, ILengthFacts facts)` | Interner owns constructed/union results; element, domain and exact void constituents borrowed | Optional inner first, recursively; preserve voids only after successful unsizing. Exact two-slot declaration and non-null domain required |
| `UnsizedArray.IsWithin` | `bool LengthErasure.IsWithin(IMistType from, IMistType to, ILengthFacts facts)` | No retained state | Original IsWithin short circuit precedes all normalization and projection |
| `ErasingLengths`: applicant `with { Form, ErasesLengths }` | `bool LengthErasure.NeedsRetry(IRankedApplicant candidate, ILengthArguments arguments, ILengthFacts facts)` | The existing C# generic applicant and CallForm own their representation; Mist decides whether the new form is used | Close form first, inspect arguments in order, implicit relation before erasure; keep the original record when no argument drops length. Record copy remains in the ordinary generic adapter; remove it when applicants and CallForm move |
| `DropsKeptLength` and nested LINQ `Any`/`Exists` | `bool LengthErasure.DropsKeptLength(IRankedApplicant candidate, IReadOnlyList<IRankedApplicant> applicable, ILengthArguments arguments, ILengthFacts facts)` | Borrowed ranked applicants; targets read from each actual call form | Each known-length position checks this candidate then rivals in order; no materialized list, stop at the first keeper. Params forms stay in CallForm |
| `ReturnLengths.Close` tuple and dictionary `TryGetValue(out once)` | `IMistType ReturnLengthSelection.Close(IMistType subject, IReturnLengthSteps steps)` | Per-call reference-keyed dictionary of exact held values; returned types interned; captures owned by the call adapter | Search before rewrite. No held value leaves the return reference-identical. CLR dictionary out lookup is interop, restated as ContainsKey/indexing in Mist |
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

Measured on Apple arm64, SDK 11.0.101 targeting .NET 10.0.13, Debug compiler
assemblies, 10,000 warm-up calls followed by 100,000 calls in an external console
harness using `GC.GetAllocatedBytesForCurrentThread`. Original methods are copied
from the standard pipeline at `c3efa56f5`, renamed only in the harness. They use
the same selected interner and TypeParts infrastructure as the port in each
build. Values are bytes per call; capture rows are rounded amortized allocations
because the model retains fresh captures and its tables grow. These are cost
measurements, not timing assertions or test budgets.

| Operation | Original on default | Seed twin | Original on Mist infrastructure | Mist helper |
|---|---:|---:|---:|---:|
| Unsizing an interned `Array<int, 3>` | 104 | 136 | 104 | 136 |
| Unsizing its optional | 400 | 432 | 400 | 432 |
| Original IsWithin succeeds | 728 | 760 | 728 | 760 |
| Return with no held value | 296 | 320 | 296 | 344 |
| One fresh returned capture | ~2540 | ~2421 | ~2926 | ~2829 |

The length adapter is one 32 B object per question, shared across a retry or
keeper search. No per-rival list replaces lazy enumeration. The return adapter
and delegate lowering explain the no-held-value overhead; the reference-keyed
cache and selection object are allocated only after the held-value search
succeeds. Capture lists are allocated on first successful capture. All new state
is scoped to one question or call.

| Invariant | Proof |
|---|---|
| Eligibility, normalization, optional/domain facts, retry and per-position keeper short circuits | `ArrayLengthErasureDecisionTests`, Tier 1, with stub facts, arguments and ranked applicants |
| Exact supported Array/Span/ReadOnlySpan closing, domain and void identity, interning, unknown and refinement lengths | `ArrayLengthAdapterTests`, Tier 2, with real adapters and directly constructed entities |
| Ordinal lookup, actual position, spelling fallback, unknown fallback, refusal caching, first-use identity order | `ReturnLengthSelectionTests`, Tier 1, with stub rewrite and capture services |
| Actual argument, converted capture, held-object distinction and reuse, TypeParts boundary and rewriting | `ReturnLengthsDecisionTests`, Tier 2, including two distinct held objects naming one parameter |
| Ordinary ambiguity, refusal, params and kept-length preference | Existing `SizedArrayOverloadDecisionTests` |
| Call result and proof consumers | Existing `ReturnLengthSlotValueTests`, `ReturnLengthResolutionTests`, `ReturnLengthProofFlowTests` |
| Assembly selection and absence of a C# fallback in the Mist build | `OnlyTheSelectedAssemblyProvidesBothDecisions` in `ArrayLengthErasureDecisionTests` checks both helpers and their interfaces against build metadata, including absence from Mist.Core; real consumer tests run against that selection |

Default and Mist-backed builds use the same implementation checkpoint in
separate checkouts. Both target scripts use fresh external directories; the
variant exports both `StormMistArtifacts` and `ProgramModelMistArtifacts`. The
full suite retains the existing single Tier 6 aggregate and unchanged baselines.
The overall migration and parent sample acceptance remain outside this slice.
