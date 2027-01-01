# Storage through unknown views and backend limits

MIST-4639 starts at `7b3ab8567cc67125b3a6d8c8b51cf1c1eb01641b` on
`spike/staged-emitter`. The implementation is in `dc967495653aab72316a5d90612786bf12c99c2f`. Stage numbers below refer to the [staged emitter](../STAGES.md).
The probes use the same Mist source on both pipelines.

## Unknown-view writes

**Fixed.** Stage 5 [ViewFieldLayout](../../../../Source/Mist/Backends/CSharpTranspiler/Emitter/Storage/ViewFieldLayout.cs)
chooses how the interface exposes each field. A ref getter requires
compatible writable storage across the view's implementations. Stage 7
prints that getter and its explicit implementation. The place path that
already reaches the nested struct fields works at any depth, including
the read and write of a compound assignment. This follows the storage
rule in [Unknown type 9.2](../../../../specs/unknown-type/requirements.md#L145).

[UnknownViewWrites](../programs/UnknownViewWrites/Program.mist) writes
through one and three struct fields. It reads through both the concrete
object and the widened view. Standard before and after, and staged after,
each exited 0 with empty stderr and identical stdout.

```text
1
3
9
```

Staged before exited 1 with empty stdout and these stderr lines. The
scratch directory prefix is abbreviated.

```text
…/UnknownViewWrites.Program.g.cs: error MIST0003: Cannot modify the return value of 'Box_Of_Unknown.At' because it is not a variable
…/UnknownViewWrites.Program.g.cs: error MIST0003: Cannot modify the return value of 'Box_Of_Unknown.At' because it is not a variable
…/UnknownViewWrites.Program.g.cs: error MIST0003: Cannot modify the return value of 'Box_Of_Unknown.Shape' because it is not a variable
…/UnknownViewWrites.Program.g.cs: error MIST0003: Cannot modify the return value of 'Box_Of_Unknown.Shape' because it is not a variable
```

The staged interface and forwarding getters originally emitted these lines.

```csharp
public Point At { get; }
public Figure Shape { get; }
return this.At;
return this.Shape;
```

They now emit these lines.

```csharp
public ref Point At { get; }
public ref Figure Shape { get; }
return ref this.At;
return ref this.Shape;
```

The staged caller emits the same places before and after. For example,
`view.At.X = 1;` does the first write, and the deeper compound assignment
reads `int t17 = (t15.Shape.Edge.Start.X + 5);` then stores
`t15.Shape.Edge.Start.X = t17;`. Standard's output uses the pre-existing
`ref Point ǀRef_At { get; }` and `ref Figure ǀRef_Shape { get; }` relays.

## Delegate inputs

**Fixed.** Stage 5 [FunctionStorage.Choose](../../../../Source/Mist/Backends/CSharpTranspiler/Emitter/Storage/FunctionStorage.cs)
reports MIST0028 when a built-in Func or Action would require more than
16 input types. Only the storage decision applies the limit.
[Variadics 16.1–5](../../../../specs/variadics/requirements.md#L286)
sets the ceiling for those built-in shapes.

[DelegateLimit](../programs/DelegateLimit/Program.mist) exited 1 with empty
stdout on both pipelines before and after. Standard before and after, and
staged after, each reported the same single diagnostic on stderr.

```text
spikes/backend/staged/programs/DelegateLimit/Program.mist(3,5): error MIST0028: 'func<int, int, int, int, int, int, int, int, int, int, int, int, int, int, int, int, int, int>' takes 17 inputs, and System.Func and System.Action hold at most 16. The limit is the C# backend's, which has no delegate to emit this function as, and not the language's.
```

The starting staged CLI reported this error.

```text
…/DelegateLimit.Program.g.cs: error MIST0003: Using the generic type 'Func<TResult>' requires 1 type arguments
```

The starting staged CLI emitted this signature.

```csharp
public static void Take(System.Func<int, int, int, int, int, int, int, int, int, int, int, int, int, int, int, int, int, int> callback)
```

Staged after stops in storage and writes no C#. A generated delegate type
could express a signature with 17 inputs. It would need a declaration
per distinct emitted signature, stable identity across callers and
assemblies, and adapters at existing delegate and interop boundaries.

## Packed enum size

**Fixed.** Stage 5 [FlagLayout.Choose](../../../../Source/Mist/Backends/CSharpTranspiler/Emitter/Storage/FlagLayout.cs)
reports MIST0733 above 65,535 bytes (524,280 bits) before selecting
the byte offsets for the flags. The diagnostic points at the written
length or the member that supplies the inferred width.
[Packed types 10.7](../../../../specs/packed-types/requirements.md#L448)
sets the ceiling because the value table uses an array.

[PackedLimit](../programs/PackedLimit/Program.mist) exited 1 with empty
stdout on both pipelines before and after. Standard before and after,
and staged after, each reported the same single diagnostic on stderr.

```text
spikes/backend/staged/programs/PackedLimit/Program.mist(1,15): error MIST0733: 'Wide' takes 65536 bytes, and .NET allows at most 65535 for a packed enum, whose values the backend keeps in an array. The limit is the C# backend's, not the language's.
```

The starting staged CLI reported this error.

```text
error MIST0736: The staged pipeline cannot emit packed enum occupying 65536 bytes.
```

Staged stops in storage before writing any C# in both versions of this probe.

## Ownership and tests

The change adds no mutable fields. The new `TypeLayout.ViewFields` data is
initialized in `Representation.Choose`, its only writer. The three storage
decisions add no analysis rule. Compiler analysis, the standard emitter
and its tests, and Storm and its parser are unchanged.

| Concept | Status |
| --- | --- |
| View field signatures | Fixed. Stage 5 owns the signatures and ref selection. Stage 7 reads that layout to emit the interface and concrete projection. |
| Delegate capacity and packed enum capacity | Listed. The standard and staged emitters each own their respective target representations while both are present. Each diagnostic descriptor is shared. |
| Packed size accounting | Listed. The staged packed-region layout has separate byte accounting and a pre-existing region restriction. The 524,280-bit array-element ceiling in this task belongs to the packed enum's table. |

The seven new theory and fact cases are Tier 1 with hand-built inputs. They run entirely
in memory and compile no programs.

| Owner | Test |
| --- | --- |
| `ViewFieldLayout` | `ViewFieldLayoutTests.AViewExposesAReferenceOnlyWhenItNamesTheExactWritableField` checks a ref result, read-only storage, and incompatible storage. |
| `FunctionStorage.Choose` | `FunctionStorageTests.OnlyInputsCountTowardTheBuiltInDelegateCeiling` checks the 16- and 17-input cases for Action, Func, and a task-returning delegate. |
| `FlagLayout.Choose` | `EnumStorageTests.FlagTablesRefuseTheFirstBitPastTheArrayElementLimitAtTheLength` checks the first bit past the ceiling, its byte count, and the diagnostic location. |

## Verification

I replayed all 400 tracked Mist manifests with the starting and changed CLI
on the staged pipeline, using the same working and output paths. The set
contained 125 samples, 198 staged programs, 39 facts programs and 38 audit
projects. All 400 exit statuses and stderr streams matched byte for byte.
All 399 run and build stdout streams also matched byte for byte. The
`Testing` library passed 5 of 5 on each CLI. Its stdout differed only in
restore time (103 vs 110 ms) and VSTest duration (9 vs 10 ms). A separate
WindowsLocale cross-build with `--platform windows` matched as well.

Both pipelines exited 0 with empty stderr for `AllFeaturesV2`. Each
printed the exact 112,314 bytes (3,863 lines) of
`samples/__baselines__/AllFeaturesV2.out`. The three new probes gave
identical standard results before and after. Two scratch controls also
matched the starting standard and changed staged diagnostics exactly.
An inferred flag width gave MIST0733 at the flag on line 1, column 60,
and a local delegate gave MIST0028 at its initializer on line 3,
column 110. `GrowingUse` remains a staged MIST0736.

Both STAGES source searches passed. Outside Facts the only analysis import
is `Mist.ProgramAnalysis.Content`. Tracked compiler source outside the old
emitter and lowering has zero thread-static, thread-local or async-local
fields. The sole `AsyncLocal` string in staged code describes user output.
Reflection found zero explicitly writable statics in ProgramAnalysis,
ProgramModel and Staged. The generated parser is outside the task's scope.
Its nine thread-static fields appeared identically in both builds, as in
the [prior audit](rules.md#verification). Reflection checks field metadata.
Source review found no new mutations through static readonly references.

The build and program runs used SDK 10.0.113 and `taskpolicy -a` on macOS.
`dotnet format Mist.slnx --verify-no-changes` exited 0 with no diagnostics.
The focused ledger at `TestResults/ledger/20261227-193843-1-EbJcg8`
passed all nine selected cases, including the seven added cases.

`dotnet build Mist.slnx` completed with zero warnings and zero errors.
The full `dotnet test Mist.slnx` run through `tools/test-ledger/run.sh`
passed all 39,941 tests with no failures or skips. The ledger
`TestResults/ledger/20261227-194319-2-Kpa3FX` recorded exit 0 and an empty
`failures.txt`. The run used `DOTNET_USE_POLLING_FILE_WATCHER=1` for the
macOS sample host.
