# Drop Semantics

Mist provides deterministic cleanup through a unified `Drop()` method. Unlike languages that rely on garbage collection for finalization or separate patterns like `IDisposable`, Mist ties cleanup directly to a type's substructural discipline — the type declaration itself determines when and how often `Drop()` fires.

The three substructural modifiers are:

| Modifier | Cleanup guarantee | Owned? | Can use shared references? | Can forget? |
|---|---|---|---|---|
| `linear` | Exactly once, by an explicit call or when its owner ends | Yes | No | No |
| `relevant` | At least once. Each local calls `Drop()` at scope exit | No | Yes | No |
| `affine` | At most once. Call `Drop()` explicitly or use `with` for automatic cleanup | Yes | No | Yes (outside `with`) |

Types without a substructural modifier can still declare `Drop()`.
Automatic cleanup for these types runs at the end of a `with` block.

Linear and affine structs move just as classes do. Passing one to an
`owned` parameter, moving it to a new local or calling its `Drop()` uses up
the source. An array of linear values owns each element and drops each one
still in storage when the array ends. Exchanging an element for a replacement
transfers responsibility for the displaced value to its receiver.

## Linear Types

A `linear` type guarantees exactly-once cleanup. If a linear local still
owns its value when the scope exits, Mist calls `Drop()`.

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

A linear type is an [owned type](./ownership.md#owned-types). It has one
owner. You can lend it with a parameter such as `borrowed`, or give it
away to an `owned` parameter. A function that returns it writes `owned`
on the result.

### Drop Elision

When you give a linear value to another owner, that owner takes over its
cleanup. In this example `Send` takes the connection, while `Upgrade`
takes one and passes it back to the caller.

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

Cleanup also runs when an exception leaves the scope. A value passed to
a function belongs to that function once the call starts. If preparing a
later argument throws before the call starts, the caller still owns the
value and releases it.

### Parameters, Fields and Scopes

A linear value passed to an `owned` parameter is released when the function
exits, unless it has already been dropped or moved. A type's own `Drop()` releases the
droppable fields it still holds, in declaration order. A `with` block
holds the value it installs until the block ends. While installed, the
value can be read or lent, and cannot be dropped, moved or replaced.
See [Structured Context](./structured-context.md#method-with-clause).

A `for` initializer is released when its loop ends, including on a
`break` or `return`. A pattern `x is T t` lends the matched value, and
`x` keeps its cleanup. A pattern `x is owned T t` moves it to `t`, which
takes over cleanup on that branch.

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

After calling `Drop()`, the variable is consumed — any subsequent access is a compile-time error. When the compiler auto-inserts `Drop()` at scope exit, a returned value that owes a cleanup of its own is dropped in turn, however many such values follow each other. Any other returned value is discarded.

## Relevant Types

A `relevant` type guarantees at-least-once cleanup. Multiple shared
references can reach the same relevant object. Each relevant local calls
`Drop()` at scope exit. An explicit call or cleanup from a `with` scope
can call it again, so repeated calls must be safe.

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

An `affine` type allows at-most-once cleanup. Calling `Drop()` uses up
the value. A `with` block calls it automatically at exit. A local outside
`with` can fall out of scope without cleanup.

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

An affine type is owned. Its value can have loans and always has just one owner.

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

This inference cascades transitively — if type A contains type B which contains type C (which has `Drop()`), then both B and A get synthetic `Drop()` methods. If you provide a manual `Drop()`, the compiler releases every droppable field your body did not drop or return, after the body and in declaration order, on the paths where the field is still held (see [Parameters, Fields and Scopes](#parameters-fields-and-scopes)).

## Interaction with Ownership

Drop semantics build on the existing ownership system:

- **Lending** (`readonly ref`, `frozen`, `borrowed`) leaves cleanup with the owner. A loan adds no cleanup of its own, even under `with`. A new value lent directly to a call stays with the caller and follows its usual cleanup rules when the expression ends.
- **Storing into a field** transfers drop responsibility to the value that holds the field. The value leaves that field again only through an exchange operator (`:=:`, `:=` or `=:`, see [Moving Out of a Field](./ownership.md#moving-out-of-a-field-the-exchange-operators)) or the holder's own `Drop()`, so a field is never left empty. Passing a plain read of a relevant field or automatic property to a method leaves its cleanup with the holder, so write `Take(this.kept =: void)` to hand it over. A value that a replace (`=:`) displaces, and that nobody takes, is released at the end of its statement. Overwriting a live linear or relevant value with `=` or `:=` releases the old value at the assignment. Assigning to a linear local that has already been moved or dropped releases nothing again.
- **Moving** (passing to an `owned` parameter) transfers drop responsibility to the callee. Passing a non-linear owned value to .NET also moves it. A linear value must stay in Mist because .NET will not run its `Drop()`.
- **Moving into another local** (`var b = a;` or `b = a;`) transfers drop responsibility to the destination.
- **Returning** transfers drop responsibility to the caller.

An optional or union follows the cleanup rules of the value it holds.
A linear member is released exactly once. An affine member gets automatic
cleanup under `with` and can be dropped explicitly. Nothing is released
when the value is `void` or a `string`. Moving the union, or moving its
payload out with `u is owned Connection c`, moves the obligation with it.

Linear and affine types are always owned — the substructural modifier implies `owned`. You don't need to write `owned linear class` — just `linear class`. A `relevant` type is not owned: it is an ordinary type whose values are shared references.

## IDisposable Interop

.NET has its own cleanup pattern — `System.IDisposable` with a `Dispose()` method. Mist bridges this automatically: CLR types that implement `IDisposable` are recognized as droppable and work in `with` blocks without any wrapper code.

### Automatic Recognition

When the compiler projects a CLR type from a .NET assembly, it checks whether the type implements `System.IDisposable` (directly, through a base class, or transitively through an interface chain). If it does, the type is marked as droppable — you can use it in `with` blocks just like a Mist type with `Drop()`.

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

### Mist Classes That Inherit IDisposable

A `with` calls `IDisposable.Dispose()` on a Mist class that inherits its implementation from a .NET base class. This works through multiple levels of Mist inheritance, such as a subclass of a Mist class derived from `System.IO.MemoryStream`. Present optional values and active union members follow the same rule. An explicit `Drop()` takes precedence even when the object is held as its Mist base class. Any synthesized cleanup for the class's own fields still runs. Inherited disposal applies at the end of `with`. A field of this type alone never causes its container to get a synthesized `Drop()`.

A Mist type that supplies its own `Dispose()` still needs an explicit `Drop()` for `with` to call it. Call `Dispose()` from within `Drop()` to use the same cleanup in both patterns.

## Discipline Summary

| Feature | Linear | Relevant | Affine | No discipline |
|---|---|---|---|---|
| Automatic drop for a local at ordinary scope exit | If it still owns the value | Yes | No | No |
| Automatic drop for a value installed with `with` | Yes | Yes | Yes | Yes, if droppable |
| Explicit `Drop()` call | Consumes the value | Can be repeated | Consumes the value | If declared |
| Can be forgotten | No | No | Yes (outside `with`) | Yes |
| Can alias | No | Yes | No | Yes, unless the type is `owned` |
| Implies `owned` | Yes | No | Yes | No |
| Drop must be idempotent | No | Yes | No | N/A |
