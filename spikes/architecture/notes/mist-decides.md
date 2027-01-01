# Mist decides which conversions count

MIST-4727 settles the question in [emitted arguments](emitted-arguments.md).
With `new T(n, "x")`, the conversion from `System.IntPtr` to `long` cannot
keep the string overload in the running. Mist can pass the pointer as
`System.Object` and bind the literal as a regex. It selects that constraint.
With only `new(long)` and a pointer, it reports `MIST0699`.

## One test for a match

[ConversionEvidence](../../../Source/Mist/ProgramModel/Contracts/ConversionEvidence.cs)
had two positive predicates. The permissive one, `CanPass`, had 24 reads
in nine files, including intermediate evidence calculations. It has zero
now. Only `IsProven` establishes a match. `IsImpossible` lets an evidence
producer distinguish a disproved path from a possibility. A composite
retains the weakest evidence of its parts.

Three places could rank constructor signatures, the ordinary resolver,
the backend's `ConstraintSignatureOrder` and a separate signature search
in `ConstructorConstraintSelection.Promises`. Now
[OverloadResolution.Rank](../../../Source/Mist/ProgramModel/Construction/Binding/OverloadResolution.Ranking.cs)
orders the applicable candidates. A targeted trial can compare the
element, tuple or function result targets it has already shown to fit.
An exact match beats a conversion. Incomparable signed and unsigned
targets tie under [method overloading §§3.3 and 4.3](../../../specs/method-overloading/requirements.md).
The two `IsLeftToCSharp` properties and the backend's ranking operations
are gone. Target-typed construction reads the selected parameter types.

[Unknown type §§4 and 8](../../../specs/unknown-type/requirements.md)
allow widening a class closing to the corresponding closing with
`unknown`. The proof is `UnknownTypeRequirement8`. The reverse direction
and reading an unknown value as an arbitrary concrete type gain nothing
from the representation as `dynamic`. An in-range folded integer and a
successful contextual callable trial have their own proofs under method
overloading §§3.7 and 3.13. A failed fold supplies no integer.

## Inventory and CLI results

Names link to the complete inputs. A diagnostic means exit 1 and empty
stdout. Success means exit 0 and empty stderr. A dash means success with
empty stdout. The last column records what the reader can establish,
including cases where a later stage hides the choice.

