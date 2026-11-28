<!-- MIST-MANAGED-STEERING: installed by `mist steering`. Do not edit — this file is overwritten on every reinstall. Do not add this marker to your own files; any file containing it is treated as Mist-managed and may be deleted. -->

# Mist Ownership System

This file provides detailed reference for Mist's ownership and substructural type system. Include this context when working with owned types, lending, move semantics, or drop semantics.

## Overview

Ownership is a property of a **type**, not of a binding:

- An **owned type** is a class or struct declared `owned`, `linear` or `affine` (`linear` and `affine` imply `owned`), a subclass of an owned type, a newtype or alias of one, or an optional, union or tuple holding one (`Node?` is owned when `Node` is). Every value of an owned type is owned from its creation and has exactly one owner.
- Every other type is an **ordinary type**. Its values are **shared references**, like normal C#, and it carries no ownership at all: `owned`, `borrowed`, `borrowed ref` and `frozen` on a local, parameter, return or field of an ordinary type are compile errors (MIST0554). `readonly ref` on an ordinary type is only a readonly alias of a storage location.
- Interfaces and other abstract types, `Func` types, arrays, `List<T>` and every type parameter not constrained `owned`, `linear` or `affine` are ordinary.
- `int`, `string` and the other primitives are owned types that cannot change. A value of a type that cannot change, is not `linear`/`affine` and has no `Drop()` is **copyable**: it needs no tier and none of the rules below restrict it.

Ownership is compile-time only. Every keyword is erased in the emitted C#; the only runtime artifact is an occasional inserted `.Clone()`.

## Ownership Tiers (owned types only)

| Tier | Keyword | Access | Use Case |
|------|---------|--------|----------|
| Owned | `owned` | Full, exclusive | Unique ownership, move semantics |
| Object borrow | `borrowed` | Exclusive read/write of the object; caller gets the same object back | Mutation without taking ownership |
| Slot borrow | `borrowed ref` | Exclusive read/write of the caller's location; callee may leave a different value | Replacing a value in the caller's slot |
| Frozen | `frozen` | Read-only, guaranteed unchanged while lent | Read-only snapshot |
| Readonly ref | `readonly ref` | Read-only live view | Lightest lending tier |

A changeable owned value is **never a shared reference**:

- every parameter of an owned value type states a tier (MIST0555); a bare `ref` is not a tier;
- every return of an owned value type is `owned` (MIST0556);
- handing an owned value to an ordinary destination (an interface, `object`, `Func`, unconstrained `T`, a field of an ordinary type) is refused (MIST0486);
- an ordinary type holds no owned value in a field (MIST0531), and a static field holds none;
- properties, indexers, lambda parameters and local-function results cannot take or give an owned value;
- an async member cannot return an owned value (MIST0600): its `Task<T>` may be awaited more than once.

## Owned Types

```mist
public owned class Engine
{
    int Rpm;
    int Temperature;

    public Engine(int rpm, int temperature)
    {
        this.Rpm = rpm;
        this.Temperature = temperature;
    }

    public void Rev(int amount) { this.Rpm = Rpm + amount; }
    public string Describe() { return $"Engine(Rpm={Rpm})"; }
}

var engine = new Engine(1000, 80);   // inferred owned
engine.Rev(500);                      // full mutable access
```

Every field of an owned type is owned (no keyword needed), and its type must be one of: an owned type, a type whose values cannot change, or a type parameter constrained `owned`, `linear` or `affine` (MIST0237). So an owned type cannot hold a `List<T>`, an array, a `relevant` type or a changeable ordinary class. An owned type cannot have an ordinary base class.

Owned sources (what may initialize an owned binding or be written into a field of an owned type): a construction, `default`, an `owned` return, a `Clone()` result, a move from an owned binding, a value an exchange operator yields, and a copyable value. A lease of an owned value whose type implements `IClonable<T>` is cloned implicitly.

## Move Semantics

```mist
owned var a = new Engine(1000, 80);
owned var b = a;      // move: a is dead
ConsumeEngine(b);     // fn(owned Engine e): move into the parameter, b is dead
// b.Rev(1);          // ERROR MIST0227: use after move
```

