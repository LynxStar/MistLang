# Ownership

Ownership in Mist is a way to guarantee that a value has exactly one owner. An owned value is the sole, unique reference to its entire object graph — no other binding aliases it, and no one can mutate it behind your back. The compiler tracks ownership at every point in your program and rejects code that would create a second owner or use a value after it has been given away.

The defining idea is that **ownership is a property of a type**. A type declared `owned` is an **owned type**: every value of it is owned from the moment it is created, and everything it holds is owned too or cannot change. Every other type is an **ordinary type**: its values are **shared references**, which any number of holders may reach, and it carries no ownership at all.

Three invariants hold the system together, and every rule in this chapter enforces one of them:

1. An owned object has exactly one owner, held in exactly one place.
2. An owned place accepts only an object proven to be owned.
3. No ownership level (`owned`, `borrowed`, `frozen`, `readonly ref`) is granted unless the source's state proves it.

Each proof is local. A caller proves it may grant the level it passes; the callee trusts the keyword and does only what that level allows. No rule looks into another function's body or walks an object graph.

The entire system is compile-time. Ownership annotations are erased in the emitted C# — there is no reference counting, no runtime state, and no hidden allocations. The only runtime artifact ownership ever introduces is the occasional `.Clone()` call inserted where an owned value is copied out of a loan, which we cover at the end of this chapter.

## Owned Types

A class or struct declared `owned`, `linear` or `affine` is an owned type (`linear` and `affine` imply `owned`, see [Drop Semantics](./drop-semantics.md)). So is a subclass of an owned type, with or without the modifier, a newtype or alias of one, and an optional, union or tuple that holds one: `Node?` is owned when `Node` is.

