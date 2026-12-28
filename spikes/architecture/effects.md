| What | Where | How many | What would replace it |
|---|---|---|---|
| Purity rejects a context the caller explicitly supplies | `PurityJudge.Calls.cs:107–116,158`, `PurityInference.cs:432` vs `ContextCalls.Sites.cs:86` | 3 ways of comparing context keys, 1 reproduced false refusal | Use the keys already closed by binding and the same comparison everywhere |
| Each reader decides which operations run | `PurityJudge.cs:176`, `ReadonlyInference.cs:203`, `Rules/ReadonlyAnalyzer.cs:162`, `ContextCalls.Sites.cs:37`, `Refinements/FieldEffects.cs:33` | 23, 16, 18, 16 and 6 branches respectively, including non-call work. 4 ways to identify a read in the first 4 readers | Describe the accesses and calls at a source site once. Give each rule its own test of those facts |
| Purity reconstructs cleanup from pieces of the lifetime plan | `PurityJudge.Exits.cs:69–325` | 17 places produce an exit, 44 case changes in the history below | Publish the releases, sites and reachability from the plan |
| Different walks follow a receiver through a pattern | `PurityJudge.Reads.cs:373`, `Rules/ReadonlyConstrainedReceivers.Patterns.cs:26`, `Rules/ReadonlyLocalReceivers.Implicit.cs:15` | 7 pattern cases, 6 pattern cases and a separate scrutinee handoff. 336 cases to review | Pass the path to the part read, with copy and reference boundaries |
| Purity and context each find implementations | `PurityInference.Abstract.cs:18`, `ContextCalls.Sites.cs:213`, `Rules/ContextAnalyzer.NativeFills.cs:19` | 3 selection paths, 89 cases to review | Publish which member and accessor fills each closed slot |
| Much of the test count follows values through other code | `Rules/ReadonlyAnalyzer.Handling.cs:14–71` | 368 cases for 5 reports including their admissions | Keep the handling analysis. Test its answers separately from how the analyzer reports them |

## What the ratio measures

I read `0afa3276c87148052655caf60382d25e0a147c84`. Paths below start in `Source/Mist/ProgramAnalysis` for source and `Test/Mist.Tests/ProgramAnalysis` for tests.
The [inventory](effects.tsv) gives the class, method, case count, tier and exact attribute lines for each decision. Numbers stand for `MIST` diagnostics, including the cases that allow the operation.
The compiler has **33 diagnostic names** in this slice. I estimate **44 distinct questions covered** within the requested test names, counting each covered diagnostic and each separately tested answer once. This groups tests by purpose. It sets no target suite size. For example, a mutable getter and an impure conversion can both fail a call check, but the compiler has to select the right callee first.

| Tests by filename | All cases | Effects | What the difference covers |
|---|---:|---:|---|
| Context | 142 | 111 | Contextual typing, storage failure, lifetime and slot facts |
| Field | 135 | 60 | Field loans, lifted return facts and writes through aliases |
| Purity | 571 | 506 | Includes binder, ownership, conformance and runtime type tests in mixed fixtures |
| Readonly | 1,338 | 1,305 | Position decisions, addressability and type changeability |
| Total | 2,186 | 1,982 | 204 with another primary owner |

That is **1,982 cases for 6,204 nonblank lines** including comments and braces, about 32 cases per 100 lines.
The prefix scan covers 73 classes and 602 methods. The effects rows come from 65 classes and 543 methods.
The raw count is 249 facts and 1,937 inline rows across 353 theories. These are source counts, with no expansion of loops or helper calls inside a case.
For example, `ReadonlyConstrainedReceiverTests.cs:152–162` tries six forms in a single fact.
The effects cases have 347 Tier 1, 1,622 Tier 2 and 13 unclassified. The full prefix sample has 411 Tier 1, 1,757 Tier 2, 5 Tier 3 and the same 13 unclassified.
All 13 are `ReadonlyContextDecisionTests`. Its `Analyse` builds a model and runs analysis (`:252–259`). Its name does not establish a unit tier.

I leave `Content` and position rules to rules, `Handling`, `Origins` and lifetime machinery to ownership, fact propagation to proofs and binding to model. The TSV labels those primary assertions `Other`. I keep cases asserting an effects result through another rule, such as `FieldFactRetentionTests` and `ReadonlyReferenceSiteTests`.
`StructuredContextDecisionTests` and `StructuredContextRefusalTests` fall to rules by filename. I show their 142 cases as `Adjacent` so the declaration and availability rules do not look untested. They contribute nothing to the ratio.

### What gets repeated

* **689** cases concern readonly storage, receivers or bodies (`0207–0208`, `0251–0262`, `0687`). The largest single group here is `0253` with **194**. A parameter reached through a slice, a method result or a field still has the same restriction. `ReadonlyParameterReceiverTests.cs:231–255` varies all of these, but also includes genuine boundaries such as reading versus writing.
* **458** concern purity diagnostics (`0137–0143`), led by **177** call and **166** read cases. `PurityJudgeTests` is 150 of these. Its first three theories vary the promise of the *scope*, the *callee* and who owns the *receiver*. Changing the caller from pure to local changes whether it can call a local readonly method on a frozen receiver (`:39,99`). Keep that distinction.
* **368** are about retaining a readonly value under another name. `ReadonlyValueUseTests` contributes 134, `ReadonlyAmbientValueTests` 100, `ReadonlyFunctionRunTests` 93, `ReadonlyFunctionValueTests` 29 and `ReadonlyValuePromiseTests` 12. For example, linking a field to a parameter before a saved function runs differs from linking it after the run (`ReadonlyFunctionRunTests.cs:87–110`). Counting both as duplicate spellings would lose the ordering test.
* The remaining **401** test named answers and **66** test context diagnostics. `Infer` alone has **148**. In particular, `ReadonlyInferenceReachTests.cs:392–478` has to build assignments and indices to ask whether a getter ran. The reporting walk asks again in `ReadonlyGetterAndTriggerRefusalTests.cs:43–92`.
* The `PurityRoundThreeTests`, `PurityRoundFourTests` and `PurityRoundFiveTests` classes contribute **37, 53 and 55**. Of their 145 rows, 119 are effects, including 48 impure-call and 21 mutable-read cases. The other 26 include 20 ownership, 4 model and 2 rules cases. For example, `PurityRoundFiveTests.cs:191–211` inspects binding directly. `41f9a02ff` introduced the three rounds together. Their names do not show three separate fixes per case.
* I marked **129** rows in **18** methods `shape` where the same verdict or path rule is exercised through different forms. This conservative selection includes cases worth retaining. Examples include the 20 stable property-pattern reads in `PurityPatternReadTests:52–71`, the 7 mutable callees in `ReadonlyContextOperatorRefusalTests:36–42` and the 9 ways to carry a scrutinee in `ReadonlyLocalImplicitCallTests:82–90`. Keep a check for each distinct selection or source location even when its policy test can be shared.

