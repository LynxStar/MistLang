# Declaration shape on the staged emitter

MIST-4634 uses the [audit](old-tests.md) from `spike/staged-test-audit` unchanged.
The left column of each comparison below comes from a fresh staged build at
`f6804bd0d`, after MIST-4632. That matters for `Meter.Number`, `Options.Size`
and `Receipt.Cost`, which had already become properties. The names in the
older audit also predate the current naming pass. Each probe name below
identifies `old-tests/<name>/Program.mist`. I ran executable probes and built
libraries with `--pipeline staged`. Backticks quote emitted lines with
indentation removed. Separate quotes can come from different lines.

## Decisions and tests

Stage numbers here are emitter stages. The tests live under
`Test/Mist.Tests/Backend/Staged`. All inputs are hand built. The Tier 2
tests in `Storage/DeclarationShapeTests` run the storage decision on closed
declarations. The Tier 1 tests call a single decision.

### P02 · Nested type identity and access

Stage 2 reaches the enclosing type, including the enclosing construction.
Stage 5 attaches the owner to the name in `ClosingNames` and chooses the
nested declaration's visibility in `DeclarationAccess`. Stage 9 prints the
family in its outer file with one import scope. A specialized child keeps
its closed leaf spelling because `Generics` prints the result of `Type.Name`.
The enclosing type is a closed copy too.

| Probe | Before | After |
| --- | --- | --- |
| Modifiers | `internal class Outer__Priv` | `private class Priv` inside `public class Outer` |
| Modifiers | `internal class Outer__Prot` | `protected class Prot` inside `Outer` |
| Modifiers | `public class Outer__Pub` | `public class Pub` inside `Outer` |
| Generics | top-level `public class Nest_Of_Generics_Text__Item` | `public class Nest_Of_Generics_Text__Item` inside `public class Nest_Of_Generics_Text` |

Tier 2 · `APrivateNestedDeclarationBelongsToItsClosedOwner`.

### P04 · Effective member access

Stage 5 `DeclarationAccess` applies the struct rule to fields and methods,
limits signatures to the visibility of their types, and accounts for
cross-type calls and copies. A generated internal transfer property can
copy private storage without exposing the original field.

| Probe | Before | After |
| --- | --- | --- |
| StructAccess | `internal int Number;` and `protected int Read()` | `internal int Number;` and `internal readonly int Read()` |
| Modifiers | `private int Secret;` and `protected int Guard()` | `private int Secret;` and `protected int Guard()` |

Roslyn previously rejected `StructAccess` with
`MIST0003: 'StructSurface.Read()': new protected member declared in struct`.
It now builds. A CLR struct cannot have a derived struct that inherits
protected members. Mist uses assembly access for those members.

Tier 2 · `ProtectedStructMembersAndRestrictedSignaturesStayAssemblyLocal`.

### P05 and P07 · Readonly types and receivers

Stage 5 `TypeLayout.ReadonlyType` covers readonly storage, stack-only
types and intrinsic copies. `SignatureModifiers.ReadonlyReceiver` asks the
existing readonly inference through `ProgramFacts` for eligible instance
members. A getter beside a writable setter carries the modifier on `get`.
A capture of a readonly receiver needs no write-back.

| Probe | Before | After |
| --- | --- | --- |
| Storage | `public struct FixedStruct` | `public readonly struct FixedStruct` |
| StackOnly | `public ref struct FrozenCursor` | `public readonly ref struct FrozenCursor` |
| Newtypes | `public struct Meters` | `public readonly struct Meters` |
| Storage | `public int Read()` | `public readonly int Read()` |

Tier 1 · `Storage/SignatureModifierTests.AStackOnlyStructCanAlsoBeReadonly`
and `OnlyAnInstanceOnMutableStructStorageNeedsTheReadonlyPromise`.

### P09, P10 and P38 · Stored and computed properties, initialization and copies

Stage 5 `AccessorLayout` chooses the visible member, backing name,
accessor visibility, initialization and signatures for the source type
and nominal copies alike. Stage 2 includes the other accessor when only
one is called and a body is needed. `TypeLayout` combines both abstract slot bindings into one
forwarder. Stage 7 uses the same decision for stored properties, custom
bodies and explicit implementations. Internal storage and helper methods
serve already-bound Mist calls and transfers. They do not create a public
setter. The separate field in `Storage` stays a field.

