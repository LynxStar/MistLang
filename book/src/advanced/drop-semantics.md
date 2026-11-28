# Drop Semantics

Mist provides deterministic cleanup through a unified `Drop()` method. Unlike languages that rely on garbage collection for finalization or separate patterns like `IDisposable`, Mist ties cleanup directly to a type's substructural discipline — the type declaration itself determines when and how often `Drop()` fires.

The three substructural modifiers are:

| Modifier | Drop called... | Owned? | Can alias? | Can forget? |
|---|---|---|---|---|
| `linear` | Exactly once at scope exit | Yes | No | No |
| `relevant` | At least once at scope exit (idempotent) | No | Yes | No |
| `affine` | At most once, only in `with` blocks | Yes | No | Yes (outside `with`) |

Types without a substructural modifier can still declare `Drop()` — it only fires inside `with` blocks (zero or more times).

Linear and affine structs, including ref structs and constructed structs, follow the same single-holder moves as classes: initializing or assigning another local, passing an `owned` argument, calling a `with owned` receiver, storing into a field, returning, or calling `Drop()` consumes the source binding and makes later reads, writes, passes and member accesses errors; affine automatic drops remain confined to `with` blocks. Neither a linear nor an affine value can be an array element: an array has no discipline of its own and cannot promise its elements their drops.

## Linear Types

A `linear` type guarantees exactly-once cleanup. The compiler inserts a `Drop()` call at scope exit for every linear local that hasn't been moved or returned. This makes resource leaks structurally impossible.

