| What | Where | How many | What would replace it |
|---|---|---|---|
| A winning call loses whether it took a collection whole | `OverloadResolution.cs:276,466` through `ArgumentBinder.cs:585` and `ImplicitConversions.cs:131` | 7 functions in 5 files, 118 cases to review | Keep the chosen argument targets with the winner |
| Each speculative binding chooses which effects to put back | `ProgramModel.cs:70`, `ExtensionFallback.cs:43`, `IndexBinder.cs:34` | 7 functions in 7 files in the first pass, 181 cases | One attempt that returns a value and everything to keep with it |
| Different questions rebuild the same route through a type | `TypeArgumentInference.cs:248`, `TypeParameterOccurrences.cs:31`, `CaptureScope.cs:38` | 8 functions in 4 files, 45 cases | One way to visit the parts of a type, with named exceptions |
| Two failure checks list expression inputs separately | `PriorFailure.cs:58`, `FailureDependency.cs:39` | 2 functions in 2 files, 112 cases. 4 commits added a branch to both | Describe which inputs carry which kind of failure |
| The binder predicts the target compiler's answer in several places | `TypeParameterConstruction.cs:220`, `RuntimeConstructorJudgment.cs:71` | 7 functions in 6 files, 275 cases | One answer for what an emitted argument can do, separate from Mist ranking |
| Lookup can bind unfinished bodies and then undo the edits | `StorageWriteSummaries.cs:44`, `StorageWriteRoots.cs:193` | 6 functions in 1 file, 90 cases | Bind into a detached result before installing any body |
| Type comparisons repeat how to pair the parts | `TypeIdentity.cs:68`, `CloneRenaming.cs:180`, `StorageRecursion.cs:103` | 6 functions in 5 files, 108 cases | Share the pairing and name each use's comparison rules |

# The program model and the binder

The first change I would make is small enough to check in isolation. Keep the winning call's argument targets.
Today the code works out whether a single argument is the collection or one member of it, discards the answer,
and later tries to tell from the kind of expression or whether the argument can be enumerated.
That is a reason to change the design even without a failing program.

Keep the file per construct. Selection, name lookup, clone derivation and ordinary substitution all have a
recognisable centre. The expensive part for a maintainer is reconstructing what the centre knew, or having
to remember the same new case in unrelated functions.

## Scope and how to read the evidence

I read `0afa3276c87148052655caf60382d25e0a147c84`. Source names below are file names under
`Source/Mist/ProgramModel`. The [inventory](model.tsv) gives the full relative paths. Tests are relative
to `Test/Mist.Tests`. `Q144` leaves `AbstractRoundTripPropertyTests` and `NestedScopingPropertyTests`
to the parser survey. Both check syntax or printing.

The inventory starts with questions, then lets the reader follow a question down to the actual code.
For example, find `Q141`, then `FailureDependency.cs:37` and the two test classes under that number.
Search for `3abb2f6cc` to see the same flag change appear in both failure walks.

| TSV row | What to read |
|---|---|
| `question` | One answer a caller uses. Files, primary test classes, cases by declared tier and commits adding a branch in its homes. `general` means one procedure or rule table. `shapes` means matching forms. `mix` means both. The label belongs to the question, including when repeated beside a helper. |
| `method` | File and first line, function, inputs and result. Includes private helpers so smaller answers are visible. Shared homes have several question numbers. Switches give source line and entry count, including fallback, counting a grouped section once. The next column lists the lines of `if` guards containing an `is` test, one per guard. These are locators, not a claim that every branch is a special case. |
| `diagnostic` | One reported number, descriptor, all its selection sites and their functions. Read those methods for the inputs. Test names and counts here are a narrower link by descriptor or number, explained below. |
| `test` | One method with class, path, line, kind, tier, cases and diagnostic references. Each class has one primary question, even where a fixture tests several answers. |
| `change` and `commit` | Each counted addition, its home and commit ID, then the exact quoted subjects for **all** the IDs, including the first three for every decision with that many. |

Counts are from the lists in the TSV. Run from the repository root, for example

