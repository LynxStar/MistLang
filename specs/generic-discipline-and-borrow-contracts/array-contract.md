# Intrinsic Array and growable storage

[Array.mist](../../Source/Standard/Bootstrap/Array.mist) defines the intrinsic surface.
[UserList.mist](../../samples/QualifiedArrayStorage/UserList.mist) implements the
collection operations. The compiler knows the array's storage and the contracts
of the list's members. It has no special case for the name of the list or helper.

## Construction and capacity

An array has a fixed length. A size expression can be computed at runtime.
The caller proves it lies in `ZeroOrPositiveInt` and the type retains the evaluated
value. Indexing requires proof of both bounds against that length.

A list stores a `private (T | void)[] backing` and a count. It initializes unused
capacity with `[void, void]`. This literal creates no loans, so it can initialize
the field directly in a pure constructor. A literal that retains an actual lease
still needs a local owner with a known lifetime. Each present value preserves its
own obligations. A loan of an optional location
continues to restrict that location even if the payload happens to be absent.

A callback may create a fresh value on each invocation. It cannot repeatedly hand
out a captured exclusive loan or move one captured owner. The callback contract
is unchanged at length one. A typed array literal or direct guarded store can name
each lender separately.

## Indexed storage

An ordinary write to potentially tracked storage needs evidence that the current
contents can be discarded. The proof belongs to the actual array and index.
`backing[i] is void` proves absence. A test of a fully untracked alternative such
as an integer can also permit overwriting that alternative. Neither a spare count
nor a test on a detached copy proves the contents of a slot.

```mist
private void StoreAt(int index, T value) with @discipline(value)
    where index >= 0
    where backing[index] is void
{
    if (index < this.backing.Length)
    {
        this.backing[index] = value;
    }
}
```

The caller checks `index >= 0 && index < this.backing.Length && this.backing[index] is void`
before calling `this.StoreAt(index, value)`. The checker substitutes the actual receiver,
field and index after evaluating the arguments. Only a matching absence fact satisfies
this particular precondition. The body starts with that fact and separately proves
the bounds. The call consumes the proof. Mutation, changing the index, replacing the
backing storage or a possibly interfering call invalidates it. A join keeps facts
established on all incoming paths.

## Exchange and cleanup

| Operation | Storage effect |
|---|---|
| `a[i] :=: a[j]` | Rearrange distinct live writable locations under the same holder |
| `a[i] =: value` | Install the replacement and account for the displaced value |
| `a[i] =: void` | Clear an optional slot and account for its previous contents |
| `owned var first = a[0] =: void` | Move out an owned entry and its obligations |

`Insert` appends the input once and swaps adjacent entries toward the insertion
point. `RemoveAt` exchanges the selected entry with `void` and swaps the gap to
the end. `RemoveFirst` uses the same gap closing loop after taking the first value.

When an owning exchange discards the old value, the compiler emits its required
cleanup once. The list can replace or clear a retained entry in place. Its caller
still relies on the original retention bound. A plain index read, iterator or slice
cannot export a loan. A lease-bearing swap requires proof of a common responsible
holder, including for two private backing fields of the same
receiver. Equal block end points alone cannot establish that relationship.

The array's cleanup visits the active alternatives. Owned entries follow their
discipline. Relevant references each receive their own Drop. Loan entries release
their grants and leave cleanup of the referents to the lenders. The `void` case
has no work. In a union with distinct loan qualifications the bound value selects
the matching referent. No operation may select a lease by declaration order.

## Indexed lease provenance

An exchange can transfer a loan already held by an intrinsic array. In this example
the array holds `first` until the exchange, then holds `next` until it leaves scope.

```mist
public static borrow(first) Engine ExchangeAndReturn(
    borrowed Engine first, borrowed Engine next)
{
    owned Array<borrowed Engine, 1> array = [first];
    borrowed var old = array[0] =: next;
    return old;
}
```

The literal establishes the lender of slot zero. The exchange transfers that loan
to `old`, which keeps the original lender and deadline. The ordinary `borrow(first)`
check follows the loan back through any intermediate reborrows. The caller can use
`next` again when the local array ends. The returned borrower keeps `first` suspended
until the borrower ends. Only the owners drop the referents.

Insert `Inspect(array)` before the exchange. The parameter determines the proof even
when the method body is empty.

| Method | Effect on the exchange |
|---|---|
| `static void Inspect(frozen Array<borrowed Engine, 1> array) {}` | Preserves slot zero's lender. The return succeeds. |
| `static void Inspect(borrowed Array<borrowed Engine, 1> array) {}` | May rearrange or replace entries. Binding `old` fails because its lender is unknown. |

For a local array of exclusive borrowed references, an exact index can come from a
literal or a local whose value the refinement analysis proves at that read. The
same-array swap `:=:` exchanges the proven lenders. Moving the array carries its
slot knowledge with it. A join keeps an identity only when every path proves it.

An unknown write or a mutable handoff removes the affected identities. Possible
lenders stay restricted by the array. A replacement that discards the displaced loan
can establish the new lender at a known index even after that loss of precision.
A frozen call preserves existing knowledge and cannot recover a lost identity.

This transfer requires a borrowed binding for the displaced reference. It gives
no permission to borrow `array[0]` directly, to split an array into independently
lendable parts, or to infer storage identity from a user-defined indexer.

## Growth and restoration

```mist
intrinsic public static borrow(source) Array<TValue, Length> FromSource<SourceSize:ZeroOrPositiveInt>(borrowed Array<TValue, SourceSize> source)
    where SourceSize <= Length;
```

The destination's `Length` and the source's `SourceSize` can differ. Both are
nonnegative. The call must prove the relation between them. The source and destination
have the same optional element contract. Growth preserves the occupied prefix, moves
its cleanup obligations and retained grants, and fills new capacity with absence.

The list checks the multiplication bound before doubling. At the upper limit it
uses the largest representable capacity and grows only if this increases the length.
Append still requires a valid empty slot. On a failed insertion the method remains
responsible for any owned input it took.

```mist
if (next >= 0 && this.backing.Length < next)
{
    this.backing = Array<T | void, next>.FromSource(this.backing);
}
```

An explicit forwarding chain has the same restoration requirement. Here
`next` is a `ZeroOrPositiveInt` and the backing array is owned.

```mist
borrowed var alias = this.backing;
if (alias.Length <= next)
{
    borrowed var grown = Array<Page | void, next>.FromSource(alias);
    this.backing = grown;
}
```

A forwarded lease keeps the exact original field as its destination. Restoration
ends the original restriction and invalidates the forwarded binding. A different
field, an unrelated replacement or an unreturned growth result fails the check.
The payloads' own loan bounds survive restoration. The old storage performs no
second cleanup of the transferred entries.