{{#tabs }}
{{#tab name="Mist" }}
```mist
{{#include ../../snippets/advanced/drop-semantics/linear-auto-drop.mist}}
```
{{#endtab }}
{{#tab name="Emitted C#" }}
```csharp
{{#include ../../snippets/advanced/drop-semantics/linear-auto-drop.cs}}
```
{{#endtab }}
{{#endtabs }}

Linear types imply `owned` — a linear type is an [owned type](./ownership.md#owned-types), with single-holder move semantics. You cannot alias a linear value; assigning it to another variable is a move. Like every owned value, a linear value is passed with a tier the parameter states (`owned` to hand it over, or a lease such as `borrowed` to lend it), and a member returning one returns `owned`.

### Drop Elision

The compiler is smart about when to insert `Drop()`. If a linear value is moved to an `owned` parameter, into another local, or returned from the function, the caller's `Drop()` is elided — the new owner takes responsibility.

{{#tabs }}
{{#tab name="Mist" }}
```mist
{{#include ../../snippets/advanced/drop-semantics/drop-elision.mist}}
```
{{#endtab }}
{{#tab name="Emitted C#" }}
```csharp
{{#include ../../snippets/advanced/drop-semantics/drop-elision.cs}}
```
{{#endtab }}
{{#endtabs }}

When multiple linear variables exist in the same scope, they are dropped in reverse declaration order (last declared, first dropped). The emitted C# uses nested `try/finally` blocks to ensure drops fire even on exception.

### Cleanup Follows the Path Taken

Whether a local still owns its value depends on the path the program took. A `Drop()` on one branch of an `if`, a `return` on one branch, or a hand-off inside a loop leaves the other paths still owing the release, and each value is released exactly once on whichever path actually runs. A local whose value was consumed can be given a fresh one, and that new value is owed a release of its own.

{{#tabs }}
{{#tab name="Mist" }}
```mist
{{#include ../../snippets/advanced/drop-semantics/path-sensitive-drop.mist}}
```
{{#endtab }}
{{#tab name="Emitted C#" }}
```csharp
{{#include ../../snippets/advanced/drop-semantics/path-sensitive-drop.cs}}
```
{{#endtab }}
{{#endtabs }}

The program prints:

```text
Lease(1) released
Lease(1) released
Lease(2) released
Kept Lease(3)
Lease(5) released
Lease(6) released
Lease(3) released
Lease(4) released
```

When ownership is the same on every path, the emitted C# releases the local unconditionally in its `finally`, or not at all when the value is always handed on before anything can fail. When it differs between paths, a flag beside the local records whether it still owns its value: the flag is cleared at the exact point the value is handed on, set again once a fresh value has been assigned, and read by the `finally` before releasing. Because the release sits in a `finally`, an exception thrown while the value is owned still releases it. An exception from the initializer of a new value releases nothing, because no new value exists yet. A value passed as an argument belongs to the callee once the call starts, so a throw from inside the callee is the callee's to clean up. A throw from a later argument, or a call that never starts because its receiver is absent, leaves the value with the caller, which still releases it.

### Parameters, Fields and Scopes

Linear and affine method context bindings provide non-owning access: neither the binding nor its aliases may consume or return the installed instance, and reinstalling such access acquires no cleanup. A second owning installation of the same installed value is refused; use an explicit lease for a nested context. A callee taking an installed value must explicitly accept a `borrowed`, `frozen` or `readonly ref` loan.

The same rule covers every other holder of a linear value. A parameter the caller handed over is released at the end of the function on the paths that did not drop, return or pass it on. A manual `Drop()` releases each droppable field its body did not drop or hand on, after the body and in declaration order, on exactly the paths where the field is still held. A `with` given a linear or affine local takes responsibility for the exact value it installed: it releases that value as the block ends, after the context is popped, and the local's own name does not release it again. Reinitializing the local inside the block gives it a fresh value with its own release, which the `with` leaves alone. While the value is installed it may be read and lent but not consumed — a `Drop()`, a move to an owned destination, an owned return of it, or the same through an alias of it, is refused where it is written. A `with` that declares its binding owns the value it binds the same way. A `for` initializer is released once the loop is left, by its condition, a `break` or a `return`. A pattern binding `x is T t` lends the value it matched, so `x` keeps its release; `x is owned T t` moves the value into `t`, which then owes the release on that branch. A tuple literal that is deconstructed hands each element to its target as a declaration would.

{{#tabs }}
{{#tab name="Mist" }}
```mist
{{#include ../../snippets/advanced/drop-semantics/path-sensitive-holders.mist}}
```
{{#endtab }}
{{#tab name="Emitted C#" }}
```csharp
{{#include ../../snippets/advanced/drop-semantics/path-sensitive-holders.cs}}
```
{{#endtab }}
{{#endtabs }}

The program prints:

```text
Lease(3) released
Lease(4) released
inside the with
Lease(5) released
loop body
Lease(6) released
Lease(1) released
Lease(2) released
```

Each of these releases sits in a `finally`, so it also runs when an exception leaves the function, the `with` or the loop.

### Drop with a Return Value

`Drop()` can return a value. This lets a container die while yielding something to the caller — the box is consumed, but its contents escape.

{{#tabs }}
{{#tab name="Mist" }}
```mist
{{#include ../../snippets/advanced/drop-semantics/drop-return-value.mist}}
```
{{#endtab }}
{{#tab name="Emitted C#" }}
```csharp
{{#include ../../snippets/advanced/drop-semantics/drop-return-value.cs}}
```
{{#endtab }}
{{#endtabs }}

After calling `Drop()`, the variable is consumed — any subsequent access is a compile-time error. When the compiler auto-inserts `Drop()` at scope exit, non-void return values are discarded.

## Relevant Types

A relevant local keeps its lexical exit drop even after an explicit drop inside a `with` and the context's own exit drop.

A `relevant` type guarantees at-least-once cleanup. Unlike linear types, relevant values are aliasable — you can have multiple references to the same object. `Drop()` fires at scope exit for every reference, so the implementation must be idempotent.

{{#tabs }}
{{#tab name="Mist" }}
```mist
{{#include ../../snippets/advanced/drop-semantics/relevant-type.mist}}
```
{{#endtab }}
{{#tab name="Emitted C#" }}
```csharp
{{#include ../../snippets/advanced/drop-semantics/relevant-type.cs}}
```
{{#endtab }}
{{#endtabs }}

`Task<T>` in the standard library is a relevant type — its `Drop()` performs `await`, ensuring tasks are always awaited. Since `Task<T>` is aliasable (you can pass it to multiple functions), the `await` is idempotent — awaiting a completed task is a no-op.

## Affine Types

An `affine` type allows at-most-once cleanup. `Drop()` only fires inside `with` blocks — outside a `with`, you can let an affine value fall out of scope without cleanup. This is useful for one-shot tokens where cleanup is optional.

{{#tabs }}
{{#tab name="Mist" }}
```mist
{{#include ../../snippets/advanced/drop-semantics/affine-with-block.mist}}
```
{{#endtab }}
{{#tab name="Emitted C#" }}
```csharp
{{#include ../../snippets/advanced/drop-semantics/affine-with-block.cs}}
```
{{#endtab }}
{{#endtabs }}

Affine types imply `owned` — like linear types, they have single-holder move semantics and cannot be aliased.

## Synthetic Drop

When a type contains fields with `Drop()` methods but doesn't define its own, the compiler synthesizes one. The synthetic `Drop()` calls each droppable field's `Drop()` in declaration order.

{{#tabs }}
{{#tab name="Mist" }}
```mist
{{#include ../../snippets/advanced/drop-semantics/synthetic-drop.mist}}
```
{{#endtab }}
{{#tab name="Emitted C#" }}
```csharp
{{#include ../../snippets/advanced/drop-semantics/synthetic-drop.cs}}
```
{{#endtab }}
{{#endtabs }}

This inference cascades transitively — if type A contains type B which contains type C (which has `Drop()`), then both B and A get synthetic `Drop()` methods. If you provide a manual `Drop()`, the compiler releases every droppable field your body did not drop or hand on, after the body and in declaration order, on the paths where the field is still held (see [Parameters, Fields and Scopes](#parameters-fields-and-scopes)).

## Interaction with Ownership

Drop semantics build on the existing ownership system:

- **Lending** (`readonly ref`, `frozen`, `borrowed`) does not transfer drop responsibility. The owner still drops at scope exit, and the lease itself is never dropped — not by a function that receives it as a `frozen` or `borrowed` parameter, nor by a `with` it is given to. A fresh value passed straight to such a parameter stays with the caller, which releases it once that statement is done.
- **Storing into a field** transfers drop responsibility to the value that holds the field. The value leaves that field again only through an exchange operator (`:=` or `=:`, see [Moving Out of a Field](./ownership.md#moving-out-of-a-field-the-exchange-operators)) or the holder's own `Drop()`, so a field is never left empty. A value an exchange or an assignment replaces is released at that point, as it would be at the end of its scope.
- **Moving** (passing to an `owned` parameter) transfers drop responsibility to the callee. Passing it to a .NET parameter is a move too.
- **Moving into another local** (`var b = a;` or `b = a;`) transfers drop responsibility to the destination.
- **Returning** transfers drop responsibility to the caller.

An optional or a union holding a linear or affine value is treated as the value it holds: `Connection?` and `Connection | string` are released as the member they hold would be: exactly once at the end of its scope for a linear member, and only at the end of a `with` block for an affine one. Nothing is released when they hold `void` or a `string`. Moving the union, or moving its payload out with `u is owned Connection c`, moves the obligation with it.

Linear and affine types are always owned — the substructural modifier implies `owned`. You don't need to write `owned linear class` — just `linear class`. A `relevant` type is not owned: it is an ordinary type whose values are shared references.

## IDisposable Interop

.NET has its own cleanup pattern — `System.IDisposable` with a `Dispose()` method. Mist bridges this automatically: CLR types that implement `IDisposable` are recognized as droppable and work in `with` blocks without any wrapper code.

### Automatic Recognition

When the compiler projects a CLR type from a .NET assembly, it checks whether the type implements `System.IDisposable` (directly or transitively through an interface chain). If it does, the type is marked as droppable — you can use it in `with` blocks just like a Mist type with `Drop()`.

{{#tabs }}
{{#tab name="Mist" }}
```mist
{{#include ../../snippets/advanced/drop-semantics/idisposable-with-block.mist}}
```
{{#endtab }}
{{#tab name="Emitted C#" }}
```csharp
{{#include ../../snippets/advanced/drop-semantics/idisposable-with-block.cs}}
```
{{#endtab }}
{{#endtabs }}

The emitter generates `.Dispose()` — not `.Drop()` — in the `finally` block. This means .NET resource cleanup happens through the standard IDisposable path, exactly as C#'s `using` statement would.

### Explicit Drop Takes Precedence

If a type has both an explicit `Drop()` method and implements `IDisposable`, the explicit `Drop()` wins. The emitter emits `.Drop()` in this case, not `.Dispose()`. This gives you full control when wrapping CLR types with custom cleanup logic.

{{#tabs }}
{{#tab name="Mist" }}
```mist
{{#include ../../snippets/advanced/drop-semantics/idisposable-explicit-drop.mist}}
```
{{#endtab }}
{{#tab name="Emitted C#" }}
```csharp
{{#include ../../snippets/advanced/drop-semantics/idisposable-explicit-drop.cs}}
```
{{#endtab }}
{{#endtabs }}

### Mist Types Are Not Auto-Droppable

This automatic recognition applies only to CLR types imported from .NET assemblies. Mist types that implement `IDisposable` are **not** automatically droppable — you must declare an explicit `Drop()` method to make them usable in `with` blocks.

This is intentional. Mist's drop semantics are more expressive than IDisposable (supporting return values, chaining, and substructural disciplines). Automatically conflating `Dispose()` with `Drop()` for Mist types would bypass these design choices. If you want a Mist type to be droppable, declare `Drop()` explicitly — call `Dispose()` from within it if you need both patterns.

## Discipline Summary

| Feature | Linear | Relevant | Affine | No discipline |
|---|---|---|---|---|
| Auto-drop at scope exit | Yes (exactly once) | Yes (every reference) | No | No |
| Drop in `with` blocks | Yes | Yes | Yes (only mechanism) | Yes |
| Can be forgotten | No | No | Yes (outside `with`) | Yes |
| Can alias | No | Yes | No | Yes |
| Implies `owned` | Yes | No | Yes | No |
| Drop must be idempotent | No | Yes | No | N/A |
