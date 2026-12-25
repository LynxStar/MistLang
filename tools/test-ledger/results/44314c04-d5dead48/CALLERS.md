# Caller and assertion ownership map

Source `44314c04628c6b68864c4110b6f78a50319fc22d`; all counts below come from `attribution` in `observations.json.gz`. `derived.json.gz` retains every runtime call, complete input, stack, diagnostics, identities, related case candidates and assertion map. Counts are invocations, not elapsed shares.

| Source site | Member | Observed calls | Active test methods |
|---|---|---:|---:|
| `Test/Mist.Tests/Backend/AsyncBindingTests.cs:179` | `MethodNamed` | 4 | 3 |
| `Test/Mist.Tests/Backend/AsyncBindingTests.cs:202` | `InitializerIn` | 13 | 9 |
| `Test/Mist.Tests/Backend/AsyncCompletionTests.cs:150` | `ModelFor` | 9 | 9 |
| `Test/Mist.Tests/Backend/CastEmissionTests.cs:58` | `Emit` | 6 | 2 |
| `Test/Mist.Tests/Backend/CloneConversionEmissionTests.cs:257` | `CloneConversionFixture` | 1 | 0 |
| `Test/Mist.Tests/Backend/ClrSpellingTests.cs:44` | `EveryTopLevelIntrinsicTypeStandardDeclaresIsListed` | 1 | 1 |
| `Test/Mist.Tests/Backend/ClrSpellingTests.cs:59` | `EveryListedNameIsAStandardDeclaration` | 1 | 1 |
| `Test/Mist.Tests/Backend/ClrSpellingTests.cs:88` | `TheEmittedFileCarriesOnlyTheSourcesUsings` | 1 | 1 |
| `Test/Mist.Tests/Backend/ClrSpellingTests.cs:119` | `EmitBody` | 2 | 2 |
| `Test/Mist.Tests/Backend/ConstructorConstraintInterfaceEmissionTests.cs:51` | `Model` | 1 | 1 |
| `Test/Mist.Tests/Backend/ExtensionCarrierEmissionTests.cs:190` | `Emit` | 1 | 1 |
| `Test/Mist.Tests/Backend/GenericMethodGroupEmissionTests.cs:75` | `Emit` | 11 | 3 |
| `Test/Mist.Tests/Backend/ImplicitConversionEmissionTests.cs:138` | `AFieldInitializer_IsCastToTheParameter` | 1 | 1 |
| `Test/Mist.Tests/Backend/ImplicitConversionEmissionTests.cs:184` | `Emit` | 20 | 9 |
| `Test/Mist.Tests/Backend/IntrinsicCloneEmissionTests.cs:119` | `EmitDeclaration` | 7 | 6 |
| `Test/Mist.Tests/Backend/IntrinsicSupplyTests.cs:86` | `StandardIntrinsicFixture` | 1 | 0 |
| `Test/Mist.Tests/Backend/NarrowArithmeticEmissionTests.cs:65` | `Emit` | 11 | 2 |
| `Test/Mist.Tests/Backend/NestedGenericTypeEmissionTests.cs:43` | `EmitDeclaration` | 3 | 1 |
| `Test/Mist.Tests/Backend/NestedIntrinsicTypeEmissionTests.cs:94` | `Emit` | 6 | 6 |
| `Test/Mist.Tests/Backend/PackElementDefaultEmissionTests.cs:83` | `Model` | 1 | 1 |
| `Test/Mist.Tests/Backend/PackForwardingEmissionTests.cs:47` | `Model` | 1 | 1 |
| `Test/Mist.Tests/Backend/PackSlotBridgeEmissionTests.cs:39` | `Model` | 1 | 1 |
| `Test/Mist.Tests/Backend/PackWidthEmissionTests.cs:48` | `Model` | 1 | 1 |
| `Test/Mist.Tests/Backend/ParamsCollectionEmissionTests.cs:28` | `Model` | 1 | 1 |
| `Test/Mist.Tests/Backend/ParenthesesMethodBodies.cs:16` | `Emit` | 2 | 2 |
| `Test/Mist.Tests/Backend/SpanLengthResolutionTests.cs:40` | `DiagnosticsFor` | 5 | 2 |
| `Test/Mist.Tests/Backend/StackallocLengthWideningTests.cs:33` | `ProgramModelToAnalysis_KnownLengthsWidenIntoStandardUnknownLengthAliases` | 8 | 1 |
| `Test/Mist.Tests/Backend/StackallocLengthWideningTests.cs:62` | `UnknownDependentSlotsPreserveDomainAndOrdinaryTypeArgumentRestrictions` | 4 | 1 |
| `Test/Mist.Tests/Backend/StackallocTests.cs:70` | `Initializer` | 5 | 5 |
| `Test/Mist.Tests/Backend/TaskCombinatorEmissionTests.cs:17` | `EmitRun` | 2 | 2 |
| `Test/Mist.Tests/Backend/UnionPatternMatchingEmissionTests.cs:22` | `EmitRun` | 1 | 1 |
| `Test/Mist.Tests/Backend/UnionSpecializationTests.cs:302` | `ANewtypeReachesASpecializedSourceAsTheClosedTypeItIs_NotThroughAHolder` | 3 | 1 |
| `Test/Mist.Tests/Backend/UnionSpecializationTests.cs:343` | `AGenericNewtypeEmittedPerInstance_ReachesItsSourceAtThatInstance` | 7 | 1 |
| `Test/Mist.Tests/Backend/VoidPatternEmissionTests.cs:75` | `EmitRun` | 12 | 4 |
| `Test/Mist.Tests/Construction/RegexLiteralSugarTests.cs:33` | `Bound` | 7 | 2 |
| `Test/Mist.Tests/Integration/StandardClonableTests.cs:39` | `ACloneCalledThroughTheStandardSlotOnAnOrdinaryReceiver_IsAdmitted` | 2 | 1 |
| `Test/Mist.Tests/Integration/StandardListPurityTests.cs:66` | `Errors` | 2 | 2 |
| `Test/Mist.Tests/ProgramAnalysis/ClonableNewtypeConversionDecisionTests.cs:226` | `Build` | 13 | 4 |
| `Test/Mist.Tests/ProgramAnalysis/ClonableNewtypeConversionDecisionTests.cs:233` | `BindAccepted` | 1 | 1 |
| `Test/Mist.Tests/ProgramAnalysis/DecodedSliceDecisionTests.cs:37` | `Findings` | 8 | 2 |
| `Test/Mist.Tests/ProgramAnalysis/IntrinsicIndexDecisionTests.cs:113` | `Build` | 24 | 5 |
| `Test/Mist.Tests/ProgramAnalysis/NewtypeLiteralDecisionTests.cs:135` | `Build` | 18 | 6 |
| `Test/Mist.Tests/ProgramAnalysis/RangeIndexMemberDecisionTests.cs:107` | `AnIntegerAssignment_DoesNotInventAnImplicitIndexConversion` | 2 | 1 |
| `Test/Mist.Tests/ProgramAnalysis/RealFlowDecisionTests.cs:339` | `BoundNumericConversionsPreserveOnlySupportedRealFacts` | 3 | 1 |
| `Test/Mist.Tests/ProgramAnalysis/RealImplementationDecisionTests.cs:92` | `Analyse` | 4 | 1 |
| `Test/Mist.Tests/ProgramAnalysis/RefinedReturnContractDecisionTests.cs:187` | `Analyse` | 14 | 4 |
| `Test/Mist.Tests/ProgramAnalysis/SpanLengthDecisionTests.cs:306` | `Build` | 15 | 5 |
| `Test/Mist.Tests/ProgramAnalysis/StoredRangeDecisionTests.cs:274` | `BuildResolved` | 2 | 2 |
| `Test/Mist.Tests/Semantics/ConstructedGenericMemberAccessTests.cs:280` | `AStandardCombinatorResolvesAtTheInstantiationNamed` | 1 | 1 |
| `Test/Mist.Tests/Semantics/IntrinsicCloneTests.cs:118` | `Build` | 16 | 5 |
| `Test/Mist.Tests/Semantics/RegexChainSelectionTests.cs:135` | `Initializer` | 5 | 4 |
| `Test/Mist.Tests/Semantics/RegexChainSelectionTests.cs:145` | `Errors` | 8 | 3 |

