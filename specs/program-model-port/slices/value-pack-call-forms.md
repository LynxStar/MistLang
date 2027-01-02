# Value packs and call forms

OverloadResolution and OverloadSignature close the signature through ValuePack. TypeArgumentInference
uses its middle slice and ParamsCollection. CallForm pairs that closing with the declaration for
binding, analysis and emission. Variadics 7, 12–14 and 22 govern positional binding. Only trailing
native defaults may be omitted before a final collector or the end of a fixed signature.

## Mapping

All inputs are borrowed for one operation. Entity comparisons use reference identity except where
the conversion service supplies language identity. No helper diagnoses, mutates a declaration or
retains syntax beyond the call. Refusal leaves diagnostics and anchors to the same caller.

| Source form | Mist contract | Order, failure and lifetime |
|---|---|---|
| ValuePack shape and arity | ValueSlots.FlattenedSlot, AcceptsCount, OmittedDefaults, SlotOf on IReadOnlyList of IParameter and IValueFacts | First flattened slot or absence. Scan omitted defaults only when needed. Map the suffix from the right. Scalar results. |
| Absorbed, AbsorbedAs, PackParameterOf | ValueSlots.Absorbed returns IReadOnlyList of IMistType, AbsorbedAs returns IMistType, PackParameterOf returns optional ITypeParameter | No source iterator. Skip/Take was immediately materialized. Copy the bounded middle in order. Only a forwarded single spread contributes the spread itself. |
| Expand and Retyped | ValueSlots.Expand(parameters, facts, IExpansion) | Apply substitution to a pack before falling back to ordinary substitution. Visit bound elements once, number only multiple elements and wrap symbolic spreads. Reuse unchanged names and types. The sink owns one result list and copies modifier, retained ownership, failure, native default and CLR null-write state to new entities. |
| ParamsCollection and Fills | CollectionRules.ElementOf(type, facts) returns optional IMistType, IsHandedWhole returns bool, Compare returns signed int | Unwrap aliases and optional types before collection recognition. Only look up instance Add for constructible enumerables, substitute only eligible members and stop at first success. The sole out is CLR TryGetValue for a reached path, local to the adapter. No source out or yield. |
| CallForm and ArgumentMatch record structs | CallPairing.Create(declared, closed, count, site, facts) returns readonly CallShape and writes matches through the site | Keep both C# value records and generated equality. No comparison of plans. Probe contextual or bound arguments only at exact collection arity. Pair left to right against both lists, stop at the closed end and lift the chosen target for bound closings. The returned list borrows original and closed parameters. |
| ForLoneCandidate record copies | CallPairing.ForLoneCandidate over CallShape and a literal site | Only inspect a single expanded element. Retarget the first qualifying literal via a copied match and copied list, otherwise mark the copied form unchecked. Other forms share their original list. |
| Prefer, TakesCollectionWhole | CallPairing.Prefer(left, right, facts) and optional boolean TakesCollectionWhole | Compare expansion, width, collection (span with identical elements or asymmetric conversion), then supplying all arguments. No collection query for different widths. Absent answer outside a collection slot. |

## Bridges

The ValueSlots, CollectionRules and CallPairing .ProgramModelSeed.cs files leave when the default
compiler bootstraps with Mist. ValuePack.cs leaves when parameter construction, substitutions and
spread entities are accessible in Mist. ParamsCollection.cs leaves when lookup paths, well-known
types and conversion services are available there. CallForm.cs keeps the shared records and adapts
syntax, literal conversion and inbound lifting until those services and record consumers move.
All three adapters use the same selected implementation in either build.

## Cost and proof

On macOS arm64, a .NET 10 Release harness called the Debug compiler adapters 100,000 times
after 10,000 warmups. Per-thread allocated bytes per operation on a three-parameter signature
with the middle flagged flattened, four argument types and empty substitution were as follows.

| Probe | Original C# | Seed |
|---|---:|---:|
| Accept four arguments | 0 | 0 |
| Copy the two middle types | 208 | 72 |
| Expand three unchanged parameters | 208 | 216 |
| Pair an empty signature and empty arguments | 120 | 96 |

The indexed middle copy avoids LINQ. Expansion trades enumeration for a per-call output adapter.
A bound immutable element array crosses the interface boxed. An Add group adapter exists only for
successful method lookup. A lone-candidate site is allocated only for a single expanded element.

ValuePackExpansionTests, NativeCallFormTests and ParamsCollectionTests exercise the direct decisions.
ValuePackPairingTests follows substitution through matching and checks lazy probes and immutable
trial results. ValuePackTests and NativeCallSelectionTests cover binding and overload consumers.