```sh
t=spikes/architecture/model.tsv
awk -F '\t' 'NR>1 {n[$1]++} END {for(k in n) print k,n[k]}' "$t"
awk -F '\t' '$1=="question" && $2!="Q144" {print $10,$2,$3,$9}' "$t" | sort -nr | head
awk -F '\t' '$1=="test" {n[$9]+=$10} END {for(k in n) print k,n[k]}' "$t"
awk -F '\t' '$1=="change" && $4~/PriorFailure.cs:Of$|FailureDependency.cs:Inputs$/ {print $3}' "$t" | sort | uniq -c
```

I counted a decision at the level of the answer, with related steps together. For example,
choosing a pack position includes fixed arguments on either side. A declaration that only holds
a value belongs with its producer. Constructors, storage-only properties and interfaces do not each
earn another decision. The method index covers C# method declarations, including overloads.
The inventories of questions and diagnostic outcomes overlap. Adding them would count a refusal twice.
Grouping the model's `question` rows by approach gives 58 general, 10 shape lists and 75 mixed.
A mixed label by itself is no reason to rewrite a binder. For instance, `ExpressionBinder.cs:117`
has 32 entries because each primary expression must go to the binder that understands its syntax.

I parsed the current C# syntax with Roslyn. For diagnostics I followed descriptor selections in executable
code, including helpers returning descriptors and reports made through another bag. I excluded
`CloneDiagnostics.Run`, the text argument `ParserDiagnostics.NameDependentArgument` and the two
comparisons at `OperatorBinder.Comparisons.cs:204`. The resulting 173 descriptors have 229 sites
(count the file locations in `diagnostic` rows). This includes parser findings such as the separating
space at `OperatorBinder.Bitwise.cs:106` and the constraint finding at `OverloadFailure.cs:146`.
An example of a shared result is `MIST0298`. The missing simple type, nested type, array definition
and named-length array all lead to it, at the four sites in its row.

Diagnostic test counts include whole test methods containing the literal number or descriptor,
including inline data, and the five `AssertForbidden` callers of `LocalFunctionModifierAttributionTests.cs:68`.
A method can mention several results or assert absence. This ties 155 numbers to named tests
(count `diagnostic` rows with cases above zero). Zero means no such link in these folders.
It says nothing about assertions through other helpers or about other suites.

## Which tests repeat a decision

| Primary question | Cases | What changes |
|---|---:|---|
| Q116 Constrained construction | 175 | Mixed. 36 cases in one theory vary the conversion while the literal next to it must stay as written. Another 14 require rebinding. |
| Q057 Default and implicit construction | 139 | Distinct reasons for a default, including a closed field, a pack element or packed storage. Preserve these boundaries. |
| Q102 Overload winner | 139 | Mixed. 20 rows in `OverloadSelectionTests.AnArgumentBoundFromAValueThatAlreadyFailed_IsNotReportedAgain` vary a prior failure. They all protect one suppression rule. |
| Q008 Inherited or qualified member | 134 | Different paths, hidden names and real conflicts. A diamond reaching the same declaration twice is different from two declarations. |
| Q138 Result construction and projection | 133 | Mixed. Selecting the payload, carrying an error and closing an arithmetic operator give different answers. |
| Q045 Placement and access | 122 | Many forms, but each admitted or refused modifier pair is part of the language table. |
| Q113 Extension ranking | 116 | 17 rows in `ExtensionLessSpecificOverloadTests.ALessSpecificBlockAnswersOnlyWhatNoMoreSpecificOneTakes` vary the call around one fallback rule. |
| Q038 Diagnostic display | 114 | Includes a 15-row theory about nested parameter identity in `DiagnosticParameterSnapshotTests`. |
| Q039 Pack width and position | 113 | `PackPositionTests.APackNamedAloneInAVariadicType_IsRefused` repeats one refusal in 21 Tier 3 cases. |
| Q132 Pattern and bindings | 104 | Several answers including which variables survive and whether a failed pattern has already complained. |

Other clear repetitions are the 21 sites of a declared implicit conversion in `ImplicitConversionSelectionTests`
and the 23 enclosing targets of `ContextualExpressionIndexContractTests` (filter `test` on class and cases).
In contrast, `ConversionClassifierTests` has a 39-row theory that varies **the answer**.
Preserve witnesses for each kind of conversion. Move repetitions of one transfer rule to that rule and
keep a small example that each caller supplies the correct input. The figures in the findings table are
review populations. They are not deletion estimates.

