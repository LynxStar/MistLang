# Which members a node runs

MIST-4644 revisits the MIST-4595 inventory on the standard pipeline at
`0cafde3e6` and `e3c7c55f8`. See the [measurements and checks](../notes/step5-calls.md)
and the [step content contract](CONTENT.md).

[FlowContent](../../../../Source/Mist/ProgramAnalysis/Flow/FlowContent.cs)
describes a step in a particular body and closing. Its ordered
[member runs](../../../../Source/Mist/ProgramAnalysis/Content/MemberRun.cs)
carry the site, operation, selected member, receiver and inputs. A getter
and a setter on one owner have distinct entry points. An implicit receiver,
a static call, a fresh instance and a projection have different origins.

## Inventory

A rule can need the potential members of an open site before a graph exists.
The [source projections](../../../../Source/Mist/ProgramAnalysis/Content)
take the bound site and any additional input such as access direction or a
copy plan. A bound method, constructor, initializer Add or parameter signature
is already selected. Only the flow view schedules occurrences and supplies
closed arguments. The last five rows identify the staged consumers.

| ID | Reader | Reads now |
|---|---|---|
| PJ | [`PurityJudge`](../../../../Source/Mist/ProgramAnalysis/PurityJudge.cs) | CallTarget, AccessorSlot, AppliedOperator.Of, IndexCalls, CountedReads, PatternCalls, IterationCalls, FormattingCalls, CopyCalls.Targets and TI/DX |
| CC | [`ContextCalls`](../../../../Source/Mist/ProgramAnalysis/ContextCalls.cs) | Bound callees and keys, AppliedOperator.Of, AccessorSlot.Accessors, IndexCalls.Potential, PatternCalls.Counted and GetterOf, IterationCalls.Calls, ConstructionCalls and ReleaseCalls |
| RI | [`ReadonlyInference`](../../../../Source/Mist/ProgramAnalysis/ReadonlyInference.cs) | AppliedOperator.Dispatch, AccessorSlot, IndexCalls.Read and ReadCount, PatternCalls, LoopEnumerators, CopyCalls.Targets and TI/DX |
| RA | [`ReadonlyAnalyzer`](../../../../Source/Mist/ProgramAnalysis/Rules/ReadonlyAnalyzer.cs) | Same sources as RI, with IndexCalls.Count and Slice, FormattingCalls and the current receiver frame |
| FE | [`FieldEffects`](../../../../Source/Mist/ProgramAnalysis/Refinements/FieldEffects.cs) | CallTarget.Selected, AppliedOperator.Dispatch and AccessorSlot, retaining the unknown construction barrier |
| CM | [`CalledMember`](../../../../Source/Mist/ProgramAnalysis/Handling/CalledMember.cs) | AccessorSlot, AppliedOperator.Dispatch, FormattingCalls.Uses and ConstructionCalls.WithArguments for handling descriptors |
| HC | [`HandlingCheck`](../../../../Source/Mist/ProgramAnalysis/Handling/HandlingCheck.cs) | AccessorSlot, FormattingCalls.Sites, ReleaseCalls.ForScope and Inherited |
| HV | [`HeldValues`](../../../../Source/Mist/ProgramAnalysis/Handling/HeldValues.cs) | IndexCalls.Potential, IterationCalls.Open and CopyCalls.Declared for implied receiver edges |
| PC | [`PatternCalls`](../../../../Source/Mist/ProgramAnalysis/Content/PatternCalls.cs) | Shared demand and length tests, PositionOf and MemberOf for one element, Of for distinct slots, Counted for potential counted reads |
| VW | [`ValueWrites`](../../../../Source/Mist/ProgramAnalysis/ValueWrites.cs) | CallTarget.Callable, AccessorSlot, PatternCalls and IterationCalls.Open |
| VN | [`ValueNames`](../../../../Source/Mist/ProgramAnalysis/ValueNames.cs) | AccessorSlot and AppliedOperator.Of for aliases and handed values |
| IR | [`ImplicitReceiverCalls`](../../../../Source/Mist/ProgramAnalysis/Content/ImplicitReceiverCalls.cs) | PatternCalls, IterationCalls.Open and IndexCalls.Potential projected onto recoverable receiver expressions |
| RS | [`RefStructMembers`](../../../../Source/Mist/ProgramAnalysis/RefStructMembers.cs) | ConstructionCalls.NextDeclared, AccessorSlot.OnStorage, IndexCalls.Potential, PatternCalls and IterationCalls for possible boxing |
| RW | [`ReferenceReceivers`](../../../../Source/Mist/ProgramAnalysis/ReferenceReceivers.cs) | FlowContent.WaitEdges with the ref receiver policy, MemberWaits.Roots and the task drop registry |
| OW | [`ObjectMembers`](../../../../Source/Mist/ProgramAnalysis/Refinements/ObjectMembers.cs) | FlowContent.WaitEdges with conservative access, MemberWaits.Roots and ConstructionCalls.ChainedOf |
| UT | [`UsesTable.Calls`](../../../../Source/Mist/ProgramAnalysis/Ownership/UsesTable.Calls.cs) | CallTarget, AppliedOperator.Of, AccessorSlot.StorageCall, IndexCalls.Storage, ConstructionCalls.StorageOwner, IterationCalls, PatternCalls.MemberOf, CopyCalls.OfOperand and ReleaseCalls.Potential |
| RL | [`ReadonlyLocalReceivers`](../../../../Source/Mist/ProgramAnalysis/Rules/ReadonlyLocalReceivers.cs) | CallTarget.OnHolder, AccessorSlot, IndexCalls.Count, IterationCalls and PatternCalls |
| RC | [`ReadonlyConstrainedReceivers.Patterns`](../../../../Source/Mist/ProgramAnalysis/Rules/ReadonlyConstrainedReceivers.Patterns.cs) | PatternCalls for demanded slots on the recursively projected type |
| LE | [`LoopEnumerators`](../../../../Source/Mist/ProgramAnalysis/Content/LoopEnumerators.cs) | IterationCalls with the isolated enumerator filter and ClrCallbacks.DisposeOf |
| CL | [`CloneCalls`](../../../../Source/Mist/ProgramAnalysis/CloneCalls.cs) | CopyCalls.Declared and ForOwnedFields with OwnedStructCopies and the clone predicate |
| CD | [`CloneDispatch`](../../../../Source/Mist/ProgramAnalysis/CloneDispatch.cs) | AccessorSlot, PatternCalls, CallTarget.Callable, ConstructionCalls.ClosedChain and InitializationCalls for generic bodies |
| SP | [`SignaturePass.Bodies`](../../../../Source/Mist/ProgramAnalysis/Ownership/SignaturePass.Bodies.cs) | CopyCalls for field copies in ownership summaries |
| FM | [`FormattingCallbacks`](../../../../Source/Mist/ProgramAnalysis/FormattingCallbacks.cs) | FormattingCalls.Sites and Uses, Content/ElementComparisons and the type-based formatter and CLR callback providers |
| TI | [`TypeInitializer`](../../../../Source/Mist/ProgramAnalysis/TypeInitializer.cs) | InitializationCalls.TriggeredBy and StaticCall, ConstructionCalls for explicit, implicit, constrained and chained construction |
| LF | [`LocalFunctionReads`](../../../../Source/Mist/ProgramAnalysis/LocalFunctionReads.cs) | CallTarget.NamedLocal and existing function-value flow for activation |
| DX | [`PurityJudge.Exits`](../../../../Source/Mist/ProgramAnalysis/PurityJudge.Exits.cs) | ReleaseCalls for inherited, awaited and nested releases, with the lifetime plan supplying exits |
| PI | [`PurityInference.Roots`](../../../../Source/Mist/ProgramAnalysis/PurityInference.Roots.cs) | AccessorSlot, PatternCalls, IndexCalls.Potential, ConstructionCalls and the copy and release summaries |
| OS | [`OriginSurvey`](../../../../Source/Mist/ProgramAnalysis/OriginSurvey.cs) | AppliedOperator.Of and Dispatch for retention of operands |
| OG | [`Origins`](../../../../Source/Mist/ProgramAnalysis/Origins.cs) | ConstructionCalls.ConstructorOf and CopyCalls.Declared for provenance |
| CA | [`CallArguments`](../../../../Source/Mist/ProgramAnalysis/CallArguments.cs) | CallTarget.Supplied and AppliedOperator.Of for the supplied operand list |
| FS | [`FrameScopes`](../../../../Source/Mist/ProgramAnalysis/FrameScopes.cs) | AppliedOperator.Of and its operands for lent scopes |
| UV | [`UnknownViewReferences`](../../../../Source/Mist/ProgramAnalysis/UnknownViewReferences.cs) | CallTarget.OnCopy for possible receiver use |
| OR | [`ObjectReach`](../../../../Source/Mist/ProgramAnalysis/Refinements/ObjectReach.cs) | IterationCalls.Open and IndexCalls.FromEnd for private reach |
| AR | [`AccessorAnalyzer`](../../../../Source/Mist/ProgramAnalysis/Rules/AccessorAnalyzer.cs) | CountedReads.Declared shared with AccessibilityAnalyzer for named members, including skipped reads |
| RF | [`RefinementAnalyzer`](../../../../Source/Mist/ProgramAnalysis/Rules/RefinementAnalyzer.cs) | Bound counted index and slice parameter types for proving offsets |
| MW | [`MemberWaits`](../../../../Source/Mist/ProgramAnalysis/Flow/MemberWaits.cs) | StepContent.Runs, FlowContent.TargetOf and MemberRun.EntryPoint, with lifetime and function edges |
| LC | [`BodyLowering.Calls`](../../../../Source/Mist/Backends/CSharpTranspiler/Emitter/Steps/BodyLowering.Calls.cs) | Closed MemberRun and Follow for construction, calls and deferred invocation |
| LP | [`BodyLowering.Observations`](../../../../Source/Mist/Backends/CSharpTranspiler/Emitter/Steps/BodyLowering.Observations.cs) | Pattern.Tests, list positions, SharedPaths and the run at each demanded projection |
| LO | [`BodyLowering.Operators`](../../../../Source/Mist/Backends/CSharpTranspiler/Emitter/Steps/BodyLowering.Operators.cs) | StepContent.Runs for operations and access, iteration steps and lifetime release actions |
| LM | [`MemberTable`](../../../../Source/Mist/Backends/CSharpTranspiler/Emitter/Data/MemberTable.cs) | Closed declarations and conformance bindings for the selected slot |
| LW | [`WaitAnalysis`](../../../../Source/Mist/Backends/CSharpTranspiler/Emitter/Waits/WaitAnalysis.cs) | MemberWaits through the staged wait facts for closed roots |

