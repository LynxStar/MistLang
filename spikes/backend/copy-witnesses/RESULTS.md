# Witnesses in per-closing copies

## Measurements

Each row includes the preceding changes. Counts come from the unchanged [SpikeReport.Inspect](../../../Source/Mist/Backends/CSharpTranspiler/Lowering/SpikeReport.cs), which visits Roslyn parameter nodes even in failed compilations. Fields, arguments, properties and helpers such as `__New` are outside these counts.

| AllFeaturesV2 | Default | Constructor | Context key | Closing | Total | Combined result | Separate matches |
| --- | ---: | ---: | ---: | ---: | ---: | --- | ---: |
| Off | 30 | 56 | 11 | 27 | 124 | Baseline | 119 |
| On at [MIST-4559](../specialize-all/RESULTS.md) | 34 | 58 | 19 | 25 | 136 | 51 errors | 110 |
| After defaults | 3 | 58 | 19 | 25 | 105 | 51 errors | 110 |

I remeasured both starting combined rows at `35ae7c720`. The starting standalone column comes from [the prior sweep](../specialize-all/SAMPLES.tsv). [SAMPLES.tsv](SAMPLES.tsv) compares every new run to that list.

## What the emitter had to learn

| Channel | Question and changed routine | Source lines added / deleted |
| --- | --- | ---: |
| Default | Which declared parameters need a default factory? `DefaultWitnesses.Elements` | +21 / −1 |

Source counts use `git diff --numstat` under `Source/` per channel. The first row includes two new helpers, `UnionSpecialization.HasKnownCopies` and `Known`. A caller asking for parameters often has no active callee copy. Both sides can see the same planned family. I require a nonempty plan with all instances concrete, free of unknowns, captures and routed slots. This conservative test avoids changing a shared signature. It can retain a redundant parameter in a concrete sibling.

### Defaults

Both the storage demand and the zero needed to initialize a field go through `Elements`. Filtering there also changes call arguments, constructor overloads, factory signatures and stored fields. Existing substitution already gives `Defaults<Widget>.Get` the expression `Widget.__CreateDefault()`. Method copies already filter their own constraints in `MethodEmitter.Kept` and `DefaultWitnesses.MethodArguments`.

- [RuntimeDefault](RuntimeDefault/Program.mist) prints `4` in both modes. Its shared `Box<Cell<n>>` has the same three parameters as the remaining `WitnessBox<T>` in ClosingOperations. The constructor, marker overload and factory need a way to recover the value from the call site.
- [Mixed](Mixed/Program.mist) prints `3` twice across the two runs. The named string copy also carries a runtime integer. The guard preserves its three factory parameters and field. Separating the known argument from the routed one would require checking each position in the copy key.
- [DefaultView](DefaultView/Program.mist) prints `1` and `0` off. On, the string copy initializes its field to `""` yet keeps three parameters because a sibling is open to `unknown`. Emitting that sibling stops with `MIST0424` for the storage default of `T`, before Roslyn inspection. A decision per receiver at both signature and call sites would separate the string case. It would still need a policy for constructing the view.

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