I estimate **133 distinct primary decisions tested** at this level of grouping, from the 143 model
questions with 10 lacking a dedicated group. Count nonempty `question` rows excluding Q144.
For example Q117 gets exercised through Q116. It has no separate test group.
Counting every fixture separately would split the same decision by site. Grouping a mixed fixture
by its main concern also hides smaller decisions, so this is a coarse estimate.

| Scope | Tier 1 | Tier 2 | Tier 3 | Tier 4 | Tier 5 or 6 | No tier | Total |
|---|---:|---:|---:|---:|---:|---:|---:|
| Both folders | 2,027 | 2,559 | 307 | 16 | 0 | 820 | 5,729 |
| Q144 only | 0 | 0 | 6 | 0 | 0 | 7 | 13 |
| Model | 2,027 | 2,559 | 301 | 16 | 0 | 813 | 5,716 |

These are source counts on macOS, without executing tests or counting iterations. Read the attributes on
methods and their classes, merging partial declarations (`StorageWriteSummaryTests.cs:22` covers all
its parts). `-` means no declared tier. Count a fact or property once and a theory by row.
The `test` rows give 447 classes, 2,801 methods, 1,789 facts, 7 properties and 3,933 cases in 1,005 theories.
For an independent row check, count `[InlineData` in the two folders (3,899), then add
`QualifiedMemberModifierTests.Refused` (7), `PackedEnumConstantTests.ParenthesizedOperands` (8),
`PackedEnumBindingTests.MaskedNumbers` (13), `SlotValueMemberBindingTests.Closings` (4) and
`InferredNamespaceFolderTests.ExternalFiles` (2, with another on Windows). A tier here records
metadata, without certifying the fixture's cost.

## How the main answers are made

| Question | Input, path and example |
|---|---|
| Which name? Q006–010 | `IdentifierBinder.cs:22` asks `Scope.cs:16`. A local wins before looking for a numbered spread projection. `ScopeResolver.NameLookup.cs:54` asks for types with member visibility disabled. `TypeMemberLookup.cs:22,53` gathers declarations with depth and path. `CandidateSet.cs:69,121` resolves conflicts and merges overloads. Two routes to a method may carry different closed bases. Keeping the path is essential. |
| Which overload? Q102–111 | `OverloadResolution.cs:51,478,579,515` filters counts, closes each candidate, checks applicability and compares survivors. `IsBetter:694` has 4 entries for tuples, lambdas, enum numbers and ordinary arguments. `CompareConversions:731` prefers identity, then the narrower target. `CallForm.cs:36` breaks ties on expansion, collected arguments and defaults. A method accepting the array whole can beat one collecting its elements. |
| Which conversion? Q096–101 | `ConversionRelation.cs:34,623` supplies reachability and preference. `ConversionClassifier.cs:44,96` decides which conversion can be required, including an unclassified answer for missing information. `ImplicitConversions.cs:47` records the operation. A declared conversion can make an argument acceptable without making its destination the narrower overload. |
| Which clone? Q059–065 | `ProgramModelBuilder.cs:45,80–90` separates source cloning from deriving `Clone`. `NewtypeCloner.cs:60` and `CloneRenaming.cs:18,66` match a source under renamed parameters. `CloneDiagnostics.cs:17` reports new errors with their original cause. Deriving a value copy starts at `CloneDerivation.cs:253,295` and checks fields and subclasses at 369 and 416. Another occurrence of a pending copy is provisional. A failing field rolls those answers back. `CloneSynthesis.cs:17` installs the member. |
| Are the types the same? Q018–019 | The answer depends on the use. `TypeIdentity.cs:68` sees through aliases and tuple labels. `DiffersAtMostInTupleNames:109` keeps distinctions needed to form a union. `ClosingComparison.cs:13–22,43` keeps exact, storage and copy comparisons together. An argument refined from `int` can share generic static storage with `int` without losing the refinement in a callback signature. |

## How many generic mechanisms live here?

