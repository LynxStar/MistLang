# Tier 4 in program analysis and readonly contexts

**Audited main at `a5bcd8bc25e348b19d7da10531ef6c9539214c61`.** I found 27 classes, 615 individual facts and theory rows, and one property configured for 100 trials. That gives **715 planned cases**. Of those, 559 can exercise an existing decision or a single module on hand-built inputs, and eight repeat a lower-tier check. I would keep **20** boundary cases, including three fixed examples in place of the property.

Most cases use Mist source to construct inputs. None of these tests observes emitted C# or a running program. Moving the positive rows into samples would lose checks on selected operators, inferred types, flow facts and diagnostic sites. The clearest opportunity is `DeclarationShapeDecisionTests` alone. Its 146 cases request 214 builds of a model even though the tests beside it already construct declarations and generic arguments directly.

## Scope and method

**Ran** Git inspection and a source census with ripgrep and Python across `Test/Mist.Tests/ProgramAnalysis` and `Test/Mist.Tests/ReadonlyContexts`. I checked both placements of the xUnit trait, matched attributes to methods, expanded the single member data source and cross-checked the rows by method. The 85 theory methods contribute 551 inline rows and 13 entries in `ClonableConversionPrograms.Statements`. There are 51 facts. Counting the property once alongside the facts and expanded rows gives 616 entries. The table counts its configured trials.

**Read** the audit method from `origin/spike/architecture` at `6addb8eaafdd8b77e3a4ef12fc06da931e31caa8`, the repository rules, tests, fixtures, corresponding compiler code and lower-tier comparisons. I did not build, run xUnit, time the suite or run the formatter. Counts of calls below follow the normal successful paths in source, before retries or property shrinking. They are estimates of work per run. This audit makes no claim about passing tests.

I used runnable traits throughout. Fifteen classes have a class trait and twelve use method traits. In particular `RealFlowDecisionTests` has 3 Tier 4 rows out of 68, `RefinedReturnDispatchDecisionTests` has 2 out of 56, and the other two readonly properties carry Tier 3. Counts exclude all those other tiers.

### Reading the inventory

The numbers identify classes in the tables at the end. A “closing” here is the set of arguments supplied for generic parameters. A “slot” is a position such as a required method or an argument. A cascade is an extra diagnostic caused by an error already reported. Each heading gives facts and expanded theory rows, or property trials. Each bullet assigns a disjoint set of cases. For split classes, the named exceptions take precedence and the remaining cases belong to the stated main group.

- **Shell** means `Helpers/ProgramModelProbe.cs`. Its methods generate a `Probe.Run` program from fixtures, a preamble and statements, create a temporary directory, lex and parse, then call `ProgramModelBuilder.Build` with Standard type shells. A referenced library gets a second syntax tree and assembly in the same build.
- **Standard** means `Helpers/StandardModelProbe.cs`. It generates and parses a probe, adds cached, file-backed Standard syntax trees and builds the model with interop shells. Both paths do real binding. **Runner** means `ProgramAnalysisRunner.Run`, the suite of Stage 5 rules. A bare build stops at the model. All 24 classes on these two paths generate Mist programs, mostly from fixed rows. Entries 04, 12 and 27 call out further generation. No path invokes an emitter, Roslyn compilation or a child process.
- **Function exists** includes both direct decisions (Tier 1) and callable module walks over a supplied fragment (Tier 2). `Helpers/HandBuiltModel.cs:124–166` builds an analysis context for one body or a short list of declarations. `Helpers/DeclarationFragments.cs:96` also supplies type names. `Helpers/BindingFragments.cs:33` supplies scopes and a stub ambient provider for hand-built syntax. A walker taking an analysis context can thus run without constructing a program from text. Where binding and a rule each have their own decision, use separate tables. Never run binding to prepare a Tier 2 analyzer test.
- **Seam** counts cases whose distinctive claim concerns agreement between producers and consumers. For failure suppression I count the intended claim and flag missing evidence of the primary error. A clean bind alone is a setup check. **Unclear** includes concrete repeats per the audit method. I give the stronger existing check in each instance.

Compiler references start at `Source/Mist/ProgramAnalysis/` unless given another prefix. `B/` stands for `Source/Mist/ProgramModel/Construction/Binding/` and `C/` for `Source/Mist/ProgramModel/Construction/`. Test names refer to the same-named files in `Test/Mist.Tests/ProgramAnalysis/` unless qualified.

## Class inventory

### 01 · AccessorDecisionTests — 5 facts + 20 rows

A legal property or indexer access must use the selected accessor in the right direction and construction context. Shell → `AssertSilent` → Runner checks binding and filters the accessor findings.

- **Function exists · 25.** `Rules/AccessorDecision.cs:12,26`, `Read` and `Write`, take the chosen accessor, caller, assembly, receiver and visibility, plus backing-field and initialization flags for writes. Expect silence for admitted combinations. For combined reads and writes, projections, patterns and writes inside initializers, give `AccessorAnalyzer.Analyze` (`Rules/AccessorAnalyzer.cs:20`) the use and enclosing body. `AccessorRefusalTests` and `AccessorSiteTests` already cover access, privilege and site. The additions are principally sibling overloads, public reads past private setters, spread reads and compound use. A quiet analyzer alone does not identify the selected sibling.

### 02 · BodyWalkerCoverageTest — 1 fact

An added model node must have a traversal row and obsolete rows must be visible. The fact reflects over the model assembly and compares the filtered concrete types with `BodyWalker.Kinds` (`BodyWalker.cs:19`) in both directions.

