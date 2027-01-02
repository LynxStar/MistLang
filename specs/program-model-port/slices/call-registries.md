# Slice: which generic calls and pack widths a program uses

MIST-4924, under [the requirements](../requirements.md) and [the design](../design.md). The rules are requirements 12 and
14 of [`specs/variadics`](../../variadics/requirements.md).

**Path.** It starts where a binder has settled a call, a method reference, an operator or a read of an extension property,
with the type arguments it was bound with. It decides whether that use is recorded, under which method and in which order,
how a trial's records join its parent's, and which widths one call stands for. It ends at the records a reader sees.

Inference, overload selection and choosing when a trial is accepted are not on it.

## Mapping

"Borrowed" has the meaning the design gives it.

| C# helper | Form | Mist contract | Ownership and lifetime | Identity and equality | Errors | Evaluation and allocation |
|---|---|---|---|---|---|---|
| `GenericCallRegistry` state | dictionary of lists, two lists | `class GenericCallLog` | One for each `BindingRecords`, so a trial has its own. Methods, argument lists and reads are borrowed | Methods by reference | None | One more object and a list of the groups, so the order does not depend on hashing |
| `Record(method, typeArguments)` | method | `void Record(IMethod method, IReadOnlyList<IMistType> typeArguments)` | Stores the argument list it is given | The same list object comes back. Equal calls stay separate, and open arguments stay open | A method without type parameters is a block call when its block declares some, and nothing otherwise | One group for a method's first call |
| `Record(read)` | method | `void RecordRead(IBlockPropertyRead read)` | Stores the read | By reference | Ignored when its block declares no type parameter | No new object |
| `All()` | iterator of tuples | `IReadOnlyList<GenericCallGroup> Calls`, with `Method` and `Arguments` on a group | Live views the log owns | Methods in the order first called, then each method's calls in order | Empty when nothing was recorded | Nothing is copied. The C# `All()` flattens the groups and stays lazy |
| `OfBlocks()`, `Reads()` | live lists | `IReadOnlyList<IMethod> BlockCalls`, `IReadOnlyList<IBlockPropertyRead> BlockReads` | Live views the log owns | In the order written, with duplicates | Empty | One `RecordedView` for each question |
| `Absorb(attempted)` | method | `void Absorb(GenericCallLog attempted)` | Shares what the trial recorded and leaves the trial unchanged | Argument lists keep their identity | None | Reads the groups in place, without `All()` |
| `VariadicUseRegistry` state | dictionary of sorted dictionaries | `class VariadicUseLog` | As above | Keyed by the source declaration, by reference | None | One more object and a list |
| `Record(method, typeArguments)` | method | `void Record(IMethod method, IReadOnlyList<IMistType> typeArguments)` | The log owns the widths it reads | One call gives one vector, with a width for each pack in declaration order | Nothing is recorded when a pack argument is not a bound pack, when one still holds a spread, or when the method has no pack | One list for each call |
| `Record(method, observed)` | method | `bool RecordWidths(IMethod method, IReadOnlyList<int> widths)` | Stores the vector it is given, and the first of two equal ones is kept | Vectors by value, through their text | False for a vector already there | One text for each call |
| `All()` | iterator of tuples | `IReadOnlyList<VariadicUseGroup> Uses`, with `Method` and `Widths` on a group | Live views the log owns | Methods in the order first used, then widths in the ordinal order of their text, so 10 comes before 2 | Empty | As `GenericCallLog.Calls` |
| `WidthsOf(method)` | collection | `IReadOnlyCollection<IReadOnlyList<int>> WidthsOf(IMethod method)` | A live view once the method is recorded | Asked through any closing of the declaration | Empty for an unknown method, and that answer is not live | No copy |
| `Absorb(attempted)` | method | `void Absorb(VariadicUseLog attempted)` | Shares the vectors | The declaration is found again, as for a recorded call | None | As above |

The path has no source `out` parameter, no record and no record copy. The miss of `Dictionary.TryGetValue` is a CLR call.
No iterator is materialized: both become the groups the log already holds.

