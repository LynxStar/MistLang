# Indexer declaration planning

ConcreteTypeBuilder and AbstractTypeBuilder enter IndexerBuilder.Resolve. Properties requirements
11–13 govern the declaration and accessor anchors. Generic discipline and borrow contracts
requirements 2 and 15 govern reads through the receiver. Use-site selection stays separate.

## Contract before the port

There are no source out parameters, iterator methods or record copies here. MemberModifiers
and AccessorSite are record structs passed by value, never compared or copied with changes.
The site stays with AccessorBuilder. TypeResolution carries the original entity and failure bit.
The syntax array is already materialized. Walk it once in source order without a list or iterator.

| Mist signature | Ownership, order and failure |
|---|---|
| `IndexerPlan(MemberModifiers owner, bool isAbstract)` | Per-declaration value after scope creation, result resolution, modifiers, parameter construction, constraints and storage validation. Request async reporting before intrinsic validation. |
| `BlockIndexerBodyIndexerBodyNode? Block(IndexerDeclarationNode node)` | Borrow the original block only for a populated array. Missing or default bodies contribute no accessors. |
| `IndexerStep Decide(AccessorShape shape)` | One value per written accessor. Borrow promise, modifier and body through AccessorShape. Ignore unknown nodes. Report ordinary auto or intrinsic body at the accessor before building it. Abstract and intrinsic auto are admitted. Every init reports at the declaration and clears the setter. Each later write replaces just its own slot. |
| `bool Empty(bool getter, bool setter)` | After recovery, report at the declaration if both are absent. Still publish. |
| `IndexerPublication IndexerReads.Publish(bool getter, bool byRef, IMistType host, IMistType declared, IIndexerFacts facts)` | Skip slot lookup for missing and ref getters. Only the receiver class supplies a slot. Strip one optional and compare the referent by identity. Only owned mode with explicit None discipline retains the exact slot as a condition. Otherwise require copy or alias on the still-qualified result using this receiver's clones. Withhold without attributes or registration if that fails. |

IndexerBuilder supplies IIndexerFacts on demand for slot, optional inner type, mode, nullable
discipline and stored read. It owns no new per-call state. The local scope and the same parameter
objects refined by constraints reach the published indexer. Attributes bind in the enclosing
scope before insertion. No result owns or mutates a type or syntax node. Plan values have no
equality contract and expire at the call site.

## Bridges and proof

Remove Construction/Members/IndexerPlan.ProgramModelSeed.cs when bootstrap uses Mist by default.
Retire the ordinary Construction/Members/IndexerBuilder.cs adapter when Mist owns the entities,
scope and parameter construction, diagnostics, accessor and attribute effects and storage facts.

IndexerPlanTests checks the selected assembly, refusals, qualification, identity and lazy fact
requests. IndexerBuilderDecisionTests covers ordered replacement, failure, optional storage,
scope and attributes. IndexerConstructionTests and ExplicitIndexerAccessorProjectionTests
exercise the real adapter and retained syntax.

On macOS arm64 with .NET 10, a Release harness over the Debug seed measured 0 bytes on
the calling thread for 1,000,000 iterations after equal warm-up. Each iteration constructed
the plan, read and decided an ordinary auto getter on a reused node and checked publication
without a getter. This isolates value planning from syntax creation, model effects and storage
queries. No sequence is materialized.
