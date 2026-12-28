# Ownership, lifetimes and handling

I compared `b07769329` with `main` at `b40582335`. All 16 paired programs gave identical exit status, stdout and stderr. The most serious issue is a missed linear release on **both** builds. The new handoff record carries the wrong answer for an overload.

Locations below refer to `b40582335`. Compiler paths start at `Source/Mist/` and test paths at `Test/Mist.Tests/`.

## Two homes

### 1. Calling an overload can cancel cleanup

**Run and reading.** `DropOverload` prints only `7`. Renaming just the overload and its call to `Show` in `OrdinaryCall` prints `7` then `release`. The accepted linear object leaves scope without its parameterless cleanup in the first case, contrary to `specs/drop-semantics/requirements.md` 2.3 and 2.8.

`ProgramAnalysis/Ownership/UsesTable.Calling.cs:393` uses `ProgramAnalysis/OwnedTypes.cs:264–266` to recognize a parameterless instance method. `ProgramAnalysis/Flow/OwnedReceivers.cs:22,35` and `ProgramAnalysis/Flow/StepHandoffs.cs:199–201` promote any explicitly received method named `Drop` to a release, and `ProgramAnalysis/Flow/RelevantHandoffs.cs:85` and `ProgramAnalysis/Flow/LocalLifetimes.Changes.cs:124` repeat the name check.

**Smallest change.** Use `OwnedTypes.IsDrop` for the special case throughout. Let an ordinary overload follow its declared or inferred receiver tier. Whether to forbid declaring such overloads altogether is separate from the missed cleanup in an accepted program.

### 2. Parameter release and member waits disagree about an incoming task

**Run and reading.** `TaskReturn` fails with MIST0003 even after removing the caller (`OnlySelection`), the switch (`DirectTask`) and the entire method body (`UnusedTask`). The generated synchronous `Ignore` has a `finally` containing `await task;`.

`ProgramAnalysis/Flow/TaskHolders.cs:38–49` starts an ordinary incoming task unowned and follows it only on reassignment. `ProgramAnalysis/Flow/LocalLifetimes.cs:159–163` excludes awaitables from ordinary relevant values, so `ProgramAnalysis/Flow/LifetimePlan.cs:167–171` and `ProgramAnalysis/Flow/MemberWaits.Releases.cs:70–76` see no release for the uncovered parameter. Yet `ProgramAnalysis/Flow/BodyLifetimes.cs:59–66` uses discipline alone via `ProgramAnalysis/Flow/ValueEndings.cs:27–30` to add an exit release for it.

**Smallest change.** Exclude unowned incoming tasks from that fallback using the task entry rule. Have waits and lowering consume the same closed parameter release, preserving the duties for value tasks and replacements.

### 3. A proven tuple destination can disappear during routing

**Run and reading.** In `TwoWidths`, both constituents accept a stored `(int, int)`. By `ProgramModel/Construction/Binding/UnionConversion.cs:59–74` and `Backends/CSharpTranspiler/AmbientProvider/Conversions/UnionRepresentation.cs:95–104`, only `(int, long)` also widens to the other constituent, so it wins. But `ProgramAnalysis/ValueConversions.cs:178–181,216–227,243–251` independently requires exact identity or exactly one routable member. The run confirms MIST0736 at `Backends/CSharpTranspiler/Emitter/Facts/ConversionFacts.cs:20–21`. The winner follows from reading the two algorithms.

**Smallest change.** Carry the proven destination into routing for unambiguous, unrefined entries. Preserve the separate proof alternatives for refinements. `TupleChoice` also hits the missing route, but matching the representation of `Small` cannot prove that 20 is less than 10. `PlainTuple` supplies the identity control.

## Layers

### 4. A selected argument loses its identity at the emitter boundary

**Run and reading.** `ProgramAnalysis/Flow/LocalLifetimes.cs:59–75` records a deferred choice through the later operand, and `ProgramAnalysis/Flow/LifetimePlan.cs:26` carries it on the mark as an owner index (`ProgramAnalysis/Flow/LifetimePlan.ArgumentSelections.cs:5–29`). `Backends/CSharpTranspiler/Emitter/Facts/ReleaseDuties.cs:156` reduces it to a Boolean, so `Backends/CSharpTranspiler/Emitter/Steps/BodyLowering.Releases.cs:232–235` can only refuse the conditional mark. Both builds refuse `SelectedOwner` with MIST0736.

**Smallest change.** Preserve the choice in the lowering mark, remember the selected leaf when evaluating the argument, and apply its ownership update at the planned handoff after the later operand succeeds.

### 5. The emitter suppresses a task release

**Reading.** `ProgramAnalysis/Flow/BodyLifetimes.cs:92–107` supplies both a release and a used-task flag. `Backends/CSharpTranspiler/Emitter/Facts/ReleaseDuties.cs:86–89` clears the release and initializer flag for a used task, while line 177 reads the original hold. `ProgramAnalysis/Flow/MemberWaits.Releases.cs:111–114` separately excludes used tasks from its fallback.

**Smallest change.** Resolve the used-task exception in `BodyLifetimes.Local` and use that answer for the release, initializer and wait queries. This policy predates the change.

