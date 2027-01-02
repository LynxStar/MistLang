# Written type arguments

[Port contract](../requirements.md) and [build design](../design.md). The rules are requirements 3 and 7 of
[`specs/generics-type-arguments`](../../generics-type-arguments/requirements.md), requirements 5 and 6 of
[`specs/runtime-dependent-values`](../../runtime-dependent-values/requirements.md), requirements 4 and 9 of
[`specs/variadics`](../../variadics/requirements.md) and
[`specs/generic-discipline-and-borrow-contracts`](../../generic-discipline-and-borrow-contracts/requirements.md).
This file holds the mapping for MIST-4972.

**Path.** It starts with a written argument list and, when the definition is known, its declared slots. It ends with one
resolved argument for each written one, in the order written. Resolving a name, reading a value, binding the pack and
judging the closing stay with their own services.

## Mapping

The path has no source `out` parameter, record or record copy. "Borrowed" means the helper stores no reference past the
call and never changes what it was given.

| C# helper | Mist contract | Ownership and lifetime | Identity and failure | Evaluation and allocation |
|---|---|---|---|---|
| `ResolveArguments`, and `ResolveTypeArguments` without a definition | `static List<IMistType> TypeArgumentResolution.Resolve(TypeArgumentListNode syntax, IReadOnlyList<ITypeParameter>? parameters, bool isArray, ITypeArgumentEntities entities)` | The caller owns the new list. Syntax and slots are borrowed | A value read for a dependent slot wins over the type of that name. A refinement replaces the argument it was made from. An argument without a slot is only resolved | Left to right, each to its end. One list of the written length; the list of nodes is gone |
| `ResolveTypeArguments` with a definition | `ResolveJudgingSpreads`, with the same parameters | As above | A spread outside the pack becomes the error type in its position only. The report is at the single type reference, or at the whole argument when it is no type reference | All arguments resolve before the first spread is judged. Without declared slots nothing is judged |
| The `switch` of `ResolveTypeArgument` | Private to `TypeArgumentResolution` | None | An unknown form is the internal error for a type reference node, at the argument, then the error type | One form test after another |
| The literal and pack cases, `LiftIntegerLiteral`, `ResolveBracketedPack` | `static IMistType? LiftedArguments.Lift(TypeArgumentNode written, ILiftedArgumentEntities entities)` | Pure, apart from interning | Absent for a written type. An integer up to `long.MaxValue` lifts signed and up to `ulong.MaxValue` unsigned; a negated one reaches `long.MinValue`. Past that, MIST0377 with the text as written | Pack elements left to right, then one lift. `Int128` is gone: the magnitude is a `ulong` |
| The type reference case | `static IMistType StorageArguments.ResolvePlain(...)` | None | In an ordinary slot, a qualified type or an optional of one is MIST0682 and the error type | Resolved, then prepared when projected |
| `ResolveStorageArgument` and its local `resolvePart` | `static IMistType StorageArguments.Resolve(QualifiedTypeArgumentTypeArgumentNode written, StoragePosition position, IStorageArgumentEntities entities)` | The list of alternatives goes to the interner | An ordinary slot refuses it unread. `owned` needs an owning referent, or MIST0685 at its own qualifier. Only a lone one in a projected slot keeps the `owned` mark | The first qualified alternative resolves before the plain ones written ahead of it, then the rest in order. The union lists them as written |
| `PrepareProjectionStorage` and its local `visit` | `static void ProjectionStorage.Prepare(IMistType argument, IProjectionStorage storage)` | One set for each call | By reference, so a cycle ends. Stops at an intrinsic type, and after completing a mutable class | The type, its base, then its stored types. The stored types stay lazy, so what completion adds is walked |

The early resolution of the first qualified alternative was a side effect of `Append(resolvePart(...))` in a LINQ chain.
It decides the order of two diagnostics in one list, so it is kept and tested.

`GetTypeArgumentArity` and `BuildArityName` stay in C#. They form the name a lookup asks for, which is the path of the
other `ScopeResolver` files.

### What the contracts do not say

`ScopeResolver.ArgumentEntities` implements all of them for one scope. Each member reads one fact or calls one existing
service. None decides.

