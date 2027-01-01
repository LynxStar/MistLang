# MIST-4689 — Closed context contracts

Conformance publishes one selected filler and its substitutions. The context
rule now uses the dispatch view of that answer, which the purity promise check
already uses. The number of readers using the dispatch view for these checks
goes from one to two. The context rule's direct read of the unclosed source
substitution goes from one to zero. Slot selection and context key identity
each still have one home.

| Reader | What it reads |
| --- | --- |
| `ContextDecision.Contract` | The selected slot and filler, with each clause substituted through the published dispatch answer. `ContextKeys.Missing` still compares keys through `ContextKeys.Same`. |
| `ContextAnalyzer.JudgeContract` | The decision's differences. It continues to use the selected member's declaration, with the conformance site as a fallback. |
| `ConformanceAnalyzer.CheckSlots` and purity inference | The existing dispatch answer for the slot promise. |

Structured Context Requirement 8 specifies exact resolved key types.
The fix applies both substitutions before checking for missing or extra keys.
The declaration and caller searches, reporting order and deduplication keep
their existing behavior.

Two Tier 1 cases build the slot, filler and published substitutions by hand.
They check that equal closed keys pass and different closed keys produce the
exact missing and extra clauses. No tests were removed. No fields or settable
properties were added.

## CLI probes

| Program | Before | After |
| --- | --- | --- |
| [PureQualifiedSlotContext](../programs/PureQualifiedSlotContext/) | Exit 1, MIST0133 at 4:5. The diagnostic reported missing `with int` and extra `with U`. | Exit 0, empty stdout and stderr. |
| [PureQualifiedSlotContextMismatch](../programs/PureQualifiedSlotContextMismatch/) | Exit 1. At 4:5, MIST0133 for `C` reported missing `with int` and extra `with string`. The base declaration also reported MIST0133, and both types reported MIST0144 at 4:5. | Same exit status and byte-for-byte output. |
| `PureQualifiedSlotContext` with the repeated `Reader<int>` removed from `C` | Exit 0, empty stdout and stderr. | Exit 0, empty stdout and stderr. |

## Compatibility

The .NET 10 CLI compared `be941fba3` with `037c03e23` across 125 samples,
293 staged programs, 39 staged facts programs, 15 architecture probes
and the variant without the repeated conformance. Libraries used
`mist build` and `Testing` used `mist test`. Of the 473 projects,
471 matched byte for byte across exit status, stdout and stderr.
The other two were the correction above and the `Testing` sample,
where all five tests passed both times and only the restore time changed
from 107 to 113 ms. `AllFeaturesV2` matched all 112,314 bytes of its
stdout baseline and had empty stderr.

On the rebase over `4cbdf174b`, all 16 existing architecture probes and
control variants matched the earlier corrected build. The concurrent
`CompoundReceiver` probe had exit 1, empty stdout and the expected
MIST0272 at 14:38.

Tracked compiler source has no thread-static, thread-local or async-local
fields. The emitter references `AsyncLocal` in the code it generates.

## For the owner

None.
