# Supplied code

MIST-4627 starts at `3000cae49`. All six standalone samples now run and match. The first stop for the whole staged program moves to a conversion with no route.

## Results

Each row started with MIST0736. The stdout column gives lines and bytes compared with the standard run. Each [probe](../programs/) also stopped on this family at the starting revision. The last column gives its matching output, with slashes between lines.

| Sample | Brought over | Stdout | Probe and output |
| --- | --- | ---: | --- |
| DropSemantics | Yes. Query predicates become single-expression lambdas, including nested callbacks. Cleanup refuses trees that still need statements. | 93 / 3,094 | SuppliedQuery `2 True` |
| NewtypeClones | Yes. Supplied members use the backing receiver and the closed argument and result slots. | 52 / 2,064 | SuppliedClone `4 iST MIST` |
| StandardList | Yes. Projected references reach CLR collection storage and cleanup follows the list's ownership mode. | 155 / 1,861 | SuppliedList `0 / released / end / released` |
| EnumObjects | Yes. Optional values keep an addressable slot through generic calls. Atomic operations cover native, wrapped, optional and boxed enums. | 20 / 465 | SuppliedExchange `[Void] Closed Closed` |
| StandardSurface | Yes. The cursor keeps a closed outer storage type even with unknown length. Copies advance independently. | 33 / 936 | SuppliedCursor `11 15` |
| ProofArithmetic | Yes. The selected member for multiplication has a Mist body on a primitive owner. The declaration queue reaches it and emits its signature and body together. | 47 / 1,548 | SuppliedOperator `18 -1` |

The staged whole-program run of `AllFeaturesV2` exits 1 with `MIST0736` for `conversion: analysis gives no route`. Its earlier stop was the query operator. Standard exits 0 with empty stderr and exactly the 3,863 lines and 112,314 bytes in `samples/__baselines__/AllFeaturesV2.out`.

### Samples

[`samples.sh`](../samples.sh) moved from [109 matching projects of 124](../SAMPLES.md) to **115 of 124**, with nine unchanged refusals, zero differences and zero compilation failures. On the standalone measure the change is **104 to 110 of 115**. The table above accounts for every changed row. For all six, both pipelines now agree with stdout and stderr captured from standard at the starting revision. The comparison builds libraries and uses the test command for Testing.

### Census

Both measurements used `MIST_STAGED_CENSUS` and `measure.py`. This counts step building before layout. The declaration queue still uses `BodyCheck.Lower` for every built body.

| Revision | Lowered / reached bodies | Refused | Lowered / reached statements | Refused | Check findings | Crashes | Waiting members |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Starting revision | 3,392 / 3,409 | 17 | 12,369 / 12,880 | 511 | 0 | 0 | 153 |
| Supplied code | 3,448 / 3,463 | 15 | 12,601 / 12,941 | 340 | 0 | 0 | 154 |

The two formerly refused bodies are `AnyOverHeldResources` (30 statements) and `NewtypeClones.Program.RunDemo` (141). Newly reached bodies account for another 61 statements. All 15 remaining refusal rows, including secondary reasons, agree byte for byte. They concern PackedTypes, ResultFoundation and RuntimeDependentValues.

## Responsibilities