| Probe | Before | After |
| --- | --- | --- |
| Storage | `public int Raw;` and `public int Number { get; set; }` | `public int Raw;` and `public int Number { get; set; }` |
| Storage | `public static int Count;` | `public static int Count { get; set; }` |
| Storage | `public void Set_Computed__1(int value)` | `public int Computed` with `get` and `set` |
| Attributes | `public int Rating { get; set; }` | `public int Rating { get; set; }` |
| Setters | `public int Size { get; internal set; }` | `public int Size` with `get` and `private set` |
| Setters | `public int Limit { get; set; }` | `public int Limit` with `get` and `init` |
| Setters | `public int Rate { get; set; }` | `public int Rate` with `get` and `init` |
| NewtypeClass | `public Receipt(int cost)` and `public int Cost { get; internal set; }` | `public Receipt(int cost)` and `public int Cost` with only `get` |
| Newtypes | `public Coordinate(int x)` and `public int Shift(int delta)` | `public Coordinate(int x)` and `public readonly int Shift(int delta)` |

Tier 2 · `ACopiedPropertyKeepsItsPrivateInitializationContractSeparateFromStorage`
and `AnAbstractPropertyHasOneImplementationForBothAccessors`.
The separate `programs/PropertyContract` probe emits
`public int Value { get; set; }` on `Reading` and one `int Reading.Value`
on `Gauge`.

There are two constraints on storage.

* A readonly field cannot be assigned in an ordinary C# helper. For
  initialization and checked transfers that use such storage,
  `TreeBuilder.Initialize` emits `Unsafe.AsRef(in ...)`. This relies on the
  Mist check that the write is an initialization or a transfer into fresh
  storage. The public property still has its declared initialization limit.
* A runtime-keyed static property cannot become one parameterless CLR
  property on the shared type. In `samples/RuntimeDependentValues/ClosingOperations.mist`,
  `PerClosing<Ring<15>>.Hits` and `PerClosing<Ring<16>>.Hits` share the
  emitted class but print `generic static storage: 5, 6`. Removing the key
  merges the counters. Those statics keep `ForClosing(int Capacity)` storage.

### P15 · Final overrides

Stage 7 `TreeBuilder.SealedOverride` requires both an override and a sealed
fill. In `Override`, `protected override void InsertItem(int index, int item)`
becomes `protected sealed override void InsertItem(int index, int item)`.

Tier 1 · `Tree/OverrideModifierTests.OnlyASealedFillClosesTheSlot`.

### P19 and P20 · Indexers and metadata collisions

Stage 5 `AccessorLayout` chooses the bracket signature and a common
metadata name outside the member names on the type. Stage 7 forwards to
the selected bodies. The original `Item` field keeps its name.

| Probe | Before | After |
| --- | --- | --- |
| Indexers | `public int GetItem__1(int index)` and `public void Set_Item__2(int index, int value)` | `public int this[int index]` with `get` and `set` |
| InteropNames | `public int Item;` and `public int GetItem__1(int key)` | `public int Item;`, `[global::System.Runtime.CompilerServices.IndexerName("_Item")]` and `public int this[int key]` |

Tier 2 · `AnIndexerKeepsBracketAccessWhenItsMetadataNameIsTaken`.

The [ref indexer](../facts/programs/ArgumentIndexerRef/Program.mist)
increments its caller's key and prints `2` twice. Trying
`public int this[ref int key]` produced
`MIST0003: ref and out are not valid in this context` from Roslyn. A
by-value indexer would leave the caller's key at 1. This shape keeps
`public int GetItem__1(ref int key)`.

### P24 · Operator and conversion binding

Stage 5 `OperatorLayout` checks the closed endpoints, operand types,
required partners and collisions. Stage 7 emits a public operator that
calls the internal implementation. Mist calls keep the selected target,
so adding the C# overload cannot change their overload resolution.

