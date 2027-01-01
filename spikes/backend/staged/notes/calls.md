# Calls, function values, conversions and operators

MIST-4613, based on `ea9092f26`. This is a partial bringover. The standard emitter and the decisions of existing rules are unchanged. All figures use .NET 10.0.113 on macOS.

## Coverage

The [census](../CENSUS.md) counts a whole body only when lowering and the body check both succeed. Reaching more calls also discovers more specializations, so the denominators change.

| AllFeaturesV2 | Bodies lowered / reached | Statements lowered / reached | Bodies refused | Check rejections | Crashes |
| --- | ---: | ---: | ---: | ---: | ---: |
| Before | 2,186 / 2,680 | 6,196 / 11,601 | 494 | 0 | 0 |
| After | 2,330 / 2,778 | 6,880 / 11,878 | 448 | 0 | 0 |

All previously lowered bodies remain, comparing multisets of owner, closed member signature, origin and statement count. The gain is **144 bodies and 684 statements**. Git additions against the base are **668** lines in `Staged/` and **93** in `ProgramAnalysis/`, or **1.11** added lines per newly lowered statement including analysis. The counts exclude tests, programs and notes and do not subtract deletions.

The original 17 rows touch 142 distinct bodies. Of those, 52 now lower. The most frequent remaining obstacles in the other 90 are additional captures on `FromSource` (15), closed class conversions (14), closed struct conversions (11), unknown locals and values (10 each), calls reported as local functions (8), Result construction (5) and dependent member captures (5).

The counts below are bodies mentioning each refusal before and after. Rows overlap. Losing a refusal can expose another one in the same body.

| Refusal | Before → after | Coverage and remaining limits |
| --- | ---: | --- |
| Built-in operator over a non-primitive | 6 → 3 | Partial. Intrinsic newtypes use the underlying operation and the declared result conversion. Same-type reference equality works. Packed, anonymous and unsupported generic operands remain. |
| Spread, variadic or defaulted arguments | 17 → 0 | Partial. Order comes from `MemberRun.Follow`. Save a spread once, project its elements, retain empty reads, transfer the suffix and collect the closed pack. Omit native defaults. Open slots and spreads needing a reference conversion remain refused. |
| Closed struct to closed struct | 16 → 11 | Partial. Copy matching accessible fields and install literal values into the existing runtime slots of the same struct. A different field layout, a dependent base or a narrowing proof needs more. |
| Function reference without a matching static signature | 5 → 2 | Partial. Match against the selected closed signature. Context, catch and argument adaptations remain limited. |
| Closed class to closed class | 13 → 14 | Not brought over. These are dependent closings in `RuntimeDependentValues`. Distinct generated classes need a shared representation to preserve identity. Creating another object would break aliases. One more case is now reached. |
| CastExpression | 13 → 4 | Partial. Numeric, preserving, declared and newtype conversions. Dependent captures and conditional conversions still need other work. |
| TupleDeconstructionStatement | 7 → 0 | Brought over for closed tuples, including converted elements. Bind from one saved initializer. Dependent captures remain refused. |
| Local function | 13 → 8 | Partial. Named local declarations and calls support forward references, captures and recursion. Generic, context and ref-return locals remain limited. The old diagnostic also covers supplied calls with no declaring type. |
| Field outside supported places | 6 → 3 | Partial. Tuple and pack projections follow the storage path. Anonymous and dependent shapes still have gaps. |
| IndexExpression | 8 → 2 | Partial. Strings and previously supported array and indexer paths work. Custom slicing and dependent receivers remain. |
| Returns a reference or a loan | 19 → 0 | Brought over for addressable places. Retain the reference when binding a local. Some owned or optional lenders remain refused. |
| Call through a value that is not a function | 7 → 0 | Brought over for matching by-value shapes, including named CLR delegates. Reference-shaped delegates remain unsupported. |
| ThisExpression | 10 → 0 | Brought over. A custom clone conversion uses its source parameter for the implicit receiver. |
| FieldReferenceExpression | 9 → 0 | Brought over for implicit receivers and stored pack elements. |
| Instance member without a receiver | 8 → 0 | Brought over where the receiver is supplied by the body or the conversion. |
| CloneExpression | 6 → 0 | Partial. Flat copies and selected clone bodies work. Lifted and recursive owned copies remain refused. |
| Newtype conversion with non-field storage | 10 → 0 | Brought over for matching automatic backing slots. Read and write storage directly. Six other conversions still encounter the readonly, owned or dependent storage guard. |

