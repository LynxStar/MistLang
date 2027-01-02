# Associated type resolution

[Port contract](../requirements.md) and [build design](../design.md). Associated types 3–5
and newtypes 3.5 govern the path from constrained lookup and substitution to the
declaration a conformer fills. Conformance mapping and validation remain consumers.

## Mapping before translation

All entities, arguments and syntax are borrowed. A search owns its cursors and sets
until it stops. It never writes to a model entity. The interner, when supplied, owns
canonical results. There are no records or record copies on this path.

| Source | Mist contract | Order, equality and failure |
|---|---|---|
| ScopeResolver.ResolveAssociatedType(out foundName) | SlotLookup(name, arity).Find(walk) with FoundName and optional match | Remember a name across constraint completion retries even at wrong arity. First exact match wins. The caller resolves arguments and records the original node only on success. Its result becomes a tuple. Missing and failed constraints retain the resolver's diagnostic path. |
| Through iterator | SlotWalk(ITypeParameter, ISlotAbstracts) collects a list of IMistType. Next() returns an optional ITypeSlot and Closing() reads the current closing | Collect only type constraints in order at enumeration. AbstractInheritance already queues all roots before yielding. Borrow its lazy cursor and stop before any later completion on an early match. The CLR iterator shell disposes it. |
| Reached iterator | RootAt(IMemberType, conformances, index) returns IMistType? | Direct abstract bases precede conformance targets. End at absence. No combined list. |
| Close(AssociatedType, …) | Project(ITypeSlot, IMistType, arguments, abstracts, entities) returns IMistType? | Match by reference to the declared slot, retaining the requested wrapper, new receiver and actual closing. Miss leaves the original projection in substitution. Concrete receivers use Close. |
| Chain and CloneSources iterators | Resolve(ITypeSlot, IMistType, optional arguments, entities) returns IMistType? | Fuse search with consumption. For each receiver search itself then successive substituted clone sources before its substituted base. Independent sets of concrete definitions by identity break cycles. Never follow a source's base or evaluate an edge after a hit. |
| DeclaredFiller | DeclaredFiller(ITypeSlot, IMemberType) returns IMistType? | First nested member or resolved alias matching stripped name and parameter count. No filler on a miss. |
| Filler, Close, Optional | Resolve as above | Absent arguments request a definition for a generic slot. Present arguments expand aliases under enclosing plus local substitution or construct nested members with the reached enclosure. Rewrap only a successful result. |
| IsApplied, BoundConstraint, Bound | IsApplied(IMistType), BoundConstraint(ITypeSlot), Bound(IMistType, entities) | First abstract constraint in order, including constructed abstracts. Substitute only on a generic slot application. Otherwise absent. |
| Closing | Collect(IMemberType, IAbstractType, entities, bindings) | Supply only zero-arity slots in reach order. The adapter disposes the outer enumerator. The local substitution builder skips absent fillers. Applied uses the existing synthetic Self projection primitive. |

## Bridge lifetime

Under Construction, remove SlotResolution.ProgramModelSeed.cs when bootstrap uses
Mist directly. Remove TypeSlots.cs and SlotEntities.cs when the entity
classes, abstract enumeration, interner and substitution primitives are Mist-native.
ScopeResolver.cs unpacks the result and ScopeResolver.AssociatedTypes.cs keeps syntax, retry callbacks and argument recording
until scope resolution moves. No generic interface changes or alternate resolver.

## Cost and proof

Darwin arm64, Release net10.0 harness over Debug assemblies. After 5,000 warmups,
100,000 calls per case using GC.GetAllocatedBytesForCurrentThread, no interner.
The original direct nested hit costs 368 B, Close after one clone miss then a base
hit 744 B, missing filler on that graph 1,024 B, and first Through result for one
constraint with one slot 1,600 B. Each iteration checks the returned identity or miss.

The seed measures 248 B, 512 B, 456 B and 1,656 B respectively. Fusing the search
removes both chain iterators. The first slot costs 56 B more with a bounded root
list and a cursor. Later abstracts still complete on demand.

TypeSlotResolutionTests exercises the declaration decision at Tier 1 and the
substitution and traversal chains at Tier 2. TypeSlotThroughTypeParameterTests
covers same-name arities and single anchored errors. The same callers run on both
builds selected by the program-model target.