- **Seam · 1.** Model node definitions → Stage 5 traversal table. Keep the single set comparison. The two Tier 1 facts in `BodyWalkerCoverageTest` check order on retained failures and typed property patterns. They cannot detect a new, unmentioned kind. There is no source build here.

### 03 · CastDecisionTests — 23 rows

An operand that fits an enum backing type, a selected conversion parameter or a constant destination must survive the cast. Shell → `Analyse` → Runner requires clean binding and filters six cast and assignment IDs.

- **Function exists · 22.** `CastAnalyzer.Judge` (`Rules/CastAnalyzer.cs:146`) takes a bound cast, interner and conversion refusals. Vary the backing type, operand type and constant, selected parameter and target, including optional, refined and union cases. Expect no refusal. Use `CastOperatorSelection.Best` (`B/CastOperatorSelection.cs:26,31`) separately for the choice. `CastRefusalTests` already covers negative boundaries and simple admission. `Semantics/ConversionClosingTests` covers generic substitutions. These rows add successful combinations of widening, declared conversions and fitting constants.
- **Unclear · 1.** The `(byte)2` row repeats `CastRefusalTests.AdmittedConversionStaysSilent` with `Int32`, `Byte` and 2. It checks no extra selection fact.

### 04 · ClonableNewtypeConversionDecisionTests — 3 facts + 23 rows

An explicit copy must use the correct side's `Clone`, preserve closed types and attribute a failed copy to the blocking member. `IClassFixture<ClonableConversionPrograms>` → Standard → Runner. `BindAccepted` generates 13 methods in one program and caches the casts for 13 rows and two facts. `Refusals` runs ten negative inputs and shares the Puma result with the message fact.

- **Function exists · 26.** Give `NewtypeConversions.Synthesize` (`C/Types/NewtypeConversions.cs:15`) a source/clone pair with its declared clone method and arguments. Vary direction, inherited versus own copy, closed type and renamed field. Check selected operators with `B/CastOperatorSelection.cs:26`, body substitution with `NewtypeConversions.Bind` (`C/Types/NewtypeConversions.cs:82`) and recursive conditional replacement with `CloneConversionBody.Convert` (`B/CloneConversionBody.cs:20`).

  For the rule, feed `CloneConversionRefusals.Judge` (`CloneConversionRefusals.cs:17`) a conversion root and supplied failure, then table `CastAnalyzer.Judge` (`Rules/CastAnalyzer.cs:146`) or `Assignability.Judge` (`Rules/Assignability.cs:86`) against the expected ID or silence.

  `CastRefusalTests` and `CloneRefusalMemberAttributionTests` handle refusal and attribution. This class's Tier 1 rows handle type tests. The additions are the two directions, the concrete `Cell<int>` result, the recursive `Chain` operator identity and the `Puma.Clone`/`Mate` message.

### 05 · ConformanceDecisionTests — 1 fact + 15 rows

A conformer must answer the correct closed slots, honor readonly promises and leave exactly the unanswered slots visible. Shell → `Analyse` → Runner filters conformance IDs and discards binding diagnostics.

- **Function exists · 12.** Six complete sets, four effect cases and two mappings. The constructor and `ClosedSlots.Method` and `Property` in `ConformanceFills.cs:21,145,180` build and resolve the choices. `ConformanceAnalyzer.Analyze` (`Rules/ConformanceAnalyzer.cs:24`) walks hand-built declarations. Vary bases, mappings, closing and writes in the answering body. Expect silence or one `MIST0189` naming `string`. `ConformanceFillsTests`, `ConformanceSlotDecisionTests` and `ConformanceRefusalTests` cover selection, missing accessors and contract violations, including a second generic base. These rows add positive effect combinations and check the unanswered type in the message for both methods and properties.
- **Unclear · 3.** The missing method, wrong parameter and get-only property rows at test lines 150–155 duplicate `ConformanceRefusalTests.RefusesNamedCase` (`slot-not-filled`, `slot-parameter-mismatch` and `property-slot-accessor-missing`). The latter also checks the ID and location.
- **Seam · 1.** Binding an unresolved base → conformance suppression. The `Nowhere` fact adds source input to the unresolved-base checks in `ConformanceRefusalTests` but never checks the binder complained. Keep zero separately.

### 06 · DeclarationShapeDecisionTests — 10 facts + 136 rows

Legal names, signatures, constraints, defaults and predicates must be admitted, with one precise complaint for each genuine violation. Shell → `Analyse` → Runner filters declaration IDs. Seven cases include a referenced library. Only the direct `AccessDomains.Blocking` fact stops after building the model.

- **Function exists · 132.** These are several independent decisions. The following rows give the inputs and outcomes to preserve.
- **Unclear · 1.** `ANameRecordedTwiceAtOneNode_IsReportedOnce` repeats the private generic and nested type case of `AccessibilityRefusalTests.InaccessibleTypeSuppressesDerivedFindings`. The latter supplies both name records and checks the ID and site. The source test never counts the records.
- **Seam · 13.** Nine unresolved-input cases (lines 577 and 647) intend to check binding → analysis suppression. `Analyse` drops build diagnostics, so they only establish absence of selected follow-on findings. The four paired comparisons at line 756 check whether written and inferred calls deliver equivalent constraint messages. `Semantics/ClosingSiteRecordingTests` checks the recorded closing and `ConstraintClosingSiteTests` checks the report site separately. Keep one failed closing and two inference pairs, with direct checks on the binder output.