| Reader and previous behavior | Program | Before | After | Decision |
| --- | --- | --- | --- | --- |
| `TypeParameterConstruction.Retargeted` kept the original arguments when a foreign conversion might work | [ConstraintPointerLong](../programs/ConstraintPointerLong/Program.mist) | MIST0736, open slot | prints `2` | Only the object and regex signature fits. |
| The same check admitted a possible narrowing | [ConstraintPointerByte](../programs/ConstraintPointerByte/Program.mist) | MIST0736, open slot | prints `2` | The byte candidate drops out too. |
| `Retargeted` included uncertain trials in ranking and in the search for common targets | [ConstraintTrial](../programs/ConstraintTrial/Program.mist) | — | — | Apply only the winning trial. The generic body has no caller. |
| `EmittedArgument.To` and `EmittedConversion.BeyondMist` could retain a foreign conversion beside a proven one | [ConstraintPointerOnly](../programs/ConstraintPointerOnly/Program.mist) | MIST0699 | MIST0699 | The old trial already required at least one proof. A possibility alone still fails. |
| `TypeParameterConstruction.IsBeyondEmittedSignatures` consulted `ConstraintSignatureOrder.MayBeBest` before erasing lengths. `Best` could prefer signed targets | [ConstraintOrder](../programs/ConstraintOrder/Program.mist) | — | MIST0386 | Both array signatures fit and neither integral target wins. |
| `ConstructorConstraintSelection.Fits` and `EmittedArgument.To` see a closing emitted as dynamic | [ConstraintDynamic](../programs/ConstraintDynamic/Program.mist) | — | — | The class widening is specified. |
| `ConversionRelation.WidensToUnknownArguments` supplies the ordinary assignment proof | [UnknownWidening](../programs/UnknownWidening/Program.mist) | — | — | The same widening needs no trial. |
| `RuntimeConstructorJudgment.IsTakenByCSharp` let a possible string-to-span conversion rescue a failed call | [RuntimeSpan](../programs/RuntimeSpan/Program.mist) | MIST0736, open slot | MIST0390 | `Select` requires proof at every position, including in the fallback pass. |
| Runtime success also discarded the projected constructor | [RuntimeValue](../programs/RuntimeValue/Program.mist) | MIST0736, open slot | MIST0736, bodyless String | The selected constructor and its form travel with the arguments. |
| `ExpressionBinder.ImplicitConstruction` assumed a missing projection might provide an overload | [MissingConstructor](../programs/MissingConstructor/Program.mist) | MIST0736, open slot | MIST0385 | No signature takes an argument. Intrinsic wrappers require proof for their wrapped value. `FlagsBinder.Choose` no longer needs a primitive exception. |
| `ShapeConstruction.MayConvert` accepted any possible present value | [ShapePointer](../programs/ShapePointer/Program.mist) | MIST0736 | MIST0380 | `Converts` needs assignability or a proven `ToPresentValue`. |
| The same path accepted a possible fold | [ShapeConstant](../programs/ShapeConstant/Program.mist) | MIST0736 | MIST0736 | Mist proves that five fits a byte. The emitter still lacks shape construction. |
| `UnionConversion.Bind` let a possible entry block a proven alternative | [UnionPointer](../programs/UnionPointer/Program.mist) | — | — | Only proven entries and proven comparisons can select the narrowest member. |
| `UnionRepresentation.ResolvesAmbiguity` used standard conversions to separate tuple rivals | [TupleRivals](../programs/TupleRivals/Program.mist) | — | — | The numeric ordering is proven. |
| `Comparability.MayReach` allowed an unconfirmed foreign interface conversion in a pattern | [ComparableConstant](../programs/ComparableConstant/Program.mist) | MIST0736 | MIST0197 | The optional interface has no proven conversion from the literal. |
| `CommonArmType.Of` could use a possible common type for switch arms | [ArmConversion](../programs/ArmConversion/Program.mist) | MIST0157 | MIST0157 | The assignment check also refuses this input. |
| `RefStructText.Taken` ranked operators using possible array variance | [RefTextVariance](../programs/RefTextVariance/Program.mist) | prints `value RefTextVariance.Animal[]` | MIST0200 | Neither array target has a proven advantage. |
| `RefStructText.InHole` uses the same order for interpolation | [RefTextChoice](../programs/RefTextChoice/Program.mist) | prints `2` | prints `2` | The numeric comparison remains proven. |
| `EmittedEquality.Standard` tested possible conversions for equality candidates | [EnumEquality](../programs/EnumEquality/Program.mist) | prints `False` | prints `False` | The newtype and enum comparison retains its proof. |
| `AttributeFlags.Reaches` treated an unevaluated integer as zero while deciding between arrays and flags | [AttributeChoice](../programs/AttributeChoice/Program.mist) | MIST0736 | MIST0731 | `AttributeArguments.Reaches` eliminates the byte candidate. The flags migration rule sees the literal. |
| `AttributeBuilder` left the final constructor to the target, including a single possible match | [AttributePossible](../programs/AttributePossible/Program.mist) | MIST0736 | MIST0390 | The cast does not establish an in-range constant. |
| An attribute with two equal candidates reached target overload resolution | [AttributeTie](../programs/AttributeTie/Program.mist) | — | MIST0386 | Mist reports the tie. |
| An attribute with a narrower proven target had no recorded form | [AttributeNarrow](../programs/AttributeNarrow/Program.mist) | — | — | `AttributeArguments.Select` records the byte slot. `CsAttribute.Of` casts to the recorded target when representations differ. |

## Where the evidence travels