## A wrong answer reproduced

In a fresh folder with `mist.toml` containing `name = "Effects"`, put this in `Program.mist`.

```mist
public class C
{
    public static pure T Get<T>() with T x { return x; }
    public static pure int Read() with int n { return Get<int>(); }
    public static void Main() { }
}
```

I built the CLI with `taskpolicy -a dotnet build Source/Mist.CLI/Mist.CLI.csproj --nologo` and ran `taskpolicy -a dotnet run --no-build --project Source/Mist.CLI -- build "$p" --quiet` with `p` set to that folder. The build of this program exited 1 at `(4,55)`.

> error MIST0138: Cannot read the ambient 'T' through 'Get' from pure method 'Read': it is an input the scope does not declare, so it can differ between calls; 'with T' on the scope would make it one.

Both controls exited 0 with no diagnostics. In one, remove only `pure` from `Read`. In the other, leave both pure, replace `T Get<T>() with T` with `int Get() with int` and call `Get()`.

`specs/structured-context/requirements.md:92–97,144` uses the exact resolved key. `../ProgramModel/Construction/Binding/Expressions/PostfixBinder.cs:332–338` records `int` in the call's `ContextTypes`. `ContextCalls.Sites.cs:86` uses it. `PurityJudge.Calls.cs:158` takes `ContextBindingsList` from the declaration instead, so `SameType` compares `T` with `int`. The declared input is present, as in the admitted `PurityRoundThreeTests` case `AContextTheScopeDeclares_IsOneOfItsInputs`. The advice to declare `T` names a type parameter outside `Read`. I verified only this call and its controls.

## Decisions and evidence

The test column gives **primary** cases by tier, written `tier × cases`. A dash before × means unclassified. `+` introduces adjacent coverage. The decision column is the lookup key in the TSV.
For mixed cases I use the main operation or assertion, including the corresponding refusal for a positive control. `Admit` holds shared controls for uses of readonly values. A row can assert several things, for example `ReadonlyStorageTests:229–230` checks both an inherited field and a property. Counted once under the field, it still exercises both.
`General` means the answer follows from facts carried in. `Shapes` means this function picks cases by form. `Mixed` means a policy is shared but its inputs are still collected by form.

### Purity, locality and promises

| Decision | Home and inputs | How | Tests |
|---|---|---|---|
| 0137 PureScopeWrites | `PurityJudge.cs:JudgeAssignment:314, JudgeLocalWrite:402, JudgeWrite:425`, `Rules/PurityAnalyzer.cs:JudgeAutoSetters:113` | Mixed. Returned reference first, then 8 targets at 324–372. Local readonly forbids writes even to own storage. Check captured bindings and automatic setters too | 2 × 62 |
| 0138 PureScopeReadsMutable | `PurityJudge.Reads.cs:JudgeStorageRead:285, JudgeFieldRead:65, JudgeLocalRead:216`, `PurityJudge.Calls.cs:JudgeContexts:239, JudgeChain:19`, `Rules/PurityAnalyzer.cs:Run:65, JudgeAutoSetters:117` | Mixed. Check stability, origin, later capture writes and ambient inputs. A view can retain external elements inside a stable field. `JudgeIndexRead:93` separates indexer, slice, intrinsic, value storage and ordinary element | 2 × 166 |
| 0139 PureScopeCallsImpure | `PurityJudge.Calls.cs:Admits:60, JudgeCall:380, JudgeFrozenReceiver:199, JudgeAllocation:346, JudgeChain:19`, `PurityJudge.cs:JudgeNode:174` | Mixed. Compare promise, scope and receiver. Allocation requires pure. The 23 labels include explicit calls, operators, comparisons, loops, formatting, patterns, `with` and async. Initializers and exit calls are added separately at 299 and 143 | 2 × 177 |
| 0140 LocalScopeReadsArgument | `PurityJudge.Reads.cs:JudgeStorageRead:292, RootArgument:308` | Mixed. Trace denied reads back to a parameter through 3 receiver forms (`PurityJudge.cs:558`) and 5 operand forms (`:321–330` in Reads) | 2 × 9 |
| 0141 PureScopeStoresUnowned | `PurityJudge.cs:JudgeStore:489`, `ReadonlyInference.cs:StoresUnowned:328,341`, `Rules/ReadonlyAnalyzer.cs:ReportStore:454` | Mixed. Compare source origin, unchangeability, slot ownership and initialization. Local may keep an input in its own non-owning slot. Readonly checks 3 ordinary target forms plus initializer fields | 2 × 30 |
| 0142 PureFunctionRequired | `Rules/PurityAnalyzer.cs:JudgeReference:301` | 6 checks. Impure method, frozen receiver, parameter loan or move, ambient input, static initialization, changed capture | 2 × 10 |
| 0143 DefaultNotConsistent | `Rules/PurityAnalyzer.cs:JudgeDefaults:353, JudgeEntry:369, JudgeDefault:389` | General. Run the pure judge without inputs over storage initializers and nested default entries. Wrap distinct causes | 2 × 4 |
| Storage | `PurityJudge.cs:IsValueStorage:96`, `PurityJudge.Reads.cs:SelectsCopy:74, JudgePattern:373, JudgeSubpattern:470` | Mixed. Field, backing field or raw index holding a value or optional. Carry separate storage and value origins through 7 pattern cases and 2 selected-copy forms | 1 × 6 |
| Format | `PurityJudge.Reads.cs:FormatsByType:23` | Mixed. 6 recursive type forms, newtype/function and enum cases, then the concrete type's intrinsic or CLR formatting contract | 1 × 7 |
| Promise | `PurityInference.cs:Of:104, AsWritten:109, Answer:228, PromiseWithoutBody:385, Bodiless:437`, `PurityInference.Settling.cs:Judged:65` | General settlement. Start optimistic, remove broken promises, remember a frozen receiver requirement, include written promises. Body discovery has 8 arms at 263–270. Auto getters distinguish stable storage from settable storage. `Rules/PurityAnalyzer.cs:JudgeProjectedDeclaration:181` keeps refusals common to all projections | 2 × 5 |
| Construct | `PurityInference.cs:KeepsAllocation:123, PublishConstructors:134`, `PurityInference.Roots.cs:RegisterConstructor:129, InstanceInitializers:88, ImplicitConstructorInitializers:109` | General. Publish retention and promise together. Include chain arguments and the initializers this constructor runs, excluding those delegated to a sibling | 2 × 11 |
| Slots | `PurityInference.Abstract.cs:AnswersTo:13, ImplementationsOf:18, RefusingCloneImplementation:62`, `PurityInference.cs:ThroughSlot:417`, `ContextCalls.Sites.cs:Answers:213, AccessorAnswers:230, PropertyAnswers:242, Reaches:280` | Mixed. Method, property and indexer answers use reached declarations, mappings, substitutions and signatures. Purity also includes possible synthesized drops, clone evidence and extra context requirements | 2 × 13 |
| Synthesized promises | `PurityInference.SynthesizedMembers.cs:Derived:16, CopyOf:43, Release:68, ReleaseStorage:128` | Mixed. Combine copied field promises through bases and subclasses. For release, distinguish open/task, Result, union and concrete values, checking disposable, declared and synthesized drops. Stop repeated or growing instantiations | Within Slots and 0139, no separate primary rows |
| Exit | `PurityJudge.Exits.cs:ScopeNodes:20, NestedExitScope:42, ExitDrops:57, ExitDropEffects:52, Moves:373` | Mixed. Keep lambdas, local functions and async blocks separate. 17 exit producers use lifetime, handoff and task facts. Fallback moves check return, invocation and construction. Only reached non-waits count for effects | 2 × 22, also 0139 and 0257 |