## Coverage by model kind

The tables give local execution order on a taken path for 57 expressions,
14 statements, ten patterns and eight associated sites. Child evaluations
have their own rows. ∅ means no local call. A conditional or repeated event
can occur zero or more times. `RefinementPattern` composes patterns.

### Expressions

| Local execution | Model kind |
|---|---|
| Evaluate values left to right. Anonymous carrier allocation is a representation operation. | [`AnonymousObjectExpression`](../../../../Source/Mist/ProgramModel/Model/Expressions/AnonymousObjectExpression.cs) |
| Evaluate captures and size, then allocate. No selected constructor for the array. | [`ArrayCreationExpression`](../../../../Source/Mist/ProgramModel/Model/Expressions/ArrayCreationExpression.cs) |
| Evaluate elements left to right. Run spread/copy steps through their corresponding contributors. | [`ArrayLiteralExpression`](../../../../Source/Mist/ProgramModel/Model/Expressions/ArrayLiteralExpression.cs) |
| Evaluate input. Type/representation test and conversion. Any type-capture initializer is a child run. | [`AsExpression`](../../../../Source/Mist/ProgramModel/Model/Expressions/AsExpression.cs) |
| Capture target path before RHS. Plain scalar store calls setter on captured holder when selected, or gets a ref and stores through it. Tuple leaves use their own stores. Coalescing reads once and only evaluates RHS and stores on absence. | [`AssignmentExpression`](../../../../Source/Mist/ProgramModel/Model/Expressions/AssignmentExpression.cs) |
| Schedule the separate body, with its own calls. Cleanup belongs to the handle's lifetime. | [`AsyncBlockExpression`](../../../../Source/Mist/ProgramModel/Model/Expressions/AsyncBlockExpression.cs) |
| Lift schedules a deferred operand body. Wait evaluates operand and waits. Neither implies a second call to the operand's member. | [`AsyncExpression`](../../../../Source/Mist/ProgramModel/Model/Expressions/AsyncExpression.cs) |
| ∅ | [`BackingFieldReferenceExpression`](../../../../Source/Mist/ProgramModel/Model/Expressions/BackingFieldReferenceExpression.cs) |
| Left, then right if reached. Invoke selected non-intrinsic operator with no instance receiver, or run built-in operation. Structural/foreign equality and string concatenation can select callbacks on component values. | [`BinaryExpression`](../../../../Source/Mist/ProgramModel/Model/Expressions/BinaryExpression.cs) |
| Selected user conversion after evaluating operand, on a static slot. Test/representation-only casts have no conversion callee. Conditional casts are guarded. | [`CastExpression`](../../../../Source/Mist/ProgramModel/Model/Expressions/CastExpression.cs) |
| Source once, then selected clone on source or derived field/base copies on their projected sources in copy-plan order. Ordinary by-value copy is a primitive. | [`CloneExpression`](../../../../Source/Mist/ProgramModel/Model/Expressions/CloneExpression.cs) |
| Only selected operand path runs. Include the right branch on absence and any bound conversion along that branch. | [`CoalesceExpression`](../../../../Source/Mist/ProgramModel/Model/Expressions/CoalesceExpression.cs) |
| Capture holder and index once. Read/get target, evaluate RHS, selected operator, bound write-back conversion, then setter or ref store on the same place. A rejected write does not create a synthetic setter. | [`CompoundAssignmentExpression`](../../../../Source/Mist/ProgramModel/Model/Expressions/CompoundAssignmentExpression.cs) |
| Default/type-capture plan. Run chosen default initializer or constrained zero-argument construction on fresh storage, with base chain where applicable. Primitive default has no member. | [`DefaultExpression`](../../../../Source/Mist/ProgramModel/Model/Expressions/DefaultExpression.cs) |
| Already-read element placeholder. No second call. | [`ElementReadExpression`](../../../../Source/Mist/ProgramModel/Model/Expressions/ElementReadExpression.cs) |
| No executable local step. Retain children for diagnostic traversal. | [`ErrorExpression`](../../../../Source/Mist/ProgramModel/Model/Expressions/ErrorExpression.cs) |
| Applicable access selected on the explicit extension receiver, with extension closing. Read/write determined by use site. | [`ExtensionPropertyAccessExpression`](../../../../Source/Mist/ProgramModel/Model/Expressions/ExtensionPropertyAccessExpression.cs) |
| ∅ | [`FieldReferenceExpression`](../../../../Source/Mist/ProgramModel/Model/Expressions/FieldReferenceExpression.cs) |
| Combine the flag input with the saved target value using an intrinsic operation. The enclosing compound assignment owns the accessor calls. | [`FlagChangeExpression`](../../../../Source/Mist/ProgramModel/Model/Expressions/FlagChangeExpression.cs) |
| Read receiver and flags, then intrinsic test. | [`FlagReadExpression`](../../../../Source/Mist/ProgramModel/Model/Expressions/FlagReadExpression.cs) |
| ∅ | [`FlagsLiteralExpression`](../../../../Source/Mist/ProgramModel/Model/Expressions/FlagsLiteralExpression.cs) |
| Capture receiver/closing once. Target runs only when value is invoked. Possible wrapper body has its own call. | [`FunctionReferenceExpression`](../../../../Source/Mist/ProgramModel/Model/Expressions/FunctionReferenceExpression.cs) |
| Evaluate operand, then selected non-intrinsic conversion with its closing. Otherwise primitive conversion. | [`ImplicitConversionExpression`](../../../../Source/Mist/ProgramModel/Model/Expressions/ImplicitConversionExpression.cs) |
| Evaluate receiver and bound index/range endpoints once. Count if required for offset/length, selected index or slice accessor/method on receiver, fallback element copy loop if applicable. Use selected setter for writes or getter for returned location. Primitive array access has no member. | [`IndexExpression`](../../../../Source/Mist/ProgramModel/Model/Expressions/IndexExpression.cs) |
| Holes in source order, each selecting any formatting callback on its value. Concatenation/carrier helpers are primitives unless semantically visible. | [`InterpolatedStringExpression`](../../../../Source/Mist/ProgramModel/Model/Expressions/InterpolatedStringExpression.cs) |
| Evaluate callable or explicit/self receiver and inputs once in source order. If conditional, only enter on presence. Run bound method/slot or opaque function invoke. Inherited Drop delegates release separately. Task adaptation is a separate step. | [`InvocationExpression`](../../../../Source/Mist/ProgramModel/Model/Expressions/InvocationExpression.cs) |
| Evaluate scrutinee once, then run the selected pattern against that subject. | [`IsPatternExpression`](../../../../Source/Mist/ProgramModel/Model/Expressions/IsPatternExpression.cs) |
| Create callable and captures. Body runs separately on invocation. | [`LambdaExpression`](../../../../Source/Mist/ProgramModel/Model/Expressions/LambdaExpression.cs) |
| ∅ | [`LiteralExpression`](../../../../Source/Mist/ProgramModel/Model/Expressions/LiteralExpression.cs) |
| ∅ | [`LocalReferenceExpression`](../../../../Source/Mist/ProgramModel/Model/Expressions/LocalReferenceExpression.cs) |
| Evaluate qualifier when needed. Field/metadata/method name has no run. If a property, use selected getter/setter on qualifier, conditional on presence where applicable. | [`MemberAccessExpression`](../../../../Source/Mist/ProgramModel/Model/Expressions/MemberAccessExpression.cs) |
| ∅ | [`MethodGroupExpression`](../../../../Source/Mist/ProgramModel/Model/Expressions/MethodGroupExpression.cs) |
| ∅ | [`MethodReferenceExpression`](../../../../Source/Mist/ProgramModel/Model/Expressions/MethodReferenceExpression.cs) |
| ∅ | [`NamespaceReferenceExpression`](../../../../Source/Mist/ProgramModel/Model/Expressions/NamespaceReferenceExpression.cs) |
| Evaluate captures and arguments then run selected constructor/default plan on fresh receiver. Then initializer entries in source order, on that same receiver. | [`NewExpression`](../../../../Source/Mist/ProgramModel/Model/Expressions/NewExpression.cs) |
| Selected getter/setter on implicit self or static holder, as demanded by use. Direct backing/projected storage is a primitive. | [`PropertyReferenceExpression`](../../../../Source/Mist/ProgramModel/Model/Expressions/PropertyReferenceExpression.cs) |
| Evaluate endpoints. Representation construction is primitive. | [`RangeExpression`](../../../../Source/Mist/ProgramModel/Model/Expressions/RangeExpression.cs) |
| Regex value construction is a runtime operation. No bound source member. | [`RegexLiteralExpression`](../../../../Source/Mist/ProgramModel/Model/Expressions/RegexLiteralExpression.cs) |
| Capture target, read old value, evaluate replacement and write, using applicable get/set or returned address. Any lifetime release is separately scheduled. | [`ReplaceExpression`](../../../../Source/Mist/ProgramModel/Model/Expressions/ReplaceExpression.cs) |
| Evaluate payload and construct its selected result representation. | [`ResultConstructionExpression`](../../../../Source/Mist/ProgramModel/Model/Expressions/ResultConstructionExpression.cs) |
| Evaluate operand, then test its result tag. | [`ResultIdentityExpression`](../../../../Source/Mist/ProgramModel/Model/Expressions/ResultIdentityExpression.cs) |
| Evaluate operand, test tag, exit with failure or project success. Cleanup follows the chosen exit. | [`ResultPropagationExpression`](../../../../Source/Mist/ProgramModel/Model/Expressions/ResultPropagationExpression.cs) |
| Evaluate source once then project or enumerate according to the selected spread plan, at its argument/aggregate site. | [`SpreadExpression`](../../../../Source/Mist/ProgramModel/Model/Expressions/SpreadExpression.cs) |
| Evaluate source once. Take its projection/capture plan. | [`SpreadSourceExpression`](../../../../Source/Mist/ProgramModel/Model/Expressions/SpreadSourceExpression.cs) |
| Reference the earlier evaluation, without re-running its source. | [`SpreadSourceReadExpression`](../../../../Source/Mist/ProgramModel/Model/Expressions/SpreadSourceReadExpression.cs) |
| Evaluate captures and allocation size. Primitive stack allocation. | [`StackallocExpression`](../../../../Source/Mist/ProgramModel/Model/Expressions/StackallocExpression.cs) |
| Capture both places, read both values, then write exchanges with applicable accessors or through returned refs. | [`SwapExpression`](../../../../Source/Mist/ProgramModel/Model/Expressions/SwapExpression.cs) |
| Scrutinee once, then arm pattern, guard and chosen result. Shared observations have stable path identity and are read at first demand. | [`SwitchExpression`](../../../../Source/Mist/ProgramModel/Model/Expressions/SwitchExpression.cs) |
| ∅ | [`ThisExpression`](../../../../Source/Mist/ProgramModel/Model/Expressions/ThisExpression.cs) |
| Evaluate elements left to right. Make tuple/carrier without a user-selected constructor. | [`TupleLiteralExpression`](../../../../Source/Mist/ProgramModel/Model/Expressions/TupleLiteralExpression.cs) |
| ∅ | [`TypeLiteralExpression`](../../../../Source/Mist/ProgramModel/Model/Expressions/TypeLiteralExpression.cs) |
| ∅ | [`TypeReferenceExpression`](../../../../Source/Mist/ProgramModel/Model/Expressions/TypeReferenceExpression.cs) |
| Evaluate operand then invoke selected non-intrinsic operator or use intrinsic step. For update, retain the read/operator/write sequence on the original place. | [`UnaryExpression`](../../../../Source/Mist/ProgramModel/Model/Expressions/UnaryExpression.cs) |
| ∅ | [`UnboundContextualExpression`](../../../../Source/Mist/ProgramModel/Model/Expressions/UnboundContextualExpression.cs) |
| ∅ | [`UnboundLambdaExpression`](../../../../Source/Mist/ProgramModel/Model/Expressions/UnboundLambdaExpression.cs) |
| ∅ | [`UnresolvedExpression`](../../../../Source/Mist/ProgramModel/Model/Expressions/UnresolvedExpression.cs) |
| ∅ | [`VoidLiteralExpression`](../../../../Source/Mist/ProgramModel/Model/Expressions/VoidLiteralExpression.cs) |