| Cases | Callable decision and suggested rows | Lower-tier coverage and added distinction |
| ---: | --- | --- |
| 27 | `AccessDomains.Refusal` and `Blocking` (`AccessDomains.cs:18,65`), `AccessibilityAnalyzer.DecideNaming` and `Analyze` (`Rules/AccessibilityAnalyzer.cs:133,22`). Vary caller, receiver, assembly, nesting and named type. Check permission, outermost blocker or inaccessible member/type. | `AccessibilityReachTests`, `AccessibilityRefusalTests` and `NestedAccessibilityIntersectionTests` cover domains, exposure and suppression. `Semantics/TypeNamingAttributionTests` checks the recorded owner and assembly. Add alias, qualifier, dependent-domain and same/other assembly examples, plus initializer and pattern access. |
| 52 | `ConstraintAnalyzer.Decide` and `Closed` (`Rules/ConstraintAnalyzer.cs:363,465`), `ConstraintEntailment.Decide` (`Rules/ConstraintEntailment.cs:22`). Use 11 ordinary closings, two method groups, 22 admitted and 17 refused substitutions. Give the type argument, bound and substitution and check silence or the closed bound in the finding. | `Semantics/ConstraintClosureForwardingTests`, `ConstraintRefusalTests`, `ConstraintEntailmentTests`, `ConstraintForwardingSiteTests` and `ConstraintClosingSiteTests` cover keyword, constructor, forwarded and site decisions. Additional combinations include sibling parameters, recursive bounds, inherited receiver arguments and method groups. |
| 5 | `DefaultabilityAnalyzer.Analyze` (`Rules/DefaultabilityAnalyzer.cs:24`) on four default expressions and `DeclarationShapeAnalyzer.Analyze` (`Rules/DeclarationShapeAnalyzer.cs:25`, operator loop at 269) on one complete operator set. Expect silence. | `DefaultabilityRefusalTests` and `DeclarationShapeRefusalTests` already cover missing defaults and incomplete pairs. Include the default block and the pair whose declaring type appears on the right. |
| 19 | `OverloadSignature.Repeats` (`B/OverloadSignature.cs:68`) on 13 overload pairs and one collision only after substitution. Use `DeclarationShapeAnalyzer.Analyze` (`Rules/DeclarationShapeAnalyzer.cs:25,415`) for five base/member pairs. Expect distinct declarations. | `DeclarationShapeRefusalTests` and `DeclarationShapeNativeRedeclarationTests` cover duplicates and inherited conflicts. Add owner identity, generic shadowing, ref direction and harmless closing collisions. |
| 27 | `Comparability.Misordered` and `Mismatched` (`Comparability.cs:158,171`) on 15 ordered or equality predicates. `DeclarationShapeAnalyzer.PredicateRead` (`Rules/DeclarationShapeAnalyzer.cs:339`) on 12 storage/getter examples with purity facts. Expect no refusal. | `PredicateCompatibilityDecisionTests`, `PredicateReadDecisionTests`, `PredicateDeclarationRefusalTests` and `DeclaredPredicatesDecisionTests` cover compatibility, stability and discovery. Add chained or computed getters, init-only storage and the different declaration sites. |
| 2 | `AccessibilityAnalyzer.Analyze` (`Rules/AccessibilityAnalyzer.cs:22`) and `ConstraintAnalyzer.Analyze` (`Rules/ConstraintAnalyzer.cs:23`). Give one private read or one failed readonly constraint and count findings. | `AccessibilityRefusalTests` and `ConstraintClosingSiteTests` already check sites. These rows check multiplicity across the filtered set of rules. |

`AssertBoundAndSilent` builds a control, the probe and then the probe again for analysis. Its 32 uses add 64 builds. Four written/inferred comparisons add four more. The control comparison checks equality with fixture errors, so it does not establish a clean bind.

### 07 · DecodedSliceDecisionTests — 8 rows

An escaped character must count once when proving a slice or an index, including after a copy or join. Standard → `Findings` → `BodyWalker` checks for resolved index expressions → Runner.

- **Function exists · 8.** `Lengths.Of` and `SafetyOf` (`Refinements/Lengths.cs:47,88`) take the string expression, tracked length or stored range. For four valid and four out-of-bounds paths, feed `RefinementAnalyzer.Analyze` (`Rules/RefinementAnalyzer.cs:26`) a block with a literal, optional copy or branch, range and `ToCharArray` read. Expect silence through index 2 and `MIST0274` for the extra element. `LengthReadingDecisionTests` covers decoded length, `RangeCaptureDecisionTests` covers snapshots and `RefinementIndexRefusalTests` covers bounds. The addition is propagating escaped newline or apostrophe length through all three operations.

### 08 · ExhaustivenessDecisionTests — 5 facts + 14 rows

A switch must accept complete partitions and report a missing case at the right switch, even inside a nested expression. Shell → `Analyse` → Runner selects only the non-exhaustive finding.

- **Function exists · 17.** Give `ExhaustivenessAnalyzer.Missing` or `Finding` (`Rules/ExhaustivenessAnalyzer.cs:51,46`) the scrutinee and guarded or unguarded arms of a constructed switch. Fourteen complete partitions, two incomplete sets with witnesses `void` and `(false, false)`, and a nested switch for `Analyze` (line 30).

  `ExhaustivenessRefusalTests`, `ExhaustivenessConstituentTests` and `FiniteCoverageNestedProductWitnessTests` already construct witnesses and arm sets. The additions are relational grids, the particular optional/product witnesses and discovery under interpolation and a lambda.
- **Seam · 2.** Failed scrutinee from binding → suppression in the switch rule, with or without a guard. The build findings are discarded. Keep zero separately and give the failure state to the rule.

### 09 · FlowGraphTests — 5 facts + 10 rows