I count **10 ways the model supplies, changes or discharges a generic binding**, with **one general
substitution engine**. I count a different source of bindings or a different rule for replacing one.
A caller passing an existing map, a cache and a comparison do not add to the count.
The brief gives the earlier compiler-wide total of fourteen without naming the entries.
I found no itemised key in the supplied packet or tracked Markdown
(`git grep -inE '(fourteen|\b14\b).{0,80}(mechanisms|substitutions|generic closings)' 0afa3276c -- '*.md'`).
The following is my local count against an explicit definition. I cannot verify a one-to-one match
with that earlier list.

| # | Mechanism and purpose | Source |
|---|---|---|
| 1 | Form the body's own type, supplying its parameters to itself and keeping a pack as a spread. | `SelfConstruction.cs:17,36` |
| 2 | Bind known arguments and substitute them. A receiver uses declaration ordinals and includes enclosing owners. A method or explicit list uses positions. Compose inherited steps in order. | `TypeSubstitution.cs:39,68,101,116,132,268` |
| 3 | Learn missing arguments. Match argument types, defer callables until their inputs are known, then use the results. Extensions start with the receiver, method groups with a target signature. Both use the same matcher. | `TypeArgumentInference.cs:15,71,272,297,457`, `ExtensionLookup.cs:300`, `MethodGroupConversion.cs:330` |
| 4 | Project an associated slot from a constraint or fill a default member's slot from the concrete type. | `TypeSubstitution.AssociatedTypes.cs:11,37,70`, `TypeSlots.cs:52` |
| 5 | Match a newtype's source pattern backwards. A repeated variable in `Pair<T,T>` must get compatible bindings twice. | `CloneRenaming.cs:33,66,95` |
| 6 | Recover a subclass binding from the base being judged for a copy. Follow bases and bind only direct subclass parameters at the reached positions. | `CloneDerivation.cs:454–485` |
| 7 | Infer a dependent argument from a value or a nested slot read at a call and retain its capture. | `SlotInference.cs:42,74`, `TypeArgumentInference.cs:445,457` |
| 8 | Replace a dependent argument with a read owned by the actual receiver, sharing it across paths. | `ReceiverSlots.cs:26,55,62,102` |
| 9 | Close a returned array length from the argument of the named parameter. Repeated uses share the capture. | `ReturnLengths.cs:21–60,73` |
| 10 | Replace a capture leaving its body with what remains known about it on every run. | `CaptureScope.cs:19,26` |

For example, a derived receiver with arguments `int, string` reaching a base with its parameters
reversed must read the base's first field as `string`. `ThroughPath:75` applies the current bindings
before extending them. `AliasTransparency.cs:43`, `ScopeResolver.cs:615` and
`ExtensionSpecialization.cs:32,48` all reuse substitution. `TypeInterner.cs:206` supplies the shared
constructed object. `RunTimeClosings.cs:22` and `ClrInboundLifting.cs:30` decide whether a returned
value needs an optional view after substitution. Neither discovers another parameter mapping.

Keep the records of use distinct from the act of closing. `GenericCallRegistry.cs:21` records inferred
arguments even when open. `VariadicUseRegistry.cs:22` records pack widths together, so calls with
widths (2,1) and (1,2) never imply a call with widths (2,2). `ConstraintClosureRegistry.cs:328`
walks 6 switch entries to collect constructor obligations through aliases. `CompositeApplicationRegistry.cs:41`
has 5 sections to record only parts filled at the use. These are different answers for later checks.

## State passed outside the result