### Readonly bodies, storage and values

Here `RA` means `Rules/ReadonlyAnalyzer.cs`, `RI` means `ReadonlyInference.cs` and `RS` means `ReadonlyStorage.cs`.
`Local`, `Parameter` and `Constrained` mean `Rules/ReadonlyLocalReceivers.cs`, `Rules/ReadonlyParameterReceivers.cs` and `Rules/ReadonlyConstrainedReceivers.cs`. `Frame`, `Handling` and `Formatting` are the corresponding `Rules/ReadonlyAnalyzer.*.cs` files.

| Decision | Home and inputs | How | Tests |
|---|---|---|---|
| Infer | `RI:IsReadonly:43–76, Settle:112, Writes:168,201,239, UnprovenDependency:490, Roots:501`, `ReadonlyInference.Triggers.cs:Triggers:11` | Mixed. Walk dependencies or ask the current promise provider. 5 root cases, 16 node arms and 10 write-target arms. Check initializers, formatting, receiver ownership, access direction, chained construction and exits | 1 × 1, 2 × 147 |
| Frame | `Frame:For:14, JudgedHere:44, InsideReadonlyBlock:54, Deferred:61`, `RS:MemberOf:45, Defers:51, DeferredConstructorWrites:56` | Mixed. 4 root kinds, 3 deferred kinds. Purity owns pure and local readonly effects. Entering a block or deferred body suspends construction privilege | – × 11 and the specific reports below |
| Path | `Local:HeldBy:110, IsReadonlyLocal:150`, `Parameter:PathOf:25, LeftToReferenceRules:41`, `Constrained:ParameterOf:21, Constrained:31, LentBy:42`, `ReadonlyConstrainedReceivers.Patterns.cs:ReadsOf:17` in Rules | Mixed. Packed field, local, parameter and constrained value. Follow selected operands, returned references and views. A constraint follows stored parts, stopping at a separate object. `Reads:26` has 6 pattern arms | 1 × 57, 2 × 21 |
| 0207 ReadonlyVariableReassigned | `RS:Of:67, Hit:107`, `Local:WriteThrough:25` | Mixed. Follow value holders or the local receiver path. Check binding, receiver, borrowed extension and iteration status | 1 × 44, 2 × 19 |
| 0208 ReadonlyReferenceWritten | `RS:Hit:109, ReadonlyHit.Report:19` | General. Read `PositionDecision.ReadonlyReference` before checking the holder. Report at use | 1 × 3, 2 × 19 |
| 0251 FieldAssignedInReadonlyMember | `RA:JudgeAssignment:567,604`, `Frame:Constructs:94` | Mixed. Ordinary or backing field, owned holder, constructor privilege and setter exemption | 2 × 19 |
| 0252 FieldAssignedOnReadonlyParameter | `Parameter:WriteThrough:46`, `RA:JudgeExchange:462` | Mixed. Writable reference, field, raw index, call, ref result or path through view/call. Deduplicate exchanged roots | 1 × 2, 2 × 44 |
| 0253 ReadonlyParameterCallsMutable | `Local:MutableCall:35, KeepsReceiver:51, MutableGetter:63, MutableMember:97`, `Rules/ReadonlyLocalReceivers.Implicit.cs:MutableImplicitCall:31, MutableConstrainedReads:61, MutableFormatter:96` | Mixed. Apply held path, member promise and value writes. 4 implicit forms at 52–56. 3 CLR checks at 55–58 include writable arguments. Direct parameters defer to a readonly frame where appropriate | 1 × 108, 2 × 86 |
| 0254 ReadonlyParameterSetsProperty | `Parameter:WriteThrough:81` | General after path selection. Check setter modifiers and whether owned ref rules take the loan | 1 × 2, 2 × 13 |
| 0255 FieldAssignedInReadonlyBlock | `RA:JudgeAssignment:571,591`, `Frame:SuspendedPrivilege:66` | General. Block, ownership and suspended privilege select the complaint | 2 × 6 |
| 0256 ReadonlyContextWritesThroughIndex | `RA:JudgeIndexedAssignment:623` | General. Decide element versus setter from own storage, local setter and named root | 2 × 15 |
| IndexName | `RI:IndexedWriteTargetName:562, Rooted:567` | 3 cases. Field, recurse through a non-call receiver, self. Otherwise unnamed | 1 × 4 |
| 0257 ReadonlyContextCallsMutable | `RA:Judge:99, JudgeExits:88, JudgeTriggers:317, JudgeCounted:341, JudgeGetter:416, JudgeLoop:427`, `Formatting:JudgeSteps:45` | Mixed. 18 labels at 164–295 plus earlier checks. Read inferred promise, receiver, held lambda, access direction, implicit runs and frame. Local on owned storage is allowed | 2 × 149, – × 1 |
| 0258 ReadonlyContextFormatsMutable | `Formatting:JudgeSteps:45, JudgeClosings:67` | General. Follow open formatting promises through recorded arguments including extension blocks. Report the first bad formatter per closing | 2 × 18 |
| 0259 ReadonlyContextSetsProperty | `RA:JudgeEntry:392, JudgeAssignment:549, JudgeIndexedAssignment:631`, `Frame:MaySet:109` | Mixed. Initializer, property and indexer each inspect setter, holder or construction privilege | 2 × 35, – × 1 |
| 0260 ReadonlyContextAllocatesMutable | `RA:Judge:275, AllocatesReadonly:377` | Mixed. Generic default, selected constructor, type parameter allocation and implicit constructor | 2 × 10 |
| 0261 ReadonlyContextWritesThroughRef | `RA:JudgeAssignment:479–536`, `RI:HolderOf:369` | 4 routes. Self, ref invocation, returned reference and ref local. Ask origins about storage or referent. Holder selection has 5 nonfallback arms | 2 × 22 |
| 0262 ReadonlyFieldAssigned | `RS:IsFixed:127, Constructs:132, InheritsReadonly:169`, `RA:Judge:142,193, ReportFixed:616` | Mixed. Declared or inherited readonly storage. Compare owner, staticness, own target and construction, including initializer entries | 1 × 13, 2 × 31 |
| 0687 ReadonlyPropertySet | `RS:SetsOutsideConstruction:149, IsAutomatic:157, StoresItsValue:162, Constructs:198`, `RA:JudgeAssignment:557` | Mixed. Check readonly setter or inherited auto storage against constructor. Conformance also asks if a setter stores via `field` (`Rules/ConformanceAnalyzer.cs:215`) | 1 × 16, 2 × 13 |
| 0710 ReadonlyValueChanged | `Handling:JudgeHandling:14, ReportUse:69` | General. First unconditionally held promised source, no earlier report, direct change | 2 × 233 |
| 0711 ReadonlyValuePassed | `Handling:ReportUse:58, Reason:75` | General. Called member and handling reason identify a forwarded value | 2 × 59 |
| 0712 ReadonlyValueStored | `Handling:ReportUse:65` | General. A kept use without a callee stores the value | 2 × 4 |
| Admit | `Handling:JudgeHandling:18–29` | Shared controls. Ordinary values and safe reads exercise the preceding use rules | 2 × 66 |
| 0713 ReadonlyValueClosed | `Handling:JudgeHandling:42` | General. Read broken generic promises at closings in the current scope | 2 × 2 |
| 0714 ReadonlySlotParameterChanged | `Handling:JudgeHandling:32` | General. Read broken slot promises for answering types in scope | 2 × 4 |

