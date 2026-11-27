# Implementation Plan

Carbonek project MIST is the record of this work. This list gives the order the work must land in,
and the outstanding obligations are filed there when the work is dispatched. MIST-1697, MIST-1698
and MIST-1641 are re-scoped against this spec at that point.

Requirement 18, consuming destructure, is not part of this plan until it is designed.

## Order

1. **Judgments** (Requirements 1.1, 1.2, 1.12 and 4.1).
   - Decide once whether a type is an Owned_Type, including inheritance, unions, tuples, newtypes,
     aliases and refinements.
   - Decide once whether a value is a Copyable_Value, using the field-aware Unchangeable judgment and
     excluding linear, affine and `Drop()` types.
   - Move the ownership rules off the field-blind `Origins.IsUnchangeable` arm, which fixes MIST-1697's
     cause; leave purity's struct-by-value rule on it.
2. **Declarations** (Requirements 1.2 to 1.11, 3 and 13.3).
   - Refuse ordinary bases of owned types, and `owned`, `borrowed`, `borrowed ref` and `frozen` on
     ordinary types, including `Func` variables.
   - Refuse owned values in ordinary fields and statics, untiered parameters, non-`owned` returns, and
     members with no Tier position.
   - Remove ownership-v2 Requirements 1, 2, 9.5 and 9.6, and the purity rows for ordinary inputs and
     returns.
3. **Fields** (Requirements 4 and 15.1).
   - Add the field rule, and remove `owned` fields on ordinary types and the Clone route.
   - Apply it to unions, tuples, linear and affine types.
4. **Generic arguments** (Requirement 5).
   - Refuse an Owned_Value type argument for a parameter without the constraints, except in an owned
     type's implements list and as `ValueTask`'s result.
   - Narrow the `owned` constraint to non-substructural arguments.
5. **Hand-outs** (Requirements 2 and 13).
   - Refuse a Shared_Reference to an Owned_Value, including abstract-typed destinations and default
     implementations on owned receivers.
   - Remove the shared step from `var` inference.
   - Make `with` bindings owned locals of their context.
6. **Clone** (Requirement 6).
   - An owned type's `Clone()` returns `owned T` and implements `IClonable<T>`.
   - Check that every return of an ordinary `Clone()` is Fresh, and switch purity's clone rule to that
     check.
7. **The slot borrow and struct lending** (Requirement 7).
   - Parse `borrowed ref`, and refuse `ref borrowed`.
   - Check the Owning_Slot and Live rules, the step-down rule and fact invalidation.
   - Lend linear and affine structs by location, and make struct `this` the receiver's location.
   - Revise the ref-parameters warning text.
8. **The exchange operators** (Requirements 8 and 9).
   - Add the tokens and productions.
   - Add the Storage_Location, Live, writability, distinctness and defaultability checks.
   - Lower in the order the design fixes, ending old values under drop-semantics.
   - Refuse a direct move out of a field or a `borrowed ref` location, except inside `Drop()`.
   - Refuse `ref` returns of owned locations.
9. **Type patterns** (Requirement 10).
   - Add the grammar for `is owned T x`.
   - Patterns lend by default under the truth table, and `is owned T x` moves.
   - Refuse member subpatterns that bind an Owned_Value.
10. **The .NET boundary and async** (Requirements 11 and 12).
    - An argument is moved; a receiver and an owned result are refused, except intrinsic contracts.
    - Refuse async members with owned results, and extend leases to the task's await.
11. **Union disciplines** (Requirement 19).
    - Drop a union-typed local, parameter or field by the member it holds, wherever drop-semantics
      drops that member; elide the drop on a move of the union or of its payload.
    - Count a union-typed field as its strictest member in the field-discipline matrix.
    - Move `samples/ResultFoundation` from `Result<Token, string>` onto unions.
12. **Specs, samples, book and baseline** (Requirements 16 and 17).
    - Edit the amended specs to point here.
    - Rewrite or remove every refused use in the listed samples and the 36 snippets.
    - Change the baseline only by their lines, and bank the new demonstrations in `samples/Ownership`.
13. **The gate** (Requirement 14). When generic disciplines has a Carbonek record, file Gaps G1 to G3
    as a task that work depends on, each with its probe.

## Tests

Follow `.claude/skills/testing-philosophy/SKILL.md`:

- each refusal at its rule's tier, Tier 1, or Tier 2 for rules that walk a body;
- the operators' lowering order at the emitter's tier;
- the observable behaviour in `samples/Ownership` through `AllFeaturesV2`.
