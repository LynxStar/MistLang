# Tier 4 in Semantics and Construction

Audited `origin/main` at `a5bcd8bc25e348b19d7da10531ef6c9539214c61` for MIST-4730.

**706 of 780 cases can reach their decision with existing functions.** The biggest saving is in how the tests get their inputs. For example, 44 cases build a model to ask how two types convert. The classifier already accepts those two types. A different problem accounts for 22 cases, mostly about how the builder assembles newtypes. Four repeat lower tests. Of 48 cases with a boundary claim, I would keep 22 fixed examples.

There are no checks of emitted C# or program output here. Even a working sample could miss a lost overload selection, a wrong scope or a missing modifier on the model. The tests reveal what the authors checked. They cannot establish why the authors chose source fixtures.

## What I ran and what I read

I fetched the audit method and main, searched both test trees recursively and used in-memory Python counts over the C# declarations, attributes and helper calls. I checked the split classes, theory data, loops, multiple builds and source branches against the bodies. I read the helpers, compiler decisions and relevant lower-tier examples. I did not build, run tests, time them, run samples or invoke the formatter. This is a source audit. The execution counts below predict a complete passing run, without retries or shrinking.

I counted each fact and each inline row once. The one property is one runnable case with 100 planned trials. That gives **764 in Semantics and 16 in Construction**, or **879** across both if every trial counts separately. The 500 test methods comprise 423 facts, 76 theories and one property. In particular, `OverloadSelectionTests` has 100 cases at this revision. I excluded the 8, 4 and 12 Tier 3 cases in classes 6, 9 and 22 respectively, and all 12 cases in `ProjectedCallableArgumentInferenceTests` sharing file 3.

## How to read the inventory

The number identifies a class throughout. Each class lives in its namesake `.cs` file under `Test/Mist.Tests/Semantics`, except 0 in `Test/Mist.Tests/Construction`. The mix gives facts, inline rows and properties in that order. The Builds column counts calls to `ProgramModelBuilder.Build`. The buckets are **F** Function exists, **N** No function, **S** Seam and **U** Unclear. Each split below gives the exact test method lines at this revision. All rows of a cited method stay together.

- **P** means the `ProgramModelProbe` base. It creates a temporary directory, usually wraps statements in a generated `Probe.Run` program with fixture declarations, lexes and parses, checks for parse errors, then builds and binds with Standard type shells. Some tests supply the whole file. Its `BuildRun` returns build diagnostics. It never executes the program.
- **R** means `StandardModelProbe`. It generates and parses a probe and binds it alongside the real Standard sources. The library trees are loaded and parsed lazily once per process. A fresh model is built on each request. Only class 0 shares one build across its cases.
- **A** adds `ProgramAnalysisRunner.Run` after binding, only for the indicated cases. **Print** builds syntax trees, prints Mist, lexes, parses and prints Mist again. No path invokes the emitter, Roslyn or a child process.
- **Generation** applies to every P wrapper and R probe. These are fixed snippets or deterministic substitutions, including the mapping templates in 5, field types in 25–26 and pattern variants in 28. Only class 1 generates random programs. The helper table below separates full-file calls from wrappers.