### Context and field facts

| Decision | Home and inputs | How | Tests |
|---|---|---|---|
| Keys | `ContextKeys.cs:Same:13, IsOpen:39, Keyed:53` | General type comparison. Strip 3 wrappers. Compare parameter identity, construction, union, function or tuple, otherwise qualified name. Openness checks parameter, pack element or spread and recurses into parts | +1 × 8 |
| Sites | `ContextCalls.cs:Owes:75, OwesADrop:89`, `ContextCalls.Sites.cs:Walk:24, DirectionOf:188, Chains:198` | Shapes. 6 precheck arms plus Drop/Dispose. The walk has 16 labels, then records exits and constructor chains separately. It tracks enclosing callable, held keys and home | 2 × 7, also 0129 |
| 0129 MissingContext | `Rules/ContextAnalyzer.cs:JudgeAvailability:157`, `ContextCalls.cs:Unmet:95, Lifts:194, Holds:243` | Mixed. Follow callers and answered slots until held or exposed. Open keys stop locally. Unseen entries, static constructors, Main and Clone limit propagation. Skip errors and duplicate keys | 2 × 20, +2 × 114 |
| 0130 DuplicateContextBinding | `Rules/ContextDecision.cs:Repeats:9`, `Rules/ContextAnalyzer.cs:JudgeRepeats:76` | General. Pair each resolved repeat with the first equal key | +1 × 2, +2 × 4 |
| 0131 ContextTypeNotNameable | `ContextKeys.cs:IsNameable:46`, `Rules/ContextAnalyzer.cs:JudgeNode:136` | General. Reject anonymous types anywhere inside the normalized key | +1 × 1, +2 × 1 |
| 0132 ContextVariableNotReassignable | `Rules/ContextAnalyzer.cs:JudgeNode:114, JudgeArguments:143` | Mixed. Direct writes, writable ref binding and writable arguments to methods or constructors use the bound-local flag | 2 × 6, +2 × 6 |
| 0133 ContextContractNotMet | `Rules/ContextAnalyzer.cs:JudgeContract:90`, `Rules/ContextDecision.cs:Contract:24` | General. Compare both lists of substituted keys in both directions, skip unresolved types | +1 × 2, +2 × 4 |
| Native | `Rules/ContextAnalyzer.NativeFills.cs:NativeFillFindings:19, StaticInterfaceFills:39, StaticAnswer:70` | Mixed. Combine native fills, CLR method answers, property/indexer answers and static interface fills. Match 3 method kinds at 83–85 plus static properties | 1 × 37 |
| 0612 OwnedContextReadBySlotFill | `Rules/ContextAnalyzer.NativeFills.cs:NativeFillFinding:109, Through:138` | General. Ask published signatures for the first method or exposed getter/setter read. Follow async blocks to name the source | 1 × 17, 2 × 23 |
| Fields | `Refinements/FieldEffects.cs:MayWrite:21, Writes:31, Keeps:62,96,110` | Mixed. Call, operator, allocation, Add, initializer setter and update, then accessor fallback. Check writable inputs, function type, static triggers and readonly evidence. `Rules/FactFlow.cs:549` consumes the answer | 1 × 28, 2 × 22 |
| Unhanded | `Refinements/FieldEffects.cs:MayWriteUnhanded:26, ArgumentKeepsFields:104` | General. Same query with handed writes excluded so the caller can invalidate just the affected storage (`Rules/FactFlow.cs:551`) | 1 × 2 |
| Retain | `Refinements/FieldEffects.cs:KeepsReceiver:85` | 3 routes. Method, property getter or indexer getter. Used for implicit calls at `Rules/FactFlow.Objects.cs:88` | No separate primary cases |

