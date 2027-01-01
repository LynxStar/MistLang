# Plain C# for storage and members

MIST-4637 compares the MIST-4636 head `d4d5574f8` with `171da12d3` on
`spike/staged-emitter`. The delivery commit adds this report only.
The emitted program keeps all 47 [audit properties](old-tests.md), with
the [closed-copy interpretation](metadata.md) for P29, P40 and P41.

| Measurement | Before | After |
| --- | ---: | ---: |
| `Unsafe.AsRef` writes in AllFeaturesV2 | 18 in 15 files | 0 |
| Same writes across the 191 projects in [programs](../programs) | 5 in 4 files | 0 |
| AllFeaturesV2 members | 6,603 | 6,117 |
| Of those, explicit interface implementations | 304 | 104 |
| Existing AllFeaturesV2 C# files changed by one unrelated type | 420 of 1,343 | 0 of 1,343 |

## Where the decisions live

The stages below belong to the [staged emitter](../STAGES.md). Compiler
analysis, the standard emitter and its tests, Storm and the parser are unchanged.

### Storage construction

**Fixed** · Stage 5 [StorageConstructor](../../../../Source/Mist/Backends/CSharpTranspiler/Emitter/Storage/StorageConstructor.cs)
owns the construction signature. Defaults, copying conversions, deep copies
and struct ancestor conversions share it. Stage 3 evaluates the source
fields and conversions in order and hands over the ordered field names
and values. Stage 5 reuses one constructor per ordered selection, routing
inherited fields to their declaring class. A leading `System.ValueTuple`
tag, repeated if necessary to avoid an occupied arity, keeps these internal
constructors separate from declared ones. Readonly packed decoding uses
the same signature builder once its physical bytes are known.

Stage 7 `TreeBuilder.StorageMethod` writes only the owner's fields and
passes the rest to `base`. Ordinary constructors keep instance initialization
once per chain. The storage constructor skips user initialization.
A shallow polymorphic clone calls `MemberwiseClone` directly. It has no
follow-up writes. The independent mutable default path can still bypass
a user constructor, as in P36.

In `ProofArithmetic.MessageError(string message)`, before and after

```csharp
System.Runtime.CompilerServices.Unsafe.AsRef(in this.__storage_Message) = message;
```

```csharp
this.__storage_Message = message;
```

Seven of the 18 writes were in constructors. The other eleven were
copy setters. For example, the old `NewtypeClones.Subtitle` conversion
and the write in its target's setter were

```csharp
Caption t1 = ((Caption)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(Caption)));
string t2 = value.__copy_text;
t1.__copy_text = t2;
```

```csharp
System.Runtime.CompilerServices.Unsafe.AsRef(in this.text) = value;
```

The conversion now reads its own field, and `Caption` initializes its own
readonly storage. A getter remains where the opposite conversion needs
access to a private field in another type.

```csharp
return new Caption(default(System.ValueTuple), value.text);
```

```csharp
internal Caption(System.ValueTuple arg0, string arg1)
{
    this.text = arg1;
}
```

The five other writes were in `ConversionsStorage` (Label and Caption),
`InheritedState` (Parent) and `SuppliedOperator` (two in DivisionError).
The final scan found no `Unsafe.AsRef` in any of the 3,709 emitted C# files.

### One declaration and its C# members

**Fixed** · Stage 5 [MemberSurface](../../../../Source/Mist/Backends/CSharpTranspiler/Emitter/Storage/MemberSurface.cs)
binds member forms and decides implicit implementation. It uses the legal
shapes from `AccessorLayout` and `OperatorLayout`. Calls and declarations
consume the same signatures. A getter and setter can belong to one
property or indexer. Two generated readers can share one method when
they read the same field under the same name and result type. A legal
unambiguous operator or conversion is called directly. A public instance
member fills a matching interface slot only if the emitted name, signature,
passing modes, ref result, pack shape and required accessors agree.

In `MessageError`, the three members below become just the middle line.
The examples collapse whitespace.

```csharp
internal string Message__85 { get { return this.__storage_Message; } }
public string Message { get { return this.__storage_Message; } }
string Standard.IError.Message { get { return this.Message__85; } }
```

In `DefaultKeyword.Reading`, `return this.Value__204;` and
`this.Set_Value__205(value);` disappear along with the two helpers.
The resulting property preserves the setter's side effect.

```csharp
public int Value
{
    readonly get { return this.__storage_Value; }
    set
    {
        Log.Trail = (Log.Trail + "V");
        this.__storage_Value = value;
    }
}
```

Roslyn syntax counts include each direct non-type member of every type,
including nested owners and enum entries. An accessor is part of its
property. The same rule was applied to both sets of 1,343 files.

