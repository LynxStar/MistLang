# Slice: what a bound body reads and writes in storage

The [requirements](../requirements.md) and the [design](../design.md) govern this slice. Its task is MIST-5016. The
behavior is unknown-type Requirements 9 and 10 and the unknown-readonly-semantics spec.

**Path.** It starts at each node `BodyWalker` yields for one bound body. It covers which nodes touch storage, whether an
accessor target is also read, what an assignment stores through, the receiver that closes an accessor, and the choice
between an edge to the accessor and the conservative answer from what is passed. Its effects go to the
[propagation](storage-writes.md). Calls, constructions, defaults, operators and enumerations are routed here and read by
the routines of `StorageEffects`, which are not in it.

The implementation is `StorageCollection.mist` (nodes) and `StorageAccesses.mist` (accessors) in
`Source/Mist.ProgramModel/Construction/Binding/StorageWrites/`.

## Mapping

"Borrowed" has the meaning the design gives it. The path has no `out` parameter, no iterator of its own and no record
copy. `StorageEdge` is a record struct that C# builds once per edge and never copies with a change.

| C# helper | Mist contract | Ownership and lifetime | Identity and equality | Failure | Evaluation and allocation |
|---|---|---|---|---|---|
| `Collect(root, owner, into)` | `StorageCollection.Visit(object node)`, called once per node in walker order | One collection per body. It owns its two sets and borrows nodes | `written` and `alsoRead` compare by `IStorageNodes.ValueIdentity`, the CLR reference comparer | A node of no kind here does nothing | The walker stays lazy and is the only traversal. The collection, its routines adapter and two sets per body |
| `Reads(access, written, alsoRead)` | `Reads(IFailureValue)` | The collection's sets | By reference, so an equal access elsewhere is still read | None | No allocation. A target is visited after its assignment, so it is known by then |
| `Write(target, value, into)` | `Write(IFailureValue target, IMistType stored)` | Borrowed | None | A local or an unresolved member stores nothing | A spread target is written through its operand. The spread, not the operand, is the written occurrence |
| `Accessor(property, side, receiver, path, foreign, into)` | `Accessor(IProperty, bool isStore, IConstructedType? receiver, IReadOnlyList<IConstructedType> path, IReadOnlyList<IMistType> foreign, IStorageEffect)` | Borrowed | The edge holds the same property | No declaring type: the passed types are mentioned | One closing per edge. The object initializer of a construction calls it too |
| `Member(indexer, side, receiver, foreign, into)` | `Member(IIndexer, bool isStore, IMistType receiver, IReadOnlyList<IMistType> foreign, IStorageEffect)` | Borrowed | The edge holds the same indexer | No declaring type, or a receiver that does not reach it: index arguments in order, then the stored value | One list of passed types per indexer access, as before |
| `ExtensionAccessor(property, side, receiver, foreign, into)` and `extensionProperties` | `ExtensionAccessor(IProperty, bool isStore, IMistType receiver, IReadOnlyList<IMistType> foreign, IStorageEffect)` | `StorageAccesses` owns the lookup for the life of its `StorageEffects` | Keyed by `PropertyIdentity`, the CLR reference comparer. The last block to list a property wins | No block or no closing: the receiver first, then the stored value | The lookup is built on the first extension access and only once |
| `BlockClosing(block, receiver)` | `IClosingSubstitution? BlockClosing(IExtensionBlock, IMistType)` | The closing is the edge's | None | Absent when the receiver is unresolved or does not unify | A block without parameters takes the shared empty closing and is never unified |
| `ReceiverTypeOf(callee)`, `ReceiverConstructed(access)` | `IMistType? ReceiverType(IFailureValue)`, `IConstructedType? ReceiverConstructed(IFailureValue)` | Borrowed, except a narrowed union, which the interner owns | The type a static receiver names, not the type of the expression that names it | Absent for anything but a member access | A conditional access reads the nonvoid portion. `Call` uses the first too |
| `Direct(type, into)`, `Foreign(types, into)` | `IStorageEffect.Mention(IMistType)`, `StorageAccesses.Foreign(types, effect)` | The effect owns its set | Parameters by reference | None | Every type in order. The set drops repeats; edges keep theirs |

`StorageAccess` is a flag enum inside `Mist.Core`, so the slice takes `isStore` as the propagation does. A compound
assignment stores its target's type first and then reads its operator with the target's type and the value's type. A conversion is read with
its operand's type and its target type, which is not always the type of the expression.

## Bridges

| Bridge | Why | It goes when |
|---|---|---|
| `StorageAccesses.ProgramModelSeed.cs`, `StorageCollection.ProgramModelSeed.cs` | The default build has no Mist compiler to start from | The default build starts from Mist |
| `StorageNodes` | States the kind and the parts of a bound node and decides nothing | Bound expressions and statements are Mist's |
| `StorageClosings` | Applies the C# substitutions, ancestry, unification and interner, and lists the model's blocks | Those are Mist's |
| `StorageEffect` as `IStorageEffect` | Keeps the sets of `TypeParameter` and the edges the summaries read | The collected effect is Mist's |
| `StorageEffects.Routines` | Hands a node to the C# routine that reads it, with the body's owner and effect | Those routines are Mist's |
| `StorageEffects.Accessor`, `ReceiverTypeOf`, `Direct`, `Foreign` | The same routines call the slice by their old names | Those routines are Mist's |

Neither build has a C# fallback: both call the same contract, and only the assembly that answers differs.

## Cost

Measured on an Apple arm64 machine with .NET 10 and Debug assemblies: one collection of a block that holds the named
expression, walker included, with the best time of 12 alternating passes of 10,000 collections after warm-up.

| Body | C# before | Seed twin | This contract, in Mist |
|---|---|---|---|
| A local | 663 ns, 768 B | 735 ns, 872 B | 984 ns, 872 B |
| A store to a backing slot | 1,094 ns, 1,536 B | 1,225 ns, 1,640 B | 1,139 ns, 1,640 B |
| A property read | 853 ns, 1,344 B | 947 ns, 1,584 B | 969 ns, 1,584 B |
| A property store | 698 ns, 1,520 B | 842 ns, 1,760 B | 906 ns, 1,808 B |
| An indexer store | 810 ns, 1,736 B | 871 ns, 1,736 B | 927 ns, 1,784 B |
| An extension property read | 399 ns, 920 B | 462 ns, 1,024 B | 489 ns, 1,024 B |
| A compound assignment with an operator | 745 ns, 1,768 B | 862 ns, 1,872 B | 898 ns, 1,936 B |

The "before" column was measured beside the seed twin. The fixed part is 104 B per body, the collection and its routines
adapter. Bodies are collected once per program, and only after a receiver closed with `unknown` asks.

## Proof

| Claim | Where |
|---|---|
| Receiver selection, non-member refusal, static named types and conditional narrowing, with stubbed node facts and closings | `StorageAccessDecisionTests`, Tier 1 |
| Target reads, direct stores, foreign types in order, closed receivers, operator operands and routing through the collection, accesses and node adapters | `StorageCollectionTests`, Tier 2 |
| The extension lookup is lazy, built once, and keeps the last block | `StorageCollectionTests`, Tier 2 |
| The adapters, the closings and the remaining routines together | `StorageEffectsDecisionTests`, `StorageWriteSummaryTests` and `StaticGenericReceiverStorageEffectsTests`, Tier 2 |
| A writer is hidden on a receiver closed with `unknown` | `UnknownViewFilteringTests` |
| The collector comes from the selected assembly on each build | `StorageWriteTargetTests`, Tier 4 |
| Everything else is unchanged | The full suite on both builds |
