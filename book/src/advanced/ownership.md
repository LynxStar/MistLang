# Ownership

An owned value has one owner. That owner can change the value, lend it for a
while, or give it away. Giving it away is called a **move**.

## Owned Types

Declare a class or struct `owned` to make each new value start with one owner.
`linear` and `affine` also make a type owned and add rules for
[cleanup](./drop-semantics.md). A subclass, newtype or alias of an owned type
keeps its ownership. An optional, union or tuple that holds an owned value
also needs one owner. For example, `Node?` has one owner when `Node` does.
One that holds a struct declared `owned` and not `readonly`, and no owned
value, can be lent but never needs one owner: `Gauge?`, `(Gauge, int)` and
`Gauge | Box` take `borrowed` and `frozen` when `Gauge` is such a struct,
even one of plain numbers. Without a keyword each is used as an ordinary type
is, so a parameter, a result, a field of an ordinary class and an element of
a `List` each hold their own value. `int?` takes no keyword, because nothing
can change through an `int`.

{{#tabs }}
{{#tab name="Mist" }}
```mist
{{#include ../../snippets/advanced/ownership/owned-binding.mist}}
```
{{#endtab }}
{{#tab name="Emitted C#" }}
```csharp
{{#include ../../snippets/advanced/ownership/owned-binding.cs}}
```
{{#endtab }}
{{#endtabs }}

An owner can call both reading and changing methods. Here `a` owns the
accumulator, adds to it twice, and prints its total.

{{#tabs }}
{{#tab name="Mist" }}
```mist
{{#include ../../snippets/advanced/ownership/owned-type-full-access.mist}}
```
{{#endtab }}
{{#tab name="Emitted C#" }}
```csharp
{{#include ../../snippets/advanced/ownership/owned-type-full-access.cs}}
```
{{#endtab }}
{{#endtabs }}

An owned type cannot extend an ordinary class. Its fields can hold other owned
values or data that cannot change. A `relevant` type is ordinary.

### Shared References

A binding to an ordinary object uses no ownership keyword. It is a **shared
reference**. Here `c1` and `c2` name the same counter, so both see the new value.

{{#tabs }}
{{#tab name="Mist" }}
```mist
{{#include ../../snippets/advanced/ownership/shared-references.mist}}
```
{{#endtab }}
{{#tab name="Emitted C#" }}
```csharp
{{#include ../../snippets/advanced/ownership/shared-references.cs}}
```
{{#endtab }}
{{#endtabs }}

Use `owned`, `borrowed`, `borrowed ref` and `frozen` with owned types.
For an ordinary type, `readonly ref` names a location you can read through
without changing its contents yourself.

Copyable values, such as numbers and strings, need no ownership keyword. A
copyable value cannot share changeable data or owe a `Drop()` call. Linear and
affine values always keep their cleanup rules.

## Passing Owned Values

A parameter of a changeable owned type says what the caller gives it. A
method that hands ownership back declares an `owned` return.

| Parameter | What the caller gives |
|---|---|
| `owned` | The value and the right to give it away. The caller's binding loses it. |
| `borrowed` | Exclusive access to change the object for the call. For a class, the caller gets the same instance back. |
| `borrowed ref` | Exclusive access to the caller's location. The caller gets whichever value is there when the call returns. |
| `frozen` | A view that stays unchanged for the whole loan. |
| `readonly ref` | A live view. The callee can read it, and the owner may still make some changes. |

A `borrowed` name denotes the lender's own struct, including when the
struct is linear or affine. A method that changes a field through that name
changes the lender's value. While the borrow lasts, use the borrowed name
to reach the struct. The lender remains responsible for ending the value.
A `frozen` or `readonly ref` name also denotes the lender's value and
allows only reads. A `borrowed` or `frozen` name of an optional, union or
tuple of such a struct is a lease of its lender too. A change made through a
`borrowed Gauge?` name, through a pattern variable bound from it or through
one of its elements reaches the lender, and so does one made through a
`borrowed Gauge | Meter` parameter that was lent a `Gauge`. A `readonly ref`
name of one stays what it is on an ordinary type, a readonly alias of a
storage location. Without a keyword, a local or parameter of these types
holds its own copy. In the example below, even the `owned` call leaves the
original vector available because the numbers in `Vec2` are copyable.

{{#tabs }}
{{#tab name="Mist" }}
```mist
{{#include ../../snippets/advanced/ownership/value-types.mist}}
```
{{#endtab }}
{{#tab name="Emitted C#" }}
```csharp
{{#include ../../snippets/advanced/ownership/value-types.cs}}
```
{{#endtab }}
{{#endtabs }}

You cannot put a changeable owned value in a shared reference. That includes an
interface, `unknown`, a function value or a type parameter without an
`owned`, `linear` or `affine` constraint. A static field cannot hold one.
A property, indexer, lambda parameter, local function result or operator result
has no place to declare ownership and cannot carry such a value.

Passing a changeable owned value to .NET gives it away. Pass a clone if you
want to keep the original. Linear values cannot be passed this way because
.NET does not perform Mist's cleanup. Use a Mist method to format an owned
value before printing it. Calling a .NET method on the value, including
`ToString()` through interpolation, is refused. A .NET return cannot hand
back an owned value unless Mist defines that return as fresh, as it does for
`ValueTask<T>`.

An async method cannot return an owned value in its `Task<T>`: awaiting the
same task twice would hand out the same value twice. A loan made to an async
method lasts until its task is awaited.

## Fields of an Owned Type

An owned type automatically owns its fields. Write a field's type without
an `owned` modifier. Use another owned type, a type that cannot change, or a
type parameter constrained `owned`, `linear` or `affine`. An ordinary
type cannot hold a changeable owned value. An array of changeable owned
elements is itself owned. Swap two occupied slots with `:=:` or use `=:`
to install a replacement and take responsibility for the displaced value.
An array of borrowed elements keeps the original lenders responsible for Drop.

{{#tabs }}
{{#tab name="Mist" }}
```mist
{{#include ../../snippets/advanced/ownership/field-type-restriction.mist}}
```
{{#endtab }}
{{#tab name="Emitted C#" }}
```csharp
{{#include ../../snippets/advanced/ownership/field-type-restriction.cs}}
```
{{#endtab }}
{{#endtabs }}

A constructor can give a field a new value or move a value in through an
`owned` parameter. Later assignments follow the same rule. Here
`s.Current` takes ownership first of the new node, then of `spare`.
`s.Count` receives a copy of the number.

{{#tabs }}
{{#tab name="Mist" }}
```mist
{{#include ../../snippets/advanced/ownership/field-provenance.mist}}
```
{{#endtab }}
{{#tab name="Emitted C#" }}
```csharp
{{#include ../../snippets/advanced/ownership/field-provenance.cs}}
```
{{#endtab }}
{{#endtabs }}

`Envelope` also takes ownership of an input. Its constructor moves the supplied
payload into the field. When you want to keep an owned input you can give the
field a clone instead.

{{#tabs }}
{{#tab name="Mist" }}
```mist
{{#include ../../snippets/advanced/ownership/cooperation-contract.mist}}
```
{{#endtab }}
{{#tab name="Emitted C#" }}
```csharp
{{#include ../../snippets/advanced/ownership/cooperation-contract.cs}}
```
{{#endtab }}
{{#endtabs }}

## Storing owned and borrowed values

The same container can hold a page it owns or a page it borrows. Mark the class
and the type parameter that supplies its discipline with `@discipline`. Write `T`
in the field and parameter. The clause `with @discipline(value)` tells callers
that the receiver can keep the argument with that qualification.

{{#tabs }}
{{#tab name="Mist" }}
```mist
{{#include ../../snippets/advanced/ownership/qualified-storage.mist}}
```
{{#endtab }}
{{#tab name="Emitted C#" }}
```csharp
{{#include ../../snippets/advanced/ownership/qualified-storage.cs}}
```
{{#endtab }}
{{#endtabs }}

The program prints `1`, then `drop 1`. The first cell holds a loan. Moving
the read inside the block after `loans.Add(page)` would be a compile-time error.
When that block ends, the owner can use the page again. The second call moves
the page into the owning cell. That cell drops the page once when it goes out
of scope. Neither cell needs a handwritten Drop.

| How you close the container | What you can still do after insertion |
|---|---|
| `owned Page` | Use the container. The original binding has moved. |
| `borrowed Page` | Wait for the holder to end before using the page. |
| `frozen Page` | Read the page and lend further freezes. |
| `readonly ref Page` | Read and mutate the original object in place. |
| A plain relevant `Ticket` | Use existing aliases. Each reference still owes its own Drop. |

### From a cell to a growable list

A list can use `private (T | void)[] backing` for spare capacity. The test
`this.backing[index] is void` proves a write will discard no tracked value.
A helper can require that observation with `where backing[index] is void`.
The caller must guard the call even if the count suggests that the slot is
empty. A second write needs a fresh proof.

To grow, prove the new length can hold the old contents and assign
`Array<T | void, next>.FromSource(this.backing)` back to `this.backing`.
The length can be computed at runtime. The list keeps its loans and its
obligations for occupied slots. New slots start empty.

An owning list can offer `public T? RemoveFirst() with borrowed where T : owned`.
The receiver is available again after the call. The caller takes responsibility
for a present result. A list of borrowed pages can rearrange or clear entries,
but cannot use this method to give away a page.

## Moving Out of a Field: The Exchange Operators

To take an owned value out of a field or a `borrowed ref` parameter, put
something back in the same operation.

- `a :=: b` swaps two writable locations of the same type.
- `a := b` takes the value from `b`, leaves its default behind, and
  gives the value to `a`. An optional's default is `void`. You can
  declare a new local on the left.
- `slot =: value` evaluates `value`, puts it in the slot, and yields
  the previous contents. It is an expression, so you can return the old
  value directly.

{{#tabs }}
{{#tab name="Mist" }}
```mist
{{#include ../../snippets/advanced/ownership/exchange-operators.mist}}
```
{{#endtab }}
{{#tab name="Emitted C#" }}
```csharp
{{#include ../../snippets/advanced/ownership/exchange-operators.cs}}
```
{{#endtab }}
{{#endtabs }}

`Push` takes the old head, leaving `void`, then puts a new head in its
place. `Pop` swaps the removed node's next link back into the head.
`Rotate` saves the old page while installing a new one. The program also
swaps two numbers.

Use variables, fields or array elements for the locations. A replace (`=:`)
also accepts a property whose `get` and `set` are both automatic. Other
properties and indexers are calls and cannot stand in for locations. For an owned value,
each location you take from must own its contents and be writable. Neither
side of a swap may be reached through the other. For a take, the destination
cannot be reached through the source.

If a take overwrites a value or nobody takes a replace result, that old value
ends there and follows its usual [drop rules](./drop-semantics.md).
Inside a type's own `Drop()`, the whole object is ending, so its fields can
be moved out directly. To await a task in an owned field, make the field
optional, take the task first, then await the local.

## Calling Methods on Owned Values

An owned object's method needs access to the object it runs on. A method
that reads can usually run through a `readonly ref` view. A method that
changes the object needs a borrow or the owner. In this example `Report`
can call `Summary()` through a frozen loan. The owner can also call
`Deposit()`.

{{#tabs }}
{{#tab name="Mist" }}
```mist
{{#include ../../snippets/advanced/ownership/this-tier-inference.mist}}
```
{{#endtab }}
{{#tab name="Emitted C#" }}
```csharp
{{#include ../../snippets/advanced/ownership/this-tier-inference.cs}}
```
{{#endtab }}
{{#endtabs }}

### Explicit `with` Annotation

Use `with` to say what access a method needs. `PeekId()` requires a
frozen view. `Retire()` uses `with owned` and takes the resource from the
caller, so the caller cannot use `res` afterwards.

{{#tabs }}
{{#tab name="Mist" }}
```mist
{{#include ../../snippets/advanced/ownership/with-annotation.mist}}
```
{{#endtab }}
{{#tab name="Emitted C#" }}
```csharp
{{#include ../../snippets/advanced/ownership/with-annotation.cs}}
```
{{#endtab }}
{{#endtabs }}

## The Tier of a Local

You usually leave out the ownership keyword on a local. A local of an owned
type can get ownership or a loan that fits its uses. A local of an ordinary
class type gets a shared reference.

{{#tabs }}
{{#tab name="Mist" }}
```mist
{{#include ../../snippets/advanced/ownership/ownership-inference.mist}}
```
{{#endtab }}
{{#tab name="Emitted C#" }}
```csharp
{{#include ../../snippets/advanced/ownership/ownership-inference.cs}}
```
{{#endtab }}
{{#endtabs }}

`counter` owns the new counter. `view` and `editor` hold loans until
their blocks end, so `counter` can be used again after each block. `last`
takes ownership because `counter` is finished. `first` and `second` both
refer to the same ordinary label, so both see the final text. Write a keyword
such as `owned` or `frozen` if you want to require ownership or a specific
kind of loan.

## Move Semantics

A move gives ownership to a new local, a field, a parameter or the caller of
an `owned` return. Here `h2` takes the handle from `h1`, then `Consume`
takes it from `h2`. The old name cannot be used after each move.

{{#tabs }}
{{#tab name="Mist" }}
```mist
{{#include ../../snippets/advanced/ownership/move-semantics.mist}}
```
{{#endtab }}
{{#tab name="Emitted C#" }}
```csharp
{{#include ../../snippets/advanced/ownership/move-semantics.cs}}
```
{{#endtab }}
{{#endtabs }}

You can move a value when no loan is outstanding. When control can reach a
line on a path where the value was moved, you cannot use the old name there
without giving it a new owned value first.

## Type Patterns on Owned Values

`x is T name` usually lends the value to `name` for the pattern's scope.
An owner lends it as `borrowed`. A loan passes on the access it has, up to
`borrowed`. While the value is borrowed, use the pattern name. To give
ownership away on a match, write `x is owned T name`.

{{#tabs }}
{{#tab name="Mist" }}
```mist
{{#include ../../snippets/advanced/ownership/type-patterns.mist}}
```
{{#endtab }}
{{#tab name="Emitted C#" }}
```csharp
{{#include ../../snippets/advanced/ownership/type-patterns.cs}}
```
{{#endtab }}
{{#endtabs }}

`Issue` returns a ticket or an error string. The first match lends the
ticket to `seen`, which changes the seat. The second match gives ownership to
`mine`, which can then give it to `Keep`. The failure path prints the error
string.

A moving pattern takes from a local, a parameter or a temporary. To move the
contents of a field, take it out first. A pattern on a temporary, such as a
call result, gets ownership because there is no other holder. A linear value
held by that name is released when the branch ends unless it has been
moved or dropped there. If a condition does not match a temporary, the
temporary is released when that conditional statement ends. To lend a member,
match the field itself. To split a tuple you own, deconstruct it and give
each element its own name.

## Clone

Call `Clone()` for a second value. An owned type returns an `owned` copy
that shares no changeable data with the original. An ordinary type returns
a fresh value without an ownership keyword. Here `Tag` is owned and
`Note` is ordinary.

{{#tabs }}
{{#tab name="Mist" }}
```mist
{{#include ../../snippets/advanced/ownership/iclonable.mist}}
```
{{#endtab }}
{{#tab name="Emitted C#" }}
```csharp
{{#include ../../snippets/advanced/ownership/iclonable.cs}}
```
{{#endtab }}
{{#endtabs }}

### Implicit Cloning from a Lease

`Keep` initializes an explicit `owned` local from a frozen loan, so it
gets a clone and the lender keeps its value. That also works when an
`owned` parameter or field takes a loan by name and the type implements
`IClonable<T>`. Call `Clone()` yourself when copying from a field or slot
borrow, returning a copy, or supplying a copy to an exchange.

### Auto-Derivation

Mist can supply `Clone()` when each field can safely be copied. Fields that
cannot change are safe to share. Owned fields are copied with their own
`Clone()`, and structs, tuples and unions are copied from their contents.
If an ordinary field points to a changeable object, write your own
`Clone()` to choose what to copy.

{{#tabs }}
{{#tab name="Mist" }}
```mist
{{#include ../../snippets/advanced/ownership/auto-derived-clone.mist}}
```
{{#endtab }}
{{#tab name="Emitted C#" }}
```csharp
{{#include ../../snippets/advanced/ownership/auto-derived-clone.cs}}
```
{{#endtab }}
{{#endtabs }}

The derived clone of `Heading` copies its `Style`, so changing the style in
one heading leaves the other alone.

#### Subclasses

A derived clone keeps the original object's class. A `Dog` held in an
`Animal` variable comes back as a `Dog` even though the result is typed as
`Animal`. Every subclass must qualify for this kind of copy. If you write
`Clone()` yourself, its body determines what comes back.

{{#tabs }}
{{#tab name="Mist" }}
```mist
{{#include ../../snippets/advanced/ownership/derived-subclass-clone.mist}}
```
{{#endtab }}
{{#tab name="Emitted C#" }}
```csharp
{{#include ../../snippets/advanced/ownership/derived-subclass-clone.cs}}
```
{{#endtab }}
{{#endtabs }}