## A list of shapes

### 6. Two new readers enumerate selections

**Reading.** `ProgramAnalysis/Flow/HandoffValues.cs:8,47` and the older `ProgramAnalysis/Flow/LifetimeOwners.cs:419` test for switch or coalesce even though `ProgramModel/Model/Expressions/Operands.cs:23–31` already defines alternatives. `ProgramAnalysis/Content/TaskUse.cs:123–128` spells out both selection forms and the built-in conversions that `ProgramModel/Model/Expressions/Operands.cs:12–21` describes.

**Smallest change.** Test for non-null alternatives at the existing unwrapping points. For the upward walk, resolve the arm's parent and check membership by identity, keeping guards out. Use the operand conversion descriptor for operator-free conversions and retain the operand check for slot captures.

### 7. Constant uncertainty depends on the outer node

**Reading.** `Backends/CSharpTranspiler/AmbientProvider/Conversions/UnionRepresentation.cs:66–78` inherited a five-kind exclusion list from ownership. After both type conversion and constant fit fail, even a negation of a nonconstant local stays possible, although the recursive test in `Backends/CSharpTranspiler/AmbientProvider/Conversions/EmittedConversion.cs:244–274` can inspect the operand.

**Smallest change.** Share the constant evidence behind the two queries, distinguishing a known nonconstant from a fold the compiler cannot settle. Preserve uncertainty for the latter.

## A back door

### 8. Dependency recording changes a shared reader

**Reading.** `ProgramAnalysis/Ownership/SignaturePass.cs:167–176` passes the same signatures into a check that `ProgramAnalysis/Ownership/Signatures.cs:17,41–59` temporarily switches to recording mode. A nested recording would replace the outer list and clear it on return, losing subsequent dependencies. I found no nested execution in the reviewed path.

**Smallest change.** Give each check a recording view over the same tables with its own dependency sink.

### 9. Per-root facts live on the handling solver

**Reading.** `ProgramAnalysis/Handling/HeldValues.Flow.cs:20–21,34–41` sets the accessor value and outer graph before solving. Lines 251 and 305 and `ProgramAnalysis/Handling/HeldValues.Functions.cs:43` read whichever root was set last. This and the signature recorder predate the set and are instance-local.

**Smallest change.** Derive the accessor value from the existing member and pass the root graph in the evaluation context.

## A lost proof

### 10. Binding tests use the real representation provider at Tier 1

**Reading.** `Construction/UnionConversionTests.cs:14,17,53,93,143,162,185,214` exercises binding with a real backend collaborator. `Helpers/HandBuiltModel.cs:29–33` calls `Helpers/NullAmbientTypeProvider.cs:11–14`, which installs `CSharpConversions`. Its `Unions` property at `Backends/CSharpTranspiler/AmbientProvider/Conversions/CSharpConversions.cs:11` returns the concrete `UnionRepresentation` singleton.

**Smallest change.** Give the binder explicit spelling and conversion evidence through a stub. Test the actual representation decisions directly at Tier 1, as the contract cases already do for `Supplies`.

### 11. Task role tests run a body traversal to make their input

**Reading.** The new result-versus-guard and suppression cases in `ProgramAnalysis/PendingTaskDecisionTests.cs:15,102,119` use the existing `Parents` helper at lines 153–165. That helper runs both real `BodyWalker` traversals to supply the parent relation to a Tier 1 decision.

**Smallest change.** Construct the few child-to-parent pairs directly in each fixture. Keep the assertions on the different task consumers.

## A changed decision

None observed in the paired runs. The seven notes reviewed were `ownership-handoff`, `union-entry`, `ownership-effects`, `slot-proofs`, `task-roles`, `input-selection` and `move-reports`. I found no declared correction in those notes. Identical failures establish that these examples already failed before the set. They do not establish correctness.

## What held up

- The handoff solver and replay share the step's transfers. The graph keeps declared and checked readings distinct. `SetterBranch` releases the rejected input before `next` and the stored value before `done`.
- Handling uses the callee's published effects for callback snapshots and distinguishes cycle entries. `ForwardedCallback` and `CallbackCycle` both retain MIST0710 at the callback's write.
- A slot proof distinguishes the local index from its known number. `SlotSwap` still admits the loan from the first parameter after the swap and index change. The pattern origin travels on the use row, and `PatternMove` keeps MIST0592 at the pattern.
- Task roles distinguish the first holder from the eventual consumer. `SelectedLease` still reports both arm results. Tuple proof keeps alternatives that a runtime representation match alone cannot discharge.
- I found no reference to `Mist.Backends` in the model or analysis, no analysis call into the emitter, and no newly introduced mutable static in the reviewed code.
- I found no removed decision without replacement coverage. For example, `Construction/UnionConversionTests.cs:219–235` covers runtime contracts directly, `ProgramAnalysis/Ownership/UsesTablePatternRouteTests.cs:60–81` retains selected, excluded and uncertain routes, and `ProgramAnalysis/ReplacementLifetimePlanTests.cs:21–41` checks the setter transfer and guarded release at Tier 2. This is a source audit of the proofs.

## Paired run record