| Owner | What travels and why it matters |
|---|---|
| Construction order | `BuilderContext.cs:66–75` queues usings, extensions and conformances. `ProgramModelBuilder.cs:115,133–134,161,187–190,216–226` installs resolver callbacks for alias, domain, base, abstract and projection storage. `ConstraintResolver.cs:190–212` saves and restores a sixth, constraint completion. The same resolver can finish different declarations depending on the phase. `AttributeBuilder.cs:38–46` temporarily defers attributes. |
| Nested binding | `BindingContext.cs:19–88,95–119,188–266` carries the current body, access, target, failed target, tuple slots, operand mode and settled method group. Four push methods scope the writes. `StatementBinder.cs:549–573` swaps the scope manually. `ScopeResolver.Failure.cs:32–42` has another saved frame. `ScopeResolver.SlotArguments.cs:45,106` restores value binding state. |
| Facts used by selection | `BindingContext.cs:127–139` holds arithmetic facts, decimal facts, integer constants, assigned names and readings. `ExtensionReadings.cs:24,50,81` extracts words from source to restrict which locals enter its cache key. `LambdaReadings.cs:29,61` uses those words too, adds facts and replays the flags and enum requests on a hit. A newly relevant fact can change the validity of a cached answer. |
| Retry order | `EnumReading.cs:19,35` holds back an enum's numeric form. `FlagsReading.cs:14–68` saves the withheld, wanted and second-choice flags. `IndexReadings.cs:19,35,51,64` remembers an ordered series of index and target pairs, abandoning replay at a mismatch. These are shared beyond the individual attempt. |
| Trial effects | `ProgramModel.cs:70–116` swaps seven registries and optionally the interner. They hold constructor constraints, widths, calls, drops, optional applications, composite applications and type namings. `TypeInterner.cs:30,48` tracks trial depth and captures, separating interning from listing. `BodyScope.cs:259` separately snapshots locals, functions, functions by node, narrowings, forgotten values, aliases and rebindings. Diagnostics have a separate commit. |
| Storage through unknown | `StorageWriteSummaries.cs:19–55,120` has complete members, a cached result and a computing flag. During collection, lookup cannot use the answer being computed. `StorageWriteRoots.cs:193–235,289–362` saves statement lists, constructor arguments, target, parameter types, written refs and accessor bodies. |
| Deferred responsibility | `OverloadFailure.cs:31–48` saves a diagnostic on an error expression when a later check might own the failure. `ErrorExpression.cs:19–28` distinguishes this from a reported error. `ExtensionFallback.cs:107–124` calls ref and assignment checks during binding to judge an otherwise unchecked lone candidate. `ProgramModelBuilder.cs:55–60` consults inheritance cycle analysis before walking bases. The latter has a termination reason. |
| Shared tables | `ConstantConversion.cs:15` stores integral ranges and `IntegralConstant.cs:13` stores ranges plus boxing. `ConversionRelation.cs:28,693` owns numerical widening. `OperatorAdmissibility.cs:330–345` owns promotion and operand lists. These store rules, not the last call's result. `MistAssembly.cs:87,93` supplies the ambient and synthetic identities. `rg 'ThreadStatic|ThreadLocal|AsyncLocal' Source/Mist/ProgramModel` finds no matches. |

## Which changes would retire repeated work, in order

The counts below are the existing functions whose repeated decision or bookkeeping can move.
A function may still bind its own construct afterwards. I count each named function once by file and name
unless a line selects a particular overload. Files and cases are the enumerated sites and whole primary
test groups, even where those tests also protect other work. Do not add these as predicted savings.
Task estimates count the steps named in each proposal. Ranking favours removing a repeated decision
at its source, then the number of independent places a new case has to reach and the risk of changing behaviour.

### 1. Keep the winning call form

`ValuePack.cs:93` already maps a position to its parameter, even with fixed parameters after a pack.
`CallForm.cs:20,64` decides how a candidate takes the arguments. The 3 switch entries treat a lambda,
a deferred method group or contextual value, and the remaining values differently. `OverloadResolution.cs:276`
keeps the form on the applicant. `Winner:466` returns only the declaration and substitution.
`InvocationExpression.cs:32–75` can carry the receiver path, signature, parameter types, captures
and written refs but has no field for the winning form.

| Function to change | Information it reconstructs |
|---|---|
| `OverloadResolution.ParameterType:752` | Expands and chooses the argument target using the applicant's form, then adjusts a CLR parameter. |
| `ArgumentBinder.Targets:680` | Starts from the written expressions and their count. |
| `ArgumentBinder.Settle:559` | Inspects count, lambdas and tuples after selection. |
| `ArgumentBinder.ArrayTargets:626` | Offers both targets at equal counts. |
| `FlagsBinder.Slot:328` | Uses count to decide whether to take the element. |
| `ContextualExpressionTrials.AcceptsConstruction:53` | Tries the whole collection at equal counts, and also the element. |
| `ImplicitConversions.AtParameters:108` | Uses `ParamsCollection.IsHandedWhole:55`, which asks whether the argument has an enumerable element. |

