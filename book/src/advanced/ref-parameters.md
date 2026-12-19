# Ref Parameters

These parameter forms let a function read or change a caller's value.

| Specifier | What the function gets |
|---|---|
| `readonly ref` | A read-only view. |
| `borrowed` | An exclusive loan of an owned value. |
| `borrowed ref` | An exclusive loan of a location that holds an owned value. |
| `ref` | A writable alias of a location, for ordinary types and copyable values. |

## `readonly ref` Parameters

A `readonly ref` parameter gives the callee a live, read-only view. On an
owned value it is a loan for the call. On an ordinary type it is a
read-only alias of a location and follows the rules for ref returns below.

In the C# tab, `ReadSensor` takes a `ref readonly` parameter and the call
passes `s` with `in`. In Mist, write `ReadSensor(s)`.

{{#tabs }}
{{#tab name="Mist" }}
```mist
{{#include ../../snippets/advanced/ref-parameters/readonly-ref.mist}}
```
{{#endtab }}
{{#tab name="Emitted C#" }}
```csharp
{{#include ../../snippets/advanced/ref-parameters/readonly-ref.cs}}
```
{{#endtab }}
{{#endtabs }}

`ReadSensor` has a read-only view of the owned sensor. The owner can still
read it and update its reading while a view exists. It cannot move the
sensor, make a mutable borrow or replace an owned field until the view ends.

## `borrowed` Parameters

A `borrowed` parameter gives the function exclusive access for the call.
For a class the caller gets the same object back, with any changes the
function made. The parameter name cannot be reassigned. See
[Passing Owned Values](./ownership.md#passing-owned-values) for how
structs are passed.

{{#tabs }}
{{#tab name="Mist" }}
```mist
{{#include ../../snippets/advanced/ref-parameters/borrowed.mist}}
```
{{#endtab }}
{{#tab name="Emitted C#" }}
```csharp
{{#include ../../snippets/advanced/ref-parameters/borrowed.cs}}
```
{{#endtab }}
{{#endtabs }}

The function can lend the object again as `readonly ref`, `frozen` or
`borrowed`. To lend the caller's location, take a slot borrow instead.

## `borrowed ref` Parameters

The `borrowed ref` specifier is a **slot borrow**: it lends the caller's storage location rather than the object in it. The callee may change the value in place, as with `borrowed`, or leave a different value of the location's declared type there. The caller writes `ref` before the argument, as it does for a bare `ref`.

{{#tabs }}
{{#tab name="Mist" }}
```mist
{{#include ../../snippets/advanced/ref-parameters/slot-borrow.mist}}
```
{{#endtab }}
{{#tab name="Emitted C#" }}
```csharp
{{#include ../../snippets/advanced/ref-parameters/slot-borrow.cs}}
```
{{#endtab }}
{{#endtabs }}

`Touch` changes session 7's ID to 107. The caller still has that same
session. `Rotate` uses [`=:`](./ownership.md#moving-out-of-a-field-the-exchange-operators)
to put a new session in the caller's slot and take ownership of the old one.
Afterwards the slot holds session 108. `Desk.Renew` lends a field the same way.

You can lend an owned local, an owned parameter, a slot borrow or a writable
owned field you can change. A `borrowed`, `frozen` or `readonly ref` name
holds a loan, so its own slot cannot be lent. After a slot borrow returns,
use only what the slot's declared type guarantees. For example, test the
type again if you had narrowed it before the call.

Write `borrowed ref` in that order.

## `ref` Parameters

The `ref` specifier gives the function a writable alias of the caller's
location. Write `ref` before the argument. The C# tab uses `ref` on both the
parameter and the argument.

Use bare `ref` for ordinary types and copyable values such as `int`.
Use `borrowed ref` for a slot that holds a changeable owned value. A bare
`ref` parameter of that type is refused with `MIST0555`.

{{#tabs }}
{{#tab name="Mist" }}
```mist
{{#include ../../snippets/advanced/ref-parameters/ref-struct.mist}}
```
{{#endtab }}
{{#tab name="Emitted C#" }}
```csharp
{{#include ../../snippets/advanced/ref-parameters/ref-struct.cs}}
```
{{#endtab }}
{{#endtabs }}

With `ref`, the caller's storage location is directly aliased. Mutations through the reference are immediately visible to the caller — there is no copy. This is essential for value types like structs, where pass-by-value would create an independent copy that the callee's mutations wouldn't affect.

Because the reference aliases storage, what you pass with `ref` has to be storage: a variable, a field, an array or span element, or a result that is itself returned by `ref`. A computed value has nowhere to alias, so passing one — a call that returns a value, a property, an element of a `string` or a `List<T>` — is refused with `MIST0209`. The same holds for a `ref` local's initializer and for a `ref` return.

A `ref` return also has to outlive the call. A field of a class object, a static field, an array element, an element of a span the caller passed in, and a `ref` parameter all do, so returning a reference to them — directly or through a `ref` local bound to them — is fine. A local, a parameter passed by value, a field of a struct method's own `this`, and an element of `stackalloc` memory all end when the method returns, so returning a reference to one, or to a `ref` local bound to one, is refused with `MIST0268`. A `ref` or `readonly ref` return that would alias a location holding a changeable owned value is refused too, as a bare `ref` parameter is. A `ref` local always names its storage where it is declared: one without an initializer is refused with `MIST0374`. A field cannot hold a reference at all, so `ref` on a field is refused with `MIST0047`. An operator is applied without an argument list, so nothing could write the `ref` its argument would need: `ref` on an operator or cast-operator parameter is refused with `MIST0041`, as `ref` on an operator's result is with `MIST0040`. An operator takes its operands by value, so `readonly ref` on such a parameter is refused too, with `MIST0042`.

A `ref` or `readonly ref` return cannot give an alias of an owned
object's field, even a copyable field. A bare `ref` local cannot alias it
either. A `readonly ref` local can view a copyable field until the local's
scope ends. The object cannot move or end while the view exists.

You can pass a copyable field of an owned object by `ref` or
`readonly ref` for the length of a call. If the member returns `ref` or
`readonly ref`, Mist refuses the call with `MIST0615`. The same rule
applies if you call that member on the field itself. The returned
reference could outlive the loan of the field.

Class methods, static struct methods and extension methods can declare a
`readonly ref` return (equivalently, `ref readonly`). The caller receives
a read-only alias to the returned storage location. Binding it to a
writable `ref` local is refused with `MIST0208`. Mist can also use
[`readonly ref` results from .NET](./dotnet-interop.md#clr-ref-readonly-returns).

> A struct instance method that combines `readonly` and `ref` is refused
> with `MIST0009` because `readonly` can also describe the receiver.

## `ref` with Reference Types

When `ref` is applied to a reference type parameter, the callee can reassign the caller's variable to point to a different object entirely. Without `ref`, the callee could mutate the object's fields but could not change which object the caller's variable refers to.

{{#tabs }}
{{#tab name="Mist" }}
```mist
{{#include ../../snippets/advanced/ref-parameters/ref-class.mist}}
```
{{#endtab }}
{{#tab name="Emitted C#" }}
```csharp
{{#include ../../snippets/advanced/ref-parameters/ref-class.cs}}
```
{{#endtab }}
{{#endtabs }}

`Container` is an ordinary type, so `box` is a shared reference and a bare `ref` suits it. For an owned type, `borrowed ref` gives the callee the same power over the caller's location, and keeps the one-owner guarantee.

## Choosing Between the Four

- Use **`readonly ref`** when a function needs to observe a value without modifying it, and you want the compiler to enforce that guarantee. The caller retains access during the call.
- Use **`borrowed`** when a function needs exclusive mutable access to an owned value. For a class, the caller gets the same object back.
- Use **`borrowed ref`** when a function given an owned value may need to leave a different one in the caller's location, for example to replace it and keep the old one.
- Use **`ref`** to change an ordinary or copyable value in the caller's location.