I built `Source/Mist.CLI` separately from each revision using SDK 10.0.113 and the pinned Storm generator. Both builds finished with zero warnings and zero errors. I used `taskpolicy -a` for builds and runs. From the directory containing the projects, with a fresh output directory each time, I ran

```sh
taskpolicy -a dotnet "$cli" run "$name" --quiet
```

Each row gives the result **for each of** `b07769329` and `b40582335`. I compared exit status and both streams byte for byte before combining rows. Streams are JSON strings, so `""` is empty and `\n` is a newline. Each link opens the program beside its `mist.toml`.

| Program | Exit | stdout | stderr |
| --- | ---: | --- | --- |
| [CallbackCycle](programs/ownership/CallbackCycle/Program.mist) | 1 | `""` | `"CallbackCycle/Program.mist(11,27): error MIST0710: Cannot write to 'N' here: it would change what readonly parameter 'input' holds. Do it to a copy, or declare 'input' without 'readonly'.\n"` |
| [DirectTask](programs/ownership/DirectTask/Program.mist) | 1 | `""` | `"DirectTask/out/DirectTask.Program.g.cs: error MIST0003: The type or namespace name 'await' could not be found (are you missing a using directive or an assembly reference?)\nDirectTask/out/DirectTask.Program.g.cs: error MIST0003: A local or parameter named 'task' cannot be declared in this scope because that name is used in an enclosing local scope to define a local or parameter\n"` |
| [DropOverload](programs/ownership/DropOverload/Program.mist) | 0 | `"7\n"` | `""` |
| [ForwardedCallback](programs/ownership/ForwardedCallback/Program.mist) | 1 | `""` | `"ForwardedCallback/Program.mist(9,36): error MIST0710: Cannot write to 'N' here: it would change what readonly parameter 'input' holds. Do it to a copy, or declare 'input' without 'readonly'.\n"` |
| [OnlySelection](programs/ownership/OnlySelection/Program.mist) | 1 | `""` | `"OnlySelection/out/OnlySelection.Program.g.cs: error MIST0003: The type or namespace name 'await' could not be found (are you missing a using directive or an assembly reference?)\nOnlySelection/out/OnlySelection.Program.g.cs: error MIST0003: A local or parameter named 'task' cannot be declared in this scope because that name is used in an enclosing local scope to define a local or parameter\n"` |
| [OrdinaryCall](programs/ownership/OrdinaryCall/Program.mist) | 0 | `"7\nrelease\n"` | `""` |
| [PatternMove](programs/ownership/PatternMove/Program.mist) | 1 | `""` | `"PatternMove/Program.mist(7,13): error MIST0592: 'is owned' moves only an owned local, an owned parameter or a temporary; the tested value 'source' is a borrowed lease.\n"` |
| [PlainTuple](programs/ownership/PlainTuple/Program.mist) | 0 | `"stored\n"` | `""` |
| [SelectedLease](programs/ownership/SelectedLease/Program.mist) | 1 | `""` | `"SelectedLease/Program.mist(11,40): error MIST0601: Cannot store this task: it holds a lease of 'item' until it is awaited, and the lease ends where 'item' does, so the task cannot leave the scope that awaits it.\nSelectedLease/Program.mist(11,57): error MIST0601: Cannot store this task: it holds a lease of 'item' until it is awaited, and the lease ends where 'item' does, so the task cannot leave the scope that awaits it.\n"` |
| [SelectedOwner](programs/ownership/SelectedOwner/Program.mist) | 1 | `""` | `"error MIST0736: The C# emitter does not support release: handoff depends on a selected argument.\n"` |
| [SetterBranch](programs/ownership/SetterBranch/Program.mist) | 0 | `"drop\nnext\ndrop\ndone\n"` | `""` |
| [SlotSwap](programs/ownership/SlotSwap/Program.mist) | 0 | `""` | `""` |
| [TaskReturn](programs/ownership/TaskReturn/Program.mist) | 1 | `""` | `"TaskReturn/out/TaskReturn.Program.g.cs: error MIST0003: The type or namespace name 'await' could not be found (are you missing a using directive or an assembly reference?)\nTaskReturn/out/TaskReturn.Program.g.cs: error MIST0003: A local or parameter named 'task' cannot be declared in this scope because that name is used in an enclosing local scope to define a local or parameter\n"` |
| [TupleChoice](programs/ownership/TupleChoice/Program.mist) | 1 | `""` | `"error MIST0736: The C# emitter does not support conversion: analysis gives no route.\n"` |
| [TwoWidths](programs/ownership/TwoWidths/Program.mist) | 1 | `""` | `"error MIST0736: The C# emitter does not support conversion: analysis gives no route.\n"` |
| [UnusedTask](programs/ownership/UnusedTask/Program.mist) | 1 | `""` | `"UnusedTask/out/UnusedTask.Program.g.cs: error MIST0003: The type or namespace name 'await' could not be found (are you missing a using directive or an assembly reference?)\nUnusedTask/out/UnusedTask.Program.g.cs: error MIST0003: A local or parameter named 'task' cannot be declared in this scope because that name is used in an enclosing local scope to define a local or parameter\n"` |