| Probe | Before | After |
| --- | --- | --- |
| Operators | `public static Amount op_Addition__1(Amount left, Amount right)` | `public static Amount operator +(Amount left, Amount right)` |
| Operators | `public static int op_Explicit_Int32__2(Amount value)` | `public static explicit operator int(Amount value)` |
| Newtypes | `public static int op_Implicit_Int32__1(Meters value)` | `public static implicit operator int(Meters value)` |
| Newtypes | `public static Meters op_Explicit_Meters__2(int value)` | `public static explicit operator Meters(int value)` |

Tier 2 · `OperatorSignaturesRequireTheClosedOwnerAsAnOperandOrConversionEndpoint`.

An ordinary method remains necessary when there is no legal C# operator
signature. For example, compiling `public static S operator &&(S a,S b) => a;`
and the corresponding `||` on `struct S` gave
`CS1020: Overloadable binary operator expected` for each. Supplying a
different bitwise or comparison operation would invent a member and
semantics. Erased overloads with identical CLR parameters also cannot
both occupy one operator slot. Additional .NET 10 compiler checks gave
CS0557 for duplicate conversions, CS0216 for an unpaired `<`, CS0552
for conversion to an interface, CS0563 for a binary operator without an
operand of its containing type and CS0631 for a ref parameter.

### P28 and P34 · Collections and extensions

Stage 5 `SignatureModifiers.Collection` checks the flattened final
parameter against the closed parameter list. `Representation.Choose`
retains the extension name and makes the carrier public when the
signature is public. Stage 9 prints the parameter modifier on the
corresponding by-value parameter.

| Probe | Before | After |
| --- | --- | --- |
| Callable | `public static int Sum(int[] values)` | `public static int Sum(params int[] values)` |
| NativeExtension | `internal static class Int32Extensions_Program_0` | `public static class Int32Extensions_Program_0` |
| NativeExtension | `public static int Twice__1(int self)` | `public static int Twice(this int self)` |

Tier 1 · `Storage/SignatureModifierTests.AFlattenedCollectionMustStillBeTheLastPhysicalParameter`.
Tier 2 · `APublicExtensionExposesBothItsCarrierAndItsDeclaredName`.

### P45 · Demanded clone slots

Stage 2 closes the reached descendants of a demanded clone. Stage 3
retains the selected method on the flat clone step, which keeps its
original operand ordering and body checks. Stage 5 `TypeLayout` and
`CloneSlot` choose the virtual root and covariant override. The internal
copy remains the implementation of each typed member.

| Probe | Before | After |
| --- | --- | --- |
| CloneSurface, Point | `internal Point Copy__1()` | `public virtual Point Clone()` |
| CloneSurface, Mark | `public class Mark : Point` with no clone | `public override Mark Clone()` |
| CloneSurface, Use | `return point.Copy__1();` | `return point.Clone();` |

Tier 2 · `AReachedCloneOverridesTheNearestDemandedBaseSlot`.

## Independent C# checks

I compiled a separate .NET 10 consumer against the probe assemblies. It
observed nested private and family access, assembly access on the struct
method, readonly metadata on both kinds of struct and the instance method,
the field/property distinction, a private setter and a final override.
Both indexers worked with brackets (5 and 6). Addition and conversion
returned 7, the `Meters` round trip returned 8, `Calls.Sum(1,2,3)` returned
3 and `5.Twice()` returned 10. The consumer received the expected CS0618
from the probe's explicit `Obsolete("marker")`. The copied receipt returned
12. Calling through `Point` and directly through `Mark` preserved tags 13
and 14.

Object initialization of `Limit` and `Rate` succeeded. A separate compile
of post-construction writes produced CS0200 for `Size` and CS8852 for
both `Limit` and `Rate`. These are manual acceptance probes. The 12 new
runnable tests comprise four Tier 1 and eight Tier 2 cases with no compiler
or process dependency.

## Ownership and state

* **Fixed** · Field and method visibility were decided separately in
  `TreeBuilder`. `DeclarationAccess` now owns both, including its immutable
  summaries of calls and storage used by copies.
* **Fixed** · The automatic property test, separate setter method and
  copied storage used to make independent decisions about the visible
  member. `AccessorLayout` supplies one decision to the field, body,
  forwarder and printing paths. `BackingName` also supplies addresses for
  constructor writes, packed components and copies.
* **Fixed** · The type path used by naming and printing lives on
  `CsNamed`. The relationship between reached clone slots used by
  declaration closure and layout lives in `CloneSlot.Overrides`.