- Returning an `owned` value transfers ownership to the caller.
- Passing an owned value to any parameter a .NET member declares is a **move**; pass `x.Clone()` to keep the original.
- Calling a .NET member (including `ToString` or an interpolation hole) on an owned value is refused (MIST0596); declare a Mist member instead.
- A moved binding may be reassigned a fresh owned value.

## Tier Inference on Locals

A local of an owned type written with `var` (or with its type and no tier) is inferred **owned, borrowed, frozen or readonly ref** — never a shared reference:

```mist
var counter = new Counter(0);   // owned: created here
{
    var view = counter;         // borrowed lease: counter is used again later, and not while view lives
    Console.WriteLine(view.Describe());
}
{
    var editor = counter;       // borrowed lease, for the same reason
    editor.Increment();
}
var last = counter;             // owned: counter is not used again, so this is a move
```

The compiler tries `owned`, then `borrowed`, `frozen` and `readonly ref`, and takes the first tier that fits every use. A lease lasts until the end of its block. If no tier fits, the compiler reports MIST0569 at the first use the source cannot grant. A local of an ordinary type is always a shared reference.

## Lending

```mist
owned var engine = new Engine(2000, 90);
AcceptReadonly(engine);      // fn(readonly ref Engine e): owner LentReadonly during call
AcceptFrozen(engine);        // fn(frozen Engine e): owner LentFrozen, cannot change it
AcceptBorrowed(engine);      // fn(borrowed Engine e): exclusive access for the call
Rotate(ref engine);          // fn(borrowed ref Engine e): callee may leave a different Engine
```

| Recipient Tier | Read | Write | Re-lend as readonly ref | Re-lend as frozen | Re-lend as borrowed | Re-lend as borrowed ref |
|----------------|------|-------|------------------------|-------------------|---------------------|-------------------------|
| `readonly ref` | ✓ | ✗ | ✓ | ✗ | ✗ | ✗ |
| `frozen` | ✓ | ✗ | ✓ | ✓ | ✗ | ✗ |
| `borrowed` | ✓ | ✓ | ✓ | ✓ | ✓ | ✗ |
| `borrowed ref` | ✓ | ✓ | ✓ | ✓ | ✓ | ✓ |

A `borrowed ref` argument is written `ref x` at the call site and must be an **owning slot**: an owned local or parameter, a `borrowed ref` parameter, or a field reached through `this` or an owned, `borrowed` or `borrowed ref` binding (MIST0576 otherwise). The order `ref borrowed` is refused (MIST0511). A `borrowed` owned struct is passed as a copy (a clone); a `linear`/`affine` struct is lent by location.

## Exchange Operators (the only way out of a field)

Moving an owned value out of a field or a `borrowed ref` parameter by an ordinary read is refused (MIST0584). Use:

| Operator | Form | Meaning |
|---|---|---|
| Swap | `a :=: b;` | exchange the contents of two locations |
| Take | `a := b;` | move `b` into `a`, leave `b`'s default (`b` must be defaultable; `T?` is) |
| Replace | `slot =: value` | expression: store `value`, yield the old value |

```mist
public owned class Stack
{
    Node? head;

    public void Push(int value)
    {
        owned Node? rest := this.head;
        this.head = new Node(value, rest);
    }

    public int? Pop()
    {
        owned Node? top := this.head;
        if (top is Node node)
        {
            this.head :=: node.Next;
            return node.Value;
        }
        return void;
    }
}

public owned class Logger
{
    Page current;
    public owned Page Rotate() { return this.current =: new Page(); }
}
```

Operands are storage locations (locals, parameters, field paths, array elements), never properties or indexers. A value an operator ends is dropped there like a value leaving its scope. Inside a type's own `Drop()`, its fields may be moved out directly. A task field that is awaited is declared optional and taken first: `owned ValueTask<int>? pending := this.Pending;`. On ordinary types the operators apply no ownership rule (`a[i] :=: a[j]` on an `int[]` works).

## Type Patterns