The flow graph must preserve evaluation, separate nested bodies, introduce pattern variables on success and stop a path at return. Shell → `BodyIn` → `FlowGraphBuilder`, with `BodyWalker` comparisons or `FlowSolution<int>` replay using local `BindCount`. No Runner.

- **Function exists · 15.** `Flow/FlowGraphBuilder.cs:38,43`, `Build`, takes a body. `Flow/FlowSolution.cs:50`, `Solve`, takes a graph, lattice and entry state. Table the eight expression/loop shapes against evaluated nodes, three branch patterns against binding counts, and four facts against successors, nested parameters and reachability.

  `FlowOrderTests`, `FlowRunStepTests`, `AnalysisContextGraphTests` and `FlowSolutionTests` cover ordering, nesting and propagation. This class adds the cross-check with the traversal and paired property bindings. The eight rows check uniqueness **per block** and coverage across blocks. They cannot prove uniqueness across an entire path.

### 10 · InequalityGuardDecisionTests — 21 rows

Reversing a comparison or negating an equivalent guard must preserve the bound it proves. Shell → `Analyse` builds a `Guarded.At` method → `BodyWalker` rejects error types and checks the intended use exists → Runner.

- **Function exists · 21.** `RefinementAnalyzer.Analyze` (`Rules/RefinementAnalyzer.cs:26`) over a block with a comparison, chosen exit and use. Vary operand order, equality, negation and early return for ten nonempty sequences, four bounded indices excluding −1 and seven zero/nonzero copies. Expect no finding. `RefinementIndexAdmissionTests`, `FactFlowTests` and `RefinementFlowRefusalTests` cover guards and lost proofs. The addition is the matrix of equivalent spellings, including the false branch and from-end read.

### 11 · IntrinsicIndexDecisionTests — 1 fact + 19 rows

An intrinsic index must record the declared parameter and necessary conversion, with range and from-end accesses treated separately. Standard → local `Build`/`LastLocal` for six model checks. `Analyse` runs the Runner for the other 14 and combines both sets of errors. The four range/from-end cases build twice.

- **Function exists · 11.** For the conversion fact use `IndexBinder.Bind` (`B/Expressions/IndexBinder.cs:21`) on a string receiver, index syntax and a declared conversion. For eight variable and two constant rows, table `Assignability.Judge` (`Rules/Assignability.cs:49`) on converted argument and declared parameter, then `RefinementAnalyzer.Analyze` (`Rules/RefinementAnalyzer.cs:26`) on hand-built reads and writes.

  `Semantics/IndexabilityBindingTests`, `AssignabilityRefusalTests`, `RefinementIndexAdmissionTests` and `RefinementMemberAdmissionTests` cover selection and bounds. The additions are char, enum, small integers and a declared implicit across all receivers. The filter permits either bounds diagnostic or none.
- **Seam · 9.** Five rows check Standard declarations → bound `ParameterType` and null `Indexer`. Four check intrinsic binding → analysis for the absent parameter on `^` and ranges. Keep one each for array, span and string, plus a from-end example. Entry 26 covers the stored range path.

### 12 · LiteralPredicateDecisionTests — 1 fact + 80 rows

A known value must prove or violate its predicate, while insufficient knowledge must leave the proof open. Shell → `Analyse` generates `Guarded.Check` → `BodyWalker` checks resolved expressions → Runner.

- **Function exists · 80.** `LiteralPredicates.Judge` (`Refinements/LiteralPredicates.cs:50`) and `RefinementDecision.Judge` (`Rules/RefinementDecision.cs:31`) take predicate/target, value, known facts, constraint flag and match budget as applicable. Table 41 admissions, 27 violations (`MIST0271` or `MIST0276`) and 12 unknowns (`MIST0272`). Use `RefinementAnalyzer.Analyze` (`Rules/RefinementAnalyzer.cs:26`) for locals, joins, captured writes, arguments and returns.

  `LiteralPredicateEvaluatorTests`, `LiteralPredicateVerdictTests` and `RefinementLiteralAdmissionTests` cover scalar decisions. `RefinementValueRefusalTests`, `RefinementFlowRefusalTests` and `RefinementFindingsDecisionTests` cover failure and evidence. These rows add combinations of numeric suffixes, mixed precision, escaping, regex composition and the same values at different destinations.
- **Unclear · 1.** The generated 10,000-character regex input repeats `RefinementFlowRefusalTests.ALiteralWhoseMatchExceedsTheAnalyzersBudget_IsUnprovenRatherThanViolated`. Both ask for `MIST0272` on `(a+)+b`. The lower test supplies its budget directly. The source fact uses the default and never asserts its duration.

### 13 · LocalFunctionDecisionTests — 8 facts + 20 rows

Local functions must bind in the correct scope and preserve task, signature and capture semantics without assigning a caller's local merely by calling a writer. Shell → `BodyIn`, `DeclarationIn` or `InitializerOf` for six facts. `AssertAdmitted` or `Analyse` adds the Runner for 22 cases. The first two facts each build the same input twice.

- **Function exists · 28.** `BodyBinder.BindStatementList` (`B/BodyBinder.cs:286`), `LocalFunctionBinder.Declare` and `BindBody` (`B/LocalFunctionBinder.cs:24,114`) take syntax fragments and binding context. Check the callee, receiver, refined parameter, task or implicit await, and `with` tail. For flow, give `DefiniteAssignmentAnalyzer.Analyze` (`Rules/DefiniteAssignmentAnalyzer.cs:25`) the local, nested body, call sites and writes. Vary assignment on one or both branches and repeated calls, checking silence or a single finding.

  `Semantics/RejectedLocalFunctionBindingTests` already exercises hoisting, recursion, capture and shadowing. `Semantics/LocalFunctionModifierAttributionTests` covers modifiers. `LocalFunctionReadsDecisionTests`, `FlowDecisionTests` and `FlowRefusalTests` cover transitive reads and assignment. The additions are async versus sync use, conversion to a function value, `where` and `with`, and separation of callee writes from caller facts.