### Statements

| Local execution | Model kind |
|---|---|
| Run children in order with exit schedule on each edge, including releases where planned. | [`Block`](../../../../Source/Mist/ProgramModel/Model/Statements/Block.cs) |
| Run release steps crossed on loop exit. | [`BreakStatement`](../../../../Source/Mist/ProgramModel/Model/Statements/BreakStatement.cs) |
| Evaluate expression, then perform any scheduled discard/cleanup. | [`ExpressionStatement`](../../../../Source/Mist/ProgramModel/Model/Statements/ExpressionStatement.cs) |
| Collection once. GetEnumerator on collection, repeated MoveNext then Current on the resulting enumerator (only successful iterations), element conversion/pattern and body, then Dispose or drop on exit if selected. Intrinsic array/span iterations have a different primitive plan. | [`ForEachStatement`](../../../../Source/Mist/ProgramModel/Model/Statements/ForEachStatement.cs) |
| Initializer, then condition, body, iterator per iteration while the condition holds. | [`ForStatement`](../../../../Source/Mist/ProgramModel/Model/Statements/ForStatement.cs) |
| Condition then selected branch. | [`IfStatement`](../../../../Source/Mist/ProgramModel/Model/Statements/IfStatement.cs) |
| Evaluate initializer or capture ref place. Release belongs to its lifetime. | [`LocalDeclarationStatement`](../../../../Source/Mist/ProgramModel/Model/Statements/LocalDeclarationStatement.cs) |
| Declare callable. No body run at the declaration. | [`LocalFunctionStatement`](../../../../Source/Mist/ProgramModel/Model/Statements/LocalFunctionStatement.cs) |
| Evaluate source as address (possibly a ref getter/call), then change reference binding. | [`RefRebindStatement`](../../../../Source/Mist/ProgramModel/Model/Statements/RefRebindStatement.cs) |
| Evaluate value or address, then take scheduled exit/cleanup steps. | [`ReturnStatement`](../../../../Source/Mist/ProgramModel/Model/Statements/ReturnStatement.cs) |
| Evaluate source once, project tuple fields, run bound element conversions as needed. No bound Deconstruct member on modeled positional tuples. | [`TupleDeconstructionStatement`](../../../../Source/Mist/ProgramModel/Model/Statements/TupleDeconstructionStatement.cs) |
| No executable step. | [`UnsupportedStatement`](../../../../Source/Mist/ProgramModel/Model/Statements/UnsupportedStatement.cs) |
| Repeat condition then body while admitted. | [`WhileStatement`](../../../../Source/Mist/ProgramModel/Model/Statements/WhileStatement.cs) |
| Evaluate and install value, run body, then restore context and release as planned. | [`WithBlockStatement`](../../../../Source/Mist/ProgramModel/Model/Statements/WithBlockStatement.cs) |

