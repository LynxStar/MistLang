# Sole candidate targeting and call argument settlement

This slice owns ArgumentBinder.Bind<T>, Absorbing, SoleByArity<T>, Fills and
Settle. Method-overloading requirements 2–4, type-argument-inference, variadics,
ref-parameters, array-literals and the ArgumentList grammar define the contract.
BindTargeted, spread expansion, trial engines, overload rules, call sites and
Stage 5 remain outside this slice.

## Contract map

Entities, expressions, syntax, candidate lists and original inheritance paths are
borrowed for one call. Decisions hold no model state. The adapters own mutable
substitution/form construction and the ordered output list until binding returns;
finished expressions retain their original syntax anchors and entity identities.
No source out parameter, yield iterator or record copy occurs in the selected
methods. Adjacent BoundArguments, PackSlot, CallForm and ArgumentMatch records
remain C# values; their copies and equality are not used by the new decisions.
The CLR dictionary lookup is interop, not a source out contract.

| Source | Concrete Mist export | Evaluation, failure and allocation |
|---|---|---|
| SoleByArity<T>, Fills | CallTargeting.Sole(ICallTargeting, IValueFacts, ICollectionFacts): int; Fills(parameters, count, facts, collections): bool | Index -1 means no sole candidate. Preserve exact count first; otherwise admit defaults/collection expansion, excluding unknown value-pack lengths. Ask candidate-specific stated arguments only after arity fits. Stop immediately on the second match. No candidate projection or eager stated list. |
| Bind<T> | CallTargeting.Plan(site, facts, collections): CallTargetPlan | Build the original receiver/path substitution even without a sole candidate; add associated substitutions, then stated method arguments, then the binding form. Explicit arguments and candidate-specific stated arguments remain distinct for inference flags. Target failure flags come from declared parameters. No candidates differs from several candidates. |
| Absorbing | CallTargeting.Absorbing(site, sole, facts): CallPackTarget? | Preserve flattened index, pack reference only when owned by the candidate, and explicit/inference flag. Optional readonly struct replaces only the boundary value; the adapter maps it to the existing PackSlot. |
| Settle | CallSettlement.Settle(ICallSettlement): void | Visit original arguments left to right into one adapter-owned list. Arrays settle first, withholding a target for ref or missing slots. Groups and nondeferred values keep identity. Missing slots fail only unbound lambdas/contextual expressions. Deferred tuples bind before non-ref entry; switches enter only for non-ref. Pass parameter failure through trials. Partial lambda parameter binding requires an error-return shape, a nonfailed parameter and no prior failure anywhere in the original list. Infer async results from the declared return, then lend spreads before settling method groups. |

The ordinary adapters expose entity/interop facts and invoke existing services.
Shape projection, deferred detection, prior-failure inspection and type categories
remain facts; their ordering and the choice of binding action belong to Mist.
No diagnostic is added by this slice; errors keep the same node and existing
trial services keep diagnostics and speculative registries.

## Bridges

| File | Removed when |
|---|---|
| CallTargeting.ProgramModelSeed.cs, CallSettlement.ProgramModelSeed.cs | The default bootstrap uses Mist; variant discovery excludes these twins. |
| Expressions/CallTargetingSite.cs | Overload entities, substitutions and CallForm construction move to Mist. The generic Bind<T> signature remains an ordinary adapter for stable consumers. |
| Expressions/CallSettlementSite.cs | Expressions, binding contexts and the individual settlement services move to Mist. The Settle signature remains a stable adapter. |
| Existing contracts project | Entity contracts move to Mist. No new central build settings are needed. |

## Verification and cost

Direct Tier 1 decisions use stub sites. Tier 2 consumer checks use existing
hand-built binding inputs. Assembly selection and resolved consumer call operands
must identify Mist.Core in the default build and MistProgramModel in the variant.
Both builds use the same commit in separate checkouts and fresh external Storm
and ProgramModel output directories. The allocation probe calls the unchanged ArgumentBinder entry points, with an
empty argument list for targeting and three hand-built literals for settlement.
On macOS arm64, SDK 11.0.101 targeting net10.0, a Release harness measures the
Debug compiler with GC.GetAllocatedBytesForCurrentThread over 100,000 calls
after 10,000 warmups. Results are bytes per call, excluding fixture construction.

| Query | Original C# at f85eadf0f | Seed twin | Mist |
|---|---:|---:|---:|
| Bind, no candidates | 40 | 184 | 184 |
| Bind, sole empty signature | 456 | 544 | 544 |
| Settle, three ordinary values | 456 | 288 | 864 |

Targeting adds one call-scoped adapter and reads parameter lists through contract
interfaces. Settlement replaces the indexed LINQ iterator and captured callback with one adapter and an exactly sized
list. There is no candidate or stated-argument materialization. Pack ownership
walks only the selected candidate's type parameters. The Mist emitter lowers the
four enum comparisons on each ordinary value's path
to object.Equals, boxing both operands: the three-value probe adds 576 bytes
compared with the seed. These are measured costs, not a timing assertion. Changing
the compiler's enum equality lowering is outside this slice.

The two exports resolve from the actual ArgumentBinder call operands to Mist.Core
in the default build and MistProgramModel in the variant. Both builds pass
31705 model/compiler tests, 328 CLI tests, 28 Storm integration tests and 1067
Storm generator tests. Both builds' focused call checks pass all 201 cases;
52 new cases comprise 38 Tier 1 decisions and 14 Tier 2 arity/adapter cases.
The completion report retains exact commits, commands, full-suite results,
provenance hashes and session-local ledger paths.