| ID | Class | Facts / rows / properties | Input | Builds | Cases by bucket | Compiler contract |
|---:|---|---:|---|---:|---|---|
| 0 | `StandardResultArithmeticTests` | 2 / 14 / 0 | R fixture | 1 | S 16 | Standard arithmetic must return the numeric payload with exactly the possible errors, and its True and False aliases must refine Boolean to the right literals. |
| 1 | `AbstractRoundTripPropertyTests` | 6 / 0 / 1 | Print | 0 | S 7 | Printed abstract declarations, inheritance and implementations must parse and print identically a second time. |
| 2 | `AnonymousTypeResolutionTests` | 6 / 2 / 0 | P | 8 | F 8 | Anonymous members must retain their names, order and value types, share identical shapes and reject nameless projections. |
| 3 | `CallableArgumentInferenceTests` | 5 / 36 / 0 | P | 67 | F 41 | Calls must infer from lambdas and method groups, commit only the winning trial and explain a failed inference once. |
| 4 | `CastSelectionTests` | 14 / 9 / 0 | P | 24 | F 23 | A cast must record the best conversion or tie and distinguish the written target from the actual result, including optional enum lookups. |
| 5 | `ConformanceResolutionTests` | 16 / 8 / 0 | P | 24 | F 24 | A retroactive conformance must map the right closed members, enable overloads without adding base members and diagnose invalid mappings. |
| 6 | `ConstructedGenericMemberAccessTests` | 16 / 2 / 0 | P 17, R 1 | 18 | F 17, S 1 | A qualified generic receiver must carry its arguments through static members, nested types, bases and construction. |
| 7 | `ConversionClassifierTests` | 5 / 39 / 0 | P | 44 | F 44 | Conversions must distinguish identity, implicit, explicit, impossible and indeterminate relations between the supplied types. |
| 8 | `DeclarationDefaultAccessibilityTests` | 5 / 0 / 0 | P | 5 | F 5 | Unmarked constructors must be public, ordinary class fields and methods private, and explicit access preserved. |
| 9 | `EnumUnderlyingInferenceTests` | 1 / 15 / 0 | P | 16 | F 15, N 1 | Written enum values must determine the base and omitted values in time for a body to use the right conversion. |
| 10 | `EnumVariantPatternResolutionTests` | 12 / 0 / 0 | P | 18 | F 12 | A dotted variant must bind as equality while real type names and bad qualifications retain their usual meanings. |
| 11 | `ExplicitGenericInvocationTests` | 3 / 0 / 0 | P | 3 | F 1, S 2 | An unqualified call with written type arguments must select the named method, target the lambda and preserve a bracketed pack as one argument. |
| 12 | `ExtensionReceiverScopeTests` | 4 / 0 / 0 | P | 4 | F 4 | An extension receiver must be visible in instance bodies only, and unknown names must be diagnosed even in accessors. |
| 13 | `FunctionTypeResolutionTests` | 34 / 21 / 0 | P | 56 | F 50, S 5 | Function signatures must keep their shape through suffixes and aliases, and calls, lambdas and method groups must respect that shape. |
| 14 | `ImplicitConversionSelectionTests` | 7 / 32 / 0 | P | 39 | F 39 | Each target site must record the chosen implicit conversion at the right node, preserving ties and leaving ineligible values alone. |
| 15 | `InferenceThroughBasesTests` | 1 / 2 / 0 | P | 3 | F 3 | Inference must follow a matching generic base or conformance and report when none is reachable. |
| 16 | `InferenceThroughOptionalsTests` | 3 / 5 / 0 | P | 8 | F 8 | Optional slots must teach inference from present values while preserving the full parameter and leaving void or unrelated unions uninformative. |
| 17 | `InheritedGenericMemberTests` | 8 / 3 / 0 | P | 12 | F 11 | Inherited fields and methods must reflect the receiver’s substitutions through renamed, reordered and composed bases. |
| 18 | `InheritedGenericMethodTests` | 2 / 4 / 0 | P | 7 | F 6 | Inherited calls must close over the base path even by bare name, with an implementation hiding its abstract slot. |
| 19 | `IntrinsicCloneTests` | 2 / 14 / 0 | R, A 4 | 16 | F 7, S 9 | Intrinsic newtypes must retain a backing value and renamed members, allow permitted conversions and prefer their own overload. |
| 20 | `ListPatternResolutionTests` | 12 / 0 / 0 | P | 12 | F 11, U 1 | List positions and slices must use their own input types and reject impossible shapes or illegal bindings. |
| 21 | `NestedTypeResolutionTests` | 6 / 0 / 0 | P | 6 | F 6 | Nested types must register under their parent and dotted name, follow qualification and see outer type parameters. |
| 22 | `NewtypeCloneTests` | 10 / 13 / 0 | P, A 1 | 23 | F 6, N 17 | A clone must inherit the right source shape, rewrite self references through generic arguments and attribute clone-only errors correctly. |
| 23 | `NewtypeResolutionTests` | 5 / 0 / 0 | P, A 1 | 5 | F 1, N 4 | Cloned classes and structs must expose the right member types and constructor while protecting private storage. |
| 24 | `OverloadSelectionTests` | 24 / 76 / 0 | P | 101 | F 100 | Overload selection must preserve the right winner, ties and failures for calls, constructions and indexing without cascading a previous error. |
| 25 | `PackBindingTests` | 10 / 0 / 0 | P | 14 | F 10 | Fixed slots and packs must consume type arguments in order, preserving explicit brackets and diagnosing shortfalls. |
| 26 | `PackSpreadTests` | 7 / 3 / 0 | P | 13 | F 10 | Spreads must expand in order, give fields their aggregate type and reserve exactly the names the projected family can claim. |
| 27 | `PatternResolutionTests` | 31 / 4 / 0 | P | 48 | F 35 | Patterns must preserve comparisons, narrowing and names only on paths where the match establishes them. |
| 28 | `PropertyPatternResolutionTests` | 31 / 20 / 0 | P | 77 | F 51 | Property patterns must resolve storage on the narrowed receiver and scope whole and nested bindings to the successful branch or arm. |
| 29 | `RangeAndIndexResolutionTests` | 9 / 0 / 0 | P | 13 | F 9 | From-end indices and open ranges must keep their structure, and indexing and slicing must produce the correct element, subsequence or refusal. |
| 30 | `ReadonlyBlockTests` | 3 / 0 / 0 | P | 4 | F 3 | Only a readonly block must carry the flag, and its contents must still bind. |
| 31 | `RefOverloadSelectionTests` | 3 / 0 / 0 | P | 3 | F 1, S 2 | A written ref must select the reference overload, and a lone reference candidate must remain selectable. |
| 32 | `RegexChainSelectionTests` | 5 / 8 / 0 | R, A 8 | 13 | F 11, S 2 | An intrinsic regex-to-string step must compose with one declared conversion and preserve the correct refusal for invalid chains. |
| 33 | `SelectionRecordingTests` | 7 / 0 / 0 | P | 7 | F 7 | Bound operators and index expressions must retain the actual selected declaration and substituted slot when one exists. |
| 34 | `SignatureHidingTests` | 5 / 8 / 0 | P | 14 | F 13 | Only matching inherited signatures should be hidden, with duplicates, distinct closings and indexers resolved consistently. |
| 35 | `SwitchExpressionResolutionTests` | 16 / 0 / 0 | P | 16 | F 16 | A switch must preserve ordered arms and guards, infer or accept a result type and isolate each arm’s bindings and failures. |
| 36 | `TupleDeconstructionResolutionTests` | 8 / 0 / 0 | P | 9 | F 8 | Tuple declarations must type and publish each target, propagate written targets and reject bad shapes. |
| 37 | `TuplePatternResolutionTests` | 18 / 0 / 0 | P | 22 | F 14, S 4 | Tuple spelling must select the right test or decomposition and bind the whole tuple and elements at the right types and scope. |
| 38 | `TupleTypeIdentityTests` | 10 / 0 / 0 | P | 10 | F 9, U 1 | Tuple names must stay separate from structural identity, and literal elements must use contextual types only where needed. |
| 39 | `TypeAliasResolutionTests` | 8 / 0 / 0 | P | 8 | F 8 | Aliases must expand through chains and generic uses in calls and construction, with a cycle diagnosed once. |
| 40 | `TypeArgumentFixingTests` | 4 / 9 / 0 | P | 23 | F 13 | Inference must choose a bound all others reach, explain conflicts and respect explicit arguments and viable alternatives. |
| 41 | `TypePackDeclarationTests` | 8 / 0 / 0 | P | 8 | F 8 | Pack declarations must classify bracket requirements and fixed lengths and expose only valid domain members. |
| 42 | `TypeParameterDomainTests` | 5 / 9 / 0 | P | 15 | F 14 | Each parameter must receive its own type, value or pack domain, rejecting domains unsuitable for identity. |
| 43 | `UninitializedLocalTests` | 2 / 0 / 0 | P | 2 | F 2 | A local declared without a value must carry no initializer and still resolve in later assignments and reads. |
| 44 | `UnionNarrowingResolutionTests` | 8 / 0 / 0 | P | 9 | F 7, U 1 | A type test must retain the actual union constituent and narrow the branch correctly, with no constituent for an optional or plain input. |
| 45 | `UnionTypeResolutionTests` | 11 / 0 / 0 | P | 11 | F 10, U 1 | Union identity must ignore order and nesting, while overloads, inferred results and optional spellings respect the constituent types. |
| 46 | `UnknownCovariantWideningTests` | 5 / 0 / 0 | P | 11 | F 5 | Only the intended class construction widens toward unknown arguments, and reads through it must return unknown. |

