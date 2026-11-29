# Design Document

## Overview

Ownership v3 moves ownership back onto the type. The rules divide by stage:

- the frontend and backend own representation and emission;
- every rule that judges a finished program model belongs to Stage 5 (`Source/Mist/ProgramAnalysis/`),
  whatever stage declares its diagnostic.

The design below states why each rule has its shape. The reasoning is written here once, and the
requirements point here.

## Why ownership is a property of the type

An owned field is useful only if its parent is exclusively held, because a field reached through a
shared parent can be aliased through that parent. If every parent of the field must be owned, the
field's type is in effect an owned type. So ownership-v2's two routes to owned data inside ordinary
types add nothing that owned types lack, and both open holes:

- an `owned` field on an ordinary type;
- an ordinary type held `owned` at the binding level.

The two holes they open are:

1. **Struct copies duplicate owned fields.** A copy of an ordinary struct copies its owned field's
   reference. The cause is `Origins.IsUnchangeable` (`Origins.cs`, the `ThisTiers.IsValue` arm), which
   counts every non-view struct as unchangeable without looking at its fields.
   `OwnershipAnalyzer.YieldsOwned` relies on it. MIST-1697 records it.
2. **Owned values are handed out as shared references** while still counted as owned. MIST-1698
   records the old framing.

Requirements 1.6 and 4 close hole 1: no ordinary type holds an owned value, and an owned struct's
fields are owned or Unchangeable. Requirement 2 closes hole 2. Both rules are judged per declaration,
so neither walks a graph.

Inheritance follows from the same argument. Inside a member of an ordinary base class, `this` is a
shared reference, so an owned type may not have one (Requirement 1.2), and a subclass of an owned type
inherits its ownership. An abstract type's default implementation sees `this` as the abstract type,
so calling one on an owned receiver is refused (Requirement 2.3). Implementing the abstract type stays
legal, because an owned value never reaches code typed against it.

## The Copyable_Value exemption

`int` and the other primitives are declared `readonly owned struct` (deep-ownership-types
Requirement 2). Applying the hand-out rule to them would refuse `List<int>`, `Console.WriteLine(int)`
and every generic over a primitive. A copy of an Unchangeable value is a unique value, so the hand-out
rule protects nothing there. Ownership-v2 Requirement 9.9 already exempts Unchangeable values the same
way.

Being Unchangeable is not enough on its own. `CloneDerivation.Unchangeable` judges a struct by its
fields, so `linear struct Ticket { int Id; }` is Unchangeable, yet copying it would duplicate a value
that must have one holder and be dropped exactly once. The exemption therefore excludes linear and
affine types and any type with a declared or synthesized `Drop()`. A Copyable_Value is what remains.

The field rule (Requirement 4.1) reads each field type's settled standing: the judgment made once at
that type's declaration, which `CloneDerivation.Unchangeable` computes, including that type's own
fields, bases and subclasses. Nothing is recomputed from the owner. `Origins.IsUnchangeable` keeps its
separate role in purity's "a struct held by value is the scope's own" rule. `CloneDerivation.cs`
documents the two judgments as deliberately different. The ownership rules move to the field-aware
judgment; the purity rule is left as it is.

## Object borrow and slot borrow

`borrowed` lends the thing and `ref` names the Storage_Location, which is what `ref` already means in
ref-parameters. A `borrowed` class parameter holds a copy of the reference, so assigning the parameter
rebinds only the parameter. A probe on main at 3cad88dfd showed this: `RebindClass` printed `a.Id=1`.

`borrowed ref` combines the two. The callee holds an exclusive lease on the location, so it may leave
a different object there. That is safe because the owner's reference is suspended for the call: each
object still has one owner when the call returns. Rust's `&mut T` is the same design: `mem::replace`
through it returns the caller a different value. The caller loses only the facts beyond the location's
declared type, which it would also lose after `=`.

Only an Owning_Slot in the Live state can be lent this way. A `borrowed` parameter's own location holds
a lease, so exchanging it would hand the callee the caller's object while the caller still holds it.

A linear or affine struct is never copied to make an object borrow, because a copy would be a second
holder. Struct `this` is the receiver's location for the same reason. The spelling follows
`readonly ref`. Today's parameter grammar accepts `ref borrowed`, so that order is refused with a
diagnostic that names `borrowed ref`.

## Exchange operators, not intrinsics

Swap is the primitive. Take and replace are each a swap with a temporary:

- **replace** puts the new value in the temporary, swaps, and yields the temporary;
- **take** is a replace with the default.

Earlier drafts used `Memory.Swap`, `Memory.Replace` and `Memory.Take` intrinsics. The operators need no
Standard surface:

- `:=:` is Icon's swap spelling;
- `:=` is take, a one-way move that leaves a default behind;
- `=:` is replace, the one form that yields a value, so it is an expression at assignment precedence,
  like `??=`.