All 52 sites are observed. Two class-fixture constructor calls have no active test-method frame. Their consuming cases are retained by class. A lazy initializer’s active method identifies its first trigger; the full consumer-class case set retains subsequent assertions. Theory case candidates are a conservative join by method; the probe captures complete runtime source inputs but does not inject a new xUnit case context or claim an execution-ID join for indistinguishable parameter rows. The TRX has each execution ID, parameters/display name, multiplicity, precision, outcome and timestamps.

All calls use `HasStandardLibrary=true`, 38 cached Standard units plus one newly parsed Probe unit, Library output, csharp backend, fresh temporary options path, and a new `StandardInteropAmbient(null)`. Source-only options are checked against the restored helper, not inferred from a stack string. Runtime input flag totals are 182 nonempty statements/types; 37 statements only; 77 types only; 3 both empty. Empty Probe bodies can carry significant declarations and bound methods in extraTypes.

# Per-file requirements and next falsifying questions

Every original assertion invocation/arguments and runnable trait is retained in `source.json.gz` and `ownership.json.gz`. The intended owner below distinguishes the assertion from its upstream preparation. A direct input is a subsequent research prerequisite, not a retained candidate or an approved tier migration. No claim establishes that all 38 Standard files are minimal for a binding assertion.

| File | Assertion owner and invariant | Preserved lifecycle and next input question |
|---|---|---|
| `Test/Mist.Tests/Backend/AsyncBindingTests.cs` | frontend declaration/binding: Task/ValueTask aliases, async signatures, Drop selection, implicit versus written await and async-context markers | per invocation. TaskResult and actual Drop declarations must remain; split declaration-shape checks from bound call-context checks |
| `Test/Mist.Tests/Backend/AsyncCompletionTests.cs` | backend lowering/body emission: scope-exit task completion, conditional/discarded tasks, assignment transfer, retroactive promotion and negative no-promotion | per invocation. construct task/drop bodies with method/ownership facts and preserve promotion-scope disposal |
| `Test/Mist.Tests/Backend/AwaitedCallParenthesesTests.cs` | backend body emission across binding seam: declared and promoted async call precedence, synchronous lambda blocking; both callees per row | existing lazy state; exact static/instance/fixture field and value callers in source index. retain both callees and all 34 generated distinct statements; direct body graphs must retain promotion facts |
| `Test/Mist.Tests/Backend/CastEmissionTests.cs` | backend expression/body emission: regex-to-string/operator-chain casts and arithmetic operand parentheses | per invocation. direct CastExpression and conversion-chain inputs; preserve all six theory rows and binding guards |
| `Test/Mist.Tests/Backend/CloneConversionEmissionTests.cs` | backend declaration/lowering emission: private/protected generic clone accessors, directions/holders, constraints, conditional calls/indexers/method groups and absent conversions | per invocation; existing xUnit class fixture. preserve shared class fixture, emitted-text memoization, closure map and every direction/member assertion |
| `Test/Mist.Tests/Backend/ClrSpellingTests.cs` | mixed declaration census / backend emission / file seam: two complete Standard declaration name censuses; two body spelling assertions; one emitted-file using and call assertion | per invocation. real declaration censuses require real Standard; MIST-2462 owns the two body rows, no repair here; file seam retains cleanup |
| `Test/Mist.Tests/Backend/ConstructorConstraintInterfaceEmissionTests.cs` | backend constraint lowering/emission: open constructor constraints, closed interface/factory uniqueness, generic positions and declared parameters | existing lazy state; exact static/instance/fixture field and value callers in source index. direct constructor constraints/closures and all closings; preserve static lazy model and duplicate-count assertions |
| `Test/Mist.Tests/Backend/ExtensionCarrierEmissionTests.cs` | backend extension lowering/emission: stated/inferred generic carrier arguments, constraint clauses, context entry and owned-parameter drops | existing lazy state; exact static/instance/fixture field and value callers in source index. direct extension/constraint graphs; existing hand-built Tier 2 rows provide a separate input mechanism |
| `Test/Mist.Tests/Backend/GenericMethodGroupEmissionTests.cs` | backend specialization/body emission: inferred/explicit generic method-group and lambda arguments, generic caller and optional specialization | per invocation. direct selected method/arguments and specialization inputs; preserve all source-specific chosen targets |
| `Test/Mist.Tests/Backend/ImplicitConversionEmissionTests.cs` | backend expression/type emission: all conversion sites, enum/newtype/operator/regex chains, one-evaluation foreach/deconstruction and field/return emission | per invocation. preserve selected conversion chains, bound target slots and all emitted-string/regex assertions |
| `Test/Mist.Tests/Backend/IntrinsicCloneEmissionTests.cs` | mixed declaration transformation / backend emission: intrinsic backing/wrapping/copy conversions, generic and class clones, short circuit spelling; narrow arithmetic already hand built | per invocation. real member inheritance cases differ from direct narrow-operator emitter rows; preserve both and seven builds rather than case count |
| `Test/Mist.Tests/Backend/IntrinsicSupplyTests.cs` | real Standard declaration/CLR supply audit: complete intrinsic supply census and specific structural/metadata/respelled entries; Int32 carrier body | per invocation; existing xUnit class fixture. real Standard and CLR metadata are the assertion input; keep provider disposal and per-class fixture census |
| `Test/Mist.Tests/Backend/NarrowArithmeticEmissionTests.cs` | backend body emission: narrow byte/sbyte/short/ushort wrap-back and widened/comparison negative controls | per invocation. construct typed arithmetic/operator graphs preserving operand/result types and eleven cases |
| `Test/Mist.Tests/Backend/NestedGenericTypeEmissionTests.cs` | backend type/body emission: nested generic enclosing instantiation in local, method signature and creation | per invocation. direct constructed enclosing/nested type graphs retaining three assertions |
| `Test/Mist.Tests/Backend/NestedIntrinsicTypeEmissionTests.cs` | mixed backend emission / generated runtime shape: Span/ReadOnlySpan enumerator nesting, array enumerator struct/use flag and user nested types | per invocation. distinguish four real intrinsic inputs from user nested types and no-build runtime-emitter shape assertion |
| `Test/Mist.Tests/Backend/OperandParenthesesEmissionTests.cs` | backend emission across binding seam: coalescing/right/looser/tight operands and source-parentheses erasure | existing lazy state; exact static/instance/fixture field and value callers in source index. retain all 22 distinct bodies and all 22 theory cases; one lazy build supplies them |
| `Test/Mist.Tests/Backend/PackElementDefaultEmissionTests.cs` | backend pack lowering/emission: generic defaults per pack element and width, parameterless constructors, restated defaults | existing lazy state; exact static/instance/fixture field and value callers in source index. direct resolved pack/default inputs must retain every named closed width and storage/default form and lazy lifecycle |
| `Test/Mist.Tests/Backend/PackForwardingEmissionTests.cs` | backend pack specialization/emission: forwarded pack destinations/constructors and all reached widths | existing lazy state; exact static/instance/fixture field and value callers in source index. preserve symbolic forwarding edges, every closing and static lazy lifetime |
| `Test/Mist.Tests/Backend/PackSlotBridgeEmissionTests.cs` | backend pack lowering/emission: explicit slot bridges, tuple/no-bridge cases, restated defaults and specialized conformer | existing lazy state; exact static/instance/fixture field and value callers in source index. preserve closed conformances, widths and count/absence assertions, one lazy model |
| `Test/Mist.Tests/Backend/PackWidthEmissionTests.cs` | mixed backend width decision / type emission: pack widths under base-list closings and defaults, plus direct width decision rows | existing lazy state; exact static/instance/fixture field and value callers in source index. separate hand-built width decisions from ten emitted-body rows; preserve widths and one lazy build |
| `Test/Mist.Tests/Backend/ParamsCollectionEmissionTests.cs` | backend parameter emission: params array/optional/list/enumerable/span and headed collection spellings | existing lazy state; exact static/instance/fixture field and value callers in source index. parameter inputs can be directly owned; preserve all six types and static lazy lifecycle |
| `Test/Mist.Tests/Backend/ParenthesesMethodBodies.cs` | shared backend input preparer: distinct statements become named methods once; emits with IntrinsicSupply and AsyncPromotion scopes | per invocation. both parent classes and every generated method need attribution; this helper is not a test case |
| `Test/Mist.Tests/Backend/SpanLengthResolutionTests.cs` | real Standard declaration/frontend lookup: Length stays the declared dependent type parameter without duplicate/missing-member diagnostics | per invocation. real Array/Span declarations are required to detect a duplicate declaration; preserve MIST0302/MIST0301 absence checks |
| `Test/Mist.Tests/Backend/StackallocLengthWideningTests.cs` | mixed frontend conversion / analysis seam: known-to-unknown dependent lengths, element aliases, domain/type-argument refusals and direct refinement control | per invocation. preserve eight integration and four refusal inputs plus the no-build hand-built control |
| `Test/Mist.Tests/Backend/StackallocTests.cs` | mixed frontend binding / backend expression emission: mutable/readonly/default span target, user struct element and stackalloc keyword | per invocation. real length-indexed aliases matter to binding; emitter-only keyword can take its owned expression |
| `Test/Mist.Tests/Backend/TaskCombinatorEmissionTests.cs` | mixed backend runtime/body emission: async wrapper shape, observed versus discarded combinator calls and Used state | per invocation. runtime-shape assertion needs no model; call assertions require chosen task result and discard facts |
| `Test/Mist.Tests/Backend/UnionPatternMatchingEmissionTests.cs` | backend type/body emission: catch-all union carrier pattern | per invocation. direct union carrier/pattern graph; preserve temporary reset and constraints |
| `Test/Mist.Tests/Backend/UnionSpecializationTests.cs` | mixed backend specialization / clone emission: most cases use shell ProgramModelProbe; ten real-Standard clone cases assert closed inaccessible accessors | per invocation. only two direct Standard sites count here; preserve unrelated shell cases and all clone source/target directions |
| `Test/Mist.Tests/Backend/VoidPatternEmissionTests.cs` | backend pattern/type emission: optional/null versus tagged unit, generic struct optional, union and widened unknown | per invocation. direct optional/union/pattern graphs with value/reference kind; keep positive and negative emission forms |
| `Test/Mist.Tests/Construction/RegexLiteralSugarTests.cs` | frontend binding sugar: literal regex construction/casts versus runtime casts/new expressions | per invocation. Regex constructor/cast signatures and literal contents must remain; preserve three runtime and four literal rows |
| `Test/Mist.Tests/Integration/StandardClonableTests.cs` | real Standard declaration/conformance seam: ordinary and intrinsic receiver Clone through IClonable slot and generic bound | per invocation. real IClonable declaration and intrinsic conformance are the claim; both routes remain |
| `Test/Mist.Tests/Integration/StandardListPurityTests.cs` | real Standard declaration/analysis seam: actual List constructor/local reader/mutator purity promises and unrestricted receiver refusal | per invocation. full real declaration promises are the claim; preserve exact Count/local readonly/refusal message details |
| `Test/Mist.Tests/ProgramAnalysis/ClonableNewtypeConversionDecisionTests.cs` | mixed frontend clone construction / analyzer / declaration identity: all accepted/refused clone conversions, alias/self-typed/generic direction and operator identity | existing lazy state; exact static/instance/fixture field and value callers in source index; existing xUnit class fixture. class fixture batches admitted casts, lazy declarations and refusal; direct graph decision inputs need separate prerequisite |
| `Test/Mist.Tests/ProgramAnalysis/DecodedSliceDecisionTests.cs` | mixed frontend decoding / analyzer flow: decoded and captured string lengths admit/refuse indexes/ranges | per invocation. retain decoded literal values, slice/index facts and MIST0274 negative rows; rule-only graphs could own decisions |
| `Test/Mist.Tests/ProgramAnalysis/IntrinsicIndexDecisionTests.cs` | real Standard frontend index binding / analyzer seam: actual intrinsic index parameters, no user indexer, implicit conversion recording and bounds-only decisions | per invocation. real ArrayBounds/SpanBounds declarations matter to binding; separately own rule-only index facts |
| `Test/Mist.Tests/ProgramAnalysis/NewtypeLiteralDecisionTests.cs` | mixed frontend clone binding / analyzer / emitter: per-slot literal admission/refusal, generic/double clone casts and negative literal emission | per invocation. retain real intrinsic source clone members and both emitted/model/diagnostic contracts |
| `Test/Mist.Tests/ProgramAnalysis/RangeIndexMemberDecisionTests.cs` | mixed frontend range/index binding / analyzer seam: two invalid resolved range-slice uses plus many hand-built captured-index flow cases | per invocation. only the Tier 4 source seam invokes Standard; preserve body/indexer/parameter guards and MIST0157 |
| `Test/Mist.Tests/ProgramAnalysis/RealFlowDecisionTests.cs` | mixed analyzer direct flow / numeric binding seam: most rows hand-built; three source seams retain numeric conversions and MIST0149/MIST0272 findings | per invocation. only three Standard builds; avoid assigning the many Tier 2 rows the same setup cost |
| `Test/Mist.Tests/ProgramAnalysis/RealImplementationDecisionTests.cs` | mixed analyzer decision / frontend where-clause seam: direct refinement implications and four bound numeric-domain where-clause contracts | per invocation. keep numeric-domain distinction and admission/refusal; only four source seam builds |
| `Test/Mist.Tests/ProgramAnalysis/RefinedReferenceContractDecisionTests.cs` | frontend/reference-contract analysis seam: same reference storage accepted, stronger/weaker/different return/parameter storage refused | per invocation. twelve source cases route through RefinedReturnContractDecisionTests.Analyse; preserve MIST0284/MIST0283 |
| `Test/Mist.Tests/ProgramAnalysis/RefinedReturnContractDecisionTests.cs` | shared model/analysis preparer plus direct rule cases: direct return/lift/refinement tests do not invoke Standard; Analyse prepares other classes source seams | per invocation. retain indirect callers and clean/non-ErrorType guards; no own Build count inferred from this class test total |
| `Test/Mist.Tests/ProgramAnalysis/RefinedReturnDispatchDecisionTests.cs` | mixed direct dispatch rule / binding seam: most cases hand-built; two inherited mapped-return binding contracts use shared Analyse | per invocation. preserve mapping/substitution, produced/promised refinements and expected MIST0284 |
| `Test/Mist.Tests/ProgramAnalysis/SpanLengthDecisionTests.cs` | mixed real Standard binding / direct analyzer flow: fifteen bound Length domain/value/index/Slice/user-dependent/top-type cases, with separate hand-built guard decisions | per invocation. keep ZeroOrPositiveInt domain alias/refinement and known lengths; rule-only rows own smaller span graphs |
| `Test/Mist.Tests/ProgramAnalysis/StoredRangeDecisionTests.cs` | mixed direct analyzer flow / source symbol capture: most rows hand-built; two source cases retain distinct same-name symbols or unknown foreach bounds | per invocation. preserve model symbol identity and bound slice shape; do not multiply two builds by all flow rows |
| `Test/Mist.Tests/Semantics/ConstructedGenericMemberAccessTests.cs` | mixed frontend shell binding / real Task seam: most uses ProgramModelProbe shells; one Standard Task.WhenAll substitution/drop result assertion | per invocation. retain actual combinator signature, inferred Task<int>[] and result int[]; count one build |
| `Test/Mist.Tests/Semantics/IntrinsicCloneTests.cs` | frontend intrinsic clone construction / conversion/analysis: intrinsic newtype backing/member renaming, cast/stamp conversion, overload preference and within relation | per invocation. real intrinsic member declarations matter to clone materialization; direct conversion decision needs owned type facts |
| `Test/Mist.Tests/Semantics/RegexChainSelectionTests.cs` | frontend overload/conversion binding / analysis: regex intrinsic step beside one declared conversion, explicit cast availability and two-operator refusal | per invocation. preserve exact implicit chain nodes, chosen parameters and MIST0158/negative cases |
