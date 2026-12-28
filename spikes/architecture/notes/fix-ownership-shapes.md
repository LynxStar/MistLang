# MIST-4714 Ownership readers and evaluation context

All seven findings held at `ee9e304c2`. Paths below start at `Source/Mist` or
`Test/Mist.Tests`. The line numbers point to the resulting readers.

## Shared decisions

- **Ownership 6.** Four selection checks outside the model now use the one
  description in `ProgramModel/Model/Expressions/Operands.cs:23`.
  `ProgramAnalysis/Flow/HandoffValues.cs:8,48` asks after unwrapping a source
  or extracting the propagated payload. `Flow/LifetimeOwners.cs:419` asks
  before resolving a place. `Content/TaskUse.cs:119` resolves an arm's
  parent and checks result membership by identity. A guard supplies no
  result. The switch scrutinee still has its own pattern rule.
  `TaskUse.cs:59,129,172,189` reads `Operands.Conversion` for the operand
  and operator. A slot capture does not supply the cast value. As before,
  the array path to a combiner stops at an `as` view.
- **Ownership 7.** The five outer node exclusions at
  `Backends/CSharpTranspiler/AmbientProvider/Conversions/UnionRepresentation.cs:72`
  are gone. Both the argument and union queries use
  `EmittedConversion.cs:256` for constant evidence. An integer that fits is
  proven. A negated local cannot narrow as a constant. A sum the constant
  conversion cannot settle can still fold. Union entry keeps the original
  type evidence when there is no constant conversion.
- **Model, Layers.** Two recognizers became one.
  `ProgramModel/Construction/Members/MethodBuilder.cs:34,197` checks Standard
  origin and the declared task, array and result parameters when registering
  the method. `Model/Members/Method.cs:38` carries the operation.
  `ProgramAnalysis/Content/TaskUse.cs:195` follows the argument to an
  all-tasks wait only. `Backends/CSharpTranspiler/Emitter/Storage/CallAdaptations.cs:82`
  passes that identity to `DeferredStorage.cs:14` for the closed input and
  result checks. Collecting requires a task of the matching result array,
  including stored units for resultless tasks. Unwrapping requires the
  winner's own task type.

## Context

- **Ownership 8.** One shared recording mode became zero.
  `ProgramAnalysis/Ownership/Signatures.cs:39` makes a reader over the same
  four tables with the caller's sink. `SignaturePass.cs:167` owns the list
  for one check. The saved body view uses the ordinary reader so later
  freshness queries cannot add dependencies.
- **Ownership 9.** Two per-root fields became zero.
  `ProgramAnalysis/Handling/HeldValues.Flow.cs:301,311` reads the accessor
  value from the member and compares declaration and evaluation graphs.
  `HeldValues.Functions.cs:43` uses the same comparison for function names.
  `HeldValues.Summaries.cs:44,268` and `HeldValues.Reads.cs:159,204` carry
  the outer graph through rounds, deferred summaries and nested calls.

No added field or settable property has a writer outside initialization or
construction. The method marker is init-only. The compiler source contains
no thread-static, thread-local or async-local field. No backend reference
was added to either front-end area.

## Tests

- **Ownership 10.** The 44 Tier 1 union rows that shared one fixture are
  now 19 binding cases and 24 direct representation cases.
  `Construction/UnionConversionTests.cs:193` supplies explicit spelling,
  proven, possible and written-value evidence. No binding case obtains the
  backend from a model. `Backend/UnionRepresentationTests.cs:16,67` tests
  the real provider directly. The 9 substitution and 7 supplied-contract
  rows moved there. The 12 combined selection rows became 2 binding cases,
  4 direct variance, spelling and widening cases, 4 constant cases and
  1 case for an uncertain rival. The remaining 16 binding rows stay.
- **Ownership 11.** `ProgramAnalysis/PendingTaskDecisionTests.cs:178`
  builds pairs directly, reducing two body traversals to zero. All 13
  existing Tier 1 cases remain, with 2 more for a same-named method and
  a captured input.
- Tier 1 also gains 6 declaration checks, 3 closed result checks and
  1 interleaved recording check. Net change across Tier 1 is +11.
  The existing Tier 2 task escape fixture supplies the selected operation.
  No cases were added or removed at Tiers 2 through 6.

## Verification

No program correction was assigned. No diagnostic text, sample, baseline,
owner document or Storm source changed.

Using SDK 10.0.113, I compared the built CLI at `ee9e304c2` with the
refactor on that base. The 508 pairs covered 125 sample projects, 293
staged programs, 39 staged facts programs, 16 architecture programs and
the review's 16 ownership and 19 model programs. Libraries built and
`Testing` ran under `mist test`. Exit codes and stderr matched for every
pair. The only stdout differences were restore and test durations for
`Testing`, with five passing tests on each side. The four standalone
samples without a Main (`ClrRefReadonly`, `Tuples`, `TypeAliases` and
`TypeUnions`) retained MIST0108.

`TaskArray` and `TaskResult` each printed `1` and exited 0. `SelectedLease`
retained both MIST0601 diagnostics. `AllFeaturesV2` matched all 112,314
baseline bytes, with empty stderr and identical paths and contents for
1,343 generated C# files (2,288,619 bytes).

The rebase onto `209bf760d` brought in `GuardedDrops`. I built that
revision separately and compared it with the rebased compiler on the new
program, both task probes, `StandardSurface` and `AllFeaturesV2`. The five
exit codes and both streams matched byte for byte, including the order of
all six MIST0139 diagnostics on `GuardedDrops`. All generated
`AllFeaturesV2` C# remained byte-identical.

A further rebase preserved the cleanup changes in `7aa416cd1`. Against
that revision's own build, all 43 repeated pairs matched exactly. These
covered all 23 architecture programs including the six additions, all 16
ownership review programs, both task probes and the same two samples.
`DropOverload` printed `7` followed by `release` on both builds. The four
incoming-task cases succeeded on both. The 1,343 generated C# files again
matched byte for byte.

## For the owner

No open questions.