### 14 · MemberBindingRefusalTests — 1 row

Accessing a missing field on a partially assigned struct must produce the missing-member error once. `BindingFragments` and `HandBuiltModel` → `StatementBinder.BindStatement` and expression binding on constructed syntax → `HandBuiltModel.Analyze` with only `DefiniteAssignmentAnalyzer`.

- **Seam · 1.** Keep `StructLocalMissingMemberDoesNotCascade`. It checks both sides of binding → definite assignment, a single `MIST0301` at column 31 and no assignment complaint. The ten Tier 2 rows here stop at binding. `FlowRefusalTests.MissingMemberDoesNotAddADefiniteAssignmentComplaint` starts from a constructed failure. This links them without parsing.

### 15 · NewtypeConversionDecisionTests — 4 facts + 55 rows

A newtype must copy only in a permitted direction and remain distinct for tests, extensions and overloads. Shell → `Analyse` merges selected binding and Runner IDs on 51 cases. Eight inspect the model alone. The two optional cases also call `DeclarationIn` for a second build.

- **Function exists · 59.** For 17 admissions, 15 refusals and three messages, vary source, clone, substituted arguments, direction, self field and copyability. Use `NewtypeConversions.Synthesize` (`C/Types/NewtypeConversions.cs:15`), `Assignability.Judge` (`Rules/Assignability.cs:86`), `CastAnalyzer.Judge` (`Rules/CastAnalyzer.cs:146`), `UnheldCopies.Report` (`Rules/UnheldCopies.cs:18`) and for derived copy failures `OperatorAnalyzer.Analyze` (`Rules/OperatorAnalyzer.cs:22,48`). Check ID or silence and the closed `Next` types.

  For nine refused and three admitted tests use `PatternAnalyzer.TypeFinding` (`Rules/PatternAnalyzer.cs:321`) or `OperatorBinder.AsFinding` (`B/Expressions/OperatorBinder.cs:104`) on the held and tested types.

  The last 12 check two explicit operators, two union copies, two optional containments, three extension lookups, two enclosing scopes and one overload ranking. Supply candidate operators, receivers and arguments to `CastOperatorSelection.Best` (`B/CastOperatorSelection.cs:26`), `ImplicitConversions.At` (`B/ImplicitConversions.cs:19`), `MemberResolution.Resolve` (`B/MemberResolution.cs:36`), `Synthesize` above and `OverloadResolution.Select` (`B/OverloadResolution.cs:51`). Expect the chosen member, recorded conversion, absent wrapper or zero/two operators.

  `NewtypeCloneAssignabilityTests` covers chains, containment and extensions. `CastRefusalTests`, `PatternRefusalTests`, `CloneRefusalSiteTests` and `AutomaticCloneRefusalTests` cover failed casts, tests and derivation. `Semantics/ConversionClosingTests` and `Semantics/MemberClosingRecordingTests` cover substituted operators. The extra distinctions are permuted arguments, a copy into a union versus an optional, the detailed remedy, and namespace reach through an open enclosing type. The four Tier 3 methods here also use the probe. They are outside the count.

### 16 · NewtypeLiteralDecisionTests — 2 facts + 14 rows

A fitting literal in a slot with a visible newtype must acquire the correct cast, while calls, nested expressions and oversized values must retain their refusal. Standard → `Build` and `LastLocal` for two casts, or `Analyse` combining build and Runner errors for 14 rows.

- **Function exists · 16.** `NewtypeLiterals.Admit` (`B/NewtypeLiterals.cs:17`) takes a bound value, target and interner. Check ordinary, negative, array, widened and generic literals against the returned expression and operator. The slot matters. Test the callers on hand-built syntax via `StatementBinder.BindStatement` (`B/StatementBinder.cs:20`) and `ExpressionBinder.BindExpression` (`B/Expressions/ExpressionBinder.cs:19`). For initializer entries use `ObjectInitializerBinder.Bind` (`B/Expressions/ObjectInitializerBinder.cs:17`). Check `Assignability.Judge` (`Rules/Assignability.cs:49`) independently for `MIST0158` versus `MIST0157`.

  `NewtypeCloneAssignabilityTests` already checks chained casts, declared conversions and a non-fitting literal. `AssignabilityRefusalTests` includes a literal as a call argument and `AssignabilitySiteTests` checks destinations. The additions are visible versus hidden targets, both lambda forms, and the actual `Id<string>` cast. The Tier 3 chain fact is excluded.

### 17 · OperatorDecisionTests — 1 fact + 26 rows

Operators must take the selected return type, and optional operations, assignments and captures must be judged in their actual position. Shell → `InitializerOf` for the unary fact or `Analyse` → Runner filtered to operator and position IDs.

- **Function exists · 25.** `OperatorAdmissibility.Unary` (`B/OperatorAdmissibility.cs:209`) on logical negation of `Money` must select a Boolean result. `OperatorDecision.Binary`, `Conditional` and `Coalescing` (`Rules/OperatorDecision.cs:17,87,99`) take operand types, operator and constants. `PositionAnalyzer.Analyze` (`Rules/PositionAnalyzer.cs:25`) takes a body with the target or static capture. Table 14 admitted operators, seven legal positions and three single findings.

  `Semantics/ClosedOperatorSelectionTests`, `Semantics/OperatorBindingDecisionTests`, `OperatorPositionRefusalTests` and `OperatorPositionSiteTests` already cover choice, diagnostics and captures. The additions include mixed numeric and string operands, anonymous equality and inner lambdas using a static lambda's own parameter.
