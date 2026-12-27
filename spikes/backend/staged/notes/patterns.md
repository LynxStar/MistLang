# Patterns and type tests

The comparison starts at `2bfe473bc` and uses the .NET 10.0.113 SDK on macOS with `taskpolicy -a` and polling file watchers. The sample run is the measure of whole programs. The staged census continues past refusals to measure what step building and the check can do.

## Results by construct

The count in the third column is the number of formerly affected bodies that now lower completely. A body can occur in several rows. Where a different operation still blocks a body, the last column identifies it.

| Starting refusal | Coverage | Bodies through | Evidence and limit |
| --- | --- | ---: | --- |
| Tuple over a tuple value | Brought over | 17/18 | Stored, inline, nested, erased, correlated and pack subjects share ordered part tests. Tuples.RunDemo still needs tuple-to-tuple conversion. |
| RegexLiteralExpression | Brought over | 2/2 | Compiled literals, text, conversions and partial and full tests run. The independent StandardSurface sample encounters an enumerator layout later. |
| Moving an owned scrutinee | Brought over for all census sites | 6/6 | Flags transfer custody on the binding path. A temporary that must resume after a failed guard still gets a named refusal. |
| Member outside supported places | Partly | 1/3 | Tuple fields and Result payloads can be projected. SwitchExpressions runs. ClosingComposition.Ancestors needs conversions. AnonymousTypes still lacks storage for the receiver. |
| Through a union, refinement or dependent captures | Partly | 4/8 | Capture reads precede the guarded tests, including tests through alternatives. Abstract slot reads without evidence or storage and conversions still block bodies. |
| RegexPattern | Brought over | 3/3 | Absolute full matches include multiline and free-spacing cases. |
| Closed abstract to closed abstract | Partly | 0/3 | Runtime type and constituent probes replace the kind-pair refusal. Reaching the next operation can require a closed conversion or a slot unavailable through the abstract receiver. |
| Narrowed optional used by reference | Brought over for addressable payloads | 1/3 | A presence guard protects the payload place. ClosingAsync.NarrowedOptional lowers. The two other bodies need conversions. A CLR nullable value without a writable payload is refused. |
| Narrowed optional read as closed struct | Brought over | 0/2 | Read the canonical payload. Further conversions still block the enclosing bodies. |
| Closed struct to closed struct | Partly | 1/3 | A slot can be stored, literal or inherited. AncestorLabel lowers. Binding across layouts may require copying or converting storage. |
| Tuple deconstruction with dependent captures | Brought over | 0/2 | Captures precede the initializer. ClosingEvaluation and ClosingOperations still need independent conversions or expressions. |
| LiftedType to closed class | Brought over | 4/4 | All four Typed specializations lower through the ordinary array test. |
| List pattern with a slice or optional input | Brought over | 0/1 | A demanded slice uses the selected method or range indexer. Ordinary range indexing outside the pattern still blocks SliceableTypes. |
| Narrowed optional read as closed class | Brought over | 0/1 | Same payload path as a struct. |
| Function to function | Partly | 0/1 | Uses the existing runtime probe and entry tag when needed. Function and class conversions still block ClosingUnions.Delegates. |

## Ownership of the changes

