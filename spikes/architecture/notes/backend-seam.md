# Backend conversion queries

At `98832e475`, eight files in `ProgramModel` and nine in `ProgramAnalysis`
named the C# backend. Both counts are now zero. The predictions already
had one implementation. What changed is how a compilation chooses it.
One [model contract](../../../Source/Mist/ProgramModel/Contracts/IEmittedConversions.cs)
describes the questions, including the operations on a single argument.
[ConversionEvidence](../../../Source/Mist/ProgramModel/Contracts/ConversionEvidence.cs)
carries the certainty and reason across that boundary.

`AmbientTypeProviderV2.BuildAndRegister` supplies a
[`CSharpConversions` value](../../../Source/Mist/Backends/CSharpTranspiler/AmbientProvider/Conversions/CSharpConversions.cs)
once for the model. The model's type interner carries the contract to
binding and analysis. An isolated trial gets fresh type tables and the
same conversion rules. Each description uses the interner of the trial
that asks for it. Identity and standard conversion queries that used to
omit normalization through an interner still pass `null` to those operations.

## Readers

| Reader | Answer it uses |
| --- | --- |
| `TypeParameterConstruction` | Argument evidence for original and trial values, nested array literals, equivalence of targets, best and possibly best signatures. Mist still chooses which trials to run and retain. |
| `RuntimeConstructorJudgment` | Standard argument evidence with the binder's callable trial. |
| `ShapeConstruction` | Reference classification and evidence for a present value after ordinary assignment fails. |
| `FlagsBinder` and `FlagsConstruction` | Primitive slot classification and nested flags literals. |
| `TypeArgumentInference.Unify` | Value and reference classifications on the second tuple pass. Extension lookup and ranking, storage effects and receiver reachability supply the rules. |
| `PatternAnalyzer` | Whether an emitted equality exists for a newtype and an enum constant. |
| `OperatorAdmissibility`, `RefStructPositions` and `RefStructPositionAnalyzer` | Whether a ref struct can join text, fit an interpolation hole, and which conversions compete for the hole. The C# equality and text choices live beside the other conversion rules. |
| `MatchedSpaces` | Value classification for a nullable element when judging an impossible pattern. Ordinary coverage keeps its own reading. |
| `ClrAncestry` and `ProjectedReceiverConstraints` | Stored types, definitions, identity, roots, value types, tuple elements and nullable payloads. |
| `Comparability` and `CommonArmType` | Declared type definition for comparability and standard conversion availability for constants and switch arms. |
| `TupleClosings` | Stored tuple elements, root and dynamic classification, and emitted identity. |
| `TupleEntry.Rivals` | Emitted identity and standard conversion availability among competing tuples. |
| `UnobservedLengths` | Emitted identity where an erased length could hide a difference. |
| `ReferenceReceivers` | Identity for a passed index and foreign enum classification. Ref local scopes receive the rules from escape analysis, lifetime planning or emission and retain them in nested views. |

## Dependencies and tests

The C# implementation still uses the binder's normalization, identity,
conversion relations, constant folding and ranges, tuple slots, flags
combinations, delegate and lambda shapes, lambda returns, array and span
elements and declared operators. The caller supplies the callable trial.
From analysis it uses `Assignability.Boxing`, `Assignability.Judge`,
`ValueTargets.Of`, `RefStructs.Is` and `Requirement.Unrefined`.
These queries read projected types and bound values in memory. They do
not run an analyzer pass, load assemblies or compile emitted source.

A Tier 1 test of a backend decision can call that decision on hand-built
inputs. For binding and analysis, `HandBuiltModel.CreateModel` gets the
stateless conversion value from the test stub `NullAmbientTypeProvider`.
The same stub supplies the rules to test providers that register only
shells. A provider wrapping a real projection delegates registration to
the inner provider. No test needs the reference pack to get these answers.

One Tier 1 case added in `TrialCaptureListingTests` checks that isolated
binding keeps the contract while separating and restoring the type tables.
No cases added at other tiers, removed or moved between tiers.

## Scope and checks

No corrections or new programs. The policy for an uncertain conversion
beside a proven alternative remains as described in
[Emitted arguments](emitted-arguments.md). No diagnostic text, sample
baseline, owner document or Storm source changed.

The only new field written outside construction is `TypeInterner.emitted`.
Its sole writer is `RegisterConversions`, during ambient registration
after source shells exist. A second registration is rejected. Isolated
interners receive the value in their constructor. There are no new
settable properties and no thread-static, thread-local or async-local
fields in `Source/Mist`.

## Observable behavior

The .NET 10 CLI comparison against `98832e475` covered 125 samples,
293 staged programs, 39 staged facts programs and the original four
architecture programs. All 461 run or library build comparisons matched
on exit code, stdout and stderr. The four standalone samples with no
entry point kept MIST0108. Both runs of `AllFeaturesV2` matched the
112,314-byte baseline. Running `mist test` separately on `Testing` passed
all five cases on each build. The only differences there were restore
time (154 to 147 ms) and test duration (11 to 13 ms).

During the rebase, `FlagsBinder` kept the argument target in
`choice.Form` from `39609d4e2` and asked the contract whether that
target is primitive. A comparison against that revision matched on all
nine architecture programs then present, including five new context
cases, and on twelve flags, construction and variadic projects. Against
`0ce2efc5c`, those same 21 comparisons and three new manifest
diagnostics matched byte for byte, bringing total coverage to 469
distinct projects.

## For the owner

No new questions.