None of the three tokens occurs in a valid program today:

- `operators.storm` holds none of them;
- no rule in `Mist.storm` puts `:` directly before `=`, since named tuple elements, property
  subpatterns and type annotations all take a type or a value after the colon;
- nothing begins with `:` after `=`;
- `<-` was rejected because `a <- b` already lexes as `a < -b`.

An exchange of an owned value both writes and moves each location it takes from, so the ownership
truth table must allow both: the location is Live, and it is writable. Operands are Storage_Locations
in ref-parameters' sense, so `a[i] :=: a[j]` works on an `int[]`, while a property, being a call, is
not an operand.

The emitter lowers each operator with temporaries. The order is fixed so that a value is never read
after it has ended, and so that `cur := cur.Next` reads `Next` before the old `cur` ends:

| Mist | Lowering |
|---|---|
| `a :=: b;` | `t = a; a = b; b = t;` |
| `a := b;` | `t = b; b = default; o = a; a = t;`, then `o` ends |
| `s =: v` | `n = v; o = s; s = n;`, yielding `o` |

"Ends" means reaching the end of a scope under drop-semantics, so each discipline keeps its own rule.
A linear or relevant value is dropped there. An affine value is dropped only at the end of a `with`
block, and is otherwise forgotten.

## Unions carry their members' disciplines

`Node?`, `ValueTask<T>?` and `Token | string` are how this spec holds an owned value that may be
absent or may be something else:

- take needs a defaultable slot, and `T?` is one;
- a task field that is awaited is optional (Requirement 9.5);
- a fallible function returns a union until `Result` can carry an owned payload (Requirement 14.3).

So a union has to be as safe as the value it holds. Drop-semantics says nothing about unions, so without
a rule a union-typed local is never dropped. Requirement 19 makes the union stand for the member it
holds: every drop the member would get, the union gets, decided at run time by which member is
there. A move of the union, or of its payload through `is owned`, elides that drop as it does for a
value held directly, so a linear payload is still dropped exactly once.

Nothing here waits on `Result`. The chain runs the other way: this spec, then runtime dependent
values, then generic disciplines, then a `Result` with an owned payload.

## Why a direct move out of a slot is refused

Rust refuses a move out of `&mut` even when the slot is refilled straight after (E0507). Allowing
"move out, then refill on every path" would need a flow proof over every path, and a foreign call in
between could leave the slot empty. Refusing the move keeps the check local to one expression, which
is the exchange.

Two forms already consume an object whole, so they stay:

- a type's own `Drop()` (drop-semantics Requirements 10.7 and 12.2);
- tuple deconstruction.

They are the shape the pending consuming destructure must generalize. Awaiting a task field is a move
out of the field. So the field is declared optional and taken with `:=` before the await.

`ref` locals and `ref`-returning calls are judged as the locations they alias. `RefAliases` already
does that on main since MIST-1717, so a move through an alias is a move out of the location. A bare
`ref` return of a location holding an owned value would export an owning slot with no tier, so it is
refused, as 9.9 refuses the parameter.

## Patterns lend by default

A test that matches in one branch would, if it moved, leave the scrutinee "maybe moved" after the
`if`, and so unusable. Lending keeps it usable. The lease is granted by the truth table from the
scrutinee's state, like any borrow, and at the tier through which the scrutinee is reached.

`is owned T x` exists for the case that needs an owned `T` rather than a `T?`, such as passing to an
`owned T` parameter. The keyword keeps that proof visible at the pattern. The grammar's `TypePattern`
alternative of `PrimaryPattern` has no position for an ownership specifier, so the grammar gives the
moving form an alternative of its own, `MovingTypePattern`.

## The .NET boundary

Mist can prove nothing about .NET code, which may keep any reference it is given. So:

- **an argument is moved**, the same contract as an `owned` parameter, whatever the .NET parameter's
  declared type (`object`, an interface or a generic parameter); a `Clone()` keeps the original;
- **a receiver cannot be moved** without destroying the object, and lending it proves nothing to .NET,
  so a .NET member call on an owned value is refused;
- **a result of an owned type cannot be proven unique**, so it is refused. The exception is an
  intrinsic whose contract the emitter supplies: `ValueTask<TResult>` is returned fresh for each call.

## Async members

A `Task<T>` may be awaited many times, and each await returns the same result. An owned result would
therefore be handed out more than once, so an async member cannot return one until generic disciplines
let the task follow its result's discipline (Gap G3).

A lease passed to an async member lives as long as the task does. Structured concurrency guarantees
the task completes before its parent scope exits, so the lease ends no later than that.

## Owned values in context