| Kind | Before | After |
| --- | ---: | ---: |
| Fields | 1,636 | 1,636 |
| Constructors | 783 | 840 |
| Methods | 3,439 | 3,018 |
| Properties | 451 | 329 |
| Enum entries | 91 | 91 |
| Conversions | 126 | 126 |
| Operators | 44 | 44 |
| Indexers | 33 | 33 |

All 104 remaining explicit members fall into these groups.

| Count | Why a separate implementation remains |
| ---: | --- |
| 50 | Ten iterator pairs. Two `GetEnumerator` return types and boxed `Current` differ from the concrete members. `Reset` and `Dispose` supply missing operations. `MoveNext` and typed `Current` implement their slots directly. |
| 20 | Generic views in AllFeaturesV2 (3), GenericSelfReceivers (1), UnknownReadonlySemantics (10) and UnknownType (6) expose fields as interface properties or change a concrete result to `object`. |
| 14 | Mappings in AbstractTypes (3), GenericAbstractMembers (10) and NewtypeClones (1) select differently named targets, such as `ITag.Tag()` calling `Text()`. |
| 13 | ExplicitClosingImplementations keeps qualified targets nonpublic. Two `Pair.Size()` slots return 17 and 5000. |
| 5 | RuntimeDependentValues selects different bodies behind identical C# signatures, including three meanings of `InheritedMeter.Measure(int)`. |
| 1 | StructuredConcurrency adapts a task to the synchronous `IReader.Read()` result. |
| 1 | VariadicSpecialization unpacks the interface tuple to call a differently shaped `Apply`. |

A private-field transfer getter and the internal storage constructor
serve opposite directions of access. Qualified setters, custom init
bodies required outside construction and retained arguments can require a
separate call target. For example, `DropSemantics.Rack` drops its key in
the indexer but leaves it live in `GetItem` and `Set_Item`. Operators
without a legal C# spelling or with ambiguous endpoints also need a
named target. In `RuntimeDependentValues.OperatorChoice` the operator
returns `30 + right.Size()` and `op_Addition__1` returns
`40 + right.Size()`. A secondary text scan found no repeated method
signature and body after removing numeric name suffixes. This scan
supplements the binding checks and cannot establish semantic equivalence.

### Names within one owner

**Fixed** · Stage 5 [MemberNames](../../../../Source/Mist/Backends/CSharpTranspiler/Emitter/Storage/MemberNames.cs)
replaces the program counter and separate overload renaming pass.
It reserves names within one emitted owner, considers declared members
before generated ones and keeps the stem for legal overloads. Collisions
take the first available local suffix. The exchange carrier gets its own
allocation. Closed type naming and shortest binding references retain
their existing owners.

`RuntimeDependentValues.SlotSource_Of_Runtime_Int32` emitted
`public int Read_N__812()` and `public int Read_N__813()`. Now the two
contracts use one `public int Read_N()`. For the distinct `Pair` bodies
the local names are `Size` and `Size__1`. Standalone `MessageError`
had `Message__11` where composition had `Message__85`. Its complete
standalone and composed files now compare byte for byte.

For each CLI I built a scratch copy of AllFeaturesV2 twice with the
same references, inserting this one declaration before `Program` on
the second build.

```mist
public class Unrelated { public int Number = 37; public int Size { get; set; } }
```

The unmodified copies matched their respective sample C# files.
Both experiments added only `AllFeaturesV2.Unrelated.g.cs` and removed
nothing. Comparing bytes by common filename gave 420 changes before
and zero after. This isolates the unrelated declaration. Arbitrary
composition can also change which members are reached or which calls wait.

## State and boundaries

No mutable field was added. Stage 3 builds the field list locally and
publishes it once on `Construct.StorageFields`. Constructor selection,
reader matching and suffix allocation have method-local builders.
The stage 9 printer uses its existing per-method name map to bind setter
inputs to index parameters and C# `value`. No new writer crosses stages.

The three overlaps above are fixed. The [existing division of responsibilities](homes.md)
still applies. In particular, stage 7 expands the additional CLR iterator
contracts, while `MemberSurface.Implicit` decides if the declared slot
already has an implementation. No other duplicated decision was found
in the changed paths.

The two STAGES searches returned only `using Mist.ProgramAnalysis.Content;`
outside Facts and no forbidden imports or thread-static uses. Reflection
over 36,148 declared fields in Mist.Core found ambient fields only in
the old Lowering (139), Emitter (162) and excluded generated parser (9).
The `AsyncLocal` name in `TreeBuilder.Contexts` describes output for
the compiled program. Of 19,423 fields in ProgramAnalysis, ProgramModel
and Staged, all 2,867 writable statics were compiler-generated delegate
caches. Source review found no new static store or mutation of shared
state. Reflection alone cannot detect mutations behind readonly references.

## Fresh audit of the 38 projects