## Function exists

The proposed tables replace the source setup. Changing the trait alone would leave the cost intact. Use Tier 1 for isolated decisions with direct values. Use Tier 2 for a binder or resolver walking a small hand-built tree with the relevant scope, type shells and diagnostic sink. In particular, a function taking context qualifies here when it can run on just those fragments. `Test/Mist.Tests/Helpers/BindingFragments.cs:33` demonstrates that setup. A real resolver belongs only in its owning chain. If a test needs a complete phase, use a bounded Tier 3 component check over hand-built input.

Compiler references below use unique filenames under `Source/Mist`, mostly in `ProgramModel/Construction`. Parentheses give the case count in this bucket. Ranges prefixed by L refer to test **method declarations**. Where a decision is private the row gives a callable entry as well.

### Calls and conversions

**24 (100) — OverloadSelectionTests.** Keep these distinctions when replacing the source fixture. The 24 failure-provenance cases alone account for nearly a quarter of the class.

| Test lines | Cases | Callable decision and rows |
|---|---:|---|
| L90–202 | 22 | `OverloadResolution.cs:51 Select` takes candidates, arguments, receiver and type arguments. Vary arity, typed locals versus literals, lone methods, constructors and misses. Assert winner or failure kind. For the inferred local, recorded method, implicit construction and message checks use `StatementBinder.cs:20 BindStatement`, `PostfixBinder.cs:201 BindInvocation`, `ExpressionBinder.cs:115 BindPrimary` and `OverloadFailure.cs:60 Report`. Combine the seven clean controls with their corresponding positive rows. |
| L212–387 | 29 | `OverloadResolution.cs:51 Select` and `:687 CompareConversions` take exact, widening, signed/unsigned, fitting constant, base and generic base cases. Check winner, no applicable candidate or just the unbeaten tied declarations and their reported names. |
| L430–442 | 24 | `PriorFailure.cs:50 Of` and `OverloadFailure.cs:13 Retain` distinguish 20 previously reported inputs from four unfinished ones. Provide direct, chained local, member, loop and other wrapped failures. Check retained children and whether a fallback is owed. To prove the first diagnostic actually survives, use `BodyBinder.cs:286 BindStatementList` with the failing producer and consumer together. These cases stop before Stage 5. |
| L452–509 | 7 | `MethodGroupConversion.cs:241 Accepts`, `:258 Settle` and `OverloadResolution.cs:51 Select` take a group with no consumer, fitting or rejected targets, and implicit versus explicit operators. Assert one owner for a failed call, winner or tie. |
| L533–603 | 18 | `OverloadResolution.Signature.cs:60 MoreSpecificSignature` and `OverloadResolution.cs:51 Select` take written versus substituted positions, nested types, method arity and crossed ties. Include constructor and indexer identities. Verify the bound index slot with `IndexBinder.cs:21 Bind`. |

At this commit `OverloadResolution.Ranking.cs:46 Rank` is **private**, as is its applicant type. Call `Select` or the narrower `RankConstructors` at line 12 for already matched constructors. `CallForm.cs:38 Close` returns the argument mapping, with each `ArgumentMatch.Target` computed at lines 80–86. Read the target from the returned mapping.