* **Retained** · The analysis rules own readonly inference and effective
  accessibility. The emitter asks for these facts through `ProgramFacts`.
  Only the CLR representation belongs to layout. The old emitter and the
  analysis rules have no changes.

No mutable fields were added. Builders, name reservations, lookup tables
and sets used during selection are local to the operation. The new
records carry init-only data and immutable collections. The readonly
inference query captures one existing inference instance per emission.
No new cache or static state crosses programs.

Reflection over `Mist.Core.dll` found 35,964 fields. All thread-static,
thread-local and async-local fields were confined to the two old backend
folders and nine fields of the excluded Storm-generated parser. Of
19,240 fields in the model, analysis and staged namespaces, all 2,805
writable statics were compiler-generated delegate caches. A source scan
found no old emitter or lowering dependency and only
`using Mist.ProgramAnalysis.Content;` outside the facts boundary.

## Verification

Using .NET SDK 10.0.113 on macOS at background priority, I compared the
staged CLI from the starting revision with the implementation at
`51c9cc3de`. I used the same output paths for each project, selected
staged for the nested bridge CLI, built libraries and the Windows target,
ran executables and used `mist test` for `Testing`. The comparison includes
all 381 tracked project manifests with the audit present.

| Group | Before | After |
| --- | --- | --- |
| 38 audit probes | 37 successes and the StructAccess compiler error | 38 successes |
| 125 samples | 121 successes and four missing-entry diagnostics | same |
| 218 staged probes | 199 successes, 18 exits of 1 and one exit of 134 | same |

The missing entry points belong to `ClrRefReadonly`, `Tuples`,
`TypeAliases` and `TypeUnions`. The deliberate `ConstructorThatThrows`
exception accounts for exit 134. Program stdout and stderr and existing
diagnostics matched byte for byte apart from the removed `StructAccess`
error. The `Testing` runner's elapsed times vary. All five tests passed
in both runs.

The comparison includes the generated C# files. The added declarations
can shift later helper numbers because the emitter uses one serial
allocator. For example, `DefaultKeyword.Reading.Value` in `AllFeaturesV2`
needs its previously unreached setter, `internal void Set_Value__205(int value)`,
which appends `"V"` to the log. This shifts subsequent suffixes.
Across the replay, 196 C# files differed only in numeric suffixes, all
in the combined `AllFeaturesV2` build.
Automatic properties with no custom body do not pull in unused sibling
helpers.

Both explicit `--pipeline standard` and `--pipeline staged` runs of
`AllFeaturesV2` exited 0 with empty stderr and matched the 112,314 bytes
(3,863 lines) of `samples/__baselines__/AllFeaturesV2.out`. The default
remains standard.

The emitter still sends every lowered body through `BodyCheck.Lower`.
The staged census for `AllFeaturesV2` accepted all 3,474 bodies and
12,917 statements, with no declaration refusals, body findings or
crashes. Five clean staged builds in the same location produced identical
relative paths and SHA-256 hashes for all 1,342 C# files and the project
file. The digest of the ordered path-to-hash map was
`4606bd6e2da45ddc6b2b0804a3e3221412b6c712a22602fe79cf01c70f2fb0af`
each time.

Ten additional scratch libraries built successfully, covering a readonly
newtype copy, automatic and custom readonly initialization, mixed accessors,
a private nested return type, a closed generic indexer reached only through
its getter, a write-only property, protected struct accessors, sibling
nested references, a private field copy and an indexer beside an `Item`
method. I also checked the report's probe table entries against the
captured source and the 12 test names against the test files.

`dotnet build Mist.slnx` completed with zero warnings and zero errors.
`dotnet format Mist.slnx --verify-no-changes` exited 0 with no diagnostics.
The full `dotnet test Mist.slnx` run through the ledger with
`DOTNET_USE_POLLING_FILE_WATCHER=1` passed all 39,859 cases. Ledger
`TestResults/ledger/20261227-174035-5-DpJoDP` records 38,545 Mist tests,
333 CLI tests, 935 generator tests and 46 Storm integration tests with
an empty failure log. The test and replay copies of `Mist.Core.dll`
matched byte for byte, and the portable PDB checksums matched all 125
staged source files.