- **Seam · 2.** Failed name binding → no secondary comparison or optional-access finding. Retain the comparison with a direct primary-error assertion. `RetainedFailureAnalysisTests` already checks retained operands and conditional-access ownership. The current helper ignores the primary error.

### 18 · PatternDecisionTests — 30 rows

A possible test or reachable arm must survive, while impossible tests and covered arms must be reported once. Shell → `Analyse` → Runner filters pattern IDs.

- **Function exists · 28.** `PatternAnalyzer.TypeFinding`, `ComparisonFinding` and `ArmFinding` (`Rules/PatternAnalyzer.cs:321,380,485`) take the input type, test or bound, previous covering patterns and interner as appropriate. Use 15 possible tests, six comparisons, five reachable arm sets and two single findings. Give `Analyze` (line 24) nested subpatterns and guarded arms. `PatternRefusalTests` and `ImpossiblePatternTests` cover incompatibility, reachability, subpattern sites and impossible intervals. These add open class/abstract combinations, anonymous and tuple projections, and a guarded earlier arm.
- **Seam · 2.** An unresolved scrutinee or comparison bound from binding should add no pattern complaint. `Analyse` discards binding findings. Keep zero separately and retain both failure positions in the rule table.

### 19 · RangeIndexMemberDecisionTests — 2 rows

An ordinary integer must not silently become a Standard `Index` at declaration or reassignment. Standard → `BodyWalker` checks three bound accesses including two slices without a parameter or indexer → Runner requires exactly `MIST0157`.

- **Seam · 2.** Standard declarations and binding → assignment analysis. Both require a clean build with actual `Index` and `Range` types, plus the refusal. Keep one declaration case anchored to the absence of an implicit conversion, and test the two destinations directly with `Assignability.Judge` (`Rules/Assignability.cs:49`). The other 49 rows here exercise captured offsets and members at Tier 2. `RangeBoundSnapshotTests`, `RangeLengthFactsTests`, `AssignabilityRefusalTests` and `AssignabilitySiteTests` cover markers, conversion and location separately. They cannot detect a newly declared Standard conversion. The current test checks the ID alone, so the retained version should identify the offending assignment too.

### 20 · ReadonlyContextDecisionTests — 2 facts + 11 rows

Readonly code must retain its permitted writes and reads, report each mutable call and charge a plain write only for its setter. Shell → `Analyse` → Runner filters readonly IDs.

- **Function exists · 13.** `ReadonlyAnalyzer.Analyze` (`Rules/ReadonlyAnalyzer.cs:28`) takes supplied bodies and their owners. Its `Walk` (line 49) carries privileges into nested contexts. Table constructor versus member versus block, receiver origin, getter and setter effects and repeated calls. Expect silence, two complaints, or one `MIST0256` and two `MIST0259`.

  `ReadonlyContextBodyTests`, `ReadonlyContextGapTests`, `ReadonlyFramePrivilegeTests`, `ReadonlyOperatorCallDecisionTests` and `ReadonlyParameterReceiverTests` already exercise these contexts. The useful additions are the counts for two calls and three different writes with mutating getters. The 11 admission rows rebuild and analyze the same fixture bodies, changing the use in `Run`.

### 21 · RealFlowDecisionTests — 3 rows

A real guard must retain supported precision without supplying a forbidden narrowing conversion or proof. Standard → `BoundNumericConversionsPreserveOnlySupportedRealFacts` → `BodyWalker` checks the method for error types → Runner.

- **Function exists · 3.** `RealKnowledge.Compared` and `Assigned` (`Rules/RealKnowledge.cs:34,23`) take a fact state, subject and bound or assigned value and target. Give `RefinementAnalyzer.Analyze` (`Rules/RefinementAnalyzer.cs:26`) a guarded single compared with a double tenth, or a guarded double→single or decimal→double cast. Expect silence or `MIST0272`. Check `MIST0149` separately with `CastAnalyzer.Judge` (`Rules/CastAnalyzer.cs:146`). The 65 Tier 2 rows here already cover guards, joins, calls and invalidations. `RealRequirementTests` covers rounding and `RefinementContractRefusalTests` checks narrowing. The addition is seeing both independent errors together after clean binding.

### 22 · RealImplementationDecisionTests — 4 rows

An implementation may accept a wider real domain but must never strengthen its parameter promise. Standard → `Analyse` builds paired `where` clauses → `BodyWalker` checks the implementation → Runner.

- **Function exists · 4.** `RefinementContracts.ParameterFinding` (`Rules/RefinementContracts.cs:21`) takes promised and demanded types. Vary `<= 0` and negated `> 0` in both directions for double, compare single and double tenths on float, and check decimal negation. Expect silence twice and `MIST0283` twice. The 23 Tier 1 rows in this class already use `NumericContract`. `RealRequirementTests` and `RefinementContractRefusalTests` cover NaN and precision. The source rows add the particular reversed comparisons and written literal types. They do not inspect the domains the binder produced.

### 23 · RefinedReferenceContractDecisionTests — 12 rows

A reference must preserve the exact storage refinement in either direction, including through an inherited generic implementation. `RefinedReturnContractDecisionTests.Analyse` → Standard → `SourceBodies` and `BodyWalker` check probe expressions → Runner.

