# Pairing type parts

MIST-4705 implements model proposal 7. At `fdcf72549`, six comparisons
in five files paired children. Six positional list checks, five pairings
of enclosing types with arguments and five pairings of function inputs
with results now have one implementation each in
[TypePairs](../../../Source/Mist/ProgramModel/Construction/Binding/TypePairs.cs).
[TypeParts](../../../Source/Mist/ProgramModel/Construction/Binding/TypeParts.cs)
supplies the same immediate children and roles to traversal and comparison.

## Decisions the readers keep

These examples use existing tests or inputs from their fixtures.

| Reader | What counts as the same | Example |
| --- | --- | --- |
| `TypeIdentity.Same` | Expands aliases, ignores tuple labels and recognizes a self-closed owner. Compares definitions recursively, qualifications by ownership, parameters by identity and unknown with unknown. Checks refinement declaration, base and known differences in bindings. Functions keep purity. Unions require equal counts and coverage both ways. | `SelfClosingSubstitutionTests` compares a nested type with its spelling inside the owner. In `UnionAndFunctionTypeInterningTests`, two copies of a tuple shape cannot cover that tuple and a flag. |
| `TypeIdentity.DiffersAtMostInTupleNames` | Drops tuple labels, allows a missing owner opposite a self-closed one and requires equal counts and mutual union coverage. Requires the same definition object and array rank, the same ownership, purity and CLR delegate object. Leaves such as aliases, refinements and unknowns must be the same object. | In `UnionAndFunctionTypeInterningTests`, a union merges functions over differently labelled tuples but retains both closings of `Below` at 3 and 50. |
| `ConversionRelation.SameName` | Strips labels and recognizes self-closings. Uses declaration or qualified names with the distinct-declaration check. No general alias expansion here. `IsIdentity` routes qualifications to Mist identity and filters indeterminate types including refinements and unknowns. Anonymous fields keep names and order, skip the general name shortcut, and compare unions positionally, functions with purity and unknown values by domain. | `RuntimeIdentityTests` pairs Standard and projected lists with the same CLR metadata name, yet separates tuples holding `A.C` and `B.C`. `ClrObjectContainmentTests` separates `unknown` and `System.Object`. |
| `CloneRenaming.Same` | Requires the same parameter and definition objects and matching owner presence. Compares tuples without labels, functions with purity and packs with their domain. Falls back to qualified names, including for aliases, refinements and unknowns. Unions admit a singleton on either side and require mutual coverage regardless of count. | `CloneRenamingRepeatedBindingTests` matches a union of two differently labelled tuples with the bare tuple. Normalization drops conflicting labels. |
| `StorageRecursion.Same` | Drops concrete tuple labels. Requires the same definition object and matching owner presence. Lifted values keep their domains and pack order. Other types, including functions, aliases, refinements, unknowns and unions, match by reference alone. | `StorageRecursionIdentityTests` allows relabelled tuple arguments and refuses a different enclosing argument or reversed pack. Its alias example follows the alias in the descent search, separately from equality. |
| `EmittedType.IsSame` | Compares two lifted values by conversion identity before storage normalization. Otherwise removes refinements and normalizes aliases and optionals through `Stored`. Treats both root spellings alike. Pairs flattened tuple slots and only the carried arguments, ignoring owners. The function fallback ignores purity and delegate identity. Equal-sized unions need coverage from left to right only. | The root pair from `ClrObjectContainmentTests` shares a representation. The repeated tuple and wider union from `UnionAndFunctionTypeInterningTests` match in only one direction here. |

## How the readers use the pairing

A reader checks the outer type and supplies its own recursive comparison.
`Construction` and `Signature` preserve short-circuit order. Clone matching
and conversion names check the owner first. Both identity checks and
storage recursion check arguments first. Only clone matching checks
inputs before the function result. `Tuple`, `Pack` and the projected
lists use `InOrder`, which checks arity and compares corresponding slots.
An associated type also uses it for its arguments. Anonymous field names
remain part of the conversion rule.

`SameConstituents` asks for coverage twice while keeping each operand on
its original side. Clone matching instead exchanges sides for the second
check. Emitted identity asks for coverage once. These checks allow the
same member to witness more than one match.

The backend supplies the lists for flattened `System.ValueTuple` and
constructions with erased lengths. The model still exposes the answer
through `IEmittedConversions.IsSame`. The frontend has no backend import.
`ClosingComparison` and its hashes are unchanged. No reader was left
behind and there was no language correction or new Mist program.

## Tests and state

Seven new Tier 1 cases use hand-built types. Four check signature direction,
arity, nominal delegates at union formation and anonymous member order.
Three check the backend's projected tuple result, erased array length
and directional union coverage. No cases were removed, migrated or added
at higher tiers.

No new field or settable property is assigned after initialization or
construction. There is no thread-static, thread-local or async-local
field in `Source/Mist`. The `AsyncLocal` name in `TreeBuilder.Contexts.cs`
belongs to emitted code. No owner document, Storm source, baseline or
diagnostic changed.

## Compatibility checks

A temporary .NET 10 probe called the six comparisons on all 308,025
ordered pairs from 555 hand-built types, including both modes of
`SameName`. The results on `fdcf72549` and the same revision with the
change were byte-identical across 2,156,175 decisions. Inputs included
aliases, refinements, unknowns, qualifications, spreads, packs, arrays,
nested owners, tuples, unions, functions and anonymous members. This
finite check supplements the per-reader tests.

The built CLI on those two revisions gave identical exit statuses,
stdout and stderr on all 473 projects.

| Group | Projects | Exit status on both builds |
| --- | ---: | --- |
| Samples | 125 | 118 succeeded, three libraries reported MIST0450, four projects without an entry point reported MIST0108 |
| Staged programs | 293 | 250 exited 0, 41 exited 1, `ChosenExit` exited 7 and `ConstructorThatThrows` exited 134 |
| Staged facts | 39 | 14 exited 0 and 25 exited 1 |
| Architecture programs | 16 | Six exited 0 and ten exited 1 |

Both runs of `AllFeaturesV2` matched the 112,314-byte baseline. All
three libraries also built with empty output. A separate `mist test`
on `Testing` passed all five cases on both builds. Only the runner's
restore time (122 and 141 ms) and duration (10 and 21 ms) differed.

## For the owner

No decisions needed.