### Patterns

| Local execution | Model kind |
|---|---|
| Bind/move when present. Bare discard performs no read by itself. | [`CatchAllPattern`](../../../../Source/Mist/ProgramModel/Model/Patterns/CatchAllPattern.cs) |
| Evaluate bound if runtime, then compare subject and bound. Intrinsic comparisons have no selected member. | [`ComparisonPattern`](../../../../Source/Mist/ProgramModel/Model/Patterns/ComparisonPattern.cs) |
| Try operands left to right, sharing the narrowed subject. Stop at first failure. | [`ConjunctionPattern`](../../../../Source/Mist/ProgramModel/Model/Patterns/ConjunctionPattern.cs) |
| Try alternatives in order as needed. Stop at first success. | [`DisjunctionPattern`](../../../../Source/Mist/ProgramModel/Model/Patterns/DisjunctionPattern.cs) |
| Read count once where length is required, then required indexed reads/slice calls on subject, following guards and order. Bare rest reads neither count nor element. An all-discard fixed shape still needs its length check. | [`ListPattern`](../../../../Source/Mist/ProgramModel/Model/Patterns/ListPattern.cs) |
| Run child against same subject and invert its result. | [`NegatedPattern`](../../../../Source/Mist/ProgramModel/Model/Patterns/NegatedPattern.cs) |
| Type/presence test first, then demanded reads on resulting subject and recursive matches on projections. Stop on failure. An unbound discard needs no getter. | [`PropertyPattern`](../../../../Source/Mist/ProgramModel/Model/Patterns/PropertyPattern.cs) |
| Regex match runtime operation on subject. No bound user member. | [`RegexPattern`](../../../../Source/Mist/ProgramModel/Model/Patterns/RegexPattern.cs) |
| Project elements (including narrowed pack or correlated constituents) in order, matching demanded children. The model supplies structural projections. | [`TuplePattern`](../../../../Source/Mist/ProgramModel/Model/Patterns/TuplePattern.cs) |
| Evaluate required captures/test, narrow, then run refinement on the narrowed subject. No user conversion merely for testing a type. | [`TypeTestPattern`](../../../../Source/Mist/ProgramModel/Model/Patterns/TypeTestPattern.cs) |

