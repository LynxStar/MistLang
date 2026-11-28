# Implementation Plan

This list records the order the work was built in. Each step's commits carry its packet's tag, such as
`(ownership-v3 R4 stage B)`. Steps 1 to 4 landed one after another. Steps 5 and 6 were built side by
side, and so were steps 7 to 9, which step 10 joined. Steps 11 to 15 were built one after another,
with the two retargets of test fixtures that earlier steps left v3-illegal built beside steps 13 and
14. From step 16 the packets were built in waves, some side by side, so a step that names stages
groups packets of several waves.
Carbonek project MIST remains the record of outstanding work; MIST-1697, MIST-1698 and MIST-1641 are
to be re-scoped against this spec there.

Requirement 18, consuming destructure, is not part of this plan until it is designed.

## Order

1. **Judgments** (Requirements 1.1, 1.2, 1.12 and 4.1). Delivered.
   - `OwnedTypes` decides once whether a type is an Owned_Type, including inheritance, unions, tuples,
     newtypes, aliases and refinements, and whether a value is a Copyable_Value, using the field-aware
     Unchangeable judgment and excluding linear, affine and `Drop()` types.
   - The ownership rules read it, not the field-blind `Origins.IsUnchangeable` arm, which stays with
     purity's struct-by-value rule.
2. **Pointers in the amended specs** (Requirement 16). Delivered: ten specs point here.
3. **Samples** (Requirement 17). Delivered: the samples 17.1 names were rewritten toward v3 form, and
   the uses today's compiler refused in their legal form were left for the steps that build it.
4. **Syntax** (Requirements 7.6, 7.8 and 10.3). Delivered.
   - Parse `borrowed ref`, and refuse `ref borrowed` with a diagnostic that names `borrowed ref`.
   - Parse the moving type pattern `x is owned T name`.
5. **The exchange operators** (Requirement 8). Delivered.
   - The tokens and productions, the lowering in the order the design fixes, and the Storage_Location,
     writability, distinctness and defaultability checks. Their ownership rules came with step 18.
6. **Union disciplines** (Requirement 19). Delivered.
   - Drop a union-typed local, parameter or field by the member it holds, and elide the drop on a move
     of the union or of its payload.
7. **Clone** (Requirement 6). Delivered.
   - An owned type's `Clone()` returns `owned T` and implements `IClonable<T>`; every return of an
     ordinary `Clone()` is checked Fresh, and purity's clone rule uses that check.
8. **Fields** (Requirements 1.6, 4 and 15.1). Delivered.
   - The field rule for owned types, unions, tuples, linear and affine types; no owned value in a field
     of an ordinary type; the Clone route removed.
9. **Generic arguments** (Requirement 5). Delivered.
   - Refuse an Owned_Value type argument for a parameter without the constraints, except in an owned
     type's implements list and as `ValueTask`'s result, and narrow `owned` to non-substructural
     arguments.
10. **Integration** of steps 6 to 9: the field, generic-argument and Clone rules read each union's
    strictest member. Delivered.
11. **Owned slots** (Requirement 1.5). Delivered: every field of an owned type is an owning slot.
12. **Declarations** (Requirements 1.2 to 1.11, 3 and 13.3). Delivered.
    - Refuse ordinary bases of owned types; `owned`, `borrowed`, `borrowed ref` and `frozen` on ordinary
      types, `Func` variables included; owned values in statics; untiered parameters; non-`owned`
      returns; and members with no Tier position.
    - Remove ownership-v2 Requirements 1, 2, 9.5 and 9.6, and the purity rows for ordinary inputs and
      returns.
13. **Hand-outs** (Requirement 2). Delivered.
    - Refuse a Shared_Reference to an Owned_Value, abstract-typed destinations and default
      implementations on owned receivers included.
14. **No shared state** (Requirements 2.4, 10.5 and 14.4). Delivered.
    - The ownership flow holds no shared state. Owned tuples: a tuple with a linear, affine or relevant
      member exists only as a literal a deconstruction splits at once.
15. **Tier inference** (Requirements 13.1, 13.2 and 13.4). Delivered.
    - Remove the shared step from `var` inference, and make `with` bindings owned locals of their
      context.
16. **The .NET boundary** (Requirement 11). Delivered.
    - An argument is moved; a receiver and an owned result are refused, except intrinsic contracts.
17. **Roots, slot borrows and leases** (Requirements 7.3 to 7.7, with the truth table's lease rules).
    Delivered, in four stages: flow state rooted at `this` and at leases, with call operands pinned;
    the slot borrow's Owning_Slot, Live and step-down rules and its fact invalidation; locals that name
    a field of `this` or of a lease; and no write through a `frozen` or `readonly ref` lease.
18. **Moves out of owning slots** (Requirement 9). Delivered.
    - Refuse a direct move out of a field or a `borrowed ref` location, except inside `Drop()`, and
      `ref` returns of owned locations; judge the exchange operators' operands, then their flow.
19. **Lending by kind and struct `this`** (Requirements 7.1 and 7.2). Delivered.
    - A class is lent by reference, an owned struct as a clone, a linear or affine struct by location;
      `this` of an owned struct is the receiver's location.
20. **Type patterns** (Requirement 10). Delivered, in three stages: the pattern sites and their
    refusals; the lease a pattern takes; and the moving pattern with its owners.
21. **Async members** (Requirement 12). Delivered, in four stages: every held task completed exactly
    once; owned async results refused and leases held while their task is pending; what a lift or an
    async block may lend; and an async member's locations carried in cells.
22. **Ended values** (Requirement 8.6). Delivered: every value an exchange operator or `=` ends is
    released once.
23. **Drops across a class hierarchy, and struct fields changed through `this`.** Delivered.
24. **The final round**, built side by side on step 23: the flow and drop holes the review of steps 11
    to 23 left open; the samples (Requirement 17), with the new demonstrations banked in
    `samples/Ownership`; the book's snippets; these specs (Requirement 16); then a cleanup of the
    compiler and its tests, a merge of main and a final review.
25. **The gate** (Requirement 14). When generic disciplines has a Carbonek record, file Gaps G1 to G3
    as a task that work depends on, each with its probe.

## Tests

Follow `.claude/skills/testing-philosophy/SKILL.md`:

- each refusal at its rule's tier, Tier 1, or Tier 2 for rules that walk a body;
- the operators' lowering order at the emitter's tier;
- the observable behaviour in `samples/Ownership` through `AllFeaturesV2`.