| Member | Calls |
|---|---|
| `IsDependent`, `IsPack`, `IsProjected`, `IsUnbracketedPack` | `TypeParameter` |
| `SlotValue`, `Refinement` | `ScopeResolver.SlotValue`, `RefinementArgumentFor` |
| `Resolve`, `ResolveSingle` | `ScopeResolver.Resolve` in the scope |
| `OptionalInner`, `SpreadOperand` | `OptionalUnion.InnerType`, `SpreadType.Operand` |
| `IsSharedRelevant`, `IsOwned` | `ClassType.IsSharedRelevant`, `OwnedDeclarations.IsOwned` |
| `Qualify`, `Unite` | `TypeInterner` |
| `LiftSigned`, `LiftUnsigned`, `LiftBoolean`, `LiftCharacter`, `LiftPack` | `TypeInterner`, with the well-known type. `LiftCharacter` decodes first, and throws for a literal the lexer never gives |
| `CompletesStorage`, `CompleteStorage`, `StoredTypes` | `CompleteProjectionStorage`, `InstanceStorage.Of` |
| `RefuseBorrowed`, `RefuseOwned`, `RefuseRange`, `RefuseSpread`, `RefuseForm` | `ReportResolutionFailure` with MIST0682, MIST0685, MIST0377, MIST0421 and the internal error |

## Bridge lifetime

Paths are under `Source/Mist/ProgramModel/Construction/Resolution`.

| File | Role | Removed when |
|---|---|---|
| `TypeArgumentResolution`, `StorageArguments`, `LiftedArguments` and `ProjectionStorage`, each `.ProgramModelSeed.cs` | Twins for the default build. The selected build excludes them | The default build starts from a Mist compiler |
| `ScopeResolver.ArgumentEntities.cs` | Implements `ITypeArgumentEntities` | Type parameters, scopes, the resolver and the interner are Mist's |
| `ScopeResolver.TypeArguments.cs` | The entry points callers use, `LiftInt` and the arity names | The resolver is Mist's |

## Cost

Apple arm64, .NET 10, Debug compiler assemblies, one process for each build. Best of eight batches of 20,000 calls of
`ResolveTypeArguments` with a definition. Allocation is that of the calling thread. Most of each time is name lookup, and
times are indicative.

| List | C# before | This contract, in Mist | Seed build |
|---|---:|---:|---:|
| `<Plain, Owner>` | 2,155 ns, 2,096 B | 1,746 ns, 2,064 B | 1,972 ns, 2,064 B |
| `<Plain, 5>` | 1,520 ns, 1,779 B | 1,308 ns, 1,643 B | 1,359 ns, 1,747 B |
| `<Plain, 18446744073709551615>` | 1,425 ns, 1,360 B | 1,403 ns, 1,224 B | 1,394 ns, 1,328 B |
| `<borrowed Plain, 5>` for an array | 1,114 ns, 1,400 B | 1,220 ns, 1,224 B | 1,249 ns, 1,328 B |
| `<Plain \| borrowed Ro \| owned Owner, 5>` for an array | 2,791 ns, 3,968 B | 2,639 ns, 3,448 B | 2,697 ns, 3,552 B |
| `<owned Num>` for a projected slot | 1,428 ns, 2,552 B | 1,452 ns, 2,656 B | 1,458 ns, 2,656 B |
| `<[Plain, Owner], Plain>` | 2,509 ns, 3,440 B | 2,453 ns, 3,408 B | 2,606 ns, 3,408 B |

## Proof

| Claim | Where |
|---|---|
| Slots, order, missing slots, value precedence, refinement, position, spread refusal and its anchor | `TypeArgumentResolutionTests`, Tier 1, on recorded effects |
| Modes, positions, the owned mark, alternative order, and each refusal's anchor | `StorageArgumentsTests`, Tier 1 |
| Integer limits, literals, packs and the refused text | `LiftedArgumentsTests`, Tier 1 |
| Base before fields, the two stops, cycles and late fields | `ProjectionStorageTests`, Tier 1 |
| Storage at array, projected, optional and ordinary positions, diagnostic text, interned identity and completion through the adapter | `TypeArgumentStorageTests`, Tier 2, with the real resolver. It also passes on the C# before the port |
| The selected assembly decides, and the compiler holds no twin beside it | `TypeArgumentResolutionTests`, Tier 1 |
