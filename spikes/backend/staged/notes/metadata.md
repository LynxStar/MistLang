# Metadata on the staged emitter

MIST-4635 compares the staged CLI at `727d66321` (the [shape](shape.md)
delivery) with `bb4f470ec`. All 38 [audit](old-tests.md) projects build.
All 47 properties hold on those probes under the owner's closed-copy
rule. P29, P40 and P41 below distinguish what a .NET caller can observe
from what would require an open CLR definition.

Each probe name refers to [old-tests](old-tests/). Quotes omit indentation.
Adjacent quotes can come from separate lines. The earlier audit predates
several changes, so both columns come from fresh builds. Stages refer to
[the staged emitter](../STAGES.md). The 16 new tests under
`Test/Mist.Tests/Backend/Staged` use hand-built inputs. Three are Tier 1
and thirteen are Tier 2. Assembly checks below are separate manual probes.

## Attribute targets

| Property and probe | Before | After |
| --- | --- | --- |
| P11 Attributes | bare `public int Field;` | `[System.ComponentModel.DataAnnotations.RangeAttribute(0, 100)]` on `public int Field;` |
| P11 Attributes | `public int Score { get; set; }` with the same range | unchanged |
| P11 AttributeTargets | `[System.ObsoleteAttribute("sum")]` on `public static int operator +(Quantity left, Quantity right)` | unchanged, one occurrence |
| P11 AttributeTargets | `[System.ObsoleteAttribute("constructor")]` on `public Quantity(int value)` and `[System.ObsoleteAttribute("slot")]` on `public int Read();` | unchanged |
| P11 NativeExtension | `[System.ObsoleteAttribute("marker")]` on `public static int Twice(this int self)` | unchanged |
| P11 ValueLayout | `public struct Record` without attributes | unchanged |
| P12 Attributes | `public int ReadLabel(string name)` | `public int ReadLabel([System.Diagnostics.CodeAnalysis.NotNullAttribute()] string name)` |
| P41 GenericAttribute | `public class MarkerAttribute_Of_Int32 : System.Attribute` and `[MarkerAttribute_Of_Int32()]` on `public class Tagged` | unchanged |

Stage 2 `CloseDeclarations.ReachAttributes` reaches the attribute's own
members and argument types, including types referenced by literals and
arrays. A parameter can be the only reason a constructor is needed.
Stage 5 projects declared attributes through `CsAttribute`, including
enum and indexer declarations. Stage 7 places them on the exposed member.
This includes fields with static backing and packed components. Operator
helpers and explicit forwarding implementations do not repeat them.
`TreeBuilder.ParameterAttributes` accounts for generated receivers.
The printer pairs each written parameter with its own attributes when
expanding the physical list.

* P11 · Stage 7, Tier 2, `Tree/AttributeTargetTests` ·
  `AFieldUsesTheAttributeOfItsOwnClosing` and
  `OnlyTheOperatorCarriesTheWrittenMetadata`.
* P12 · Stage 7, Tier 1, same class ·
  `AGeneratedReceiverPrecedesTheWrittenParameterTargets`.
* P41 · Stages 5 and 7, Tier 2 ·
  `Storage/ClosedMetadataTests.TwoAttributeArgumentsSelectDistinctClosedDeclarations`
  and the field test above. Identity means that the decorated declaration
  names the exact reached attribute copy. There is no open
  `MarkerAttribute<>` for reflection to recover. A second probe used
  `Mark<int>(1)` on a field and `Mark<string>(2)` on a method. A C#
  consumer retrieved 1 and 2 through distinct `MarkAttribute_Of_Int32`
  and `MarkAttribute_Of_String` types.

## Nullability

| Property and probe | Before | After |
| --- | --- | --- |
| P16 NativeSlot | `public string ToString(string format, System.IFormatProvider provider)` | `public string ToString(string? format, System.IFormatProvider? provider)` |
| P16 NativeSlot | `string System.IFormattable.ToString(string arg0, System.IFormatProvider arg1)` | `string System.IFormattable.ToString(string? arg0, System.IFormatProvider? arg1)` |
| P17 Nullability | `public string Name { get; set; }` | `public string? Name { get; set; }` |
| P17 Nullability | `public string Read(string fallback)` | `public string? Read(string? fallback)` |
| P17 Nullability | `public System.Nullable<int> Count;` and `public string Label` | unchanged |
| P39 NewtypeClass | `public static implicit operator Bill(Receipt value)` | `public static implicit operator Bill?(Receipt? value)` |
| P39 NewtypeClass | `public static explicit operator Receipt(Bill value)` | `public static explicit operator Receipt?(Bill? value)` |
| P39 NewtypeClass | no return attribute | `[return: System.Diagnostics.CodeAnalysis.NotNullIfNotNull("value")]` on both |