| ID (cases) and class | Direct inputs and expected results |
|---|---|
| 3 (41) CallableArgumentInferenceTests | L102–130 (17) use `TypeArgumentInference.cs:15 Infer` with fixed/open slots, ordinary arguments, groups and stub lambda results. Compare stated and inferred closed calls through `PostfixBinder.cs:201 BindInvocation`. L147–188 (15) vary candidate-specific lambda fits, coalesced groups and constructor targets with `OverloadResolution.cs:51 Select`, `ArgumentBinder.cs:558 Settle` and `ExpressionBinder.cs:473 BindConstructorCall`. Inspect the bound argument and target together. For the losing trial check the actual call registry via `BindInvocation`, with `BindingAttempt.cs:18 Attempt` and `:61 Apply` isolating which effects survive. L207–215 (9) vary conflicting, incomplete, ambiguous and bad-body inputs. Assert one diagnostic and conflicting types via the call binder and `OverloadFailure.cs:60 Report`. |
| 4 (23) CastSelectionTests | `CastOperatorSelection.cs:26 Best` takes source, target, interner and optional constant. Vary declaring side, base, generic substitution, signed ranges, exact or widened result, ties and no operator. Use `ExpressionBinder.cs:19 BindExpression` over a cast node for operand wrapping and optional enum versus identity results decided in `OperatorBinder.Cast.cs:9,65`. |
| 7 (44) ConversionClassifierTests | `ConversionClassifier.cs:44 Classify` takes the 39 pairs as directly constructed types. Vary direction across bases, numeric widths, unions, unknown, generic abstract types, enum underlyings, newtypes, refinements, declared operators and array lengths. Add constrained and value parameters, a constructed alias with and without an interner, matching and mismatched delegates and error sentinels in both directions. Check the classification enum. |
| 11 (1) ExplicitGenericInvocationTests | L71 uses `PostfixBinder.cs:88 BindGenericInvocation` with stated input and output types and an untyped lambda. Check the parameter and closed function type. |
| 13 (50) FunctionTypeResolutionTests | L169–190, 248 and 519–545 (7) use `ScopeResolver.cs:129 ResolveFunction`, `:587 ExpandAlias` and `TypeInterner.cs:329 GetOrCreateFunctionType` for zero/many parameters, ordered results, tuple distinction, aliases and nested identity. L259–348 (11) use `PostfixBinder.cs:201 BindInvocation` and `LambdaBinder.cs:24 Bind`, `:289 InferredReturnType` for arity, targets, parameter identity, static flag and agreeing, missing or conflicting returns. L355–509 (32) use `MethodGroupConversion.cs:53 Convert` for match, tie, receiver and inferred arguments, `:199 Convert` for registry effects and `:301 Report` for diagnostics. Vary generic, stated, enclosing, fixed and implemented slots. Include `PostfixBinder.cs:110 BindGenericName` for the terminal type literal and `StatedMethodArguments.cs:20 Bind` for bad explicit lists. |
| 14 (39) ImplicitConversionSelectionTests | L190–261 (17) use `ImplicitConversions.cs:19 At` over operand and target, varying integral fit, enum base, closed operators, lossless steps, ties and zero or multiple required declarations. Inspect wrapper, parameter, result and target. L170–181 (22) check **placement**. Supply a single site with a known conversion. Compare the bound child with its sibling or target, especially deconstruction from a literal versus a stored pair. See the site table below. |
| 15 (3) InferenceThroughBasesTests | `TypeArgumentInference.cs:561 Construction` and `:15 Infer` take a fixed conformer, generic conformer or unrelated type against a constructed parameter. Expect the corresponding argument or an open slot reported by `OverloadFailure.cs:60 Report`. |
| 16 (8) InferenceThroughOptionalsTests | `TypeArgumentInference.cs:15 Infer` takes bare, nested, optional, void and general union arguments. Check present types or failure, then check the two complete optional parameter types on `PostfixBinder.cs:201 BindInvocation`. |
| 31 (1) RefOverloadSelectionTests | L56 uses `OverloadResolution.cs:51 Select` on a lone ref candidate and a ref flag. Assert the selected declaration. |
| 32 (11) RegexChainSelectionTests | L92–129 use `OverloadResolution.cs:51 Select`, `ImplicitConversions.cs:19 At` and `ExpressionBinder.cs:19 BindExpression` with hand-declared intrinsic and user steps. Check the wrapped argument and cast operand. For the six admissions and two refusals, use `Assignability.cs:49 Judge` and `CastAnalyzer.cs:146 Judge` on the bound values. Distinguish cast-required MIST0158 from a chain needing two declarations. The latter test only requires some error today. |
| 33 (7) SelectionRecordingTests | `OperatorBinder.cs:308 MakeBinary`, `ExpressionBinder.cs:19 BindExpression` for unary minus and `IndexBinder.cs:21 Bind` take operator-bearing operands or receivers with single, competing, generic or positional indexers and arrays. Inspect the bound operator, indexer and nullable slot. Merely selecting a winner misses recording bugs. |
| 34 (13) SignatureHidingTests | `OverloadResolution.cs:276 WithoutHidden`, `:322 WithoutRefusedRivals`, `:51 Select` and `Indexability.cs:165 Indexers`, `:279 Select` take base/derived methods or indexers with repeated, distinct, abstract and coincident closed signatures. Check owner, surviving first declaration, substituted parameter and absence of spurious ambiguity. |
| 40 (13) TypeArgumentFixingTests | `TypeArgumentInference.cs:15 Infer` takes competing numeric, reference, unknown, refined and convertible bounds in either order. Check fixed type or conflicting pair. `OverloadResolution.cs:51 Select` and `OverloadFailure.cs:60 Report` cover an explicit union, an applicable rival and missing-parameter priority over conflict. |

**Placement rows for 14.** Each entry takes a hand-built node or member and its target environment. Verify where the converted expression ends up. These 22 are already counted above.

| Sites | Cases | Entry points |
|---|---:|---|
| Local, assignment, return, foreach, stored and literal deconstruction | 6 | `StatementBinder.cs:20 BindStatement`, `ImplicitConversions.cs:67 AtTupleElements` |
| Method argument, construction, function value | 3 | `PostfixBinder.cs:201 BindInvocation`, `ExpressionBinder.cs:115 BindPrimary` for creation, which wraps the settled arguments at `ExpressionBinder.cs:435` |
| Constructor chain, field, property, getter | 4 | `BodyBinder.cs:24 BindDelegateBody`, `:117 BindInitializer`, `:165 BindAccessorBodies` and `MemberBinder.cs:31 BindAll` on one owner |
| Lambda result, array and tuple elements, coalescing, switch arm | 5 | `LambdaBinder.cs:24 Bind`, `LiteralBinder.cs:271 BindArrayLiteral`, `:134 BindTupleLiteral`, `OperatorBinder.Comparisons.cs:11 BindVoidCoalescing`, `PostfixBinder.cs:14 BindPostfix` |
| Object and collection initializers, operator operand, index argument | 4 | `ObjectInitializerBinder.cs:17 Bind`, `OperatorBinder.cs:308 MakeBinary`, `IndexBinder.cs:21 Bind` |

### Declarations, types and members

