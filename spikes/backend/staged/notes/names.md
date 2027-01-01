# Closed names and the book

The comparison starts at the [tail join](tail.md), `57fa86d3b`. The default
remains `standard`. The owner keeps a separate class per reached closing,
including the existing [storage exceptions](../STAGES.md#stage-5-storage-layout-and-signatures)
for CLR generic identity and runtime value slots.

## Stage 5 names the copy

`Storage/ClosingNames` spells the enclosing type, definition and arguments
recursively. It uses `_Of_` and `_And_` for arguments, `__` for nesting,
and keeps user namespaces on arguments. A runtime value slot names its
domain. A known value names its type and value. The closing determines the
name before any C# storage erases ownership or optionality.

These are standalone builds. The filenames use the namespace and the
name in the table followed by `.g.cs`.

| Project | Before | After |
| --- | --- | --- |
| GenericTypes | `GenericBox__1` | `GenericBox_Of_Int32` |
| GenericTypes | `GenericBox__3` | `GenericBox_Of_String` |
| OpenUnions | `Cell__8` | `Cell_Of_Union_Int32_Or_String` |
| OpenUnions | `Cell__15` | `Cell_Of_Optional_Int32` |
| GenericSelfReceivers | `Base__5` | `Base_Of_Tuple_Of_String_And_Int32` |
| GenericSelfReceivers | `Inner__3` | `Outer_Of_Int32__Inner_Of_String` |
| GenericSelfReceivers | `Bundle__8` | `Bundle_Of_Pack_Of_Int32_And_String` |
| QualifiedArrayStorage | `UserListʹBorrowed__1` | `UserListʹBorrowed_Of_QualifiedArrayStorage_Page` |
| QualifiedArrayStorage | `UserListʹOwnedʹUnrestricted__9` | `UserListʹOwnedʹUnrestricted_Of_Func_Of_Int32_To_Int32` |
| WaitsView | `Label__3` | `Label_Of_Unknown__Instance` |

Ordinary declarations and namespace paths reserve their spellings first.
Generated copies claim names in ordinal order. A conflict with a member,
a taken path (case insensitive for files), or a generated identifier over
**160 UTF-8 bytes** triggers a shortened prefix and 16 hexadecimal digits
from SHA-256 of the description and retry index. Only a further conflict
requires another attempt. Generated member names retain their separate
allocator. Extension block identities come from the model.

Two projects in namespace `Shared` requested `Box<int>` and `Box<string>`
in opposite orders and both declared `Box_Of_Int32`. Both printed `7` then
`yes`. The declared type kept its name. The files for
`Box_Of_Int32_FC65B20BDC6F8556` and `Box_Of_String` matched byte for byte.
The standalone and composed `GenericTypes.GenericBox_Of_Int32.g.cs` also matched.

A first replay changed two lines in the AgeRange example. A boxed union
exposes its carrier name through `ToString`. Using the sorted underlying
types of its refined alternatives preserves `Union_Byte_Int32` on both lines.

## Stage 9 shortens references

`Printing/NameScope` indexes the emitted declarations and namespace paths.
It uses C# keywords and unambiguous file aliases, then tries the innermost
namespace through its parents. A nearer declaration hiding the first
component rules out that spelling. A field or method also hides a static
receiver. Local allocation reserves the receiver roots used by the method.
Only a hidden root needs `global::`. The startup type and file path retain
their qualified names.

| File | Before | After |
| --- | --- | --- |
| `GenericTypes.Program.g.cs` | `global::GenericTypes.GenericBox__1 gbox = new global::GenericTypes.GenericBox__1(42);` | `GenericBox_Of_Int32 gbox = new GenericBox_Of_Int32(42);` |
| `CallsConversions.Lion.g.cs` | `public class Lion : global::Standard.IClonable__1` | `public class Lion : Standard.IClonable_Of_CallsConversions_Lion` |
| `EnumObjects.Program.g.cs` | `global::System.Nullable<global::EnumObjects.Mode> first = global::Exchanges__26.CompareExchange__27(…)` | `System.Nullable<Mode> first = global::Exchanges.CompareExchange__23(…)` |

In the last file, `Program.Exchanges()` hides the global helper in expression
position. The shortened type in the same statement still binds.

## Empty libraries and the book

A library declaring only `GenericBox<T>` used to report `MIST0002`.
With `--pipeline staged` it exits 0, writes a project and an empty assembly
and produces zero C# files. The exception to the missing-source check
requires a staged library with an explicitly empty origin map.

The four-line trial switch from `9ecd5fead` was applied locally for
`SnippetEmitter` against a fresh copy of `book/snippets` with a sibling
`samples` link at the repository level, then reversed. The staged result
is **487 of 495**, up from **419 of 495** in the trial. The tool exited 1
for the eight failures below. All 48 top-level examples from the trial
contain the entry and `Main`. All 16 newly exercised examples contain
the closed declarations. The other four gains since the trial are the
packed header, runtime abstracts, arithmetic and division examples.

`generic-slot` uses a derived abstract type to close the mapper and the
transform. A direct call through the associated generic slot reaches a
separate unsupported receiver. Shared examples stay declaration-only.
Standard generation validated the 16 pairs and their five dependents.
Only the 16 pairs changed. Both CLIs ran the 11 executable examples and
built the five libraries with matching output and no diagnostics.

| Remaining snippet under `book/snippets/` | First cause |
| --- | --- |
| `advanced/structured-concurrency/async-functor.mist` | MIST0003. A non-async body awaits an integer and returns an integer for a task result. |
| `advanced/structured-concurrency/auto-unwrap.mist` | MIST0003. A non-async body uses await and the integer operand lacks an awaiter. |
| `advanced/structured-concurrency/await-functor.mist` | MIST0003. An integer replaces a task result and await occurs outside an async method. |
| `advanced/structured-concurrency/catch-task.mist` | MIST0736. A static call lacks a known generic closing. |
| `advanced/structured-concurrency/multi-await.mist` | MIST0003. The generated method returns an integer for a task result and lacks async for its awaits. |
| `advanced/structured-concurrency/yield-points.mist` | MIST0003. The task result gets an integer and C# cannot bind await in the non-async body. |
| `type-system/newtypes/clonable-classes.mist` | MIST0003. The public clone slot returns the less accessible Jaguar. |
| `type-system/newtypes/newtype-over-newtype.mist` | MIST0736. Analysis supplies no conversion route. |

## State and decisions

* **Fixed**. Carrier naming, allocated views, context, regex, exchange and
  static store names use the representation allocator. Tree construction
  reads those names. `ClosingNames.taken` is the only added mutable field,
  initialized with reservations and written by `Claim` for one representation.
* **Fixed**. Type syntax, static receivers and generated attributes use
  the same printing scope. Its indexes and imports are immutable.
* **Fixed**. Staged source ownership travels from the compilation unit
  through the file origin to an immutable input-to-output map. The book
  shows those files in emission order, including the synthetic entry,
  without guessing the closing from the filename. Standard output retains
  its source-filename selection.

## Replay

Using SDK 10.0.113 at macOS background priority with
`DOTNET_USE_POLLING_FILE_WATCHER=1`, the two staged captures used the same
working and output paths and the receiver fixture from [CALLS](../facts/CALLS.md).

| Input | Exit 0 | Exit 1 | Exit 134 | C# files |
| --- | ---: | ---: | ---: | ---: |
| Both probe trees | 199 | 18 | 1 | 532 |
| Samples including AllFeaturesV2 | 121 | 4 | 0 | 2,880 |

All 343 statuses and stderr streams matched, including the full exception
in `ConstructorThatThrows`. All program stdout matched. The `Testing`
library passed five tests each time. Its runner changed only the restore
and test durations. Both pipelines matched the full 112,314-byte,
3,863-line baseline with empty stderr. Comparing C# token sequences as
multisets per project after masking names, qualification and imports
found no other differences. This check preserves literals and control
flow but cannot prove that a renamed reference binds to the right symbol.

The staged dependency searches in [STAGES](../STAGES.md) found only
`using Mist.ProgramAnalysis.Content;` outside Facts and no forbidden imports.
Reflection on the rebuilt `Mist.Core.dll` found nine ambient fields, all on
the exempt generated parser. All 2,773 writable static fields in the three
audited areas were compiler-generated delegate caches. The model, analysis,
old emitter, Storm and sample trees have no changes.

The full ledger at `TestResults/ledger/20261227-164452-1-zmVYLE` built
`Mist.slnx` with zero warnings and errors. All 39,840 tests passed across
four assemblies in 205 seconds, with no skips and an empty failure file.
Eleven new Tier 1 cases cover naming and binding. One Tier 2 case supplies
a scripted compiler result to exercise entry and copy selection alongside
a companion. `dotnet format Mist.slnx --verify-no-changes` exited 0.

Five independent staged builds of every project produced identical
relative paths and bytes for all 3,412 C# files and 321 project files.
The first capture also ran the programs. Four build-only repeats exited
0 for the throwing constructor because the program did not run. A further
full replay from the final solution build at `8edc5f9ff` reproduced every
file and the runtime results, accounting for the different scratch path
and timings in the test runner.
