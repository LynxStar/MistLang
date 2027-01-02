# Tuple literal targeting and argument conversions

[Value tuples](../../value-tuples/requirements.md) requirements 2, 5 and 8 decide which tuple a literal becomes, and
[method overloading](../../method-overloading/requirements.md) requirement 3 how it meets a parameter. The
[port contract](../requirements.md) and [build design](../design.md) govern the two builds. `TupleLiteralConversion`
and `TupleArgumentConversion` keep their signatures, and `Trials` with its refusal callback is unchanged.

## Mapping

Every call borrows the literal, its elements, the types, the interner and the trials until it returns. Nothing is
retained or reported here, and no helper changes the model. An expression is an `IFailureValue`, the original object
with its syntax. `ITupleFacts` answers type and element facts, and `ITupleTrials` those of one argument's trials.

| Source | Mist signature | Identity, failure and lifetime | Evaluation and storage |
|---|---|---|---|
| `TupleLiteralConversion.Slots` | `static IReadOnlyList<IMistType>? TupleTargets.Slots(int arity, IMistType target, ITupleFacts facts)` | The tuple's own element list. Absent for another arity, a spread or no tuple. | Arity before spreads |
| `HasSlots` | `static bool HasSlots(int arity, IMistType target, ITupleFacts facts)` | Reads one union level | Stops at the first constituent |
| `Target`, `Fits` | `static IMistType? Target(IFailureValue literal, IMistType target, ITupleFacts facts, ITupleElementRule? rule, ITupleLambdas? lambdas)` | The target as written, or the union's own constituent. Absence covers both no fit and a tie. | Every constituent is tried in order before any is ranked. The first identical one wins, then the one that beats each rival. One list for a union. |
| `Compare`, `CompareElement` | `static int Compare(IFailureValue literal, IMistType left, IMistType right, ITupleFacts facts, ITupleLambdas? lambdas)` | An identical or slotless target is ranked by the whole tuple type. Opposed elements give zero. | Elements in order, ending at the first conflict. Free conversions are read only for a tie at a type parameter. |
| `FitsElement` | `static bool FitsElement(IFailureValue element, IMistType slot, ITupleFacts facts, ITupleElementRule? rule, ITupleLambdas? lambdas)` | The rule's absence leaves the element to its conversion. | Rule, conversion kind, refinement base, constant, then nested literal. Only a pair with no conversion reaches the last two. |
| `RefinementTarget` | `static IMistType? RefinementTarget(IFailureValue element, IMistType written, ITupleFacts facts)` | The normalized slot | Base before implicit conversion |
| `IsDeferred`, `HasDeferredType` | `static bool TupleArguments.IsDeferred(IFailureValue value, ITupleElements facts)` and `HasDeferredType(IMistType written, ITupleElements facts)` | No interner | Stop at the first |
| `Accepts` | `static bool Accepts(IFailureValue tuple, IMistType target, ITupleFacts facts, ITupleTrials trials, bool targetIsFailed)` | No case or function is kept. | Elements, then a `Result` case, then an implicit conversion function. Each fallback runs once, after the route before it has failed. |
| `Target` and its element closure | `static IMistType? Target(tuple, parameter, facts, trials, ITupleValueRule? values, bool targetIsFailed)`, with `bool? Decide(IFailureValue element, IMistType slot)` | `Decide` is true, false or absent, for accepted, refused and not decided. The failed target is not passed below a value rule. | One `TupleArguments` object holds what the closure captured, for that call. |
| `NeedsLambdaTarget` | `static bool NeedsLambdaTarget(IFailureValue lambda, IMistType? target, ITupleFacts facts, ITupleTrials trials)` | True without a target for an unbound lambda | Shape before conversion |

There are no source `out` parameters, iterators or record copies on this path. The LINQ pipelines in the source were
consumed at once, so each is a loop with the same order and the same early end.

`ElementConversion` keeps the five conversion kinds apart. An unclassified conversion fits a slot but does not reach a
refinement's base.

Classification, constants, lambda and contextual trials, method groups, `ResultTypes` and `CastOperatorSelection` are
existing services. `ConversionOrder` ranks types. The callers, `TupleLiteralSlots` and `TupleConstituents` are
unchanged.

## Bridge and removal

Paths are under `Source/Mist/ProgramModel/Construction/Binding`.

* `TupleTargets.ProgramModelSeed.cs` and `TupleArguments.ProgramModelSeed.cs` leave when the default build starts from
  a Mist compiler.
* `TupleFacts.cs` leaves when bound expressions, the classifier and constants are Mist's. Its `TupleLambdas` leaves
  when `ILambdaTrials` takes an `IFailureValue`.
* `ElementRule` in `TupleLiteralConversion.cs` leaves when `Assignability` is Mist's.
* `ElementTrials` and `ValueRule` in `TupleArgumentConversion.cs` leave when contextual trials, method groups, `Result`
  cases and cast selection call each other in Mist.

## Cost

Apple arm64, .NET 10, a warmed harness over the Debug assemblies, best of five runs of 20,000 calls. Allocation is
exact and the times are indicative. The seed twin and the Mist slice allocate the same.

| Call | Before | After | Seed build, before and after | Mist build, before and after |
|---|---|---|---|---|
| `Slots` of a pair | 32 B | 56 B | 127 ns, 113 ns | 70 ns, 73 ns |
| `IsDeferred`, nested literal | 64 B | 64 B | 194 ns, 213 ns | 122 ns, 142 ns |
| `Target`, identical type | 88 B | 56 B | 244 ns, 272 ns | 257 ns, 268 ns |
| `Target`, a union of two fitting tuples | 7,576 B | 7,184 B | 8,543 ns, 8,457 ns | 7,838 ns, 7,890 ns |
| `Target`, a constant in a nested literal | 17,672 B | 17,472 B | 13,994 ns, 13,915 ns | 13,910 ns, 14,098 ns |
| `Compare` | 1,664 B | 1,688 B | 2,565 ns, 2,465 ns | 2,462 ns, 2,510 ns |
| `Accepts`, identical type | 248 B | 168 B | 273 ns, 287 ns | 263 ns, 263 ns |
| `Accepts`, refused by every route | 14,392 B | 14,032 B | 10,884 ns, 11,141 ns | 9,952 ns, 10,002 ns |

A call pays for its facts object. Mist boxes both sides of an enum `==`, so the slice compares conversion kinds as
numbers and asks for an element's form with predicates.

## Proof

`TupleTargetTests` checks the selected assembly, slots, each conversion kind, refinement bases, constants, union choice,
ranking and lambda trials at Tier 1. `TupleArgumentTests` checks deferral, the order of the three routes, failed
targets, every kind of element and the value rule. `TupleLiteralAssignabilityTests`, `TupleConversionOperatorTests`,
`ContextualTupleArgumentTests` and `TupleLiteralArgumentSettlementTests` cover the real services and the consumers. All
of them run on both builds.
