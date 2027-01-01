# Unknown, Result, unions and optionals

From `ea9092f26` to `92d3a9827` on `spike/staged-unions`, the staged emitter lowers **1,125 more statements** and **187 more bodies** in AllFeaturesV2. Ten more standalone samples match standard. The largest remaining limit in this family is moving ownership out of a matched value.

## What lowers

The two numeric columns refer to the original bodies with each blocker. A body can occur on several rows. “Now lower” counts whole bodies, so another unsupported expression can keep a body out after the named construct works.

| Original blocker | Bodies / statements | Now lower | Status and remaining limits |
| --- | ---: | ---: | --- |
| Unknown | 36 / 893 | 17 | Brought over. Object storage holds the value inside a union or optional. Dependent arguments, captures and supplied generic collections still stop callers. |
| Test through a union, refinement or dependent captures | 22 / 596 | 5 | Partly. Test the held value before running the predicate and binding. All nine remaining occurrences of this diagnostic are in RuntimeDependentValues. Dependent captures belong to the contexts work. |
| Test from unknown to a closed class | 14 / 445 | 5 | Brought over for closed classes. A concrete generic instance retains its identity through the unknown view. Runtime arguments and generic construction still block other bodies. |
| Result construction | 60 / 371 | 50 | Brought over. The selected success or failure case is independent of the payload type, even for overlapping cases. Local functions, contexts and ownership moves still block callers. |
| AsExpression | 7 / 156 | 3 | Brought over for identity, widening and checked extraction including predicates. The other bodies also contain casts or contexts. |
| Result propagation and ElementReadExpression | 28 / 142 | 22 | Brought over. One read supplies the tag and either the success payload or the error input to the bound failure return. Local functions and contexts still block callers. |
| Absence in a wider union | 16 / 140 | 14 | Brought over. Default carrier storage has an empty payload. The remaining bodies need a function reference or async block. |
| Test for a non-constituent | 7 / 121 | 2 | Brought over for runtime subtype checks, including a subtype below an entry. Casts, closed structured conversions and dependent tests remain. |
| Unsupported optional pattern | 17 / 113 | 15 | Partly. Presence guards opening and binding. EnumObjects.Json still needs an optional containing a supplied generic list. |
| Union of linear or relevant value | 7 / 87 | 2 | Partly. The selected payload can be released. Four bodies need an ownership move in a pattern. A zero-statement synthetic Standard.Result release chain is no longer reached because release branches on the case directly. |
| Optional of ownership-qualified value | 18 / 86 | 17 | Brought over for storage and nonmoving use. The remaining body needs an async block. |
| Optional of owned value | 9 / 45 | 9 | Brought over. Lending an owned struct through its lender's composite storage remains a separate refusal. |

The staged emitter also handles type literals (6 of 6 original bodies now lower), Result identity (6 of 6), a stored unit (4 of 6), generic classes closed with unknown (5 of 5) and synchronous function values inside unions. Unknown views use read-only field getters and forward reachable slots on the concrete closing. The view does not support inherited contracts, construction, by-reference signatures or arbitrary argument adaptation. General generic construction, async function values and tuple deconstruction remain outside this change.

## Coverage and cost

I used the [census procedure](../CENSUS.md) with .NET SDK 10.0.113. The census measures step construction. AllFeaturesV2 still has unsupported bodies on staged.

| Revision | Bodies reached | Lowered | Refused | Statements reached | Lowered | Refused | Rejected / crashed |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Base | 2,680 | 2,186 | 494 | 11,601 | 6,196 | 5,405 | 0 / 0 |
| This branch | 2,746 | 2,373 | 373 | 11,796 | 7,321 | 4,475 | 0 / 0 |

Of the net gain, 127 formerly refused bodies contribute 967 statements and 60 newly reached bodies contribute 158 statements.

Matching on declaring type, member, origin and statement count gives **156 distinct original bodies** on the twelve rows. Of these, 108 now lower, 47 still refuse and one synthetic body disappeared. No previously lowered body lost coverage. Among those 47 the most frequent obstacles are dependent pattern tests (9), generic construction (6), moving an owned scrutinee (6), with blocks (5) and conversions between closed structs (5). Across the entire census, generic construction blocks 61 bodies and 1,042 statements. Every built body goes through the check. There were zero findings.

| Production directory | Added | Deleted | Added per new statement |
| --- | ---: | ---: | ---: |
| Staged | 632 | 67 | 0.562 |
| ProgramAnalysis | 143 | 13 | 0.127 |
| Combined | 775 | 80 | 0.689 |

Counts use `git diff --numstat ea9092f26` on the two production directories, excluding tests, programs and documentation. The denominator is the net increase in lowered statements, including newly reached bodies.

## Whole programs

[The sample comparison](../samples.sh) went from **42 to 52 matches** across 124 projects, with **72 refusals, zero differences and zero C# compilation failures**. All 42 previous matches retained their output. New matches are `AsOperator`, `ExtensionMethods`, `NestedScoping`, `PatternMatching`, `RefinementComparison`, `RefinementTypes`, `TypeValues`, `UnknownReadonlySemantics`, `UnknownType` and `VoidValueLiteral`.