A list changed while a reader walks it throws, as before.

The entities are C#, so the slice asks for what it cannot read:

| Contract | Members |
|---|---|
| `IGenericCallFacts` | `BlockOf(method)`: the extension block that declares a method, absent outside one |
| `IBlockPropertyRead` | `ReadBlock`: the block of the property read. `ExtensionPropertyAccessExpression` implements it, so the log holds the bound node itself |
| `IVariadicUseFacts` | `SourceOf(method)`, `IsPack(parameter)`, `ElementsOf(argument)` which is absent when no pack is bound, and `IsSpread(element)` |

They state facts. Every decision above is in `Source/Mist.ProgramModel/Model/GenericCallLog.mist` and `VariadicUseLog.mist`.

## A trial

`BindingRecords` stays C#. Each trial gets new logs, and an accepted one is absorbed once into its parent's. A rejected
trial is never absorbed, so nothing it recorded is seen. The logs are construction state: the binder writes them while it
binds, and no node of the finished model holds one.

## Cost

Measured on an Apple arm64 machine with .NET 10 and Debug assemblies, the best of five rounds after warm-up, with 200,000
iterations for a single operation and 5,000 to 10,000 for 100 of them.

| Operation | C# before | Seed twin | This contract, in Mist |
|---|---|---|---|
| New logs for a trial, both kinds | 29 ns, 288 B | 47 ns, 432 B | 49 ns, 432 B |
| A method's first call, with its log | 58 ns, 408 B | 74 ns, 568 B | 79 ns, 568 B |
| A block call, with its log | 32 ns, 240 B | 45 ns, 312 B | 50 ns, 312 B |
| A call without a pack, asked for widths | 17 ns, 32 B | 21 ns, 32 B | 24 ns, 32 B |
| A call with two packs at known widths | 95 ns, 144 B | 118 ns, 272 B | 247 ns, 512 B |
| Absorb 100 calls of 20 methods | 4,579 ns, 5,840 B | 3,697 ns, 7,792 B | 4,487 ns, 7,792 B |
| Absorb their 100 widths | 8,509 ns, 16,168 B | 11,471 ns, 18,512 B | 13,743 ns, 38,880 B |
| Read 100 calls | 1,502 ns, 136 B | 1,791 ns, 920 B | 1,815 ns, 920 B |

Mist joins the widths through a sequence of texts, which is the difference in the two rows that record widths. Only a call
of a method with a pack pays it. Reading pays for one enumerator for each method.

## The bridge

| File | Role | Removed when |
|---|---|---|
| `Model/GenericCallLog.ProgramModelSeed.cs`, `Model/VariadicUseLog.ProgramModelSeed.cs` | Seed twins for the default build | The default build starts from a Mist compiler |
| `Model/GenericCallRegistry.cs`, `Model/VariadicUseRegistry.cs` | Keep the signatures the binders and `BindingRecords` call, state the facts, and give back `Method` | The binders, the entities and the lifted types are Mist's |
| `Model/RecordedView.cs` | Reads a live list of contracts as a list of their entity class | The readers use the contracts |
| `IBlockPropertyRead` on `ExtensionPropertyAccessExpression` | Lets the log hold a bound node it cannot name | Bound expressions are Mist's |

## Proof

| Claim | Where |
|---|---|
| Grouping, order, argument identity, repeats, open calls, block calls and reads against others, live views, and a trial apart from its parent | `GenericCallRegistryTests`, Tier 1 |
| Zero widths, a width for each pack, calls that record nothing, correlation, ordinal order, one record for a declaration, live views, and a trial apart from its parent | `VariadicUseRegistryTests`, Tier 1 |
| The binders record what they settled, also from a kept trial | `BlockCallRecordingTests`, `StatedMethodPackBindingTests`, `VariadicMethodGroupBindingTests`, `VariadicResidualRefusalTests` and `BindingAttemptTests`, Tier 2 |
| The selected assembly holds the rules | `GenericCallRegistryTests` compares it with the one the build selected |
| Everything else is unchanged | The full suite on both builds |
