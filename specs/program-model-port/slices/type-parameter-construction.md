# Construction through a type parameter

MIST-4985, under [the requirements](../requirements.md) and [the design](../design.md). The behavior it keeps is
requirements 3 to 6 of [generic-constraints](../../generic-constraints/requirements.md) and
[target-typed-new](../../target-typed-new/requirements.md).

**Path.** It starts where `new T(...)` or a target-typed `new(...)` names a type parameter and its arguments are bound.
It decides which signatures the constraints promise, which of them take the arguments, whether the arguments are bound
again against a signature, whose effects are kept, and what a refusal names. It also decides which constructor of a type
argument answers a constraint, which Stage 5 asks.

Not on it: [the flags choice](flags-literal-binding.md), which still comes first, [overload ranking](overload-ranking.md),
[array literal retries](array-literal-conversion.md), the binding attempt, and
[constraint closure recording](constraint-closure-recording.md).

## Mapping

The path has no source `out` parameter and no iterator method. Its LINQ chains become loops in the same order. Types,
constructors and bound values are borrowed for one call.

| C# operation | Mist contract | Identity and failure | Order and evaluation |
|---|---|---|---|
| `Signatures` | `List<IReadOnlyList<IMistType>> ConstructorConstraintRules.Signatures(constraints, bool impliesEmpty)` | Each list is the constraint's own. A new outer list per call | Declaration order. The empty signature a `struct` or `stampable` bound implies goes first, and only when none is declared |
| The arity filter | `List<IConstructor> OfArity(offers, int count)` | The constructors it was given | Declaration order |
| `Find` | `IConstructor? Find(constructors, signature, IConstructorInputs)` | The declared constructor, or absent | The first that answers. A parameter type is closed only after the ones before it agree |
| `IsOffered` | `bool IsOffered(IConstructor, int inputs)` | | Public, not static, the same count, and no writable `ref`. A `readonly ref` is offered |
| `IsSameInput` | `bool IsSameInput(left, right, IConstructorInputs)` | Conversion identity, then the same parameter object through its enclosing one. A name is not identity | The second is asked only when the first says no |
| `Fits` | `bool Fits(IFailureValue, IMistType, IConstructorFit)` | A method group that did not fail converts as a group. Everything else is judged as assigned | One question per call |
| `Refuse`, its choice and texts | `bool NamesTarget(SyntaxNode)`, `List<string> Available(signatures, spell)` | A target-typed `new` is MIST0380 and a written one MIST0699, both at the expression. `none` stands for no signature | The texts are made only when the report is |
| `BindAsWritten`, after the arguments | `ConstructionResult ConstructionTrials.Decide(bool invalid, offers, IConstructionCall)` | `Unchosen` has no choice and no report. `Refused`, `Ambiguous` and `Settled` carry the choice when one was made | See below |
| `Retargeted` | `ConstructionResult? Retarget(candidates, IConstructionCall)` | Absent when no signature is proven | New trials on every call, since the flags retry may make it twice |
| `check`, `ArgumentCheck` | The private `ConstructionChecks` | One check per argument position and target object, compared by reference | Made when first asked |
| `TargetedCall` | `ConstructionResult` | The arguments are the given list unless a winner replaced it | |

Nothing on the path copies a record. `bound with { Arguments }` stays in the adapter, where the bound arguments are.

Conversion evidence has three certainties, and this path reads only whether it is proven. `ITargetedTrial.Proves` answers
that from the interner's description of the bound value, so a possible conversion still takes no signature. The reasons the C# check recorded for a
fixed or failed argument were never read and are gone.

## Routing

| State | Outcome |
|---|---|
| The constraints were refused at their declaration | `Unchosen`, so the declaration's report is the only one |
| A signature fits as written, and an argument is written `ref`, is a spread or already failed | `Unchosen` |
| A signature fits as written | Choose among those that fit. A choice that is neither made nor tied is ranked again, for an array literal |
| None fits and an argument already failed | `Refused` without a trial. `OverloadFailure` then keeps the report back |
| None fits | Try the arguments against the signatures. The winner's trials alone are applied, without their reports |
| No winner | `Ambiguous` for a tie, otherwise `Refused` |

A `ref` argument and a method group are never bound again. A trial that reported an error or gave a failed value proves
nothing. Nested `new T(...)` arguments are tried once for each target object, not once for each signature.

## Bridges

| File, under `Source/Mist/ProgramModel/Construction/Binding` | Role | Removed when |
|---|---|---|
| `ConstructorConstraintRules.ProgramModelSeed.cs`, `ConstructionTrials.ProgramModelSeed.cs` | Twins for the default build | The default build starts from a Mist compiler |
| `ConstructorConstraintSelection.cs` | Keeps the callers' signatures, makes the constructors selection reads, and reports | Members, type relations and diagnostics are Mist's |
| `Expressions/TypeParameterConstruction.cs` | Binds and settles the arguments, and asks the flags choice first | The argument and flags binders are Mist's |
| `Expressions/ConstructionCall.cs` | Reads bound arguments, calls selection under its enum scope and wraps an attempt | Expressions, selection and `BindingAttempt` are Mist's |

## Cost

Bytes per bound `new T(...)` on Apple arm64, .NET 10, Debug assemblies with tiered compilation off, from
`GC.GetAllocatedBytesForCurrentThread` over 3,000 calls after 1,000 warmups. Each row binds the arguments, decides and
settles. The Mist column runs every ported helper on the way, not this slice alone.

| Construction | Before | Seed twin | Mist |
|---|---:|---:|---:|
| One signature that fits | 14,256 | 14,088 | 15,040 |
| Three signatures, one fits | 25,888 | 25,480 | 26,432 |
| One signature, refused | 35,968 | 35,592 | 38,688 |
| A lambda bound again | 44,168 | 43,664 | 44,648 |
| A lambda two signatures share, beside a value | 77,264 | 76,608 | 78,592 |
| `new T(new T(new T(lambda)))` | 117,088 | 115,840 | 120,768 |

Lists are bounded by the constraints of one parameter and the written arguments.

## Proof

| Claim | Where |
|---|---|
| Signature order and identity, offers, the search for a constructor, fit and the refusal's texts | `ConstructorConstraintRuleTests`, Tier 1 |
| Routing, one trial per position and target, and the winner's trials alone applied in silence | `ConstructionTrialDecisionTests`, Tier 1, on a stated call |
| The selected assembly holds the rules | `ConstructionTrialDecisionTests` compares it with the one the build selected |
| Identity of parameters and the real overloads | `ConstructorConstraintSelectionTests`, Tier 1 |
| Conversions, targeting, ranking, ties, refusals and prior failures through the binder | `TypeParameterConstructionSelectionTests`, `TypeParameterConstructionBindingTests`, `TypeParameterConstructionClosingTests`, `TypeParameterCreationBindingTests`, Tier 2 |
| Everything else is unchanged | The full suite on both builds |