Nine sample refusals advanced past the assigned constructs. The new first obstacles are cloning in AutomaticClone, CLR collection storage in ClrSlotFilling, generic list construction in CompoundAssignment, moving a pattern in Ownership, a nonprimitive operator in ProofArithmetic, a local function in ResultFoundation, a tuple pattern in SizedSequencePatterns, a waiting abstract slot in StructuredConcurrency and guarded constructor delegation in VoidType. Other first diagnostics stayed unchanged from [the base table](../SAMPLES.md).

| New program | What the two runs compare |
| --- | --- |
| UnionsHeld | Optional widening, zero boxed as unknown, generic view and concrete recovery, spreading, absence, refinement and checked extraction |
| UnionsCases | Optional Result payload, overlapping success and failure types, union display and widening to unknown |
| UnionsResults | Single evaluation and early return on failure, successful continuation and switch binding |
| UnionsUnit | Unit as an absent Result value, propagation and an empty optional through unknown |
| UnionsTypes | Unit from a call with an observable effect and a type literal |
| UnionsFunction | A delegate opened and called through a union |
| UnionsEndings | Absent and present linear values, a wide union and a relevant optional, in release order |
| UnionsTests | Subclass below a constituent and checked array lengths through unknown |
| UnionsStorage | In-place mutation of an optional struct, followed by boxing and checked recovery |

## Pipeline differences

I ran all 134 spike and facts projects through both pipelines. All nine new programs match. Of the 125 base projects, all 87 successful staged runs and the intentional throw retained exit status, stdout and stderr. Of 37 refusals, 36 retained the same diagnostic and AbstractAfterRebind advanced. Across both pipelines 89 outputs match, seven successful staged runs differ as expected, one constructor throws as expected and 37 staged projects refuse (16 with identical diagnostics on both pipelines).

| Program | Disposition | Observation |
| --- | --- | --- |
| L00 | Expected | The conversion sees the saved input before mutation. |
| L01 | Expected | The first initializer throws before the bump runs. |
| L02 | Expected | The property pattern sees the transferred copy with N equal to 1. |
| L03 | Expected | Both interpolation and concatenation see the saved tuple input. |
| L05 | Expected | The abstract getter runs after the tuple input is saved. |
| L06 | Expected | Count runs after the list input is saved. |
| ConstructorThatThrows | Expected | Both exit 134. Staged also drops Handle(60) while unwinding. |
| ArgumentIndexerRef | Expected | Standard reports MIST0626. Staged prints 2 twice. |
| RefinementTypes | Fixed | A union printed its payload, then an unsorted carrier name. The carrier now prints Union_Byte_Int32. |
| ExtensionMethods | Fixed | The supplied Type.Of intrinsic maps to GetType, giving System.String and Int32. |
| UnionsUnit | Fixed | Opening the unit case as an optional tried to cast ValueTuple to string. The carrier stores absence and the test prints True. |
| UnionsHeld | Fixed | Optional numeric widening originally refused. The guarded conversion prints 3 and -1. |
| UnionsStorage | Fixed | PayloadPlace originally refused. Conditional mutation and the recovered value both print 3. |
| StructuredConcurrency | Fixed to named refusal | An abstract slot projected Task of int as int. A wait-convention mismatch now reports MIST0736 before C# compilation. This is the only extra wait guard. |
| VoidType | Fixed to named refusal | Unit equality exposed a missing operator. With equality handled, constructor delegation after other steps reports MIST0736. |
| AbstractAfterRebind | Kept | Standard still throws a runtime binder exception. Staged now gets past the unknown closing and stops at RefRebindStatement. |

The [wave-one probe list](wave-1.md#other-probe-refusals) gives the remaining differences on refused programs. ReadLentOptional still needs a loan of composite storage. ArgumentRefReturnPack retains the standard ref-assignment compile error and the staged refusal on reference rebinding. No new disagreement between successful runs was kept.

## Stopping results

1. **No missing analysis decision.** FlowContent.ValueOf supplies the selected case, bound failure return, view and type referent. FlowContent.Success supplies guarded openings and bindings. ValueConversions chooses routes and probes. ValueEndings supplies case-specific release actions, including recursive chains. The [facts table](../FACTS.md) names the readers.
2. **No position rule.** The same action lowers at a declaration, in a nested expression or on return. Propagation uses the bound failure statement and the captured error operand. The hand-built propagation test checks both reads against the same saved result.
3. **No forbidden dependency.** The two [boundary searches](../STAGES.md#the-facts-interface) returned only `using Mist.ProgramAnalysis.Content;` outside Facts and no references to either old namespace or ThreadStatic. Temporaries, alternative tags and ownership state belong to the current body or stored value. No position table or mutable static cache was added.

## Verification

All builds, comparisons and test runs used background priority on macOS. The full solution build had zero warnings and errors. `dotnet format Mist.slnx --verify-no-changes` exited cleanly. Standard ran AllFeaturesV2 with empty stderr and matched all 112,314 bytes of the tracked baseline.

The unfiltered `dotnet test Mist.slnx` run at `TestResults/ledger/20261227-112400-3-QGHA5W` passed **39,746 tests** across four assemblies, with no skips and an empty failure file. Tier 1 covers conversion decisions, probes, release selection and lowering a hand-built request. Tier 2 covers the flow answers and a recursive release through a Result and a union. The existing Tier 6 baseline remains the only full-system test. The programs above are separate comparison probes.