| ID (cases) and class | Direct inputs and expected results |
|---|---|
| 2 (8) AnonymousTypeResolutionTests | `AnonymousObjectBinder.cs:16 Bind` takes explicit, identifier, member-tail and nameless entries. Check inferred fields, projections or MIST0416. `TypeInterner.cs:344 GetOrCreateAnonymousType` takes ordered names and types for repeated, reordered and renamed shapes. Read a member with `PostfixBinder.cs:14 BindPostfix`. |
| 5 (24) ConformanceResolutionTests | `ConformanceBuilder.cs:30 BuildAll` takes pending blocks in a small context. Supply named, inherited and differently closed slots, duplicate or redundant blocks, missing names and wrong kinds or arities. Check exact mappings, declaring type, base list and single refusal. `ConformancePropertySlotTests.cs:68` shows the setup. For the effects of conformance pass the resulting facts separately to `OverloadResolution.cs:51 Select` and `TypeMemberLookup.cs:22 Find`. A slot can enable an overload without appearing on the concrete type. |
| 6 (17) ConstructedGenericMemberAccessTests | Except L310. `ScopeResolver.NestedTypes.cs:18 ResolveNestedGeneric` and `:48 ResolveConstructedReceiver` take receiver, nested segments, arguments and scope. Check enclosing identity through bases, two distinct instances, generic nesting and missing names. Supply suffixes to `ScopeResolver.cs:69 Resolve`, a creation to `ExpressionBinder.cs:115 BindPrimary` and a static call to `PostfixBinder.cs:14 BindPostfix` with `GenericTypeMemberBinder.cs:14 BindMemberAccess`. Verify substituted member and result. |
| 8 (5) DeclarationDefaultAccessibilityTests | `ModifierBuilder.cs:18 Build` takes a declaration node, diagnostics and owner. Cross class and struct constructors with absent or explicit access and compare ordinary field and method defaults. |
| 9 (15) EnumUnderlyingInferenceTests | L46, 56, 66 and 87. `EnumTypeBuilder.cs:22 Build` takes name-only or annotated declarations for default byte or explicit base. `EnumMemberBinder.cs:23 BindAll` takes one enum with homogeneous or mixed written values and omissions. Assert base identity or union, next numeric value, initial zero or member name. |
| 12 (4) ExtensionReceiverScopeTests | `MemberBinder.cs:57 BindExtensions` takes one extension with an instance method, static method or accessor and a receiver or missing name. Check a clean read or one MIST0296. `IdentifierBinder.cs:22 BindName` isolates the lookup with an appropriate scope. |
| 17 (11) InheritedGenericMemberTests | `TypeSubstitution.cs:68 ForPath` and `:268 Apply` take receiver and declared base paths with same, renamed, reordered, nested or unused parameters. Check closed field and method types. Use `IdentifierBinder.cs:22 BindName` for a bare read and `PostfixBinder.cs:14 BindPostfix` for use of the substituted member. |
| 18 (6) InheritedGenericMethodTests | `OverloadResolution.cs:51 Select` with a candidate path and `TypeSubstitution.cs:268 Apply` give the inherited return and implementing owner. Use `PostfixBinder.cs:201 BindInvocation` with a group from `IdentifierBinder.cs:99 BindGroup` for the bare call through a derived parameter. |
| 19 (7) IntrinsicCloneTests | L81, 93, 106. Supply a backing type and two clones with conversions from `NewtypeConversions.cs:15 Synthesize`. Test direction and sibling separation via `ConversionRelation.cs:67 IsWithin`, then exact versus source overload via `OverloadResolution.cs:51 Select`. Split the four blanket admissions into widening or unwrapping, sibling cast and array stamping via `Assignability.cs:49 Judge`, `CastAnalyzer.cs:146 Judge` and `Stampability.cs:25 WhyNotStampable`. Check each intended permission directly. |
| 21 (6) NestedTypeResolutionTests | `TypeBuilder.cs:43 Build` takes a file scope and hand-built nested declarations. Check parent membership and dotted registration. Use `ScopeResolver.NameLookup.cs:35 ResolveNamedType` and `PostfixBinder.cs:14 BindPostfix` for outer parameters, deep static qualification and a parameter reached as a member. |
| 22 (6) NewtypeCloneTests | L207 tests both directions against source and bases with `ConversionRelation.cs:67 IsWithin`. L303 and 314 take matching, mismatched and reordered arguments through `CloneRenaming.cs:19 Rename` in a prepared clone scope. L263 uses `CloneDiagnostics.cs:17 Run` with source diagnostics and a callback producing repeated and clone-only findings. Assert one MIST0157 and one MIST0418 naming the right member. `ProgramAnalysisRunner.cs:138` uses this same wrapper. |
| 23 (1) NewtypeResolutionTests | L89 uses `AccessDomains.cs:18 Refusal` with outside owner, assembly, private member, clone and receiver. Verify MIST0159 via `AccessibilityAnalyzer.cs:22 Analyze` over the constructed use. |
| 25 (10) PackBindingTests | `PackBinding.cs:38 Bind` takes fixed slots, absorber, domain and ordered arguments. Check zero, middle, extra, reordered and already bracketed packs. `ScopeResolver.cs:542 BindPack` covers direct multiple slots and the too-few case with MIST0411 and minimum count. L83 compares displayed slot names across builds. Use one interner if testing actual identity. |
| 26 (10) PackSpreadTests | `PackBinding.cs:38 Bind` takes expanded or empty spreads in order. `SpreadMember.cs:20 AggregateType` and `TypeSubstitution.cs:268 Apply` return the closed tuple. `SpreadMember.cs:41 ValidateStems` and `TypeMemberLookup.cs:22 Find` separate collisions, safe names, fixed positions and out-of-range projections. Use `IdentifierBinder.cs:22 BindName` for a missing name. |
| 38 (9) TupleTypeIdentityTests | Except L40. `TypeInterner.cs:315 GetOrCreateTupleType`, `ScopeResolver.cs:69 Resolve` and `ConversionRelation.cs:253 IsIdentity`, `:67 IsWithin` take named and unnamed shapes, widening elements and differing arities. Compare named wrappers and underlying instances. `LiteralBinder.cs:134 BindTupleLiteral` takes named, nested, target-dependent or already typed elements. Check element names and actual types against the target. |
| 39 (8) TypeAliasResolutionTests | `TypeAliasBuilder.cs:29 Build` takes predeclared aliases with the resolver’s alias callback wired back to the builder as in `ProgramModelBuilder.cs:115`. Vary forward chains, self and mutual cycles. Expect the underlying instance or one cycle finding. Use `ScopeResolver.cs:587 ExpandAlias`, `OverloadResolution.cs:51 Select` and `ExpressionBinder.cs:115 BindPrimary` for closed or generic alias identity, overload and construction. |
| 41 (8) TypePackDeclarationTests | `TypeParameterPopulator.cs:22 Populate` takes the whole parameter list. Vary ordinary, params, one or two explicit packs, fixed length and two bracket-free packs. Inspect kind, arity, demotion and MIST0404. `PostfixBinder.cs:14 BindPostfix` on the pack domain distinguishes Length from a missing member. |
| 42 (14) TypeParameterDomainTests | `TypeParameterDomainResolver.cs:41 Resolve` takes parameters and their annotations. Check each ordinal for ordinary, five primitive, mixed, open or fixed pack and refined alias cases. `DependentDomains.cs:21 Primitive` supplies the admission decision. Check MIST0407 for string, float, double and decimal through the resolver. |
| 45 (10) UnionTypeResolutionTests | Except L78. `TypeInterner.cs:276 GetOrCreateUnionType` takes permuted and nested components. `ScopeResolver.cs:69 Resolve` compares optional and generic aliases. `OverloadResolution.cs:51 Select` takes a pair of candidates with exact, widening, covering-union or optional arguments. Check inferred local via `StatementBinder.cs:20 BindStatement`. `UnionConversion.cs:19 Bind` describes how to enter a union. It cannot by itself establish which overload won. |
| 46 (5) UnknownCovariantWideningTests | `ConversionRelation.cs:353 WidensToUnknownArguments` and `:67 IsWithin` take class versus struct, unknown versus another supertype and both directions. `PostfixBinder.cs:201 BindInvocation` on the widened receiver must yield unknown. |

