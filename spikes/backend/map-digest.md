# Backend map digest (2026-12-26)

Context for the spikes on the `spike/backend-*` branches. It summarises a read-only mapping of `Source/Mist/Backends` at commit `040dea3ea` (74 commits behind this branch's base). **Everything here came from reading code. Nothing was compiled or run**, so every predicted wrong output is a lead, not a confirmed defect. This folder is exploration material and is never merged to main.

## Lines by family and by dependence on the output language

Each of 696 backend files was classified by one reader (no second reader): `none` = the logic follows from Mist's rules alone; `repr` = chooses how a Mist construct is represented in C#/.NET; `workaround` = exists only because C# rejects or mishandles a shape; `spelling` = writes C# text. `pos` counts branches that depend on where an expression sits (argument, receiver, awaited operand, switch arm) and not on what it is.

| Family | Lines | none | repr | workaround | spelling | pos | diagnostics |
|---|---|---|---|---|---|---|---|
| Generics / hidden runtime values | 27564 | 2813 | 13197 | 8225 | 3329 | 153 | 30 |
| Other emitter core | 18004 | 2534 | 7798 | 4296 | 3376 | 86 | 33 |
| Generics / per-instantiation copies | 17428 | 1105 | 6868 | 7753 | 1703 | 86 | 9 |
| Ownership / leases | 16035 | 4091 | 4847 | 4771 | 2326 | 195 | 7 |
| .NET interop and projection | 8443 | 481 | 6547 | 945 | 471 | 2 | 11 |
| Construction state | 8233 | 1599 | 3617 | 1725 | 1292 | 51 | 1 |
| Union carriers and optionals | 7242 | 947 | 3026 | 2144 | 1125 | 49 | 6 |
| Async | 6039 | 1281 | 2138 | 2069 | 551 | 50 | 11 |
| Switches and patterns | 5734 | 854 | 1277 | 2616 | 988 | 90 | 11 |
| Hoisting and evaluation order | 4919 | 1441 | 1282 | 1775 | 422 | 74 | 4 |
| Packed, enums, flags | 3626 | 658 | 1361 | 760 | 847 | 5 | 0 |
| C# names | 2970 | 69 | 833 | 1482 | 586 | 21 | 3 |

Files that restructure evaluation while printing (introduce temporaries, hoist statements, wrap, reorder, insert cleanup) hold about 63,400 of 126,237 lines.

## Causes of the 1,623 backend commits since 2026-12-11

| Cause | Commits |
|---|---|
| GENERIC_REP | 466 |
| CSHARP_RULE | 155 |
| COPY | 132 |
| RELEASE | 110 |
| ASYNC | 109 |
| UNION_REP | 104 |
| NAME | 102 |
| STRUCT_REP | 98 |
| OTHER | 95 |
| INIT | 63 |
| CLR | 61 |
| EVAL_ORDER | 57 |
| MATCH | 41 |
| PACKED | 30 |

Kinds: {'fix': 1423, 'refuse': 57, 'refactor': 31, 'other': 79, 'feature': 33}. 790 of 1623 are about a construct in one particular syntactic position.

## The backend's thread-static fields

301 classified. By kind: {'context': 97, 'used': 51, 'channel': 47, 'guard': 8, 'plan': 84, 'counter': 2, 'other': 7, 'memo': 5}. By lifetime: {'type': 15, 'member': 74, 'expression': 42, 'statement': 11, 'call': 18, 'program': 141}. `plan` = whole-program table computed up front; `context` = where printing currently is; `channel` = carries something between an inner expression and an enclosing statement; `used` = records use so support code is emitted later.

## Focused readings

### d_print

Body printing goes straight from the bound program tree to text. Expression routines append to a CSharpWriter and return nothing, a bool meaning "I handled it", or a string. In the main path only pattern printing returns "text plus extra tests" as data. The writer has no notion of "insert before the current statement".

An inner expression that needs something outside itself therefore uses side channels. The main one is a pre-pass (UnitHoisting) that plans statements and stores replacement text by tree node. A second node-to-text table (boundParts) does the same job separately. Around them sit about 20 more: capture tables, lent-value tables, restore-after-call lists, owed-release lists, wrappers written around already printed text, and generated private methods.

Position facts mostly travel in [ThreadStatic] fields: 298 in the backend, 75 of them in BodyEmitter. "This body cannot await" alone is read on about 81 lines in 36 files.

Evaluation order has no single owner. Two operand walks with their own rules (UnitHoisting's planner and CaptureSequence) coexist with roughly 14 other places that introduce temporaries. Several write the same binding twice, once as statements and once as a nested `switch { var x => ... }`.

Printing is also not repeatable: some first prints consume or change state. I found no proven wrong output; nothing was executed. The structural risk is that a new expression kind or context must be made known to several tables and walks, and the operand table's default is a silent "no operands".

The largest routine, EmitDirectValue, is 837 lines with about 110 cases.

Heaviest claims:

- (w5) Printing routines append C# text directly and mostly return void, a handled flag or a string, so they have no common way to return what must run before, after or around an expression. — evidence: Source/Mist/Backends/CSharpTranspiler/Emitter/CSharpWriter.cs:26; Source/Mist/Backends/CSharpTranspiler/Emitter/CSharpWriter.cs:48; Source/Mist/Backends/CSharpTranspiler/Emitter/BodyEmitter.cs:1000 — second reader: **confirmed**. The writer only appends text. My count: about 447 BodyEmitter methods take a writer; 288 return void, 101 bool. Caveats: RenderPattern is not the only routine returning extra data (OutsideBody returns captures, FromKey returns values), and UnitHoisting.Hoisting holds structured steps, but a pre-pass over the tree fills it, not the printers.
- (w5) Position and context reach nested routines mainly through [ThreadStatic] fields: 298 in the backend and 75 in BodyEmitter alone. — evidence: Source/Mist/Backends/CSharpTranspiler/Emitter/BodyEmitter.Lambdas.cs:20; Source/Mist/Backends/CSharpTranspiler/Emitter/BodyEmitter.cs:48; Source/Mist/Backends/CSharpTranspiler/Emitter/BodyEmitter.OwedReleases.cs:26 — second reader: **confirmed**. Recounted: 298 attributes in 162 files, 75 in BodyEmitter (72 plain, 3 field-targeted). BodyEmitter's fields include real position and context facts. Caveat: 298 is not all position or context; it also counts whole-program scopes, used flags and a temporary counter. Precedence and some flags are ordinary parameters.
- (w5) Two independent tables map a tree node to the text to print instead of it, and callers must know to check both. — evidence: Source/Mist/Backends/CSharpTranspiler/Emitter/UnitHoisting.cs:31; Source/Mist/Backends/CSharpTranspiler/Emitter/UnitHoisting.cs:39; Source/Mist/Backends/CSharpTranspiler/Emitter/BodyEmitter.CompoundAssignment.cs:17 — second reader: **confirmed**. Both tables exist, are filled and restored separately, and several planners test both by hand. Caveat: ordinary printing through EmitExpression reaches both automatically (boundParts first, substitutions in EmitUnmarked), so only code that plans, or prints around that path, must remember both.
- (w5) Evaluation order and temporaries are decided by two separate operand walks plus roughly 14 other sites. — evidence: Source/Mist/Backends/CSharpTranspiler/Emitter/UnitHoisting.cs:319; Source/Mist/Backends/CSharpTranspiler/Emitter/UnitHoisting.cs:454; Source/Mist/Backends/CSharpTranspiler/Emitter/UnitHoisting.cs:871 — second reader: **partly**. The two separate walks hold: UnitHoisting's planner and CaptureSequence's Lead, each with its own Reading enum. Call bindings, restoring calls and conditional lowering also create temporaries. I did not verify the figure of about 14. The sites are not all independent: Lead skips planner substitutions, and ConditionalLowering is the planner's documented fallback.
- (w4) The hoisting planner uses its own table of each expression's operands, which must agree with what the printer writes, and an unlisted expression kind silently has none. — evidence: Source/Mist/Backends/CSharpTranspiler/Emitter/UnitHoisting.Operands.cs:16; Source/Mist/Backends/CSharpTranspiler/Emitter/UnitHoisting.Operands.cs:54; Source/Mist/Backends/CSharpTranspiler/Emitter/UnitHoisting.Operands.cs:73 — not second-read.
- (w4) The same binding decision is often written by two code paths, one producing statements and one producing an inline expression. — evidence: Source/Mist/Backends/CSharpTranspiler/Emitter/BodyEmitter.BoundCalls.cs:255; Source/Mist/Backends/CSharpTranspiler/Emitter/BodyEmitter.BoundCalls.cs:334; Source/Mist/Backends/CSharpTranspiler/Emitter/BodyEmitter.CaptureLocals.cs:443 — not second-read.
- (w4) An expression passes about eight layers before the type switch, each consulting different ambient state and some restarting the chain. — evidence: Source/Mist/Backends/CSharpTranspiler/Emitter/BodyEmitter.cs:1000; Source/Mist/Backends/CSharpTranspiler/Emitter/BodyEmitter.cs:1054; Source/Mist/Backends/CSharpTranspiler/Emitter/BodyEmitter.cs:1099 — not second-read.
- (w4) Printing the same node twice can give different text or lose state, because several routines consume or change side tables while printing. — evidence: Source/Mist/Backends/CSharpTranspiler/Emitter/BodyEmitter.CaptureLocals.cs:265; Source/Mist/Backends/CSharpTranspiler/Emitter/BodyEmitter.CaptureLocals.cs:300; Source/Mist/Backends/CSharpTranspiler/Emitter/BodyEmitter.CaptureLocals.cs:402 — not second-read.

### d_order

Transpile (CSharpEmitterV2.cs:109-281) opens 48 `using` scopes, nearly all wrapping thread-static fields, and runs 28 reset statements before writing text. Line position is the only ordering. A scope read before it is entered answers "no" or empty, so a wrong order is silent. A text count of the file's history gives about 7 scopes on 1 November, 25 on 20 December, 43 on 24 December and 48 now.

The generics scopes (SlotRoutes, SlotBases, UnionSpecialization, SlotSensitivity, ClosingWitnesses) read each other in cycles. The code copes by re-entering SlotBases three times, re-planning union specialization several times, and running loops inside loops. Some answers are computed once and kept after their inputs change: CopyReach keeps the first monomorph list, and the widening loop refreshes only two scopes.

TypeNameEmitter.Emit is itself used as a comparison key by early passes, although its answer depends on scopes opened much later.

Emission interns types, and discarded plans leave theirs behind. Interning order reaches the output in at least one path, as code comments say. SharedBases temporarily adds classes to the user's program tree and rewrites base types.

Stage 5 passes one result object explicitly, SlotRefinements. Control-flow graphs, ownership results and clone facts are reached through the static FlowGraphs.Shared.

This was reading only. No ordering problem below was confirmed with a compiled program; findings say where an effect is possible, not proven.

Heaviest claims:

- (w5) Transpile is 48 nested scopes plus 28 reset statements whose only ordering is line position, and reading a scope before it is entered silently answers no or empty. — evidence: Source/Mist/Backends/CSharpTranspiler/Emitter/CSharpEmitterV2.cs:111; Source/Mist/Backends/CSharpTranspiler/Emitter/CSharpEmitterV2.cs:125-154; Source/Mist/Backends/CSharpTranspiler/Emitter/CSharpEmitterV2.cs:155-230 — second reader: **partly**. The counts hold (48 using declarations, 28 resets), and many accessors silently answer no or empty. Overstated: some accessors dereference or throw when not entered (CopyReach, HiddenSlotRelays). Some order is enforced by passed values (closures, monomorphs, unions), and some dependencies are handled by reruns rather than position.
- (w5) The main generics scopes read each other in cycles, so no single pass order satisfies them all. — evidence: Source/Mist/Backends/CSharpTranspiler/Lowering/SlotBases.Discovery.cs:272; Source/Mist/Backends/CSharpTranspiler/Lowering/SlotBases.Discovery.cs:281; Source/Mist/Backends/CSharpTranspiler/Lowering/UnionSpecialization.cs:1087-1091 — second reader: **partly**. Real cycles: SlotBases with UnionSpecialization, and SlotRoutes with UnionSpecialization; both are handled by repeat-until-stable loops. The ClosingWitnesses cycles are not shown: SlotSensitivity's discovery does not read ClosingWitnesses; the cited line applies only within a key scope, and other reads are emission helpers. SlotRoutes.Carried is an accessor, not input to route discovery.
- (w5) The order types are interned in can reach the emitted text, and both Stage 5 and the emitter intern types. — evidence: Source/Mist/Backends/CSharpTranspiler/Lowering/InternedMentions.cs:7-9; Source/Mist/ProgramAnalysis/Flow/Replayed.cs:6-9; Source/Mist/Backends/CSharpTranspiler/Emitter/PackedCodecEmitter.Registry.cs:22-23 — second reader: **confirmed**. Instances are admitted by walking interned types in order and appended to lists the emitter iterates. Packed codec names use an index into a list built from the same sequence. Analyzers and backend planning both call GetOrCreate methods. Some outputs are sorted. I ran nothing, so an actual text change from Stage 5 order is untested.
- (w4) Early passes use TypeNameEmitter.Emit as a grouping or identity key, although the name it returns depends on scopes opened many lines later. — evidence: Source/Mist/Backends/CSharpTranspiler/Emitter/AbstractClosingEmitter.cs:154; Source/Mist/Backends/CSharpTranspiler/Emitter/ClosingProperties.cs:97; Source/Mist/Backends/CSharpTranspiler/Lowering/StampInstantiations.cs:70 — not second-read.
- (w4) CopyReach keeps the first monomorph list even though monomorphs can be discovered again 44 lines later. — evidence: Source/Mist/Backends/CSharpTranspiler/Emitter/CSharpEmitterV2.cs:171; Source/Mist/Backends/CSharpTranspiler/Emitter/CSharpEmitterV2.cs:176; Source/Mist/Backends/CSharpTranspiler/Emitter/CSharpEmitterV2.cs:220 — not second-read.
- (w4) The third SlotBases.Enter, at line 193, changes SlotRoutes after union specialization, witnesses and stamping were already computed from it. — evidence: Source/Mist/Backends/CSharpTranspiler/Emitter/CSharpEmitterV2.cs:193; Source/Mist/Backends/CSharpTranspiler/Lowering/SlotBases.cs:82-86; Source/Mist/Backends/CSharpTranspiler/Lowering/SlotRoutes.cs:202-213 — not second-read.
- (w4) When union specialization widens the slot routes, only SlotRoutes and ClosingProperties are refreshed; other scopes computed from the narrower routes keep their old answers. — evidence: Source/Mist/Backends/CSharpTranspiler/Emitter/CSharpEmitterV2.GenericSupport.cs:16-28; Source/Mist/Backends/CSharpTranspiler/Lowering/SlotRoutes.cs:52-62; Source/Mist/Backends/CSharpTranspiler/Emitter/CSharpEmitterV2.cs:166 — not second-read.
- (w4) Union specialization is planned several times per compile, and each plan nests several loops that run until nothing changes. — evidence: Source/Mist/Backends/CSharpTranspiler/Lowering/SlotBases.Discovery.cs:265-290; Source/Mist/Backends/CSharpTranspiler/Emitter/CSharpEmitterV2.GenericSupport.cs:20-25; Source/Mist/Backends/CSharpTranspiler/Emitter/CSharpEmitterV2.GenericSupport.cs:30-44 — not second-read.
- (w4) Union specialization plans that are thrown away leave the types they interned in the shared interner, where later passes read them as types the program holds. — evidence: Source/Mist/Backends/CSharpTranspiler/Lowering/UnionSpecialization.cs:993; Source/Mist/Backends/CSharpTranspiler/Lowering/UnionSpecialization.cs:1012; Source/Mist/Backends/CSharpTranspiler/Lowering/UnionSpecialization.cs:1039 — not second-read.
- (w4) Emission temporarily changes the bound program tree: SharedBases adds a generated class to a compilation unit and rewrites BaseType on user classes. — evidence: Source/Mist/Backends/CSharpTranspiler/Lowering/SharedBases.cs:12-16; Source/Mist/Backends/CSharpTranspiler/Lowering/SharedBases.cs:52-62; Source/Mist/Backends/CSharpTranspiler/Lowering/SharedBases.cs:65-97 — not second-read.
- (w4) Stage 5 hands the emitter one result object, SlotRefinements; the other analysis results the emitter uses are looked up through statics, mainly FlowGraphs.Shared. — evidence: Source/Mist/Driver/StandardPipeline.cs:72; Source/Mist/Driver/StandardPipeline.cs:85; Source/Mist/Driver/StandardPipeline.cs:134-146 — not second-read.

### d_model

The bound tree has 81 concrete kinds: 57 expressions, 14 statements and 10 patterns. It is a typed copy of the source with overloads, user conversions and most ownership clones resolved. It is not a lowered form. The emitter receives compound assignment, coalescing, `?.`, interpolation, spreads, foreach, with blocks, exchanges, result propagation and nested patterns as written.

The tree has no temporaries, no operand order, no place-versus-value distinction, no release points, no borrow extents and no suspension points. Most are worked out twice: ProgramAnalysis builds a flow graph, a Place type and a lifetime plan, and the backend builds its own hoisting planner, reading modes and location kinds over the same tree. 325 of 696 backend files import ProgramAnalysis, and 130 call BodyWalker directly.

Facts are partly recorded:
- User-defined conversions are nodes. Lossless ones, including union entry and optional lifting, are not.
- Clones are nodes at seven binder call sites. The backend skips some of those nodes and adds other copies as text.
- An implicit task drop is a node. A call that suspends because the backend made its callee async is not marked.

Stage 5 formally hands Stage 6 one object, SlotRefinements. The rest is recomputed or reached through a thread-static cache, FlowGraphs.Shared.

The binder fills seven registries on ProgramModel while resolving types and binding bodies. The backend reads four, and no backend code was found writing to any. One backend pass does temporarily change ClassType.BaseType on the shared model.

File counts are whole-word text matches at 040dea3ea, comments included.

Heaviest claims:

- (w5) The emitter's input is the source-shaped bound tree; no lowered form exists between Stage 4/5 and C# text. — evidence: Source/Mist/Driver/StandardPipeline.cs:141-148; Source/Mist/Backends/CSharpTranspiler/Emitter/BodyEmitter.cs:582-598; Source/Mist/Backends/CSharpTranspiler/Emitter/BodyEmitter.cs:2555-2560 — second reader: **confirmed**. Emit receives the same program model Stage 5 analyzed plus refinements, and printing walks its nodes directly. I found no whole-body rewritten tree. Caveats: the tree is bound, with explicit conversions and captures rather than raw syntax, and the backend builds local fragments such as a synthetic Block and hoisting step lists.
- (w5) The model has no notion of a place; whether an expression is storage or a value is derived separately by several classes in Stage 5 and the backend. — evidence: Source/Mist/ProgramModel/Model/Expressions/Expression.cs:10-18; Source/Mist/ProgramModel/Model/Expressions/PropertyReferenceExpression.cs:12-15; Source/Mist/ProgramAnalysis/StorageLocations.cs:17-50 — second reader: **confirmed**. Expression carries only Node and Type, and separate classifiers exist in Stage 5 and the backend. Caveats: they answer related but different questions (assignability, ownership path, what a read depends on, C# location kind), StoredLocations spells union payload storage rather than classifying expressions, and the backend sometimes reuses Stage 5's StorageLocations.
- (w5) Operand evaluation order is not on the model, and it is written down independently in the flow graph builder and the emitter's hoisting planner. — evidence: Source/Mist/Backends/CSharpTranspiler/Emitter/UnitHoisting.Operands.cs:16-75; Source/Mist/ProgramAnalysis/Flow/FlowGraphBuilder.Exchange.cs:9-21; Source/Mist/ProgramAnalysis/Flow/FlowGraphBuilder.Conditional.cs:135-171 — second reader: **confirmed**. UnitHoisting.Operands and FlowGraphBuilder encode order separately; I found no shared order table. Caveat: the flow builder's default case takes order from BodyWalker's child table, so BodyWalker supplies order for unlisted kinds; its replace entry differs from evaluation order. The emitter's CaptureSequence.Lead is another copy of the order. I compared only some kinds.
- (w5) The model says nothing about temporaries, so the emitter plans them per statement and passes them to the renderer through thread-static tables keyed by Expression. — evidence: Source/Mist/Backends/CSharpTranspiler/Emitter/UnitHoisting.cs:17-31; Source/Mist/Backends/CSharpTranspiler/Emitter/UnitHoisting.cs:39-54; Source/Mist/Backends/CSharpTranspiler/Emitter/UnitHoisting.cs:124-140 — not second-read.
- (w5) Where a value is released is not on the tree; the backend asks a ProgramAnalysis lifetime plan again, body by body, during emission. — evidence: Source/Mist/ProgramAnalysis/Flow/LifetimePlan.cs:27-55; Source/Mist/Backends/CSharpTranspiler/Lowering/LifetimeLowering.cs:116-129; Source/Mist/Backends/CSharpTranspiler/Lowering/LifetimeLowering.cs:21-55 — not second-read.
- (w5) Stage 5 formally hands the backend only SlotRefinements; other facts are reached through the thread-static FlowGraphs.Shared or recomputed from ProgramAnalysis code. — evidence: Source/Mist/Driver/StandardPipeline.cs:134-148; Source/Mist/ProgramAnalysis/SlotRefinements.cs:12-29; Source/Mist/ProgramAnalysis/Flow/FlowGraphs.cs:14-33 — not second-read.
- (w4) Implicit conversions are only partly nodes: declared operators and Result construction are, while lossless steps such as union entry and optional lifting stay implicit in the type difference. — evidence: Source/Mist/ProgramModel/Construction/Binding/ImplicitConversions.cs:25-45; Source/Mist/ProgramModel/Model/Expressions/ImplicitConversionExpression.cs:8-34; Source/Mist/ProgramModel/Model/Expressions/ResultConstructionExpression.cs:8-16 — not second-read.
- (w4) Clones are nodes at seven binder call sites, but the backend skips some of them and adds further copies of its own, so the tree is not the full record of copying. — evidence: Source/Mist/ProgramModel/Construction/Binding/OwnedProvenance.cs:21-41; Source/Mist/ProgramModel/Construction/Binding/StatementBinder.cs:336; Source/Mist/ProgramModel/Construction/Binding/BodyBinder.cs:102 — not second-read.
- (w4) Suspension is half recorded: an awaited or implicitly dropped task is a Drop invocation, but calls that suspend because the backend promoted the callee to async are found by scanning. — evidence: Source/Mist/ProgramModel/Construction/Binding/Expressions/PostfixBinder.cs:348-403; Source/Mist/ProgramModel/Model/Expressions/InvocationExpression.cs:62-82; Source/Mist/Backends/CSharpTranspiler/Lowering/AsyncPromotion.cs:12-26 — not second-read.
- (w4) Borrows are recorded as modifiers on declarations; where a particular borrow starts and ends is not on the model. — evidence: Source/Mist/ProgramModel/Model/LocalVariable.cs:20-49; Source/Mist/ProgramModel/Model/LocalVariable.cs:65; Source/Mist/ProgramModel/Model/Members/Parameter.cs:17-21 — not second-read.
- (w4) Conditional access and coalescing assignment are flags on core nodes rather than kinds, so every consumer of the core node has to remember to test them. — evidence: Source/Mist/ProgramModel/Model/Expressions/MemberAccessExpression.cs:22-26; Source/Mist/ProgramModel/Model/Expressions/CastExpression.cs:34-39; Source/Mist/ProgramModel/Model/Expressions/AssignmentExpression.cs:14-18 — not second-read.
- (w4) The most widespread surface forms in the backend are tuple forms (70 files), switch expressions (64) and compound assignment (45). — evidence: Source/Mist/ProgramModel/Model/Expressions/TupleLiteralExpression.cs:18-39; Source/Mist/ProgramModel/Model/Patterns/TuplePattern.cs:11-45; Source/Mist/ProgramModel/Model/Statements/TupleDeconstructionStatement.cs:10-24 — not second-read.

### d_switch

I found nine routines or modes that print a switch's arms. There are two entry points for switches lowered to statements, and one location printer reused by eight callers. Below them sit about ten ways to print one pattern test. The switch and pattern files total roughly 10,000 lines.

All paths share `EmitSwitchSubject` and `EmitArmTest`. They differ in what holds the arms together: a C# switch expression, one switch statement, two switches joined by gotos, an if chain with read-once cells, one single-case switch per arm, nested conditionals, or a number-selecting switch.

The shape is chosen while text is being printed. The planners are nullable `Declare`/`Plan`/`TryPlan` calls tried in a fixed order, and several write declarations as they decide. There is no recorded decision to inspect.

Most of the extra shapes answer four C# limits:
- A guard cannot hold statements.
- A ref struct cannot live across an await.
- C# remembers a member's value only inside one switch.
- A ref conditional cannot stay on the stack across an await.

Ownership picks the largest fork, async picks the most variants, and position picks the entry point. Generics mostly changes the pattern printers and which arms survive.

The most important finding looks like wrong output. The one-switch-per-arm path reads a tested property again in every arm when the switch holds its subject, or when a guard needs statements but owns nothing. The spec requires one read per switch evaluation. I found this by reading only and did not run it.

Heaviest claims:

- (w5) The one-switch-per-arm path re-reads a tested property in each arm for held subjects and for some statement guards, which appears to break the spec's read-once rule. — evidence: Source/Mist/Backends/CSharpTranspiler/Emitter/BodyEmitter.PatternOwners.cs:532; Source/Mist/Backends/CSharpTranspiler/Emitter/BodyEmitter.PatternOwners.cs:536; Source/Mist/Backends/CSharpTranspiler/Emitter/BodyEmitter.PatternOwners.cs:583 — not second-read.
- (w5) The shape of a switch is chosen by trying nullable planners in a fixed order during printing, and several planners write declarations while they decide. — evidence: Source/Mist/Backends/CSharpTranspiler/Emitter/BodyEmitter.SwitchArms.cs:76; Source/Mist/Backends/CSharpTranspiler/Emitter/BodyEmitter.SwitchArms.cs:86; Source/Mist/Backends/CSharpTranspiler/Emitter/BodyEmitter.SwitchArms.cs:92 — not second-read.
- (w4) Position alone splits the same switch between a value printer, two statement entry points and a location printer, and the two statement entry points do not support the same shapes. — evidence: Source/Mist/Backends/CSharpTranspiler/Emitter/BodyEmitter.cs:1527; Source/Mist/Backends/CSharpTranspiler/Emitter/BodyEmitter.cs:2513; Source/Mist/Backends/CSharpTranspiler/Emitter/UnitHoisting.cs:407 — not second-read.
- (w4) EmitLocationSelection is a third full switch printer, using nested conditionals, and eight callers use it to select different kinds of storage. — evidence: Source/Mist/Backends/CSharpTranspiler/Emitter/BodyEmitter.SwitchLocations.cs:68; Source/Mist/Backends/CSharpTranspiler/Emitter/BodyEmitter.SwitchLocations.cs:19; Source/Mist/Backends/CSharpTranspiler/Emitter/BodyEmitter.SelectedPatternStorage.cs:104 — not second-read.
- (w4) Six separate mechanisms exist to read a tested member once or carry it past an await. — evidence: Source/Mist/Backends/CSharpTranspiler/Emitter/BodyEmitter.SwitchObservations.cs:17; Source/Mist/Backends/CSharpTranspiler/Emitter/BodyEmitter.SwitchObservations.cs:349; Source/Mist/Backends/CSharpTranspiler/Emitter/BodyEmitter.SharedReads.cs:13 — not second-read.
- (w4) DeferredSwitchTail alone contains five sub-shapes, all for a ref struct pattern binding combined with an awaiting guard. — evidence: Source/Mist/Backends/CSharpTranspiler/Emitter/BodyEmitter.DeferredSwitchTail.cs:16; Source/Mist/Backends/CSharpTranspiler/Emitter/BodyEmitter.DeferredSwitchTail.cs:35; Source/Mist/Backends/CSharpTranspiler/Emitter/BodyEmitter.DeferredSwitchTail.cs:48 — not second-read.
- (w4) Releasing the subject or an arm's owned value is done in four different ways, with the same flag-clearing text repeated in several printers. — evidence: Source/Mist/Backends/CSharpTranspiler/Emitter/BodyEmitter.PendingPatternReleases.cs:10; Source/Mist/Backends/CSharpTranspiler/Emitter/BodyEmitter.PendingPatternReleases.cs:60; Source/Mist/Backends/CSharpTranspiler/Emitter/BodyEmitter.SwitchGuardValue.cs:96 — not second-read.
- (w4) One pattern test can be printed by about ten mutually recursive routines, each written for a representation C# patterns cannot express. — evidence: Source/Mist/Backends/CSharpTranspiler/Emitter/BodyEmitter.cs:2668; Source/Mist/Backends/CSharpTranspiler/Emitter/BodyEmitter.cs:2337; Source/Mist/Backends/CSharpTranspiler/Emitter/BodyEmitter.cs:2431 — not second-read.
- (w4) The conditions that select a path mix four concerns: ownership picks the biggest fork, async the most sub-shapes, position the entry point, and generics the arm set and test form. — evidence: Source/Mist/Backends/CSharpTranspiler/Emitter/BodyEmitter.SwitchArms.cs:13; Source/Mist/Backends/CSharpTranspiler/Emitter/BodyEmitter.PatternOwners.cs:480; Source/Mist/Backends/CSharpTranspiler/Emitter/BodyEmitter.ObservedSwitchArms.cs:51 — not second-read.

### d_s5_use

The backend uses Stage 5 mostly as a library it calls again, not as a stage whose results it reads. 325 backend files import Mist.ProgramAnalysis namespaces. I counted 1,776 static or enum references to 120 types. Most of the top types are tree walkers and type questions that are recomputed on each call.

What Stage 5 keeps: the ownership check results, flow graphs, synthesized drops and constructor data. They reach the backend through a thread-static (FlowGraphs.Shared). The pipeline signature shows only SlotRefinements.

LifetimePlan is never cached. An ordinary promotable method with a body is solved at least three times in the backend, and the promotion passes use different inputs from emission.

DropInsertion partly decides releases itself. It overrides the plan in one case, and uses its own whole-body scan when the plan does not cover a value. Stage 5 purity contains a hand-written copy of DropInsertion's release rules, and the two copies already differ in text.

Evaluation order is written separately in FlowGraphBuilder, UnitHoisting.Operands, BodyEmitter.CaptureSequence and StackSuspensionFlow, with further partial walks. Operand storing does not use FlowGraph.

Readonly inference, may-change checks and suspension checks also run in the backend beside their Stage 5 versions. Some share helpers.

This was static reading. I compiled and ran nothing, so I have not shown that any difference produces wrong output. I broke the no-files rule: I created three scratch files outside the repository (see unknowns).

Heaviest claims:

- (w5) Stage 5 purity contains a hand-written copy of the backend's release rules, and the two copies already differ in text. — evidence: Source/Mist/ProgramAnalysis/PurityJudge.Exits.cs:20-24; Source/Mist/Backends/CSharpTranspiler/Lowering/DropInsertion.cs:624-626; Source/Mist/Backends/CSharpTranspiler/Lowering/DropInsertion.cs:628-700 — second reader: **confirmed**. The copy, the comments on both sides and the git counts (28 shared, 97, 74) hold. Correction: difference 2 is mostly wording. Stage 5's DropsAtScopeExit calls OwnedTypes, whose DisciplineOf reads Result payloads too. Difference 1 is a real difference in input: function-value calls have a null Method but a non-null Parameters. I did not trace whether it changes any output.
- (w5) The main Stage 5 to Stage 6 hand-off is the thread-static FlowGraphs.Shared, not the SlotRefinements value the pipeline passes. — evidence: Source/Mist/Driver/StandardPipeline.cs:17; Source/Mist/Driver/StandardPipeline.cs:134-143; Source/Mist/ProgramAnalysis/SlotRefinements.cs:13 — second reader: **partly**. Holds: the backend re-enters the same per-model FlowGraphs through a thread-static, with 46 references in 31 files, and reads ownership results and graphs from it. Overstated: 34 of the 45 Shared uses are Clones, which only forwards ProgramModel.Clones, set by the frontend. Direct Stage 5 reads are few (Check 5, GraphOf 3, Bodies 2), plus indirect ones through LocalTiers.Current. SlotRefinements also reaches emission through SlotPredicates.
- (w5) The backend has its own evaluation-order tables for storing operands, separate from the order FlowGraph records, and they share only small helpers. — evidence: Source/Mist/ProgramAnalysis/Flow/FlowGraphBuilder.cs:342-563; Source/Mist/ProgramAnalysis/Flow/FlowGraphBuilder.cs:584; Source/Mist/ProgramAnalysis/Flow/FlowGraphBuilder.Exchange.cs:16-21 — second reader: **confirmed**. UnitHoisting.Operands and CaptureSequence.Lead each list operands by expression kind, and no UnitHoisting file names a flow type. The empty default is real; BodyWalker and FlowGraphBuilder throw. They share BodyWalker and Operands helpers. Two citations are weak: AsyncCallGraph 238-263 is a plain node walk, and HeldOperands selects held operands rather than defining a general order. I found no order disagreement.
- (w4) DropInsertion partly decides whether and when a value is released on its own: it overrides LifetimePlan in one case and uses a whole-body scan for values the plan does not cover. — evidence: Source/Mist/Backends/CSharpTranspiler/Lowering/DropInsertion.cs:383-399; Source/Mist/Backends/CSharpTranspiler/Lowering/DropInsertion.cs:290-291; Source/Mist/Backends/CSharpTranspiler/Lowering/DropInsertion.cs:304-306 — second reader: **confirmed**. ReleaseOf returns AtExit before consulting the plan for leases resumed by copy or holding a copy, uses the plan when it covers the declaration, else scans with Moves. Small corrections: it can also return None ahead of the plan; the property fallback uses Stage 5's HandedThroughout, not Moves; and the parameter fallback is narrowed by the plan for followed parameters.
- (w4) LifetimePlan is never cached, and an ordinary promotable method with a body is planned at least three times in the backend with differing inputs. — evidence: Source/Mist/ProgramAnalysis/Flow/LocalLifetimes.cs:182-278; Source/Mist/Backends/CSharpTranspiler/Lowering/AsyncCallGraph.cs:40; Source/Mist/Backends/CSharpTranspiler/Lowering/AsyncCallGraph.cs:129 — second reader: **confirmed**. Plan always builds a new LifetimePlan, and I found no store keyed by body. An ordinary promotable method is planned in ReleasesTask (line 40 to 129), again in Scan (168 to DropInsertion 467), both without the method, and again at emission with method and holder. Some callers do pass an existing plan along, such as Active and Owing.Plan. Counted by reading, not running.
- (w4) LifetimeLowering and BodyEmitter turn the plan into try/finally blocks, boolean flags and wrapped hand-off expressions, carrying the active plan and its flags in 12 thread-static fields. — evidence: Source/Mist/ProgramAnalysis/Flow/LifetimePlan.cs:24-161; Source/Mist/ProgramAnalysis/Flow/LifetimePlan.cs:228-261; Source/Mist/ProgramAnalysis/Flow/LifetimePlan.cs:343-364 — second reader: **partly**. The translation is as described: try/finally wrapping, boolean flags, and Handed, HandedTo or Taken calls. The count is wrong for the class: 12 thread-statics are in LifetimeLowering.cs and two more (constructed, started) in LifetimeLowering.FreshReceivers.cs, making 14. Not all hold the plan or its flags: used, releasesConstruction and endsLent are separate booleans that Reset clears per emission.

### d_s5_leak

The two-places rule holds for code references (nothing in ProgramAnalysis or ProgramModel imports Mist.Backends), but not for knowledge. The search matched 379 lines at 275 sites, where one comment block is one site. ProgramAnalysis has 88 sites, ProgramModel 187.

- A, shaped by the emitter or C#: 106 sites in 75 files (66 in ProgramAnalysis, 40 in ProgramModel).
- B, refused or left out for lack of a C# spelling: 9 sites, 6 separate decisions, all in ProgramModel.
- C, comment only: 147.
- D, .NET fact: 13.

Class A clusters in five areas:
1. Which union or tuple member C# picks for a value.
2. C#'s ref lifetime rules.
3. A model of C#'s conversions and overload choice over "emitted types", inside the binder.
4. Drop and lifetime analysis that follows how the emitter orders or writes code.
5. How struct copies and views closed with `unknown` are emitted.

Two questions are answered separately on each side:
- Scope-exit drops: PurityJudge.Exits (631 lines) says it mirrors DropInsertion (1,237 lines).
- Which union members need a factory: PlainConstituent uses type identity, UnionEntry compares emitted C# text.

I showed no wrong output from either.

The backend declares 44 diagnostic ids. 39 are reported while lowering or emitting; the other 5 concern references and the Roslyn build. Emission also reports 5 ids that belong to Stages 4 and 5, so 44 distinct ids can appear during emission. MIST0424, the internal-error fallback, is called from 45 lines.

The A/C split is a judgement on comments plus nearby code. Counts cover only sites using the searched words, so they are a lower bound.

Heaviest claims:

- (w5) Stage 5 and the backend each decide separately which union members need a factory, using different tests for 'spelled alike in C#'. — evidence: Source/Mist/ProgramAnalysis/Rules/PlainConstituent.cs:20; Source/Mist/ProgramAnalysis/Rules/PlainConstituent.cs:136; Source/Mist/ProgramAnalysis/Rules/PlainConstituent.cs:142 — second reader: **confirmed**. There are two private NeedsFactory and SharesSpelling pairs. Stage 5 compares types by identity or agreement up to unknown values; the backend compares emitted C# text and adds slot bases, unknown closings and anything emitted as object. The backend mixes both, calling PlainConstituent.Converted and Admits. I found no program where they disagree, so wrong output remains unproven.
- (w5) PurityJudge.Exits re-implements the backend's scope-exit drop decisions and says the two must match. — evidence: Source/Mist/ProgramAnalysis/PurityJudge.Exits.cs:21; Source/Mist/ProgramAnalysis/PurityJudge.Exits.cs:76; Source/Mist/Backends/CSharpTranspiler/Lowering/DropInsertion.cs:1 — second reader: **confirmed**. The comment says exit calls must match DropInsertion, and the file repeats its move scan, explicit-drop test and drop selection. The line counts (631 and 1,237) and the named readers check out, including the backend's PlaceReads. For values the plan covers, both sides read a LocalLifetimes plan, so the duplicated part is the fallback scan and which Drop runs. Same finding as exit-drops-mirrored.
- (w4) The binder contains a model of how C# would convert and rank emitted types, and Stage 5 and the backend read it too. — evidence: Source/Mist/ProgramModel/Construction/Binding/Expressions/EmittedType.cs:11; Source/Mist/ProgramModel/Construction/Binding/Expressions/StandardConversion.cs:10; Source/Mist/ProgramModel/Construction/Binding/Expressions/UnprovenConversion.cs:13 — not second-read.
- (w4) The ref lifetime analysis is written as a model of C#'s ref-safety rules, including quirks of how the emitter writes getter reads. — evidence: Source/Mist/ProgramAnalysis/RefLocalScopes.cs:79; Source/Mist/ProgramAnalysis/RefLocalScopes.cs:139; Source/Mist/ProgramAnalysis/RefLocalScopes.cs:241 — not second-read.
- (w4) Lifetime analysis changes who owns an initializer value because the C# emitter must evaluate operands early. — evidence: Source/Mist/ProgramAnalysis/Flow/InitializerExits.cs:6; Source/Mist/ProgramAnalysis/Flow/HeldOperands.cs:45; Source/Mist/ProgramAnalysis/Flow/HeldOperands.cs:66 — not second-read.
- (w4) Lifetime analysis skips releasing parameters of lambdas that C# will turn into expression trees. — evidence: Source/Mist/ProgramAnalysis/Flow/QueriedLambdas.cs:10; Source/Mist/ProgramAnalysis/Flow/QueriedLambdas.cs:18; Source/Mist/ProgramAnalysis/Flow/LifetimeOwners.cs:161 — not second-read.
- (w4) The frontend makes six separate decisions to refuse or leave something out because C# or the emitter has no form for it. — evidence: Source/Mist/ProgramModel/Construction/Types/NewtypeConversions.cs:19; Source/Mist/ProgramModel/Construction/Types/NewtypeConversions.cs:70; Source/Mist/ProgramModel/Construction/Types/NewtypeConversions.cs:95 — not second-read.
- (w4) The refinement and ownership checks predict which tuple or union member Roslyn's operator choice will select. — evidence: Source/Mist/ProgramAnalysis/Rules/TupleEntry.cs:11; Source/Mist/ProgramAnalysis/Rules/TupleEntry.cs:84; Source/Mist/ProgramAnalysis/Rules/TupleRefinementSites.cs:18 — not second-read.
- (w4) Rules about struct inheritance and values closed with unknown depend on how the emitter represents them. — evidence: Source/Mist/ProgramAnalysis/InheritedAbstracts.cs:13; Source/Mist/ProgramAnalysis/Rules/Assignability.cs:111; Source/Mist/ProgramAnalysis/Rules/ConstraintAnalyzer.cs:456 — not second-read.
- (w4) The backend can report 44 distinct diagnostic ids during lowering and emission: 39 of its own and 5 owned by Stages 4 and 5. — evidence: Source/Mist/Common/Diagnostics/Descriptors/BackendDiagnostics.cs:1; Source/Mist/Backends/CSharpTranspiler/Emitter/EmissionDiagnostics.cs:80; Source/Mist/Backends/CSharpTranspiler/Emitter/MissingPackElements.cs:28 — not second-read.

### d_gen_slots

The 15 names, plus Emitter/HiddenSlotRelays, are 7,190 lines in 25 files. They serve four separate problems, because "slot" means different things in them.

1. A dependent parameter whose value is known only at run time: SlotRoutes, SlotBases, SlotReach, SlotSensitivity, SlotAnchors, SlotPredicates, PassedClosings, DividedSlots, plus LengthClosings for array lengths. C# has no type for `Ring<n>`, so the value moves to hidden fields and hidden parameters. Every other generic mechanism must then know about it.
2. An associated type (`type Element;`): SlotLift, AppliedSlotLifts, SlotOptionals.
3. An abstract's member, where C# picks another member or runs it on a copy: HiddenSlot, SlotWriters.
4. A registry of struct defaults: DefaultClosings.

One copy per type-argument set would not remove group 1, because a captured value has no finite set of closings. It would remove AppliedSlotLifts and shrink DefaultClosings, LengthClosings, SlotSensitivity and SlotLift. PassedClosings and DividedSlots exist only because copies already exist beside hidden values.

A non-C# backend would still need the core of SlotRoutes, SlotReach, SlotSensitivity and SlotPredicates. It would not need SlotAnchors, HiddenSlot, AppliedSlotLifts or SlotOptionals. These (a)/(b) answers are my inference from code and specs.

Three pairs call each other: SlotRoutes/SlotBases, SlotReach/SlotSensitivity, and SlotLift with its two helpers. Nine of the 15 keep thread-static state.

One possible wrong-output path: DefaultClosings drops closings past fixed limits without a diagnostic, and its lookup then returns C#'s zero. I did not run it.

Heaviest claims:

- (w5) SlotRoutes decides, over the whole program, which dependent parameters leave the C# type parameter list and travel as hidden values; 84 other source files refer to it. — evidence: Source/Mist/Backends/CSharpTranspiler/Lowering/SlotRoutes.cs:16; Source/Mist/Backends/CSharpTranspiler/Lowering/SlotRoutes.cs:499; Source/Mist/Backends/CSharpTranspiler/Lowering/SlotRoutes.cs:520 — second reader: **confirmed**. Discover gathers interned constructions, generic calls and body uses, then runs a whole-program fixed point over forwarding, siblings and abstract answers. My code-only count is 84 files (38 Emitter, 46 Lowering). Nuances: arrays and spans are excluded, and the answer is not decided strictly once, because Widen recomputes it during copy planning.
- (w5) SlotReach tracks, while C# is being written, which expression supplies each hidden value at the current position, using a stack of thread-static scopes. — evidence: Source/Mist/Backends/CSharpTranspiler/Lowering/SlotReach.cs:16; Source/Mist/Backends/CSharpTranspiler/Lowering/SlotReach.cs:36; Source/Mist/Backends/CSharpTranspiler/Lowering/SlotReach.cs:115 — second reader: **confirmed**. One ThreadStatic field points to the innermost scope and each scope links to its enclosing one; Read walks that chain. When no scope matches, it falls back to the plain hidden name, so scopes cover only exceptional positions. Scopes also carry constructor factories and defaults. Code-only consumers: 21 Emitter and 10 Lowering files.
- (w5) SlotSensitivity marks type parameters whose shared C# body cannot tell two closings apart, and refuses the cases a hidden description cannot fix. — evidence: Source/Mist/Backends/CSharpTranspiler/Lowering/SlotSensitivity.cs:12; Source/Mist/Backends/CSharpTranspiler/Lowering/SlotSensitivity.cs:29; Source/Mist/Backends/CSharpTranspiler/Lowering/SlotSensitivity.cs:86 — second reader: **confirmed**. It marks parameters by use (test, storage, static, forwarding and others) and reports MIST0502 for type values, tests nested in CLR containers, and struct closings reaching CLR generics. Nuance: marking alone does not mean a problem exists. Refusal and witnessing also require a closing that carries hidden information to fill the parameter.
- (w4) SlotBases gives a declaration a generated common interface so that a closing written with `unknown` can be tested, held and called statically. — evidence: Source/Mist/Backends/CSharpTranspiler/Lowering/SlotBases.cs:18; Source/Mist/Backends/CSharpTranspiler/Lowering/SlotBases.cs:361; Source/Mist/Backends/CSharpTranspiler/Lowering/SlotBases.cs:374 — not second-read.
- (w4) DefaultClosings lists the closed forms of structs with declared defaults so a registry can supply them, and it drops closings past fixed limits without a diagnostic. — evidence: Source/Mist/Backends/CSharpTranspiler/Lowering/DefaultClosings.cs:13; Source/Mist/Backends/CSharpTranspiler/Lowering/DefaultClosings.cs:31; Source/Mist/Backends/CSharpTranspiler/Lowering/DefaultClosings.cs:74 — not second-read.
- (w4) SlotLift turns each associated type into an extra C# type parameter on the interface and passes its filler at every use; 70 files refer to it. — evidence: Source/Mist/Backends/CSharpTranspiler/Lowering/SlotLift.cs:12; Source/Mist/Backends/CSharpTranspiler/Lowering/SlotLift.cs:36; Source/Mist/Backends/CSharpTranspiler/Lowering/SlotLift.cs:197 — not second-read.
- (w4) Three pairs in this group depend on each other in both directions, and nine of the fifteen are read through thread-static state, so the order they are entered in decides what they answer. — evidence: Source/Mist/Backends/CSharpTranspiler/Lowering/SlotRoutes.TypeUses.cs:16; Source/Mist/Backends/CSharpTranspiler/Lowering/SlotBases.cs:239; Source/Mist/Backends/CSharpTranspiler/Lowering/SlotReach.cs:182 — not second-read.

### d_gen_witness

The 13 mechanisms are 4,650 lines in Lowering, plus about 1,500 lines of dedicated printing and support code. They do three different jobs.

1. Carry a fact about T into a shared C# generic body: ClosingWitnesses, ConstructorWitnesses, DefaultWitnesses, ContextKeyWitnesses, with EnclosingWitnesses and ConstructorConstraintInterfaces as helpers. Each adds hidden parameters or fields. The first three, plus ZeroedFactories, HeldFactories, DefaultSynthesis and DefaultConstraintWitness, call each other in a cycle.
2. Repair structs the CLR zero-filled without running a constructor, which leaves those hidden fields null: ZeroedFactories and HeldFactories. They exist only because of job 1.
3. State what a default is, or where a default method body runs: DefaultSynthesis, StaticDefaults, StaticDefaultOrder, StoredDefaults, ReceiverDefaults. These are not about generics. StoredDefaults and ReceiverDefaults concern default interface methods on structs, not zero values.

Emitting each generic once per distinct type-argument set would remove job 1 for closings known at compile time, and most of job 2. The backend already skips closing witnesses on specialized declarations. It would not remove the part that carries runtime dependent values, because no finite set of copies covers them. Job 3 stays.

Only two diagnostics belong to the group: MIST0502 and MIST0016. Several other unsupported shapes become exceptions in the emitted program. Other findings: decisions made by inspecting generated C# text, a conflict between the design text and StaticDefaults over statics without an initializer, and a documented fallback to erased context keys. I ran nothing; every (a) and (b) answer is my inference from the code and specs.

Heaviest claims:

- (w5) ClosingWitnesses passes a run-time description of a type argument into shared generic bodies, because value-routed slots, some unions, array lengths and absent references do not show in the C# type. — evidence: Source/Mist/Backends/CSharpTranspiler/Lowering/ClosingWitnesses.cs:18; Source/Mist/Backends/CSharpTranspiler/Lowering/ClosingWitnesses.cs:126; Source/Mist/Backends/CSharpTranspiler/Lowering/ClosingWitnesses.cs:229 — second reader: **confirmed**. The class comment and Decide support all four causes: value-routed slots, carried unions, array lengths and reference-or-absence closings. MistClosing<T> holds values, a test and a stamp. Nuance: lengths and absences add a witness for parameters of types with static storage, not for shared bodies generally. Code-only consumers: 38 files.
- (w5) ConstructorWitnesses passes one factory delegate per constructor constraint, so a shared body can build a T whose constructor needs hidden arguments C# constraints cannot supply. — evidence: Source/Mist/Backends/CSharpTranspiler/Lowering/ConstructorWitnesses.cs:50; Source/Mist/Backends/CSharpTranspiler/Lowering/ConstructorWitnesses.cs:71; Source/Mist/Backends/CSharpTranspiler/Lowering/ConstructorWitnesses.cs:110 — second reader: **confirmed**. Own creates one witness per ConstructorConstraint, spelled as a Func, and Factory adds hidden slots, closings, defaults and nested factories. Nuance: a witness exists for every such constraint, including a plain new() whose product needs nothing hidden. Unfactored abstract type parameters and some static storage use the C# constraint instead.
- (w5) DefaultWitnesses, with DefaultConstraintWitness, passes a factory for the default of T, because C# default(T) is null or zero where Mist's default is a constructed value. — evidence: Source/Mist/Backends/CSharpTranspiler/Lowering/DefaultWitnesses.cs:16; Source/Mist/Backends/CSharpTranspiler/Lowering/DefaultWitnesses.cs:29; Source/Mist/Backends/CSharpTranspiler/Lowering/DefaultWitnesses.cs:98 — second reader: **confirmed**. Both class comments state this reason, and arguments are written as '() => value' factories. DefaultWitnesses covers zeros a generic type stores; DefaultConstraintWitness covers 'where T : default'. MethodArguments also assembles constructor factories and context keys, as the detail says. A filler without a default can receive null.
- (w5) Seven of these classes call each other in a cycle and hold their state in ThreadStatic fields, so none can be read, tested or replaced alone. — evidence: Source/Mist/Backends/CSharpTranspiler/Lowering/ClosingWitnesses.cs:408; Source/Mist/Backends/CSharpTranspiler/Lowering/ConstructorWitnesses.cs:289; Source/Mist/Backends/CSharpTranspiler/Lowering/ConstructorWitnesses.cs:517 — second reader: **partly**. The seven do form one call cycle; I checked the edges. But only five hold ThreadStatic state: DefaultSynthesis and DefaultConstraintWitness declare none. 'None can be tested alone' is overstated: tests call ClosingWitnesses.Decide directly with hand-built inputs, though they still enter SlotRoutes' ambient scope. Reading or replacing one alone is hard, not shown impossible.
- (w4) ZeroedFactories keeps up to four run-time registries that replace a null hidden factory when the CLR zero-filled a struct or when static storage has no instance to read. — evidence: Source/Mist/Backends/CSharpTranspiler/Lowering/ZeroedFactories.cs:10; Source/Mist/Backends/CSharpTranspiler/Lowering/ZeroedFactories.cs:51; Source/Mist/Backends/CSharpTranspiler/Lowering/ZeroedFactories.cs:60 — not second-read.
- (w4) DefaultSynthesis gives each defaultable type a __CreateDefault factory and, where needed, a marker constructor, because Mist's default of a class is an instance and C#'s is null. — evidence: Source/Mist/Backends/CSharpTranspiler/Lowering/DefaultSynthesis.cs:13; Source/Mist/Backends/CSharpTranspiler/Lowering/DefaultSynthesis.cs:40; Source/Mist/Backends/CSharpTranspiler/Lowering/DefaultSynthesis.cs:124 — not second-read.
- (w4) Several of these mechanisms decide behavior by inspecting the C# text they have already generated, not the program model. — evidence: Source/Mist/Backends/CSharpTranspiler/Lowering/HeldFactories.cs:68; Source/Mist/Backends/CSharpTranspiler/Lowering/HeldFactories.cs:84; Source/Mist/Backends/CSharpTranspiler/Lowering/ConstructorWitnesses.cs:504 — not second-read.
- (w4) Shapes the factory mechanisms cannot serve are emitted as lambdas that throw InvalidOperationException, with no compile-time diagnostic from these classes. — evidence: Source/Mist/Backends/CSharpTranspiler/Lowering/ConstructorWitnesses.cs:552; Source/Mist/Backends/CSharpTranspiler/Lowering/ConstructorWitnesses.cs:565; Source/Mist/Backends/CSharpTranspiler/Lowering/DefaultWitnesses.cs:198 — not second-read.
- (w4) The runtime-dependent-values design says an uninitialized static starts at zero, but StaticDefaults now starts it at the declared default, and a static typed as an unconstrained T is not covered. — evidence: specs/runtime-dependent-values/design.md:1858; Source/Mist/Backends/CSharpTranspiler/Lowering/StaticDefaults.cs:49; Source/Mist/Backends/CSharpTranspiler/Lowering/StaticDefaults.cs:60 — not second-read.

### d_gen_copies

UnionSpecialization is the core: 3,874 lines in 20 files, used by 103 other backend files. It emits a generic once per closing where C# has no single spelling for a union over a type parameter. A growing share of it serves a different cause: closings that hold `unknown`, which C# spells `dynamic`. For those it plans the program repeatedly, keeps a copy only if a hand-written check says C# would bind the copied bodies the same way, and otherwise silently keeps the generic. The spec records that some of those fallbacks give wrong answers.

The other mechanisms fall into three sets.
- Consequences of copying: CopyReach, SpecializationGrowth, SpecializationCycles, NestedUnionPlacement, NestedUnionDependencies, CarrierVisibility. Copies are unrelated C# types, so C# accessibility and termination must be solved again. Copying everything would increase this work. A backend with no accessibility checks would drop most of it.
- Union representation: UnionEntry, UnionCarrierNames, HeldUnions. The first two are needed however generics are emitted. HeldUnions exists mainly because one C# body serves every closing.
- Compile-time values and statics: DependentCarrierNames, StaticHolders, ClosingStatics. StaticHolders is needed in any backend, because storage is keyed by a value known only at run time.

Copying everything would remove the choice of what to copy, but not discovery, naming, accessibility or run-time values. It would also expose more programs to MIST0027 and to C# re-binding copied text.

One likely bug, found by reading and not run: copy names turn every punctuation character into `_`, so two different type arguments can share one copy.

Heaviest claims:

- (w5) UnionSpecialization decides which generic types, methods and extension methods are emitted once per closing, finds every closing, names the copies, and is consulted by 103 other backend files. — evidence: Source/Mist/Backends/CSharpTranspiler/Lowering/UnionSpecialization.cs:23-31; Source/Mist/Backends/CSharpTranspiler/Lowering/UnionSpecialization.cs:34-60; Source/Mist/Backends/CSharpTranspiler/Lowering/UnionSpecialization.cs:663-1084 — second reader: **confirmed**. The class comment, Discover and the partial files support choosing declarations, following closings and naming copies. My count is 103 other files (64 Emitter, 39 Lowering). Nuances: it follows closings only for declarations it copies, leaves value-routed slots open, and stops with MIST0027 when the family has no end. Pack-width copies belong to MonomorphSet.
- (w5) Much of UnionSpecialization exists because C# spells some closings over `unknown` as `dynamic`, not because of unions, and it works by planning the program repeatedly and judging whether C# would bind each copied body the same way. — evidence: Source/Mist/Backends/CSharpTranspiler/Lowering/UnionSpecialization.ConvertedViews.cs:34-95; Source/Mist/Backends/CSharpTranspiler/Lowering/UnionSpecialization.ConvertedViews.cs:110-117; Source/Mist/Backends/CSharpTranspiler/Lowering/UnionSpecialization.CopiedBodies.cs:21-44 — second reader: **confirmed**. The nine named partial files total 1,852 of the class's 3,874 lines, and their comments are about closings spelled dynamic. Plan, Settled and Converted loop over whole-plan attempts, and CopiedBodies.KeepMeaning accepts or rejects them. SlotBases.Withheld also builds complete plans in a loop.
- (w5) Where a copy is judged unsafe the backend keeps the one C# generic with no diagnostic, and the spec records that this gives shared statics or type tests that pass for every value. — evidence: specs/unknown-type/design.md:607; specs/unknown-type/design.md:611; specs/unknown-type/design.md:602 — second reader: **confirmed**. The spec states all three outcomes: shared storage, an extension test that passes for every value, and a call running the slot of the closing C# spells. Rejected attempts are withdrawn with no report on that path. Nuance: these are specific unknown-closing cases; many kept generics behave correctly. I ran no program.
- (w5) Emitting every generic once per closing would remove the choice of what to copy but keep or enlarge most of this group. — evidence: Source/Mist/Backends/CSharpTranspiler/Lowering/UnionSpecialization.cs:47-52; Source/Mist/Backends/CSharpTranspiler/Lowering/UnionSpecialization.cs:1014-1019; Source/Mist/Backends/CSharpTranspiler/Lowering/UnionSpecialization.CopyNames.cs:16-25 — second reader: **partly**. Keeping most fits current code: the other listed classes total about 4,200 lines, and run-time slot values still need a route. But roughly 2,000 of UnionSpecialization's 3,874 lines choose or trial copies and could lose their purpose, so the removal is substantial. 'Enlarge' is a prediction no code demonstrates.
- (w4) The check for C# re-binding a copied body differently runs only on the optional copies made for `unknown`; copies forced by a union over a type parameter are accepted without it. — evidence: Source/Mist/Backends/CSharpTranspiler/Lowering/UnionSpecialization.ConvertedViews.cs:38-39; Source/Mist/Backends/CSharpTranspiler/Lowering/UnionSpecialization.ConvertedViews.cs:61-62; Source/Mist/Backends/CSharpTranspiler/Lowering/UnionSpecialization.ConvertedViews.cs:116 — not second-read.
- (w4) Copy names replace every non-alphanumeric character with an underscore, so two different type arguments can produce one copy name, and discovery then drops the second closing as already seen. — evidence: Source/Mist/Backends/CSharpTranspiler/Lowering/UnionSpecialization.cs:1099-1102; Source/Mist/Backends/CSharpTranspiler/Lowering/UnionSpecialization.cs:477-480; Source/Mist/Backends/CSharpTranspiler/Lowering/UnionSpecialization.cs:506-511 — not second-read.
- (w4) SpecializationGrowth and SpecializationCycles detect a family of closings that never ends and stop compilation with MIST0027. — evidence: Source/Mist/Backends/CSharpTranspiler/Lowering/SpecializationGrowth.cs:18-50; Source/Mist/Backends/CSharpTranspiler/Lowering/SpecializationGrowth.cs:117-161; Source/Mist/Backends/CSharpTranspiler/Lowering/SpecializationCycles.cs:9-53 — not second-read.
- (w4) NestedUnionDependencies works out, over the whole program, which types must be widened to assembly access and which copies must move so that generated C# passes C#'s accessibility checks. — evidence: Source/Mist/Backends/CSharpTranspiler/Lowering/NestedUnionDependencies.cs:21-61; Source/Mist/Backends/CSharpTranspiler/Lowering/NestedUnionDependencies.Moves.cs:8-46; Source/Mist/Backends/CSharpTranspiler/Lowering/NestedUnionDependencies.Exposures.cs:9-54 — not second-read.
- (w4) UnionSpecialization, NestedUnionPlacement, NestedUnionDependencies and CarrierVisibility form one call cycle joined by ambient thread-static state, so none can run or be tested as a separate step. — evidence: Source/Mist/Backends/CSharpTranspiler/Lowering/UnionSpecialization.cs:113-137; Source/Mist/Backends/CSharpTranspiler/Lowering/UnionSpecialization.cs:262-275; Source/Mist/Backends/CSharpTranspiler/Lowering/NestedUnionPlacement.cs:13-21 — not second-read.

### d_gen_other

The 21 mechanisms are 21 single files, about 5,260 lines, all in Lowering. None has partials. I read the code and specs and ran nothing.

They fall into four families:
- Packs: one C# declaration per combination of pack widths.
- Storage stamping: a `T` that a shared C# generic cannot name must still start from its Mist default.
- `unknown`: closings spelled `dynamic`, plus reflection helpers.
- Call pinning: C# re-resolves every emitted call by name, so Mist's choice is restated with casts, names or lambdas.

If every generic were emitted once per set of type arguments:
- Largely unnecessary: MonomorphSet, PackWidthGrowth, StampInstantiations, ConstraintClosureMap and RespelledAnswers, plus the registry half of StorageStamping and StampRepresentation's bound choice.
- Still needed: DelegateCeiling, StorageLimits, UnknownUnions, RespelledGroups.
- Used more: OverloadPinning and QualifiedCall. Both already carry code that exists because of per-closing copies.

Two facts limit that option. A value known only at run time is deliberately kept out of a copy's identity. Self-nesting generics have no finite list of closings, and today they are refused only where a copy is required.

The backend already emits some declarations per instantiation (UnionSpecialization, 21 files, 3,874 lines). These mechanisms sit beside it, and several recompute how type arguments flow through constructions, calls and slot answers.

Likely wrong output, by reading only: StampInstantiations stops at 16 rounds or 256 closings per parameter without a diagnostic. A default it misses falls back to the CLR zero.

Seven of these files hold 19 thread-static fields.

Heaviest claims:

- (w5) How type arguments flow through constructions, generic calls and slot answers is worked out separately by several passes, each with its own termination rule. — evidence: Source/Mist/Backends/CSharpTranspiler/Lowering/MonomorphSet.cs:196; Source/Mist/Backends/CSharpTranspiler/Lowering/StampInstantiations.cs:144; Source/Mist/Backends/CSharpTranspiler/Lowering/StampRepresentation.cs:44 — second reader: **partly**. Several passes do run separate propagation loops. But input gathering is partly shared through SlotSensitivity.Closings and SlotRoutes.Answers, StampInstantiations delegates to DefaultClosings, and ClosingFills only lists inputs. Termination rules are not all distinct: SlotRoutes and StampRepresentation just grow finite sets, and MonomorphSet and UnionSpecialization share SpecializationCycles.
- (w5) Emitting every generic once per set of type arguments cannot cover the whole language, because of run-time slot values and self-nesting generics. — evidence: Source/Mist/Backends/CSharpTranspiler/Lowering/UnionSpecialization.cs:52; Source/Mist/Backends/CSharpTranspiler/Lowering/DefaultClosings.cs:18; Source/Mist/Common/Diagnostics/Descriptors/BackendDiagnostics.cs:283 — not second-read.
- (w5) Per-closing copies already cause work in OverloadPinning, QualifiedCall, StampVisibility and RespelledAnswers. — evidence: Source/Mist/Backends/CSharpTranspiler/Lowering/OverloadPinning.cs:12; Source/Mist/Backends/CSharpTranspiler/Lowering/QualifiedCall.cs:22; Source/Mist/Backends/CSharpTranspiler/Lowering/QualifiedCall.cs:387 — not second-read.
- (w5) QualifiedCall works out, for each call, which name or cast makes C# reach the member that Mist's closing rules selected. — evidence: Source/Mist/Backends/CSharpTranspiler/Lowering/QualifiedCall.cs:13; Source/Mist/Backends/CSharpTranspiler/Lowering/QualifiedCall.cs:55; Source/Mist/Backends/CSharpTranspiler/Lowering/QualifiedCall.cs:387 — not second-read.
- (w4) StampInstantiations stops silently at 16 rounds or 256 closings per parameter, and a default it misses becomes the CLR zero, which looks like a wrong-output path. — evidence: Source/Mist/Backends/CSharpTranspiler/Lowering/StampInstantiations.cs:26; Source/Mist/Backends/CSharpTranspiler/Lowering/StampInstantiations.cs:105; Source/Mist/Backends/CSharpTranspiler/Lowering/StampInstantiations.cs:115 — not second-read.
- (w4) Seven of the 21 files keep state in 19 thread-static fields, and emission order in CSharpEmitterV2 sets when each is valid. — evidence: Source/Mist/Backends/CSharpTranspiler/Lowering/Monomorph.cs:13; Source/Mist/Backends/CSharpTranspiler/Lowering/StorageStamping.cs:27; Source/Mist/Backends/CSharpTranspiler/Lowering/UnknownClosings.cs:26 — not second-read.
- (w4) MonomorphSet finds every combination of pack widths the program uses, so each variadic declaration becomes one C# generic per combination. — evidence: Source/Mist/Backends/CSharpTranspiler/Lowering/MonomorphSet.cs:10; Source/Mist/Backends/CSharpTranspiler/Lowering/MonomorphSet.cs:112; Source/Mist/Backends/CSharpTranspiler/Lowering/MonomorphSet.cs:67 — not second-read.
- (w4) Monomorph is the ambient record of what each pack stands for while one width is being emitted. — evidence: Source/Mist/Backends/CSharpTranspiler/Lowering/Monomorph.cs:10; Source/Mist/Backends/CSharpTranspiler/Lowering/Monomorph.cs:92; Source/Mist/Backends/CSharpTranspiler/Lowering/Monomorph.cs:124 — not second-read.
- (w4) StampInstantiations lists the closed types each type parameter can be bound to, so defaults can be registered for them. — evidence: Source/Mist/Backends/CSharpTranspiler/Lowering/StampInstantiations.cs:13; Source/Mist/Backends/CSharpTranspiler/Lowering/StampInstantiations.cs:95; Source/Mist/Backends/CSharpTranspiler/Lowering/StorageStamping.cs:274 — not second-read.
- (w4) StructStamp builds the starting value of an element or static whose CLR zero would lose a hidden field or a declared default. — evidence: Source/Mist/Backends/CSharpTranspiler/Lowering/StructStamp.cs:10; Source/Mist/Backends/CSharpTranspiler/Lowering/StructStamp.cs:82; Source/Mist/Backends/CSharpTranspiler/Lowering/StructStamp.cs:388 — not second-read.
- (w4) StorageStamping fills arrays and stack memory with a default, through a run-time registry when the element type is open. — evidence: Source/Mist/Backends/CSharpTranspiler/Lowering/StorageStamping.cs:14; Source/Mist/Backends/CSharpTranspiler/Lowering/StorageStamping.cs:65; Source/Mist/Backends/CSharpTranspiler/Lowering/StorageStamping.cs:199 — not second-read.
- (w4) UnknownClosings answers `x is Box<unknown>` with a reflection helper, because C# has no test for any closing of a generic. — evidence: Source/Mist/Backends/CSharpTranspiler/Lowering/UnknownClosings.cs:12; Source/Mist/Backends/CSharpTranspiler/Lowering/UnknownClosings.cs:111; Source/Mist/Backends/CSharpTranspiler/Lowering/UnknownClosings.cs:208 — not second-read.

### d_struct

Two C# gaps drive this group.

1. **C# structs cannot inherit.** The backend copies every ancestor field, method, property and constructor into the derived struct. Copying has follow-on costs, each with its own mechanism: conversions back to the ancestor, readonly writes outside a constructor, private or protected reach, interface re-listing, and C# choosing overloads again inside copied bodies.
2. **C# default interface methods are not members of the conforming type.** Calling one on a struct boxes it. DefaultMemberDuplication (726 lines, 142 commits, 27 consumer files) therefore copies default bodies into conformers, in about ten output forms.

Emitting generics once per closing would remove little. Flattening, default copies, overload re-choice and interface re-mapping also occur in non-generic programs. It would remove path substitution, open-closing coincidence checks and the slot/filler join decision. A backend that names the bound method directly would not need HiddenBaseCall, AbsorbedOverloads or StructAncestorFactory.

BaseMembers is misfiled here: it serves values typed with an `unknown` closing, not struct inheritance.

Points to note, all from reading; nothing was run:
- KeptDefaults documents a case where a copied body runs the derived struct's answer instead of the ancestor's. This looks like a silent wrong-output case.
- MIST0015 and the "derived signature wins" branch look unreachable for ordinary members, because Stage 5 already refuses redeclaration with MIST0177.
- HiddenBaseCall's answer depends on a thread-static that records which default is being written.
- DefaultMemberDuplication.For and Flatten have no internal cache and are called again from many files.

Heaviest claims:

- (w5) StructFlattener and FlattenedStruct copy a struct's whole ancestor chain into it, because C# structs cannot inherit. — evidence: Source/Mist/Backends/CSharpTranspiler/Lowering/FlattenedStruct.cs:9; Source/Mist/Backends/CSharpTranspiler/Lowering/StructFlattener.cs:29; Source/Mist/Backends/CSharpTranspiler/Lowering/StructFlattener.cs:57 — not second-read.
- (w5) DefaultMemberDuplication copies abstract default bodies into each conformer, because C# default interface methods are not members of the type and box a struct receiver. — evidence: Source/Mist/Backends/CSharpTranspiler/Lowering/DefaultMemberDuplication.cs:16; Source/Mist/Backends/CSharpTranspiler/Lowering/DefaultMemberDuplication.cs:82; Source/Mist/Backends/CSharpTranspiler/Lowering/DefaultMemberDuplication.cs:227 — not second-read.
- (w4) KeptDefaults documents a case where a copied ancestor body silently runs the derived struct's answer instead of the ancestor's default, against the no-overriding rule. — evidence: Source/Mist/Backends/CSharpTranspiler/Lowering/KeptDefaults.cs:11; Source/Mist/Backends/CSharpTranspiler/Lowering/KeptDefaults.cs:24; Source/Mist/Backends/CSharpTranspiler/Lowering/DefaultMemberDuplication.cs:157 — not second-read.
- (w4) HiddenBaseCall inserts receiver casts because C# stops at the nearest type with an applicable overload, while Mist weighs all inherited overloads together. — evidence: Source/Mist/Backends/CSharpTranspiler/Lowering/HiddenBaseCall.cs:14; Source/Mist/Backends/CSharpTranspiler/Lowering/HiddenBaseCall.cs:29; Source/Mist/Backends/CSharpTranspiler/Lowering/HiddenBaseCall.cs:103 — not second-read.
- (w4) HiddenBaseCall's answer depends on a thread-static that records which default the emitter is currently writing. — evidence: Source/Mist/Backends/CSharpTranspiler/Lowering/DefaultMemberDuplication.cs:56; Source/Mist/Backends/CSharpTranspiler/Lowering/DefaultMemberDuplication.cs:607; Source/Mist/Backends/CSharpTranspiler/Lowering/HiddenBaseCall.cs:24 — not second-read.
- (w4) AbsorbedAbstracts makes a derived struct list and answer its ancestors' interfaces itself, and the withheld cases become Stage 5 refusals. — evidence: Source/Mist/Backends/CSharpTranspiler/Lowering/AbsorbedAbstracts.cs:12; Source/Mist/Backends/CSharpTranspiler/Lowering/AbsorbedAbstracts.cs:22; Source/Mist/Backends/CSharpTranspiler/Lowering/AbsorbedAbstracts.cs:46 — not second-read.
- (w4) The default-copy and flatten decisions are worked out again at many call sites, and the mechanisms call each other in cycles. — evidence: Source/Mist/Backends/CSharpTranspiler/Lowering/DefaultMemberDuplication.cs:61; Source/Mist/Backends/CSharpTranspiler/Lowering/DefaultMemberDuplication.cs:619; Source/Mist/Backends/CSharpTranspiler/Lowering/HiddenBaseCall.cs:71 — not second-read.

### d_gen_limits

The backend already emits per closing: UnionSpecialization copies declarations whose types C# cannot spell once. Other generics stay one C# generic, and packs are emitted per width by choice.

Facts in the way of doing this for every generic:

1. Endless type growth is accepted today for generics that are not copied. The two growth checks run only for copied and pack declarations, and MIST0027 calls the limit the backend's, not the language's.
2. The plan's safety check says a closed copy can mean something different from the generic, because C# rebinds the emitted text at concrete types. It rejects its optional copies for that reason.
3. The CLR name is observable. AllFeaturesV2 pins ``Shelf`1[Animal]`` in four lines, and copies have different names.
4. C# callers can name an ordinary public Mist generic. A copied one has only generated names, and nothing for closings the program does not use.
5. A copy names its arguments in its own declaration, so accessibility, placement and overload clashes need extra machinery.

Dynamic dispatch already works for copied slots by joining slot and answers. The exception is a default-bodied slot that a .NET contract declares. Passing Mist generics to .NET is mostly unaffected, because .NET sees a closed type. Per-closing statics fit the spec.

Run-time values and `unknown` views need routing either way.

Possible existing bug, by reading only: copies are identified by a lossy sanitized name, so two closings could share one copy.

Specs: generics-type-arguments requires C# generic syntax, and no spec found forbids per-closing emission. Scale: about 280 generic types, 160 generic methods and 100 generic extension blocks in samples.

Heaviest claims:

- (w5) Unbounded instantiation is refused only for declarations that are already copied or have packs; other growing generics are left to the CLR's single open definition. — evidence: Source/Mist/Backends/CSharpTranspiler/Lowering/SpecializationGrowth.cs:18-50; Source/Mist/Backends/CSharpTranspiler/Lowering/SpecializationCycles.cs:9-54; Source/Mist/Backends/CSharpTranspiler/Lowering/UnionSpecialization.cs:975-1055 — not second-read.
- (w5) A body emitted at concrete types can mean something different in C# from the same body emitted over a type parameter, and the backend has a large check that rejects optional copies for this reason. — evidence: Source/Mist/Backends/CSharpTranspiler/Lowering/UnionSpecialization.ClosedBodies.cs:22-35; Source/Mist/Backends/CSharpTranspiler/Lowering/UnionSpecialization.CopiedBodies.cs:21-44; Source/Mist/Backends/CSharpTranspiler/Lowering/UnionSpecialization.ConvertedViews.cs:34-73 — not second-read.
- (w4) The runtime name of a generic type is observable and pinned by the baseline, while a copy has a different CLR name. — evidence: samples/__baselines__/AllFeaturesV2.out:2307-2310; samples/GenericExtensionMethods/Program.mist:65-72; Source/Mist/Backends/CSharpTranspiler/Lowering/UnionSpecialization.cs:477-511 — not second-read.
- (w4) A C# project can name an ordinary public Mist generic today, but a copied generic is only reachable under generated names for the closings that one build used. — evidence: Source/Mist/Backends/CSharpTranspiler/Emitter/TypeEmitter.Declarations.cs:77-100; specs/csharp-and-assembly-references/requirements.md:188-229; specs/csharp-and-assembly-references/design.md:283-290 — not second-read.
- (w4) A copy must name its type arguments in its own declaration, so arguments that are private, protected or nested create accessibility and placement problems that an open C# generic does not have. — evidence: Source/Mist/Backends/CSharpTranspiler/Lowering/CopyVisibility.cs:11-33; Source/Mist/Backends/CSharpTranspiler/Lowering/NestedUnionDependencies.cs:21-50; Source/Mist/Backends/CSharpTranspiler/Lowering/NestedUnionPlacement.cs:11-60 — not second-read.
- (w4) Two different closings whose argument names sanitize to the same identifier are treated as one copy. — evidence: Source/Mist/Backends/CSharpTranspiler/Lowering/UnionSpecialization.cs:884-894; Source/Mist/Backends/CSharpTranspiler/Lowering/UnionSpecialization.cs:918-925; Source/Mist/Backends/CSharpTranspiler/Lowering/UnionSpecialization.cs:506-511 — not second-read.
- (w4) A view closed with unknown has no single closing, so it needs run-time routing even when every generic is copied. — evidence: Source/Mist/Backends/CSharpTranspiler/Lowering/UnknownClosings.cs:12-21; Source/Mist/Backends/CSharpTranspiler/Lowering/SlotBases.cs:18-35; Source/Mist/Backends/CSharpTranspiler/Lowering/UnionSpecialization.cs:139-146 — not second-read.

### d_q_effects

About 45 helpers answer some form of "does evaluating this run code, throw, or change something". No shared routine exists; each keeps its own list of node kinds, and helpers asking the same question disagree.

Nothing was compiled or run. Every finding and program shape comes from reading the code.

Seven findings could give wrong output:
- IsStable leaves `default(T)` in place even when T's field initializers run code.
- The two operand checks (MayStore, HasOperandEffect) never look inside patterns, so getters run by `is { Next: 1 }` are missed.
- None of the three UnitHoisting checks counts a user ToString run by interpolation or string `+`.
- BodyEmitter.IsPlainRead looks through a user-written implicit conversion as if it were a plain read. Its callers then write the operand more than once.
- RunsGetter and RunsCode treat an abstract type's `int Next { get; }` as storage, though an implementation can have a body.
- RunsCode ignores list patterns, whose Count and indexer can be user code.
- HostedArguments counts only method calls as struct writes, not getters.

Another group concerns "can this throw": StatementExits and LocalLifetimes.MayThrow disagree on string `+`, static fields and delegate binding, and StatementExits contradicts itself on unnamed `==`. If the lenient answer is wrong, an owned value is not dropped after an exception.

The rest cause extra copies or are cosmetic. The three UnitHoisting checks arrived in three separate fixes (MIST-2274, MIST-3155, MIST-3661), which fits the drift. No test names them directly. The broadest existing answers are PlaceReads.Run and PurityJudge's node walk; both already count most of what the narrower helpers miss.

Heaviest claims:

- (w5) IsStable treats every capture-free default(T) as safe to leave in place, while the exit checks treat default(T) as running T's field initializers. — evidence: Source/Mist/Backends/CSharpTranspiler/Emitter/UnitHoisting.cs:290; Source/Mist/Backends/CSharpTranspiler/Emitter/UnitHoisting.cs:785; Source/Mist/Backends/CSharpTranspiler/Emitter/UnitHoisting.PlaceOperands.cs:87 — second reader: **confirmed**. IsStable accepts any DefaultExpression without captures, whatever its type, and Spills then emits no step. StatementExits walks T's storage initializers; LocalLifetimes.MayThrow is coarser, deciding by type only. A class default is emitted as a factory call. The wrong order follows from reading; I did not run it.
- (w5) HasOperandEffect and MayStore never look inside patterns, so a getter run by an `is` or switch pattern is not counted, while RunsCode, PlaceReads and StatementExits count it. — evidence: Source/Mist/Backends/CSharpTranspiler/Emitter/UnitHoisting.Operands.cs:54; Source/Mist/Backends/CSharpTranspiler/Emitter/UnitHoisting.Operands.cs:68; Source/Mist/Backends/CSharpTranspiler/Emitter/UnitHoisting.ArgumentClones.cs:114 — second reader: **confirmed**. Both helpers recurse only through Operands(), which yields the scrutinee for `is`, and the scrutinee plus arm operands for a switch, never subpatterns. PlaceReads and StatementExits count pattern getters. RunsCode counts them only when the getter is not flagged auto. Whether Stage 5 admits the example programs was not checked.
- (w5) MayStore, HasOperandEffect and RunsCode ignore the user ToString run by interpolation and string `+`, while PlaceReads.MayChange, FormattingCallbacks and PurityJudge count it. — evidence: Source/Mist/Backends/CSharpTranspiler/Emitter/UnitHoisting.PlaceOperands.cs:87; Source/Mist/Backends/CSharpTranspiler/Emitter/UnitHoisting.ArgumentClones.cs:183; Source/Mist/Backends/CSharpTranspiler/Emitter/UnitHoisting.EmptySpreads.cs:86 — second reader: **confirmed**. None of the three lists interpolation or a string `+` with a null Operator; two only recurse into the hole or operand expressions. PlaceReads.MayChange follows FormattingCallbacks.Sites to the formatters, and PurityJudge judges both forms. Compound assignment is still counted by MayStore and HasOperandEffect as a write. Whether such a ToString passes Stage 5 was not checked.
- (w5) BodyEmitter.IsPlainRead looks through an implicit conversion without checking for a user operator, while HasOperandEffect, MayStore and ReadsAgain do check. — evidence: Source/Mist/Backends/CSharpTranspiler/Emitter/BodyEmitter.SlotValues.cs:606; Source/Mist/Backends/CSharpTranspiler/Emitter/BodyEmitter.CaptureLocals.cs:234; Source/Mist/Backends/CSharpTranspiler/Emitter/BodyEmitter.BoundCalls.cs:157 — second reader: **confirmed**. IsPlainRead recurses into the operand of every ImplicitConversionExpression without reading Operator, though the node carries the user operator called. HasOperandEffect, MayStore and ReadsAgain all test it. Evaluates and SlotBindings rely on IsPlainRead. Whether the front end accepts the example shapes, or the operator actually runs twice, was not checked.
- (w5) RunsGetter and RunsCode say an abstract type's `get;` property runs no code because it is flagged auto, while PatternCalls.GetterOf and PlaceReads.Answers count its implementations. — evidence: Source/Mist/Backends/CSharpTranspiler/Emitter/BodyEmitter.SlotSubpatterns.cs:85; Source/Mist/Backends/CSharpTranspiler/Emitter/UnitHoisting.EmptySpreads.cs:90; Source/Mist/ProgramModel/Construction/Members/PropertyBuilder.cs:126 — second reader: **partly**. Holds for property subpatterns: a bodyless abstract getter is built auto, so RunsGetter and RunsCode skip it. But RunsCode still counts an ordinary member access to it. PatternCalls.GetterOf returns the declared property whatever its kind; it does not look up implementations. Only PlaceReads.Answers does. StructWrites' ByMember/ByGetter difference is real.
- (w4) UnitHoisting.RunsCode does not count a list pattern's Count or indexer read, while PlaceReads, StructWrites and StatementExits do. — evidence: Source/Mist/Backends/CSharpTranspiler/Emitter/UnitHoisting.EmptySpreads.cs:86; Source/Mist/Backends/CSharpTranspiler/Emitter/UnitHoisting.EmptySpreads.cs:82; Source/Mist/Backends/CSharpTranspiler/Emitter/BodyEmitter.OrderedReads.cs:31 — second reader: **confirmed**. RunsCode has no ListPattern case, and BodyWalker yields only the pattern's elements, so its Count or indexer read never appears as another counted node. The other three use PatternCalls.Of. ChangesLater also asks StructWrites.To, but that covers only patterns testing the same struct local. Reached from tuple scrutinees; the example was not compiled.

### d_q_place

I read about 55 helpers in the C# backend and Stage 5. They answer four questions that look like one:

- G1: is this a storage location that can be passed by ref?
- G2: can this be written twice without running anything twice?
- G3: can this location be found again after an await, or what must be saved?
- G4: does this path start at a call, property or indexer that returns by reference, or name an owned place?

Each question has several hand-written node lists, and none is the shared definition.

Two differences look able to change program output:

- BodyEmitter.IsPlainRead treats an implicit conversion as a plain read even when it calls a user-defined operator. An operator call used to close a dependent slot can then be skipped or written twice.
- The capture-ordering code (Place and RunsInPlace) keeps only ref-returning calls in place. A struct receiver reached through a ref-returning property falls into the arm that saves it in a temporary, so a mutating call would write to the copy.

A third group is packed fields. StorageLocations.NotALocation says a packed field is not a location. LenderStorage has no such check, and IsDirectLocation asks LenderStorage first.

The remaining differences mostly cause refusals, extra copies or extra temporaries. Several are already guarded by callers, and I say so where I traced it.

Everything here comes from reading. Nothing was built or run, so no wrong output was observed. Where I did not confirm that Stage 5 accepts the program shape, reach is marked unknown.

Heaviest claims:

- (w5) BodyEmitter.IsPlainRead treats every implicit conversion as a plain read, including one that calls a user-defined operator, while UnitHoisting.IsStable accepts no conversion and ConstructionLowering.ReadsAgain accepts only Operator: null. — evidence: Source/Mist/Backends/CSharpTranspiler/Emitter/BodyEmitter.SlotValues.cs:606; Source/Mist/Backends/CSharpTranspiler/Emitter/UnitHoisting.cs:281; Source/Mist/Backends/CSharpTranspiler/Lowering/ConstructionLowering.MarkedSources.cs:59 — second reader: **partly**. The helper mismatch holds: IsPlainRead never looks at Operator, IsStable lists no conversion, and ReadsAgain needs Operator: null. But it is not 'every' conversion: IsPlainRead recurses, so the operand must be a local, field, this or a field path on one. Slot binding can select a user operator. Whether Stage 5 admits the example was not checked.
- (w4) The capture-ordering helpers Place and RunsInPlace treat only a ref-returning InvocationExpression as something to leave in place, while LocationResult and ReturnsLocation also include ref-returning properties and indexers. — evidence: Source/Mist/Backends/CSharpTranspiler/Emitter/BodyEmitter.CaptureSequence.cs:217; Source/Mist/Backends/CSharpTranspiler/Emitter/BodyEmitter.CaptureSequence.cs:243; Source/Mist/Backends/CSharpTranspiler/Emitter/BodyEmitter.CaptureSequence.cs:271 — second reader: **partly**. True for ref properties: in Place a value receiver falls to the ordinary step at line 243, and RunsInPlace returns false. Overstated for indexers: Place handles IndexExpression separately, stepping only its receiver and index, never the whole element, so it is not copied; it just gets no InPlace marker. Whether a valid program reaches the property copy was not confirmed.

### d_q_writes

The question "what storage does this modify" is answered by about 60 helpers in the backend and Stage 5, in nine groups. All results come from reading; nothing was compiled or run.

Three separate walkers answer "does this member write its own struct": StructWrites, AsyncReceiverWrites (both Stage 6) and ValueWrites (Stage 5). They disagree on extension members, members with no body, ref-returning calls and nested patterns. The strongest finding is there: StructWrites recognises only `this`, but an extension's receiver is a named local. A struct member that changes itself through an extension is therefore judged harmless, and the emitter leaves the selected struct as a C# value, so the write goes to a copy.

Three lists answer "may this expression run code that stores". Two of them (MayStore, HasOperandEffect) never see getters run by patterns; RunsCode and PlaceReads.Run do.

The smallest question, "which expression does this node assign", is written out at least 14 times. Some copies open tuple targets and some do not; some include ref and out arguments and some do not.

Other differences: hosted constructor arguments count only method calls as receiver writes; `?.` lends its payload to calls but no matching rule was found for getters; one pattern check looks at only one level of nesting.

Some differences look harmless: MIST0268 is documented as refusing the ref-return case, and suspending compound accessors are refused. Those are weighted 1.

Whether each shape survives Stage 5 and gives wrong output still needs an executed program.

Heaviest claims:

- (w5) StructWrites judges a struct member that changes itself through an extension method or extension property as not writing, while AsyncReceiverWrites and ValueWrites both follow the extension's receiver. — evidence: Source/Mist/Backends/CSharpTranspiler/Lowering/StructWrites.cs:78; Source/Mist/Backends/CSharpTranspiler/Lowering/StructWrites.cs:118; Source/Mist/Backends/CSharpTranspiler/Lowering/StructWrites.cs:122 — second reader: **partly**. Holds for extension methods and extension getters: they are pushed and walked with local null, and the named receiver local never matches in Owns. Assigning to an extension property on this does count as a write (Stores). AsyncReceiverWrites follows the receiver by its inferred Borrowed level on owned value types, not by walking the body. Not executed.
- (w4) MayStore and HasOperandEffect do not count a user getter run by a pattern as code that may store, while RunsCode and PlaceReads.Run do. — evidence: Source/Mist/Backends/CSharpTranspiler/Emitter/UnitHoisting.PlaceOperands.cs:87; Source/Mist/Backends/CSharpTranspiler/Emitter/UnitHoisting.PlaceOperands.cs:48; Source/Mist/Backends/CSharpTranspiler/Emitter/UnitHoisting.ArgumentClones.cs:183 — second reader: **confirmed**. Both helpers recurse only through Operands, which yields the scrutinee for a pattern test, and the scrutinee, guards and results for a switch, never the patterns. RunsCode names PropertySubpattern with a non-auto getter; PlaceReads.Run covers property subpatterns and list patterns. RunsCode itself ignores list patterns. Runtime effect not checked.
- (w4) HostedArguments counts only an instance method call as a write to a constructor parameter's struct, while StructWrites also counts getters, indexers, clones and getters run by patterns. — evidence: Source/Mist/Backends/CSharpTranspiler/Emitter/HostedArguments.cs:55; Source/Mist/Backends/CSharpTranspiler/Emitter/HostedArguments.cs:48; Source/Mist/Backends/CSharpTranspiler/Emitter/HostedArguments.cs:29 — second reader: **partly**. The gap is real: WrittenReceivers matches only instance InvocationExpression, so getters, indexers, clones and pattern getters are missed, while StructWrites.Run follows them. But 'only' is overstated: Written also counts assignments, compound assignments, exchanges, and ref or out arguments through UnseenWrites.Stores. Whether Stage 5 refuses such a getter was not checked.
- (w4) WritesTestedCopy looks only at the getters named directly in a property pattern, while NarrowedWrites also follows nested property patterns. — evidence: Source/Mist/Backends/CSharpTranspiler/Emitter/BodyEmitter.ObservedArms.cs:126; Source/Mist/Backends/CSharpTranspiler/Emitter/BodyEmitter.ObservedArms.cs:130; Source/Mist/Backends/CSharpTranspiler/Emitter/BodyEmitter.ObservedArms.cs:105 — second reader: **confirmed**. WritesTestedCopy's PropertyPattern case checks only its own subpatterns' getters and never descends into them; NarrowedWrites recurses. However, NarrowedWrites reports a getter only once some enclosing pattern has narrowed the type, so in the claim's un-narrowed example neither reports the nested getter. The wrong-output effect was not established.
- (w4) A writing getter reached through `?.` has no rule that lends the stored payload, while a method reached through `?.` does. — evidence: Source/Mist/Backends/CSharpTranspiler/Emitter/BodyEmitter.ConditionalCalls.cs:34; Source/Mist/Backends/CSharpTranspiler/Emitter/BodyEmitter.ConditionalCalls.cs:46; Source/Mist/Backends/CSharpTranspiler/Emitter/BodyEmitter.SelectedReceivers.cs:78 — second reader: **confirmed**. LendsConditionalReceiver takes only InvocationExpression, and LendsPropertyReceiver requires IsConditional false. The other emitter users of the payload-lending helpers found by search handle calls or field chains. An ordinary conditional getter reaches EmitMemberAccess and is written with plain '?.'. Earlier special cases and a possible Stage 5 refusal were not fully traced; nothing executed.

### d_q_await

The backend has no single answer to "does this suspend". The program model has no await node, so nine separate walkers each work out where C# awaits will appear: ContainsAwait, AwaitsAtExit, EvaluatedAwait with DeferredAwaits, LoweredAwait, NeedsAwait, RequiresAwait, AsyncReceiverLoans.Suspends, ReferenceReceivers.Suspends and ReleasesTask. They disagree on which await sources count, which nested bodies stop the walk, and whether an assignment target's getter runs. Several answers also depend on threadstatic state (blockingAwaits, awaitsCleanup) that a helper may not check.

The most serious differences are between the pass that decides whether a method becomes C# async and the emitter that writes `await`. By reading, a sync method whose only awaited task is a local declared inside a `for` body or an `else if` body is not made async, yet its body gets `await t;`. The nested-block walk in DropInsertion handles neither shape. `while`, `foreach`, `if` and plain `else` are handled.

Second is `async <expression>` over a non-task operand: the lambda is made async only by NeedsAwait, which ignores releases that await.

The remaining differences mostly cost an unnecessary copy or refuse a valid program.

Many of the 81 name-matched candidates do not ask this question: about 20 write text, report errors, or concern unit results. Three "IsSuspending...Selection" helpers contain no await test.

Everything here comes from reading source. Nothing was compiled or run, so each predicted C# outcome needs a probe before it is treated as a confirmed bug.

Heaviest claims:

- (w5) DropInsertion.Nested skips an 'else if' branch, so AsyncCallGraph.ReleasesTask does not make the method async, while the emitter writes an await for a task held by a local in that branch. — evidence: Source/Mist/Backends/CSharpTranspiler/Lowering/DropInsertion.cs:490; Source/Mist/Backends/CSharpTranspiler/Lowering/DropInsertion.cs:463; Source/Mist/ProgramModel/Construction/Binding/StatementBinder.cs:500 — second reader: **confirmed**. Nested yields ElseBranch only when it is a Block, while the binder produces an IfStatement. The emitter walks the else-if body, gets AtExit from the initializer fallback, and Completion writes `await t;` because blockingAwaits is false. The binder records task drops only for calls to Drop, so it does not promote the method either. By reading; not compiled.
- (w5) DropInsertion.Nested has no ForStatement case, so a task held by a local in a 'for' body does not make the method async, while the emitter writes an await for it. — evidence: Source/Mist/Backends/CSharpTranspiler/Lowering/DropInsertion.cs:490; Source/Mist/Backends/CSharpTranspiler/Lowering/DropInsertion.cs:472; Source/Mist/Backends/CSharpTranspiler/Lowering/AsyncCallGraph.cs:40 — second reader: **confirmed**. Nested has no ForStatement case, so ReleasedBindings misses the body. EmitLoop emits that body through EmitBlock, and the unfollowed task gets a plain await. One detail is overstated: an initializer task the plan does not follow is missed by promotion, but the emitter writes no release for it either. By reading; not compiled.
- (w4) AsyncLifts.NeedsAwait ignores values whose Drop is async, while the emitter can write an await for their release inside the lifted lambda. — evidence: Source/Mist/Backends/CSharpTranspiler/Lowering/AsyncLifts.cs:8; Source/Mist/Backends/CSharpTranspiler/Emitter/BodyEmitter.cs:1264; Source/Mist/Backends/CSharpTranspiler/Emitter/BodyEmitter.cs:548 — second reader: **confirmed**. NeedsAwait never looks at drops of temporaries. A fresh receiver makes EmitScopedLift run EmitOwning, whose releases ask AwaitsHeldDrop. The lift resets only blockingAwaits, so awaitsCleanup stays true from the async method and an await can be written. When that check is false, OwedDrop uses the enclosing owed list instead. By reading; not compiled.

### d_tests_a

I read 40 files spread evenly over the first 384 of the 768 test files (some long files only in part, classified from their assert lines). They hold about 555 of that half's roughly 5,320 cases.

Assertion styles, weighted by cases and classified by hand:
- exact emitted text: about 28%
- text fragment: about 35%
- decision (boolean, object, name or diagnostic): about 37%
- compiled C# symbol binding: 2 cases
- program behaviour: none in the sample

Tests mostly build bound-tree nodes by hand and call internal routines. In the whole half, about 25 cases (0.5%) sit in files that mention the whole emitter or driver. About 61% sit in files that open or reset backend static state.

What breaks:
- Same text, different internals: text assertions stay valid, but the calls to printers and `Enter` scopes stop compiling wherever signatures change.
- Different text, same behaviour: up to about 63% of cases are exposed, and nothing in the sample checks behaviour as a backstop.
- Moving decisions into a new stage or lowered form: the decision third breaks, and printer tests need new inputs.

Shares are estimates; expect roughly 10 points of error.

Heaviest claims:

- (w5) About 63% of sampled cases assert on emitted C# text (about 28% exact, 35% fragment), so changing the shape of the output while keeping program behaviour can break most of them. — evidence: Test/Mist.Tests/Backend/AncestorPatternEmissionTests.cs:155; Test/Mist.Tests/Backend/ClosedCarrierPatternTests.cs:28; Test/Mist.Tests/Backend/AsyncLoanEmissionTests.CarrierLeases.cs:56 — not second-read.
- (w5) Essentially no sampled test checks the behaviour of a compiled program, so these tests cannot show that a text-changing restructure preserved behaviour. — evidence: Test/Mist.Tests/Backend/CallableOverloadRoslynBoundaryTests.cs:84; Test/Mist.Tests/Backend/CallableOverloadRoslynBoundaryTests.cs:90; Test/Mist.Tests/Backend/ErasedNamespaceImportEmissionTests.cs:49 — not second-read.
- (w5) Hand-opened or hand-reset thread-static state is part of the test contract: about 61% of the half's cases (69% of sampled ones) are in files that do it. — evidence: Test/Mist.Tests/Backend/ConvertedViewCopyTests.Opened.cs:189-191; Test/Mist.Tests/Backend/AsyncOperatorTests.cs:81; Test/Mist.Tests/Backend/ClosingPropertyEmissionTests.cs:514 — not second-read.
- (w4) Tests bind to internal static routines and scope classes, not to a whole-program entry: only about 25 of the half's roughly 5,320 cases are in files that mention CSharpEmitterV2 or CompilerDriver. — evidence: Test/Mist.Tests/Backend/PropertyPatternEmissionTests.cs:203-211; Test/Mist.Tests/Backend/AsyncLoanEmissionTests.cs:634-650; Test/Mist.Tests/Backend/ConvertedViewCopyTests.Opened.cs:204-208 — not second-read.
- (w4) The same printing routine gives different output depending on which ambient scopes are open, and tests assert both results, so a unit test's expected text can differ from what a whole-program emit writes if the test omits a scope. — evidence: Test/Mist.Tests/Backend/ChainGuardTests.cs:205-212; Test/Mist.Tests/Backend/ClosingPropertyEmissionTests.cs:110-119; Test/Mist.Tests/Backend/DelegateCeilingSpelledTests.cs:163-174 — not second-read.
- (w4) Printer tests construct frontend bound-tree nodes by hand and hand them straight to the printer, so inserting a lowered representation between the two would require rewriting their inputs even if the output were identical. — evidence: Test/Mist.Tests/Backend/AsyncBlockTaskArgumentTests.cs:49; Test/Mist.Tests/Backend/BoundCloneEmissionTests.cs:57; Test/Mist.Tests/Backend/GuardedPackTuplePatternTests.cs:42 — not second-read.

### d_tests_b

I sampled 40 of the 384 files in the second half of the list: 731 case rows of about 5,998 Fact and InlineData rows (12%). By case, 20% compare emitted text exactly, 37% check fragments, 43% check a decision (bool, enum, diagnostic, name list, or that the output compiles) and 0.3% check runtime behaviour. The last 2 cases exercise a runtime library type; no sampled case runs a compiled program. Without the two largest files the split is 19 / 47 / 33 / 0.4.

Tests bind below the whole-program entry. They hand-build ProgramModel nodes, call static printing routines (BodyEmitter, TypeNameEmitter, TypeEmitter, MethodEmitter) or Lowering decision classes, and often open ambient scopes themselves. About 79% of sampled cases are in files that open at least one scope by hand. SlotRoutes, LifetimeLowering and UnionSpecialization are the most common across the half.

Same emitted text from different internals: assertions still hold, but test code would need rebinding wherever static signatures, scope types or input node types change. Different C# with the same program behaviour: the 20% exact cases break wherever the text they cover changes, much of the 37% fragment share too, and negative fragment checks can pass without proving anything. Decision cases mostly survive a text change, but break if the decision class is merged, moved or removed.

Heaviest claims:

- (w5) Sampled cases split about 20% exact text, 37% text fragment, 43% decision and under 1% behaviour, so about 57% are pinned to the spelling of the emitted C#. — evidence: Test/Mist.Tests/Backend/ResourceTransferEmissionTests.cs:61; Test/Mist.Tests/Backend/ValueRouteEmissionTests.cs:47; Test/Mist.Tests/Backend/SlotAnchorEmissionTests.cs:38 — not second-read.
- (w5) Tests reproduce the emitter's ambient setup by hand, so each test depends on knowing which static scopes a given routine reads. — evidence: Test/Mist.Tests/Backend/PassedClosingTests.cs:146; Test/Mist.Tests/Backend/SlotCallSuspendedLocationTests.cs:246; Test/Mist.Tests/Backend/ZeroedClosingWitnessTests.cs:174 — not second-read.
- (w5) A restructure that changes the C# but not program behaviour breaks exact and many fragment tests, and nothing in the sample would confirm the new C# behaves the same. — evidence: Test/Mist.Tests/Backend/ResourceTransferEmissionTests.cs:61; Test/Mist.Tests/Backend/SuspendedLocationEmissionTests.cs:47; Test/Mist.Tests/Backend/UnitResultBlockLambdaEmissionTests.cs:34 — not second-read.
- (w4) Tests mostly bind to individual static printing routines and Lowering classes, not to a whole-program emit entry. — evidence: Source/Mist/Backends/CSharpTranspiler/Emitter/BodyEmitter.cs:2555; Source/Mist/Backends/CSharpTranspiler/Emitter/BodyEmitter.cs:1000; Source/Mist/Backends/CSharpTranspiler/Emitter/BodyEmitter.cs:582 — not second-read.
- (w4) A restructure that keeps the emitted text but replaces static state or static entry points keeps the assertions valid but requires rewriting the arrange code of most text and decision tests. — evidence: Test/Mist.Tests/Backend/SlotAnchorEmissionTests.cs:44; Test/Mist.Tests/Backend/PackedProjectionEmissionTests.cs:231; Source/Mist/Backends/CSharpTranspiler/Emitter/BodyEmitter.cs:2641 — not second-read.
- (w4) The decision share (43%) is bound to the names and signatures of specific backend classes, so it survives text changes but not moving or merging those decisions. — evidence: Test/Mist.Tests/Backend/UnknownClosingCopyTests.cs:58; Test/Mist.Tests/Backend/TaskHandoverTests.cs:55; Test/Mist.Tests/Backend/StructClosureNestedTypeTests.cs:47 — not second-read.
- (w4) Emitter tests feed hand-built ProgramModel expression and statement nodes straight into the printer, so inserting a lowered form between the program model and printing would invalidate their inputs. — evidence: Test/Mist.Tests/Backend/NegationEmissionTests.cs:49; Test/Mist.Tests/Backend/PackedProjectionEmissionTests.cs:232; Test/Mist.Tests/Backend/RelevantWithCleanupTests.cs:29 — not second-read.

### d_gen_limits table

| Obstacle | How it is handled today | Evidence |
|---|---|---|
| Recursion with ever-larger type arguments | Refused only for copied declarations (MIST0027) and packs (MIST0678). Uncopied generics are not checked | Lowering/SpecializationGrowth.cs:18-50; Lowering/PackWidthGrowth.cs:12-60; BackendDiagnostics.cs:283-291 |
| Body means something else at concrete types in C# | Optional copies are dropped if any body could change meaning. Copies forced by a union are always made | UnionSpecialization.ClosedBodies.cs:22-35; UnionSpecialization.CopiedBodies.cs:21-44 |
| Generic member called through an abstract | One C# generic interface method. If copied, slot and all answers are copied together for the same arguments | DispatchedMethods.cs:57-109; UnionSpecialization.Dispatch.cs:14-48, 80-84 |
| Default-bodied generic slot declared by a .NET contract | The join is abandoned | DispatchedMethods.cs:83-103 |
| .NET generic types used by Mist (List, Func, Task, IEnumerable) | Spelled as the CLR generic. Mist arguments are passed as closed types | ClrSpelling.cs:21-53 |
| Runtime code needing one open definition | Unknown tests compare generic definitions, or list copies. The clone helper uses MakeGenericType on IClonable | UnknownClosings.cs:111-117, 269-285; GenericCloneEmitter.cs:70-80 |
| C# project naming a Mist generic | Works for uncopied generics. Copied ones have only generated names, and only for closings that build used | TypeEmitter.Declarations.cs:77-100; csharp-and-assembly-references/requirements.md:212-219 |
| Type name visible in output | Pinned by four baseline lines. Optional copies are refused if the name could be seen | AllFeaturesV2.out:2307-2310; UnionSpecialization.CopyNames.cs:16-36 |
| Test or view over `unknown` | Nominal base or `dynamic`. Copied declarations keep `dynamic` | SlotBases.cs:18-35; UnionSpecialization.cs:139-146 |
| Values known only at run time | One C# type with a hidden value. Copies leave that slot open | SlotRoutes.cs:15-32; UnionSpecialization.cs:46-53 |
| Static storage per closing | CLR gives it for generics. Holder table for run-time values. Copy for some `unknown` closings | generics-type-arguments/requirements.md:148-156; ClosingStatics.cs:7-12; StaticHolders.cs:13-25 |
| Private or protected type arguments | Copies are moved, access is widened, or a C# parameter is kept | CopyVisibility.cs:11-33; NestedUnionPlacement.cs:11-60; ConfinedParts.cs:9-37 |
| Members that become identical at a closing | Renamed program-wide. Some indexer, factory and default cases remain | OverloadNames.cs:256-267; runtime-dependent-values/design.md:2165-2212 |
| Closings C# treats as one type | Tuple-name variants share a copy. Other cases block optional copies | UnionSpecialization.TupleNames.cs:9-14; UnionSpecialization.ClosedBodies.cs:26-29, 86-98 |
| Copy names can clash | Sanitized name is the identity; clashes are not detected (by reading only) | UnionSpecialization.cs:884-925, 1094-1102 |
| Packs copied by width, not by closing | Deliberate; element types stay C# generic | MonomorphSet.cs:10-20 |
| Spec wording | Requires C# generic syntax. No spec found forbids per-closing emission | generics-type-arguments/requirements.md:172-184 |

File names without a folder are under Source/Mist/Backends/CSharpTranspiler/Lowering or Emitter.

### d_switch table

File names are under `Source/Mist/Backends/CSharpTranspiler/Emitter/`; `BE.` stands for `BodyEmitter.`

| Path | Chosen when | Emits | Lines |
|---|---|---|---|
| 1. Value switch, `EmitSwitch` | Switch stands as an expression and UnitHoisting did not lower it; also used for construction values | C# switch expression; dispatches on `true` or a declaration chain when the subject must be tested in place | BodyEmitter.cs:2513-2543; called at 1528 and BE.Construction.cs:259 |
| 2. Lowered switch, `ConditionalLowering.EmitSwitch` then `EmitSwitchArms` | UnitHoisting.cs:407-416: owns something, discarded at the root, conditional release, or an operand needs statements | Result local or ref/loan target, then one of paths 3-6 | ConditionalLowering.cs:369-406; BE.SwitchArms.cs:76-133 |
| 3. If chain, `SwitchObservationsFlow` | No handoff; not blocking; ref struct subject; an awaiting guard; no owned binding from the first awaiting arm on; every read can be stored | `if` per arm over seen/value cells, a resume label per awaiting arm, goto done | BE.ObservedSwitchArms.cs:38-249; BE.SwitchObservationFlow.cs:5-96 |
| 4. Sequential arms, `EmitSequentialArms` | Handoff, or a guard owns a binding, or guard helpers cannot be planned; also from path 7 | One single-case C# switch per arm, optional `available` bool, try/finally, goto done, throw at the end | BE.PatternOwners.cs:486-749 |
| 5. Deferred tail, `DeferredSwitchTail` | Not blocking; a guarded arm owns a ref struct binding; some guard awaits; one of five sub-plans fits | Two C# switches joined by goto, plus saved locals, a bool selector, recording local functions or a projected tuple | BE.DeferredSwitchTail.cs:17-289; BE.DeferredMemberSwitch.cs:13-148; BE.MatchedMemberProjection.cs:16-151; BE.DeferredPatternReads.cs:11-194 |
| 6. Native switch, `EmitNativeArms` | Everything else from path 2 | C# switch statement; optional guard helper functions, pending-release selector, and labels for awaiting results outside the stack scope | BE.SwitchArms.cs:140-348; BE.PendingPatternReleases.cs:10-161 |
| 7. `ConditionalLowering.EmitArms` | Switch captured before an await, or in an initializer that acquires a receiver | Its own copy of the native switch, or path 4 if it owns or a guard needs statements | ConditionalLowering.cs:408-446; callers BE.SuspendedSelections.cs:113, BE.InitializerPaths.cs:116 |
| 8a. `EmitLocationSelection`, conditional form | Switch passed by reference, or selecting a loan, cell, delegate or tag (8 callers) | Nested `? :` or `? ref :`, ending in NoMatchingLocation or a throw | BE.SwitchLocations.cs:68-154 |
| 8b. `EmitObservedSelection` | As 8a, with at least two arms observing a member, not tested arm by arm, and bindings that can be carried | One C# switch giving the arm number, then conditionals on it | BE.SwitchLocations.cs:80-100, 161-257 |
| 9. `SwitchGuardValue` | A switch inside another arm's guard owns call results and cannot be lifted to a helper method | C# switch expression with a pending-release selector and result-returning release functions | BE.SwitchGuardValue.cs:14-217 |
| Tag wrapper: `SelectedPatternStorage` | The subject is itself a switch over repeatable locations | Integer tag or owner cell from path 8, then a ref conditional on the tag | BE.SelectedPatternStorage.cs:73-148 |
| Tag wrapper: `SuspendedSelection.CaptureChoice` | A selected location must survive an await | `int tag`, set inside path 7, then a ref conditional at the call | BE.SuspendedSelections.cs:93-132 |
| Guard helper, `SwitchGuardMethod` | A guard needs statements only because of owned call results | Local function, or an immediately invoked (async) lambda | BE.SwitchGuardMethod.cs:37-319 |
| Pattern: native | Default | C# pattern text plus appended side conditions | BodyEmitter.cs:2337-2452, 2668-2797 |
| Pattern: located | The test writes the subject, or a struct getter runs beside a slot, or reads must be in place | Boolean chain on a live location | BE.LocatedPatterns.cs:88-364 |
| Pattern: observed | Repeated member reads that C# would not share | Boolean chain over seen/value cells | BE.SwitchObservations.cs:17-418; BE.ObservedArms.cs:25-41 |
| Pattern: boolean composition | A not/or contains a test with no C# pattern form | `&&`, `\|\|`, `!` over sub-tests | BooleanPatternConditions.cs:153-207 |
| Pattern: union carrier | The subject is a non-optional union the pattern does not decide directly | Carrier property pattern, or a boolean per entry | BE.UnionPatterns.cs:18-247 |
| Pattern: owned `is` | An `is` test takes ownership of the value | `(x is P && Bound(x, out name) && !(flag = false) && (own = true))` | BE.PatternOwners.cs:386-427 |
| If with owners | An `if` condition owns pattern bindings | Five shapes: plain, goto skip, if/else, goto failed, nested | BE.PatternOwners.cs:17-122 |
