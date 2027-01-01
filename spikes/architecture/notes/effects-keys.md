# MIST-4663 — Context keys in purity

## Where the answer lives

Three key comparisons became one. Purity's call judge and its slot-promise
check now use the same `ContextKeys.Same` identity as the context rule.
`ContextKeys.Missing` supplies the directional check for undeclared inputs.
A pure caller still needs to declare each required key. Ordinary callers can
inherit a context through the call chain. Open method parameters keep their
declaration identity, and corresponding slot and implementation parameters
are paired by their signature.

| Reader | Requirements it reads |
| --- | --- |
| `PurityJudge.JudgeInvocation` and `ContextCalls.Walk` | `InvocationExpression.ContextTypes` from overload binding |
| `PurityJudge.JudgeAllocation` and `ContextCalls.Walk` | `NewExpression.ContextTypes` from constructor binding |
| `PurityJudge.JudgeChain` and `ContextCalls.Chains` | The bound explicit chain's keys, or one shared closing for an implicit base or sibling call |
| `PurityJudge.JudgeSliceMethod` and `ContextCalls.RecordReads` | `CountedSlice.ContextTypes` from the selected range member and its receiver path, for expression and pattern reads |
| `PurityInference.Through` | Slot and filler substitutions retained with the selected implementation. The declared-promise check passes the same facts from conformance. |
| Synthesized drop promises | The slot's closed inputs and the context keys of each release through its existing receiver closing. |

## CLI probes

The first correction was delivered in `b7b9ce41a`. The CLI probes are under
[`spikes/architecture/programs`](../programs/).

| Program | Before | After |
| --- | --- | --- |
| [Collision](../programs/Collision/) | Exit 0, no diagnostics | Exit 1, MIST0138 at (4,56). The caller's own `T` does not declare the `int` required by `Get<int>()`. |
| PureGenericContext | Exit 1, MIST0138 for ambient `T` at `Get<int>()` | Exit 0, no diagnostics |
| PureAllocationContext | Exit 1, MIST0138 for ambient `T` at `new Box<int>()` | Exit 0, no diagnostics |
| PureBaseChainContext | Exit 1, MIST0138 for ambient `T` at `base()` | Exit 0, no diagnostics |
| PureGenericSlotContext | Exit 1, MIST0144 on the pure implementation's renamed type parameter | Exit 0, no diagnostics |
| PureInheritedSlotContext | Exit 1, MIST0144 on the pure filler inherited from `Base<int>` | Exit 0, no diagnostics |
| PureQualifiedSlotContext | Exit 1, two MIST0144 diagnostics and MIST0133 | Exit 1, MIST0133 alone |

Both survey controls built with exit 0 and empty output before and after.
One removes `pure` from `Read`, and the other uses a non-generic `Get` whose
key is `int`. Removing `Read`'s input clause and installing `int` in `Main`
still gives exit 1 and MIST0138 at `Get<int>()`. The diagnostic names the
needed `int` after the change. An ordinary caller reached from that same
`Main` ran successfully on both revisions.

## Scope retained

Slot selection still follows each rule's existing path. The context
declaration rule still reports MIST0133 in `PureQualifiedSlotContext`.
For the qualified filler inherited from `Base<int>`, that rule sees the
unsubstituted `U` where the slot requires `int`. Its existing verdict is
outside this purity correction.

## Tests and state

Nine Tier 2 cases were added. They cover the closed call and missing input,
identity of open parameters, allocation, explicit and implicit chains,
slicing, and the inferred promise of an inherited slot for both matching
and differing closed keys. The existing Tier 2 storage-write trial test
also checks restoration of the parked chain keys. No tests were removed.

`Constructor.ChainContextTypes` is the sole added property assigned
outside initialization. `BodyBinder.BindChainArguments` writes the
selected constructor's keys. The existing storage-write trial reset and
restore save that binding alongside the other chain facts.

The tracked compiler source contains no thread-static, thread-local or async-local state.

## Verification

The before-and-after CLI comparison used `b07769329` and `6a44b64a0`.
It covered 125 samples, 293 backend programs and 39 backend fact programs.
Exit status, stdout and stderr matched byte for byte for 456 projects.
The Testing sample reported five passes both times. Its stdout differed
only in output paths and VSTest timings. AllFeaturesV2 matched the
112,314-byte stdout baseline. All nine architecture probes ran on the
after build, including the three parser probes from the concurrent change.

## For the owner

None.