Among the 448 refused bodies, `measure.py` counts generic construction in 61, Result construction in 60, unknown in 36, receiver or context binding in 32, Result propagation in 28, context clauses in 28, with blocks in 23, constraint constructors in 22 and type tests across unions, refinements or captures in 22. Eighteen still encounter a tuple pattern, including cases needing a type test, a pack or correlation. Plain tuple values use their ordered part tests.

## Programs

| New program | Matching stdout or observation |
| --- | --- |
| CallsBits | `5 3 -2147483648 -5 16`. The emitted sum of variables is `(a + b)`. The overflowing sum of literals retains `unchecked`. |
| CallsPacks | `pair` twice, then `0 9 -1` and `True`. Each of the two tuple producers runs once. |
| CallsRefs | `3 4 3 2` through a ref return, rebinding, readonly alias and CLR output argument. |
| CallsFunctions | `8 9 6 4 11 5` from captured receivers, a static group, recursion, a declared async function and a closed method group. |
| CallsDelegate | `True False` through a predicate and back to a structural function. |
| CallsInitializer | `123 b` from ordered Add calls and a string index. The call to JsonEncodedText.Encode leaves the encoder at its native default. |
| CallsConversions | `7 4 5` from backing storage and one custom clone per direction. |
| CallsOperators | `4 4 True 6` from wrapped addition, widening, comparison and mixed operands. |
| CallsPackStorage | `8 x` after an aggregate assignment and a write through an element. |
| CallsStorage | `4 7 9` after widening the struct and then mutating the source. |

[The comparison script](../samples.sh) exercised 124 projects through both pipelines. **45 matched**, up from 42. The other 79 were refused. No project differed on stdout or failed C# compilation. The three fixed samples were **LocalFunctions**, **ReadonlyLocals** and **RefParameters**. The standard `AllFeaturesV2` run matched all 112,314 bytes of the checked-in baseline.

These are the other first diagnostics that moved relative to [the starting table](../SAMPLES.md). Each is **kept** because the previous construct now lowers and the next one is still unsupported. All first diagnostics outside the task are unchanged.

| Sample | Next obstacle |
| --- | --- |
| BitwiseOperators | Regex pattern |
| CallableInference | Unit local for the final void result |
| ClrCallContracts | Optional to unknown |
| ClrFlags | Unknown local |
| ClrRefInterop | Dictionary representation |
| DelegateFuncConversion | Conditional access through a closed class |
| EnumObjects | Optional over List construction |
| FirstClassFunctions | List construction |
| GenericSelfReceivers | Closed class to a constructed generic |
| NewtypeClones | Static member with no known generic closing |
| QualifiedArrayStorage | Pattern binding of an owned value |
| StampableTypes | Open argument slot |
| StandardSurface | Array enumerator construction |
| TuplePatternMatching | Tuple conversion |
| VariadicSpecialization | Unfilled Apply slot |
| Variadics | Member of a constraint through a type parameter |

The remaining unchanged refusals and their exact messages are in the starting table. In particular, `ClrCatch` and `EfCoreMigrations/App` still reach the broad local-function diagnostic. `SliceableTypes` still reaches custom slicing.

## Pipeline differences

The comparison covered all 125 existing spike and facts projects and the ten new programs. All 87 prior staged successes retained their exact stdout. Six more existing projects now run and match, and all ten new projects match. The standard results for the original 125 were unchanged. Two existing refusals changed to more specific obstacles, described below under `ArgumentRefReturnPack` and `OutOverwrite`.

The [eight known exceptions](wave-1.md) are expected. These programs retain their original staged behavior.