There is also an earlier question at `TypeArgumentInference.InferCollected:399–429`.
It uses the enumerable test to learn generic arguments before there is a winner. Leave that
outside the first change. It cannot read a decision that depends on what it learns.

Give each candidate the expanded parameter, its original slot, whether it requires storage identity,
and both possible targets where still undecided. Let the winner carry its actual choice. For a call
taking several arrays, one array can be **one element** even though it can be enumerated. A trial can
still consider both readings. Once selection says element, settlement and conversion should use it.
Check native defaults, spreads of zero width and optional CLR outputs. Treat a disagreement affecting
observable output as a language review before changing that case.

**7 functions, 5 files, 118 cases** (Q104, Q108). Restructuring in about 3 tasks — represent provisional
targets, retain the selected ones, then migrate settlement and conversion.

### 2. Keep or discard one binding attempt

The seven starting functions are `ExtensionFallback.Bind:23`, `IndexBinder.Bind:21`,
`IndexTarget.Trial:226`, `LambdaTrials.Run:226`, `ContextualExpressionTrials.Try:20`,
`FlagsBinder.Trial:387` and `TypeParameterConstruction.Trial:305`.
To see the wider use, run `rg -n 'ProgramModel\.(Discarding|Attempting)\(' Source/Mist/ProgramModel`.
That returns 13 lines. The other six uses are in `ScopeResolver.NameLookup.cs:198`,
`NewtypeSourceDeclarations.cs:33`, `StorageWriteRoots.cs:32`, `ParenthesizedValue.cs:61`,
`PatternBinder.Refinements.cs:56` and `PatternBinder.cs:305`.

An extension call tries the more specific block first. If it loses, the wider choice must see the
untouched scope. If both lose, the first failure and scope must survive. At `ExtensionFallback.cs:43–88`
the code restores two scope snapshots and combines three actions for diagnostics, index readings and
records. In `IndexBinder.cs:34–49` the corresponding path keeps the tree and may retry with enum numbers.

Have a child binding context collect its local changes, diagnostic order, captured values, readings
and registrations. Return the candidate with those changes. Apply the chosen changes once to the
parent. Keep retry precedence in the construct. A discarded trial that supplied a retained tree must
still preserve the identities that tree uses. Guard nested cache hits, symbol identity and allocation cost.
Keep purely local target pushes for now.

**7 functions, 7 files, 181 cases** (Q105, Q106, Q114, Q120–122). Restructuring in about 4 tasks —
bundle effects, handle scope, migrate index and extension selection, then migrate target trials.

### 3. Describe the parts of a type once

| Functions to change | Entries at the cited switches |
|---|---|
| `TypeParameterOccurrences.Collect:31`, `BearsUnknown:113`, `BearsCapture:135` | 12, 9, 10 |
| `TypeArgumentInference.Mentions:248` | 10 |
| `CaptureScope.Mentions:64`, `Without:38` | 7, 7 |
| `ReturnLengths.Holds:64`, `Replace:75` | 4, 4 |

Give each type a way to visit its owned parts and rebuild it with changed parts. Identify the enclosing
owner, argument, pack element, qualification, tuple element, function input and result explicitly.
For a function returning a tuple containing a capture, `CaptureScope` currently needs matching search
and rewrite lists. One traversal could replace only the escaping capture and preserve the tuple's labels.

Keep the question-specific rules visible. `Collect` brings in a bare declaration's own parameters,
`Mentions` in inference looks through a qualification, and `BearsUnknownArgument` skips dependent slots.
An unknown array length is a value of known domain. A change to treat it like an unknown element type
would change which writes are allowed. Guard cycles, enclosing types, tuple labels and purity.
Keep pack expansion and deferred substitution in `TypeSubstitution.Apply:268`.

**8 functions, 4 files, 45 cases** (Q020, Q025, Q027, Q029). Restructuring in about 3 tasks —
describe parts, migrate searches, then migrate replacements. Ask the owner only if an existing
difference in which parts are visible needs a new meaning.

### 4. Record how failure travels