### Associated sites

| Local execution | Model kind |
|---|---|
| Evaluate delegation inputs, then selected this/base constructor on construction receiver, including implicit base plans. Run instance initialization only at its owning constructor entry. | `Constructor chain` |
| Evaluate effectful empty operand at its source position. No destination member implied. | `EmptySpread` |
| Evaluate input then call selected formatter/foreign callback if any. | `InterpolatedStringHole` |
| ∅ | `InterpolatedStringText` |
| If demanded, perform selected index/slice on subject and match value read. Prefix uses offset, suffix relative to saved count. | `ListPatternElement` |
| Evaluate entry value and execute selected setter/Add on constructed receiver, or write storage directly. | `ObjectInitializerAssignment` |
| If tests or binds, read selected getter on parent projection, then recurse. Field/tuple projection is primitive. | `PropertySubpattern` |
| Run pattern, then guard on match, then result on guard success. | `SwitchArm` |

## Decisions on differences

### Different questions on purpose

| ID | Decision |
|---|---|
| C1 | `AppliedOperator.Of` retains intrinsic metadata for purity, context and operand transfer. `Dispatch` filters it for source calls. |
| C2 | `CallTarget.Callable` includes group formation for confinement and context. The deferred run records its target. Invocation and function-value flow determine activation. |
| C3 | Receiver and readonly rules follow the holder they can name. Boxing follows possible ref-struct dispatch. A separate value produced by a getter can have a different holder. |
| C4 | `IterationCalls` separates the collection from its enumerator. `LoopEnumerators` filters writes confined to an isolated enumerator. An intrinsic array has no bound enumerator. |
| C5 | `CopyCalls` separates explicit, derived, inherited and owned-field clones. Ownership supplies copy disposition and flow supplies whether a copy runs. Field preservation retains its conservative barriers. |
| C6 | `AccessorSlot` preserves owner and direction. A returned location can be stored through without a setter. Auto storage still has an identity, even where handling needs no setter body. |
| C7 | `PatternCalls.Of` lists slots once. `MemberOf` identifies each repeated use. `Counted` restricts the list to counted access, while `CountedReads.Declared` includes skipped names for access checks. UT and flow retain one site per demanded element. |
| C8 | `InitializationCalls` supplies triggers. The current scope and prior initialization govern entry. `ReleaseCalls` supplies release targets for a lifetime or a conservative ownership query. |
| C9 | RW excludes deferred bodies and abstract dispatch and follows registered task drops. OW includes async starts and both ordinary accessor halves. LW propagates closed waits through the member and function graph. |
| C14 | IR can associate tuple-literal parts through wrappers. VW follows the original receiver. RS recovers projected subjects where possible. The nested getter probe leaves the caller's field unchanged. |

