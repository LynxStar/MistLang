# MIST-4716 — Effects and rules

## Guarded releases

[GuardedDrops](../programs/GuardedDrops/) exits 1 with empty stdout and six
MIST0139 findings. At `ee9e304c2` the binding order was `first, last, inner`.
Restoring handoff order gives `first, inner, last` at (11,13), (11,54)
and (12,13), each immediately followed by `matched temporary` at the same
site. This matches the review's output for `b07769329`.

One lifetime plan still decides releases. In `Flow/LifetimePlan.Patterns.cs`,
`MatchedReleases` keeps the holder lookup for unmatched scrutinees and
expands alternatives in the original sequence of moves. In
`Flow/ScopeReleases.Temporaries.cs`, the exit readers now receive those
alternatives directly. A new Tier 2 test checks all six names across a
nested switch. The existing grouping tests still check holder identity.

## Closed keys

[Collision](../programs/Collision/) is the refusal direction of MIST-4663.
The [effects review on the survey branch](https://github.com/LynxStar/MistLang/blob/92f4f7065/spikes/architecture/review/effects.md)
records exit 0 and no output at `b07769329`. At `ee9e304c2` the same
program exits 1 with no stdout and MIST0138 at (4,56). The ambient
input to `Get<int>()` is `int`. The type parameter declared by
`Read<T>` cannot supply it. I kept that verdict and added the example
to [effects-keys](effects-keys.md).

## Review findings

All eight held on `ee9e304c2`. Source locations below are under
`Source/Mist/ProgramAnalysis` and test locations under
`Test/Mist.Tests/ProgramAnalysis`.

1. **Writes.** Three lists of exchange forms became one.
   `Content/SourceUse.cs:31` asks `SourceWrite.Exchanges` whether a step
   rearranges values. `Flow/FlowWrites.cs:209` closes those exchanges
   directly. `Rules/ContextAnalyzer.cs:107` takes all direct writes from
   `SourceWrite.Direct`, including the empty case. Its diagnostic still
   points to the target for exchanges and the write for other stores.
2. **Availability.** Two call inventories became one.
   `Rules/ContextAnalyzer.cs:33` checks availability after the clause
   and declaration checks. `ContextCalls.Sites.cs:64` reads
   `SourceUse.PotentialCalls`, including slice, list-pattern and operator
   keys. The two partial prechecks in `ContextCalls.cs` are gone.
   The operator-only case is a hand-built model, with and without a
   held key. It establishes the gap at the rule, without claiming
   a new source-level correction.
3. **Assignment.** `StructAssignmentAdmissionTests.cs:72` declares a fresh
   local. One branch assigns the point and one assigns both fields.
   The first read after the join requires the whole point, both at the
   root and within a larger struct whose sibling is still unassigned.
4. **Static fills.** `ContextAnalyzerNativeFillDecisionTests.cs:54` passes
   reading signatures for unary plus and explicit conversion to the
   decision. Both cases check the descriptor, declaration node, member
   and slot names, context type and reader. Selection still has its own
   tests in `ConformanceStaticFillTests`.
5. **Entry steps.** Two descriptions of which parameters enter a body
   became `FlowIntroduction.Of` in `Flow/FlowGraphs.cs:26`.
   Before the first graph lookup the model index at line 210 associates
   each body with its introducer. `FlowGraphBuilder.cs:65` uses the same
   description when descending. Direct and parent lookups share the
   introduced graph. For a detached expression without a model the
   enclosing lambda is unknowable until supplied. The standalone cache
   key at `Flow/FlowGraphs.cs:160` cannot occupy the introduced entry.
6. **Constructor promises.** One mutable publication slot and two
   construction-time snapshots became one immutable result.
   `ProgramAnalysisRunner.cs:107` takes the result of
   `ConstructorSignatures.Publish` and passes it to purity and to
   `FlowGraphs.WithConstructors`. The ownership views keep that value.
   `OwnershipResults` and `PurityInference` pass it into inference,
   including each settling round. `FieldEffects`, `FactFlow.Receivers`
   and the emitter's `ProgramFacts.ReadonlyReceivers` supply it to
   `ReadonlyInference`. Bootstrap inference explicitly starts with
   `ConstructorSignatures.Empty`.
7. **Refinement contracts.** Two searches became one. At
   `Rules/RefinementContracts.cs:45`, refinement reads `FillsOf` for
   the same bases, declarations and closed slots as conformance.
   `ConformanceFills.cs:29` marks repeated root names once. Conformance
   reports them and refinement skips them. Both use the cached method
   and property choices. Refinement keeps its declaration sites, getter
   correspondence and declaration substitutions. For a qualified
   property, `ConformanceAnswers.PropertyOf` projects the existing
   selection with the source substitution from the filler list.
8. **Ambiguity.** Two overload searches became one.
   `ConformanceAnswers.cs:89` needs at most two admitted candidates to
   distinguish none, one and several. `SlotFill.cs:49` keeps ambiguity
   alongside the selected and first possible members.
   `Rules/ConformanceAnalyzer.cs:180` reads that flag for a default body.
   Possible calls still see the first compatible member.

## Tests and state

Added two Tier 1 cases for static fills and six Tier 2 cases for release
order, direct and nested assignment joins, operator availability and a
standalone lambda result. Strengthened the existing nested lookup and
ambiguity checks and adapted the signature fixtures. No tests removed.

No added field or settable property is assigned outside its declaration
or constructor. No compiler field uses thread-static, thread-local or
async-local state. The emitter's `AsyncLocal` string names a generated
type. No frontend reference to a backend was added. No owner document,
baseline or Storm source changed.

The overload named `Drop` and the lowered struct assignment checker
belong to other assignments. No item in this brief was deferred.

## CLI comparisons

I compared the built .NET 10 CLIs at `ee9e304c2` and with both changes
on that base. The 475 projects comprised 125 sample manifests, 293
staged programs, 39 staged facts programs and 18 architecture probes,
including both examples above. I ran `mist test` for Testing, `mist build`
for the other two libraries and `mist run` for the rest.

All exit statuses matched. The only stderr change was the order of
the six findings in GuardedDrops. The only stdout differences were
Testing's restore and test times (223 and 13 ms before, 308 and 9 ms
after). All five tests passed both times. AllFeaturesV2 matched all
112,314 baseline bytes with empty stderr. ClrRefReadonly, Tuples,
TypeAliases and TypeUnions still reported MIST0108 when run separately.
The 12 other programs from the effects review matched byte for byte.

After rebasing onto `7aa416cd1`, I compared the rebased compiler with
that revision, which already contains the ordering fix and MIST-4713.
All 24 architecture probes and 14 review programs matched in exit status,
stdout and stderr. This includes the six cleanup and task probes added
during the work.

## For the owner

None.
