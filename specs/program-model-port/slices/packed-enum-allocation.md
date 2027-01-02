# Packed enum allocation

Packed types requirements 10 and 11 enter at `EnumMemberBinder.BindAll` through
`PackedEnumBinder.Bind`. The declaration stream includes skips. The separate entity
stream has no skips and supplies the actual diagnostic and literal anchors.

| Source form | Mist contract | Ownership, equality, failure and evaluation |
|---|---|---|
| Bind and its two dictionary probes with CLR out arguments | `PackedEnumAllocation.Bind(IPackedEnumSite site, int limit)`, `IPackedFormula? Find(string name)` | One borrowed site per bind. Compare masks by value in a local set. Reallocate from scratch even for the last stable mask. Compare only explicit members present in both passes, in entity order until the first change. A repeated mask reports that member or the declaration. |
| Allocate, Allocation record, Prepend traversal | `PackedPass Allocate(IPackedEnumSite site, int limit, BigInteger? mask)` | A fresh class per pass with no copies or equality use. Index the existing head and tail in order without a list copy or iterator. Keep the first limit index, clamp before narrowing, and continue. Per-pass ordinal name table replaces duplicates while the written list retains every successful formula. Invalid reads add neither. |
| Owned and Aggregate delegates | `BigInteger Owned(IPackedEnumSite site, PackedPass pass)` | Expand numbers to stability then intersect with turned numbers to stability. Every evaluation in a round sees the same mask. No per-round result list. Local use moves the cursor, including earlier numbers in ownership only. |
| Storage and final TryGetValue | `int Storage(BigInteger width)`, `Bind` | Backing width precedes byte length then inference. Choose unsigned storage by width only when absent. Missing formula clears the value. Missing final bits retains any earlier limit anchor and stops application. Plan signed conversion only for fitting bits. Borrow entities and nodes, write only through construction callbacks. |
| PackedEnumConstants.Read, Chain, Terms and PackedFlagFormula record | `IPackedFormula? Read(int index)`, `IPackedFormula` evaluation | Keep the existing reader, ordinal CLR TryGetValue, precedence stacks and ordered syntax enumerations. Referenced and Complemented remain named record copies behind the interface. No structural comparison. Number, With and Shifted retain lazy delegates for At, Used and Numbers until the pass dies. Null At propagates oversized shifts. |

## Bridges and cost

* Remove `PackedEnumAllocation.ProgramModelSeed.cs` when bootstrap starts in Mist.
* Remove the site and table adapters in `PackedEnumBinder.cs` when Mist owns enum construction, syntax access, primitive bit operations, lookup and literal boxing.
* Remove the formula adapter in `PackedFlagFormula.cs` when the constant reader and its lazy formulas move together. The reader stays shared.

On macOS arm64, a Release reflection harness calls BindAll on the same prebuilt
Debug enum and context 2,000 times after 200 warmups, counting allocated bytes on
the calling thread. Input `A, B = (1 << (2 & ~A)), C = (1 << B), _: 2, E, D = 2`
gives owned 151, skipped 96 and width 8. The original implementation at
`4652b310f` costs 43,232 bytes per call including formula construction.
The seed probe costs 42,288 bytes per call. Indexed traversal avoids materializing
the syntax sequence. The adapter and per-pass name table replace the LINQ
enumerations and aggregate closures. The measurement covers the entire binding
call, including the shared reader, rather than attributing bytes to each change.

Tier 1 `PackedEnumAllocationTests` checks storage and boxing boundaries.
Tier 2 `PackedEnumBindingTests` exercises the production dispatch, including
reconciliation, diagnostics anchors, sparse wide clones and signed literals.
