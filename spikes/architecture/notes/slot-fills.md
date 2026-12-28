# MIST-4681 — Who fills a closed slot

## One selection

The survey found three selection paths in nine functions across purity and
context. Those readers now use one conformance result. The implementation is in
[ConformanceFills](../../../Source/Mist/ProgramAnalysis/ConformanceFills.cs),
[ConformanceAnswers](../../../Source/Mist/ProgramAnalysis/ConformanceAnswers.cs)
and [SlotFill](../../../Source/Mist/ProgramAnalysis/SlotFill.cs).

The analysis cache shares the result for a concrete receiver and type interner
across ownership readings. Each closing retains the bindings on its path,
including associated types. A path with different bindings can answer
differently. A declaration keeps its own mappings and source site even when
it shares a closing with another declaration.

| Reader | Evidence it uses |
| --- | --- |
| `ConformanceAnalyzer.CheckSlots` | The selected method, property or indexer, substitutions and synthesized Drop evidence. Base clauses and explicit conformances keep their original order. |
| `PurityInference.ImplementationsOf` | Possible methods and accessors in the combined breadth-first order. Inference still filters derived Clone by dispatch evidence and judges synthesized Drop through the receiver's release obligations. |
| `ContextCalls` | Method and exposed accessor pairs in order for each named root. The caller search still decides which entries can have unseen callers. |
| `ContextAnalyzer.JudgeContract` | The declaration's source and target substitutions and the conformance site. |
| `ContextAnalyzer.NativeFillFindings` | Native overrides, instance methods, properties and indexers, then static interface fills. It checks published reads in method, getter, setter order and keeps the first finding for a member. |
| `SignaturePass.Total` | The same method and accessor pairs as the caller search, for sums over implementations. |

[Static interface selection](../../../Source/Mist/ProgramAnalysis/ConformanceFills.Native.cs)
uses CLR signatures including return passing, operator kind and conversion
direction. Only dispatchable static accessors are exposed. A getter-only
slot exposes no implementing setter.

## Decisions preserved

The brief calls for restructuring only. There are no language corrections or
changed-output programs. A selected contract member and a possible call can
differ. The same search retains the first signature match and the overload
kept after checking constraints. For example, two admissible constraint
overloads leave the contract unanswered while purity still sees the first
possible implementation. A qualified getter can leave a possible call to
an ordinary setter. Mappings for possible calls follow the declaring abstract
across conformances. Contract checks use the current declaration alone.

The promise check closes a qualified method on its receiver. The context
declaration check retains its existing view of inherited type parameters.
Changing it would change `PureQualifiedSlotContext`. Caller visibility,
promise settling, default bodies and the decision to report a refusal stay
with their respective rules.

Two property and indexer check sequences became one `CheckFilled`. It
checks signature views, missing accessors, readonly, accessor promises and
getter level in order. It keeps the indexer's parameter views and diagnostic
names and the inherited mapping's refusal site. Two native and default setter
tests became one `SetsElsewhere` decision with the property-specific
qualification, mapping and readonly storage rules. An init accessor alone
still cannot satisfy a set requirement.

## Tests and state

- Added one Tier 1 case for a static setter with a native body and four
  Tier 2 cases for inherited substitutions, ambiguous overloads, a partial
  qualified answer and a getter-only mapping.
- Moved the 37 static CLR selection cases from context to conformance. They
  now check the selected member directly. Cases that varied reads now vary
  overload order or static eligibility. They and the five static property
  read cases use Tier 2 for the selection chain on hand-built types. Their
  prior metadata was Tier 1. One Tier 2 property and indexer enumeration
  case moved with the selection. No cases were deleted.
- No new fields or settable properties are assigned outside construction or
  initialization. No compiler field uses thread-static, thread-local or
  async-local state. The emitter names `AsyncLocal` in generated code.

## Verification

The built .NET 10 CLI compared `6dbcf04bf` with `7e92a91e6` before
the later rebases. It ran all 125 sample manifests, 293 staged programs,
39 staged facts programs and 13 architecture probes. Libraries used
`build` and `Testing` used `test`. All 470 exit statuses and stderr streams
matched. Stdout matched byte for byte for 469 projects, including all
112,314 bytes of the `AllFeaturesV2` baseline. In `Testing` the five tests
passed twice. Only restore time (133 to 154 ms) and duration (10 to 14 ms)
changed.

| Probe | Result on both builds |
| --- | --- |
| `PureGenericSlotContext`, `PureInheritedSlotContext` | Exit 0 and empty stderr |
| `PureQualifiedSlotContext` | Exit 1 with MIST0133 at line 4, column 5 for the inherited `U` and required `int` |
| `AbstractIndexerDefault` | Exit 1 with MIST0127 at 2:21, 3:33, 4:11 and 5:20 |
| `ClrRefReadonly`, `Tuples`, `TypeAliases`, `TypeUnions` | Standalone exit 1 with MIST0108 for a missing entry point |

The concurrent field proof change added a fourteenth architecture probe.
The CLI built from `17bb2d944` alone and the same revision with the slot
changes both refused `CompoundGetter` at 15:19 with MIST0272, exit 1 and
empty stdout. This brings the comparison to 471 projects.

At the original comparison revision the solution built with zero warnings,
the format check passed and the ledger recorded 29,423 passing cases.
These included all 59 cases in `ConformanceInitAccessorTests`, all 37
static selection cases and the six cases in `ConformanceFillsTests`.

## For the owner

None.