`PriorFailure.Of:58` uses 25 entries and `FailureDependency.Inputs:39` uses 33. The first asks whether
an existing complaint explains a failed value. The second feeds `NeedsAnalysis:16` (7 entries) to
see whether to hold a complaint back. `OverloadFailure.Retain:31` needs both answers in that order.

Give the bound operation a list of inputs labelled by their role in failure. For `replace` the old
value depends on the slot. A bad replacement value does not by itself spoil the old value.
For coalescing, both operands may need analysis but the prior failure check inspects the left
through a failed result slot. Keep those differences in the role, alongside whether the operation
itself failed. Test the two consumers using the same small set of named input roles. Losing the
distinction between pending and reported would silently lose diagnostics.

**2 functions, 2 files, 112 cases** (Q140–141). Restructuring in about 2 tasks — define the roles
and migrate the two consumers with paired refusal and admission tests.

### 5. Separate Mist acceptance from predictions about emitted arguments

Start with `TypeParameterConstruction.ReachOf:220` and `ReachesByParts:249`,
`ConstraintSignatureOrder.Reaches:139`, `RuntimeConstructorJudgment.IsTakenByCSharp:71`,
`ShapeConstruction.MayConvert:41`, `StandardConversion.Exists:22` and `UnprovenConversion.MayExist:32`.
The list has **7 functions in 6 files**. `ReachesByParts:251` has 4 entries and the separate
`UnprovenConversion.IsConstant:193` has 12.

An array literal beside another argument in `new T(...)` can acquire a different element type
if rebound. `TypeParameterConstruction.cs:112–188` needs to know whether the emitted call may
already work. Describe the emitted value once, then return proven, possible or impossible and why
for each parameter. Share that answer across the constraint, runtime and shape checks. Retain
`ConstraintSignatureOrder.Best:22` and `MayBeBest:36` as different uses of the answer.
Signed versus unsigned targets can tie in Mist (`OverloadResolution.cs:731`) while the emitted
ordering can prefer signed (`ConstraintSignatureOrder.cs:97–131`).

**275 cases** (Q115, Q116, Q118). About 4 tasks — extract the emitted view, unify conversion evidence,
migrate constructors, then reduce duplicate trials. Preserving the two orders is restructuring.
Making Mist always choose when the answer is only possible needs an owner decision. A false refusal
would reject a valid foreign conversion. Treating possible as proven could select another overload.

### 6. Return a detached body from trial binding

`StorageWriteRoots.GatherDelegate:193`, `ResetChainForTrial:228`, `GatherAccessors:289`,
`AddDetached:330`, `Snapshot:345` and `Restore:350` exist in the path that temporarily installs
or copies a body. A read through an unknown argument may have to know whether a method declared
later writes that argument. Bind that method into a result containing body, chain and accessor values.
Let `StorageWriteSummaries.Solve:134` read the result. Only ordinary binding installs it.
Keep completed bodies reusable, and preserve the rule during recursive collection at
`StorageWriteSummaries.cs:44`. Binding all bodies twice or treating a pending summary as safe
would defeat the change.

**6 functions, 1 file, 90 cases** (Q081). Restructuring in about 3 tasks — return body and chain,
return accessor results, then remove temporary writes from collection. Reuse the trial work above.

### 7. Pair corresponding type parts once, keep the reasons for equality

The six switches are `TypeIdentity.Same:68` (22), `TypeIdentity.DiffersAtMostInTupleNames:109` (8),
`ConversionRelation.SameName:302` (7), `CloneRenaming.Same:180` (7), `StorageRecursion.Same:103` (5)
and `EmittedType.IsSame:38` (5). Counts cover switch entries. Several functions also have early exits.

Share checks for a matching owner and arguments, tuple elements and function inputs and results.
Let each caller specify what to do with names, aliases, refinements, unknowns and union order.
For example, two repeated clone arguments can name the same tuple differently.
`CloneRenaming.cs:144–165` can drop conflicting labels when normalising a union.
An emitted signature can separately care about a CLR delegate. Keep the exact and copy comparisons
in `ClosingComparison` intact. Replacing every comparison by one equality test could merge two
storage instances or erase an obligation.

**6 functions, 5 files, 108 cases** (Q018, Q019, Q063). Restructuring in about 3 tasks — document
the differences with existing witnesses, share pairing, then migrate one use at a time.
Changing which pairs compare equal needs a language decision.

