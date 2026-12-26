# Witnesses in per-closing copies

## Measurements

Each row includes the preceding changes. Counts come from the unchanged [SpikeReport.Inspect](../../../Source/Mist/Backends/CSharpTranspiler/Lowering/SpikeReport.cs), which visits Roslyn parameter nodes even in failed compilations. Fields, arguments, properties and helpers such as `__New` are outside these counts.

| AllFeaturesV2 | Default | Constructor | Context key | Closing | Total | Combined result | Separate matches |
| --- | ---: | ---: | ---: | ---: | ---: | --- | ---: |
| Off | 30 | 56 | 11 | 27 | 124 | Baseline | 119 |
| On at [MIST-4559](../specialize-all/RESULTS.md) | 34 | 58 | 19 | 25 | 136 | 51 errors | 110 |
| After defaults | 3 | 58 | 19 | 25 | 105 | 51 errors | 110 |
| After constructors | 3 | 3 | 19 | 25 | 50 | 49 errors | 110 |
| After context keys | 3 | 3 | 0 | 25 | 31 | 49 errors | 110 |

I remeasured both starting combined rows at `35ae7c720`. The starting standalone column comes from [the prior sweep](../specialize-all/SAMPLES.tsv). [SAMPLES.tsv](SAMPLES.tsv) compares every new run to that list.

## What the emitter had to learn

| Channel | Question and changed routine | Source lines added / deleted |
| --- | --- | ---: |
| Default | Which declared parameters need a default factory? `DefaultWitnesses.Elements` | +21 / −1 |
| Constructor | Which constructor delegates belong to this owner and its enclosing types? `ConstructorWitnesses.Stored` | +1 / −1 |
| Context key | Which open bindings still need a caller key? `ContextKeyWitnesses.Ordinals`, with new helper `UnionSpecialization.KnowsKey` | +14 / −1 |

Source counts use `git diff --numstat` under `Source/` per channel. The first row includes two new helpers, `UnionSpecialization.HasKnownCopies` and `Known`. A caller asking for parameters often has no active callee copy. Both sides can see the same planned family. I require a nonempty plan with all instances concrete, free of unknowns, captures and routed slots. This conservative test avoids changing a shared signature. It can retain a redundant parameter in a concrete sibling.

### Defaults

Both the storage demand and the zero needed to initialize a field go through `Elements`. Filtering there also changes call arguments, constructor overloads, factory signatures and stored fields. Existing substitution already gives `Defaults<Widget>.Get` the expression `Widget.__CreateDefault()`. Method copies already filter their own constraints in `MethodEmitter.Kept` and `DefaultWitnesses.MethodArguments`.

- [RuntimeDefault](RuntimeDefault/Program.mist) prints `4` in both modes. Its shared `Box<Cell<n>>` has the same three parameters as the remaining `WitnessBox<T>` in ClosingOperations. The constructor, marker overload and factory need a way to recover the value from the call site.
- [Mixed](Mixed/Program.mist) prints `3` twice across the two runs. The named string copy also carries a runtime integer. The guard preserves its three factory parameters and field. Separating the known argument from the routed one would require checking each position in the copy key.
- [DefaultView](DefaultView/Program.mist) prints `1` and `0` off. On, the string copy initializes its field to `""` yet keeps three parameters because a sibling is open to `unknown`. Emitting that sibling stops with `MIST0424` for the storage default of `T`, before Roslyn inspection. A decision per receiver at both signature and call sites would separate the string case. It would still need a policy for constructing the view.

### Constructors

The stored list also feeds static methods, generated constructors, factories and their callers. Filtering the owner's entries leaves the enclosing declaration to answer for its own parameters. `ConstructorWitnesses.ForCreation` already sees the concrete product in the body. For example, all three `MultiFactory<Widget>` methods emit direct construction, including the integer and Boolean overloads.

- [RuntimeConstruction](RuntimeConstruction/Program.mist) prints `7` in both modes. A shared factory creating `Ring<n>` needs the caller's value. In the combined build the three remaining parameters belong to shared `WitnessFactory<T>`, its static holder and the accessor for that holder. Its instance and static holder both keep the delegate.
- [FactoryView](FactoryView/Program.mist) prints two sevens in both modes. `Factory<Item, int>` emits `new Item()` but retains a field and three parameters because `Factory<Item, unknown>` exists. The unused tag shows why a decision on the entire family is too broad. Specializing signatures per target or proving independence of the tag would remove the redundancy.
- [Factories](../specialize-all/Factories/Program.mist) prints `7` and `x` off. On, the two ambiguous calls (`CS0121`) disappear along with their delegates. The two declarations of `Box__Standard_Int32.__New(int)` still collide (`CS0111`). These static implementations of constraint interfaces come from separate demands for `int` and for a parameter that closes to `int`. Reconciling them after substitution is separate work. The combined error count drops by exactly those two calls.

### Context keys

`Ordinals` supplies signatures, call arguments, forwarding, interface bridges and the frame for a body. A key is known when every parameter comes from a known owner or from the method's own known copies, including its extension block. Without an entry in that frame the body already spells the closed key through `EmitContextKey`. The two string copies distinguish `Peek<string>()` from `Peek<MistContext.Optional<string>>()`. StructuredContext matches all 3,142 bytes, including a shadowed key, a method reference, an extension and interface calls.

No context parameters remain in the combined build. [ContextView](ContextView/Program.mist) shows a limit outside it. Both modes print `optional` twice even with a required string in scope. On, both `Read` copies still take a key because of the sibling with an unknown tag. As with FactoryView, the key depends only on the known first argument. A finer check must give the same answer at the view call, any bridge and the concrete entry.

## Reproduction

I used macOS arm64, SDK 10.0.113 and the pinned Storm submodule. From the repository root with SDK 10 selected, run the following commands. Use a fresh CLI process per setting.

```sh
taskpolicy -a dotnet build Mist.slnx
cli=Source/Mist.CLI/bin/Debug/net10.0/osx-arm64/mist.dll
unset MIST_SPIKE_SPECIALIZE_ALL
MIST_SPIKE_REPORT="$PWD/off.tsv" taskpolicy -a dotnet "$cli" run samples/AllFeaturesV2 --quiet > off.out
cmp off.out samples/__baselines__/AllFeaturesV2.out
MIST_SPIKE_SPECIALIZE_ALL=1 MIST_SPIKE_REPORT="$PWD/on.tsv" taskpolicy -a dotnet "$cli" run samples/AllFeaturesV2 --quiet
awk -F '\t' '$1=="site" && $2~/Witnesses$/ {n[$2]++} END {for (k in n) print k,n[k]}' on.tsv
```

For each of the 119 references in the manifest I checked process status, empty stderr and byte equality to a fresh off control. The controls ran once before the changes. As in MIST-4559, temporary hosts for ClrRefReadonly, Tuples, TypeAliases and TypeUnions referenced one project each and called its `Program.RunDemo()`. All controls except TopLevelStatements also occur verbatim in the combined baseline. That standalone entry point has different output. No sample or baseline changed. No new tests or full test run were requested.