### Patterns, expressions and statements

A pattern can be checked by itself. When the claim concerns a use of its binding, supply the smallest enclosing statements as well. In particular, a correct pattern object alone cannot show that an else branch rejects the name.

| ID (cases) and class | Direct inputs and expected results |
|---|---|
| 10 (12) EnumVariantPatternResolutionTests | `PatternBinder.cs:32 Bind` takes variant names, missing variants, dotted types, non-enum qualifiers and combinators against known or unknown inputs. Check equality versus type test, retained type, binding and MIST0298. Use `OperatorBinder.Comparisons.cs:151 BindRelational` for Boolean result and `PostfixBinder.cs:14 BindPostfix` for arm position. |
| 20 (11) ListPatternResolutionTests | Except L113. `PatternBinder.cs:32 Bind` takes positional, sliced, relational and forbidden nested bindings on arrays, competing indexers, non-indexable or unknown inputs. Check position count, element names, narrowed types and diagnostics. `Indexability.cs:45 SelectPosition` and `:135 SliceType` isolate the two input types. |
| 27 (35) PatternResolutionTests | `PatternBinder.cs:32 Bind` takes tested type, catch-all, discard, primitive and relational nodes, grouping, three operands, conjunction, disjunction and negation. Assert comparison kind, narrowing, retained names, union count and refusal to bind. `OperatorBinder.Comparisons.cs:151 BindRelational` gives Boolean or error. Use `BodyBinder.cs:286 BindStatementList` for condition, loop, branch, sibling and following reads, including a rejected name. |
| 28 (51) PropertyPatternResolutionTests | L67–130 (8) use `MemberResolution.cs:162 ResolveStorage` and `PatternBinder.cs:32 Bind` on primitive, inherited, closed, optional, nested and empty receivers. L143–257 (12) vary prefixes, aliases, unknowns and unions. Check receiver after narrowing, member owner, constituent and whole binding. L270–369 (17) and L379–488 (14) also exercise simultaneous names, discards, siblings, missing types, methods versus storage and unknown members. Use `BodyBinder.cs:286 BindStatementList` or `PostfixBinder.cs:14 BindPostfix` for branch or switch scope and `OperatorBinder.Comparisons.cs:151 BindRelational` for recovery. Assert identity inside the guard, absence outside, and exact complaint counts. The private property path starts at `PatternBinder.Properties.cs:20`. |
| 29 (9) RangeAndIndexResolutionTests | `ExpressionBinder.cs:19 BindExpression` takes from-end and range nodes with either or both bounds absent. Check index, operand and nested bound types. `IndexBinder.cs:21 Bind` takes array, already sliced array, string or unsupported receiver and index versus range. Expect element, subsequence or MIST0353. |
| 30 (3) ReadonlyBlockTests | `StatementBinder.cs:20 BindStatement` takes ordinary and readonly blocks, empty or with declarations and reads. Check flag, supported statements, locals and errors. |
| 35 (16) SwitchExpressionResolutionTests | `CommonTypeInference.cs:11 Infer` takes agreeing, incompatible or failed results. `PostfixBinder.cs:14 BindPostfix` takes a switch suffix and optional target. Check empty arms, order, guards, target override, unresolved patterns, single failure and isolated arm names. Include a subsequent read via `BodyBinder.cs:286 BindStatementList`. |
| 36 (8) TupleDeconstructionResolutionTests | `StatementBinder.cs:20 BindStatement` takes inferred or written targets and known, unknown-element, wrong-arity or non-tuple input. Check target types, initializer context and MIST0365/0366. Include later reads with `BodyBinder.cs:286 BindStatementList`. L91’s single-target syntax can separately be checked in the parser module. |
| 37 (14) TuplePatternResolutionTests | L85 onward. `PatternBinder.cs:32 Bind` takes nested, named, mismatched, tuple or unknown input and binding permission from the surrounding combinator. Check whole shape without names, lifted elements, tested type and refusals. Use `OperatorBinder.Comparisons.cs:151 BindRelational` for an unresolved value pattern and `BodyBinder.cs:286 BindStatementList` for branch visibility and member reads. |
| 43 (2) UninitializedLocalTests | `BodyBinder.cs:286 BindStatementList` takes an uninitialized local, writes in both branches and a later read. Check a null initializer and successful lookup. This makes no claim about definite assignment. |
| 44 (7) UnionNarrowingResolutionTests | Except L62. `PatternBinder.cs:690 MatchConstituent` and `:32 Bind` take an exact member, subtype, absent type, optional or non-union. Check the selected member versus narrowed type or no member. `OperatorBinder.Comparisons.cs:151 BindRelational` verifies MIST0345 plus the error node. `StatementBinder.cs:20 BindStatement` verifies the condition and branch reads. |

## Unclear because the case repeats a lower test

All four have an intelligible goal. The uncertainty is what additional failure the source version would catch. The witnesses below are in `Test/Mist.Tests/Semantics`.

