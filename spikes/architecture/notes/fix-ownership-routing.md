# Routing and lowering read the analysis decision

All three findings in the ownership review held on main. The corrections landed first in
`690f2b674`. The used-task change preserves the existing rule for consumed tasks.

## Decisions and readers

| Decision | Before | After |
| --- | --- | --- |
| Proven unrefined union entry | 2 selectors, binding and routing | 1 selector in `UnionConversion.Bind` |
| Selected argument at a deferred handoff | 1 owner index in the plan, 0 in lowering | 1 shared `ArgumentChoice` through the mark |
| Excluding a used task from local release | 2 exclusions, in emission and waits | 1 in `BodyLifetimes.Local` |

### Union entry

`BodyContent.Route` passes the model's union representation to `ValueConversions.Route`,
including recursive routes through tuple elements and union members. For the closed source
and target, `ValueConversions.Entered` reads the selected constituent from the bound
conversion. Lowering follows the resulting steps. Storage checks stay in the emitter.

Without an unrefined selection, the existing identity and sole-route tests still apply.
`TupleChoices` and `TupleEntry` retain separate proof alternatives. In the review's
`TupleChoice`, the representation of `Small` supplies no proof of `20 < 10`.

### Selected argument

`LocalLifetimes` keeps a deferred owner live through later arguments. At the handoff the
selected owner can move and an unselected owner retains its previous state.
`LifetimePlan.DeferSelection` records the root, leaf indices and transfer mark.
`ReleaseDuties` passes the choice and any invocation gate through to lowering.

`BodyLowering` reserves guarded temporaries before the selection and records the index
when a leaf produces its value. A coalescing fallback can replace that index. At the
planned handoff only the matching owner's flag changes. `BodyPaths` checks a reserved
temporary against the exit duty when constructed and requires its flag to stay clear
on a path that never filled the slot. Immediate transfers keep their original timing.

### Used tasks

`BodyLifetimes.Local` returns no release for a read, watched or handed-on task. An
unread task keeps its narrowed exit duty. Ref locals and ordinary locals follow the plan.
The instance query closes the release and considers an initializer guard only if a
release is owed. `ReleaseDuties.Local` forwards that hold, `BodyLowering` reads its release
and initializer timing, and `ReleaseDuties.Fills` reads the same timing. `MemberWaits.Exits`
uses the shared release decision with the member's substituted type. The separate
`LocalHold.UsedTask` flag is gone.

## Programs

Each failure below had empty stdout. Both successful runs had empty stderr.

| Program | Before | After |
| --- | --- | --- |
| [TwoWidths](../programs/TwoWidths/Program.mist) | Exit 1, `error MIST0736: The C# emitter does not support conversion: analysis gives no route.` | Exit 0, empty stdout. The empty `Main` compiles alongside `Store`, which now enters `(int, long)`. |
| [SelectedOwner](../programs/SelectedOwner/Program.mist) | Exit 1, `error MIST0736: The C# emitter does not support release: handoff depends on a selected argument.` | Exit 0, `last\ntake\ndrop\n` |
| `TupleChoice` from the review | Exit 1, same conversion diagnostic as `TwoWidths` | Identical exit and streams |

Additional runs selected a fresh value, a second owner, nested arms and either side of
a coalescing expression. With a throwing last argument, the call never printed `take`
and each constructed item printed `drop` once.

## Paired checks

The built .NET 10 CLIs ran 125 sample projects, 293 staged programs, 39 staged
facts programs, 29 architecture programs and the review's `TupleChoice`. The sample
and staged captures began at `7aa416cd1`. The architecture and refusal captures
were refreshed at `59e7a66bc` to include concurrent additions. Only the two corrections
changed exit status or program output. The `Testing` runner reported different restore
and test durations. All five cases passed on both runs.

After rebasing onto `493e819e9`, I compared its own build with the rebased build on
all 30 architecture programs, `TupleChoice`, `PlainTuple` and `AllFeaturesV2`. All 33
exit codes and both streams matched exactly. The incoming `MixedJoin` printed `2`
and `PlainTuple` printed `stored` on both builds.

`AllFeaturesV2` matched the 112,314-byte stdout baseline with empty stderr throughout.
All 1,343 generated C# files had identical paths and contents across the original,
corrected and rebased builds (2,288,444 bytes).

## Tests and state

- Tier 1 added two `ValueConversionsTests` cases for plain and refined entries.
- Tier 2 added two lowering cases in `ReleaseTests`, one failure-path case in
  `LifetimeExitTests` and two initializer cases in `BodyLifetimeTests`. Existing
  read and unread task cases assert the resolved release.
- No tests were removed. Tiers 3 through 6 have no additions.
- Fields or settable properties added with assignments outside declarations or
  constructors and their writers — none. The new lookup tables are readonly.
  The lifetime planner populates them during construction and `DeferSelection`.
  No compiler field uses thread-static, thread-local or async-local storage.
- No owner documents, Storm sources or sample baselines changed.

## For the owner

None.