- `FlowContent.Tuple` supplies the closed width, selected alternative or candidate sequence. `Success` supplies binding, presence and tuple constituent evidence. `FlowInputs` exposes the closed type pack. `BodyContent` is the door for these answers.
- `BodyLowering.TuplePatterns.cs` owns guarded projection of a tuple subject. It uses `Projection` from Packs, the same `MatchParts` for inline and stored tuples, and the existing `All`, `Any`, `Observe` and `StepScope.Evaluate` windows. Unknown-width erased values require an ITuple test and a length test before indexing. `BodyLowering.Values` builds a whole inline tuple from saved inputs when needed. `PackArray` also serves argument packs.
- `FlowContent.TupleField` centralizes the mapping from a named or positional field to a tuple index. The separate lookups in FlowPlaces and pattern member reads are **fixed**. Observation paths still have one home in SharedPaths. The list schedule supplies demanded positions and whether a suffix uses the count. BodyLowering.Operators reuses the indexer's argument transport for projected calls.
- `ValueConversions.Probes` keeps nested length paths. `RuntimeValues.Tests` supplies projected slot checks and uses the existing SlotRefinements intervals. The flow answer can discharge a check when the original expression already proves the bound. A read on an inherited slot reuses `RuntimeValues.Argument`. `ProjectPart` and `TestSlots` apply the same projection and interval code on each reached path. Literal sequence length and a runtime closing's length both read ArrayLength. Their two sources of evidence, ValueConversions and RuntimeValues, are **listed** because a type-only probe also serves checked views and a captured interval requires body evidence.
- `BodyLifetimes.Element`, `Binding` and `Bindings` specialize the existing plan. ReleaseDuties passes these answers to Releases and the BodyPaths check. Steps reuse the guarded acquisition and scope-exit mechanism. Deconstruction uses the existing capture schedule and now honors the release of each element. The ResourceTransfer comparison exposed the missing Token(21) release.
- Optionals canonicalizes a narrowed payload once for both reads and places. Places uses the existing payload location and presence guard. OptionalStorage distinguishes a writable address from a value read. The two possible descriptions of the payload type are **fixed** in NarrowedPayload.
- `TreeBuilder.Regex.cs` owns compiled .NET regex construction, member spelling and first-use storage for patterns. The duplicate full-match boundaries in analysis and emitted tests are **fixed** by sharing `RegexSyntax` with LiteralPredicates through ProgramFacts. The predicate keeps its original expression and options. StepEffects treats regex execution as potentially throwing while a release is owed. The small overlap with conversions is the intrinsic regex-to-text and text-to-regex action in FlowOperands and the existing conversion call path.
- Step data carries the operations through the existing references, effects, checking, cleanup and tree passes. Stack-only pattern locals use scoped storage. The first SizedSequencePatterns experiment hit C# escape errors on these locals. Scoped declarations fixed the errors and the sample now runs.
- `PatternStepTests.cs` covers the internal sequence of guards and projections with hand-built inputs. The other additions extend the existing alternative, runtime value and body lifetime tests. None of these tests compiles a program.

## State and boundaries

The only new mutable field is `TreeBuilder.patterns`, a readonly ordered dictionary per builder. Only `TreeBuilder.Regex.cs` writes it, on first use, and builds its support file. TreeBuilder.cs checks whether a file is needed. Entries follow the traversal order. New record members are immutable inputs. The lowering reuses the existing local, binding and release maps and sends output through StatementWriter. No field is reassigned to pass a frame or intermediate answer.

| Stopping result | Seen | Evidence |
| --- | --- | --- |
| A stage has to decide program behavior | No | The new answers for projection, captures, slots, ownership and regex conversions are under analysis. Outside Facts, the only ProgramAnalysis import is Content. |
| A rule needs the surrounding expression or position | No | Tests consume the held operand, match path and scope. Tuple indices identify payloads. The same test helper runs in an is-expression, conjunction or switch arm. |
| Forbidden state, position table or old emitter | No | Searches under Staged find neither old emitter namespace nor ambient field. A Source search outside the two old folders finds the string spelling an emitted AsyncLocal in TreeBuilder.Contexts and the Storm submodule's parser-template strings and tests. These hits are string literals or test names. No changes to the submodule, standard emitter or rule decisions. |

## Measurements

| AllFeaturesV2 census | Starting branch | This change |
| --- | ---: | ---: |
| Bodies reached | 3,189 | 3,209 |
| Bodies lowered | 3,047 | 3,101 |
| Bodies refused | 142 | 108 |
| Bodies rejected by the check | 0 | 0 |
| Crashes | 0 | 0 |
| Statements reached | 12,653 | 12,673 |
| Statements lowered | 10,456 | 11,072 |
| Statements refused | 2,197 | 1,601 |
| Distinct body blockers, grouped by measure.py | 92 | 77 |
| Distinct declaration refusals | 8 | 8 |
| Lowered members marked as waiting | 129 | 131 |

The census uses `MIST_STAGED_CENSUS` with a quiet staged build and `measure.py`. It counts reached bodies, including newly reachable dependencies. The before/after multiset of lowered owner, member, origin and size has no losses. The check runs on all 3,101 lowered bodies. In an ordinary staged run, AllFeaturesV2 still stops with `MIST0736` on tuple-to-tuple conversion. Standard exits 0 and matches all 112,314 bytes of the 3,863-line baseline.

### Whole samples