* `TreeBuilder.Supplied.cs` maps selected external signatures to the CLR operations that implement them, including projection through an intrinsic clone.
* `Supplied*` manifests and Mist sources isolate execution probes outside the test suite.
* `TreeBuilder.Exchanges.cs` supplies atomic operations for closed value layouts outside the CLR generic operation's supported set and enum comparison through object storage.
* `BodyLowering.Collections.cs` sequences calls that exchange ownership with target collection storage. It reuses the release and loop builders.
* `FlowContent.Invocation` uses the existing `QueriedLambdas` decision. `MemberRun.Query` reaches the supplied carrier and `StepScope`. `MakeFunction` preserves quotation through wait rewriting. `TemporaryFolding` folds the quoted function at its use, `TreeCleanup` checks the resulting expression, and `SourcePrinter` gives each lambda its own parameter names while keeping captures in scope.
* `RelevantHandoffs`, `HeldOperands` and the existing repeated-index plan distinguish storage reads, fresh values and shared indices. `ReleaseDuties` projects those answers. `MethodKey.Retained` keeps loans distinct through resolution, naming, the body request and `BodyLifetimes.Of`. The check reads the same request. `BodyLowering.Deferred` protects fresh callback inputs. A repeated reference index is held for the statement.
* `ValueEndings` supplies the collection action, matching removal methods, closed element and applicable derived cleanup. `ElementChange` carries the answer. `ReleaseActions` uses the same ordered loop for ordinary cleanup and a clear. `BodyPaths` checks that acquired inputs marked by `ReleasedInput` receive their release. Method groups, direct calls and indexer writes enter the same mutation builder.
* `TreeBuilder.Loans` keeps reference arguments at the original location up to the call. A projected element parameter uses the CLR List value slot. Actual CLR by-reference slots keep their argument modifier. `SuppliedTypes` chooses when atomic exchange needs a bridge. `TypeLayout.Native` owns the native enum decision.
* `SuppliedTypes` keeps the nested owner separate from the nested type's arguments. For arrays the CLR cursor is a `ReadOnlySpan<T>.Enumerator`. `Representation.Holds` marks it stack-only. `TaskStorage` adapts the CLR result of the supplied task combinators. This is limited to call representation. The wait analysis change preserves the quotation bit when rebuilding a function.
* `TreeBuilder.Target` projects the receiver for supplied methods, properties and indexers. `CopiedStorage` includes private static slots. `TreeBuilder.Declarations` makes the required clone accessors and wrapper construction available to companion code. `TypeLayout` preserves public automatic class properties for reflection. Transferred fields that must be writable stay fields.
* `CloseDeclarations` retains the bodies declared on primitives. `Representation` gives these members a companion owner while leaving the primitive value layout alone. `TreeBuilder` emits the companion with an explicit instance input where required. `WaitSafety` now names the missing closed-signature category. `FlowContent.ValueOf` selects checked clone arithmetic from the model and `BodyLowering.Operators` wraps its success or carries the failure.

### State and shared decisions

No mutable compiler fields were added. The existing `ExtensionCarriers.projected` dictionary distinguishes the query and enumerable carriers for one declaration. Its sole writer is `ExtensionCarriers.Supplied`. Companion names and temporary buffers are local to their builders. New record data is immutable after construction. The generated program's atomic bridge has one private readonly monitor object, initialized once. Only the caller's location is updated.

* Fixed shared decisions. `OperatorBinder.CheckedName` owns the arithmetic helper spelling used in binding and the new answer. Layout and atomic calls share `TypeLayout.Native`. List mutations and final release share `ValueEndings.Collection`. Quotation reuses `QueriedLambdas.Of`. The old emitter and existing diagnostic decisions are unchanged.
* The facts search outside `Facts/` yields only `using Mist.ProgramAnalysis.Content;`. The old emitter import and thread-static search has no matches. A metadata scan of `Mist.Core.dll` found only the nine exempt generated parser thread fields outside the old folders. All 2,722 writable static fields in analysis, the model and staged are compiler-generated delegate caches. No authored static field was added. The existing emitted context type name contains `AsyncLocal`. The [cache inventory](caches.md) covers the existing readonly state.
* No change under Storm at `b71f60543`, in the two old emitter directories, or in the analyzer rules. Neither the conversion routes nor constructor waits were changed.

### Stopping results

1. **No missing analysis decision.** The binding, query and lifetime answers reach lowering through `ProgramFacts`, `BodyContent` and `ReleaseDuties`. The retained accessor test supplies a hand-built field read to verify the distinction.
2. **No positional emission rule.** The call carries its selected member and passing modes. Quotation follows the selected query signature. Lifetime choices use the source of an input, including a projection producing fresh elements, and the plan's repeated-use fact. Query cleanup checks the lambda's own final body.
3. **No forbidden mechanism.** No ambient state, position-indexed side table or old emitter call was needed. The new identity component is an immutable list of formal slots, shared by calls with the same duties irrespective of their source locations.

### Differences and limits