Small shared answers also sit in this area. `PurityJudge.Exits.cs:DefinitionOf:417` unwraps constructed, alias and refined types. `Drops:407` and `CloneOf:412` forward to Content, as does `PurityJudge.Calls.cs:ChainedOf:119`.
`PurityInference.Roots.cs:AccessorOf:114` matches getter or setter body identity, repeated by `ContextCalls.cs:AccessorOf:157`. `RI:Declared:79` chooses accessor modifiers over owner modifiers.
These support the rows above without primary cases of their own. `PurityInference.cs:96–100` exposes formatting, handling and promise services, whose underlying decisions belong to their respective modules.

## History of case changes

I read `git log --format='%h %s' 0afa3276c -- $files` for the files selected below. The non-merge pass has 207 commits.
I counted an identifiable addition or correction for a specific construct, input or refusal in the decision, including helper changes shared by its readers. For instance `68fd35ca4` adds compound handling to several decisions. A commit counts once per affected decision. I charge exit discovery to Exit, not to every rule consuming it.
These are conservative counts from the lists below. I left out whole-rule introductions, mixed round bundles, moves, comment changes, merges and reversals, and did not infer a fix from a file touch alone. The footprint stops at the current filenames. Some release code now lives in Content. Each row quotes up to three subjects, dropping trailing task references.

