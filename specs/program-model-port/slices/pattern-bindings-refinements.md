# Pattern bindings and refinement tests

This slice follows the [port requirements](../requirements.md) and [design](../design.md).
It covers [pattern matching 5–7](../../pattern-matching/requirements.md),
[refinements 6 and 14](../../refinement-types/requirements.md) and
[ownership 10](../../ownership-v3/requirements.md). It ends at local declaration and
the predicate attached to a type test. Lease checking stays in analysis.

## Contract map

There are no source out parameters, records or record copies on this path.
The only iterator is EqualityBounds. Its only consumer takes the first item.
Conjuncts returns an existing operand list or a singleton, without yielding.

| C# site | Mist contract | Ownership, identity and lifetime | Order, failure and allocation |
|---|---|---|---|
| Declare, DeclareNamed | `PatternBindingPlan(int kind, bool permitted, bool moves, bool failed, bool error, ITypeParameter? pack)` | Readonly value for one declaration. Borrow the exact pack. The scope retains the new local with the same type and name span. | Discard precedes restriction. Only a prohibited name reports. An admitted local carries ownership, prior failure, Result state and pack. No plan object. |
| BindMovingTypeTest | `bool PatternBindingPlan.Receives(int? kind)`, `bool MovingFailed(bool failed, bool receives)` | Pure values. Tuple element names are already identifiers. | Missing and discard both report before type lookup. Still bind the test with failure set. |
| EqualityBounds and FirstOrDefault | `SyntaxNode? RefinementTests.FirstEquality(SyntaxNode node)` | Borrow the original syntax node for reporting. | Preorder through Storm's Children adapter. Stop before requesting another child on success. No match returns absence. No list or recursive yield frames. |
| PredicateOfTest | `bool RefinementTests.Rebind(bool bound, bool scoped)` | Only a declared, bound predicate with a scope gets a fresh tree per test. | Otherwise use BindRefinement. Rebinding uses the original declaration in a child body scope and retains only the tree. A missing repeat throws the existing invariant error. |
| RefinementPattern.Compose, Unaliased | `object? RefinementTests.Compose(IMistType tested, IRefinementSteps steps)` | Borrow types and opaque pattern references. One adapter per test. No structural comparison or cache. | Follow resolved aliases at every level. Ask derived before base, stopping at the first absent predicate. Never return a partial chain. A lone predicate keeps identity. |
| Conjuncts | `void Append(object pattern, IRefinementSteps steps)` | The adapter transfers its operand list to each new conjunction and drops its reference. | On unwind append base then derived, splicing immediate conjunction operands in order, retaining the test anchor and current refined type. No singleton arrays. |

## Bridges

* Remove PatternBindingPlan.ProgramModelSeed.cs and RefinementTests.ProgramModelSeed.cs when
  the bootstrap uses the Mist model by default.
* PatternBinder.Bindings.cs translates tokens, reports at the pattern, resumes named type lookup
  and declares locals. Remove it when the binder, scopes and local construction move to Mist.
* PatternBinder.Refinements.cs reports at the selected equality and runs binding attempts.
  Remove it when diagnostics and speculative binding are available in Mist.
* Model/Patterns/RefinementPattern.cs delegates to Construction/Binding/RefinementSteps.cs,
  which supplies pattern references, operand views and conjunction
  construction. Remove both and the opaque handles when Mist owns bound patterns.

## Cost and proof

A Release harness over the Debug default compiler on Apple arm64, .NET 10, measured
thread allocations over 100,000 calls after 10,000 warmups. An equality at the root
fell from 80 to 0 bytes per call. Composing two single predicates with a reused
lookup delegate fell from 216 to 184 bytes including the adapter, list and result.
A named moving plan took 0 bytes. These measurements exclude parsing, lookup and
rebinding. Ordinary tests also construct the adapter, even when there is no refinement.

PatternBindingPlanTests checks the direct decisions at Tier 1 and declaration,
short-circuiting and the rebinding invariant at Tier 2. RefinementCompositionTests
covers aliases and flattening. RefinedTypePatternBindingTests checks declaration scope,
tree identity and isolation of diagnostics and naming records. MovingTypePatternBindingTests
checks moving and ordinary variables, tuple ownership and diagnostic spans.