| Program | Expected difference |
| --- | --- |
| L00 | The conversion sees the saved input before mutation. Standard reads it afterwards. |
| L01 | The throwing initializer prevents the bump on staged. Standard performs the bump. |
| L02 | The property pattern observes the copy at transfer. Staged reads 1 and standard reads 0. |
| L03 | Interpolation and concatenation use the tuple value saved before formatting. Standard reads it later. |
| L05 | The abstract getter runs after the tuple input is saved. Standard reads the input later. |
| L06 | The list count runs after the saved input. Standard reads the input later. |
| ConstructorThatThrows | Both exit 134. Staged also drops the opened field on unwind. |
| ArgumentIndexerRef | Staged prints two lines of `2`. Standard stops at `MIST0626`. |

**Fixed** in the existing spike programs. `ArgumentFrozenPackSuffix` prints 5 and `ArgumentPackControl` prints 0, 1, 2. `PackRefTail`, `ReturnedPackTail` and `ReturnedAfterRebind` each print 9. `RefRebind` prints `1 9`.

**Kept** where the two pipelines still stop at different places, or only standard runs, in the spike programs.

| Programs | Reason |
| --- | --- |
| AbstractAfterRebind | Staged refuses a closing with unknown. Standard exits 134 during dynamic dispatch. |
| ArgumentContextPackSuffix | With block. |
| ArgumentRefReturnPack | Staged refuses the rebind with `MIST0736` because the ref suffix names an inner local. Standard reaches `MIST0003` for that narrower scope. |
| CallWaitingConstructor | Unsupported List construction. |
| CallWaitingExtension, CallWaitingPattern | Supplied call with no declaring type, reported as a local function. Standard reports `MIST0627`. |
| CopyOfNestedOwned | Copy requires recursively cloning owned storage. |
| OutOverwrite | The output argument lowers. Dictionary representation remains unsupported. |
| ReadLentOptional | Optional owner lent as storage. |
| ReadLentSlot, ReadReferenceSlot | By-reference slot on an abstract. |
| ReadSelfCaptured, StructMemberThatWaits | A struct receiver would cross a capture or wait. |
| WaitInGetter, WaitingFunctionToSuppliedCode | Waiting in an accessor or passing a waiting function to supplied code. |

A direct `ref int slot;` probe receives `MIST0374` on both pipelines. The declaration representation can carry an unbound reference, but the language requires an initializer. No existing diagnostic rule was relaxed.

## Boundaries and stopping results

1. **No semantic decision had to move into lowering.** The call schedule, bindings, actual storage and writes come through `BodyContent`. Analysis supplies the closed pack shape, constant pack length, reference lifetime and conversion information. `ProgramFacts` exposes the existing delegate signature calculation. Waiting and storage still operate on lowered bodies. The existing check caught a narrowed optional used as a reference during development. It now gets a named refusal before an unproved read can be built.
2. **No expression required a rule keyed on its surroundings.** Projections use the bound spread, storage path or tuple part. A local function keeps one identity for a declaration and all calls. A clone conversion obtains its receiver from its source parameter. The original unit-local restriction stays in force for every local, including one initialized by a call.
3. **No forbidden mechanism was needed.** A search of `Staged/` found neither of the old emitter namespaces nor thread-static state. Outside `Facts/` the only analysis import is `Mist.ProgramAnalysis.Content`. Saved spreads, bindings and functions refer to model objects and lowered locals, with no source-position table.

The only generic and dependent support added here consumes existing closed signatures, delegate arguments, pack fields and value slots. General generic construction, type-parameter dispatch, runtime type arguments, contexts and wider union handling remain outside this branch.

## Verification

The build and formatting checks passed on the implementation at `6d74d3321`. The full ledger run passed 39,740 tests across four assemblies. Tier 1 covers constant arithmetic printing, storage pairing and the direction of struct widening. Tier 2 covers pack binding and ref suffix lifetime. The first run exposed a diagnostic regression in `InspectionFindsBothOperandsAndTheFollowingStatement`. A standalone copy now requires a selected clone operation, so a hand-built unresolved clone retains its original expression refusal. The test is unchanged.

The sample table reproduced exactly on a second run. After the diagnostic correction, the census remained byte-identical, and focused reruns of `AutomaticClone`, `Ownership`, `CallsConversions`, `CopyOfNestedOwned` and `DeclaredCopies` preserved their results. The census measures step-building. A lowered body may still belong to a project that cannot finish a later stage.
