# Slice: newtype source cycles and conversion eligibility

The [requirements](../requirements.md) say what a slice owes and the [design](../design.md) how one is built. This
file holds the mapping for MIST-4883.

**Path.** It starts when every newtype has a source. It decides which newtypes reach themselves through their sources,
and, for each clone that is left, which conversions to its source can exist. It ends at a plan. C# builds the field, the
operators and their bodies from the plan, because those are still C# entities.

## Mapping

"Borrowed" means the helper stores the reference it was given and never copies or changes it.

| C# helper | Form | Mist contract | Ownership and lifetime | Identity and equality | Errors | Evaluation and allocation |
|---|---|---|---|---|---|---|
| `NewtypeSourceCycles.Find(newtypes)` | static method over two hash tables and `Skip` | `IReadOnlyList<INewtype> NewtypeSourceCycles.Find(Standard.IEnumerable<INewtype> newtypes)` | Caller owns the list; newtypes are borrowed | By reference. A constructed source is followed to its definition | None. An absent, failed or other source ends the walk | Eager, as before. The input is read once. One path and one index table per start |
| `NewtypeConversions.Enclosing(type)` | iterator | None of its own. It reads `DeclaringChain.Outward` and keeps the `IMemberType` entries | The list lives for one decision | Types by reference, innermost first | Empty for a top-level clone | Eager: one list for the clone, and one for the source only when the clone is inside a generic |
| `NewtypeConversions.IsWithinTheEmittersReach(clone, source)` | static method | Private to `NewtypeConversionRules` | Pure | Value | False for a pack on either side, or an encloser the namespace cannot name | Same short circuits |
| `NewtypeConversions.IsCopyable(source)` | static method | `bool NewtypeConversionRules.IsCopyable(IConcreteType source)` | Pure | Value | None | No allocation |
| `UnheldSlot(clone, source, sourceType)` | LINQ over fields, properties and base, with a local function | `UnheldSlot?`, a class with `Member`, `Renamed`, `Declared` | The plan owns it; types are borrowed | Slots pair by position. Types compare by qualified name | It is the refusal: the first slot that names the source | In order, and it stops at the first. C# also closed the base first; closing interns nothing, so this is not observable |
| `CloneMethod(source, interner)` and the search for its renamed twin | static method, `Any`, `Find` | The `SourceClone` and `RenamedClone` of the plan | Methods are borrowed | By reference. The twin shares the declaration node | Both absent when the source is not its own `IClonable` or has no `Clone` with a body | One pass each |
| The branches of `Synthesize` | early returns | `NewtypeConversionPlan NewtypeConversionRules.Plan(IConcreteType clone, IMistType sourceType, INewtypeEntities entities)` | New plan per clone, read once | By reference | `None` converts nothing. `Unheld` carries the slot | One object |
| The guard of `SynthesizeDerived` | one condition | `NewtypeConversionPlan NewtypeConversionRules.PlanDerived(IConcreteType clone, IMistType sourceType, INewtypeEntities entities)` | As above | By reference | `None` or `Derived` | One object |

`NewtypeConversionPlan` has a `Kind` (`None`, `Wrapped`, `Copied`, `Cloned`, `Unheld`, `Derived`), the source's definition
`Source`, the clone's own type `Itself`, and the entities its kind needs. No helper on the path has an `out` parameter.
The one record is `UnheldCopy`, which the cast rule reads. It stays C#, and the adapter fills it from `UnheldSlot`.

### What the contracts do not say

`INewtypeEntities` is a Mist abstract that a C# class implements for one clone. Each member reads one fact or calls
one existing service. None decides.

| Member | Reads |
|---|---|
| `IsPack(parameter)` | `TypeParameter.IsPack` |
| `HasBody(method)` | `Method.Body` |
| `SharesDeclaration(first, second)` | `Method.DeclarationNode`, by reference |
| `HasDerivedClone(type)` | `ConcreteType.DerivedClone` |
| `IsCloneConversion(conversion)` | `CastOperator.CopiesClone` and `ClonesThrough` |
| `SelfType(type)` | The type, or the interned construction over its own parameters |
| `Close(declared)` | `TypeSubstitution` for the source construction, built once per clone |

`SelfType` interns, and the emitter reads constructions in the order they were interned. The plan therefore asks for
the clone's own type first and the source's second, at the same points as before.

## Beside the path

| Helper | Why it stays |
|---|---|
| `NewtypeConversions.Copy`, `Through` and the `Value` field | They create C# members |
| `NewtypeConversions.Bind` | Binds a body and withholds its diagnostics. It decides no eligibility |
| `NewtypeBuilder.RejectCycles` | Reports MIST0419 at the declaration node and marks the C# entity |
| `NewtypeSourceDeclarations`, `NewtypeCloner` | Source lookup and clone creation, which other slices own |

## Cost

Measured on an Apple arm64 machine with .NET 10, Release harness over the Debug compiler assemblies, other work on the
machine. Each time is the best of seven batches of up to 200,000 operations after warm-up, in the better of two runs.

| Operation | C# before | Seed twin | This contract, in Mist |
|---|---|---|---|
| `Find` over 1,000 newtypes of a class, per newtype | 64 ns, 377 B | 66 ns, 377 B | 70 ns, 377 B |
| `Find` over one cycle of ten, per newtype | 67 ns, 331 B | 72 ns, 331 B | 83 ns, 345 B |
| `Synthesize`, four fields, clone nested three deep in plain types | 718 ns, 2,664 B | 818 ns, 2,968 B | 674 ns, 2,312 B |
| The same inside a generic, which also lists the source's enclosers | 789 ns, 2,728 B | 881 ns, 3,144 B | 780 ns, 2,584 B |

`Synthesize` runs once per clone in a compile. The materialized lists are as long as the nesting. The 304 to 416 B a
seed twin adds hold the chains, the plan and the entity reader.

## The bridge

| File | Role | Removed when |
|---|---|---|
| `Construction/Types/NewtypeSourceCycles.ProgramModelSeed.cs`, `NewtypeConversionRules.ProgramModelSeed.cs` | Seed twins for the default build | The default build starts from a Mist compiler |
| `Construction/Types/NewtypeEntities.cs` | Implements `INewtypeEntities` over the C# classes | Types, methods, parameters and the interner are Mist's |
| `Construction/Types/NewtypeConversions.cs` | Builds C# members from a plan | Members and bodies are Mist's |

## Proof

| Claim | Where |
|---|---|
| Order, self and indirect cycles, tails, constructed sources and shared definitions | `NewtypeSourceCycleTests`, `NewtypeSourceWalkTests`, Tier 1 |
| Each kind of plan, each refusal, and the order of interning | `NewtypeConversionRuleTests`, Tier 1 |
| The selected assembly holds the decisions, and `Mist.Core` holds no twin beside it | `NewtypeTargetTests`, Tier 1 |
| The operators built from a plan, and the refusals at a cast | `NewtypeCopySynthesisTests`, `NewtypeConversionBindingTests` and the other newtype tests, unchanged |
| Everything else is unchanged | The full suite on both builds |