| Decision | Case commits | Commits |
|---|---:|---|
| Exit | 44 | `6fa41a4bb` “Release explicit handoffs to generic relevant and indexer parameters”, `50cf7e541` “MIST-1183 Keep a task passed as an argument under its caller's guarantee”, `208464399` “Account for inherited struct Drop releases in purity and context analysis”, `42065c6ef`, `90b82ab55`, `7fcb51f18`, `adcdd5acf`, `f9aae15f8`, `51bca3855`, `a7c508d6f`, `60d870700`, `3d7c5110e`, `f54b6bcfb`, `bc0c18099`, `3b0ccca06`, `1e48f9c54`, `131985f2b`, `01b57f877`, `a6a480f07`, `1a6764640`, `863066950`, `24a2e76c5`, `7d85ea96c`, `ee624e17f`, `4fe53a726`, `f474915b8`, `a4071fd63`, `fd10f9e6f`, `69b0b7ece`, `a1f3bd67e`, `8c82032ba`, `e64c2065b`, `6b037388d`, `045f42b0c`, `bdc180424`, `4dc71514b`, `2290d0516`, `6bef26a60`, `5adef4790`, `461095090`, `fe7831345`, `01b77d948`, `cda3f5b84`, `deada8442` |
| Storage | 2 | `a123e0aa9` “Read a struct or tuple held in an optional as the value it is”, `daa369adc` “Read an element of a readonly tuple field in a pure scope” |
| 0138 | 11 | `05c9d3878` “Order a captured tuple's writes inside the local function that runs them”, `ba4e15aec` “Let a pure scope read a field of a struct it selects from stable values”, `b4882a401` “Refuse a pure function that reads a captured tuple something writes after the capture”, `a123e0aa9`, `4475a3709`, `3e7f0ada6`, `daa369adc`, `9dea1995b`, `6524ffd02`, `efbb379ae`, `66ce8020b` |
| 0139 | 11 | `208464399` “Account for inherited struct Drop releases in purity and context analysis”, `c23a355cf` “Write Standard.List in Mist and store it in the CLR List”, `f0f261101` “Loop over the flags that are on in a .NET flags enum”, `ad81a7f0c`, `5adef4790`, `aadce8d50`, `196308946`, `9421ad87a`, `d69153c9b`, `fcb2d9670`, `68fd35ca4` |
| 0137 | 5 | `3b85c30ae` “MIST-4471: Judge a spread into a pack as the write it is”, `4475a3709` “Read and write the elements of a tuple a scope holds by value”, `7686ee8eb` “Assign through the reference a ref property or indexer returns”, `3e521533f`, `68fd35ca4` |
| 0140 | 1 | `fe39c6e58` “Name the spread tuple in the diagnostics about its elements” |
| 0141 | 2 | `7686ee8eb` “Assign through the reference a ref property or indexer returns”, `6b0feb3ac` “Support ref-local rebinding” |
| 0142 | 2 | `b4882a401` “Refuse a pure function that reads a captured tuple something writes after the capture”, `d010af054` “Publish constructor retention and frozen purity requirements” |
| 0143 | 1 | `60ca47cbd` “feat(v2): Count auto-properties and refinement zeros as storage, and refuse a missing default once” |
| Format | 1 | `c76781cbb` “Close a nested type named in a newtype's body as its source is closed” |
| Slots | 2 | `8b1baf21e` “Let a concrete type implement one closing of an abstract in its body”, `631c725fd` “fix(analysis): Answer indexer and method slots exactly or refuse them” |
| Infer | 21 | `be9c3da55` “MIST-4494 Infer readonly construction through auto-properties and inherited instance fields”, `3b85c30ae` “MIST-4471: Judge a spread into a pack as the write it is”, `46c5fc748` “Count a spread as a write only where C# refuses it”, `3c473c4f4`, `78403f4d3`, `4475a3709`, `b4d8bc97e`, `eaf4f07d6`, `3d94cd9f1`, `8508a99ad`, `6b0feb3ac`, `ad81a7f0c`, `5adef4790`, `5d6218e77`, `2a9df17f0`, `196308946`, `2c969194e`, `fcb2d9670`, `4daeb45d6`, `3e521533f`, `68fd35ca4` |
| 0257 | 10 | `b4d8bc97e` “Let a readonly method loop over a .NET collection its object holds”, `a1f3bd67e` “Count the drop of a temporary scrutinee no switch arm takes as an exit drop”, `8508a99ad` “Judge the exit drops of a function nested in a readonly member”, `ad81a7f0c`, `5adef4790`, `5d6218e77`, `2a9df17f0`, `196308946`, `2c969194e`, `68fd35ca4` |
| 0258 | 1 | `2c969194e` “fix(analysis): Follow readonly formatting through bases, extension blocks, optionals and tuples” |
| 0259 | 1 | `5d6218e77` “Judge readonly accessor effects by the operation used” |
| 0256 | 1 | `5d6218e77` “Judge readonly accessor effects by the operation used” |
| IndexName | 1 | `5d6218e77` “Judge readonly accessor effects by the operation used” |
| 0260 | 1 | `fcb2d9670` “feat(v2): Start a derived default from its base's default, never its base's constructor” |
| 0261 | 1 | `7686ee8eb` “Assign through the reference a ref property or indexer returns” |
| 0262 | 5 | `de07aa975` “Refuse a write to storage a readonly struct inherits”, `ec4211cc1` “Refuse a readonly field named in an object initializer”, `066d75a50` “Check readonly storage for pattern getter borrows”, `d3929b5a1`, `63cf2bd47` |
| 0687 | 2 | `de07aa975` “Refuse a write to storage a readonly struct inherits”, `10e8d4975` “Refuse a readonly property setter outside a constructor of its type” |
| 0255 | 2 | `c0c2d0737` “fix(v2): A refusal inside a readonly block names the block, not a readonly method”, `5d6218e77` “Judge readonly accessor effects by the operation used” |
| 0251 | 1 | `5d6218e77` “Judge readonly accessor effects by the operation used” |
| 0207 | 8 | `459eb34d2` “Preserve readonly access through instance results”, `6b13191b7` “Enforce deep readonly on class locals and parameter views”, `967f0a27c` “Enforce deep readonly access through struct locals”, `d168acd2d`, `ca85ac96e`, `e6b736e06`, `0f07da1c3`, `63cf2bd47` |
| 0252 | 7 | `03e822bee` “Judge returned refs and reassigned locals by what they name”, `dd91e3fec` “Hold a value of a readonly-constrained T to readonly members”, `881585eef` “Hold a readonly ref parameter of an ordinary type to readonly members”, `459eb34d2`, `d3933df9d`, `6b13191b7`, `f033db0cd` |
| 0253 | 19 | `681150647` “Refuse only members that change a readonly-constrained value”, `cbf6eddb7` “Keep refusing a CLR member that writes through an argument on a readonly receiver”, `14b9e6031` “Judge a pattern by the readonly-constrained value it reads”, `1e4c3b730`, `dd91e3fec`, `881585eef`, `7e92fab41`, `459eb34d2`, `d3933df9d`, `6b13191b7`, `fe069a05e`, `2a9df17f0`, `2d38f6fd7`, `967f0a27c`, `d168acd2d`, `ca85ac96e`, `e6b736e06`, `0f07da1c3`, `f033db0cd` |
| 0254 | 5 | `dd91e3fec` “Hold a value of a readonly-constrained T to readonly members”, `881585eef` “Hold a readonly ref parameter of an ordinary type to readonly members”, `d3933df9d` “Preserve readonly parameter access through view results”, `6b13191b7`, `f033db0cd` |
| Path | 12 | `03e822bee` “Judge returned refs and reassigned locals by what they name”, `14b9e6031` “Judge a pattern by the readonly-constrained value it reads”, `dd91e3fec` “Hold a value of a readonly-constrained T to readonly members”, `881585eef`, `459eb34d2`, `d3933df9d`, `6b13191b7`, `967f0a27c`, `d168acd2d`, `ca85ac96e`, `e6b736e06`, `f033db0cd` |
| Sites | 6 | `208464399` “Account for inherited struct Drop releases in purity and context analysis”, `7686ee8eb` “Assign through the reference a ref property or indexer returns”, `81b68ea84` “Make the context-call survey ask the Tiers whether a with scope's exit ends its value (ownership-v3 design item 26)”, `4cf10f516`, `64f93503a`, `68fd35ca4` |
| Native | 3 | `06a9aa9bc` “MIST-2257 Match static CLR interface signatures across reference nullability”, `32c2fc547` “MIST-2257 Reject owned context reads in static CLR interface implementations”, `f46e35bc7` “Correct the native-fill context rule after integration review” |
| Fields | 3 | `0e4103748` “Forget flow facts after lends by location”, `acd1644a9` “fix(analysis): forget field facts across bodiless foreign accessors and user operators”, `68fd35ca4` “Add compound assignment and increment operators” |
| Unhanded | 1 | `37592126e` “End a field's facts at every write through a ref or an alias of this” |
| Retain | 1 | `1eae0404f` “MIST-4493 End a struct local's field facts at pattern, foreach and counted-index calls that may write it” |
| Frame | 2 | `c0c2d0737` “fix(v2): A refusal inside a readonly block names the block, not a readonly method”, `5d6218e77` “Judge readonly accessor effects by the operation used” |
| 0132 | 1 | `68fd35ca4` “Add compound assignment and increment operators” |
| Other decisions | 0 each | No isolated case commit assigned to 0129–0131, 0133, 0208, 0612, 0710–0714, Keys, Promise, Construct, synthesized promises or the small forwarding and declaration helpers under this convention |

Three runs explain why the counts matter.

* `78403f4d3 → 3c473c4f4 → 46c5fc748 → 3b85c30ae` successively handles a spread, construction through a property, where a spread counts as a write and judging a pack store. The distinction is whether the destination belongs to the object being built.
* `60d870700 → a7c508d6f → f9aae15f8` follows a Result payload from statement ownership to an exit in a later operand, then accounts for ranges, setters and closed defaults. The question is whether any path still owes a release.
* `0f07da1c3 → e6b736e06 → ca85ac96e → d168acd2d → 967f0a27c` extends the readonly-local check through constrained locals, indices, slices, ref returns and deeper members. `6b13191b7 → d3933df9d → 459eb34d2` extends it to classes, parameter views and instance results. The shared `Content/ReadonlyReceiverPath.cs:13–36` now handles much of that work.

The handling reports illustrate a limit of counting only changes in these files. `9933b17c7` introduced the reporting adapter. `git log --no-merges --format='%h %s' 0afa3276c -- Rules/ReadonlyAnalyzer.Handling.cs` also shows the comment edit `bc7bf0781`. Most changes to how a value is tracked would be in the ownership survey.

## State passed between decisions

