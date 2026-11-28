# Ref Parameters

Mist provides four ways to pass a parameter by reference, each with different guarantees about what the callee can do with the value. They range from a full mutable reference to a storage location (`ref`) to ownership-aware specifiers that enforce borrowing rules at compile time (`readonly ref`, `borrowed` and `borrowed ref`).

| Specifier | Callee can read | Callee can mutate | Callee can leave a different value | Caller blocked during call | Applies to | Emitted to C# |
|-----------|:-:|:-:|:-:|:-:|---|----------------|
| `readonly ref` | ✓ | ✗ | ✗ | No | any type | C# `ref readonly` |
| `borrowed` | ✓ | ✓ | ✗ | Yes — no access until return | [owned types](./ownership.md#owned-types) | erased (compile-time only) |
| `borrowed ref` | ✓ | ✓ | ✓ | Yes — no access until return | owned types | C# `ref` |
| `ref` | ✓ | ✓ | ✓ | No | ordinary types | C# `ref` |

`borrowed` and `borrowed ref` are ownership tiers, so they apply only to a value of an owned type; written on an ordinary type, they are refused with `MIST0554`. A bare `ref` is the reverse: it gives the callee an alias of the caller's location with no ownership, so it is refused for a changeable owned value, which must have exactly one holder. `readonly ref` serves both: on an owned type it is the weakest lease, and on an ordinary type it is a readonly alias of a storage location that grants no ownership.

## `readonly ref` Parameters

The `readonly ref` specifier declares that the callee receives a live, read-only view of the caller's variable. The callee can read the value and call readonly methods on it, but cannot mutate it. The view is non-storable — it cannot be assigned to a field or returned from the function.

The read-only rules are enforced at compile time. The parameter emits as a C# `ref readonly` parameter, and the caller writes no annotation: the compiler passes the argument with `in`, as the emitted tab shows.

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

`Sensor` is an owned type, so the `readonly ref` parameter is a lease of the caller's owned value. While the lease is active, the owner enters the *LentReadonly* state. In this state the owner can still read and write its own variable, but cannot move it or lend it as `borrowed` until the lease ends. After the call returns, the owner regains full access.

## `borrowed` Parameters

The `borrowed` specifier lends the caller's object to the callee, with exclusive mutable access for the duration of the call. While the borrow is active, the caller cannot read, write, or lend the variable — only one mutable borrow is permitted at a time. This prevents data races and aliasing bugs at compile time.

A `borrowed` parameter is an **object borrow**: the caller gets the same object back. The callee may change the object, and a field of it may now hold a new value, but the caller's variable still refers to the instance it lent. Assigning the parameter itself rebinds only the parameter. Like `readonly ref`, `borrowed` is erased in the emitted C#: the class is passed as an ordinary reference, and the enforcement is purely compile-time. A `borrowed` owned struct is passed as a copy, which is a clone, while a `linear` or `affine` struct is lent as its location and never copied.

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

A `borrowed` recipient can re-lend the value to other functions — as `readonly ref`, `frozen`, or even `borrowed` again — but only one outstanding mutable borrow exists at any point in the call chain. It cannot lend it as `borrowed ref`: its own location holds a lease, not ownership.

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

`Touch` takes an object borrow, so `session` still holds session 7 afterwards, changed to 107. `Rotate` takes a slot borrow: it uses the replace operator `=:` (see [Moving Out of a Field](./ownership.md#moving-out-of-a-field-the-exchange-operators)) to put a new session in the caller's location and keep the old one, which it then owns. The caller's `session` holds session 108 afterwards. `Desk.Renew` lends the slot of its own field the same way. The program prints:

```text
same object, changed: 107
retired session 107
a different object now: 108
retired session 1
desk holds session 2
```

This is safe because the owner's reference is suspended for the call: when the call returns, each object still has exactly one owner. After the call the caller keeps only what the location's declared type guarantees, and forgets every other fact it held about it, such as a narrowed type, as it would after `=`.

Only an **owning slot** can be lent this way: an owned local or parameter, a `borrowed ref` parameter, or a field reached through `this` or through an owned, `borrowed` or `borrowed ref` binding. The location of a `borrowed`, `frozen` or `readonly ref` binding holds a lease, and exchanging its contents would hand the callee an object the caller still holds:

```text
error MIST0576: Cannot lend the slot of 's': the location of a 'borrowed' binding holds a lease, so only its fields can be lent. Only an owning slot can: an owned local or parameter, a 'borrowed ref' parameter, or a field reached through 'this' or an owned, 'borrowed' or 'borrowed ref' binding.
```

A `borrowed ref` parameter may be passed on as `borrowed ref`, `borrowed`, `frozen` or `readonly ref`. The specifier is written `borrowed ref`, in the order of `readonly ref`; the order `ref borrowed` is refused with `MIST0511`, which names `borrowed ref`.

## `ref` Parameters

The `ref` specifier creates a true mutable reference to a storage location, mirroring C#'s `ref` parameter semantics. Unlike `readonly ref` and `borrowed`, `ref` is not erased — it emits directly as a C# `ref` parameter. The caller must explicitly pass the argument with the `ref` keyword.

Use `ref` when you need to mutate a value type in place (since value types are copied on assignment) or when you need to reassign the caller's variable to a different object entirely. A bare `ref` carries no ownership, so it is for ordinary types: for a value of an owned type, write `borrowed ref`. A bare `ref` parameter of a changeable owned type is refused with `MIST0555`, which names the tiers to write instead.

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
- Use **`borrowed`** when a function needs exclusive mutable access to an owned value and you want the compiler to prevent the caller from accessing it concurrently. The caller gets the same object back.
- Use **`borrowed ref`** when a function given an owned value may need to leave a different one in the caller's location, for example to replace it and keep the old one.
- Use **`ref`** for an ordinary type when you need true pass-by-reference semantics at runtime — mutating value types in place, reassigning the caller's variable, or working with ref returns and ref locals.

The ownership specifiers (`readonly ref`, `borrowed` and `borrowed ref`) are part of Mist's compile-time safety system and have zero runtime cost. The `ref` specifier maps directly to C#'s `ref` and carries the same runtime semantics.
