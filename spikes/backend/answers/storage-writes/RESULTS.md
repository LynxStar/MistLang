# Shared answer spike: storage and writes

Task MIST-4568. Base `dd1abf332` (main `4cccd11ff` plus the probe programs). Source at `2f067b4ba` on `spike/backend-answer-storage-writes`; the commit that adds this report follows it. Built with .NET SDK 10.0.113 on macOS arm64. Exploration only: nothing is merged and no pull request is open.

## Result

L08, L11 and L13 now print the expected output. Each was fixed by making a routine ask a shared answer in Stage 5. No routine that decides a write gained a member kind in a list of its own; one new backend helper does switch over the three member kinds, and it is named below. `samples/AllFeaturesV2` prints its baseline, and the C# emitted for it and for every other sample is unchanged, line for line.

The spike did **not** reach one answer for the second question. Two judgements of "can this member write its receiver" existed before and still exist. They now sit side by side in one Stage 5 class, and they disagree; see [Two judgements of a member remain](#two-judgements-of-a-member-remain). That is the main finding for whoever plans the full change.

Nothing needed a new language rule, a new diagnostic or a new compiler stage.

| Program | Expected | Before (`dd1abf332`) | After (`2f067b4ba`) |
|---|---|---|---|
| `probes/L08` | both `1` | `ref method: 1`, `ref property: 0` | `ref method: 1`, `ref property: 1` |
| `probes/L11` | both `1 then 1` | `method: 1 then 1`, `getter: 1 then 0` | `method: 1 then 1`, `getter: 1 then 1` |
| `probes/L13` | both `1` | `method: 1`, `getter: 0` | `method: 1`, `getter: 1` |
| `samples/AllFeaturesV2` | `samples/__baselines__/AllFeaturesV2.out` | identical, 3863 lines, exit 0 | identical, 3863 lines, exit 0 |

The emitted line that changed in each program:

| Program | Before | After |
|---|---|---|
| L08 | `Counter __e1 = byProperty.Slot;` `_ = byProperty.Size;` `__e1.Grow<Buffer>();` (the call runs on a copy) | `Unsafe.Add(ref byProperty.Slot, (byProperty.Size switch { _ => 0 })).Grow<Buffer>();` |
| L11 | `base(__ChainArgument695(c), c.N)` | `base(__ChainArgument695(ref c), c.N)` |
| L13 | `int? v = this.Slot?.Next;` | `int? v = (MistOwnership.PresentPayload(ref this.Slot) is { IsEmpty: false } __e2 ? __e2[0].Next : default(int?));` |

## The shared answers

Both live in `Source/Mist/ProgramAnalysis` (Stage 5). Neither names C# nor uses a backend type, and Stage 4 and Stage 5 gained no dependency on the backend.

### Question 1: does this expression name storage

`StorageLocations.NotALocation` was already the shared answer and 7 backend routines already called it. What was missing was the part L08 depends on: storage that a member returns by reference. Thirteen routines each held their own list of which syntax can return a reference, and the lists differed (a call only; a call and an indexer; all three). Six now ask one answer; seven are left (S21 to S24, S62, O28 and O37 below).

New: `StorageLocations.Returned(Expression)` (`StorageLocations.cs:117`). It gives the signature of the member whose returned reference the expression names, for a call, a property read and an element read alike, or nothing. `NotALocation` and `ReturnedReference` in the same class now call it, and so do `ReadonlyReceiverPath.IsReference` (Stage 5) and the backend's `LocationResult`, `Place` and `RunsInPlace`.

### Question 2: can this use of a member write its receiver

New: `ReceiverWrites` (`ReceiverWrites.cs`), moved out of the backend, where it was `Lowering/StructWrites.cs`.

| Answer | Line | What it says |
|---|---|---|
| `Uses(node)` | 28 | Every member the node runs and the value each runs on. One list for every syntax: a call, a function reference, a property read, an extension property read, an element read with its slice and from-end members, a clone, and the getters an `is` or `switch` pattern runs. |
| `Of(node)` | 45 | The receivers the node may write: each use whose receiver is a struct value and whose member may write. |
| `By(member)` | 51 | Whether a member may write its receiver, from its body. A member with no known body writes. |
| `Keeps(member, signatures)` | 62 | Whether the flow pass proved the member leaves its receiver alone. A member with nothing proved does not keep it. |
| `To(local, code)` | 75 | Whether code may change the struct a local holds. |

A routine no longer decides from whether the syntax is a call or a property read. It asks `Uses` which member runs, then asks the member.

One new backend routine does hold a list of member kinds: `StructReceivers.Held` (`Lowering/StructReceivers.cs:38`) gives the declaring type and the flow level of a method, a property or an indexer, so that the `?.` path can treat the three alike. It is the level counterpart of `Keeps` and would move with it; I left it in the backend because the level of an extension getter is read through a backend type.

To move, the class had to drop its one backend call. `TypeNameEmitter.IsReferenceKind` became a private `IsShared` that reads the model type only.

### Two judgements of a member remain

`By` walks the body. `Keeps` reads what the flow pass proved. Before the spike these were `StructWrites.ByMember` and `StructReceivers.KeepsReceiver`, in two backend classes, and different routines called each. They are now two methods of one Stage 5 class, with the same callers as before plus the three fixes.

They disagree on a member with no body, and on any member the flow pass was not run for:

| Member | `By` (body walk) | `Keeps` (flow) |
|---|---|---|
| No body, flow proved readonly | writes | keeps |
| Empty body, nothing proved | does not write | does not keep (so: may write) |

I tried making the `?.` path ask `By` (commit `c5271cc9b`). The full suite then failed 3 tests of 38018, all hand-built emission tests that pin the flow judgement for a `?.` call:

- `StructUnsafeReachTests.AConditionalCallOfAStructsPrivateVoidMethod_UnwrapsTheOptionalBeforeTheAccessor`
- `AbsorbedWriteReachTests.AnAbsorbedWrite_KeepsAnOperandReadFromThisOutsideEveryLambda` (the `conditional` row)
- `StructReceiverEmissionTests.AnOrdinaryStructIsLentToAMemberThatMayWriteIt` (the `keeps its receiver` row)

So commit `cba4ecded` put the `?.` path back on the flow judgement, now asked for any member, and `2f067b4ba` moved that judgement into `ReceiverWrites`. I did not find a compiled program where the two disagree, and did not look for one. Making them one answer means deciding which is right for a member with no body, and changing those three tests.

Which fix uses which:

| Fix | Finds the member | Judges the member |
|---|---|---|
| L11 hosted argument | `ReceiverWrites.Of` | `By` (was: C# `readonly` spelling, calls only) |
| L13 `?.` use | `ReceiverWrites.Uses` | `Keeps` (was: `Keeps` for calls, nothing for getters) |
| L08 capture | `StorageLocations.Returned` | not a member question |

## Every routine that answered the first question

Lines are at the base commit `dd1abf332`. `E/` is `Source/Mist/Backends/CSharpTranspiler/Emitter/`, `L/` is `.../Lowering/`, `PA/` is `Source/Mist/ProgramAnalysis/`, `PM/` is `Source/Mist/ProgramModel/`.

72 backend routines: 3 now call the shared answer, 17 reach it through a routine that does or already called `NotALocation`, 1 moved, 51 are left. None was deleted.

"Left" with "not attempted" means what it says. These routines ask a wider question, such as whether C# can take a `ref` or whether storage can be named again after an `await`, and "is it storage" is one arm of a longer condition. Splitting that arm out is possible for most of them, but each split can change emitted C# on shapes no probe covers, so I did not do it blind.

| # | Routine | At base | Now | Why |
|---|---|---|---|---|
| S1 | `BodyEmitter.NotALocation` | `E/BodyEmitter.Packed.cs:45` | calls shared | already called `StorageLocations.NotALocation`, whose by-reference cases now call `StorageLocations.Returned`; code unchanged |
| S2 | `BodyEmitter.IsDirectLocation` | `E/BodyEmitter.LentLocations.cs:399` | left | asks whether C# can take `ref`; the model answer is one arm of it |
| S3 | `BodyEmitter.IsReceiverLocation` | `E/BodyEmitter.CompoundAssignment.cs:319` | calls shared | already called `StorageLocations.NotALocation`, whose by-reference cases now call `StorageLocations.Returned`; code unchanged |
| S4 | `UnitHoisting.IsLocation` | `E/UnitHoisting.cs:297` | left | asks which shapes have parts to keep, not whether the whole is storage; `ReadsElementValue` corrects it through `NotALocation` |
| S5 | `UnitHoisting.ReadsElementValue` | `E/UnitHoisting.cs:302` | calls shared | already called `StorageLocations.NotALocation`, whose by-reference cases now call `StorageLocations.Returned`; code unchanged |
| S6 | `AsyncReceiverStorage.Location` | `E/AsyncReceiverStorage.cs:13` | left | not attempted: asks for async receiver storage, which has its own rules |
| S7 | `AsyncReceiverStorage.InlineOwner` | `E/AsyncReceiverStorage.cs:51` | left | not attempted: asks for async receiver storage, which has its own rules |
| S8 | `AsyncReceiverStorage.ReturnsElementLocation` | `E/AsyncReceiverStorage.cs:57` | left | not attempted: asks for async receiver storage, which has its own rules |
| S9 | `AsyncReceiverStorage.ForwardedLocation` | `E/AsyncReceiverStorage.cs:39` | left | not attempted: asks for async receiver storage, which has its own rules |
| S10 | `BodyEmitter.LocationResult` | `E/BodyEmitter.CompoundAssignment.cs:261` | **now calls shared** | asks `StorageLocations.Returned` first; keeps its own relayed-field case, which is about emitted relays |
| S11 | `BodyEmitter.ReturnsLocation` | `E/BodyEmitter.CompoundAssignment.cs:256` | calls shared | reaches `StorageLocations.Returned` through `LocationResult`; code unchanged |
| S12 | `BodyEmitter.ReturnedRoot` | `E/BodyEmitter.SelectedReceivers.cs:50` | calls shared | reaches `StorageLocations.Returned` through `LocationResult`; code unchanged |
| S13 | `BodyEmitter.ReturnedLeaf` | `E/BodyEmitter.SelectedReceivers.cs:45` | calls shared | reaches `StorageLocations.Returned` through `LocationResult`; code unchanged |
| S14 | `BodyEmitter.ReturnedStorage` | `E/BodyEmitter.RefLocals.cs:167` | calls shared | reaches `StorageLocations.Returned` through `LocationResult`; code unchanged |
| S15 | `UnitHoisting.ReturnedLocation` | `E/UnitHoisting.HeldReceivers.cs:13` | calls shared | reaches `StorageLocations.Returned` through `LocationResult`; code unchanged |
| S16 | `UnitHoisting.WrittenLocation` | `E/UnitHoisting.ReturnedLocations.cs:12` | calls shared | reaches `StorageLocations.Returned` through `LocationResult`; code unchanged |
| S17 | `UnitHoisting.LentBeforeAwait` | `E/UnitHoisting.ReturnedLocations.cs:18` | calls shared | reaches `StorageLocations.Returned` through `LocationResult`; code unchanged |
| S18 | `UnitHoisting.HasRefReturningReceiver` | `E/UnitHoisting.ArgumentClones.cs:175` | calls shared | reaches `StorageLocations.Returned` through `LocationResult`; code unchanged |
| S19 | `UnitHoisting.ReadsReadonlyRef` | `E/UnitHoisting.ArgumentClones.cs:163` | calls shared | reaches `StorageLocations.Returned` through `LocationResult`; code unchanged |
| S20 | `UnitHoisting.ArgumentReading` | `E/UnitHoisting.Operands.cs:354` | calls shared | reaches `StorageLocations.Returned` through `LocationResult`; code unchanged |
| S21 | `BodyEmitter.ConstructionReferenceCall` | `E/BodyEmitter.ConstructionReferences.cs:188` | left | tracks constructed values through a by-reference call only; a property or indexer goes through S22 |
| S22 | `BodyEmitter.ConstructedGetterLocation` | `E/BodyEmitter.ConstructionReferences.cs:155` | left | the property and indexer half of S21; merging the two changes construction tracking, not probed |
| S23 | `BodyEmitter.EmitStaticDispatch` | `E/BodyEmitter.StaticCopyDispatch.cs:109` | left | recognises a by-reference call but not a property or indexer; moving it changes static dispatch emission, not probed |
| S24 | `LentCopies.FreshLeaf` | `L/LentCopies.cs:38` | left | recognises a by-reference call but not a property or indexer; moving it changes which values count as fresh, not probed |
| S25 | `BodyEmitter.Place` | `E/BodyEmitter.CaptureSequence.cs:209` | **now calls shared** | the by-reference case asks `StorageLocations.Returned`; this is the L08 fix |
| S26 | `BodyEmitter.RunsInPlace` | `E/BodyEmitter.CaptureSequence.cs:271` | **now calls shared** | asks `StorageLocations.Returned` instead of testing for a call |
| S27 | `BodyEmitter.NeedsWritableTemporary` | `E/BodyEmitter.LentLocations.cs:563` | left | not attempted: asks whether the emitted C# may write in place, where returned storage is one arm among several |
| S28 | `BodyEmitter.WritableField` | `E/BodyEmitter.PatternLeases.cs:512` | left | not attempted: asks whether the emitted C# may write in place, where returned storage is one arm among several |
| S29 | `BodyEmitter.PlanLocation` | `E/BodyEmitter.LentLocations.cs:342` | left | not attempted: asks whether the emitted C# may write in place, where returned storage is one arm among several |
| S30 | `BodyEmitter.PlanArgument` | `E/BodyEmitter.LentLocations.cs:235` | left | not attempted: asks whether the emitted C# may write in place, where returned storage is one arm among several |
| S31 | `BodyEmitter.PlanStorageArgument` | `E/BodyEmitter.LentLocations.cs:250` | left | not attempted: asks whether the emitted C# may write in place, where returned storage is one arm among several |
| S32 | `BodyEmitter.NeedsPrivateStorage` | `E/BodyEmitter.LentLocations.cs:304` | left | not attempted: asks whether the emitted C# may write in place, where returned storage is one arm among several |
| S33 | `BodyEmitter.SpillsAsTemporary` | `E/BodyEmitter.LentLocations.cs:538` | left | not attempted: asks whether the emitted C# may write in place, where returned storage is one arm among several |
| S34 | `BodyEmitter.LendsFieldStorage` | `E/BodyEmitter.LentLocations.cs:223` | left | not attempted: asks whether the emitted C# may write in place, where returned storage is one arm among several |
| S35 | `BodyEmitter.HeldFieldOwner` | `E/BodyEmitter.LentLocations.cs:555` | left | not attempted: asks whether the emitted C# may write in place, where returned storage is one arm among several |
| S36 | `BodyEmitter.HeldSelection` | `E/BodyEmitter.LentLocations.cs:199` | left | not attempted: asks whether the emitted C# may write in place, where returned storage is one arm among several |
| S37 | `BodyEmitter.HasStableReceiverLocation` | `E/BodyEmitter.BoundCalls.cs:207` | left | not attempted: asks whether the emitted C# may write in place, where returned storage is one arm among several |
| S38 | `BodyEmitter.RoutedReceiverLocation` | `E/BodyEmitter.BoundCalls.cs:176` | left | not attempted: asks whether the emitted C# may write in place, where returned storage is one arm among several |
| S39 | `BodyEmitter.IsReadonlyReceiverElement` | `E/BodyEmitter.BoundCalls.cs:218` | left | not attempted: asks whether the emitted C# may write in place, where returned storage is one arm among several |
| S40 | `BodyEmitter.StatementSlotBinding` | `E/BodyEmitter.SlotCallBindings.cs:44` | left | not attempted: asks whether the emitted C# may write in place, where returned storage is one arm among several |
| S41 | `BodyEmitter.FixedCompoundStorage` | `E/BodyEmitter.CompoundAssignment.cs:123` | left | not attempted: asks whether the emitted C# may write in place, where returned storage is one arm among several |
| S42 | `BodyEmitter.FlagChange` | `E/BodyEmitter.FlagChanges.cs:26` | calls shared | already called `StorageLocations.NotALocation`, whose by-reference cases now call `StorageLocations.Returned`; code unchanged |
| S43 | `BodyEmitter.WritesNatively` | `E/BodyEmitter.FlagChanges.cs:107` | calls shared | already called `StorageLocations.NotALocation`, whose by-reference cases now call `StorageLocations.Returned`; code unchanged |
| S44 | `BodyEmitter.LocationParts` | `E/BodyEmitter.FlagChanges.cs:82` | left | not attempted: asks whether the emitted C# may write in place, where returned storage is one arm among several |
| S45 | `BodyEmitter.ResumableLocationRoot` | `E/BodyEmitter.ResumableLocations.cs:78` | left | not attempted: asks whether storage can be named again after a suspension or a capture |
| S46 | `BodyEmitter.StaticLocationField` | `E/BodyEmitter.ResumableLocations.cs:174` | left | not attempted: asks whether storage can be named again after a suspension or a capture |
| S47 | `BodyEmitter.StoredPayloadRoot` | `E/BodyEmitter.ResumableLocations.cs:50` | left | not attempted: asks whether storage can be named again after a suspension or a capture |
| S48 | `BodyEmitter.CanReplayLocalLocation` | `E/BodyEmitter.ResumableLocations.cs:31` | left | not attempted: asks whether storage can be named again after a suspension or a capture |
| S49 | `BodyEmitter.CanCaptureBorrowedLocation` | `E/BodyEmitter.ResumableLocations.cs:73` | left | not attempted: asks whether storage can be named again after a suspension or a capture |
| S50 | `BodyEmitter.RepeatableLocation` | `E/BodyEmitter.PatternLeases.cs:507` | left | not attempted: asks whether storage can be named again after a suspension or a capture |
| S51 | `BodyEmitter.PlanReceiverLoan` | `E/BodyEmitter.ReceiverLoans.cs:94` | left | not attempted: asks whether storage can be named again after a suspension or a capture |
| S52 | `BodyEmitter.PlanLender` | `E/BodyEmitter.LenderPlan.cs:25` | left | not attempted: asks whether storage can be named again after a suspension or a capture |
| S53 | `BodyEmitter.SelectedField` | `E/BodyEmitter.LenderPlan.cs:156` | left | not attempted: asks whether storage can be named again after a suspension or a capture |
| S54 | `BodyEmitter.SelectedStruct` | `E/BodyEmitter.SelectedReceivers.cs:68` | left | not attempted: asks whether storage can be named again after a suspension or a capture |
| S55 | `BodyEmitter.ReachedField` | `E/BodyEmitter.CoalescedLocations.cs:63` | left | not attempted: asks whether storage can be named again after a suspension or a capture |
| S56 | `BodyEmitter.ChainedOptionalField` | `E/BodyEmitter.ConditionalCalls.cs:306` | left | not attempted: asks whether storage can be named again after a suspension or a capture |
| S57 | `BodyEmitter.AsyncLenderLocation` | `E/BodyEmitter.AsyncLoans.cs:233` | left | not attempted: asks whether storage can be named again after a suspension or a capture |
| S58 | `BodyEmitter.CanSupplyAsyncLocation` | `E/BodyEmitter.AsyncLoans.cs:304` | left | not attempted: asks whether storage can be named again after a suspension or a capture |
| S59 | `AsyncLentLocations.LenderReference` | `E/AsyncLentLocations.cs:411` | left | not attempted: asks whether storage can be named again after a suspension or a capture |
| S60 | `AsyncLentLocations.NamedLocal` | `E/AsyncLentLocations.cs:620` | left | not attempted: asks whether storage can be named again after a suspension or a capture |
| S61 | `BodyEmitter.RebindsCapturedStorage` | `E/BodyEmitter.CapturedReceivers.cs:142` | left | not attempted: asks whether storage can be named again after a suspension or a capture |
| S62 | `BodyEmitter.CanRebindCapturedLocation` | `E/BodyEmitter.CapturedReceivers.cs:154` | left | accepts a by-reference call and indexer but not a property; moving it changes captured-receiver emission, not probed |
| S63 | `BodyEmitter.BindsCapturedLocation` | `E/BodyEmitter.CapturedReceivers.cs:34` | left | not attempted: asks whether storage can be named again after a suspension or a capture |
| S64 | `BodyEmitter.EmitTrackedReceiverLocation` | `E/BodyEmitter.CapturedReceivers.cs:174` | left | not attempted: asks whether storage can be named again after a suspension or a capture |
| S65 | `CapturedReceivers.ArrayLocation` | `E/CapturedReceivers.cs:111` | left | not attempted: asks whether storage can be named again after a suspension or a capture |
| S66 | `BodyEmitter.AccessorLocation` | `E/BodyEmitter.ConstructionProperties.cs:267` | calls shared | already called `StorageLocations.NotALocation`, whose by-reference cases now call `StorageLocations.Returned`; code unchanged |
| S67 | `BodyEmitter.EmitGetterResult` | `E/BodyEmitter.ConstructionProperties.cs:133` | calls shared | already called `StorageLocations.NotALocation`, whose by-reference cases now call `StorageLocations.Returned`; code unchanged |
| S68 | `BodyEmitter.MayWriteConstructedContents` | `E/BodyEmitter.Construction.cs:628` | left | not attempted: construction tracking |
| S69 | `BodyEmitter.TryEmitConstructedAssignment` | `E/BodyEmitter.Construction.cs:520` | left | not attempted: construction tracking |
| S70 | `AsyncReceiverWrites nested Writes.Location` | `L/AsyncReceiverWrites.cs:159` | left | part of the async receiver walk, which was not touched |
| S71 | `StructWrites.Owns` | `L/StructWrites.cs:193` | moved | now private in `PA/ReceiverWrites.cs`; still its own list (it asks what a store owns, not what a member returns) |
| S72 | `AsyncReceiverLoans.NamesInnerStorage` | `L/AsyncReceiverLoans.cs:244` | left | not attempted: construction tracking |

`BodyEmitter.StatementLead` (`E/BodyEmitter.CompoundAssignment.cs:371`) calls `NotALocation` inline and is not counted.

Five of the left routines hold a list that disagrees with `Returned`: S23 and S24 know only a by-reference call, S62 knows a call and an indexer but not a property, and S21 and S22 split the three shapes between them. Each is a likely L08-style defect in waiting. I did not write programs for them.

Not counted, because they ask a different question with a storage-like list: `AsyncReceiverLoans.IsOwnMember` (`L/AsyncReceiverLoans.cs:135`), `AsyncReceiverLoans.OnReceiver` (`:250`), `UnitHoisting.NamesPlace` (`E/UnitHoisting.ReturnedLocations.cs:86`), `UnitHoisting.PlaceRoot` (`E/UnitHoisting.PlaceOperands.cs:187`), `BodyEmitter.IsPlainRead` (`E/BodyEmitter.SlotValues.cs:602`), `InstanceSlotReads.IsPlainRead` (`L/InstanceSlotReads.cs:56`), `ConstructionLowering.ReadsAgain` (`L/ConstructionLowering.MarkedSources.cs:51`), `BodyEmitter.RefStorage` (`E/BodyEmitter.RefLocals.cs:267`), `PlaceReads.MayChange` (`L/PlaceReads.cs:45`), `BodyEmitter.TracksCoalescingTarget` (`E/BodyEmitter.ConstructionCoalescing.cs:103`), `BodyEmitter.UsesStackConstructionState` (`E/BodyEmitter.ConstructionReferences.cs:322`), `ConstructionLowering.Projects` (`L/ConstructionLowering.Projections.cs:171`), `ConstructionLowering.ReadsSlot` (`L/ConstructionLowering.Aliases.cs:226`), `UnitHoisting.ReadsCopyableValue` (`E/UnitHoisting.ArgumentClones.cs:134`), `UnsafeReach.IsFixed` (`E/UnsafeReach.Accessors.cs:74`), `UnsafeReach.IsLocated` (`E/UnsafeReach.Suspension.cs:40`). `StoredLocations.Of` (`L/StoredLocations.cs:23`) and `ResultPayloads.HasLocation` (`E/ResultPayloads.cs:28`) decide by type.

### Outside the backend

39 routines in Stage 4 and Stage 5 also answer it. This list is less complete than the backend one and its lines were not checked by script. 3 now call the shared answer.

| # | Routine | At base | Now | Why |
|---|---|---|---|---|
| O1 | `StorageLocations.NotALocation` | `PA/StorageLocations.cs:19` | **now calls shared** | the by-reference cases ask `Returned` |
| O2 | `StorageLocations.NotAssignable` | `PA/StorageLocations.cs:67` | left |  Stage 4 or 5 routine; not touched |
| O3 | `StorageLocations.ReturnedReference` | `PA/StorageLocations.cs:100` | **now calls shared** | asks `Returned`, then whether it may be written through |
| O4 | `StorageLocations.CopiedHolder` | `PA/StorageLocations.cs:121` | left |  Stage 4 or 5 routine; not touched |
| O5 | `LenderStorage.Of` | `PA/Ownership/LenderStorage.cs:14` | left |  Stage 4 or 5 routine; not touched |
| O6 | `ReferenceReceivers.Refused` | `PA/ReferenceReceivers.cs:22` | left |  Stage 4 or 5 routine; not touched |
| O7 | `ReferenceReceivers.Temporary` | `PA/ReferenceReceivers.cs:52` | left |  Stage 4 or 5 routine; not touched |
| O8 | `ReferenceReceivers.IsLocationOf` | `PA/ReferenceReceivers.cs:66` | left |  Stage 4 or 5 routine; not touched |
| O9 | `ReferenceReceivers.IsGetterRead` | `PA/ReferenceReceivers.cs:84` | left |  Stage 4 or 5 routine; not touched |
| O10 | `ReferenceReceivers.IsCopied` | `PA/ReferenceReceivers.cs:105` | left |  Stage 4 or 5 routine; not touched |
| O11 | `ReferenceReceivers.Lends` | `PA/ReferenceReceivers.cs:172` | left |  Stage 4 or 5 routine; not touched |
| O12 | `ReferenceReceivers.IsDirect` | `PA/ReferenceReceivers.cs:236` | left |  Stage 4 or 5 routine; not touched |
| O13 | `ReadonlyReceiverPath.IsReference` | `PA/Rules/ReadonlyReceiverPath.cs:73` | **now calls shared** | was the same list of three shapes |
| O14 | `ReadonlyReceiverPath.IsView` | `PA/Rules/ReadonlyReceiverPath.cs:63` | left |  Stage 4 or 5 routine; not touched |
| O15 | `PositionDecision.ReadonlyReference` | `PA/Rules/PositionDecision.cs:60` | left |  Stage 4 or 5 routine; not touched |
| O16 | `ReadonlyStorage.Hit` | `PA/ReadonlyStorage.cs:111` | left |  Stage 4 or 5 routine; not touched |
| O17 | `ReadonlyParameterReceivers.WriteThrough` | `PA/Rules/ReadonlyParameterReceivers.cs:45` | left |  Stage 4 or 5 routine; not touched |
| O18 | `PositionAnalyzer.ConstrainedReceiver` | `PA/Rules/PositionAnalyzer.cs:343` | left |  Stage 4 or 5 routine; not touched |
| O19 | `ExchangeDecision.NotAnOperand` | `PA/Rules/ExchangeDecision.cs:23` | left |  Stage 4 or 5 routine; not touched |
| O20 | `ExchangeDecision.Unnamed` | `PA/Rules/ExchangeDecision.cs:222` | left |  Stage 4 or 5 routine; not touched |
| O21 | `FactFlow.ReceiverStorage` | `PA/Rules/FactFlow.Receivers.cs:53` | left |  Stage 4 or 5 routine; not touched |
| O22 | `HeldValues.StoragesOf` | `PA/Handling/HeldValues.cs:117` | left |  Stage 4 or 5 routine; not touched |
| O23 | `HeldValues.IsOwnCopy` | `PA/Handling/HeldValues.cs:150` | left |  Stage 4 or 5 routine; not touched |
| O24 | `EndedValues.IsTemporary` | `PA/Flow/EndedValues.cs:205` | left |  Stage 4 or 5 routine; not touched |
| O25 | `LentValues.ReadonlyTemporary` | `PA/Flow/LentValues.cs:21` | left |  Stage 4 or 5 routine; not touched |
| O26 | `LentValues.Fresh` | `PA/Flow/LentValues.cs:286` | left |  Stage 4 or 5 routine; not touched |
| O27 | `ReplacementLifetimes.Applies` | `PA/Flow/ReplacementLifetimes.cs:26` | left |  Stage 4 or 5 routine; not touched |
| O28 | `BodyHolders.ReturnsRef` | `PA/Refinements/BodyHolders.cs:186` | left | asks the method, not the call signature, and only for calls; moving it changes Stage 5 refinements, not probed |
| O29 | `BodyHolders.Named` | `PA/Refinements/BodyHolders.cs:191` | left |  Stage 4 or 5 routine; not touched |
| O30 | `BodyHolders.Reach` | `PA/Refinements/BodyHolders.cs:101` | left |  Stage 4 or 5 routine; not touched |
| O31 | `ReturnedStorage.Named` | `PA/Refinements/ReturnedStorage.cs:110` | left |  Stage 4 or 5 routine; not touched |
| O32 | `UsesTable.ReturnsReference` | `PA/Ownership/UsesTable.Calling.cs:399` | left |  Stage 4 or 5 routine; not touched |
| O33 | `UsesTable.StoragePlace` | `PA/Ownership/UsesTable.RetainedElements.cs:74` | left |  Stage 4 or 5 routine; not touched |
| O34 | `PurityJudge.IsValueStorage` | `PA/PurityJudge.cs:95` | left |  Stage 4 or 5 routine; not touched |
| O35 | `RefLocalScopes.Depth` | `PA/RefLocalScopes.cs:245` | left |  Stage 4 or 5 routine; not touched |
| O36 | `RefLocalScopes.LentDepth` | `PA/RefLocalScopes.cs:433` | left |  Stage 4 or 5 routine; not touched |
| O37 | `Origins.OfReferent` | `PA/Origins.cs:635` | left | same three shapes as `Returned` but returns an origin; a candidate for the next step |
| O38 | `FrameScopes.Referent` | `PA/FrameScopes.cs:52` | left |  Stage 4 or 5 routine; not touched |
| O39 | `ArgumentBinder.IsPlace` | `PM/Construction/Binding/Expressions/ArgumentBinder.cs:418` | left |  Stage 4 or 5 routine; not touched |

## Every routine that answered the second question

109 rows naming 112 backend routines (rows W66, W67 and W89 name two each). "member" means the routine asks a member; "syntax" means it looks at what kind of node it has.

3 rows became the shared answers, 7 moved with them, 7 now call a shared answer, 7 more reach one through a routine that does, 3 were deleted, 1 is partly moved, 81 are left.

| # | Routine | At base | Asks | Now | Why |
|---|---|---|---|---|---|
| W1 | `StructWrites.ByGetter` | `L/StructWrites.cs:22` | member | deleted | merged into `ReceiverWrites.By`, which takes any member |
| W2 | `StructWrites.ByMember` | `L/StructWrites.cs:27` | member | **is the shared answer** | now `ReceiverWrites.By` (`PA/ReceiverWrites.cs:51`) |
| W3 | `StructWrites.Members` | `L/StructWrites.cs:38` | syntax | moved | moved with the file to `PA/ReceiverWrites.cs`; private there |
| W4 | `StructWrites.To` | `L/StructWrites.cs:43` | syntax | **is the shared answer** | now `ReceiverWrites.To` (`PA/ReceiverWrites.cs:75`) |
| W5 | `StructWrites.Reached` | `L/StructWrites.cs:49` | member | moved | moved with the file to `PA/ReceiverWrites.cs`; private there |
| W6 | `StructWrites.Writes` | `L/StructWrites.cs:63` | member | moved | moved with the file to `PA/ReceiverWrites.cs`; private there |
| W7 | `StructWrites.Changes` | `L/StructWrites.cs:81` | syntax | moved | moved with the file to `PA/ReceiverWrites.cs`; private there; finds run members through `Uses` |
| W8 | `StructWrites.Run` | `L/StructWrites.cs:114` | syntax | **is the shared answer** | now `ReceiverWrites.Uses` (`PA/ReceiverWrites.cs:28`): every syntax that runs a member, with the member and the value it runs on |
| W9 | `StructWrites.Tested` | `L/StructWrites.cs:131` | syntax | moved | moved with the file to `PA/ReceiverWrites.cs`; private there |
| W10 | `StructWrites.Lends` | `L/StructWrites.cs:141` | syntax | moved | moved with the file to `PA/ReceiverWrites.cs`; private there |
| W11 | `StructWrites.Stores` | `L/StructWrites.cs:165` | syntax | moved | moved with the file to `PA/ReceiverWrites.cs`; private there |
| W12 | `HostedArguments.Written` | `E/HostedArguments.cs:48` | syntax | **now calls shared** | asks `ReceiverWrites.Of`; this is the L11 fix |
| W13 | `HostedArguments.WrittenReceivers` | `E/HostedArguments.cs:55` | syntax | deleted | its list of one member kind is gone |
| W14 | `StructReceivers.ByLocation(Method)` | `L/StructReceivers.cs:17` | member | left | reads the flow signature for a level or for an extension receiver; not the yes-or-no question |
| W15 | `StructReceivers.ByLocation(Property)` | `L/StructReceivers.cs:23` | member | left | reads the flow signature for a level or for an extension receiver; not the yes-or-no question |
| W16 | `StructReceivers.Level` | `L/StructReceivers.cs:28` | member | left | reads the flow signature for a level or for an extension receiver; not the yes-or-no question |
| W17 | `StructReceivers.KeepsReceiver(Method)` | `L/StructReceivers.cs:33` | member | **now calls shared** | one `KeepsReceiver(object member)` with W18; it hands the signatures it holds to `ReceiverWrites.Keeps` (`PA/ReceiverWrites.cs:62`), where the judgement now is |
| W18 | `StructReceivers.KeepsReceiver(Indexer)` | `L/StructReceivers.cs:39` | member | deleted | merged into W17, which takes any member |
| W19 | `StructReceivers.GetterLevel` | `L/StructReceivers.cs:51` | member | left | reads the flow signature for a level or for an extension receiver; not the yes-or-no question |
| W20 | `StructReceivers.LocalPassing` | `L/StructReceivers.cs:63` | member | left | reads the flow signature for a level or for an extension receiver; not the yes-or-no question |
| W21 | `ReadonlyEmission.OnMethod` | `E/ReadonlyEmission.cs:39` | member | left | answers how C# spells `readonly`, which is a backend question; no longer used to decide a write in hosted arguments |
| W22 | `ReadonlyEmission.OnProperty` | `E/ReadonlyEmission.cs:49` | member | left | answers how C# spells `readonly`, which is a backend question; no longer used to decide a write in hosted arguments |
| W23 | `ReadonlyEmission.OnGetterOf(Property)` | `E/ReadonlyEmission.cs:57` | member | left | answers how C# spells `readonly`, which is a backend question; no longer used to decide a write in hosted arguments |
| W24 | `ReadonlyEmission.OnIndexer` | `E/ReadonlyEmission.cs:67` | member | left | answers how C# spells `readonly`, which is a backend question; no longer used to decide a write in hosted arguments |
| W25 | `ReadonlyEmission.OnGetterOf(Indexer)` | `E/ReadonlyEmission.cs:74` | member | left | answers how C# spells `readonly`, which is a backend question; no longer used to decide a write in hosted arguments |
| W26 | `ReadonlyEmission.InferredReadonly` | `E/ReadonlyEmission.cs:88` | member | left | answers how C# spells `readonly`, which is a backend question; no longer used to decide a write in hosted arguments |
| W27 | `PlaceReads.MayChange` | `L/PlaceReads.cs:45` | syntax | left | asks which stored places running code may change, whatever the receiver |
| W28 | `PlaceReads.Run` | `L/PlaceReads.cs:120` | syntax | partly | the index case takes its members from `ReceiverWrites.Uses`; the rest stays, because it asks which code runs at all (constructors, setters, operators, loops), a wider question |
| W29 | `PlaceReads.Answers` | `L/PlaceReads.cs:157` | member | left | asks which stored places running code may change, whatever the receiver |
| W30 | `AsyncReceiverWrites.Of` | `L/AsyncReceiverWrites.cs:21` | member | left | async receiver analysis: a third member answer with its own alias rules; not touched |
| W31 | `AsyncReceiverWrites.ThroughQualified` | `L/AsyncReceiverWrites.cs:39` | member | left | async receiver analysis: a third member answer with its own alias rules; not touched |
| W32 | `AsyncReceiverWrites.Writes.In` | `L/AsyncReceiverWrites.cs:85` | syntax | left | async receiver analysis: a third member answer with its own alias rules; not touched |
| W33 | `AsyncReceiverWrites.Writes.OnReceiver` | `L/AsyncReceiverWrites.cs:192` | syntax | left | async receiver analysis: a third member answer with its own alias rules; not touched |
| W34 | `AsyncReceiverWrites.Writes.Calls` | `L/AsyncReceiverWrites.cs:214` | member | left | async receiver analysis: a third member answer with its own alias rules; not touched |
| W35 | `AsyncReceiverWrites.Writes.Reads(Property)` | `L/AsyncReceiverWrites.cs:273` | member | left | async receiver analysis: a third member answer with its own alias rules; not touched |
| W36 | `AsyncReceiverWrites.Writes.Reads(IndexExpression)` | `L/AsyncReceiverWrites.cs:278` | member | left | async receiver analysis: a third member answer with its own alias rules; not touched |
| W37 | `AsyncReceiverWrites.Writes.Sets(Property)` | `L/AsyncReceiverWrites.cs:283` | member | left | async receiver analysis: a third member answer with its own alias rules; not touched |
| W38 | `AsyncReceiverWrites.Writes.Sets(Indexer)` | `L/AsyncReceiverWrites.cs:289` | member | left | async receiver analysis: a third member answer with its own alias rules; not touched |
| W39 | `AsyncReceiverWrites.Writes.Slice` | `L/AsyncReceiverWrites.cs:299` | member | left | async receiver analysis: a third member answer with its own alias rules; not touched |
| W40 | `AsyncReceiverWrites.Writes.PatternReads` | `L/AsyncReceiverWrites.cs:304` | syntax | left | async receiver analysis: a third member answer with its own alias rules; not touched |
| W41 | `AsyncReceiverWrites.Writes.Stores` | `L/AsyncReceiverWrites.cs:315` | syntax | left | async receiver analysis: a third member answer with its own alias rules; not touched |
| W42 | `AsyncReceiverSignatures.Writes` | `L/AsyncReceiverSignatures.cs:28` | member | left | async receiver analysis: a third member answer with its own alias rules; not touched |
| W43 | `AsyncReceiverSignatures.WritesThroughRebind` | `L/AsyncReceiverSignatures.cs:33` | member | left | async receiver analysis: a third member answer with its own alias rules; not touched |
| W44 | `AsyncReceiverSignatures.LosesWrites` | `L/AsyncReceiverSignatures.cs:38` | member | left | async receiver analysis: a third member answer with its own alias rules; not touched |
| W45 | `AsyncReceiverSignatures.IsWritingDefault` | `L/AsyncReceiverSignatures.cs:43` | member | left | async receiver analysis: a third member answer with its own alias rules; not touched |
| W46 | `AsyncReceiverSignatures.MayAliasReceiver` | `L/AsyncReceiverSignatures.cs:58` | member | left | async receiver analysis: a third member answer with its own alias rules; not touched |
| W47 | `AsyncStructReceiver.NeedsCell` | `E/AsyncStructReceiver.cs:15` | member | left | async receiver analysis: a third member answer with its own alias rules; not touched |
| W48 | `AsyncStructReceiver.HasStorageForm` | `E/AsyncStructReceiver.cs:24` | member | left | async receiver analysis: a third member answer with its own alias rules; not touched |
| W49 | `AsyncStructReceiver.AcceptsStorage` | `E/AsyncStructReceiver.cs:37` | member | left | async receiver analysis: a third member answer with its own alias rules; not touched |
| W50 | `AsyncStructReceiver.RequiresLocation` | `E/AsyncStructReceiver.cs:42` | member | left | async receiver analysis: a third member answer with its own alias rules; not touched |
| W51 | `AsyncStructReceiver.LosesWrites` | `E/AsyncStructReceiver.cs:49` | syntax | left | async receiver analysis: a third member answer with its own alias rules; not touched |
| W52 | `BodyEmitter.LendsConditionalReceiver` | `E/BodyEmitter.ConditionalCalls.cs:34` | syntax | **now calls shared** | finds the member through `ReceiverWrites.Uses`, so a getter is asked like a call; this is the L13 fix. The member is then judged by `ReceiverWrites.Keeps`, the flow judgement calls already had |
| W53 | `BodyEmitter.WritesStoredPayload` | `E/BodyEmitter.ConditionalCalls.cs:46` | syntax | **now calls shared** | takes the member W52 found and asks `ReceiverWrites.Keeps` of it, through W17 |
| W54 | `BodyEmitter.RoutesExtensionReceiver` | `E/BodyEmitter.ConditionalCalls.cs:78` | syntax | left | extension receivers: decided by the flow answer for extensions |
| W55 | `BodyEmitter.LendsSelectedReceiver` | `E/BodyEmitter.SelectedReceivers.cs:17` | syntax | **now calls shared** | takes the use, asks `ReceiverWrites.Uses` and `By`; callers no longer pick the members |
| W56 | `BodyEmitter.LendsCalledReceiver` | `E/BodyEmitter.SelectedReceivers.cs:25` | syntax | calls shared | passes the call to W55 |
| W57 | `BodyEmitter.LendsPropertyReceiver` | `E/BodyEmitter.SelectedReceivers.cs:78` | syntax | calls shared | passes the access to W55 |
| W58 | `BodyEmitter.ResumesElementSelection` | `E/BodyEmitter.SelectedReceivers.cs:84` | syntax | calls shared | passes the index to W55 |
| W59 | `BodyEmitter.ReplaysSelectedField` | `E/BodyEmitter.SelectedReceivers.cs:104` | syntax | calls shared | passes the index to W55 |
| W60 | `BodyEmitter.LendsElementReceiver` | `E/BodyEmitter.LentLocations.cs:160` | syntax | calls shared | passes the index to W55 |
| W61 | `BodyEmitter.RoutedReceiverLocation` | `E/BodyEmitter.BoundCalls.cs:176` | syntax | left | decides how a call receiver is read; calls only, and does not ask whether the member writes |
| W62 | `BodyEmitter.CopiesExtensionReceiver` | `E/BodyEmitter.BoundCalls.cs:190` | syntax | left | extension receivers: decided by the flow answer for extensions |
| W63 | `BodyEmitter.CallReceiverReading` | `E/BodyEmitter.BoundCalls.cs:195` | syntax | left | decides how a call receiver is read; calls only, and does not ask whether the member writes |
| W64 | `BodyEmitter.StatementReceiverBinding` | `E/BodyEmitter.SlotCallBindings.cs:30` | syntax | left | decides how a call receiver is read; calls only, and does not ask whether the member writes |
| W65 | `BodyEmitter.WritesPatternReceiver` | `E/BodyEmitter.LocatedPatterns.cs:32` | syntax | left | pattern receivers of owned values: decided by Stage 5 ownership results |
| W66 | `BodyEmitter.BorrowsPatternReceiver, TestsReceiverItself` | `E/BodyEmitter.LocatedPatterns.cs:17, :27` | syntax | left | pattern receivers of owned values: decided by Stage 5 ownership results |
| W67 | `BodyEmitter.TestsLocalItself, BorrowsTested` | `E/BodyEmitter.LocatedPatterns.cs:56, :69` | syntax | left | pattern receivers of owned values: decided by Stage 5 ownership results |
| W68 | `BodyEmitter.RepeatsNarrowedWrite` | `E/BodyEmitter.ObservedArms.cs:99` | syntax | left | pattern receivers of owned values: decided by Stage 5 ownership results |
| W69 | `BodyEmitter.NarrowedWrites` | `E/BodyEmitter.ObservedArms.cs:105` | syntax | **now calls shared** | `ReceiverWrites.By` (was `ByGetter`) |
| W70 | `BodyEmitter.WritesTestedCopy` | `E/BodyEmitter.ObservedArms.cs:126` | syntax | **now calls shared** | `ReceiverWrites.By` (was `ByGetter`) |
| W71 | `BodyEmitter.SwitchObservations.WritesUnlocated` | `E/BodyEmitter.SwitchCarrierObservations.cs:68` | syntax | left | pattern receivers of owned values: decided by Stage 5 ownership results |
| W72 | `BodyEmitter.RunsGetter` | `E/BodyEmitter.SlotSubpatterns.cs:85` | syntax | left | asks whether a subpattern runs code, not whether it writes |
| W73 | `BodyEmitter.RefuseSuspendedReceiver` | `E/BodyEmitter.RefLocals.cs:136` | syntax | left | refuses by the receiver type or by any use; never asks the member |
| W74 | `BodyEmitter.ReadonlyUseRefusal` | `E/BodyEmitter.RefLocals.cs:235` | syntax | left | refuses by the receiver type or by any use; never asks the member |
| W75 | `BodyEmitter.SuppliesStorageForm` | `E/BodyEmitter.ReceiverLoans.cs:14` | syntax | left | async receiver analysis: a third member answer with its own alias rules; not touched |
| W76 | `BodyEmitter.LosesHeldStorage` | `E/BodyEmitter.ReceiverLoans.cs:86` | syntax | left | async receiver analysis: a third member answer with its own alias rules; not touched |
| W77 | `AsyncSlotReceiver.RunsWritingAnswer` | `E/AsyncSlotReceiver.cs:30` | syntax | left | async receiver analysis: a third member answer with its own alias rules; not touched |
| W78 | `AsyncSlotReceiver.Answers` | `E/AsyncSlotReceiver.cs:89` | member | left | async receiver analysis: a third member answer with its own alias rules; not touched |
| W79 | `AsyncLentLocations.NeedsLocationArgument` | `E/AsyncLentLocations.cs:112` | member | left | async receiver analysis: a third member answer with its own alias rules; not touched |
| W80 | `UnsafeReach.HoldsReceiver` | `E/UnsafeReach.Suspension.cs:32` | syntax | left | any call holds the receiver; never asks the member |
| W81 | `AsyncAccessorReceiver.ForPromoted` | `E/AsyncAccessorReceiver.cs:13` | member | left | async receiver analysis: a third member answer with its own alias rules; not touched |
| W82 | `AsyncAccessorReceiver.At` | `E/AsyncAccessorReceiver.cs:35` | syntax | left | async receiver analysis: a third member answer with its own alias rules; not touched |
| W83 | `AsyncCallGraph.DropWritesReceiver` | `L/AsyncCallGraph.cs:143` | member | left | async receiver analysis: a third member answer with its own alias rules; not touched |
| W84 | `StoredDefaults.Writes` | `L/StoredDefaults.cs:89` | member | left | async receiver analysis: a third member answer with its own alias rules; not touched |
| W85 | `StoredDefaults.RunsOnReceiver` | `L/StoredDefaults.cs:109` | syntax | left | async receiver analysis: a third member answer with its own alias rules; not touched |
| W86 | `SlotWriters.Of` | `L/SlotWriters.cs:57` | syntax | left | async receiver analysis: a third member answer with its own alias rules; not touched |
| W87 | `SlotWriters.Contains` | `L/SlotWriters.cs:25` | member | left | async receiver analysis: a third member answer with its own alias rules; not touched |
| W88 | `CellDefaults.IsRoot` | `L/CellDefaults.cs:73` | member | left | async receiver analysis: a third member answer with its own alias rules; not touched |
| W89 | `ReceiverDefaults.RunOn, Reaches` | `L/ReceiverDefaults.cs:25, :41` | member | left | async receiver analysis: a third member answer with its own alias rules; not touched |
| W90 | `AsyncReceiverLoans.HoldsReceiver` | `L/AsyncReceiverLoans.cs:88` | syntax | left | async receiver analysis: a third member answer with its own alias rules; not touched |
| W91 | `AsyncReceiverLoans.CallsOnReceiver` | `L/AsyncReceiverLoans.cs:184` | syntax | left | async receiver analysis: a third member answer with its own alias rules; not touched |
| W92 | `AsyncReceiverLoans.LendsBeforeArguments` | `L/AsyncReceiverLoans.cs:217` | syntax | left | async receiver analysis: a third member answer with its own alias rules; not touched |
| W93 | `AsyncReceiverLoans.Uses` | `L/AsyncReceiverLoans.cs:224` | syntax | left | async receiver analysis: a third member answer with its own alias rules; not touched |
| W94 | `ExtensionPropertyCalls.Getter` | `L/ExtensionPropertyCalls.cs:16` | syntax | left | extension receivers: decided by the flow answer for extensions |
| W95 | `LocalReceiverLambdas.Enter` | `L/LocalReceiverLambdas.cs:37` | member | left | a declared fact about a lambda |
| W96a | `UnitHoisting.MayChange` | `E/UnitHoisting.EmptySpreads.cs:55` | syntax | left | asks whether code runs or may store at all, or how an operand is read; not the member question |
| W96b | `UnitHoisting.ChangesLater` | `E/UnitHoisting.EmptySpreads.cs:73` | syntax | calls shared | `ReceiverWrites.To` (was `StructWrites.To`) |
| W96c | `UnitHoisting.RunsCode` | `E/UnitHoisting.EmptySpreads.cs:86` | syntax | left | asks whether code runs or may store at all, or how an operand is read; not the member question |
| W96d | `UnitHoisting.MayBeWrittenElsewhere` | `E/UnitHoisting.EmptySpreads.cs:93` | syntax | calls shared | `ReceiverWrites.To` (was `StructWrites.To`) |
| W96e | `UnitHoisting.Writes` | `E/UnitHoisting.EmptySpreads.cs:104` | syntax | left | counts any method call on a struct as a write and leaves getters to `ReceiverWrites.To`; correct but split |
| W96f | `UnitHoisting.MayStore` | `E/UnitHoisting.PlaceOperands.cs:87` | syntax | left | asks whether code runs or may store at all, or how an operand is read; not the member question |
| W96g | `UnitHoisting.ReplayableReceiver` | `E/UnitHoisting.Operands.cs:169` | syntax | left | asks whether code runs or may store at all, or how an operand is read; not the member question |
| W96h | `UnitHoisting.KeepsReceiver` | `E/UnitHoisting.PlaceOperands.cs:176` | syntax | left | calls W17, but still lists only a call and an indexer, so a getter read counts as writing (safe, costs a copy) |
| W96i | `UnitHoisting.CopiesReadonlyRefReceiver` | `E/UnitHoisting.ArgumentClones.cs:145` | syntax | left | method calls only, decided by the C# `readonly` spelling; a candidate for `ReceiverWrites.Of`, not probed |
| W96j | `UnitHoisting.HasOperandEffect` | `E/UnitHoisting.ArgumentClones.cs:183` | syntax | left | asks whether code runs or may store at all, or how an operand is read; not the member question |
| W96k | `UnitHoisting.Operands` | `E/UnitHoisting.Operands.cs:16` | syntax | left | asks whether code runs or may store at all, or how an operand is read; not the member question |
| W96l | `UnitHoisting.Callee` | `E/UnitHoisting.Operands.cs:237` | syntax | left | asks whether code runs or may store at all, or how an operand is read; not the member question |
| W96m | `UnitHoisting.MemberReceiver` | `E/UnitHoisting.Operands.cs:401` | syntax | left | asks whether code runs or may store at all, or how an operand is read; not the member question |
| W96n | `UnitHoisting.ElementReceiver` | `E/UnitHoisting.Operands.cs:409` | syntax | left | asks whether code runs or may store at all, or how an operand is read; not the member question |

Not counted, because they ask about receiver identity or location: `SelfRunDefaults.KeepsReceiver` (`L/SelfRunDefaults.cs:56`), `UnionSpecialization.RunsCopy` (`L/UnionSpecialization.CopiedBodies.cs:147`), `AsyncReceiverStorage.Location` (`E/AsyncReceiverStorage.cs:13`), `BodyEmitter.NeedsWritableTemporary` (`E/BodyEmitter.LentLocations.cs:563`), `AsyncPromotion.TakesReceiver` (`L/AsyncPromotion.cs:124`), `LocalReceiverReach.Find` (`L/LocalReceiverReach.cs:34`), `ConstructionLowering.TracksReceiver` (`L/ConstructionLowering.cs:333`), `UnitHoisting.MayExposeLocation` (`E/UnitHoisting.cs:110`), `UnitHoisting.OnlyNamesPlace` (`E/UnitHoisting.ReturnedLocations.cs:45`). `BodyEmitter.EmitForEach` (`E/BodyEmitter.ForEach.cs:13`) and the slice case at `E/BodyEmitter.cs:1738` ask `NeedsCell` inline.

The left routines fall into four groups, and each group is a separate piece of work:

1. **Async receivers** (W30 to W51, W75 to W79, W81 to W93). A third judgement of a member, `AsyncReceiverWrites`, with its own alias rules. It treats a method with no body as writing and a getter with no body as not writing.
2. **How C# spells `readonly`** (W21 to W26). A backend question, and correctly so. `UnitHoisting.CopiesReadonlyRefReceiver` (W96i) still uses it to decide a write, for calls only.
3. **Calls only, by syntax** (W61, W63, W64, W73, W74, W80, W96e, W96g, W96h, W96i). These are where the next L11 would come from. W96h has no property case, so a getter read counts as writing; that costs a copy and loses nothing.
4. **Pattern receivers** (W65 to W68, W71). Decided by Stage 5 ownership results for owned values.

### Outside the backend

57 routines in 24 files, lines not checked by script. None was changed. `ValueWrites` (Stage 5) is a fourth judgement: it treats a member with no known body as not writing, the opposite of `ReceiverWrites.By`, and it follows setters and enumerators, which `ReceiverWrites.Uses` does not.

- `PA/ValueWrites.cs`: By:18 ThroughParameter:23 ThroughReference:28 To:36 Run:86 Read:113
- `PA/ReadonlyInference.cs`: IsReadonly:42 IsReadonlyGetter:58,:63 IsReadonlySetter:68 Declared:78 Writes(node):202 Writes(target):253 Unproven:452 UnprovenGetter:474 UnprovenSetter:501
- `PA/PurityInference.cs`: IsReadonly:143 IsReadonlyGetter:148,:153
- `PA/PurityJudge.Exits.cs`: ExitDropEffects:59
- `PA/PurityJudge.Calls.cs`: JudgeFrozenReceiver:243
- `PA/UnknownViewPlaces.cs`: Written:25 Target:94 Called:117
- `PA/UnknownViewReferences.cs`: LostWrite:40 Reached:47
- `PA/Rules/ReadonlyLocalReceivers.cs`: HeldReceiver.Admits:17 MutableCall:45 KeepsReceiver:61 CallOf:73 MutableGetter:84 ReadIndex:110
- `PA/Rules/ReadonlyLocalReceivers.Implicit.cs`: MutableImplicitCall:29 MutableConstrainedReads:61 MutableFormatter:96
- `PA/Rules/ReadonlyParameterReceivers.cs`: WriteThrough:45
- `PA/Rules/ReadonlyAnalyzer.cs`: CloneWrites:334 (+ per-node switch :161)
- `PA/Rules/PositionAnalyzer.cs`: JudgeAccessor:263 JudgeReceiver:320
- `PA/Rules/EscapeAnalyzer.Frames.cs`: WritesReceiver:172
- `PA/ExtensionReceivers.cs`: BorrowedLocation:11
- `PA/ReadonlyStorage.cs`: ChangesReceiver:106 StoresItsValue:168
- `PA/Refinements/FieldEffects.cs`: MayWrite:21 Writes:31 KeepsReceiver:88
- `PA/Refinements/UnseenWrites.cs`: Stores:93
- `PA/Refinements/ObjectReach.cs`: Written:102
- `PA/Ownership/Levels.cs`: OfMethod:12 OfDrop:17 OfAbstractMember:22 OfGetter:27 OfSetter:37
- `PA/Ownership/Signatures.cs`: Of:20 OfGetter:25 OfSetter:30
- `PA/Ownership/UsesTable.Calling.cs`: CannotChange:410
- `PA/Ownership/UsesTable.Patterns.cs`: WritablePatternReceiver:512
- `PA/Ownership/OwnershipResults.cs`: WritablePatternReceiverOf:131
- `PA/Origins.cs`: LevelOf:588 ReceiverLevel:593
- `PA/Handling/HandlingCheck.cs`: Changes:89 ChangesInstance:258
- `PM/Construction/Binding/StorageWrites/StorageWriteSummaries.cs`: TryWrites:43 FromSignature:76
- `PM/Construction/Binding/StorageWrites/StorageEffects.cs`: Collect:34

## Size of the change

From `git diff --numstat -M dd1abf332..2f067b4ba`:

| | Added | Removed | Files |
|---|---|---|---|
| Source | 201 | 119 | 14 (1 moved: `StructWrites.cs` to `ReceiverWrites.cs`) |
| Tests | 225 | 6 | 4 (1 moved: `StructWritesTests.cs` to `ReceiverWritesTests.cs`) |
| Variant programs | 343 | 0 | 6 |

- **Existing tests with changed expectations: 0.** The 6 removed test lines are the moved file's namespace, class name and `using`, and three assertions that call `ReceiverWrites.By` where they called `StructWrites.ByGetter` or `ByMember`. The expected values are the same.
- **New test cases: 46**, none of which compiles a program. Tier 1: `MemberUseTests` (23 cases: which member each syntax runs, and the flow judgement for each member kind). Tier 2: `ReceiverWritesTests` (8 cases for `Of`), `StorageLocationTests` (11 cases for `Returned`), `StructReceiverEmissionTests` (4 cases: a `?.` getter is lent on the same judgement as a `?.` call).
- **Emitted lines that differ in `samples/AllFeaturesV2/out`: 0**, over 248 C# files (`diff -r -x bin -x obj`).
- **Emitted lines that differ across all of `samples/`: 0.** Each of the 121 sample projects was built with a compiler from the base commit and with the new one. 117 build with both and emit 2093 C# files, identical line for line. The other 4 (`ClrRefReadonly`, `Tuples`, `TypeAliases`, `TypeUnions`) are refused by both compilers with `MIST0108`, no entry point, so they emit nothing to compare.

## Checks

| Check | At | Result |
|---|---|---|
| `dotnet build Mist.slnx` | `dd1abf332` | 0 warnings, 0 errors |
| `dotnet build Mist.slnx` | `2f067b4ba` | 0 warnings, 0 errors |
| `dotnet format Mist.slnx --verify-no-changes` | `2f067b4ba` | exit 0 |
| Full suite, `tools/test-ledger/run.sh` | `c5271cc9b` | failed: 3 of 38018 in `Mist.Tests` (the three tests named above) |
| Full suite, `tools/test-ledger/run.sh` | `cba4ecded` | passed: 46 + 331 + 935 + 38022, 0 failed |
| Full suite, `tools/test-ledger/run.sh` | `2f067b4ba` | passed: 46 + 331 + 935 + 38035, 0 failed |
| `samples/AllFeaturesV2` | `2f067b4ba` | exit 0, output identical to the baseline, 0 emitted lines differ |
| All 121 samples, emitted C# against the base compiler | `2f067b4ba` | 0 lines differ in 2093 files; 4 samples refused by both |
| L08, L11, L13 | `2f067b4ba` | all expected output |

The suite ran with `DOTNET_USE_POLLING_FILE_WATCHER=1`. No test was flaky in the three runs.

## Variants

Three more programs, in `variants/`, to see how far each fix reaches. Run one with `dotnet run --project Source/Mist.CLI -- run spikes/backend/answers/storage-writes/variants/V1 --quiet`.

| Program | Line | Before | After |
|---|---|---|---|
| V1 | `ref indexer` (a by-reference indexer with a capture) | `1` | `1` |
| V1 | `nested field` (a field of what a by-reference property returns, with a capture) | `0` | `1` |
| V1 | `no capture` | `2 2` | `2 2` |
| V2 | `indexer` (a writing indexer getter in a hosted argument) | `1 then 0` | `1 then 1` |
| V2 | `pattern` (a writing getter in a pattern in a hosted argument) | `1 then 0` | `1 then 0` |
| V2 | `reader` (a getter that writes nothing) | `0 then 0` | `0 then 0` |
| V3 | `argument` (`?.` getter as an argument) | `12 stored 0` | `12 stored 1` |
| V3 | `coalesced` (`?.` getter under `??`) | `1 stored 0` | `1 stored 1` |
| V3 | `absent` | `-1 stored 0` | `-1 stored 0` |
| V3 | `reader` (a getter that writes nothing; plain `?.` is kept) | `0 stored 0` | `0 stored 0` |
| V3 | `chained` (`a?.b?.Getter`) | `1 stored 0` | `1 stored 1` |
| V3 | `local` | `1 1` | `1 2` |
| V3 | `struct field` | `1 1` | `1 2` |

Besides the three probes, the same changes fixed seven wrong lines here: one in V1, one in V2 and five in V3. All "before" values were printed by a compiler built from the base commit. The V2 `pattern` line is unchanged: the hosted method now takes the struct by `ref`, but a C# pattern still runs the getter on a copy. Probe L12 classed that copy as correct, so I left it; in a hosted argument it is at least inconsistent with the indexer line beside it.

## What got worse, and what may have

Nothing measured got worse: no test expectation changed, and every sample emits the same C#. These are the places where behaviour changed without a check that would catch a mistake:

1. **Hosted arguments judge a call by the body walk now.** Before, a call was judged by whether C# would spell the method `readonly`. A method the walk cannot see into (a .NET struct method, an abstract member) now counts as writing, so the hosted method takes `ref` where it took a copy. A method the walk proves harmless takes a copy where it may have taken `ref`. Only L11 and V2 exercise this. A hosted argument on an owned struct is unprobed: I could not write a valid program for it.
2. **By-reference properties and indexers now run in place in a capture sequence**, for every operand `Place` handles, not only a receiver. Only the receiver shape (L08, V1) was run.
3. **`IsShared` knows less than the emitter routine it replaced.** The emitter routine consulted backend state for a type parameter bounded by a class. The model version reads the declared constraint only. A struct wrongly taken for shared would lose a write; I found no program that shows it and did not build one for a class-bounded parameter.
4. **A `?.` getter is lent only where a value is wanted.** The statement, branch and hoisting paths that exist for a `?.` call were not generalised. A `?.` getter whose result is a union, one inside a statement that also awaits, an extension property through `?.`, and an element read through `?[ ]` are unprobed.
5. **Compile time was not measured.** `ReceiverWrites.By` walks bodies without a cache and is now asked for every use in a hosted argument.

## Limits of what was checked

- The inventories came from two read-only sweeps. 179 of 180 backend lines matched the base commit when checked by script and the one mismatch was corrected. The lists outside the backend were not checked.
- "Left" routines were read, not run. Where the table says a routine's list disagrees with the shared answer, that is from reading it.
- Only AllFeaturesV2 was run and compared against a baseline by output. The other samples were compared by emitted C# only, which is the stronger check for an unchanged program but says nothing new about the three fixed shapes: no sample contains them, or its C# would differ.
- The book snippet check was not run.

## Defects found in passing

No task was created or changed.

- **A struct method cannot return a reference to its own field** (`MIST0268`). I hit this writing V4. It closes one way a returned reference could alias the receiver, so it is not a defect, but it is why no program here has a struct that returns its own storage.
- **V2 `pattern`**: a writing getter inside a pattern in a hosted constructor argument loses its write (`1 then 0`), where the same getter read directly keeps it. Same cause as L12, which was classed correct.
- **`UnitHoisting.KeepsReceiver`** (`E/UnitHoisting.PlaceOperands.cs:176`) has a call case and an indexer case and no property case. A property read on a held receiver is treated as writing. Safe, but it is the same private-list pattern as L11.
- **Four judgements of "does this member write its receiver"** give different answers for a member with no body: `ReceiverWrites.By` says it writes; `ReceiverWrites.Keeps` says it writes unless flow proved otherwise; `AsyncReceiverWrites` says a method writes and a getter does not; `ValueWrites` says it does not.

## Not reached

- One judgement of a member in place of `By` and `Keeps`.
- The 51 routines left for the first question and the 81 left for the second.
- The Stage 4 and Stage 5 lists, beyond the three that held the same list as `Returned`.
- A program for an owned struct in a hosted argument, for a class-bounded type parameter, and for each "left" routine whose list disagrees with the shared answer.