Three specs met here with nothing joining them. Structured context lets a child task inherit the current
context and keeps a member with no clause transparent. Drop semantics releases an installed value when its
`with` scope exits. This spec kept a Lease alive until its task is awaited, but only for a Lease passed as an
argument, and a read from context is neither an argument nor a capture. So a task or a lambda could read an
installed value after its scope had dropped it.

Requirement 20 adds no new kind of rule. A read from context is a Lease argument, and every rule for a Lease
argument then decides the case: Requirement 12.2 for a task, 12.3 for an async block, 2.5 for a function
value, and the lend states for two uses at once. A reader is lent `frozen`, never `readonly ref`: a live
view would let the installer change the value under a pending reader. What a member reads from context is derived from the whole
program, as its `this` Tier is: the facts a member needs from its callees are a least fixpoint over the call
graph, and a member with no clause carries them without writing them. That keeps structured context's
transparency, at the cost that a change deep in a callee can make a caller stop compiling, as an unavailable
context already does.

## Generic arguments

An unconstrained type parameter's code treats its values as shared, so an owned argument is refused
there. The one exception is an abstract type in an owned type's implements list: no owned value ever
reaches code typed against that abstract type, so the instantiation only checks the implementation.
That exception is what lets an owned type implement `IClonable<Engine>`.

`ValueTask<TResult>` accepts an owned result because its result is reachable only by consuming the
linear task.

The `owned` constraint admits only arguments without a substructural discipline. Generic code under
`where T : owned` could otherwise let a linear value go unconsumed.

## Clone and freshness

Purity counts a scope's clone as its own only if the clone is fresh. Today that proof comes from an
`owned` return (`Origins.OfClone`). This spec removes `owned` from ordinary types, so it replaces the
proof with a check on the `Clone()` body itself: every return must be Fresh. That enforces what Clone
means, an exclusive new object, without reintroducing ownership.

Ordinary factories lose the `owned` return that let a pure caller own their result. For a generic
container that loss is part of Gap G1. For a non-generic type the author declares the type `owned`.

## The gate on generic disciplines

The chain of dependencies is this spec, then runtime dependent values, then generic disciplines.
Generic disciplines let a type parameter follow its argument's discipline, so that `List<owned T>`,
an ownable `List<int>`, and a `Result` with an owned payload become possible. Gaps G1 to G3 are exactly
what that work restores. Requirement 14.2 makes their probes acceptance criteria of that spec.

Nothing in the repository is a work queue. When generic disciplines has a Carbonek record, the gaps
become a task it depends on.

## Where the rules live

| Requirement | Stage | Notes |
|---|---|---|
| 1, 3, 4, 5 | Stage 5 declaration rules | Owned-type and Copyable_Value judgments, inheritance, Tiers on ordinary types, the field rule, the generic-argument rule. `ConstraintResolver` already resolves `where T : owned`. |
| 2, 9, 10, 11, 12 | Stage 5 ownership flow (`OwnershipAnalyzer`, `OwnershipFlow`, `RefAliases`) | Hand-outs, moves out of slots, pattern leases, .NET calls, async leases |
| 6 | ProgramModel construction (`CloneDerivation`), Stage 5 | Clone's owned return, the Fresh check on ordinary `Clone()` bodies, purity's use of it (`PurityJudge`, `Origins.OfClone`) |
| 7 | Grammar (`borrowed ref` specifier, the `ref borrowed` refusal), Stage 5 | The Owning_Slot check, struct lending, fact invalidation at the call |
| 8 | Grammar (tokens and productions), ProgramModel, emitter | Lowered as the table above shows |
| 10.3 | Grammar (the `MovingTypePattern` alternative of `PrimaryPattern`) | `is owned T x` |
| 13 | Stage 5 local inference | Drop the shared step of the downgrade order |
| 19 | Stage 5 lifetimes (`Flow/Lifetime*`, `DisciplineAnalyzer`), emitter drop insertion | A union-typed local, parameter or field is dropped by the member it holds; a move elides the drop |

Diagnostic numbers are minted when each rule is implemented, from the next free number at that time.
MIST0486 (`OwnedValueShared`, the hand-out refusal of Requirement 2) and MIST0506 (`NotClonable`)
are on main. The runtime-dependent-values branch mints MIST0486 to MIST0504 and MIST0506 for its own
diagnostics, so the two numbers that collide are re-minted when that branch merges.

## Testing

Each refusal is owned by the rule that reports it, and is proven at that rule's tier:

- Tier 1 against the decision;
- Tier 2 for rules that walk a body: the hand-out rule, moves out of slots, pattern leases, the
  exchange operators' slot checks, and the Fresh check on `Clone()`.

The exchange operators' lowering order is proven at the emitter's tier. `samples/Ownership` banks the
observable behaviour once it is implemented (Requirement 17.4). No new Tier 5 or Tier 6 test is needed
beyond that sample.