## What history shows

I used `git log --format='%h %s' -- Source/Mist/ProgramModel` and, for the source changes,
`git log --no-merges --no-renames --raw --no-abbrev --format='%h %s' 0afa3276c -- Source/Mist/ProgramModel`.
Only model paths were read. To reproduce the counts directly from the lists, filter `change` by
question and `branch`, then count distinct IDs. For diagnostics filter `reference` by descriptor name
and reporting home. The `commit` rows supply the subject quotes.

I counted one added case **in a function**, even when the same commit touched other functions.
For a modified current path compare old and new C# methods grouped by name within that file,
including overloads together. Count the text of each `if` condition, switch label except default,
and switch expression pattern with its guard except discard. Collapse whitespace. Require at least
one old entry, exactly one added occurrence and no removed occurrence. For diagnostics count the
first appearance of that descriptor name in an existing reporting function, once per commit across
its sites. This measures additions to an existing home. It misses new files, moves, replaced
conditions and changes adding several branches. A guard can also be defensive, and introducing a
named descriptor can be a migration. These counts describe the edits, not a count of bugs.
For example `ClosingComparison` starts in `1f79de57c` so it has zero subsequent additions here.

| Home | Count and examples of the changes |
|---|---|
| `OverloadResolution.Select` | 5. `7bbce6fdc` “Convert tuple literals through element constraints”, `fb9f93ec0` “Use the selected delegate result for tuple lambdas”, `757903297` “Let a sized array select an overload that takes it without its length”. |
| `TypeSubstitution.Apply` | 9. `3b3ea37f2` “Retain array element borrows until their holder ends”, `839e9d773` “Close a type once where a closing names its own parameter”, `f14dc88c9` “Resolve forwarded pack projections at closing and check exchange paths”. |
| `PriorFailure.Of` and `FailureDependency.Inputs` | 9 and 5. Both gained compound assignment (`68fd35ca4`), then `c52996c4e` “Build .NET flags enum values from array literals”, `59a31b749` “Read one flag of a .NET flags enum with x[flag]”, `3abb2f6cc` “Change one flag of a .NET flags enum with x[flag] = value”. |
| `CandidateSet.MergeMethods` | 4. `44e384cb0` “Resolve default overloads using their closed signatures”, `05e55add3` “Resolve conformance targets and member slots accurately”, `1c87799ea` “Choose between inherited overloads apart only in their constraints”. |
| Q081 Storage writes | 6. `78b73e025` “Classify storage writes through an implicit base() chain”, `0163aa57e` “Read default block values as roots of the implicit construction”, `f1c6f1ece` “Read defaults built without `new` as storage writes”. |

Two follow-up sequences are especially informative. The `TypeParameterConstruction.cs` log runs from
`423a77c38` (MIST-1182 R1) through `86e29a909`, `07605c15b`, `d4a26dcdb`, `4a9ceb8fb` and
`335eb2f3e` (R12–15), followed by ordinary selection at `9e3edb65d` and the sized array exception
at `0193b0a04`. The `ExtensionFallback.cs` log goes from allowing wider blocks (`53f152b6d`)
to keeping the deciding attempt (`93d88d8bb`), then keeping the call's own scope (`cd307531c`).
Use `git log --format='%h %s' -- Source/Mist/ProgramModel/Construction/Binding/Expressions/<file>`
for those sequences. They include changes beyond the single-branch count.

## Wrong answers and what to keep

I did not establish a wrong result for a complete Mist program by reading these paths.
The collection example identifies different questions asked at different times. It is not an
executed counterexample. I did not run programs or seek additional failures.

Keep `ValuePack.SlotOf` for position, `CandidateSet` for path competition, `TypeSubstitution.ThroughPath`
for inherited bindings and `CloneDerivation` for recursive copy judgements. Keep the numerical tables
where the list itself defines the rule. `ClosingComparison` is a particularly useful model for
change because it names the purpose of each comparison and keeps hashing beside it.
The strongest case for reducing tests is where a decision is carried through many sites unchanged.
Preserve tests for genuinely different answers, especially ties, refusals and the cases that must
remain admissible.
