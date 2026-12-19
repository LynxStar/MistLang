# Reading the UserList example

The complete [list implementation](../../samples/QualifiedArrayStorage/UserList.mist)
and [call sites](../../samples/QualifiedArrayStorage/Program.mist) live in the same
Mist project. The [book example](../../book/snippets/advanced/ownership/qualified-storage.mist)
isolates projection in a one-cell container.

## One Add body

```mist
public bool Add(T value) with @discipline(value)
{
    if (this.count == this.backing.Length)
    {
        this.Grow();
    }

    var index = this.count;
    if (index >= 0 && index < this.backing.Length && this.backing[index] is void)
    {
        this.StoreAt(index, value);
        this.count = index + 1;
        return true;
    }

    return false;
}
```

The same closed qualification controls the parameter and the [store](array-contract.md#indexed-storage).
The list infers receiver access. Growth can replace the backing array while the list
keeps its existing loans. The guard proves the precondition at the call. Moving the
call above the guard is a compile-time error.

## Owning the page

```mist
owned var page = new Page(20);
owned var list = new UserList<owned Page>();
list.Add(page);
owned var first = list.RemoveFirst();
```

The call moves `page`. The list owns it until removal. The returned optional now
owns the page, and the list is usable again. Another removal from the empty list
returns `void`. An unused owning result incurs the normal cleanup.

## Retaining the page

```mist
owned var page = new Page(30);
{
    owned var list = new UserList<borrowed Page>();
    list.Add(page);
    list.Reverse();
}
Console.WriteLine(page.Id);
page.Drop();
```

Reading `page.Id` inside the block after Add would conflict with the loan.
`RemoveFirst` is unavailable because the stored qualification fails its `owned`
condition. Replacing or clearing the entry in place can end retention internally.
The caller still waits until the list ends. For `frozen Page` the caller can read
the page. For `readonly ref Page` the caller can mutate the page in place. All
three cases leave responsibility for Drop with the original owner.

## Moving a holder

```mist
owned var page = new Page(40);
{
    owned var outer = new UserList<owned UserList<borrowed Page>>();
    owned var inner = new UserList<borrowed Page>();
    inner.Add(page);
    outer.Add(inner);
    owned var removed = outer.RemoveFirst();
    outer.Drop();
}
Console.WriteLine(page.Id);
```

The outer list takes the inner list's lender bound. The removed value may still
contain the loan. Moving the read just after `outer.Drop()` inside the block fails.
Declaring the outer list before a shorter-lived page also fails at the owning capture.

## Crossing a method boundary

```mist
public static borrow(input) UserList<borrowed Page> Collect(borrowed Page input)
{
    owned var list = new UserList<borrowed Page>();
    list.Add(input);
    return list;
}
```

The result owns its backing array and carries the loan of `input`. Moving the
returned list preserves that loan. Returning a list that borrowed a method-local
page would let the list outlive the page, so the compiler rejects the return.

The same proof applies when the method lends the input to a local first.

```mist
public static borrow(first) Page Forward(borrowed Page first)
{
    borrowed var old = first;
    return old;
}

public static borrow(first) UserList<borrowed Page> ViaAlias(borrowed Page first)
{
    borrowed var old = first;
    owned var list = new UserList<borrowed Page>();
    list.Add(old);
    return list;
}
```

In both methods `old` borrows `first`. In `ViaAlias` the list then holds that loan.
The caller regains access when the returned loan or list ends. If `old` instead
borrows a second parameter, both returns fail the `borrow(first)` contract.