### Corrections

| ID | Decision and authority |
|---|---|
| C10 | Only a subpattern that tests or binds needs a property getter. PJ, CC, PI and RS use `PatternCalls.GetterOf`. See [pattern matching 8–9](../../../../specs/pattern-matching/requirements.md#L138) and [purity 6](../../../../specs/purity/requirements.md#L169). |
| C11 | A lone bare rest skips length. A fixed position requires length even when discarded. Only a demanded position or slice runs its accessor. `NeedsLength`, `CountOf` and `TestsOrBinds` express [pattern matching 8–9](../../../../specs/pattern-matching/requirements.md#L138). |
| C12 | The [flow tests and paths](../../../../Source/Mist/ProgramAnalysis/Flow/FlowPatterns.cs) omit a discarded projection. LP fills a shared observation on its first demanded arm after earlier guards. The starting standard emitter already met [switch expressions 8.5–6](../../../../specs/switch-expressions/requirements.md#L138). |
| C13 | [WaitEdges](../../../../Source/Mist/ProgramAnalysis/Flow/FlowWaitEdges.cs) projects the same local runs for RW and OW, including construction, operations, conversion, extensions, Add, counted access, demanded pattern reads and callbacks. Both follow constructor chains. Waiting invalidates the receiver or captured proof according to [automatic waiting](../../../../specs/structured-concurrency/requirements.md#L87) and [flow-sensitive refinement](../../../../specs/flow-sensitive-refinement-inference/requirements.md#L196). |

### Unreachable as a runtime call

| ID | Difference and reason |
|---|---|
| C15 | **Operator metadata for a primitive.** A body for an intrinsic operator cannot be entered as a user-selected overload. A program can exercise the operation, while no program can observe entering that metadata record as a member. |
| C16 | **Arbitrary object deconstruction through a tuple pattern.** The current model represents structural tuple element projection and bound element conversions. Neither `TuplePattern` nor `TupleDeconstructionStatement` stores a selected arbitrary `Deconstruct` member. A method with that name can be called explicitly, but the pattern has no such dispatch route. See [tuple pattern binding](../../../../specs/tuple-pattern-matching/requirements.md#L45). |
| C17 | **Rejected or unresolved selections.** Error expressions, failed initializer/pattern members and unbound contextual placeholders can survive for diagnostic traversal. The gate before emission prevents their failed local edges from running. A diagnostic may still have a false positive on an independently valid child. See [the analysis contract](../../../../Source/Mist/ProgramAnalysis/AGENTS.md). |
| C18 | **Tuple-literal setter as the source target of an assignment.** RW can follow a getter in a tuple target while FE tests only a scalar setter at the assignment root. Deconstruction helpers accept tuple shapes in the model, but the current position checker rejects this source expression as a tuple literal. `CallTupleSetter` shows the independent `MIST0210` together with the spurious wait diagnostic. A successful runtime observation of the tuple setter route cannot be obtained from it. Tuple deconstruction declarations have their own supported projection path. |

## Standard-pipeline probes

Each directory contains a Mist project. The command was `taskpolicy -a dotnet Source/Mist.CLI/bin/Debug/net10.0/osx-arm64/mist.dll run <directory> --quiet`. The compiler was built with .NET SDK 10.0.113. Output values below are in line order.

The four receiver probes share a small CLR fixture because the check is specifically for a CLR `this ref` extension receiver. Build the fixture with .NET 10's C# compiler before running any of those projects. Set `mist_dotnet_root`, `mist_sdk_version` and `mist_ref_version` to the installation root, SDK version, and installed .NET 10 reference pack version respectively.

```sh
probe_dir=spikes/backend/staged/facts/programs/CallWaitingPattern
mkdir -p "$probe_dir/Interop/bin"
taskpolicy -a "$mist_dotnet_root/dotnet" \
  "$mist_dotnet_root/sdk/$mist_sdk_version/Roslyn/bincore/csc.dll" \
  -nologo -target:library -out:"$probe_dir/Interop/bin/WaitReceiver.dll" \
  -reference:"$mist_dotnet_root/packs/Microsoft.NETCore.App.Ref/$mist_ref_version/ref/net10.0/System.Runtime.dll" \
  "$probe_dir/Receiver.cs"
```

The first number is the exit status. Success lists stdout lines with empty
stderr. A refusal lists diagnostic codes and line,column on stderr with
empty stdout. Same means identical status and bytes on both streams.

| ID | Project | Before | After |
|---|---|---|---|
| C10 | [CallDiscardedProperty](programs/CallDiscardedProperty) | 0, `True`, `getter`, `True` | Same |
| C10 | [CallDiscardedPropertyPure](programs/CallDiscardedPropertyPure) | 1, `MIST0139` at 19,23 | 0, `True` |
| C11 | [CallDiscardedIndex](programs/CallDiscardedIndex) | 0, `True`, `length`, `True`, `length`, `index`, `True` | Same |
| C11 | [CallDiscardedIndexPure](programs/CallDiscardedIndexPure) | 1, `MIST0139` at 21,21 | 0, `True` |
| C12 | [CallSwitchObservation](programs/CallSwitchObservation) | 0, `guard`, `getter`, `30` | Same |
| C13 | [CallWaitingPatternControl](programs/CallWaitingPatternControl) | 1, `MIST0209` at 22,22 | Same |
| C13 | [CallWaitingPattern](programs/CallWaitingPattern) | 0, `wait`, `7` | 1, `MIST0209` at 22,22 |
| C13 | [CallWaitingExtension](programs/CallWaitingExtension) | 0, `wait`, `7` | 1, `MIST0209` at 24,22 |
| C13 | [CallWaitingConstructorControl](programs/CallWaitingConstructorControl) | 1, `MIST0277` at 28,31 | Same |
| C13 | [CallWaitingConstructor](programs/CallWaitingConstructor) | 0, `7` | 1, `MIST0277` at 28,31 |
| C14 | [CallNestedProperty](programs/CallNestedProperty) | 0, `True`, `0` | Same |
| C18 | [CallTupleSetter](programs/CallTupleSetter) | 1, `MIST0210` at 24,9 and `MIST0209` at 33,22 | Same |