| ID and line | Cases | Existing check |
|---|---:|---|
| 20 L113 | 1 | `ListPatternInputBindingTests.ACustomShapeRecordsItsSelectedIndexer_AndABareSliceRecordsNothing` checks that a bare slice has no subpattern. |
| 38 L40 | 1 | `ConstructedTupleAndAnonymousInterningTests.ATupleOfTheSameElementInstances_IsReused` checks reference reuse for one shape. |
| 44 L62 | 1 | `UnionNonConstituentPatternTests.AConstituentTypeTest_IsAdmittedAndNarrowsThroughIt` checks reference identity for the same integer member of the integer/string union. L85 still checks the error node in addition to the diagnostic. |
| 45 L78 | 1 | `UnionAndFunctionTypeInterningTests.ASetLeavingOneConstituent_IsThatTypeBareAndNoCarrier` checks that a repeated constituent collapses to the original type. |

## For the owner

- I counted the Mist printer round trip as a seam. The printer lives under Parsing, but the assertion compares two prints around a parse of generated text. The ruling about parsing a literal and stopping at the tree does not explicitly cover this. If the whole printer belongs to the parser module for budgeting, move 7 cases (106 trials including the facts) to Module and remove two from the proposed Tier 4 count.
- I treated real Standard declarations as a shared input boundary. The 11 proposed checks of that contract include a single `WhenAll` case from class 6. I applied the two-to-five guideline where a class has that many independent seam examples and gave purely local decisions no separate source quota. Two cases for every class here would already take 94 of the roughly 100 places across the repository.
- A clean analysis of one expression in 19 or 32 is weak evidence about which rule admitted it. I assigned those cases to the intended decision named by the fixture and recommend checking that rule explicitly. No observed runtime behaviour here calls for a new sample.

## Totals

Count a split class once in each bucket it touches. Fourteen classes split, so the class column sums to 61. Each case appears once.

| Bucket | Classes | Facts | Theory rows | Properties | Cases | With trials expanded |
|---|---:|---:|---:|---:|---:|---:|
| Module | 0 | 0 | 0 | 0 | 0 | 0 |
| Seam | 9 | 25 | 22 | 1 | 48 | 147 |
| Function exists | 45 | 381 | 325 | 0 | 706 | 706 |
| No function | 3 | 13 | 9 | 0 | 22 | 22 |
| Valid behaviour | 0 | 0 | 0 | 0 | 0 | 0 |
| Unclear | 4 | 4 | 0 | 0 | 4 | 4 |
| **Distinct total** | **47** | **423** | **356** | **1** | **780** | **879** |

### Shared helpers and repeated work

`ProgramModelProbe.cs` and `StandardModelProbe.cs` are in `Test/Mist.Tests/Helpers`. Count each case once per helper it reaches, including indirect calls. Rows overlap. Where a helper has a long list of users, the numbers are **class ID × cases**. Private wrappers confined to one class are included through their shared callees.

| Helper or base | Classes | Cases | Users and scope |
|---|---:|---:|---|
| `ProgramModelProbe` constructor and disposal | 43 | 728 | All except 0, 1, 19, 32. Includes 6 L310 even though it calls R. |
| P `Build`, `Parse`, `StandardTypesAmbientProvider`, `Backend/AmbientProviderTestHelper.RegisterStandardTypes` | 43 | 727 | The same 43 classes. Exclude the one case 6 L310. Of these, 16 use full files directly, namely 5×7, 7×1, 8×5 and 11×3. |
| P `BuildModel` with `Fixtures` and `Preamble` | 41 | 711 | All P builds except those 16. Classes 8 and 11 supply only full files. |
| P `InitializerOf` | 30 | 314 | 2×3, 3×31, 4×22, 5×1, 6×7, 9×1, 10×8, 13×25, 14×23, 15×2, 16×6, 18×5, 20×7, 21×3, 23×1, 24×49, 27×19, 28×29, 29×8, 31×3, 33×7, 34×13, 35×4, 37×10, 38×3, 39×3, 40×10, 44×5, 45×5, 46×1 |
| P `SingleLocal` | 13 | 30 | 2×1, 4×1, 6×2, 10×1, 13×1, 17×9, 22×4, 23×3, 24×1, 27×1, 35×1, 45×1, 46×4 |
| P `DeclarationIn` | 32 | 364 | 2×4, 3×31, 4×23, 5×1, 6×13, 9×1, 10×9, 13×34, 14×30, 15×2, 16×6, 17×9, 18×5, 20×7, 21×3, 22×4, 23×4, 24×50, 27×20, 28×29, 29×8, 31×3, 33×7, 34×13, 35×5, 37×10, 38×4, 39×3, 40×10, 44×5, 45×6, 46×5 |
| P `BodyIn` | 36 | 433 | 2×7, 3×31, 4×23, 5×1, 6×15, 7×40, 9×1, 10×9, 13×38, 14×34, 15×2, 16×6, 17×9, 18×5, 20×7, 21×3, 22×4, 23×4, 24×50, 27×20, 28×31, 29×8, 30×3, 31×3, 33×7, 34×13, 35×5, 36×4, 37×10, 38×10, 39×3, 40×10, 43×1, 44×5, 45×6, 46×5 |
| P `BuildRun` | 25 | 221 | 2×1, 3×31, 4×1, 6×1, 10×8, 12×4, 13×15, 15×1, 16×2, 17×1, 18×1, 20×5, 24×51, 27×12, 28×40, 29×1, 30×1, 34×1, 35×11, 36×5, 37×10, 39×2, 40×13, 43×1, 44×2 |
| P `Errors` | 24 | 144 | 2×1, 5×7, 6×1, 10×3, 13×15, 15×1, 16×2, 18×1, 20×5, 24×27, 25×1, 26×5, 27×12, 28×17, 29×1, 34×1, 35×11, 36×3, 37×7, 39×2, 40×13, 41×2, 42×4, 44×2 |
| `TypeDisplay.Mist` | 10 | 99 | 3×32, 6×12, 9×15, 11×1, 13×1, 15×2, 16×6, 18×5, 24×17, 40×8 |
| R `StandardModelProbe.Build`, `StdlibTestHelper.LoadStdlib`, `StandardInteropAmbient` | 4 | 46 | 0×16, 6×1, 19×16, 32×13. These account for 31 model builds. |
| `IClassFixture<StandardResultArithmeticFixture>` | 1 | 16 | 0 only. Its `Select` calls `OperatorSelection.cs:33 Select` on constructed operands. |
| `MistLexer`, `MistParser` | 47 | 780 | Every path, including the printer property. |
| `ProgramModelBuilder.Build` | 46 | 773 | All except 1. |
| `ProgramAnalysisRunner.Run` | 4 | 14 | 19 L81 ×4, 22 L263 ×1, 23 L89 ×1, 32 L117–129 ×8. |
| `BuildTestCase`, `AssertRoundTrip` and `MistPrettyPrinter.cs:24 Print` | 1 | 7 | 1 only. The generator supplies one property and the assertion helper handles six facts. Both paths print twice. |