* **Fixed.** The first runnable DropSemantics lost fresh releases and released held fields and a repeated index too early. Storage loans and explicit takes follow [drop semantics 6.5–7](../../../../specs/drop-semantics/requirements.md). Callback inputs from held lists remain held. Fresh inputs from direct calls and inline projections end after use. The query's parameter spelling is observable through `ToString()`.
* **Fixed.** The CLR list calls alone omitted drops on remove, replacement, clear, failed insertion and derived storage. A subsequent run released two borrowed elements. The projection mode on the list carries the loan even when its element is an unqualified class. [Standard library 5.17](../../../../specs/standard-library/requirements.md) requires the Mist releases, including continued cleanup on failure.
* **Fixed.** The CLR rejected generic atomic exchange on a nullable enum at runtime. [Enums 9.8](../../../../specs/enums/requirements.md) requires those calls, including boxed comparisons. Unsupported value layouts use a guarded read and update. Boxed enums use an object compare-exchange loop. The probes exercise successful and failed comparisons, without a concurrent stress test.
* **Fixed.** Forwarded clone members and access to copied storage, JSON-visible properties, primitive member signatures, checked clone arithmetic, cursor construction and task result layouts are exercised by the six runs above. An intermediate printer change reused a loop name across ordinary blocks. Independent name scopes now begin at lambdas.
* **Shared refusal during probe design.** Both pipelines diagnosed MIST0301 for `Word.ToLower`. The string declaration provides `Substring` and `ToUpper`, which the retained probe uses.
* **Expected negative case.** `SuppliedQueryBlock` includes an effect before the predicate result. Standard fails in C# with MIST0003. Staged exits 1 with MIST0736 for a lambda expression tree requiring statements or unsupported expressions, before creating any output files. The two-predicate `SuppliedQueryChain` prints `1 True` on both. Both probes previously hit the initial query refusal.
* **Expected existing differences.** The [wave 3 comparison](wave-3.md) gives the individual outputs and policies. L00, L03, L05 and L06 preserve read order. L01 observes the earlier throw. L02 copies at transfer. ConstructorThatThrows unwinds the acquired field on the failing path. ArgumentIndexerRef can lend the index.
* **Expected existing differences.** StructMemberThatWaits preserves receiver mutation. CallWaitingExtension, CallWaitingPattern and FunctionsWait run the selected waiting forms despite the standard limits. AbstractAfterRebind, ArgumentRefReturnPack and CallWaitingConstructor retain the named staged refusals for a generic view, a nonsurviving place and a constructor wait respectively.
* **Outside this work.** The other standalone stops are OpenUnions (closed overload collision), PackedTypes and RuntimeDependentValues (routes), ResultFoundation (field access) and SubstructuralFieldDiscipline (constructor wait). ClrRefReadonly, Tuples, TypeAliases and TypeUnions have no standalone entry on either pipeline.

## Verification

The measurements, verified builds and tests used macOS background priority and .NET SDK 10.0.113. The program checks used separate output and binary directories. Two independent builds of each of SuppliedExchange, SuppliedOperator and SuppliedQuery produced identical relative C# paths and bytes (3, 7 and 2 files respectively).

Tier 1 tests use hand-built inputs for quoted folding and refusal, closed cursor storage, distinct parameter duties, loan projections and removal by value. A Tier 2 test follows an indexer call from a hand-built field read through accessor lowering. The focused ledger `TestResults/ledger/20261227-155238-2-m2F8hv` passed 309 tests. No new test compiles a program.

`dotnet build Mist.slnx` reported zero warnings and zero errors. `dotnet format Mist.slnx --verify-no-changes` exited 0 after making the grouping of boolean expressions explicit. The full `dotnet test Mist.slnx` ledger at `TestResults/ledger/20261227-155322-3-HcMI1t` passed all 39,805 tests across four assemblies, without skips, missing results or failures.

The 203 pre-existing programs under `programs/` and `facts/programs/` ran against both pipelines at the starting revision and again with these changes. All staged exit codes, stdout and stderr were identical to the starting revision. All standard exit codes and stdout were identical as well. Between pipelines there were 172 matching successes, 16 matching refusals and exactly the 15 expected differences above. The eight new probes add seven matching successes and the deliberate negative case.