* P16 · `ProgramFacts` carries the overridden declaration along with
  the filler. Stage 5 `SignatureNullability` uses those pairs and bound
  native slots to widen reference inputs. A same-named overload alone
  gives no such evidence. Tier 2 ·
  `Storage/DeclarationShapeTests.OnlyReferenceInputsOfBoundNativeSlotsAreWidened`.
* P17 · Stage 5 `OptionalStorage.Signature` annotates reference storage.
  `Representation` applies it recursively to signature types, preserving
  runtime identity for calls and overload selection. Tier 1 ·
  `Storage/OptionalStorageTests.OnlyOptionalReferencesNeedAnAnnotationOnTheirStorageType`.
  A separate probe produced `public string?[]? Items;` and
  `public System.Collections.Generic.List<string?>? Echo(System.Collections.Generic.List<string?>? items)`.
  The consumer verified nested element annotations with `NullabilityInfoContext`.
* P39 · Stage 5 `OperatorLayout` describes the nullable surface of
  synthesized class copies. Stage 7 `TreeBuilder.Surface` binds the return
  attribute to the allocated input name and protects the nonnullable
  helper. For example, `return ((value is not null) ? NewtypeClass.Receipt.op_Implicit_Bill__2(value) : default(Bill));`.
  Tier 2 · `Storage/DeclarationShapeTests.AReferenceCloneConversionHasANullableSurfaceAndANonnullableCopyBody`
  and `Tree/AttributeTargetTests.TheReturnContractNamesTheInputThatGuardsTheCopy`.
  Both directions returned null for a null input. A non-null copy kept cost 19.

## Packed values

| Property and probe | Before | After |
| --- | --- | --- |
| P22 Packed | `[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Explicit, Size = 1)]` | `[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Explicit, Size = 1, Pack = 1)]` |
| P22 Packed | `[System.Runtime.InteropServices.FieldOffset(0)]` on `private byte __packed0_0;` | unchanged |
| P22 ValueLayout | `public struct Record` with `public byte Tag;` and `public int Number;` | unchanged, ordinary layout |
| P23 Packed | `public struct Packet` | `public struct Packet : System.IEquatable<Packet>` |
| P23 Packed | no typed slot | `public bool Equals(Packet other)` |
| P23 Packed | `public override bool Equals(object other)` | `public override bool Equals(object? other)` |
| P23 Packed | `public override int GetHashCode()` | unchanged |

Stage 5 `TypeLayout` supplies the existing packed region size to
`PackedValueLayout`. Whole packed values require one-byte packing.
An embedded group does not impose that contract on its owner.
Stage 2 keeps written equality and hash methods reachable. Stage 5
reserves compatible overrides and chooses the missing signatures.
A competing overload can coexist with an explicit interface slot.
Stage 7 `TreeBuilder.PackedEquality` uses the same logical leaves for
generated equality and hashing. Boxed equality checks the type before
dispatch. A written implementation owns its slot. Readonly packed
initialization uses the existing `Initialize` path.

Tier 2 · `Storage/PackedLayoutTests` ·
`OnlyWholeRegionsFixSizeAndAlignmentAndSupplyEquality` (P22 and P23),
`AnOverloadRequiresAnExplicitSlotAndAnExistingConformanceKeepsItsOwnSlot`
and `OnlyAnInstanceObjectSignatureOccupiesTheGeneratedOverride` (P23).

For `Kind = 5` and `More = true` the consumer read byte 37. Both managed
and marshalled sizes were one. Setting skipped bits with mask `0x18`
preserved typed equality, boxed equality, hash and set membership.
Separate probes checked a three-byte readonly packet, written equality
and hash, and a same-parameter overload alongside the interface slot.

## Windows startup

P31 · After Stage 9, `Driver/StagedEmission` supplies
`StagedLocale.Add` with the output kind and target. Only a Windows
executable receives the embedded POSIX locale implementation and a
module initializer. Tier 1 · `LocaleSourceTests.OnlyWindowsExecutablesInitializeTheLocale`.

