# Diagnostics for unbounded copies and unsupported constructs

All 30 programs refused for growth in [the landing report](land.md) still exit 1 with empty stdout. Each now gets one MIST0027 at the use that requests another copy. The pack in `LandWidth` changes width once and then holds steady while `T` grows. A separate widening probe below exercises MIST0678. The only other MIST0736 in the comparison is `SuppliedQueryBlock`.

## Which use gets the message

[ClosingPath](../../../../Source/Mist/Backends/CSharpTranspiler/Emitter/Declarations/ClosingPath.cs) still compares the same positions and stops after the same number of expansions. Each argument travels with its parameter so a widening pack can be named even when the position belongs to an enclosing type. If an element grows inside a fixed width, the type argument grows. MIST0678 applies when the pack widens on every expansion.

Discovery keeps the first source site for each distinct reference in a body. It reports the use that closes the expanding path, including the return to `A<T>` in `LandThree`. Independent paths still finish in queue order, so `LandTwoLoops` reports `Next`. The diagnostic carries the declaration as a related location. For nested types the source belongs to the type body.

No new field is assigned after construction. The existing `CloseDeclarations.unbounded` now holds a typed admission until the queue finishes. `ClosingPath.Refusal` remains init-only. A search under `Source/Mist` found no thread-static, thread-local or async-local fields. The string `AsyncLocal` in `TreeBuilder.Contexts` names a type in generated C#.

## Issued messages

The wording change in `d1639d87f` retains the numbers, slot schemas and fixed backend errors. Only these three rows changed in the [frozen table](../../../../Test/Mist.Tests/Common/Diagnostics/TextFreezeTable.cs) and the [generated catalog](../../../../book/src/reference/diagnostics.md). The [crosswalk](../../../../specs/diagnostics/crosswalk.md) records their titles. Minus marks the old text and plus marks the new text.

### MIST0736

```text
- The staged pipeline cannot emit {construct}.
+ The C# emitter does not support {construct}.
```

### MIST0027

```text
- The use '{use}' needs a copy of '{declaration}' whose name is longer than the 1,023 bytes .NET allows. The C# backend writes one copy for each set of type arguments and spells them in its name, so types that keep growing always reach this limit.
+ Each time through the cycle, '{use}' needs a larger type argument for '{declaration}'. The C# emitter writes one copy per set of type arguments, so it would need infinitely many copies.
```

### MIST0678

```text
- The use '{use}' reaches an endlessly growing width for the pack '{pack}' of '{declaration}'. The C# backend needs a separate declaration for each width.
+ Each time through the cycle, '{use}' adds elements to the pack '{pack}' of '{declaration}'. The C# emitter writes one copy per set of type arguments, so it would need infinitely many copies.
```

## Verification