- **Function exists · 10.** `RefinementContracts.ReturnFinding` and `ParameterFinding` (`Rules/RefinementContracts.cs:14,21`) with `byReference` true. Table four identical contracts and six remaining differences in strength, presence or generic substitution. Expect silence, `MIST0284` for a return or `MIST0283` for a parameter. For inheritance use `Judge` (line 38) on declarations. `ContractImplicationTests`, `RefinementSiteTests` and `RefinedReturnDispatchDecisionTests` cover implication, reporting and substituted answers. This adds the symmetric storage rule and equal refinements through a base.
- **Unclear · 2.** The direct `Strong` return and direct plain `int` parameter against `Positive` repeat `RefinementContractRefusalTests` rows `implementation-reference-return-narrows-storage` and `implementation-reference-parameter-erases-storage-refinement`. Neither source row checks which member or modifier was bound.

### 24 · RefinedReturnDispatchDecisionTests — 2 rows

Mapping an inherited generic `Text` method to `Make` must supply the correct closed return to the contract checker. `RefinedReturnContractDecisionTests.Analyse` → Standard → `SourceBodies` and `BodyWalker` → Runner.

- **Seam · 2.** Binding the inherited mapping → Stage 5 slot resolution and return proof. Keep both orientations of `PositiveInt` and `NonNegativeInt` to distinguish lost mappings from inverted substitutions. Check the actual mapped member and its closed return as well as silence versus `MIST0284`. The 54 Tier 2 cases in this class cover inheritance, mappings, defaults, diamonds and accessors. `ConformanceFillsTests`, `RefinedReturnContractDecisionTests` and `RefinementSiteTests` separately cover fills, return decisions and attribution. The addition is the binder creating that particular mapping and the checker consuming it.

### 25 · SpanLengthDecisionTests — 1 fact + 14 rows

An erased length must retain its domain without inventing a value, while a known length must reach the specialized index operation. Standard → `Build` → `BodyWalker` and direct type/length checks → `Findings` → Runner.

- **Seam · 11.** Six erased lengths, three known lengths and two `Slice` calls link Standard declarations and bound receiver slots to the length facts analysis reads. Keep one erased span, one array of length three and one guarded readonly span slice. The 19 Tier 2 rows here check guards, writes and loops. `LengthReadingDecisionTests`, `RefinementIndexAdmissionTests` and `Semantics/IndexabilityBindingTests` cover length arithmetic and indexing separately. These 11 inspect real declared domains, the lifted argument or its absence, and actual index or method parameters.
- **Function exists · 4.** For three user domains give `InstanceSlotRead.TypeOf` (`B/InstanceSlotRead.cs:26`) an erased dependent argument and an int, bool or char slot. Expect the domain with no constant. For an ordinary parameter use `TypeSubstitution.Apply` (`B/TypeSubstitution.cs:268`) and expect `UnknownType`. `RuntimeDependentValues/SlotReadLookupTests` checks dependent versus ordinary lookup and `Semantics/SlotValueMemberBindingTests` checks domain members. These add concrete domain choices and the top-type control after a property read.

### 26 · StoredRangeDecisionTests — 1 fact + 1 row

Equal spellings in separate scopes must not merge range proofs, and a foreach endpoint may be captured without proving a length. Standard → `BuildResolved` checks the slice, element and slot types → `FlowGraphBuilder` and `FlowSolution<FactState>` with `FactFlow` replay → Runner.

- **Seam · 2.** Binder symbol identity and slice shape → Stage 5 captured range state. Keep the distinct-locals fact. It checks matching names, different local objects, no joined slice and `MIST0275`. The foreach row observes a stored range at the declaration but no usable bound. Recreate that state on a hand-built loop. The other 29 cases here, `RangeCaptureDecisionTests`, `RangeProofDecisionTests` and `RefinementRangeRefusalTests` exercise joins, copies and captured proofs. They supply the symbols whose actual identity this fact checks.

### 27 · ReadonlyContexts/ReadonlyParsingPropertyTests — 1 property × 100 trials

Printed readonly syntax must parse again and yield identical nonempty text on the second print. `ReadonlyParsingGenerators.GenReadonlyRoundTripScenario` generates fields, types, blocks, parameters and readonly or mutable constraints. Each trial runs `ParseOrFail` (lexer and parser) → `MistPrettyPrinter.Print` → parse again → print again. This is the only high-iteration Tier 4 property, with 200 parse and 200 print calls on a full successful run.

- **Seam · 100.** Parser ↔ Mist source printer. Keep three fixed round trips covering a modified declaration, a block and a constrained declaration with a readonly parameter. `Parsing/PrettyPrinterPropertyTests` prints the same hand-built tree twice and checks representative modifiers. This property reparses the first print. It can still miss a modifier lost on the first print, so check preservation directly on hand-built trees too. The two other properties in the class stop at the tree and are outside this audit.

## For the owner

- I applied the two-to-five example guidance to distinct boundaries shared by the classes. Where a class has only a rule decision, I would leave no source quota for it. The Stage 5 instructions call for a handful of no-cascade checks across the suite. Entries 05, 08 and 18 share that budget with 06, 14 and 17.
- I counted the printer round trip as a seam because the owner's combined module ruling names lexing and parsing and the test goes on to print and reparse. If the printer is also part of the same module for budgeting purposes, the three recommended examples can move to Tier 2. The property still needs a separate check for lost modifiers.
- The proposed 20 cases are a local allocation toward the repository-wide target. Coordinate the six metadata cases and the Standard `Index` conversion check with the frontend audit before reserving that many. Keep the real library only where changes to its declarations are themselves observable. Other examples can start at hand-built syntax or model fragments.

## Totals