All 38 [probe projects](old-tests/) exited 0, including seven host
runs. WindowsLocale was built with `--platform windows` on macOS.
I checked the generated declarations and project files, then compiled
a scratch C# consumer against the emitted sources for P16, P29, P39,
P40, P41 and P44. It passed all six checks. OpenGeneric alone emits
no unused type. A separate copy with a use of `Host<string>.Item<int>`
exercised both arguments. The three qualified results below apply to
reached copies. They make no claim about an open CLR definition.

| Property | Result | Probe and observation |
| --- | --- | --- |
| P01 | Held | Modifiers emits internal Hidden and Bare, public Closed. |
| P02 | Held | Modifiers nests private Priv and Unmarked, internal Mid, protected Prot and public Pub in Outer. |
| P03 | Held | Modifiers has `public sealed class Closed` and `public struct Frozen`. |
| P04 | Held | StructAccess has `internal readonly int Read()`. Modifiers keeps Secret private and Guard protected. |
| P05 | Held | Storage has `readonly struct FixedStruct`. StackOnly has `readonly ref struct FrozenCursor`. |
| P06 | Held | Storage keeps Amount readonly in FixedClass and FixedStruct and writable in Writable. |
| P07 | Held | Storage.Writable has `public readonly int Read()`. |
| P08 | Held | StackOnly emits `public ref struct Cursor`. Modifiers.Frozen remains an ordinary struct. |
| P09 | Held | Storage.Meter keeps Raw a field, Number an auto-property, Count static and Computed backed by code. Setters.Size has a private setter. |
| P10 | Held | Setters.Limit and Rate both use `init`. |
| P11 | Held | Attributes keeps Serializable, field and property Range, and method Obsolete. AttributeTargets preserves the slot, constructor and a single sum marker on the operator. NativeExtension decorates Twice. |
| P12 | Held | Attributes retains `[System.Diagnostics.CodeAnalysis.NotNullAttribute()] string name`. |
| P13 | Held | AttributeConstants has `[MarkAttribute(typeof(string), new int[] { 2, 3 })]`. Attributes retains `ErrorMessage = "out of range"`. |
| P14 | Held | NativeSlotGetter overrides Message. Slots keeps `public int ToString(int repeat)` an overload. |
| P15 | Held | Override retains `protected sealed override void InsertItem(int index, int item)`. |
| P16 | Held | NativeSlot has one public `ToString(string? format, System.IFormatProvider? provider)`. Both null arguments work through IFormattable. |
| P17 | Held | Nullability emits nullable Name, `string? Read(string? fallback)`, nonnullable Label and `System.Nullable<int> Count`. |
| P18 | Held | References retains ref Place, ref readonly Read, ref Value, in ReadInput and ref Change. |
| P19 | Held | Indexers has `public int this[int index]` with getter and setter. |
| P20 | Held | InteropNames retains field Item and `IndexerName("_Item")` on the bracket indexer. |
| P21 | Held | Enums.Code is a long enum with `Ok = 200L` and `Missing = 404L`. |
| P22 | Held | Packed.Packet has explicit size 1, pack 1 and offset 0. ValueLayout.Record remains an ordinary struct. |
| P23 | Held | Packed.Packet implements `IEquatable<Packet>` with typed Equals and overridden object Equals and GetHashCode. |
| P24 | Held | Operators emits `Amount operator +(Amount left, Amount right)` and `explicit operator int(Amount value)`. |
| P25 | Held | Newtypes emits readonly struct Meters and struct Coordinate. NewtypeClass emits class Receipt. |
| P26 | Held | Startup selects Startup.Second. StartupLibrary specifies Library with no StartupObject. |
| P27 | Held | Storage emits `namespace Storage;` and `public class Meter`. |
| P28 | Held | Callable emits `public static int Sum(params int[] values)`. |
| P29 | Held for copies | OpenGeneric selects the reference argument string when used. Stampable.Cell_Of_Int32 with int Current passed a C# unmanaged constraint. |
| P30 | Held | Callable.Later retains `async System.Threading.Tasks.Task<int>` and Named remains synchronous. |
| P31 | Held | WindowsLocale emits a module initializer calling `PosixLocale.Apply();`. |
| P32 | Held | Callable.Named has parameter factor and Newtypes.Coordinate has constructor parameter x. |
| P33 | Held | StoredList.Make returns `System.Collections.Generic.List<int>`. |
| P34 | Held | NativeExtension emits `public static int Twice(this int self)` on static Int32Extensions_Program_0. |
| P35 | Held | Slots.Parent implements IMeasure through public Measure() and Value. Child inherits the implementation. |
| P36 | Held | DefaultConstructor.Settings has only `public Settings(int input)`. |
| P37 | Held | Storage and ReferencedStorage emit byte-identical Meter files including `public int Number { get; set; }`. |
| P38 | Held | Newtypes.Coordinate exposes readonly Shift(int delta). NewtypeClass.Receipt has a public constructor and getter-only Cost. |
| P39 | Held | NewtypeClass emits `NotNullIfNotNull("value")` on both nullable conversions. Null and non-null round trips passed. |
| P40 | Held for copies | Generics nests its Text item. The extra OpenGeneric use produced a nested Int32 item with string Outer and int Inner. The consumer checked its declaring type and values. |
| P41 | Held for copies | GenericAttribute.Tagged carries `[MarkerAttribute_Of_Int32()]`. The consumer resolved that exact attribute type. |
| P42 | Held | StructAncestor.Leaf exposes `public static implicit operator Root(Leaf value)`. |
| P43 | Held | Enums.Quality marks `public Quality(string value)` with JsonConstructor. |
| P44 | Held | IteratorSurface supplies both GetEnumerator interfaces, boxed Current, Reset and Dispose. MoveNext and typed Current bind directly. Both enumerations yielded one item. |
| P45 | Held | CloneSurface emits `public virtual Point Clone()` and `public override Mark Clone()`. |
| P46 | Held | FlagsLayout.Access has Flags, byte storage and `Both = 5`. |
| P47 | Held | FlagsLayout.Channels is a readonly struct with explicit size 3 and all four bitwise operators. |