| Probe | Before | After |
| --- | --- | --- |
| WindowsLocale, `--platform windows` | `public static void Main()` without initialization | same entry point plus `[global::System.Runtime.CompilerServices.ModuleInitializer]` on `internal static void Initialize()` calling `PosixLocale.Apply();` in `__Locale.g.cs` |

The Windows target compiled on macOS. This checks startup metadata and
the call in the module initializer. It does not exercise a Windows host.

## Constraints and nested copies

P29 and P40 · A declaration without a use selects zero copies.
A concrete copy exposes the admitted argument types in its fields and
signatures. A nested copy also belongs to the correct constructed
parent. There are no CLR type parameters on which to attach a
`where` clause, and a CLR caller cannot supply a different argument
to that copy. Constraint checking remains upstream. Stage 5
`Representation.SharedDefinition` excludes constrained types from
the optimization that shares empty declarations. The unconstrained
`Box<T0>` control remains shared because `Generics` prints its CLR name
``Box`1``.

| Property and probe | Before | After |
| --- | --- | --- |
| P29, P40 OpenGeneric | `<OutputType>Library</OutputType>`, no C# declarations | same |
| P29 Stampable | `public struct Cell_Of_Int32` with `public int Current;` | same, accepted by an unmanaged-constrained C# method |
| P40 Generics | `public class Nest_Of_Generics_Text__Item` inside `public class Nest_Of_Generics_Text` with `public Text Value;` | same |
| P40 OpenGeneric with a use | `MIST0736: The staged pipeline cannot emit representation of OpenGeneric.Host<>.Item<>.U.` | `public class Host_Of_String__Item_Of_Int32` inside `public class Host_Of_String` with `public string Outer;` and `public int Inner;` |

To distinguish an empty library from a successful substitution, I added
this use to a scratch copy of OpenGeneric and built it with each CLI.

```mist
public class Use
{
    public static Host<string>.Item<int> Make() { return new Host<string>.Item<int>("test", 4); }
}
```

The constructor now reads
`public Host_Of_String__Item_Of_Int32(string outer, int inner)`.
The C# consumer verified its declaring type and both values.
Stage 2 reaches the constructed family and substitutes each level.
Stage 3 uses `TypeClasses.Unconstructed` to recognize a nested placeholder
with no arguments of its own so that lowering can recover the full
construction. Stage 5 `ClosingNames` keeps each distinct leaf under
its closed parent.

All four tests are Tier 2.

* P29 and P40 · Stage 2 · `Declarations/ClosedMetadataTests.OnlyTheReachedCopySubstitutesBothConstrainedOwnersAndInnerArguments`.
* P29 · Stage 5 · `Storage/ClosedMetadataTests.AnEmptyConstrainedTypeCannotExposeAnUnconstrainedClrDefinition`.
* P40 · Stage 3 · `Steps/ConstructionTests.ANestedConstructorReferencesOnlyItsFullyClosedType`.
* P40 · Stage 5 · `Storage/ClosedMetadataTests.EachInnerCopyBelongsToItsConstructedOuter`.

## All 47 checks

For controls outside this assignment the quoted lines hold both before
and after. [Shape](shape.md) records the prior stage decisions, tests
and limitations. The [audit](old-tests.md) identifies the original
guards for the retained controls. The eleven assigned properties have
their comparisons and test names above.

| ID | Result | Probe and observed evidence |
| --- | --- | --- |
| P01 | Held | Modifiers · `internal class Hidden`, `internal class Bare`, `public sealed class Closed` |
| P02 | Held | Modifiers · `private class Priv`, `protected class Prot`, `public class Pub` inside `public class Outer` |
| P03 | Held | Modifiers · `public sealed class Closed`, `public struct Frozen` |
| P04 | Held | StructAccess · `internal readonly int Read()`. Modifiers · `private int Secret;`, `protected int Guard()` |
| P05 | Held | Storage · `public readonly struct FixedStruct`. StackOnly · `public readonly ref struct FrozenCursor` |
| P06 | Held | Storage · `public readonly int Amount;` versus `public int Amount;` |
| P07 | Held | Storage · `public readonly int Read()` |
| P08 | Held | StackOnly · `public ref struct Cursor`. Modifiers · `public struct Frozen` |
| P09 | Held | Storage · `public int Raw;`, `public int Number { get; set; }`. Setters · `private set` on `Size` |
| P10 | Held | Setters · `init` on `public int Limit` and `public int Rate` |
| P11 | Held | Attributes, AttributeTargets, NativeExtension, ValueLayout · field range and one sum attribute on the operator |
| P12 | Held | Attributes · `[System.Diagnostics.CodeAnalysis.NotNullAttribute()] string name` |
| P13 | Held | AttributeConstants · `[MarkAttribute(typeof(string), new int[] { 2, 3 })]`. Attributes · `[System.ComponentModel.DataAnnotations.RangeAttribute(0, 100, ErrorMessage = "out of range")]` |
| P14 | Held | NativeSlotGetter · `public override string Message`. Slots · `public int ToString(int repeat)` |
| P15 | Held | Override · `protected sealed override void InsertItem(int index, int item)` |
| P16 | Held | NativeSlot · both parameters nullable on the implementation and interface forwarder |
| P17 | Held | Nullability · `public string? Read(string? fallback)`, `public System.Nullable<int> Count;` |
| P18 | Held | References · `public ref int Place()`, `public ref readonly int Read()`, `public int ReadInput(in int input)`, `public void Change(ref int input)` |
| P19 | Held | Indexers · `public int this[int index]` with `get` and `set` |
| P20 | Held | InteropNames · `public int Item;` alongside `[global::System.Runtime.CompilerServices.IndexerName("_Item")]` on `public int this[int key]` |
| P21 | Held | Enums · `public enum Code : long`, `Ok = 200L,`, `Missing = 404L,` |
| P22 | Held | Packed · explicit size 1 and pack 1. ValueLayout · ordinary `public struct Record` |
| P23 | Held | Packed · `public struct Packet : System.IEquatable<Packet>` with typed and boxed equality |
| P24 | Held | Operators · `public static Amount operator +(Amount left, Amount right)`, `public static explicit operator int(Amount value)` |
| P25 | Held | Newtypes · `public readonly struct Meters`, `public struct Coordinate`. NewtypeClass · `public class Receipt` |
| P26 | Held | Startup · `<StartupObject>Startup.Second</StartupObject>`. StartupLibrary · `<OutputType>Library</OutputType>` without a startup object |
| P27 | Held | Storage · `namespace Storage;`, `public class Meter` |
| P28 | Held | Callable · `public static int Sum(params int[] values)` |
| P29 | Held for copies | OpenGeneric, Stampable · only admitted arguments on reached types, unmanaged integer cell |
| P30 | Held | Callable · `public static async System.Threading.Tasks.Task<int> Later(int value)`, `public int Named(int factor)` |
| P31 | Held | WindowsLocale · module initializer invokes `PosixLocale.Apply();` |
| P32 | Held | Callable · `public int Named(int factor)`. Newtypes · `public Coordinate(int x)` |
| P33 | Held | StoredList · `public static System.Collections.Generic.List<int> Make()` |
| P34 | Held | NativeExtension · `public static int Twice(this int self)` on `public static class Int32Extensions_Program_0` |
| P35 | Held | Slots · `public interface IMeasure`, `public int Measure();`, `public int Value { get; }`, `public class Parent : IMeasure` |
| P36 | Held | DefaultConstructor · only `public Settings(int input)` |
| P37 | Held | Storage and ReferencedStorage · `public int Number { get; set; }` separately and in the composed build |
| P38 | Held | Newtypes · `public readonly int Shift(int delta)` on Coordinate. NewtypeClass · `public Receipt(int cost)` and getter-only `public int Cost` |
| P39 | Held | NewtypeClass · both conversions carry the return-input relationship |
| P40 | Held for copies | OpenGeneric with a use and Generics · nested copies keep enclosing and inner arguments |
| P41 | Held for copies | GenericAttribute · `[MarkerAttribute_Of_Int32()]` names the reached declaration |
| P42 | Held | StructAncestor · `public static implicit operator Root(Leaf value)` |
| P43 | Held | Enums · `[System.Text.Json.Serialization.JsonConstructor]` on `public Quality(string value)` |
| P44 | Held | IteratorSurface · `System.Collections.Generic.IEnumerator<int> System.Collections.Generic.IEnumerable<int>.GetEnumerator()`, `System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator()`, `void System.Collections.IEnumerator.Reset()`, `void System.IDisposable.Dispose()` |
| P45 | Held | CloneSurface · `public virtual Point Clone()` and `public override Mark Clone()` |
| P46 | Held | FlagsLayout · `[System.Flags]`, `public enum Access : byte`, `Both = 5,` |
| P47 | Held | FlagsLayout · `[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Explicit, Size = 3)]` on `public readonly struct Channels` with bitwise operators |

## Ownership and state

* **Fixed** · The test for an open declaration in lowering and in the
  type classification now shares `TypeClasses.Unconstructed`.
* **Fixed** · `CsAttribute.Project` translates attribute lists for the
  different targets. Stage 7 chooses placement. Stage 9 prints the chosen
  target and resolves parameter names from the same locals as the body.
* **Fixed** · `OptionalStorage` supplies the signature view of a payload.
  `CsType.RuntimeType` removes the annotation for identity comparisons.
  Both signature and body projections use the same function storage decision.
* **Fixed** · `PackedValueLayout` owns packing and equality signatures.
  The tree consumes that plan and builds both equality and hash operations
  from the same leaves. The layout takes its size from the packed region.
* **Listed** · The two emitters each have a Windows startup composition
  point. They share the embedded `Mist.Runtime.PosixLocale.cs` implementation.
  The staged driver has no dependency on the old lowering or emitter folders.
  The old backend, its tests, the parser submodule and analysis rules are
  unchanged.

No mutable fields were added, so there are no new field writers to list.
The records carry init-only values and immutable collections. Lookup and
construction buffers belong to one operation. The new static type names
are immutable. Reflection over 36,036 fields in `Mist.Core.dll` found
thread-specific storage only in the excluded old lowering (139), old
emitter (162) and Storm-generated parser (9). Of 19,311 fields in the
model, analysis and staged namespaces, all 2,822 writable statics were
compiler-generated delegate caches. The staged static collections are
immutable. The only analysis import outside staged facts was
`Mist.ProgramAnalysis.Content`.

## Verification

I used .NET SDK 10.0.113 on macOS at background priority. I ran each
tracked project manifest with `--pipeline staged` at the same output
paths with each CLI, building libraries and the Windows target, running
executables and selecting staged for the nested C# bridge invocation.
The audit includes seven host runs. The supplied wait fixture was built
for the probes that reference it. The library sample uses `mist test`.

| Scope | Starting CLI and final CLI |
| --- | --- |
| 38 audit projects | 38 successes |
| 125 samples | 121 successes, four missing-entry diagnostics |
| 218 other staged projects | 199 successes, 18 exits of 1 and one exit of 134 |

All exit statuses, program stdout, stderr and diagnostics matched byte
for byte. The `Testing` runner's restore time changed from 112 ms to
115 ms. All five tests passed in both runs. The four missing entries
belong to `ClrRefReadonly`, `Tuples`, `TypeAliases` and `TypeUnions`.
`ConstructorThatThrows` produced the deliberate unhandled exception.

The captured output directories contain 358 identical project files.
Of 3,670 final C# files, 225 existing files changed and two were added.
The differences cover attribute targets and reach, nullable signatures
and conversion guards, packed layout and equality, and Windows startup.
The additions are `Attributes.ParamTagAttribute.g.cs` in the composed sample
and `__Locale.g.cs` in WindowsLocale. Only Attributes, NativeSlot,
NewtypeClass, Nullability, Packed and WindowsLocale changed in the audit.
Six extra scratch builds covered nested copies, distinct attribute types,
annotated enum and conversion targets, nested optionals, readonly packed
storage and written equality. The .NET consumer passed 17 checks.

Both explicit `--pipeline standard` and `--pipeline staged` runs of
`AllFeaturesV2` exited 0 with empty stderr and matched all 112,314 bytes
(3,863 lines) of `samples/__baselines__/AllFeaturesV2.out`.
`StagedProgram.Build` still routes every lowered body through
`BodyCheck.Lower`. The census accepted 3,474 bodies and 12,917 statements
with zero refusals, rejections or crashes. Five clean staged builds
produced the same 1,343 C# files and project file. The SHA-256 digest
of the sorted relative-path to file-hash map was
`56f5d9d9f3792fc35709d4a533fd218122aca5757af2037dc0fb6b8d2af8662b`
on all five builds.

`dotnet build Mist.slnx` finished with zero warnings and zero errors.
`dotnet format Mist.slnx --verify-no-changes` exited 0 without diagnostics.
The full `dotnet test Mist.slnx` run with
`DOTNET_USE_POLLING_FILE_WATCHER=1` passed 39,875 cases, comprising
38,561 Mist, 333 CLI, 935 generator and 46 Storm integration tests.
`TestResults/ledger/20261227-180231-5-jYQW72` records exit 0 and an
empty failure log. The test and CLI copies of `Mist.Core.dll` had
identical SHA-256 hashes.
