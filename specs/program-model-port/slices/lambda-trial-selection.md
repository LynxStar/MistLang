# Contextual lambda targets and trial selection

First-class-functions 6 and method-overloading 3.13–16 govern this path. PostfixBinder
and RuntimeConstructorJudgment supply LambdaTrials to selection and inference.
ContextualLambdaTarget also serves binding and analysis directly. Only a destination
can supply a signature this way. No union value becomes callable.

## Contract map

All model types and IFailureValue expressions are borrowed by reference for one query.
The latter are the actual bound expressions with their syntax intact. No decision
writes the finished graph. No source out parameter, yield method or record copy
occurs in the two consumers. The ref accumulator, iterator pipelines and adjacent
records have these boundaries.

| Source | Mist signature and state | Order, equality and failure |
|---|---|---|
| UniqueArmOf and Find(ref chosen) | LambdaTargets.Of(target, facts) returns IFunctionType?, GeneralArm returns IMistType?. A search owns the first arm for this walk only. | Expand aliases recursively, walk concrete unions in order, skip noncallables, keep the first identity-equivalent arm and stop on disagreement. No match or ambiguity gives absence. |
| IsGeneralUnion and HasUnresolvedArm | General(type, facts) and Unresolved(type?, error) return bool | Exclude optionals after expansion. Check raw IUnionType constituents separately for the error singleton, stopping at the first. |
| NaturalType and ResultType | LambdaSelection.Natural and Inferred return IMistType? and IMistType respectively | Do not trial missing parameter types. A failed natural trial or error return has no natural type. Parameter inference reads the bound signature even when diagnostics exist, or gives the error sentinel. Retain only a direct implicit drop when requested. |
| Fits, Same and Produces | LambdaSelection.Fits(value, failed, target, facts) returns bool | Refuse failure, nonlambda and foreign flags before reading a shape. Compare parameter references then identity conversions. Without a shape use ordinary implicit admission. Yield async results before Void discard. |
| Results, ResultLeaves and LambdaBinder.Returns | AllReturns(value, predicate) returns bool. Switch children are indexed through facts. | Visit an expression or the binder's lazy block returns in order, skipping empty returns and nested lambdas. For applicability collect one switch's leaves in depth-first order before testing all-tuple conversion, otherwise test the whole expression. Stop on failure. |
| ComparisonSource and CompareTupleResults | LambdaSelection.Compare(lambda, left, right, facts) returns int. Tuple ranking returns int? | Read both shapes left first, bind only matching signatures, intern the inferred source with either purity. Fall back to the unbound source on failure. Visit leaves lazily only with a tuple destination. Resolve union targets per leaf. Opposing preferences give a decisive zero. No preference or a nontuple defers to ordinary conversion. |
| LambdaReadings.Reading and dictionary TryGetValue(out ...) | Borrow Bound and Failed. CLR cache operations stay in the caller. | No copy or record equality. Per-call target and stated caches, parameter reference keys, speculative child lifetime, request replay and final binding stay with LambdaTrials and LambdaReadings. No new diagnostics or anchor changes. |

## Bridges

Under Construction/Binding, retire ContextualLambdaTarget.cs and its facts when
alias expansion, concrete types, delegate projection and their callers move to Mist.
Retire Expressions/LambdaTrials.cs and Expressions/LambdaTrials.Facts.cs when the binder, trial
storage, conversion services and ILambdaTrials callers are Mist. The two
ProgramModelSeed.cs twins retire with the default bootstrap compiler. The existing
contracts project retires with the entity contracts. The variant excludes the twins
by file discovery.

## Cost and proof

A Release probe on macOS arm64, .NET 10.0.13, calls the Debug compiler on a
hand-built Int32 and a one-parameter identity signature. Bytes per call use
GC.GetAllocatedBytesForCurrentThread over 100,000 calls after 10,000 warmups.

| Query | Original C# | Seed twin | Mist |
|---|---:|---:|---:|
| Of on Int32 union the signature | 32 | 80 | 80 |
| Cached Fits on x => x and the signature | 944 | 632 | 632 |
| Compare the signature with itself on that lambda | 1160 | 1104 | 1128 |

The seed passes the visitor as a method group. The Mist callback captures the
visitor, accounting for the extra allocation on the comparison path.
Target lookup adds one facts object and one search object. Indexed parameter
checks avoid a projected list and zipped sequences. Applicability pays for a
callback over results and a list only for each top-level switch. Tuple ranking
owns a visitor and callback only when at least one target normalizes to a tuple.
It never materializes the block's returns or the switch leaves.

LambdaSelectionTests exercises natural types and unresolved arms at Tier 1,
then task retention and tuple ranking over block returns at Tier 2.
ContextualLambdaTargetTests covers alias and union selection. OptionalLambdaOverloadTests,
ContextualTupleArgumentTests, CallableArgumentInferenceTests and NestedLambdaTrialTests
exercise the real binding chain, including losing trials and the nesting bound.
Resolve the call operands of ContextualLambdaTarget.Of and LambdaTrials.Fits,
Compare, ComparisonSource, NaturalType and ResultType in each built Mist.Core.
Their LambdaTargets and LambdaSelection methods belong to Mist.Core by default
and MistProgramModel when both artifact variables are set.