| Where | Writer, reader and consequence |
|---|---|
| `PurityInference.cs:70–89,158–181,348–365` and `PurityInference.Settling.cs:13–61,102–127` | `Falls` sets `judging`, then any answer read registers that implicit client in `readers`. `Outdate` marks clients stale. Discoveries during a pass queue closures. `running` and `dirty` determine whether a query can settle again. The dependency record relies on which call is active. |
| `PurityInference.Roots.cs:143–209,299` and `Rules/PurityAnalyzer.cs:31–36,142–165,261–286,404–420` | Both collect enclosing closures and cache origins. One invalidates while settling. The other retains refused descendants and reported reads for the later capture check. Share scope identity, keeping the two lifetimes distinct. |
| `PurityJudge.cs:106–171,531–541` and `PurityJudge.Reads.cs:122–169,246–258` | A preliminary walk fills written and read-back sets. Reporting silences a receiver chain. Index reads of views wait for earlier refusals and run in reverse order. An initializer set suppresses repeat reports. Traversal order affects the chosen complaint. |
| `ContextCalls.Sites.cs:24–31,64–77,150–155`, `ContextCalls.cs:29–34,167–216` | The walk saves the frame at each declaration to recover held keys for an exit. It records sites, incoming calls, slot answers and unseen entries for the later availability search. |
| `Rules/ReadonlyAnalyzer.Formatting.cs:67–100,108–136` and `Rules/ReadonlyAnalyzer.Handling.cs:25,42` | Observation saves extension closings and the first reason per parameter for the final queue. Handling consults earlier reports to avoid duplicate refusals. |
| `ReadonlyStorage.cs:45–64`, `AnalysisContext.cs:44–46`, `Flow/FlowGraphs.cs:90,214–233` | Constructor deferrals are cached separately from the frame walk. The graph caches exit enumeration by member and whether ownership was checked. Reusing an answer across those phases would lose that distinction. |

I found no thread-static handoff in the selected sources. The main risk is a result depending on a previous visit in this analysis. `3ba13a451` and `0002a757c` already moved compilation state and graph passing in the right direction.

## Ranked changes

I rank a demonstrated incorrect decision first, then repeated work across readers, then repeated work within a narrower group. Counts refer to the **named functions or portions of functions** whose selection logic would be replaced and the **existing cases to review** in the TSV proposal column. The cases are a migration estimate. In Access and Paths, start by replacing the repeated policy assertions in the 20 and 67 `shape` rows respectively with selection tests plus a shared policy check. For Exits, move the 22 `Exit` cases to the release answer. For Fills, move the 37 `Native` cases to conformance. Keep the 5 Keys cases as controls alongside the missing closed-call case. These transfers do not guarantee any net reduction. Task estimates split production, migration and comparison of answers into small changes.

### 1. Use the bound context requirement everywhere (Keys)

**7 functions in 3 files, 5 cases, about 3 tasks** (call and construction, chains, slots).
Replace context selection/comparison in `PurityJudge.Calls.cs` (`SameType`, `UndeclaredContext`, `JudgeInvocation`, `JudgeAllocation`) and `PurityInference.cs:Through`. Feed `ContextKeys.Same` the closed requirements. Carry the slot and filler substitutions into the comparison as `Rules/ContextAnalyzer.cs:97–99` already does. `PurityJudge.Calls.cs:JudgeChain` and `PurityJudge.Reads.cs:JudgeSliceMethod` also need to supply the appropriate keys to the changed helper.
For `Get<int>()` this compares `int` with `int`. Preserve the difference between a pure caller declaring an input and an ordinary caller inheriting it. Do not merge two open parameters just because their names match. This corrects behavior under the existing contract. No new language decision.

### 2. Describe which accesses and calls run once (Access)

**14 functions in 5 files, 172 cases, about 5 tasks** (directions, operations, implicit runs, inference, remaining consumers).
The four read decisions are `PurityJudge.cs:MarkWritten:149, IsRead:169`, `ContextCalls.Sites.cs:DirectionOf:188`, `ReadonlyInference.cs:Writes:178` and the reporting walk's `AnalysisContext.cs:DirectionOf:126` via `Rules/ReadonlyAnalyzer.cs:158,243,291`.
The first two collect different sets, inference checks the immediate parent and reporting uses `ProgramAnalysisRunner.cs:200`. A returned ref, a spread and a value stored within another value each need explicit treatment.
Use `SourceWrite`'s target, storage, old read and direction (`Content/SourceWrite.cs:6–14`) with `AccessorSlot.Selected` and `MemberRun`. Give unlowered sites the same information as `Content/StepContent.cs:11–39`. Keep the original site and a separate flag for reading a holder. A rejected expression still needs to expose its children.

For `obj.P += v` produce getter, operator and setter in order. For `obj.P = v` omit the getter unless it returns the reference being written. Preserve the distinction between a possible call, an executed call and taking a method value. Otherwise a setter-only use could start failing on its getter.
Replace the selection parts of `PurityJudge.cs` (MarkWritten, IsRead, JudgeNode), `ContextCalls.Sites.cs` (Walk, DirectionOf), `ReadonlyInference.cs` (Writes at 168 and 201, IndexWrites, LoopWrites), `Rules/ReadonlyAnalyzer.cs` (Judge, JudgeCounted, JudgeLoop, CloneWrites) and `Refinements/FieldEffects.cs` (Writes). Keep separate policies, including the field rule's conservative treatment of construction. Restructuring only.

### 3. Have lifetime planning supply exit calls (Exits)

**6 functions in 1 file, 53 cases, about 4 tasks** (release records, temporaries, parameters and fields, migrate readers).
Move the discovery work in `PurityJudge.Exits.cs` (ExitDrops at 69, ParametersOf, Moved, Moves, MovesThroughArguments, IsExplicitDrop) behind lifetime planning. Today even flow asks purity about moves (`Flow/HandedThroughout.cs:48`). Return the holder, site, declaration, reachability, wait status and release target. Continue using `Content/ReleaseCalls.cs:65,179` for what releasing a type invokes.
For a temporary matched by a switch, emit the release for the binding when it takes the value, or for the scrutinee when no arm takes it. A second scan must not end both. Keep untracked values, partial handoffs and task payloads. Context reads `ExitDrops` while readonly and purity read `ExitDropEffects`, so filtering out waits or unreachable releases before publishing would change the information available. Restructuring only.

### 4. Pass the path to a pattern read (Paths)

