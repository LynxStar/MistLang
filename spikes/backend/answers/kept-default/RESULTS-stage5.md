# L22: one answer for a call in an inherited body, asked by Stage 5 and the emitter

MIST-4575, on branch `spike/backend-answer-kept-default`, after [MIST-4573's report](RESULTS.md). Exploration only.

## Result

`L22/b` is now refused at `leaf.Go()` with `MIST0250` (`RefStructBoxed`), the diagnostic the ref struct rule already reports. `root.Go()` in the same program is not reported. No diagnostic code and no rule was added.

The expectation in the brief held. The rule followed the `Label()` call inside the inherited `Go` to `Leaf`'s own `Label`. It now follows it to the member `Root` has, the default.

The question "which member does a call on `this` run in a body a struct inherits" has one answer in Stage 5, in the new [`WrittenAnswers`](../../../../Source/Mist/ProgramAnalysis/WrittenAnswers.cs). The ref struct rule asks it. One emitter routine asks it too, and that changed one more program's output on ordinary structs, from wrong to right (see [Outputs that changed](#outputs-that-changed-without-a-refusal)).

One program that was refused before is accepted now, correctly ([`q-rev2`](#a-program-that-was-refused-before-and-is-accepted-now)).

Two things are still open and are not fixed here:

- Two accepted programs still print the derived struct's `-1`, because the emitter's `BoxesThis` guard is wider than the rule ([guards](#the-emitters-guards)).
- A default that an inherited body calls runs the derived struct's member for its own calls, on ordinary structs too ([found in passing](#found-in-passing)).

Measured with .NET SDK 10.0.113 on macOS, every build, test and program run under `taskpolicy -a`. "Before" is the compiler built from `c1416805d`. "After" is the compiler built from the source tree of `e0d093186`.

## Step 1: the three programs before any change

| Program | Before |
| --- | --- |
| [`L22/b`](../../probes/L22/b/Program.mist) as it is | `Go on the base:    101`, `Go on the derived: -1`, exit 0 |
| `L22/b` with `Leaf` not declaring `Label` ([`b-nolabel`](stage5-probes/b-nolabel/Program.mist)) | `Program.mist(33,53): error MIST0250` at `leaf.Go()`, exit 1 |
| `L22/b` with `Leaf` an ordinary struct ([`b-ordinary`](stage5-probes/b-ordinary/Program.mist)) | `101` on both, exit 0 |

So the rule already refused the inherited body when `Leaf` had no `Label`, and declaring `Label` on `Leaf` switched the refusal off. That is the derived struct's answer being used for a body `Root` wrote.

An existing test held that answer in place: `AnInheritedBodyCallingADefaultThatBoxes_IsRefusedUnlessTheRefStructAnswersTheDefault(answered: true, refused: false)` in `RefStructMembersTests`.

## What each program gave before and after

Every program is in [`stage5-probes/`](stage5-probes/) or [`probes/L22/`](../../probes/L22/). `Leaf` is a ref struct that inherits `Root` unless the row says otherwise. "Boxing default" is `L22/b`'s `Label`, whose body is `Taking(this)`. "Plain default" is a `Label` whose body is `Taking()`.

| Program | What it is | Before | After |
| --- | --- | --- | --- |
| `L22/b` | boxing default, `Leaf` declares `Label` | `101`, `-1` | `MIST0250` at 37:53 (`leaf.Go()`), one diagnostic |
| `b-nolabel` | `Leaf` declares nothing | `MIST0250` at 33:53 | same |
| `b-ordinary` | `Leaf` an ordinary struct | `101`, `101` | same, emitted C# identical |
| `L22/a` | async default that writes | `MIST0626` at 6:5 | same |
| `L22/c` | async default calling an async slot | `MIST0626` at 5:5 | same |
| `q-relist` | `Leaf : Root, IHold` declares `Label` | `101`, `-1` | `MIST0250` at `leaf.Go()` |
| `q-gen` | `Root<T> : IHold<T>`, `Leaf : Root<int>` | `101`, `-1` | `MIST0250`, names `IHold<int>` |
| `q-prop` | the inherited body is a property getter | `7`, `-1` | `MIST0250` at `leaf.Read` |
| `q-indirect` | `Go` calls an inherited `Inner`, which calls `Label` | `101`, `-1` | `MIST0250` at `leaf.Go()` |
| `q-mid` | ordinary `Mid : Root` declares `Label`, `Leaf : Mid` | `leaf.Again()` `-1`, `leaf.Go()` `-1` | `MIST0250` at `leaf.Go()` only. `leaf.Again()`, written by `Mid`, is accepted |
| `q-with` | `Leaf` maps `Mine as Label` in a `with` block | `MIST0003`: "The name 'Label' does not exist in the current context" | `MIST0250` at `leaf.Go()` |
| `q-relist-qual` | `Leaf : Root, IHold` with `int IHold.Label()` | `MIST0003`: "cannot convert from 'Leaf' to 'IHold'" | `MIST0250` at `leaf.Go()` |
| `q-midmap-again`, `q-midmap-go` | ordinary `Mid` maps `Own as Label`, `Mid.Again` calls `Label()`, `Leaf : Mid` | `MIST0003`, twice | `MIST0250` at the call on `leaf` |
| `q-leaflabel-ref` | as above, and `Leaf` declares `Label` | `-2`, `-2` | `MIST0250` at both calls on `leaf` |
| `q-qual` | `Leaf` qualifies `Label` without listing `IHold` | `MIST0634` | `MIST0634` and `MIST0250` |
| `q-rev2` | plain default, `Leaf` maps `Boxing as Label`, where `Boxing` is an inherited member that stores `this` as an `IHold` | `MIST0250` at `leaf.Go()` | accepted: `101`, `101` |
| `q-uncalled` | `L22/b` without the `leaf.Go()` call | accepted, runs | same output. `Leaf.Go` is now emitted as a throw |
| `n3-ref` | plain default, `Leaf` declares `Label` | `101`, `101` | same, emitted C# identical |
| `n3-with`, `n3-relist`, `n3-ord` | plain default with a mapping, a relisting, an ordinary `Leaf` | `101`, `101` | same, emitted C# identical |
| `q-with-ord`, `q-midmap-ord3` | the mapping shapes on ordinary structs | `101` everywhere | same, emitted C# identical |
| `q-leaflabel-ord`, `q-leaflabel-ordplain`, `q-leaflabel-refplain` | `Mid` maps the default, `Leaf` declares `Label`, nothing boxes or `Leaf` is ordinary | `leaf.Again()` prints `-2` | `leaf.Again()` prints `101` |
| `t-switch`, `t-is` | default body is `this switch { _ => 101 }` or `this is var same` | `101`, `-1` | same: still `-1` |
| `n2-ord`, `n2-ref` | default `D` calls default `E`, `Leaf` declares `E`, `Root.Go` calls `D` | `101`, `102` | same |

## The shared answer

[`WrittenAnswers.At(receiver, writer, closing, slot)`](../../../../Source/Mist/ProgramAnalysis/WrittenAnswers.cs#L24) gives the member a use of a slot by name on `this` runs, in a body `writer` wrote, when the body runs on `receiver`. It asks the existing answers (`QualifiedAnswers.At`, `ConformanceAnswers`) as the writer, closed the way the receiver reaches it ([`Seen`](../../../../Source/Mist/ProgramAnalysis/WrittenAnswers.cs#L18)). It holds three facts:

1. **The writer's members answer, not a nearer struct's.** A member or a qualified member of a struct below the writer answers that struct's own bodies only. This is the static dispatch of `specs/struct-inheritance/requirements.md`.
2. **A `with` mapping answers its closing and never a name.** In the body of the struct that maps a default, the default's name still means the default. I did not expect this and measured it: `q-midmap-ord3` prints `101` for `mid.Again()` where `Mid` maps `Own as Label` and `Own` returns `-1`. The existing emitter comment on `AncestorsCalling` says the same.
3. **A use inside a default has no writer.** A default is copied into each struct that takes it, so it is answered as the struct it runs on answers the closing, a mapping included. This is what the rule and the emitter both did before, and it is unchanged.

Fact 2 came from a second pass. The first version of the change took the writer's mapping as the answer, and `q-midmap-again` still reached C# with `MIST0003`.

## The routines that answer the question

"Base" means the member the writer of the body has. "Derived" means the member of the struct the body runs on.

### Stage 5

| Routine | Before | Now |
| --- | --- | --- |
| [`RefStructMembers.Defaulted`](../../../../Source/Mist/ProgramAnalysis/RefStructMembers.cs#L107), through [`RefStructDefaults.Called`](../../../../Source/Mist/ProgramAnalysis/RefStructDefaults.cs#L80): a call in an inherited body to a slot with a default | Derived. `QualifiedAnswers.At(receiver, ...)` and the removed `IsFilled(receiver, ...)` took the ref struct's qualified member, mapping or plain member | Calls `WrittenAnswers.At` with the writer. Base |
| [`RefStructMembers.Answering`](../../../../Source/Mist/ProgramAnalysis/RefStructMembers.cs#L96) and [`Answers`](../../../../Source/Mist/ProgramAnalysis/RefStructMembers.cs#L260): a use in an inherited body of a slot a struct member fills | Derived. The removed `Answered` and `ConformanceAnswers` over `Fillers(receiver)` | Calls `WrittenAnswers.At` with the writer. Base |
| [`RefStructMembers.Boxed`](../../../../Source/Mist/ProgramAnalysis/RefStructMembers.cs#L50), a struct member the body names directly | Base. The binder bound it | Unchanged. It now hands the writer on, taken in [`Inherited`](../../../../Source/Mist/ProgramAnalysis/RefStructMembers.cs#L294) |
| `RefStructDefaults.Called` and `RefStructMembers.Answering` when asked from [`RefStructDefaults.Boxed`](../../../../Source/Mist/ProgramAnalysis/RefStructDefaults.cs#L40): a call inside a default | Derived | Unchanged, through `WrittenAnswers.At` with no writer (fact 3) |
| [`RefStructDefaults.BoxedBy`](../../../../Source/Mist/ProgramAnalysis/RefStructDefaults.cs#L21) and [`RefStructMembers.Answered`](../../../../Source/Mist/ProgramAnalysis/RefStructMembers.cs#L91), from `JudgeDefault` and `JudgeInherited` in [`RefStructPositionAnalyzer`](../../../../Source/Mist/ProgramAnalysis/Rules/RefStructPositionAnalyzer.cs#L148) | The struct the use is written on | Unchanged. Not an inherited body |
| [`QualifiedAnswers.Qualifying`](../../../../Source/Mist/ProgramAnalysis/QualifiedAnswers.cs#L71), [`Call`](../../../../Source/Mist/ProgramAnalysis/QualifiedAnswers.cs#L137) and [`At`](../../../../Source/Mist/ProgramAnalysis/QualifiedAnswers.cs#L167) with their `writer` parameter | Base, for qualified members and mappings only. Only the emitter passed a writer. The rule never did | Left. See below |

### Backend

| Routine | Gives | Now |
| --- | --- | --- |
| [`DefaultMemberDuplication.AnswersByDefault`](../../../../Source/Mist/Backends/CSharpTranspiler/Lowering/DefaultMemberDuplication.cs#L458), used by [`AncestorsCalling`](../../../../Source/Mist/Backends/CSharpTranspiler/Lowering/DefaultMemberDuplication.cs#L447) and `QualifiedCall.KeptDefaultName` | Base. It worked the answer out itself over the ancestor's fillers and mappings | **Calls `WrittenAnswers.IsDefault`.** It keeps its own question of which closings the ancestor answers in C# (`AbsorbedAbstracts.WithWithheld`) |
| [`BodyEmitter`](../../../../Source/Mist/Backends/CSharpTranspiler/Emitter/BodyEmitter.cs#L97) and [`AccessorEmitter`](../../../../Source/Mist/Backends/CSharpTranspiler/Emitter/AccessorEmitter.cs#L39), which write an inherited member without its body | Asked `RefStructMembers.Boxed` already | Get the shared answer with no change of their own |
| `boxed` in [`DefaultMemberDuplication.Select`](../../../../Source/Mist/Backends/CSharpTranspiler/Lowering/DefaultMemberDuplication.cs#L111) | Asked `RefStructDefaults.Boxed` already | Unchanged |
| [`QualifiedCall.KeptDefaultName`](../../../../Source/Mist/Backends/CSharpTranspiler/Lowering/QualifiedCall.cs#L280), [`KeepsDefault`](../../../../Source/Mist/Backends/CSharpTranspiler/Lowering/QualifiedCall.cs#L275), [`ThroughSelectedDefault`](../../../../Source/Mist/Backends/CSharpTranspiler/Lowering/QualifiedCall.cs#L535), [`StoredDefaults.Called` and `IsKeptForWriter`](../../../../Source/Mist/Backends/CSharpTranspiler/Lowering/StoredDefaults.cs#L46), `AbstractDispatch.Answer` | Base, when a copy was kept for the writer (`CalledFrom`). Nothing when the copy was refused | Left. They look up a copy the emitter made. They choose no member |
| [`QualifiedCall.Name`](../../../../Source/Mist/Backends/CSharpTranspiler/Lowering/QualifiedCall.cs#L55), its last steps: [`InheritedDefaultName(emitted, selected)`](../../../../Source/Mist/Backends/CSharpTranspiler/Lowering/QualifiedCall.cs#L298), then no name at all | **Derived.** With no kept copy it writes the slot's own name, and C# binds that name in the flattened struct to the derived struct's member. This is where `L22/b` got `-1` | Left. Not a drop-in: when the copy is refused there is no member on the derived struct that the base's answer could name. The fix for that case is the refusal, not a name |
| `QualifiedCall.Name`, [`Callee`](../../../../Source/Mist/Backends/CSharpTranspiler/Lowering/QualifiedCall.cs#L252), [`SelectedQualified`](../../../../Source/Mist/Backends/CSharpTranspiler/Lowering/QualifiedCall.cs#L593), [`Written`](../../../../Source/Mist/Backends/CSharpTranspiler/Lowering/QualifiedCall.cs#L309) through `QualifiedAnswers.Call` and `At` with `writer` | Base, for qualified members. For a mapping they take the writer's mapped member and then spell the writer's own name for it | Left. `Call` returns every closing's answer behind its own `Engages` test, and these callers branch on a mapped answer to pick a spelling. Moving them is a rewrite of `Name`, not a swap. I did not find a program where they disagree with `WrittenAnswers` after this change |
| [`KeptDefaults.Refused`, `BoxesThis`, `CallsForStorage`](../../../../Source/Mist/Backends/CSharpTranspiler/Lowering/KeptDefaults.cs#L24) | Decide that no copy is kept, which hands the call to the derived struct's member through `Name` above | Left, as the brief asks. See the next section |
| [`NamedDefaults.Includes`](../../../../Source/Mist/Backends/CSharpTranspiler/Lowering/NamedDefaults.cs#L28) | Base. It counts a call on `this` for each struct that takes the body | Left. It records calls, it does not choose a member |
| `DefaultMemberDuplication.CalledOnThis`, `RestatedCalls.Answer`, `QualifiedCall.RestatedAnswer` and `Plain`, `CellDefaults.RunsDefault`, `KeptDefaults.CallsForStorage` | Derived, for calls inside a default restated on a struct | Left. Fact 3: this is a different question, and the rule gives the same answer there |

## The emitter's guards

Both guards can still be reached by a program Stage 5 accepts. Neither was deleted.

**The `RefStructDefaults.Boxed` check in `DefaultMemberDuplication.Select`.** Reached by any program where a ref struct inherits such a body and never uses it: `q-uncalled`, or `L22/b` with the `leaf.Go()` line removed. The refusal is at the use, so the declaration stays legal and `Leaf` must still be emitted. The guard no longer decides what a running program prints, because the inherited body that would have called the copy is itself emitted as a throw. It is still needed: without it the copy is emitted and C# refuses it with `CS1503`, which is MIST-4573's bypass experiment.

**`KeptDefaults.BoxesThis`.** Reached the same way, and also by programs that run. It is a syntactic test and it is wider than the rule. `this switch { _ => 101 }` and `this is var same` are uses of `this` that the rule does not count as boxing, and `BoxesThis` does. `t-switch` and `t-is` are accepted, no copy is kept, and `leaf.Go()` prints `-1`. This is the `L22/b` defect, still open, for these two body shapes.

In a scratch build with the `BoxesThis` term switched off, `t-switch` and `t-is` both compiled and printed `101` on both, and `L22/b` and `q-uncalled` behaved as above. Two rows of the existing theory `ADefaultTheDerivedStructAnswers_IsKeptWhereCSharpCanHoldIt` failed: "calls an extension" and "hashes itself" on a ref struct. So `BoxesThis` cannot simply be replaced by the rule's predicate. Those two shapes need the rule to see them first. Nothing from this experiment is on the branch.

The other terms of `KeptDefaults.Refused` (an async default that needs the receiver's location, and `CallsForStorage`) are not about ref structs. `L22/a` and `L22/c` are those cases and still end in `MIST0626`.

## Programs that were accepted before and are refused now

All are refused with `MIST0250` at each use of the inherited body on the ref struct. In all of them a ref struct inherits a body that calls, directly or through other inherited members, a default that uses `this` as the abstract.

| Kind | What it gave before |
| --- | --- |
| The ref struct declares a member with the default's name. Also with the abstract listed again, a generic base, a property getter as the body, a call through a second inherited method, or an ordinary struct in between that declares the name (`L22/b`, `q-relist`, `q-gen`, `q-prop`, `q-indirect`, `q-mid`) | Ran. The inherited body printed the derived member's value, `-1`, where the base prints `101` |
| An ordinary struct in between maps the default, and the ref struct declares its name (`q-leaflabel-ref`) | Ran. Printed `-2` for bodies of both ancestors |
| The ref struct maps the default in a `with` block (`q-with`) | Not refused by Mist. The emitted C# failed: `MIST0003`, "The name 'Label' does not exist in the current context" |
| The ref struct lists the abstract again and qualifies the default (`q-relist-qual`) | Not refused by Mist. `MIST0003`, "cannot convert from 'Leaf' to 'IHold'" |
| An ordinary struct in between maps the default and calls it by name in its own body (`q-midmap-again`, `q-midmap-go`) | Not refused by Mist. `MIST0003`, twice |

## A program that was refused before and is accepted now

`q-rev2` is the opposite direction. The default does not box. `Leaf` maps it to `Boxing`, a member it inherits from `Root` that stores `this` as an `IHold`. `Root.Go` calls `Label()`.

- Before: `MIST0250` at `leaf.Go()`. The rule took `Leaf`'s mapping as the answer and found that `Boxing` boxes.
- After: accepted, and `leaf.Go()` prints `101`, the default, as `root.Go()` does. The mapping answers the closing and not the name in `Root`'s body (facts 1 and 2), and nothing that runs boxes.

This is the only shape of it I found. A base cannot map a default of an abstract it lists (`MIST0190`), and a derived struct cannot redeclare a base's member (`MIST0177`), so the derived struct's answer can box where the base's does not only through a mapping like this one.

## Outputs that changed without a refusal

`q-leaflabel-ord`, `q-leaflabel-ordplain` and `q-leaflabel-refplain`: `Root : IHold`, an ordinary `Mid : Root` that maps `Own as Label` and whose `Again` calls `Label()`, and a `Leaf : Mid` that declares `Label` returning `-2`.

- Before: `mid.Again()` prints `101` and `leaf.Again()` prints `-2`. The derived struct's member ran in a body `Mid` wrote. This is the `L22/b` defect on an ordinary struct.
- After: both print `101`.

This comes from the emitter change, not from the rule. The old `AnswersByDefault` said a struct that maps a default does not answer by default, so no copy was kept for `Mid`'s bodies. The shared answer says the name still means the default there (fact 2). No existing test and no sample changed with it: all 248 emitted C# files of `AllFeaturesV2` are byte-identical before and after.

If the owner wants the emitter's old behaviour back while keeping the rule, restoring the `AnsweredByMapping` test in `AnswersByDefault` does it. `KeptDefaultsTests.AnAbsorbedBody_CallsTheDefaultItsWriterMeantWhereTheDerivedStructDeclaresTheName` with `writerMaps: true` holds the new behaviour.

## Tests

No new test compiles a program. All are hand-built models.

| Test | Tier | Proves |
| --- | --- | --- |
| [`WrittenAnswersTests`](../../../../Test/Mist.Tests/ProgramAnalysis/WrittenAnswersTests.cs), 6 methods, 7 cases | 1, against the decision | The three facts above, a slot without a default, and a generic base |
| [`RefStructMembersTests.AnInheritedBodyCallingADefaultThatBoxes_IsRefusedWhateverTheRefStructAnswersTheDefaultWith`](../../../../Test/Mist.Tests/ProgramAnalysis/RefStructMembersTests.cs#L101), 3 cases | 2, the rule walks a body | The finding, for no answer, a member and a mapping. The same call on the base is in the same body and is not reported |
| `...AnInheritedBodyCallingADefaultThatKeepsThisToItself_StaysCallableWhateverTheRefStructAnswersTheDefaultWith`, 3 cases | 2 | The admission: a body that does not use the receiver as the abstract stays callable, and is emitted with its body |
| `...AnInheritedBody_RunsWhatTheNameMeansToTheStructThatWroteIt`, 4 cases | 2 | A body of the middle struct runs the middle struct's member, and still the default where the middle struct only maps it |
| `...AnInheritedAccessorCallingADefaultThatBoxes_IsRefusedWhereTheRefStructAnswersTheDefault` | 2 | The same finding through a property getter |
| [`KeptDefaultsTests.AnAbsorbedBody_CallsTheDefaultItsWriterMeantWhereTheDerivedStructDeclaresTheName`](../../../../Test/Mist.Tests/Backend/KeptDefaultsTests.cs#L174), 4 cases | 2, in-memory emission | The inherited body on a ref struct and on an ordinary struct calls the copy kept for its writer, with and without a mapping on the writer |

With the four changed production files put back to `c1416805d` under the new tests, 8 cases fail: 6 in `RefStructMembersTests` and the 2 `writerMaps: true` cases in `KeptDefaultsTests`. With the change they all pass.

**Existing expectations changed: one case of one test.** `AnInheritedBodyCallingADefaultThatBoxes_IsRefusedUnlessTheRefStructAnswersTheDefault(answered: true)` expected no refusal. That was the derived struct's answer written down as intended behaviour. It now expects the refusal and is the "a member" case of the first test above. Its other case, `answered: false`, expected the refusal already and is the "nothing" case.

**Lines**, `c1416805d` to `e0d093186`:

| | Added | Removed |
| --- | --- | --- |
| Source, 5 files | 94 | 51 |
| of which Stage 5 (`WrittenAnswers` new with 61, `RefStructMembers`, `RefStructDefaults`) | 88 | 42 |
| of which backend (`DefaultMemberDuplication`, `QualifiedCall`) | 6 | 9 |
| Tests, 3 files | 224 | 14 |

## Gates

On the source and test tree of `e0d093186`:

- `dotnet build Mist.slnx`: 0 warnings, 0 errors.
- `dotnet format Mist.slnx --verify-no-changes`: exit 0, no output.
- `dotnet test Mist.slnx` through `tools/test-ledger/run.sh`: 39,321 tests, 0 failed (46, 331, 935 and 38,009 across the four assemblies). It was 39,301 before: 22 new cases, 2 old cases replaced. Ledger `TestResults/ledger/20261226-110705-3-PYFvGz/`, failure report empty.
- `samples/AllFeaturesV2`: exit 0, empty stderr, 3,863 lines identical to `samples/__baselines__/AllFeaturesV2.out`. All 248 emitted C# files identical to the ones the `c1416805d` compiler writes.

## What got worse

- Programs of the first two kinds in the refused table compiled and ran before. They printed the wrong value, but existing code of that shape now stops compiling.
- `q-qual`, already refused with `MIST0634`, now gets `MIST0250` as well. The second finding is independent of the first: `leaf.Go()` would be refused with the qualified member removed.
- Stage 5 now has two ways to say "as the writer": the `writer` parameter of `QualifiedAnswers`, which only the emitter passes, and `WrittenAnswers`. They agree on every program here, but they are two.
- `WrittenAnswers.At` rebuilds the writer's reached closings and fillers on each question. It is asked only for ref structs with a base struct and, in the emitter, for derived structs. I did not measure compile time.
- `DefaultMemberDuplication.cs` is 723 lines, 3 fewer than before and still past the 700 the repository asks for.

## Found in passing

- **A default reached from an inherited body runs the derived struct's members.** `n2-ord` and `n2-ref`: `Root.Go` calls the default `D`, `D` calls the default `E`, `Leaf` declares `E`. `leaf.Go()` prints `102` where `root.Go()` prints `101`, on an ordinary struct and on a ref struct. By "no overriding" this looks like the same defect one call deeper. The rule and the emitter agree with each other here (fact 3), and `KeptDefaultsTests.ADefaultRestatedOnTheDerivedStruct_CallsThatStructsOwnMemberAndNotTheDefaultKeptForTheBase` holds a neighbouring choice on purpose, so I left it. It needs the owner's decision on what a default's own calls mean when a base's body is what reached it.
- **`BoxesThis` is wider than the rule** (`t-switch`, `t-is`), described under the guards.
- **A derived struct may not redeclare a member its base declares** (`MIST0177`). So the only names a derived struct can take over are defaults the base left to the abstract, which is why every program here turns on a default.

## Limits

- Probed by hand: the 31 programs in the table, each on both compilers. Property and indexer slots go through `WrittenAnswers` in code and in one Tier 1 path, and no program exercised an indexer.
- The reverse direction (refused before, accepted now) has the one program above. Other shapes of it were reasoned about and not found.
- The emitter's use of the shared answer was checked by the full suite, the `AllFeaturesV2` emitted C#, and 20 probes accepted by both compilers, compared file by file. 16 have identical emitted C#. The 4 that differ, by 2 lines each, are `q-uncalled` (the throw body) and the three `q-leaflabel` programs. A generic or split-closing ancestor that maps a default was not probed.
- A `DefaultClosing` written on a call inside a generic base's body is compared as written. `q-gen` passes without one. A call that selects its closing explicitly in a generic base was not probed.
- Async bodies were not touched. `L22/a` and `L22/c` are unchanged.

## Not done

- The `BoxesThis` gap and the nested default question above.
- Moving `QualifiedCall.Name`, `Callee` and `SelectedQualified` from the `writer` parameter of `QualifiedAnswers` to `WrittenAnswers`.
- A compile-time measurement.