- `x is T name` **lends**: `name` is a lease of `x` (tier of `x`, capped at `borrowed`), and `x` stays owned.
- `x is owned T name` **moves** `x` into `name` on a match; `x` must be an owned local, owned parameter or temporary (a field is refused; take it with `:=` first).
- A temporary scrutinee (a call result) is owned by the pattern variable either way.
- A subpattern that binds an owned member (`x is Node { Next: var rest }`) is refused (MIST0591).
- `var (a, b) = pair;` consumes the whole tuple and is allowed.

```mist
public static owned Ticket | string Issue(int seat) { ... }

owned var issued = Issue(12);
if (issued is Ticket seen) { seen.Seat = 13; }       // lent; issued still owns it
if (issued is owned Ticket mine) { Keep(mine); }     // moved into mine
```

## This-Tier (Method Receiver Annotations, owned types only)

```mist
public owned class Account
{
    string Name;
    int Balance;

    // Inferred this-tier: borrowed (writes a field)
    public void Deposit(int amount) { this.Balance = this.Balance + amount; }

    // Inferred this-tier: readonly ref (only reads)
    public string Summary() { return $"Account({Name})"; }

    // Explicit this-tier annotations
    public string PeekName() with frozen { return this.Name; }
    public string Close() with owned { return $"Closed: {Name}"; }  // consumes receiver
}
```

An owned binding can call every tier; `borrowed` can call borrowed/frozen/readonly ref; `frozen` can call frozen/readonly ref; `readonly ref` only readonly ref. Declaring a lower tier than the body needs is MIST0232. Methods of ordinary types have no this-tier.

## Clone

- An owned type's `Clone()` returns `owned T` (and implements `IClonable<T>`, whose `Clone()` returns `T`).
- An ordinary type's `Clone()` returns `T`, and every return in its body must be fresh: a construction, `default`, an array or collection literal, or a verified `Clone()` result (MIST0543 otherwise).
- Implicit clone: when a **lease** of an owned value (`borrowed`, `frozen`, `readonly ref`) moves into an owned destination, the compiler inserts `.Clone()`. A shared reference of an ordinary type is never cloned implicitly; call `Clone()` yourself.
- Auto-derivation supplies `Clone()` when every field is unchangeable, an owned clonable type, or a struct/tuple of such fields.

```mist
public owned class Config : IClonable<Config>
{
    int Timeout;
    string Host;
    public Config(int timeout, string host) { this.Timeout = timeout; this.Host = host; }
    public owned Config Clone() { return new Config(Timeout, Host); }
}

public static void Save(frozen Config c)
{
    owned Config mine = c;   // implicit .Clone() from the frozen lease
}
```

## Substructural Modifiers (Drop Semantics)

| Modifier | Drop Behavior | Owned? | Aliasing | Forgetting |
|----------|--------------|--------|----------|------------|
| `linear` | Exactly once (compiler-enforced) | Yes | Not allowed | Not allowed |
| `affine` | At most once (only in `with` blocks) | Yes | Not allowed | Allowed outside `with` |
| `relevant` | At least once (fires for every reference) | No (ordinary) | Allowed | Not allowed |

### Linear Types

```mist
public linear class FileHandle
{
    int Fd;
    public FileHandle(int fd) { this.Fd = fd; }
    public void Drop() { Console.WriteLine($"Closing fd {Fd}"); }
}

{
    var f = new FileHandle(1);
    // compiler inserts f.Drop() at scope exit — exactly once
}

public static void Send(owned FileHandle f) { }                    // a linear parameter states its tier
public static owned FileHandle Open(int fd) { return new FileHandle(fd); }   // a linear result is owned
```

Drop is elided when a linear value is moved (the recipient becomes responsible). An optional or union holding a linear value (`FileHandle?`, `FileHandle | string`) is dropped by the member it holds, exactly once.

### Drop with a Return Value

```mist
public linear class LinearBox<T> where T : linear
{
    T Value;
    public LinearBox(owned T value) { this.Value = value; }
    public owned T Drop() { return Value; }  // yields the contained value
}

var box = new LinearBox<FileHandle>(new FileHandle(42));
var handle = box.Drop();  // box consumed, handle captured
```

### Affine Types

```mist
public affine class AuthToken
{
    string Token;
    public AuthToken(string token) { this.Token = token; }
    public void Drop() { Console.WriteLine($"Revoking {Token}"); }
}

with(new AuthToken("abc")) { }  // Drop fires at block exit

var token = new AuthToken("xyz");
// token falls out of scope — NO Drop call (affine allows forgetting)
```