| Bucket | Classes with cases | Facts | Theory rows | Property trials | Cases |
| --- | ---: | ---: | ---: | ---: | ---: |
| Module | 0 | 0 | 0 | 0 | 0 |
| Seam | 13 | 4 | 44 | 100 | 148 |
| Function exists | 21 | 45 | 514 | 0 | 559 |
| No function | 0 | 0 | 0 | 0 | 0 |
| Valid behaviour | 0 | 0 | 0 | 0 | 0 |
| Unclear | 5 | 2 | 6 | 0 | 8 |
| **Unique total** | **27** | **51** | **564** | **100** | **715** |

Classes split across buckets appear in each relevant class count. Cases appear once. The 48 fixed seam cases and one property account for 49 entries if the property is counted once.

### Shared helpers and bases

Numbers refer to inventory entries. Rows overlap. Counts describe the Tier 4 cases that reach a helper, including fixture initialization, even where the result is cached.

| Path or helper | Entries | Classes | Cases |
| --- | --- | ---: | ---: |
| `ProgramModelProbe`, `BuildModel`/`Build`/`Parse`, `StandardTypesAmbientProvider` and `AmbientProviderTestHelper.RegisterStandardTypes` | 01, 03, 05, 06, 08, 09, 10, 12, 13, 15, 17, 18, 20 | 13 | 503 |
| `StandardModelProbe.Build`, `StdlibTestHelper.LoadStdlib` and `StandardInteropAmbient` | 04, 07, 11, 16, 19, 21–26 | 11 | 110 |
| `ProgramModelBuilder.Build` across both paths | All except 02, 14, 27 | 24 | 613 |
| `ProgramAnalysisRunner.Run` | 01, 03–08, 10–13, 15–26, with model-only cases excluded below | 23 | 574 |
| `ProgramModelProbe.BodyIn` including `DeclarationIn` | 09 (15), 13 (6), 15 (8), 17 (1) | 4 | 30 |
| `ProgramModelProbe.DeclarationIn` including `InitializerOf` | 13 (3), 15 (8), 17 (1) | 3 | 12 |
| `ProgramModelProbe.InitializerOf` | 13 (2), 15 (6), 17 (1) | 3 | 9 |
| `ClonableConversionPrograms` class fixture and `AdmittedCasts` data | 04, including 13 data rows | 1 | 26 |
| `RefinedReturnContractDecisionTests.Analyse` and its `SourceBodies.Of` | 23, 24 | 2 | 14 |
| Explicit `BodyWalker.DescendantsAndSelf` in tests or their analysis helpers, excluding the Runner's internal walks | 07, 09 (10), 10, 12, 14, 19, 21–26 | 12 | 161 |
| Explicit `FlowGraphBuilder.Build` | 09, 26 | 2 | 17 |
| Explicit `FlowSolution.Solve` with `BindCount` or `FactFlow` | 09 (4), 26 | 2 | 6 |
| `BindingFragments`, `MistTypeGenerator.MakeToken`, `HandBuiltModel.Analyze` | 14 | 1 | 1 |
| `DeclarationFragments` including `Public` | 14, 24 (constructor) | 2 | 3 |
| `HandBuiltModel` | 14, 24, 26 | 3 | 5 |
| `HandBuiltRefinements` in setup, through `RangeFlowBody` for 26 | 24, 26 | 2 | 4 |
| `ReadonlyParsingGenerators` and `ParseOrFail` | 27 | 1 | 100 |
| `MistLexer` and `MistParser` on the generated probes or round trips | All except 02 and 14 | 25 | 713 |

For the Runner, subtract 39 from the 613 probe cases. Entry 06 skips it once, 09 skips it 15 times, 11 and 13 six each, 15 eight times, 16 twice and 17 once. The hand-built member case runs one analyzer directly.

Estimated model builds are **575 Shell** (503 + 68 in 06 + 2 in 13 + 2 in 15) and **99 Standard** (110 − 15 shared in 04 + 4 in 11), or **674** overall. The Runner has **563** calls (574 + 4 in 06 − 15 in 04). The real Standard trees are cached, but each model is bound again. This separates trial counts, repeated setup and actual stage calls.

### No function, ranked by cases

**No entries (0 classes, 0 cases).** I found no single-stage decision here that requires a whole compiled program. The largest cases that look like candidates have existing ways in. In descending order of the affected decision rows, 06 has 132 with declaration fragments and closed arguments, 12 has 80 with literal decisions or an explicit body, and 15 has 59 with conversion choices and individual rules. For body walks the isolation point is the supplied body or declaration set. Replacing the Runner by the same full model under a lower trait would leave the cost in place.

### Boundaries and cases to keep

| Boundary | Current cases | Keep | Concrete checks |
| --- | ---: | ---: | --- |
| Model definitions → traversal table | 1 | 1 | 02 exact node set |
| Binding → Stage 5 failure suppression | 17 | 3 | 06 failed sibling constraint (`Kin<Nothing, Dog>`), 14 partial struct with a missing member, 17 unresolved comparison operand. Require one primary and no secondary. Drop separate variants in 05, 08 and 18. |
| Binding → Stage 5 generic constraints and contract dispatch | 6 | 4 | 06 compare written and inferred `Ranks.Pick` and the extension `Tray.Put`, 24 both orientations of the inherited mapping. |
| Standard declarations → bound index and length metadata | 16 | 6 | 11 ordinary array, span and string parameters. 25 erased span, sized array, guarded readonly slice. |
| Binding → assignment and range analysis | 8 | 3 | 11 from-end access with absent parameter, 19 integer assigned to Standard `Index`, 26 same name in two scopes. |
| Parser ↔ source printer | 100 | 3 | 27 fixed declaration, block and constrained parameter round trips. |
| **Total** | **148** | **20** | Two of the retained comparisons each exercise two binding paths. |