I compared the CLI built at `d7dee4689` with the changed CLI on macOS arm64, using SDK 10.0.113, Storm `b71f60543`, `taskpolicy -a` and `DOTNET_USE_POLLING_FILE_WATCHER=1`. I ran each project with `run --quiet` and separate cleared output and binary directories. As in the landing comparison, I used `build` for `Testing`, `CSharpReferences/Lib`, `EfCoreMigrations/App.Data` and `GrowingUse`. The bridge applications ran first with the matching CLI on PATH. The [CLR receiver fixture](../facts/CALLS.md#standard-pipeline-probes) used the 10.0.13 reference pack.

| Projects | Count | Identical exit status | Identical stdout | Identical stderr |
| --- | ---: | ---: | ---: | ---: |
| Samples | 125 | 125 | 125 | 125 |
| Staged programs | 289 | 289 | 289 | 258 |
| Facts programs | 39 | 39 | 39 | 39 |
| Total | 453 | 453 | 453 | 422 |

Both runs of `AllFeaturesV2` exited 0 with empty stderr. Both matched the unchanged baseline byte for byte, including all 3,863 lines and 112,314 bytes. SHA-256 was `2a07f1aea9bc67700f4085ec700e683ebd557c65060a595d0ef22d790739cb52`. As before, `ClrRefReadonly`, `Tuples`, `TypeAliases` and `TypeUnions` give MIST0108 as standalone projects. `ChosenExit` and `ConstructorThatThrows` still exit 7 and 134 respectively.

I repeated the 31 affected projects after correcting the related location for nested types and again after rebasing onto `a7850d322`. All 31 gave identical exit status, stdout and stderr each time. I also built all 30 growth cases and the widening probe in census mode with a JSON diagnostic file. Each JSON use matched its exact source range, and each related range contained the named declaration. All 30 census builds produced the same stderr as the ordinary CLI.

The Tier 1 tests pin the three rendered messages and the generic unsupported-construct report. Hand-built Tier 2 tests exercise the queue, call and field positions, related declarations, widening packs, fixed-width nesting and census reporting. The focused ledger `TestResults/ledger/20261228-015826-3-d553Ze/` passed 397 cases. No new test compiles a program.

At `726608ca2`, `dotnet build Mist.slnx` completed with zero warnings and errors. `dotnet format Mist.slnx --verify-no-changes` exited 0. The full `dotnet test Mist.slnx` run through the ledger passed all 29,356 tests with no skips. The four TRX files and empty failure log are in `TestResults/ledger/20261228-020137-5-WWn1uO/`.

## Widening probe

None of the 30 checked-in growth cases widens a pack on every visit. In a scratch project, `Grow<params Ts>` declares the field `public Grow<int, Ts...>? Next;` and `Main` constructs `Grow<int>`. Both builds exited 1 with empty stdout.

```text
- error MIST0736: The staged pipeline cannot emit unbounded specialization of 'Grow<>'.
+ Program.mist(4,12): error MIST0678: Each time through the cycle, 'Grow<int, Ts...>?' adds elements to the pack 'Ts' of 'Grow'. The C# emitter writes one copy per set of type arguments, so it would need infinitely many copies.
```

## Every changed program

Each project below exited 1 with empty stdout on both runs. The comparison used raw bytes. For readability the lines here omit the directory before `Program.mist`. Each link opens the file.

### [GrowingUse](../programs/GrowingUse/Program.mist)

```text
- error MIST0736: The staged pipeline cannot emit unbounded specialization of 'Grow'.
+ Program.mist(5,29): error MIST0027: Each time through the cycle, 'Grow<Box<T>>' needs a larger type argument for 'Program.Grow'. The C# emitter writes one copy per set of type arguments, so it would need infinitely many copies.
```

### [LandAdmitFirst](../programs/LandAdmitFirst/Program.mist)

```text
- error MIST0736: The staged pipeline cannot emit unbounded specialization of 'Grow'.
+ Program.mist(11,36): error MIST0027: Each time through the cycle, 'Grow<Wrap<A>, B>' needs a larger type argument for 'Box.Grow'. The C# emitter writes one copy per set of type arguments, so it would need infinitely many copies.
```

### [LandAdmitLast](../programs/LandAdmitLast/Program.mist)

```text
- error MIST0736: The staged pipeline cannot emit unbounded specialization of 'Grow'.
+ Program.mist(11,36): error MIST0027: Each time through the cycle, 'Grow<Wrap<A>, B>' needs a larger type argument for 'Box.Grow'. The C# emitter writes one copy per set of type arguments, so it would need infinitely many copies.
```

### [LandBranches](../programs/LandBranches/Program.mist)

```text
- error MIST0736: The staged pipeline cannot emit unbounded specialization of 'Grow<,>'.
+ Program.mist(8,12): error MIST0027: Each time through the cycle, 'Grow<A, Wrap<B>>?' needs a larger type argument for 'Grow'. The C# emitter writes one copy per set of type arguments, so it would need infinitely many copies.
```

### [LandCreateDirect](../programs/LandCreateDirect/Program.mist)

```text
- error MIST0736: The staged pipeline cannot emit unbounded specialization of 'Grow'.
+ Program.mist(18,21): error MIST0027: Each time through the cycle, 'Grow<T, B>' needs a larger type argument for 'Box.Grow'. The C# emitter writes one copy per set of type arguments, so it would need infinitely many copies.
```

### [LandCreateSwap](../programs/LandCreateSwap/Program.mist)

```text
- error MIST0736: The staged pipeline cannot emit unbounded specialization of 'Grow'.
+ Program.mist(18,41): error MIST0027: Each time through the cycle, 'Grow<T, B>' needs a larger type argument for 'Box.Grow'. The C# emitter writes one copy per set of type arguments, so it would need infinitely many copies.
```

### [LandDeeper](../programs/LandDeeper/Program.mist)

```text
- error MIST0736: The staged pipeline cannot emit unbounded specialization of 'Deeper'.
+ Program.mist(10,46): error MIST0027: Each time through the cycle, 'Deeper' needs a larger type argument for 'Keep<T>.Deeper'. The C# emitter writes one copy per set of type arguments, so it would need infinitely many copies.
```

### [LandEnclosing](../programs/LandEnclosing/Program.mist)

```text
- error MIST0736: The staged pipeline cannot emit unbounded specialization of 'Grow'.
+ Program.mist(11,20): error MIST0027: Each time through the cycle, 'Grow<Wrap<T>.Inner<int>>' needs a larger type argument for 'Program.Grow'. The C# emitter writes one copy per set of type arguments, so it would need infinitely many copies.
```

### [LandField](../programs/LandField/Program.mist)

```text
- error MIST0736: The staged pipeline cannot emit unbounded specialization of 'Grow<>'.
+ Program.mist(7,12): error MIST0027: Each time through the cycle, 'Grow<Wrap<T>>?' needs a larger type argument for 'Grow'. The C# emitter writes one copy per set of type arguments, so it would need infinitely many copies.
```

### [LandFixedPack](../programs/LandFixedPack/Program.mist)

```text
- error MIST0736: The staged pipeline cannot emit unbounded specialization of 'Grow<>'.
+ Program.mist(7,12): error MIST0027: Each time through the cycle, 'Grow<Wrap<Ts[0]>>?' needs a larger type argument for 'Grow'. The C# emitter writes one copy per set of type arguments, so it would need infinitely many copies.
```

### [LandInput](../programs/LandInput/Program.mist)

```text
- error MIST0736: The staged pipeline cannot emit unbounded specialization of 'Grow'.
+ Program.mist(9,20): error MIST0027: Each time through the cycle, 'Grow<func<T, int>>' needs a larger type argument for 'Program.Grow'. The C# emitter writes one copy per set of type arguments, so it would need infinitely many copies.
```

### [LandMutual](../programs/LandMutual/Program.mist)

```text
- error MIST0736: The staged pipeline cannot emit unbounded specialization of 'First'.
+ Program.mist(16,20): error MIST0027: Each time through the cycle, 'First<B | string, int>' needs a larger type argument for 'Program.First'. The C# emitter writes one copy per set of type arguments, so it would need infinitely many copies.
```

### [LandNamedTuple](../programs/LandNamedTuple/Program.mist)

```text
- error MIST0736: The staged pipeline cannot emit unbounded specialization of 'Grow'.
+ Program.mist(9,20): error MIST0027: Each time through the cycle, 'Grow<(T item, int count)>' needs a larger type argument for 'Program.Grow'. The C# emitter writes one copy per set of type arguments, so it would need infinitely many copies.
```

### [LandNestedField](../programs/LandNestedField/Program.mist)

```text
- error MIST0736: The staged pipeline cannot emit unbounded specialization of 'Grow<>'.
+ Program.mist(7,12): error MIST0027: Each time through the cycle, 'Grow<Node>?' needs a larger type argument for 'Grow'. The C# emitter writes one copy per set of type arguments, so it would need infinitely many copies.
```

### [LandOffset](../programs/LandOffset/Program.mist)

```text
- error MIST0736: The staged pipeline cannot emit unbounded specialization of 'First<>'.
+ Program.mist(12,12): error MIST0027: Each time through the cycle, 'First<Wrap<Ps[1]>>?' needs a larger type argument for 'First'. The C# emitter writes one copy per set of type arguments, so it would need infinitely many copies.
```

### [LandPlainCall](../programs/LandPlainCall/Program.mist)

```text
- error MIST0736: The staged pipeline cannot emit unbounded specialization of 'Grow'.
+ Program.mist(10,20): error MIST0027: Each time through the cycle, 'Grow<Wrap<T>>' needs a larger type argument for 'Program.Grow'. The C# emitter writes one copy per set of type arguments, so it would need infinitely many copies.
```

### [LandRefineWrap](../programs/LandRefineWrap/Program.mist)

```text
- error MIST0736: The staged pipeline cannot emit unbounded specialization of 'Grow'.
+ Program.mist(12,20): error MIST0027: Each time through the cycle, 'Grow<Positive<T>>' needs a larger type argument for 'Program.Grow'. The C# emitter writes one copy per set of type arguments, so it would need infinitely many copies.
```

### [LandResult](../programs/LandResult/Program.mist)

```text
- error MIST0736: The staged pipeline cannot emit unbounded specialization of 'Grow'.
+ Program.mist(9,20): error MIST0027: Each time through the cycle, 'Grow<func<T>>' needs a larger type argument for 'Program.Grow'. The C# emitter writes one copy per set of type arguments, so it would need infinitely many copies.
```

### [LandScopeMethodLoopUsed](../programs/LandScopeMethodLoopUsed/Program.mist)

```text
- error MIST0736: The staged pipeline cannot emit unbounded specialization of 'Empty'.
+ Program.mist(9,52): error MIST0027: Each time through the cycle, 'Empty<Wrap<K>>' needs a larger type argument for 'Inner.Empty'. The C# emitter writes one copy per set of type arguments, so it would need infinitely many copies.
```

### [LandScopeTypeLoopUsed](../programs/LandScopeTypeLoopUsed/Program.mist)

```text
- error MIST0736: The staged pipeline cannot emit unbounded specialization of 'Inner<>'.
+ Program.mist(10,16): error MIST0027: Each time through the cycle, 'Inner<Wrap<K>>?' needs a larger type argument for 'Inner'. The C# emitter writes one copy per set of type arguments, so it would need infinitely many copies.
```

### [LandSpread](../programs/LandSpread/Program.mist)

```text
- error MIST0736: The staged pipeline cannot emit unbounded specialization of 'Grow<,>'.
+ Program.mist(7,12): error MIST0027: Each time through the cycle, 'Grow<Wrap<Ts...>, Wrap<Ts...>>?' needs a larger type argument for 'Grow'. The C# emitter writes one copy per set of type arguments, so it would need infinitely many copies.
```

### [LandSwap](../programs/LandSwap/Program.mist)

```text
- error MIST0736: The staged pipeline cannot emit unbounded specialization of 'Grow<,>'.
+ Program.mist(8,12): error MIST0027: Each time through the cycle, 'Grow<Wrap<A>, B>?' needs a larger type argument for 'Grow'. The C# emitter writes one copy per set of type arguments, so it would need infinitely many copies.
```

### [LandThree](../programs/LandThree/Program.mist)

```text
- error MIST0736: The staged pipeline cannot emit unbounded specialization of 'A'.
+ Program.mist(9,62): error MIST0027: Each time through the cycle, 'A<T>' needs a larger type argument for 'Program.A'. The C# emitter writes one copy per set of type arguments, so it would need infinitely many copies.
```

### [LandTuple](../programs/LandTuple/Program.mist)

```text
- error MIST0736: The staged pipeline cannot emit unbounded specialization of 'Grow'.
+ Program.mist(9,20): error MIST0027: Each time through the cycle, 'Grow<(T, int)>' needs a larger type argument for 'Program.Grow'. The C# emitter writes one copy per set of type arguments, so it would need infinitely many copies.
```

### [LandTwoLoops](../programs/LandTwoLoops/Program.mist)

```text
- error MIST0736: The staged pipeline cannot emit unbounded specialization of 'Next'.
+ Program.mist(9,61): error MIST0027: Each time through the cycle, 'Next<Wrap<T>>' needs a larger type argument for 'Program.Next'. The C# emitter writes one copy per set of type arguments, so it would need infinitely many copies.
```

### [LandUnionCall](../programs/LandUnionCall/Program.mist)

```text
- error MIST0736: The staged pipeline cannot emit unbounded specialization of 'Grow'.
+ Program.mist(11,20): error MIST0027: Each time through the cycle, 'Grow<Wrap<T> | string>' needs a larger type argument for 'Program.Grow'. The C# emitter writes one copy per set of type arguments, so it would need infinitely many copies.
```

### [LandViaB](../programs/LandViaB/Program.mist)

```text
- error MIST0736: The staged pipeline cannot emit unbounded specialization of 'Grow<,>'.
+ Program.mist(13,12): error MIST0027: Each time through the cycle, 'Grow<Wrap<T>, U>?' needs a larger type argument for 'Grow'. The C# emitter writes one copy per set of type arguments, so it would need infinitely many copies.
```

### [LandViaBridge](../programs/LandViaBridge/Program.mist)

```text
- error MIST0736: The staged pipeline cannot emit unbounded specialization of 'Grow<,>'.
+ Program.mist(13,12): error MIST0027: Each time through the cycle, 'Grow<Wrap<T>, U>?' needs a larger type argument for 'Grow'. The C# emitter writes one copy per set of type arguments, so it would need infinitely many copies.
```

### [LandViaTheDeclarationBetween](../programs/LandViaTheDeclarationBetween/Program.mist)

```text
- error MIST0736: The staged pipeline cannot emit unbounded specialization of 'Grow<,>'.
+ Program.mist(13,12): error MIST0027: Each time through the cycle, 'Grow<Wrap<T>, U>?' needs a larger type argument for 'Grow'. The C# emitter writes one copy per set of type arguments, so it would need infinitely many copies.
```

### [LandWidth](../programs/LandWidth/Program.mist)

```text
- error MIST0736: The staged pipeline cannot emit unbounded specialization of 'Grow'.
+ Program.mist(11,20): error MIST0027: Each time through the cycle, 'Grow<Wrap<T>, int, bool>' needs a larger type argument for 'Program.Grow'. The C# emitter writes one copy per set of type arguments, so it would need infinitely many copies.
```

### [SuppliedQueryBlock](../programs/SuppliedQueryBlock/Program.mist)

```text
- error MIST0736: The staged pipeline cannot emit lambda expression tree requiring statements or unsupported expressions.
+ error MIST0736: The C# emitter does not support lambda expression tree requiring statements or unsupported expressions.
```
