# Generic parameter declarations and domains

[Port design](../design.md) and [requirements](../requirements.md). The path starts at
`TypeParameterPopulator.Populate` for types, methods, operators, slots and extensions.
It ends at domain settlement after member construction and again after value binding.
[Variadics §3](../../variadics/requirements.md), [dependent types §6](../../dependent-types/requirements.md)
and [runtime dependent values §6](../../runtime-dependent-values/requirements.md) govern it.
Use-site placement, nested member conflicts and construction of projected properties stay with their callers.

## Mapping

There are no source out parameters, yield iterators or record copies. The well-known descriptor record
is borrowed from the existing table by keyword. No descriptor crosses the assembly boundary.
The lookup result is the existing TypeResolution value, never compared. No syntax becomes a model key.

| Source operation | Mist signature | Ownership, equality and recovery | Evaluation and allocation |
|---|---|---|---|
| Populate, Count(IsPack), AddTypeParameter | ParameterDeclarations.Populate(TypeParameterListNode list, IParameterSink sink) | One call borrows syntax and sink. Append each entity once in ordinal order. The scope sees the same reference. Report projection, duplicate name and duplicate absorbing slot in that order. Keep the first absorber and demote later ones. | Count both spellings before registration. Index the head and tail directly. One ordinal name set and one adapter per declaration, no node or plan list. |
| PrimitiveDomain, FixedLength | string? Primitive(PrimitiveTypeNode node), int? Length(ArrayRankSuffixNode rank) | Static keywords include disallowed domains. Absent for unknown syntax or no representable fixed length. Qualified names use QualifiedNameHelper.Build. | Only the selected annotation is read. Reuse IntegerLiteralValues.Length. |
| Annotation | SyntaxNode? Annotation(int ordinal, SyntaxNode? location) | Borrow the exact written name or primitive, otherwise the slot or original location. | Direct indexing, no intermediate array. |
| Resolve, ResolveDomain, NotError | ParameterDomains.Resolve(ITypeParameter parameter, SyntaxNode? location), IMistType Domain(ITypeParameter parameter, SyntaxNode? annotation) | Borrow the resolver through IParameterDomains. Keep the actual alias or primitive even on refusal. Leave errors unset. Only an already reported named error marks failure. | Select pack array, primitive, named lookup or Standard.Type once. Expand an unexpanded alias before validation. Skip validation for packs, ordinary slots and absent locations. |
| Underlying, Admits, Settle | IMistType Underlying(IMistType domain), bool Admits(IMistType domain, SyntaxNode annotation), void Settle() | Follow aliases and refinements for timing only. The existing dependent-domain predicate judges the original reference. Report MIST0407 once per refusal at the borrowed annotation. | One construction-local list of PendingDomain values in place of tuples. Defer user structs until fields settle. Validate later arrivals immediately. Compact in order, retaining successes for the next pass without a second list. |

The phase-one caller supplies no domain resolver until Standard exists. The construction adapters own
entity mutation and diagnostic formatting. Neither the sink nor pending validation state enters the finished model.

## Bridge lifetime

Paths below are under Source/Mist/ProgramModel/Construction.

| File | Removal condition |
|---|---|
| Types/ParameterDeclarations.ProgramModelSeed.cs | The default build bootstraps with Mist. |
| Resolution/ParameterDomains.ProgramModelSeed.cs | The default build bootstraps with Mist. |
| Types/TypeParameterPopulator.cs | The registration adapter retires when declarations, scopes and diagnostic reporting are Mist-owned. |
| Resolution/TypeParameterDomainResolver.cs | The resolver adapter retires when scope lookup, domain storage and diagnostics are Mist-owned. |

The selected build excludes both seeds by filename. The existing target scripts discover the Mist sources.

## Cost and proof

On macOS arm64 with .NET 10.0.13, a Release harness over Debug compiler assemblies read four syntax
slots 100,000 times after 10,000 warm-ups. GC.GetAllocatedBytesForCurrentThread measured 112 bytes
per list for copying the head and AddRange of the immutable tail, and zero for indexing through Slot
on both builds. This isolates materialization. It excludes the sink, name set, entities and resolution.
The deferred list stores two references per entry and compacts in place.

ParameterDeclarationTests covers the primitive table and ordinal anchors at Tier 1, and projection,
recovery order and both settlement phases at Tier 2. TypePackDeclarationTests, TypeParameterNameTests,
TypeParameterDomainTests and QualifiedDependentDomainTests exercise the existing callers. ProgramModelTargetTests
checks the integrated resolution boundary. A separate assembly probe checks the two helpers in each build.
