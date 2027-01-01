# Model and backend review follow-up

MIST-4721. All six findings reproduced by inspection at `7a56add17`.
The locations below refer to that revision. Paths start in `Source/Mist`.
There are no intended language corrections or new baseline programs.

## Where each answer lives

| Finding and original location | Before and after | Readers |
| --- | --- | --- |
| Conversion rules in `ProgramModel/Construction/Resolution/TypeInterner.cs` lines 41–65 and `Backends/CSharpTranspiler/AmbientProvider/AmbientTypeProviderV2.cs` line 71 | Two late writers (the provider and the test stub) to zero. One driver default in `Driver/Contracts/CompilerOptions.cs`. | `ProgramModelBuilder.Build` line 25 passes the chosen rules into the model's interner. Standalone interners use the standard default. Forks and isolated tables keep the same instance. The public builder still accepts an independent provider. It projects types after source shells exist. |
| Collection reading in `ProgramAnalysis/Content/ArgumentTargets.cs` lines 66–75 and `ArgumentInput.cs` lines 30–32 | Three decisions including binding to one for settled arguments. `CallForm.TakesCollectionWhole` reads the selected match and expansion. | `ValueTargets` checks values, `ArgumentClosing` supplies `ClosingSites` and `RefinementAnalyzer`, and `FlowContent` projects closed inputs. All receive the method, constructor or initializer Add form. `PurityJudge.JudgeLends` supplies method and constructor forms to `ArgumentInput`. |
| CLR identity in `ProgramModel/Construction/Binding/TypeParts.cs` lines 141 and 164 | Two missing identity arguments to zero. | `CaptureScope` and `ReturnLengths` use the structural rewriter. A rebuilt construction retains `ClrNonVectorArrayRank` and a rebuilt function retains `ClrDelegateType`. Neither rewrite substitutes inside the nominal delegate. `TypeSubstitution` still owns generic substitution. |
| Backend type comparisons in `AmbientProvider/Conversions/EmittedType.cs` lines 152–164 and `UnionRepresentation.cs` lines 147–149 | One duplicate recursive walk and two duplicate boolean pairings to zero. | `HoldsUnknown` reads `TypeParts.Any` over `Structure`, including dependent arguments and enclosing types. `Spelt` uses `TypePairs.Tuple` and `InOrder` on the type arguments, still ignoring owners. The separate length erasure in `Carried` and aggregation of conversion evidence in `Check` are unchanged. |
| Qualified imports in `Test/Mist.Tests/Backend/AmbientTypeProviderV2AliasTests.cs` lines 34–62 | Zero independent expected sets to one with 19 names. | The alias test compares all same-name imports with that set and resolves each qualified name to its Standard instance. The round-trip loop still covers projection, emission and import-only declarations. |
| Shape filters in `AmbientProvider/Conversions/EmittedArgument.cs` lines 148–161 and `Binding/Expressions/IndexTarget.cs` lines 211–215 | Two expression lists (five and three kinds) to zero. One classifier in `ProgramAnalysis/Content/ValueDestination.cs`. | `EmittedArgument.Parts` selects arm, coalesce, lambda, array and flag roles. It shares the borrowed-element adjustment with `ValueTargets` and keeps explicit tuple mapping and block returns. `IndexTarget` selects arms, lambda results and target-typed array entries. `ClosingSites` excludes flag entries as before. |

## Compatibility checks

The retained form answers which argument supplies the collection. Ranking,
implicit conversion, diagnostic recovery and the purity rule have distinct
obligations. The following experiments used the same project paths.

- `ArrayItem` prints `1` on both compilers. An `int[]` supplies one element
  of `params Row[]` where `Row` aliases `int[]`. `TypedArray` prints `2`.
- A pure caller still has to admit a read of an external enumerable passed
  alone, even if it supplies one element. Restricting purity to whole
  collections made the following program print `1`. The original and
  delivered compilers both refuse the lend with MIST0138.

```mist
using Standard;
type Row = int[];
class Program {
    static pure int Count(params Row[] rows) { return rows.Length; }
    static pure int One(int[] a) { return Count(a); }
    public static void Main() { int[] a = [1, 2]; Console.WriteLine(One(a)); }
}
```

- A lone candidate may win before applicability is checked.
  `CallForm.ForLoneCandidate` marks a remaining unchecked single element.
  Given `static void Take(params int[] items) {}` and
  `string[] a = ["x"]; Take(a);`, forcing expansion changed MIST0157's
  destination to `int`. Both final readings report `string[]` to `int[]`.
- When the ranking and conversion targets disagree, the form leaves the
  reading open for analysis. Forcing the ranking target in
  [Whole](call-form.md#implicit-conversions-at-a-single-collection-argument)
  replaced MIST0157 (`Box` to `int`) with MIST0736. The original diagnostic
  survives. The other four examples in that note also keep their results.
- An open or mismatched pack keeps its positional or unpaired check.
  Constructor chains and calls without a retained form keep the prior
  fallback. Indexer checks keep their existing targets pending the owner
  decision below.

## Inherited indexers

In `Binding/Indexability.cs` lines 298–305 and 321–324 a receiver reaching
several closings can select a temporary parameter. The restored declaration
and the form can therefore name different parameter objects. The following
probe reaches both closings.

```mist
using Standard;
abstract Table<T> { int this[T key] { get; } }
abstract Both : Table<int>, Table<string> {}
class Lookup : Both {
    public int this[int key] { get => key; }
    public int this[string key] { get => key.Length; }
}
Both t = new Lookup();
Console.WriteLine(t[2]);
Console.WriteLine(t["abc"]);
```

Both compilers report MIST0736 about an open type. An experimental build
remapping each match's declaration to the original slot gave the same
failure. Using `Lookup` directly prints `2` and `3`. Using `Table<int>`
for just the first read prints `2`. Removing both reads succeeds.
The emitter's closed-type check does not read the index form. There is
no demonstrated failure attributable to the copied parameter, so the
remap is absent.

## Tests and state

Five new Tier 1 cases check collection targets, recovery and single
enumerable inputs. Three new Tier 2 cases cover the alias set, runtime
identity across a rewrite and the purity refusal. One new Tier 3 case
checks model composition with an empty provider. No cases were removed
or moved between tiers.

No new field or settable property is mutated after initialization.
`CallForm.UncheckedElement` is initialized on a fresh record copy only
by `ForLoneCandidate`. The driver default is immutable. The conversion
override is init-only. There are no compiler thread-static, thread-local
or async-local fields. The one `AsyncLocal` spelling in `TreeBuilder.Contexts`
describes emitted code. Neither frontend directory names `Mist.Backends`.
No owner document, Storm source, sample or baseline changed.

## For the owner

Should a scalar expand into a `params` indexer? Variadics requirement
13.1 marks a value parameter as flattened and 13.6 requires emitted
`params`. Requirements 13.2 and 13.7 specify collection and refusal
for **methods**. They do not settle indexer access.

```mist
using Standard;
class Bag {
    public int this[params int[] items] { get => items.Length; }
}
Console.WriteLine(new Bag()[1]);
```

`ParamIndex` gets MIST0157 at line 5, column 29 on both builds, converting
`int` to `int[]`. If expansion applies, keep declared storage separate
and use the matched conversion target in `Indexability.WrittenAgainst`
and `IndexBinder` for conversion and recording. `ValueTargets`,
`RefinementAnalyzer.NeedIndex`, flow inputs and emitted accessor calls
would need the same distinction. If it does not apply, reject that
declaration or disable expansion when `Indexability.SelectAmong` asks
overload resolution for a candidate. In that case keep the declared
target through analysis and emission.
