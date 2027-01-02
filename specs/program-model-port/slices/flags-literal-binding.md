# Flags literals and overload trials

The path runs from LiteralBinder, ArrayArguments, RuntimeConstructorJudgment and IndexBinder
through FlagsBinder and FlagsTarget. The historical flags-enums requirements 1–5 and 7
describe these binding decisions. The packed-types restrictions still apply downstream.
This slice neither admits syntax nor changes which indexers can be reached.

## Contract before implementation

| Source responsibility | Mist contract | Ownership, identity, failure and order |
|---|---|---|
| FlagsTarget.Of, Enum, TakesLiteral | FlagTargets.Of(IMistType?, Func<IMistType, IMistType>, IFlagTypeFacts) and Enum(IMistType, IFlagTypeFacts) return IEnumType?, TakesLiteral(IMistType, IMistType, Func<IMistType, IMistType>, IFlagTypeFacts) returns bool | Borrow normalized entities for one query. Strip refinements after each normalization. Count flags occurrences across the entire union before checking arrays. Return the original unique enum or absence. Probe type arguments then the written element, then implicit operator parameters one level deep. Stop on acceptance. |
| MayCombine, Arms, Elements | FlagElements.MayCombine(IFailureValue, IFlagElementFacts) returns bool | Borrow bound nodes, including retained failure children. Check the literal shape before types. Visit switch results and nested elements in order. Empty literals need no witness. All leaves share one enum by reference within this query only. |
| HoldsForeignElement | FlagElements.Foreign(IFailureValue, bool, IFlagElementFacts) returns bool per visited node | Always inspect flags, and inspect arrays and switches during the second reading. Short circuit implicit, constant and tuple conversions in order. No diagnostic from a trial. |
| Expected, Indexed, BindRead | FlagTrials.CanTarget(bool, bool), CanIndex(bool, bool), Request(bool) and Read(bool, Func<bool>) | A withheld valid request marks its own frame. A failed child precedes the nonvariable diagnostic. Keep receiver then index on failure and preserve syntax anchors. |
| Answers, Choose, Retry, BindIndex, AwaitsOverload | FlagTrials.Answers(IFlagCall), Choose(IFlagCall, bool, bool, bool), Retry(bool, bool, bool), Index(bool, bool, Func<bool>, bool), AwaitsOverload(bool, IFailureValue, IFlagElementFacts), KeepSecond(bool, bool) | Probe arrays first. Only examine lambda results on demand. Propagate demand to a withholding parent without retry. Keep a successful or ambiguous retry, otherwise retain the first choice and its failure. Rebind only deferred arguments that need no target on that recovery path. |

The adapters expose the existing IFailureValue contract implemented by Expression.
FlagElementFacts.cs indexes switch arms directly, with a negative count for absence
and zero for an empty switch. Only shape checks unwrap a retained failed switch.
The body walk tests the actual switch, so a failed wrapper never checks it twice.
FlagsBinder.Call borrows one choice and argument list. Its lambda probes run under
Withhold and stop at the first mismatch. No helper retains a context after binding.

Neither owned file declares a source out parameter, iterator, record or record copy.
Compared discards BindRelational's out result inside the existing nested attempt.
BindingAttempt.Deconstruct reads Bound and Failed through two out parameters.
These are the inputs to AwaitsOverload and the natural index trial.
BindLiteralElement's ref recovery cursor stays local to the ordered binding loop.
Withhold and Choose keep their tuples and the generic choice objects are never copied.
DeclaredOn, BodyWalker.DescendantsAndSelf and syntax Children remain lazy external
iterators. No speculative result escapes through a new registry. The generic adapter
restores FlagsReading in finally. AST construction keeps the original expressions,
including the single target read and the unnarrowed write in a compound assignment.

## Bridge retirement

* Remove the FlagTargets, FlagElements and FlagTrials .ProgramModelSeed.cs twins when
  the default compiler bootstraps from Mist.
* Remove FlagsTarget.cs when normalization, special type entities, array construction
  and declared conversions can be called directly in Mist.
* Remove FlagElementFacts.cs and FlagsBinder.cs when bound nodes, syntax
  construction, diagnostic reporting, scopes and generic selection are available
  directly in Mist. FlagsReading stays with the shared binding context until its
  scoped generic callbacks can move with it.

## Proof and cost

FlagsTargetDecisionTests covers the target contract. FlagsLiteralBindingTests,
FlagsLiteralOverloadTests, FlagReadBindingTests and FlagChangeBindingTests exercise
the real binder chains. The Tier 1 decisions also check retry results and lazy index probes.

On Darwin arm64, a Release harness called the Debug tests after 100 warmups.
GC.GetAllocatedBytesForCurrentThread measured bytes per call including fixture work
and assertions. At 4f3d795c2, direct enum and optional targeting cost 104 and 6,176 B
(10,000 iterations each on one fixture). A nested overload with a fresh fixture cost
about 485 KB (500 iterations). The seed implementation on that base measured 88 and
5,880 B and about 484 KB respectively. The union scan counts occurrences without
collecting a list. Each literal check allocates its own witness only after shape
acceptance. Neither build materializes a list of switch results.
