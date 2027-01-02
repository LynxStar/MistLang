# Inherited member lookup

Class inheritance requirement 4 and struct inheritance requirement 3 require lookup to reach
ancestor declarations, hide inherited private members and leave missing names unresolved.
Both qualified Find and scope Gather use the same walk. Projection checks accessibility,
CandidateSet resolves depth conflicts and MethodGroups merges signatures. Those consumers,
base construction, syntax anchors and reporting remain unchanged.

## Mapping before port

There are no source out parameters or yield methods. The filtered abstract edge enumeration
is the only traversal iterator. The method projection's Append stays in the consumer.

| Source | Mist signature | Lifetime, identity and failure | Evaluation and storage |
|---|---|---|---|
| Gather scheduling | `void MemberTraversal.Gather(IMistType root, bool members, bool instances, IMemberTraversalAdapter adapter)` | One synchronous lookup borrows the receiver and callbacks. No matches leave the candidate set untouched. | FIFO from depth zero. Project names and state only on first visit. Skip owed declarations for type-only requests. |
| Reach record struct and ancestor copy | `readonly struct MemberReach(IMistType node, int depth, IReadOnlyList<IConstructedType> path, IReadOnlyList<IMistType> ancestors, bool first)`, `MemberReach WithAncestor(MemberReach reach, IMistType ancestor)` | Queue-local value, never compared. Entities retain identity. Only construction paths can escape into answers. | Share existing paths and append by copy. Ancestor extension only for abstracts during closing tracking. |
| LookupRequest with visibility | `void AddMethods(IMistType type, int depth, IReadOnlyList<IConstructedType> path, bool instanceOnly)` | Adapter owns the request value for one call. No mutation of sibling requests or diagnostics. | Named instance-only copy for repeated non-parameter visits. Parameter roots keep the requested visibility. |
| EnqueueBases and Where | `void EnqueueBases(MemberReach reach)`, `bool Searches(IMemberType node, IMistType? definition)` | Borrow live ordered edges. Absent runtime, resolved or forwarded bases add nothing. Ambient concrete types skip ambient interface definitions. | After projection, read enum runtime base, concrete or unresolved base, abstracts, nominal constraints and forwarded source in order. Stream each edge immediately, with no filtered list. |
| Enqueue | `void Enqueue(IMistType edge, MemberReach reach)`, `void Schedule(IMistType edge, IMistType definition, MemberReach reach)` | Ignore non-model edges and definitions. Seen by reference at enqueue. Abstract ancestors stop recursive expansion. For tracked constructed abstracts reject a prior context match only when slot comparison does not distinguish it. | Track closings only for concrete instance searches and parameter roots. Substitute along the incoming path before extending it. Each accepted construction copies the path once. |

The adapter supplies the entity definition or absence, the identity comparer, the lazy
declaration flag, enum and pending base providers, construction path storage, substitution
and the two existing comparison predicates. Its empty path and extensions have the same
concrete element type so projections and substitution can borrow the path without recopying.
No traversal state is retained by the finished model.

## Cost and removal

A warmed Release harness over the Debug compiler on .NET 10 arm64 measures current-thread
allocation over 100,000 missing instance lookups after 10,000 warmups. Before the port a
class with zero or four direct abstract bases costs 816 or 2,032 bytes per lookup respectively.
With the seed twin the same cases cost 768 and 1,384 bytes.
There is no added edge materialization. Construction and ancestor copies are bounded by path depth.

* `Model/Scopes/MemberTraversal.ProgramModelSeed.cs` leaves when the default compiler bootstraps from Mist.
* `Contracts/IMemberTraversalAdapter.cs` and `Model/Scopes/MemberTraversalAdapter.cs` leave when Mist
  owns the concrete entities, request, substitution, slot comparisons and candidate projections.
* The ordinary `Model/Scopes/TypeMemberLookup.cs` retains Find, Gather and Searches for existing
  callers. Its forwarding methods can disappear when those callers use the Mist walk directly.

## Proof

MemberTraversalTests checks the assembly and ambient interface decision at Tier 1.
Tier 2 records call order, depth, visibility and paths across duplicate and cyclic bases,
then exercises runtime enum lookup, CLR interface exclusion and deferred declarations.
The existing reach, slot, scope and target tests cover forwarded sources, constraints,
closed signatures, name resolution, diagnostics and emitted field access.