`spikes/backend/staged/samples.sh` compares 124 projects. Matches rise from 80 to 86, including 83 of 115 standalone executables. There are 38 refusals, zero differences among successful runs and zero C# compile failures. The starting staged output of every previously running executable is preserved. Testing is a library and passes its five tests on both pipelines. Its runner paths and timings are incidental.

| Newly matching sample | Previous first refusal | Result |
| --- | --- | --- |
| BitwiseOperators | RegexPattern | Fixed, identical stdout |
| FlowFacts | RegexPattern | Fixed, identical stdout |
| RegexLiterals | RegexLiteralExpression | Fixed, identical stdout |
| ResourceTransfer | Moving the owned subject | Fixed, identical stdout including Token(21) |
| SizedSequencePatterns | Stored tuple | Fixed, identical stdout |
| SwitchExpressions | Pattern member | Fixed, identical stdout |

Three other first refusals advanced past a pattern or literal. Ownership reaches bodyless Clone, RuntimeDependentValues reaches PropertyReferenceExpression in FixedTag.SlotText and StandardSurface reaches representation of the array enumerator. All other first refusals remain the same. The four shared entry-point refusals are ClrRefReadonly, Tuples, TypeAliases and TypeUnions. The table lists all 34 staged-only refusals, kept at the named limits of this task.

| Sample | Kept staged limit |
| --- | --- |
| `AnonymousTypes` | type: AnonymousType (local). |
| `AutomaticClone` | bodyless member Clone. |
| `CSharpInteropV2` | conversion: closed class to class. |
| `ClrCallContracts` | conversion: primitive to class. |
| `ClrCatch` | call: local function. |
| `DelegateFuncConversion` | access: conditional through closed class. |
| `DependentTypes` | access: property with accessor bodies or on an abstract. |
| `DropSemantics` | release of elements in supplied storage ListʹUnrestricted<SharedResource>. |
| `EfCoreMigrations/App` | call: local function. |
| `EfCoreMigrations/App.Data` | base constructor without a layout. |
| `EnumObjects` | conversion: primitive to class. |
| `ExplicitClosingImplementations` | bodyless member Set_Label. |
| `FirstClassFunctions` | coalescing: over closed class. |
| `GenericSelfReceivers` | call: static member of a generic type no closing is known for. |
| `LendableComposites` | parameter: an optional or a union of an owned struct lent as its lender's storage. |
| `NewtypeClones` | access: static member of a generic type no closing is known for. |
| `OpenUnions` | newtype conversion with readonly, owned or dependent storage. |
| `Ownership` | bodyless member Clone. |
| `PackedTypes` | expression: CastExpression. |
| `ProofArithmetic` | call: local function. |
| `QualifiedArrayStorage` | expression: AsyncBlockExpression. |
| `ResultFoundation` | call: local function. |
| `RuntimeDependentValues` | expression: PropertyReferenceExpression. |
| `SliceableTypes` | expression: IndexExpression. |
| `SourceList` | discard of CsElement. |
| `StampableTypes` | call: open argument slot. |
| `StandardList` | conversion: closed class to class. |
| `StandardSurface` | representation of Standard.Array<Int32, unknown>.Enumerator. |
| `StructuredConcurrency` | different wait conventions on abstract slot Read. |
| `SubstructuralFieldDiscipline` | expression: AsyncBlockExpression. |
| `TopLevelStatements` | top-level statements or an unresolved entry point. |
| `TuplePatternMatching` | conversion: tuple to tuple. |
| `VariadicSpecialization` | unfilled slot Apply. |
| `VoidType` | constructor delegation after other steps or inside a guarded region. |

### Direct comparisons

Each new program ran via both pipeline selectors with separate output directories. All ten started with staged `MIST0736` on the base. All ten now exit 0 on both with identical bytes. Slashes separate lines.

| Program | First base refusal | Final stdout |
| --- | --- | --- |
| PatternsBoxed | Dependent test | `True True True / True True True / False False True / False False False` |
| PatternsCaptures | Deconstruction capture | `capture / pair / 2 7` |
| PatternsCorrelation | Stored tuple | `first second2` |
| PatternsMove | Moving scrutinee | `use 1 / end 1 / 2 / end 2 / done` |
| PatternsOptional | Narrowed reference | `12 21` |
| PatternsPack | LiftedType value | `two 1x other other` |
| PatternsReads | List slice | `count / item 0 / range / item 3 / 2 / count / item 0 / count / 3` |
| PatternsRegex | Regex literal | `\d+ True False / False / True / a` |
| PatternsSlots | Dependent test | `three / True 3 3 True True / other / False -1 -1 False False` |
| PatternsTuples | Stored tuple | `ok 4 / False / a 2 / a / x2 pair other` |