* `StandardConversion.Exists` asks for proof, including in recursive
  element comparisons. `HasStandardConversion` carries that answer to
  `Comparability` and `CommonArmType`. Equality, ref-struct text and
  tuple rivalry read it directly. `EmittedArgument.StandardTo` checks
  numeric argument conversion separately from the order of projected
  numeric types. A possible span conversion supplies no fallback.
* `EmittedArgument.To` checks the parts, ordinary assignment and the
  target-specific switch or tuple slots. `BeyondMist` can prove a constant
  or a unique operator from its folded value. A guess about a foreign type
  or dynamic expression cannot qualify a candidate. `UnionRepresentation.Check`
  likewise looks for a constant proof even when the type relation is
  uncertain. `EntryOutcome.Possible` describes unresolved ownership paths
  when no representation is supplied or proven paths lack a unique winner.
  It grants no conversion.
* `TypeParameterConstruction.BindAsWritten` uses assignability and method
  group applicability first. If nothing fits, each trial belongs to one
  argument and target in that call. Only the winner's trials are committed.
  `FlagsConstruction` retains the existing second reading of literals as
  flags. Earlier binding failures and invalid constraints still own their
  diagnostics. The runtime path returns the actual arguments selected
  during flags binding along with the closed call form.
* `AttributeBuilder` passes the selected form to `DeclaredAttribute`.
  The check for a whole collection and the ranking step share that form.
  The emitter reads it without repeating overload resolution.

The [generic constraint rules §§6.5–6.6](../../../specs/generic-constraints/requirements.md)
require a matching signature. The owner settled how much evidence counts.
No work on `MIST0736` was needed for either example from the note. The
existing lowering path sees a closed signature as a consequence of binding.
Unsupported emission of the runtime bodyless member and of the alias shape
remains outside this decision.

## Proof and boundaries

* Tier 1 added two cases for the named widening proof and the distinction
  between numeric ordering and argument conversion. Three cases testing
  only the removed backend order went with it, one signed preference and
  two positions of an uncertain comparison. Foreign evidence, weakest
  tuple evidence, range, union selection, constant patterns and ref-struct
  ordering retain direct tests.
* Tier 2 added six cases. The binder selects the object and regex signature
  in both declaration orders, refuses the lone pointer conversion, and
  accepts the generic widening. The attribute binder records the byte
  target and refuses a signed tie. Existing cases now check the chosen
  form, settled arguments or Mist diagnostic. No Tier 2 cases were removed.
  No change at Tiers 3–6. The CLI inputs above are manual probes.
* Fields or settable properties assigned outside initialization or a
  constructor, and their writers — none. Trial caches are local.
  `DeclaredAttribute.Form` is read-only. There are no thread-static,
  thread-local or async-local fields under `Source/Mist`. The sole
  `AsyncLocal` string in `TreeBuilder.Contexts` names a generated type.
  Neither frontend directory names `Mist.Backends`.
* No changes to samples, the baseline, Standard, the book, Storm, specs,
  skills or instruction files. The eleven book pairs selected by attribute
  or constructor-constraint syntax and a switch with list patterns compiled
  unchanged through SnippetEmitter in a scratch copy.

## Program comparison

The built CLI ran executables and built libraries in quiet mode. The
comparison checked exit status and the exact bytes on both output streams
for 558 projects. Before captures used main at `1fd52bdaf`, supplemented
by `9078867e2` for the eight new indexer inputs and the sequential rerun
of dependent sample builds. The subsequent change at `d1eaad956` only
edits the variadics spec.

All 535 existing projects matched, including 125 sample manifests,
293 staged programs, 39 staged facts programs and 78 architecture programs.
`AllFeaturesV2` matched the 112,314-byte baseline. `mist test samples/Testing`
passed all five cases both times. Four sample manifests without standalone
entry points (`ClrRefReadonly`, `Tuples`, `TypeAliases` and `TypeUnions`)
still report `MIST0108` when run directly. Of the 23 new inputs, 12 changed
as shown above and 11 retained the same observable result.

## For the owner

None. No reader needed an exception.