**10 functions in 4 files, 336 cases, about 4 tasks** (paths, copy boundaries, constraints, diagnostics).
Extend `Content/PatternReads.cs` and `ReadonlyReceiverPath` with the selected part, how it was obtained and its original diagnostic site. Keep `PatternCalls` responsible for demand.
Replace path work in `PurityJudge.Reads.cs` (JudgePattern at 373, JudgeElements, JudgeSubpattern), `Rules/ReadonlyConstrainedReceivers.Patterns.cs` (Reads, TupleReads, MemberOf, ElementOf), `Rules/ReadonlyLocalReceivers.Implicit.cs` (PatternReceiver, MutableConstrainedReads) and `Rules/ReadonlyLocalReceivers.cs` (HeldBy).
For a tuple field whose first part is a struct, a pattern reading a nested field uses the tuple's storage. Crossing a class reference changes what the type constraint protects. A readonly parameter can still protect the referenced object. Preserve these different rules, failed subpatterns and the chosen operand of a selection. Restructuring only.

### 5. Publish closed slot answers once (Fills)

**9 functions in 3 files, 89 cases, about 3 tasks** (instance answers, CLR answers, consumers).
Have conformance expose the selected declaration, both substitutions, exposed accessors and dispatch kind. Use it in `PurityInference.Abstract.cs` (ImplementationsOf, AnsweringMethod, QualifiedAccessor, AnsweringAccessor), `ContextCalls.Sites.cs` (Answers, PropertyAnswers) and `Rules/ContextAnalyzer.NativeFills.cs` (StaticInterfaceFills, StaticAnswer, MatchesStaticMethod).
For a getter-only interface, an implementing setter that reads an owned ambient value should never enter the check. A static CLR overload still has to match CLR signatures, and a synthesized Drop or possible derived Clone may have no ordinary body. Preserve that evidence and the distinction between known and unseen callers. Restructuring only.

## Keep

* `PurityJudge.Calls.cs:60–73` answers whether a promise suffices from the scope and receiver. Both a getter and an ordinary method can ask it. Keep that small rule and the dependency-based settling in `PurityInference.Settling.cs:47–87`. `PuritySettlingTests.cs:59–117` checks distant readers, cycles and late discovery.
* `ContextCalls.cs:95–133` searches callers with a visited set. Keep it and `ContextDecision.cs:9–37` in Rules. A second check for each caller shape would throw away a working general solution.
* `Rules/ReadonlyAnalyzer.Handling.cs:50–72` separates a reported use from finding the value a callback actually touches. Keep that boundary and `Frame`'s explicit changes on entering a block. Preserve source anchors and independent failures when consolidating selectors.
* `Refinements/FieldEffects.cs:21–31,104–108` expresses two questions with one switch and an explicit handed flag. Keep that difference. `FieldEffectLiftedReturnTests.cs:19–36` isolates a ref argument from a write the callee could make independently.

## Recount at the inspected revision

Run from the repository root on the inspected sources with this report present. All source line counts use the same files. For branch counts use the stated function ranges, one `case` label or nonfallback outer switch arm per entry, counting a combined pattern once. For Exit count `yield return new ExitDrop`. The history table gives the explicit selections. Inspect a subject with `git show -s --format='%h %s' HASH` or the corresponding change with `git show HASH -- $files` inside the source directory below.

```sh
(
  cd Source/Mist/ProgramAnalysis
  files=$(git ls-files | grep -E '^((Rules/)?(Purity|Readonly|Context)[^/]*|Refinements/FieldEffects)\.cs$')
  set -f
  set -- $files
  echo "$#"
  awk 'NF {n++} END {print n}' "$@"
  grep -hoE 'ProgramAnalysisDiagnostics\.[[:alnum:]_]+' "$@" | sort -u | wc -l
  grep -nE 'ThreadStatic|yield return new ExitDrop' "$@"
  git log --no-merges --format='%h %s' 0afa3276c -- "$@" | wc -l
  git log --format='%h %s' 0afa3276c -- "$@"
)
```

The shell example uses `sh` for word splitting. For test totals, filter by scope first. `attribute_lines` are inclusive and can contain several ranges. The following also checks every counted fact and inline row against its file.

```python
import csv, re
from collections import Counter
from pathlib import Path

tests = Path("Test/Mist.Tests/ProgramAnalysis")
with open("spikes/architecture/effects.tsv") as f:
    rows = list(csv.DictReader(f, delimiter="\t"))
raw = [r for r in rows if r["scope"] != "Adjacent"]
area = [r for r in raw if r["scope"] == "Effects"]

def count(group, *cols):
    totals = Counter()
    for r in group:
        totals[tuple(r[c] for c in cols)] += int(r["cases"])
    return totals

for group in (raw, area, rows):
    print(len(count(group, "class")), len(count(group, "class", "method")),
          count(group, "scope"), count(group, "tier"))
    print(count(group, "class"), count(group, "decision", "tier"))
    print(Counter({p: sum(int(r["cases"]) for r in group if r["class"].startswith(p))
                   for p in ("Context", "Field", "Purity", "Readonly")}))
print(count(area, "proposal", "variation"), count(area, "variation"))
print(len(count([r for r in area if r["variation"] == "shape"], "class", "method")))
print(len(count(area, "decision")) - 1)  # omit shared Admit controls
print(count([r for r in raw if r["class"].startswith("PurityRound")], "decision"))
print(count([r for r in raw if r["class"].startswith("PurityRound")], "class", "scope"))
seen = Counter()
for r in rows:
    lines = []
    for span in r["attribute_lines"].split(","):
        ends = list(map(int, span.split("-")))
        lines.extend(range(ends[0], ends[-1]+1))
    assert len(lines) == int(r["cases"])
    seen.update((r["class"], n) for n in lines)
actual = Counter()
attributes = Counter()
for path in tests.glob("*.cs"):
    if not path.stem.startswith(("Context", "Field", "Purity", "Readonly", "StructuredContext")):
        continue
    for n, line in enumerate(path.read_text().splitlines(), 1):
        m = re.match(r"\s*\[(Fact|Theory|InlineData)\b", line)
        if m and not path.stem.startswith("StructuredContext"):
            attributes[m[1]] += 1
        if m and m[1] != "Theory":
            actual[path.stem, n] += 1
assert actual == seen
print(attributes)
```

Tiers come from `[Trait("Tier", "N")]` on the class or test method. A missing trait is `-`. This is a count of declared metadata, without inferring tiers from helpers, names or comments. No suite execution or timing is claimed.