A value of an owned type is owned from its creation. You can say so with the `owned` specifier, or leave it to the compiler, which [infers](#the-tier-of-a-local) the same thing for a local initialized from a new value:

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

A value is owned when it comes from one of these sources:

- A constructor call (`new Foo(...)`) — a freshly allocated value that no one else holds.
- `default(T)`, or a bare `default` when the target type is known — a freshly built, fully independent value graph.
- A call to a function whose return type is declared `owned` — the callee handed you a fresh value.
- The result of `Clone()` (see [Clone](#clone)).
- A move from another owned binding — ownership transfers from the source to the destination (see [Move Semantics](#move-semantics)).
- The value an [exchange operator](#moving-out-of-a-field-the-exchange-operators) yields.

Every method of an owned type is available on an owned binding, readonly and mutable alike. What a lease of the value may call depends on the method's [this-tier](#this-tiers).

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

`linear` and `affine` types add a drop discipline on top of ownership. Linear and affine structs, including ref structs and constructed structs, move like their class counterparts: initialization or assignment to another local, an `owned` argument, a `with owned` receiver call, storage into a field, return, and `Drop()` consume the source binding, so later reads, writes, passes and member accesses are errors even though the backend physically copies the value. A `relevant` type is not owned: it is an ordinary type whose values are shared references.

### Ordinary Types Are Shared References

A value of an ordinary type is a shared reference. Assigning it to another local gives a second reference to the same object, and a change through one is visible through the other:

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

The compiler cannot know how many holders a shared reference has, so it assumes the worst case, and an ownership keyword on one would promise something it cannot prove. `owned`, `borrowed`, `borrowed ref` and `frozen` on a local, parameter, return or field of an ordinary type are refused:

```text
error MIST0554: Local 'c' is written 'owned', but its type 'Counter' is an ordinary type: only an owned type can be owned, borrowed or frozen. Remove 'owned', or declare the type 'owned'.
```

`readonly ref` stays available on an ordinary type as a readonly alias of a storage location, as [Ref Parameters](./ref-parameters.md) describes; there it grants no ownership. When you need one holder for an object of your own type, declare the type `owned`.

`int` and the other primitives are owned types that cannot change, and a `string` cannot change either, so a copy of one is a value of its own. Such a **copyable** value — a value of a type that cannot change, is not `linear` or `affine`, and has no `Drop()` — needs no tier and is never restricted by the rules below.

## A Changeable Owned Value Is Never a Shared Reference

An owned value cannot be handed to anything that would hold it as a shared reference, whether it comes from a local, a field or `this`. A local, parameter or field typed as an ordinary type — an interface or other abstract type, `unknown`, a `Func`, or a type parameter not constrained `owned`, `linear` or `affine` — is such a destination:

```text
error MIST0486: Cannot hand 'e', an owned value of type 'Engine', to 'unknown': there it would be a shared reference, and an owned value has exactly one holder.
```

The refusal changes nothing about the source, which stays owned. For the same reason, every parameter of a changeable owned type states its tier, and every result of one is `owned`:

```text
error MIST0555: Parameter 'e' of 'Look' has the owned value type 'Engine' but no tier. Write one of 'owned', 'borrowed', 'borrowed ref', 'frozen' or 'readonly ref'.
```

| Tier | What the callee gets | The caller afterwards |
|---|---|---|
| `owned` | the value itself: a move | the binding is dead |
| `borrowed` | the object, to read and change, for the call | gets the same object back |
| `borrowed ref` | the storage location: it may leave a different value there | holds whatever the callee left |
| `frozen` | the object, to read, guaranteed unchanged for the call | unchanged |
| `readonly ref` | a live readonly view | unchanged by the callee |

[Ref Parameters](./ref-parameters.md) covers `readonly ref`, `borrowed` and `borrowed ref`, and [Readonly Contexts](./readonly-contexts.md) covers `frozen`. An owned struct satisfies every tier. A `borrowed` one is passed as a copy, which is a clone, and a `linear` or `affine` one is lent as its location instead, since a copy would be a second holder. `Vec2` below holds only `int` fields, so every copy of it is a value of its own, and the caller's `v` is untouched by all four calls:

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

A member with no position for a tier cannot take or give a changeable owned value: a property, an indexer, a lambda's parameter, a local function's result, and an operator or cast parameter where the grammar takes no ownership specifier. A static field cannot hold one either, since a static is reachable from everywhere.

**The .NET boundary.** Mist can prove nothing about .NET code, which may keep any reference it is given. So passing an owned value to a parameter a .NET member declares is a move, whatever the parameter's type; to keep the original, pass a `Clone()`. Calling a .NET member on an owned value is refused, `ToString` and the call an interpolation hole makes included, because lending the receiver proves nothing to .NET; declare a Mist member that does the work instead:

```text
error MIST0596: Cannot call .NET member 'ToString' on 'f', an owned value of type 'Engine': .NET code may keep the object it runs on, and lending it proves nothing to .NET. Declare a Mist member on 'Engine' that does this instead.
```

A .NET member that returns a value of an owned type is refused too, since nothing proves the value unique, unless the type is an intrinsic whose contract the emitter supplies, such as `ValueTask<T>`.

**Async members.** A `Task<T>` may be awaited more than once, and each await hands out the same result, so an async member cannot return an owned value (`MIST0600`). A lease passed to an async member lasts until the task that call produces is awaited.

## Fields of an Owned Type

Every field of an owned type is owned, with or without the keyword, so the type owns its whole graph. That needs a rule for the field's type: every field of an owned type must be another owned type, a type whose values cannot change, or a type parameter constrained `owned`, `linear` or `affine`.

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

A field of any other type is refused at the field. The judgment reads the field type's own declaration, never the owner's use of it:

```text
error MIST0237: Field 'Look' of owned type 'Heading' has type 'Style', which is an ordinary type, neither owned nor unchangeable. Every field of an owned type must be an owned type, an unchangeable type, or a type parameter constrained 'owned', 'linear' or 'affine', so that the owned type owns its whole graph.
```

An array, `List<T>` and the other generic containers are ordinary types, so for now an owned type holds no array or list field, and a list holds no owned values. The `owned` modifier applies to classes and structs; applying it to an abstract type is an error. An owned type cannot name an ordinary base class, since inside the base's members `this` would be a shared reference.

### Field Assignment Provenance

Because every field of an owned type is owned, every value written into one must be proven owned. The rule is **provenance**, and it treats a field write exactly like an owned binding's initializer:

- A constructor call, an owned-returning call, a `Clone()` result, a move from an owned binding, or a `default` expression — accepted as owned.
- A copyable value, such as a primitive or a `string` — accepted directly.
- A lease of an owned value whose type implements `IClonable<T>` — accepted, with an implicit `.Clone()` inserted.
- Anything else is a compile error.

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

The same rule binds the type's own methods and constructors. Declaring a type `owned` is a promise that every field assignment inside it comes from an owned source, and the compiler checks the promise at each assignment: an `owned` parameter moves its value in, and a constructor call is fresh.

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

A static read is never an owned source, so a static's object can never be written into an owned graph, and a constructor cannot store a shared reference it was handed. The fix for a refused write is to take the value `owned`, clone it, or construct a fresh one.

### No Owned Values in Ordinary Types

An ordinary type holds no changeable owned value: such a field is refused with `MIST0531`. An ordinary object is itself a shared reference, so an owned field reached through it could be reached by every holder of its parent, and nothing could trust it to have one owner. An owned field is worth something only when its parent is always owned, and a type whose instances are always owned is exactly an owned type. Where a type needs owned fields, declare it `owned`.

```text
error MIST0531: Field 'Spare' of 'Garage' has owned value type 'Engine', but 'Garage' is not an owned type, and an ordinary type holds no owned value. Declare 'Garage' 'owned', or change the field's type.
```

## Moving Out of a Field: The Exchange Operators

A field is never left empty. Moving an owned value out of a field, or out of a `borrowed ref` parameter, with an ordinary read is refused:

```text
error MIST0584: Cannot move out of 'this.main': a field or a 'borrowed ref' parameter is never left empty. Take its value with ':=', replace it with '=:', or copy it with 'Clone()'.
```

A value leaves a field only through one of three **exchange operators**, each of which puts a value in as it takes one out:

- **Swap**, `a :=: b;`, exchanges the contents of two locations of the same type.
- **Take**, `a := b;`, moves `b`'s value into `a` and leaves `b`'s default behind, so `b`'s type must have a default. An optional always has one, `void`. `a` may be a new local: `owned Node? top := this.head;`.
- **Replace**, `slot =: value`, is an expression: it stores `value` in the slot and yields the slot's old value. It has the precedence of `=` and associates to the right, so `old = s =: v` is `old = (s =: v)`.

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

`Push` takes the old list out of `head`, leaving `void`, and builds the new node around it. `Pop` takes the top node out, then swaps its `Next` into `head`. `Rotate` replaces the current page with a new one and returns the old one, which the caller now owns. The program prints:

```text
popped 3, then 2
finished page 1, writing page 2
swapped: 20, 10
```

Each operand is a storage location named from the current scope: a local, a parameter, a field path or an array element. A property or an indexer is a call, not a location, so it is not an operand, and a location outside the current scope is reached only through a [`borrowed ref`](./ref-parameters.md#borrowed-ref-parameters) parameter. For an owned value, each location an operator takes from must be an owning slot that is live and writable, and the value put in must be proven owned. For an ordinary type no ownership rule applies, so `slots[0] :=: slots[1]` on an `int[]` simply swaps two elements.

A value an operator ends, whether the old value of a take's receiver or a replace result nobody uses, ends there as it would at the end of its scope: a [linear](./drop-semantics.md#linear-types) value is dropped at that point. After an operator writes a location, the compiler forgets what it knew about the location's contents, as it does after `=`.

Inside a type's own `Drop()`, the whole object is being consumed, so its fields may be moved out directly. Awaiting a task held in a field is a move out of that field, so a task field that is awaited is declared optional and taken first: `owned ValueTask<int>? pending := this.Pending;`.

## This-Tiers

A method of an owned type works on `this`, which is owned too, so each method states — or the compiler infers — the minimum ownership tier it needs on its receiver. That **this-tier** decides which bindings may call it.

The compiler infers the tier from the method's body:

- A method that **writes to** a field, or exchanges one, requires at least `borrowed` access.
- A method that **freezes** a field requires at least `frozen` access.
- A method that only **reads** fields requires `readonly ref` access, which every binding satisfies.

If a method calls a helper on `this`, the helper's tier requirement composes transitively: calling a `borrowed`-requiring helper makes the outer method also require `borrowed`. Passing `this` to a parameter composes the same way: a method that lends `this` to a `borrowed` parameter requires `borrowed` access, and one that lends it to a `frozen` parameter requires `frozen`. A method whose declared tier is lower than such a lend is refused at the lend, as a method declared `with frozen` cannot pass `this` where `borrowed` is needed. Inside a constructor `this` is owned, so a constructor may lend it at any tier.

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

At the call site, the compiler checks that the receiver's tier satisfies the method's requirement:

| Caller binding | Can call methods requiring |
|---|---|
| `owned` | Any tier (ReadonlyRef, Frozen, Borrowed, Owned) |
| `borrowed` | ReadonlyRef, Frozen, Borrowed |
| `frozen` | ReadonlyRef, Frozen |
| `readonly ref` | ReadonlyRef |

The frozen lease in `Report` can call `Summary()` but not `Deposit()`; the owned `acct` can call both. A method of an ordinary type has no this-tier: its `this` is a shared reference, like every other value of the type.

### Explicit `with` Annotation

Sometimes you want to declare a method's this-tier explicitly rather than relying on inference. Use the `with` clause:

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

The `with` annotation overrides inference. If you declare a tier that is *less* restrictive than what the body actually needs (e.g., `with frozen` but the body writes to a field), the compiler reports `MIST0232`. Over-constraining is always valid — you can declare `with owned` on a method that only reads, if you want to communicate that calling it consumes the receiver.

A method declared `with owned` consumes `this`: the caller's binding is moved into the method and becomes dead after the call, as `res` is after `Retire()`. This is analogous to passing the receiver as an `owned` parameter.

## The Tier of a Local

You rarely write a tier on a local. A local of an owned type declared with `var`, or with its type and no tier, gets one inferred from its uses, and it is always one of `owned`, `borrowed`, `frozen` or `readonly ref`. It is never a shared reference. A local of an ordinary type is always a shared reference, and nothing is inferred for it.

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

A local initialized from a new value, such as `counter`, is owned. A local initialized from another one takes the value only if that is consistent with every use of both: `last` is owned, and the move leaves `counter` dead, because `counter` is not used again. The compiler tries the tiers in the order `owned`, `borrowed`, `frozen`, `readonly ref` and takes the first that fits every use. `view` and `editor` cannot own the counter, since `counter` is used again after them, so each is a lease of it, and the first lease that fits is `borrowed`, since `counter` is not used while they live. Had `counter` been read while `view` lived, `borrowed` would not fit and the next tier would be tried. A lease lasts until the end of the block that declares it, so each sits in a block of its own, and `counter` is usable again after each block. `first` and `second` are shared references to one `Label`, so the change through `second` shows through `first`. The program prints:

```text
view=Counter(1)
after editor=Counter(2)
last=Counter(3)
first=final, second=final
```

The compiler infers every local of a function together, since `var y = x` constrains both. An explicit tier, such as `owned var x = ...`, overrides inference and is checked against every use. If no tier fits a local's uses, the compiler reports the first use that its source cannot grant:

```text
error MIST0569: No ownership tier fits local 'x': this use needs borrowed access, and no tier from owned to readonly ref that its value can grant gives it.
```

That local was initialized from a `frozen` parameter, which cannot lend `borrowed` access, and then changed. A `with` binding of an owned value is an owned local of its context.

## Move Semantics

Ownership can be transferred from one binding to another. This is a **move**: after the source gives ownership away, the source binding is dead and any further use of it is a compile error. This prevents two bindings from believing they each own the same value.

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

A move happens whenever an owned value flows to a new home:

- Assigning an owned binding to another owned binding (`owned var y = x;`, or `var y = x;` where `y` is [inferred](#the-tier-of-a-local) owned) moves ownership; `x` becomes dead.
- Passing an owned binding to a parameter declared `owned`, or to any parameter a .NET member declares, moves ownership into the callee.
- Returning an `owned` value transfers ownership to the binding at the call site.
- `x is owned T t` moves `x` into `t` when the pattern matches (see [Type Patterns](#type-patterns-on-owned-values)).

After a move, reading, writing, passing, or taking a reference to the moved binding is a **use-after-move** error:

```text
error MIST0227: Variable 'e' has been moved and cannot be accessed here.
```

Moves interact with control flow. If a binding is moved in one branch of a conditional but not another, it is treated as moved at the join point after the conditional. Moving a binding inside a loop body is an error unless the binding is reassigned a new owned value within the same iteration after the move.

A move is only permitted when the binding is **Live** — the sole owner with exclusive access. If the binding currently has an outstanding lend (it is lent as `borrowed`, `frozen`, or `readonly ref`), moving it is rejected until the lend returns. This is part of the broader ownership state machine that governs lending, which is covered in [Readonly Contexts](readonly-contexts.md). Moving out of a field is not a move of this kind at all: a field gives up its value only through an [exchange operator](#moving-out-of-a-field-the-exchange-operators).

In the emitted C#, a move is just an ordinary assignment. There is no nulling of the source and no runtime move tracking — the safety was all proven at compile time.

## Type Patterns on Owned Values

A type test on an owned value lends it by default, so the scrutinee stays usable after the test. `x is T name` binds `name` as a lease of `x` for the pattern's scope, at the tier through which `x` is reached, capped at `borrowed`: a test on an owned local lends it `borrowed`, one on a `frozen` parameter lends it `frozen`. To move the value instead, write `x is owned T name`: on a match, `x` is consumed in that branch and `name` owns the value.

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

`Issue` returns a union, `Ticket | string`, which is owned because a `Ticket` is. The first test lends the ticket to `seen`, which may change it, and `issued` still owns it afterwards. The second test moves the ticket into `mine`, which can then be passed to `Keep`'s `owned` parameter. The program prints:

```text
lent: seat 13
kept seat 13
refused: no such seat
```

`is owned` takes its value from an owned local, an owned parameter or a temporary. A field cannot be moved out of with a pattern, any more than with a read; take it with `:=` first. When the scrutinee is itself a temporary, such as a call result, the pattern variable owns the value whichever form you write, since nothing else holds it. A property, positional or `var` subpattern that would bind a changeable owned member, as in `x is Node { Next: var rest }`, is refused: lending a member apart from its parent is not supported. A tuple deconstruction such as `var (a, b) = pair;` consumes the whole tuple and is permitted. Switch expressions follow the same rules.

## Clone

`Clone()` is how you get a second, independent value. The standard-library abstract type `IClonable<T>` declares it, and an owned type's `Clone()` returns `owned T` — a fresh, fully unique copy. An ordinary type's `Clone()` returns `T`, with no tier, and the value must still be **fresh**: every `return` in its body must be a value the body creates, such as a construction, `default`, an array or collection literal, or another verified `Clone()` result.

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

A `Clone()` of an ordinary type that hands back an object something else holds is refused:

```text
error MIST0543: 'Clone' of 'Cache' must return a value it creates, and this one is not: field 'Shared' is storage other references reach. A fresh value is a construction, 'default', an array or collection literal, a verified 'Clone()' result, a call to a member whose every return is fresh, or a local holding only such values that nothing else was given.
```

A call to an owned type's `Clone()` names the concrete type or a type parameter constrained `owned`, `linear` or `affine`, and yields an owned value. An owned value never reaches code typed against `IClonable<T>` itself.

### Implicit Cloning from a Lease

Where a lease of an owned value — a `borrowed`, `frozen` or `readonly ref` binding — must move into an owned destination, such as an owned binding's initializer, a field assignment or an `owned` parameter, the compiler inserts the `.Clone()` call itself when the type implements `IClonable<T>`. That is what `Keep` does above: `owned Tag fresh = lent;` clones the frozen `lent`, and the lender keeps its value after the loan returns. If the type cannot be cloned, the move is refused.

Only a lease is cloned. A construction, an owned return, an owned local and a `Clone()` result are already owned, so they move in as they are and are never cloned a second time. A value of an ordinary type has no owned destination, so it is never cloned implicitly: call `Clone()` yourself, as `note.Clone()` does. Copying an owned struct into an owned place is a construction of a new value from the struct's fields.

### Auto-Derivation

You do not have to write `Clone()` for most types. The compiler **auto-derives** `IClonable<T>`, supplying the `Clone()`, for a class or struct that declares no `Clone()` of its own — but only where it can tell from the program alone that the copy needs no decision from you. That is the case when every instance field of the type, and of each of its base classes, is one of:

- a field whose type is **unchangeable**: a value type none of whose fields holds anything changeable, `string`, an enum, `void`, or a `readonly` type holding nothing changeable;
- a field of an **owned type** whose type implements `IClonable<T>`, by declaration, by conformance or by this same derivation — every field of an owned type is owned;
- a field whose type is a **struct or a tuple** each of whose fields meets the same test.

An optional or union field is judged constituent by constituent. The bootstrap value types (`Int32`, `Boolean`, `Float64`, and the rest) and `String` implement `IClonable<T>` as base cases. A generic type is judged with its type arguments substituted; a type parameter left unsubstituted qualifies only where its constraints make every argument qualify.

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

`Badge` is ordinary, so its derived `Clone()` returns a fresh `Badge`; `Heading` is owned, and its derived `Clone()` copies its `Style` too. The derived `Clone()` returns a **fully unique copy**: nothing changeable in the copy is reachable from the original. An object whose `Clone()` is declared rather than derived is copied by calling it, through an abstract type's conformance included.

**A field of an ordinary type that holds a changeable object prevents derivation.** Another holder may reach the same object, or the field may lead back to the object being cloned, and whether a copy should share or duplicate it is yours to decide. Make the field's type an owned type, which the holder must then be too, or implement `Clone()` yourself. Otherwise the type is not clonable, and calling `Clone()` on it is refused with `MIST0506`, naming the first field standing in the way and why. A generic instantiation that does not derive is refused the same way, and does not satisfy an `IClonable<T>` constraint.

#### Subclasses

A class that derives copies the value's **actual class**: a `Dog` held as an `Animal` comes back a `Dog`, typed `Animal` (or `owned Animal` for an owned type). Because of that, a class derives only when it and every subclass, direct or indirect, qualify; a subclass that does not withdraws the derivation from its bases, and the error names it. A subclass that derives has its own `Clone()` returning its own type.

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

A declared parameterless `Clone()` is always the one called, and it stops derivation: what it copies is your decision. A class whose base class declares `Clone()` does not derive either — its own would redeclare an inherited member — so a `Clone()` written on a base copies every value as the base's class. A `Drop()` method, or a `linear`, `affine` or `relevant` modifier, neither causes nor prevents derivation; implicit cloning still never replaces the move a substructural value makes by its own discipline.

In the emitted C#, `IClonable<T>` is an ordinary interface with a `Clone()` method, and the compiler emits an explicit `.Clone()` call at each site where implicit cloning occurs. A derived `Clone()` is not called for a value type holding nothing changeable, since its copy already is the clone. The generated `Clone()` is written only for types the program actually clones.

## Summary

- Ownership is a property of a **type**. A type declared `owned`, `linear` or `affine`, its subclasses, and the optionals, unions and tuples that hold one are owned types; every value of one is owned from its creation.
- Every other type is **ordinary**: its values are shared references, and `owned`, `borrowed`, `borrowed ref` and `frozen` do not apply to it.
- A changeable owned value is **never a shared reference**: it is passed with a tier, returned `owned`, moved into .NET, and never handed to an ordinary destination.
- Every field of an owned type is owned, and its type must be owned, unchangeable or a type parameter constrained `owned`, `linear` or `affine`. An ordinary type holds no owned value.
- **Field assignment provenance** requires an owned or cloned source for every write into an owned type's field.
- A value leaves a field only through the **exchange operators** `:=:`, `:=` and `=:`, so a field is never left empty.
- The **this-tier system** infers per-method access requirements on an owned type's receiver. Use `with {tier}` to annotate explicitly.
- A local of an owned type with no tier is **inferred** owned, borrowed, frozen or readonly ref, never a shared reference.
- **Moves** transfer ownership and leave the source dead; using a moved binding is a compile error.
- A **type pattern** lends its value unless it says `is owned`.
- **`Clone()`** of an owned type returns `owned T`, and of an ordinary type a fresh `T`. The compiler clones a lease implicitly where it must become owned, and auto-derives `Clone()` where every field is unchangeable, owned and clonable, or a struct or tuple of such fields.
- The whole system is compile-time only; the sole runtime artifact is an occasional `.Clone()` call.
