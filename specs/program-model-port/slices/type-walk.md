# Type traversal and parameter occurrences (MIST-4897)

## Contract before implementation

The slice owns `TypeParts` walk control and `TypeParameterOccurrences` queries. It uses the same
`IMistType` objects as binding, identity and inference. The existing `TypeParts` signatures and
shape helpers remain callable. Shape extraction and reconstruction stay with the C# model and interner.

| Source form | Mist signature / representation | Ownership and equality | Failures and evaluation | Allocation |
|---|---|---|---|---|
| `Sequence` record struct | Explicit readonly C# `TypeParts.Sequence(role, items)` boundary; Mist reads `TypeWalkShape.Items` and `Role` | Borrowed entity list, reference comparison; no consumer compares the structs | No failure; same order | No materialized iterator |
| `Child` record struct | Explicit readonly C# `TypeParts.Child(role, type)` boundary; Mist reads `TypeWalkShape.Child` and `ChildRole` | Borrowed entity | No failure | No list |
| `Construction` / `Signature` value tuples | Existing signatures; adapter projects one sequence and one optional child | Borrowed entities, including enclosing construction | Arguments before owner; inputs before result | One transient shape per expanded nonleaf |
| Local `Walk` value tuple | `TypeGraphWalk.Any`, `Visit`, `Rewrite`, with private `TypeWalkState` | State owns a path-local reference set; result is the original entity unless replaced/rebuilt | Preorder; match stops all descent; replacement stops descent into that vertex; aliases are searchable but never rewritten | One state and set per walk; list copied only on first changed child |
| `In` / `Collect` | `ParameterOccurrenceQuery.In(type, adapter)`, `Collect(type, into, adapter)` | Reference set of borrowed parameter entities; pack elements normalize to their pack | Bare declarations include own and enclosing parameters; constructed types follow actual arguments | Set for `In`; caller set for `Collect` |
| `Mentions` | `ParameterOccurrenceQuery.Mentions(type, parameter, adapter)` | Identity, including normalized pack roots | Stops at first matching occurrence or declaration parameter | Walk state and expansion cost below; no occurrence set |
| `BearsUnknown` / `BearsCapture` | `ParameterOccurrenceQuery.BearsUnknown(type, adapter)`, `BearsCapture(type, adapter, sought)` | Capture is an opaque borrowed CLR object | Unknown skips dependent slots and lifted domains; capture follows packs but skips lifted domains; predicate short circuits | Walk state and expansion cost below |

Every walk, queries included, allocates one `TypeWalkShape` per expanded nonleaf. The Mist enum
comparison `shape.Role == TypeWalkRole.Arguments` also emits `object.Equals`, which boxes two
values for each child of a followed list, and two more when the list holds type arguments. In a
Debug build, one walk of a 63-node tuple tree allocates 4,976 bytes, against 456 for the C# walk it
replaces. No difference in time was measurable above noise.

Two role rules have reasons outside the walk:

- `BearsUnknown` skips dependent arguments because an array's unknown length is a value of known
  domain, not the top type. Following it would put every array field under the storage ban.
- `Rewrite` leaves an alias alone because the alias owns its declaration identity. A use may search
  through the alias to its target, but cannot change what the declaration names.

There are no source `out` parameters or iterator methods on this path. No iterator is materialized,
so no materialized-iteration benchmark applies. Existing immutable pack arrays are boxed
as lists at the projection boundary just as the original `Sequence` boxes them. No whole graph is copied.

The adapter supplies `IEqualityComparer<IMistType>` so Mist need not convert the CLR comparer
through generic variance. It is the CLR reference comparer, not model equality. `Rebuild` receives
a nonoptional child: when the original shape has none, the walk supplies the original node and the
adapter ignores that argument. A constructed shape without an enclosing type still rebuilds without
one. This keeps optional CLR argument conversion outside the Mist decisions.

`TypeWalkShape` is an explicit class, not a record; it is never compared for value equality. Its lists
and child are borrowed for one recursive frame. Argument dependence is read from the declaration by
ordinal. Role selection, cycle detection, traversal order, copy-on-change and occurrence decisions
belong to Mist. The adapter exposes facts, never recursively walks a graph or chooses a query result.

## Mist entry points

```mist
public static bool Any(IMistType node, TypeWalkRole parts, ITypeWalkAdapter adapter, Func<IMistType, bool> matches)
public static void Visit(IMistType node, TypeWalkRole parts, ITypeWalkAdapter adapter, Action<IMistType> visit)
public static IMistType Rewrite(IMistType node, TypeWalkRole parts, ITypeWalkAdapter adapter, Func<IMistType, IMistType> replace)
public static HashSet<IMistType> In(IMistType node, ITypeWalkAdapter adapter)
public static void Collect(IMistType node, Action<IMistType> into, ITypeWalkAdapter adapter)
public static bool Mentions(IMistType node, IMistType parameter, ITypeWalkAdapter adapter)
public static bool BearsUnknown(IMistType node, ITypeWalkAdapter adapter)
public static bool BearsCapture(IMistType node, ITypeWalkAdapter adapter, Func<object, bool> sought)
```

`Collect` passes each occurrence to an insertion action; the compatible C# facade inserts directly
into the caller's typed set. Its `In` allocates one typed set and uses that same path. The opaque
capture never becomes a second entity: the facade casts it back to the original `SlotCapture`.
The facade's `TypePart` mask keeps its existing numeric contract; a Tier 1 test pins its correspondence
with the slice's `TypeWalkRole`. Explicit shape structs replace record syntax; no caller needs their
record-generated equality, copies or deconstruction.

## Temporary boundaries

| File | Responsibility | Removal condition |
|---|---|---|
| `Contracts/Types/TypeWalkContracts.cs` | Shape and adapter contract below both builds | Internal model types become directly available to the Mist slice |
| `Construction/Binding/TypeWalkAdapter.cs` | CLR shape projection, parameter/capture facts, interner reconstruction | Model and interner move to Mist |
| `Construction/Binding/TypeParts.cs` | Compatible shape helpers and narrow entry points | Consumers move to Mist |
| `Construction/Binding/TypeParameterOccurrences.cs` | Typed CLR parameter/capture entry points | Those model entities move to Mist |
| `Construction/Binding/TypeGraphWalk.ProgramModelSeed.cs`, `ParameterOccurrenceQuery.ProgramModelSeed.cs` | Default-build twins | Bootstrap makes Mist the default |

Both targets use the same adapter. The selected build excludes the two seed twins and loads their
implementations from `MistProgramModel`. Dedicated tests assert assembly provenance and exercise
that implementation through the production entry points. Existing Tier 4 integration and invalid-name
checks and the full suite compare source anchors, diagnostics and emitted behavior on both builds.

## Verification ownership

`TypeGraphWalkDecisionTests` uses direct entities and a stub projection at Tier 1 to pin role
masks, partial argument selection, ordering, path-local cycles, match/replacement exits,
alias rules and first-change copying. One theory states, for every role, whether each occurrence
query follows it. It also checks assembly selection and absence of a
core fallback. `TypeWalkProjectionTests` exercises the real adapter and interner at Tier 2,
including unchanged roots, reordered declaration storage, pack values, refinement anchors
and enum parameter ownership. The existing `TypePartsTests`,
`WrappedTypeParameterOccurrenceTests` and `UnknownViewDecisionTests` remain unchanged.
No shared fixture, central registration, sample or baseline changes are needed.