## Verification

I used .NET SDK 10.0.113 and background priority on macOS. I compared
the starting CLI and changed CLI at the same working and output paths
for every tracked `mist.toml`, selecting staged for nested invocations
too. There were 359 runs, 33 builds and one library test command per CLI.

| Scope | Exit 0 | Exit 1 | Exit 7 | Exit 134 |
| --- | ---: | ---: | ---: | ---: |
| 125 samples | 121 | 4 | 0 | 0 |
| 191 programs | 187 | 2 | 1 | 1 |
| 39 facts programs | 22 | 17 | 0 | 0 |
| 38 audit projects | 38 | 0 | 0 | 0 |

All 393 statuses matched. Every run and build matched stdout and stderr
byte for byte, including the four missing entry points, 17 fact refusals,
PackedComparison (MIST0732), SuppliedQueryBlock (MIST0736), ChosenExit
and ConstructorThatThrows. The `Testing` library passed all five tests
both times. Its runner alone printed different times for restore
(97 vs 120 ms) and duration (7 vs 11 ms). All 370 project files matched.
Of 3,709 C# files, 1,302 changed, with no additions or removals.

Both `--pipeline standard` and `--pipeline staged` runs of AllFeaturesV2
exited 0 with empty stderr and the exact 112,314 bytes (3,863 lines) of
`samples/__baselines__/AllFeaturesV2.out`. The only body callback in
`StagedProgram.Build` calls `BodyCheck.Lower`. The AllFeaturesV2 census
recorded 3,477 of 3,477 bodies and 12,920 of 12,920 statements lowered,
zero refused, rejected or crashed and no check findings.

Five independent builds matched every filename and SHA-256 for 1,343 C#
files and the project file. The SHA-256 of the sorted manifest (hex
digest, two spaces, filename, LF) was
`f1c432dbfdcd77ac73c6adb3eb9a0ef967810b029c1f1757a03cc86c5628b5be`.

The six new cases construct their inputs by hand. None compiles a program.

| Stage and tier | Case |
| --- | --- |
| Storage, Tier 1 | `StorageConstructorTests.StorageArgumentsStayOrderedAfterTheTagsThatSeparateDeclaredConstructors` |
| Storage, Tier 2 | `DeclarationShapeTests.AStoredPublicGetterBindsBothTheDirectReadAndTheInterfaceSlot` |
| Storage, Tier 2 | `DeclarationShapeTests.OnlyReadersOfTheSameStoredValueShareAnImplementation` |
| Storage, Tier 2 | `DeclarationShapeTests.AnOperatorNeedsANamedTargetOnlyWhenBothEndpointsSupplyTheSameConversion` |
| Storage, Tier 2 | `DeclarationShapeTests.AClosingKeepsItsNameUnlessTheSameOwnerEmitsACollidingSignature` |
| Tree, Tier 2 | `StorageConstructorTests.CopyDelegatesInheritedValuesAndAssignsItsOwnReadonlyBackingField` |

`dotnet build Mist.slnx` finished with zero errors and warnings.
`dotnet format Mist.slnx --verify-no-changes` exited 0 with no diagnostics.
The full `dotnet test Mist.slnx` run through `tools/test-ledger/run.sh`
passed all 39,905 tests, with zero failed or skipped and an empty
`failures.txt` in `TestResults/ledger/20261227-185535-3-UmTLj4`.
