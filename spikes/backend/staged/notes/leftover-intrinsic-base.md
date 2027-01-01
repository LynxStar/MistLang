# Inheriting an intrinsic struct

[Struct inheritance](../../../../specs/struct-inheritance/requirements.md) 2.1–2.6 admits a resolved intrinsic struct as a base. Requirements 3.4 and 3.6 give the child its public methods and properties. Requirements 4.1–4.4 and 6.1–6.5 give a copy to every ancestor, including when passing an argument or returning a value.

## Where the base comes from

[CloseDeclarations.Table](../../../../Source/Mist/Backends/CSharpTranspiler/Emitter/Declarations/CloseDeclarations.cs) chooses the closed parent table. An intrinsic struct gets [MemberTable.Intrinsic](../../../../Source/Mist/Backends/CSharpTranspiler/Emitter/Data/MemberTable.cs) even if a companion for a Mist body on that type is already in the queue. The runtime supplies the complete value. Its table describes that value as one field, named with the reserved word `base`. The ordinary ancestor-first walk flattens that field once, with the child’s fields after it.

The writer of an inherited member supplies its type arguments. When the writer stores the whole value, the child’s body forwards to the original member on that field. The usual call machinery handles both runtime members and Mist bodies such as `IsEven`. The same receiver works for properties, indexers and methods that change the stored value.

[Ref structs](../../../../specs/ref-structs/requirements.md) 4.1 and 4.3 give a ref struct ordinary member access, including indexer reads and writes. Binding already selects the inherited indexer. A direct element is storage, while the child exposes a forwarding indexer. For that copy, `BodyLowering.IndexedCopy` uses the bound receiver path to find the closed element type. It lowers reads and writes through the child without exposing a reference.

A base constructor runs once. The child stores its result directly for a whole value and copies the fields for a flattened parent. [Defaultability](../../../../specs/defaultability/requirements.md) 3.1, 4 and 9.4 give the integer its zero default, including for an explicit `base()` with no user constructor. The conversion walk returns the stored value for a whole ancestor and uses a storage constructor for an intermediate ancestor. Neither conversion reruns a user constructor.

## Programs

Each row gives stdout in line order. All four projects exited 1 with empty stdout and MIST0736 at `965e9e13b`. With the change, all exit 0 with empty stderr.

| Program | Construct named before | Output after | What determines the output |
| --- | --- | --- | --- |
| [IntrinsicInteger](../programs/IntrinsicInteger/Program.mist) | `base Int32` | `17`, `0`, `0` | Zero is even, so the child returns its extra field. The inherited clone and the parameter of type `int` each receive zero. |
| [IntrinsicIndex](../programs/IntrinsicIndex/Program.mist) | `base Index` | `4`, `True`, `8`, `6` | Four from the end of ten is six. The child adds two to that offset. The base copy keeps six. |
| [IntrinsicGrandchild](../programs/IntrinsicGrandchild/Program.mist) | `base Index` | `9`, `15`, `8`, `5` | The tag is nine. Changing the extra field from three to ten leaves the earlier parent copy at five plus three. Returning the grandchild as the root keeps five. |
| [IntrinsicSpan](../programs/IntrinsicSpan/Program.mist) | `base Span<Int32, 2>` | `5`, `5`, `8`, `2` | Writing five through the child changes the first element. Reading it and then iterating with the inherited enumerator both see five. Conversion preserves the two-element span. |

A scratch project that declared a child of each of the 17 top-level intrinsic structs in Standard compiled and exited 0. Another declared `ref struct` children of the three nested enumerators with element type `int` and length 2. It also exited 0. These two checks cover declarations. The four programs above check behavior.

## Refusals and limits

Ref structs 3.4–3.5 and 3.10–3.12 permit stack-only fields in a ref struct and forbid boxing. The table retains inherited slots. A ref struct calls the concrete members of an inherited native contract directly. This avoids generating a bridge that would box a stack-only enumerator. An ordinary `struct Child : Span<int>` now gets MIST0243 naming both types from the existing field rule applied to the generated storage.

**Can an ordinary struct contain the value of a nested intrinsic enumerator?** [Stack-only types](../../../../specs/stack-only-types/requirements.md) 1.7 and 2.7 require an “intrinsic nested `Enumerator`” for iteration. Standard declares those nested types as `struct`. [Struct inheritance](../../../../specs/struct-inheritance/requirements.md) 6.1 requires all inherited storage, while ref structs 3.5 forbids a stack-only field in an ordinary struct. The specifications give no heap-storable representation for these runtime cursors. Ordinary children of `Span<int, 2>.Enumerator`, `ReadOnlySpan<int, 2>.Enumerator` and `Array<int, 2>.Enumerator` remain refused. MIST0003 names the runtime enumerator field and the requirement for a ref struct. The existing array cursor uses the read-only span enumerator.

Two additional probes reached the same analysis decisions on both builds. `Int32` declares no one-argument constructor, so `base(value)` gets MIST0385 under struct inheritance 7.3. With `struct Child : Int32 { public int Value; }` and `struct Grand : Child {}`, MIST0182 says `Child` has no default for `Grand`. This differs from what defaultability 3.1–3.2 suggests for a constructorless child with a defaultable field. No analysis rule changed. The grandchild program above exercises explicit constructor chaining.

## Verification

The compiler and tests add no fields assigned after construction. In the demonstration programs, `Child.Extra` and `Offset.Extra` are assigned in `Main` after construction. `MemberTable.WholeValue` and `BodyRequest.ForwardTo` are init-only. `BaseConversion` is an immutable record. The signatures compute their answers from the writer. A search of `Source/Mist` found no thread-static, thread-local or async-local field. The one `AsyncLocal` string in `TreeBuilder.Contexts` describes generated C#.

The twelve new cases use hand-built inputs. One Tier 1 case checks the conversion expression. Eleven Tier 2 cases check declaration closure, forwarding, base construction, indexing, accessor layout, stack-only storage and conversions. None compiles a program.

The comparison starts at `965e9e13b42426827dfcd79433392dac6382e14b` and covers all 453 existing `mist.toml` projects in the three trees. The CLI runs each executable with `--quiet` and builds the libraries and `GrowingUse`. Each pair uses the same working and output paths with fresh output directories. The comparison checks the exit status and both output streams byte for byte, including diagnostics and nonzero exits.

| Existing projects | Identical results | Exit 0 | Exit 1 | Other exits |
| --- | ---: | ---: | ---: | --- |
| Samples | 125 | 121 | 4 | None |
| Staged programs | 289 | 246 | 41 | `ChosenExit` 7 and `ConstructorThatThrows` 134 |
| Facts programs | 39 | 14 | 25 | None |

The four standalone samples with no entry point (`ClrRefReadonly`, `Tuples`, `TypeAliases` and `TypeUnions`) report MIST0108 on both builds. On both runs `AllFeaturesV2` exited 0 with empty stderr and matched all 112,314 bytes of the unchanged baseline.

With .NET SDK 10.0.113 on macOS at background priority, `dotnet build Mist.slnx` finished with zero warnings and errors. `dotnet format Mist.slnx --verify-no-changes` exited 0 with no diagnostics. The full `dotnet test Mist.slnx` run passed all 29,368 tests with no skips. The local ledger is `TestResults/ledger/20261228-022357-5-d08GUs`.
