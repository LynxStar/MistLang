# Dormant Stretch Goals

This material is outside v1. Revisit it only after the v1 specification is finished and
its implementation is complete. It supplies no v1 requirement, acceptance case, API,
implementation prerequisite, or pending decision. Do not bring it back into the active
design or implementation before both conditions hold.

## Array-part borrowing

V1 does not borrow individual array elements, including an element loan that would keep
the entire array unavailable. The exclusion covers getters, indexers, iterators, and
collection-ingestion APIs that would export such loans. Locking the whole parent does
not bring those operations into v1. Whole-array loans and moving owned elements remain
separate operations in the active contract.

The following historical sketch is retained verbatim, not approved as a v1 API:

```mist
public borrow(this) T BorrowAt(int index) with borrow
    where T : owned
```

The discussion distinguished a returned loan from the stored item's ownership and from
receiver access during the call. It also observed that lending need not require ownership:
an existing loan can sometimes re-lend within its bounds. Those observations do not adopt
a new generic borrowing constraint or an array-part lending mechanism.

Separate slots, overlapping indices, retained enumeration results, structural mutation,
and restoration of parent access belong to this dormant topic. No choice about their
eventual contracts is made here.

## Indexed lease provenance

The [Array contract](array-contract.md#indexed-lease-provenance) covers the implemented
follow-up using `=:`. The following historical sketch records the original v1 limitation
and the proposed `ExchangeAt` syntax. It does not define an Array member.

```mist
public borrow(first) Engine ExchangeAndReturn(borrowed Engine first, borrowed Engine next)
{
    owned var array = MakeLoanArray(first); // Array<borrowed Engine, 1>
    borrowed var old = array.ExchangeAt(0, next);
    return old; // Compile-time error. Cannot prove old carries first's lease.
}
```

The sketch assumes MakeLoanArray forwards first's lease into slot zero. It is a rejected
example, not evidence that v1 can export a borrowed slot through ExchangeAt. Even index
zero in a one-element array does not prove that an outgoing result carries first's lease.

The user's exploratory signature is retained verbatim:

```mist
intrinsic public TValue@ArrayBounds ExchangeAt(ArrayBounds index, TValue replacement)
    with @discipline(replacement);
```

This sketches a result related to the prior contents of indexed storage, with the original
lease identity, lender, and deadline preserved. It does not establish syntax or semantics
for referenced lifetimes. No v1 operation or proof may depend on it.