- **Fixed**. The initial two-case boxed probe printed `True False True / False True False` on staged and two rows of `True True True` on standard. A literal closing and a stored slot can use distinct C# types. RuntimeValues.BoxedClosing and CanHold identify compatible storage keeping the ordinary type arguments. TreeBuilder.Carriers projects the slot from each reachable representation in declaration order. TestSlots still owns the interval comparisons. **Kept limit**. Replacing the print in PatternsBoxed.Test with `if (boxed is Cell<n> bound) { Console.WriteLine(bound.Read()); }` prints `3 / 3` on standard. The base refused dependent tests. Staged now reports `MIST0736` for binding across distinct boxed closing layouts. Producing the bound value would require a storage conversion.
- **Fixed**. The initial correlation lowering visited an incompatible payload and refused a primitive conversion. The binder's selected constituent now limits which projections run.
- **Fixed**. An early proof shortcut erased the test for another capture in ContextFactsTests. Reuse now requires the original expression's written type and its interval evidence. A synthetic subject alone keeps the particular capture check.
- The regex requirements 7.4, 8 and 9 in [mist-regex-type](../../../../specs/mist-regex-type/requirements.md) supply full matching, compiled literals and reusable compiled patterns. The staged tree uses qualified names and guarded steps.
- [Runtime-dependent-values requirement 9](../../../../specs/runtime-dependent-values/requirements.md) gives a name its proved refinement, and a literal its singleton. PatternsSlots deliberately tests a length of 3 with a name whose runtime value is 2.

### Existing probes

All 164 existing projects under programs and facts/programs retained staged exit, stdout and stderr byte for byte. This includes the four probes using the WaitReceiver fixture built as described in [CALLS.md](../facts/CALLS.md). There were 127 equal successes, 16 identical refusals, eight expected differences and 13 other existing staged refusals. The first six expected differences below are stdout comparisons. [Wave 1](wave-1.md) records the reasons.

| Expected difference | Standard | Staged | Reason |
| --- | --- | --- | --- |
| L00 | read after | read before | Tuple input saved before conversion |
| L01 | bump ran, threw True | threw True | Earlier initializer throws first |
| L02 | N 0, matched True | N 1, matched True | Transfer copies the value |
| L03 | after twice | before twice | Save before formatting |
| L05 | after | before | Save tuple input before the getter |
| L06 | after | before | Save list input before Count |
| ConstructorThatThrows | Opens Handle(60) | Also drops it | Both throw and exit 134, staged unwinds the field |
| ArgumentIndexerRef | MIST0626 | 2 / 2 | Staged lends the index argument |

The following outcomes are **kept** as measured on the parent. Each staged outcome is MIST0736. [Wave 2](wave-2.md) has the full probe readings.

| Probe | Standard | Staged limit |
| --- | --- | --- |
| CallWaitingExtension, CallWaitingPattern | MIST0627 | Local function call |
| CopyOfNestedOwned | Runs | Nontrivial owned parameter storage |
| ReadLentOptional | Runs | Optional or union of a lent owned struct |
| ReadLentSlot, ReadReferenceSlot | Run | Reference parameter on an abstract slot |
| ReadSelfCaptured | Runs | Function captures struct storage |
| StructMemberThatWaits | Runs | Waiting member uses its own struct storage |
| WaitInGetter | Runs | Waiting getter |
| WaitingFunctionToSuppliedCode | Runs | Supplied code receives a waiting function |
| AbstractAfterRebind | Runtime binder exception, exit 134 | Construction of a generic view closed with unknown |
| ArgumentRefReturnPack | MIST0003 on reference escape | Reference rebind without a surviving place |
| CallWaitingConstructor | Runs | Waiting constructor |

## Verification

The hand-built tests add three Tier 1 cases for nested length paths, literal slot evidence and compatible boxed layouts. Five Tier 2 cases cover correlated alternatives, the selected payload, binding custody, guard order for erased tuples and a refined regex guard. The full solution passed 39,772 tests across four assemblies. The solution build reported zero warnings and errors and `dotnet format Mist.slnx --verify-no-changes` passed. The final census after formatting was byte-identical to the preceding census.