**870 model builds** comprise 839 with shells and 31 with Standard. I followed the call chain from each test, multiplying by the row count and choosing just the matching switch branch for each of class 14’s 21 sites. For example, 3 L102, 115, 147 and 170 contribute 11 + 4 + 9 + 2 extra builds. Class 28 L357 builds four times per row. Class 0 L47 loops over 11 numeric families, three operations and three operand pairs, hence 99 selections plus 12 in the arithmetic theory. All use one model. Class 1 L381 requests 100 trials, hence 106 round trips including facts and 212 printer calls. It checks text stability, which could miss a declaration already lost on the first print.

### No function, ranked by cases

These claims depend on the builder coordinating multiple steps. Calling the pieces in the right order inside the test would bake in the very behaviour at issue. The proposals describe inputs and outputs for a smaller production entry point.

| Rank | Class and test lines | Cases | Present decision and proposed function |
|---:|---|---:|---|
| 1 | 22 NewtypeCloneTests, L187, 198, 223, 230, 241, 251, 290, 321, 336, 382 and 391 | 17 | `NewtypeCloner.cs:17 CloneAll` scans the registered program and replaces placeholders. `:42 BindSource` closes the root. `ProgramModelBuilder.cs:93–94,191–223` coordinates signatures and bodies, with `ConcreteTypeBuilder.cs:85,159` handling bases, constraints and members. Extract a function taking one newtype declaration, source lookup, enclosing and pack substitutions and the interner. Return the clone kind, immediate and root sources, renamed scope, bases, constraints and member declarations with body bindings or findings. Test that nested types and external conformances stay with the source and a self construction uses the clone. |
| 2 | 23 NewtypeResolutionTests, L65, 73, 81 and 99 | 4 | `NewtypeCloner.cs:72 CloneOf` chooses the replacement and `ConcreteTypeBuilder.cs:192 ResolveMember` dispatches fields, methods and constructors during `ProgramModelBuilder.cs:222–224`. Use the same extraction as rank 1. Given a source class or struct, clone owner and substitution, return the cloned field, method and constructor signatures with their owners. Feed these to member lookup and constructor binding. A fabricated final member would assume the copy succeeded. L99 currently checks type and parameter count but does not assert constructor owner directly. |
| 3 | 9 EnumUnderlyingInferenceTests, L99 | 1 | `ProgramModelBuilder.cs:91–94` runs `MemberBinder.cs:41 BindEnums` before `:31 BindAll`. Extract the ordered operation over enum declarations, dependent bodies and binding context. Return populated enum bases, bound bodies and diagnostics. A cast from an inferred enum should select the double parameter. Supplying an already resolved enum to cast selection would skip the ordering claim. |

### Seam boundaries and cases to keep

| Stages | Class and current cases | Keep | Specific evidence worth retaining |
|---|---|---:|---|
| Mist printer → lexer/parser → printer | 1 AbstractRoundTripPropertyTests, all 7 | 2 | L454 abstract inheritance and L512 mixed declarations. Keep fixed trees. Move randomized breadth to direct printer checks or parser-only checks within one module. |
| Parser → model binder | 11 ExplicitGenericInvocationTests, L61 and 85 (2) | 2 | Unqualified generic primary reaches callable selection, and a bracketed list arrives as one pack. Both currently parse the same three-call file, so isolate the examples. |
| Parser → model binder | 13 FunctionTypeResolutionTests, L201–238 (5) | 2 | L218 parenthesized and suffixed forms give one instance. L238 places optionality on the array. Test the remaining rank, length and optional forms directly on type syntax. |
| Parser → model binder | 31 RefOverloadSelectionTests, L44 and 50 (2) | 2 | The same identifier with and without ref must reach different overloads. A prefilled flag cannot check the token’s passage. |
| Parser → model binder | 37 TuplePatternResolutionTests, L48–76 (4) | 3 | L48 unnamed elements alone, L67 trailing name only and L76 element names plus trailing name. These distinguish the grammar alternatives that deliver different binding shapes. |
| Standard declarations → bound model and operator selection | 0 StandardResultArithmeticTests, all 16 | 5 | Keep L36 integer division adding an error to MessageError and decimal addition merging Exception with MessageError, both L68 Boolean aliases and L77’s concrete-operator inventory. Use direct operator tables for the remaining ranking combinations. The Boolean contract has a separate purpose from arithmetic. |
| Standard declarations → bound model | 6 ConstructedGenericMemberAccessTests, L310 (1) | 1 | Real `Task<int>.WhenAll` takes the closed task array and its automatically unwrapped result is an integer array. |
| Standard declarations → bound model | 19 IntrinsicCloneTests, L44 and 65 (9) | 3 | Keep L44 for intrinsic backing and clone kind, then the same-clone addition and string ToUpper rows for renamed numeric and string results. Exercise other members with small declarations. |
| Standard declarations → bound model | 32 RegexChainSelectionTests, L74 and 83 (2) | 2 | Use the real Regex conversion once on the way into a declared operator and once on the way out. Check the recorded intermediate types. |
| **Total** | **48 cases, 147 with trials** | **22** | **2 printer round trips, 9 parser-to-binder examples and 11 Standard contracts.** |

The Standard checks depend on the library’s actual declarations. Share the parsed inputs and keep the model work bounded. Use constructed declarations for the wider ranking matrix. Preserve family coverage by checking the operator signatures in the shared inventory at L77. None of the 14 calls into analysis checks a separate Stage 4-to-5 failure handoff that needs another integration case.