### Relevant Types

```mist
public relevant class SharedResource
{
    string Id;
    bool Released;
    public void Drop()
    {
        if (Released) { return; }  // idempotent
        this.Released = true;
        Console.WriteLine($"Releasing {Id}");
    }
}

var res = new SharedResource("conn-1");
var alias = res;  // aliasing allowed: a relevant type is ordinary
// Drop fires for BOTH alias and res (idempotent)
```

### Field Discipline

| Container ↓ \ Field → | `linear` | `affine` | `relevant` | owned | unchangeable | ordinary changeable |
|---|---|---|---|---|---|---|
| `linear` | ✓ | ✓ | ✗ | ✓ | ✓ | ✗ |
| `affine` | ✗ | ✓ | ✗ | ✓ | ✓ | ✗ |
| `relevant` | ✗ | ✗ | ✓ | ✗ | ✓ | ✓ |
| ordinary, no discipline | ✗ | ✗ | ✗ | ✗ | ✓ | ✓ |
| `owned`, no discipline | ✗ | ✗ | ✗ | ✓ | ✓ | ✗ |

A `Task<T>` is relevant, so it is held by a `relevant` type, never a linear or affine one. A type parameter constrained `relevant` is ordinary, so it does not accept a linear argument (MIST0536); `linear` satisfies an `affine` constraint.

### Drop Ordering

Drops fire in reverse declaration order within a scope:

```mist
var first = new FileHandle(10);
var second = new FileHandle(11);
var third = new FileHandle(12);
// drops: third → second → first
```

### Synthetic Drop

Types containing linear/affine/relevant fields get a compiler-synthesized `Drop()` that calls field drops in declaration order:

```mist
public linear class Session
{
    FileHandle Handle;
    FileHandle Log;
    // Compiler synthesizes: Drop() { Handle.Drop(); Log.Drop(); }
}
```

## IDisposable CLR Types in With-Blocks

CLR types that implement `System.IDisposable` are automatically recognized as droppable and work in `with` blocks without any Mist-side declaration. The emitter generates `.Dispose()` — not `.Drop()` — for these types.

```mist
using System.IO;

// StreamWriter implements IDisposable — use directly in with-block.
with (var writer = new StreamWriter("log.txt"))
{
    writer.WriteLine("entry");
}
// Emits: writer.Dispose() in the finally block
```

### Precedence Rules

- **Explicit `Drop()` wins** — if the CLR type also has a `Drop()` method, the emitter calls `.Drop()` instead.
- **Mist types are not auto-droppable** — a Mist-declared type implementing `IDisposable` must still declare `Drop()` explicitly. This preserves Mist's richer drop semantics (return values, chaining, substructural disciplines).
- **IAsyncDisposable alone does not qualify** — only `System.IDisposable` triggers auto-recognition.

### Synthetic Drop Exclusion

Fields typed as IDisposable-droppable CLR types are excluded from synthetic drop inference. The owning type's drop logic (or `with`-block) handles their lifetime — individual fields are not disposed separately by the synthesized `Drop()`.

## Value Types and Ownership

An owned struct satisfies every tier. A `borrowed` owned struct is passed as a copy (a clone); a `linear` or `affine` struct is never copied and is lent by location. A struct whose fields cannot change is copyable, so passing it never aliases the original:

```mist
public owned struct Vec2 { public int X; public int Y; }

var v = new Vec2(3, 4);
AcceptReadonly(v);    // fn(readonly ref Vec2 v)
AcceptFrozen(v);      // fn(frozen Vec2 v)
AcceptBorrowed(v);    // fn(borrowed Vec2 v): a copy
AcceptOwned(v);       // fn(owned Vec2 v): a copy; v is unaffected
```

## Pure Scopes and Ownership

A pure scope owns what it creates (including a verified `Clone()` result) and, for owned types, its `owned` parameters and `owned` call results. It may read a `frozen` input of an owned type. An ordinary type has no `frozen` or `owned` input: a pure helper cannot read a changeable ordinary argument (declare the type `owned` if it must).
