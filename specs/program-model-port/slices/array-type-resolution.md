# Array type resolution

The path begins at single-type dispatch, after pack indexing has first refusal, and at
the array and span constructors used by domain resolution and indexability. It ends
at the interner or a resolution failure. Runtime dependent values 2 and 8.7–8.10
govern the relation to the original parameter. Variadics 8–9 govern spread operands.
Placement, call capture and proofs remain with their callers.

## Contract before implementation

There are no source out parameters, iterator methods or record copies on this path.
The resolver saves a nullable pair of references by value. WellKnownType and
ParameterModifier are read in place. The captured FirstOrDefault and Any searches
become indexed scans of the borrowed parameter list with the same first-match
and short-circuit behavior. Nothing enumerates syntax children or builds a list.

In the table, T means IMistType, Rank means ArrayRankSuffixNode, Named means
NamedSizedArrayRankArrayRankSuffixNode and Parameters means IReadOnlyList of IParameter.
All nodes and entities are borrowed by reference. The static methods retain no state.

| Source | ArrayRankResolution signature | Order, lifetime and failure |
|---|---|---|
| GetArrayRank | Rank? RankOf(SingleTypeRefNode node) | Read the original suffix from any of six forms, otherwise absent. |
| ResolveReturnType | Named? ReturnRank(TypeReferenceNode node, bool optional) | Exclude unions and optional forms including the separate QUESTION on resultless functions. The resolver installs only this rank and its list for one Resolve, restoring the enclosing pair in finally, including on throws. |
| SlotValue and ReturnLength | IParameter? Find(QualifiedIdentifierNode name, Parameters? parameters), T ReturnLength(IParameter parameter, ITypeParameter slot, QualifiedIdentifierNode name, IArrayTypes types) | After existing value and type lookups, compare simple names ordinally. Reject mutable and ref parameters at the identifier. Keep the original declaration, written name and unrefined slot domain, looking up Int32 only for an absent domain. |
| ResolveArrayType | T Resolve(SingleTypeRefNode node, T element, IArraySite site) | Named dispatch precedes literal decoding. A bad literal fails at the sized suffix before lifting. Missing ordinary array reports at the whole reference. |
| ConstructArray, ConstructLengthIndexed | T ArrayOf(T element, int? length, IArrayTypes types), T Construct(T definition, T element, T? length, IArrayTypes types) | Lift before definition lookup. Return a missing definition unchanged before asking for unknown Int32. Intern the original definition and ordered arguments, including supplied span lengths. |
| ResolveNamedLength | T NamedLength(Named rank, T element, IArraySite site) | Require two slots and a dependent second or fail at rank. Only reference identity grants access to the saved list. Try slot before refinement. An error matching an own parameter fails outright, other errors remain arguments. Record only non-error, non-parameter closings before construction. |
| ResolveSpread, ReportUnsupported | T Spread(SpreadSingleTypeRefSingleTypeRefNode node, IArraySite site), T Unsupported(SingleTypeRefNode node, IArrayTypes types) | Resolve once. Propagate a failed lookup without a second report, wrap a pack parameter or lifted pack once, otherwise refuse at the original node. |

## Bridges

* Remove ArrayRankResolution.ProgramModelSeed.cs when bootstrap consumes the Mist implementation by default.
* ScopeResolver.Arrays.cs supplies the existing dispatch signatures, well-known lookup,
  concrete type tests, interning and diagnostic effects. Remove those adapters when
  Mist owns the resolver, entities, diagnostics and interner. Task construction is independent.
* ScopeResolver.SlotArguments.cs keeps the try/finally and ordinary slot lookup.
  Remove the return adapters when the resolver and slot binder move to Mist.
* ScopeResolver.ArraySite.cs borrows the resolver and scope synchronously per written
  array or spread. Remove it when Mist can use scopes and the closing registry directly.

## Cost and proof

A Release harness on arm64 .NET 10.0.13 measures the Debug assemblies with
GC.GetAllocatedBytesForCurrentThread over 100,000 calls after 10,000 warmups.
For a two-entry List of parameters with the second matching, the captured
FirstOrDefault expression takes 88 B per call and Find takes 0 B. ReturnRank
takes 0 B. Constructing the two-reference ArraySite costs 32 B per written
array or spread (measured with a compiled constructor delegate). Direct
construction from a domain or indexability needs no site. These measurements
isolate the bridge and selection operations, excluding lookup and interning.

ArrayRankResolutionTests covers the direct choices at Tier 1 and failure
anchors, recovery and interning through the resolver at Tier 2.
ReturnLengthResolutionTests checks nested ownership and restoration after
failure. The two builds use the same tests. To check selection, resolve the
call tokens in ScopeResolver against ArrayRankResolution and check for a
local definition in Mist.Core only on the default build.
