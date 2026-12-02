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
ref-parameters. A `borrowed` class parameter holds a copy of the reference, so nothing the callee does
to the parameter's own location reaches the caller's. The parameter is a Lease name and is bound once
(Requirement 21.9), so the callee cannot point it at another object.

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

A bare `ref` names storage and carries no ownership. A `ref` local that reached into an owned value
would keep naming that storage after the value that owns it was replaced or ended, and nothing would
hold the value in place meanwhile. A `ref` return has the further problem that no signature says
which location the returned alias names. So neither may reach into an owned value, whether a location
that holds one or a field of one, as 9.9 refuses the parameter. A bare `ref` argument that names a
copyable field is a borrow of the value for the call, and ends with it.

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
the task completes before its parent scope exits, so the lease ends no later than that. A `Task<T>`
carries no mark of the leases it holds, so a caller that received one could not know what is still
lent. A task that holds a lease therefore never leaves the scope of that lease: it is not returned
and not stored, and where its lender's scope exits first it is awaited there (Requirement 12.5), as
Requirement 20.5 already says for a lease read from context.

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

## The ownership check

One check judges every use of an owned value inside a body (Requirement 21). It has four parts.
Nothing else decides ownership inside a body, and only the third part looks at what a statement is.

### 1. Two tables

The state table and the holder table of Requirement 21.2 and 21.3 are data. One function reads them:
a use is allowed when the holder's level allows the action and the state does.

The walk does not store one state for a Place. It keeps two facts, and a use must pass both:

- **moved:** whether the value was moved on some path that reaches this point. The use then has to
  be allowed by the Moved row. A field reached through a moved value allows nothing, and a value
  with a moved field cannot be used as a whole;
- **grants:** the Grants outstanding on some path that reaches this point. The use then has to be
  allowed by the row of each one. The Grants that count are those on the Place itself, on each value
  it is reached through, and, for a use of the value as a whole, on each field reachable through it
  at any depth.

A use of the whole value is every use except a use of one of its fields, so Replace and End count.
A copyable field is a Place of its own, so reading or writing it is not a use of the whole value.
So a lent field restricts its parent, a lent parent restricts its fields, a moved parent stops every
use of its fields, and siblings do not restrict each other, with no rule written for any of these.
Keeping the two facts apart is what makes a join right: a Place moved on one path and lent on the
other has to pass both rows (Requirement 21.1).

### 2. Signatures

One pass builds a signature for every member: the Tiers of its parameters and result, its level on
`this`, its promises, and the facts a spec says are inferred. It is the only code that reads a body
for a fact about a member, and it reads each member's own body once.

- A method's level on `this` is the least level that every use of `this` in its body needs. A call
  on `this` counts at the called member's level, read from that member's signature. A local declared
  from `this` or from one of its fields counts at the level that local's own uses need, which cuts
  the circle between a local's Tier and the member's level.
- Members call each other across types, so the pass starts every unwritten level at `readonly ref`
  and repeats over the whole program until none changes. Levels only rise, so it ends, and each
  member gets the least level that works.
- What a member reads from context is built the same way (Requirement 20.3). For an abstract member
  that one fact is the sum of what its fillers read.
- The pass has two fixpoints over the whole program, and both end before any body is checked.
  Levels and context reads start at the least and only rise: a level at `readonly ref`, and a
  member at "reads nothing", where a read starts at `frozen` and rises to `borrowed`. "Every return
  is Fresh" starts true and only falls, as purity's promises do.
- Everything that can be called has a signature. A lambda, a local function and an async block get
  theirs from their own bodies in the same fixpoints. An extension property's getter follows the
  getter rule and an extension method the method rule. A readonly promise on an accessor and one on
  its property or indexer both count.
- A member with no body, abstract or intrinsic, has the level and the promises its declaration
  writes (Requirement 21.6).
- A member the compiler derives has a signature as well. A derived `Clone()` has level
  `readonly ref`, states no purity promise, and returns a Fresh owned value. A synthesized `Drop()` consumes a
  linear or affine receiver. Each reads from context what the members it calls read.
- A constructor reads from context what its block, its chain and the field initializers it runs
  read (Requirement 20.2).

The check receives signatures. The value it is handed for a called member has no body on it, so no
rule can look inside one.

### 3. Uses

A body becomes a list of uses at each step of its flow graph. A use is a place, an action and a
length. One table gives the uses of each construct, as `BodyWalker` gives the children of each node,
and a coverage test fails when a node kind has no row.

| Construct | Uses, made when the operation runs |
|---|---|
| a call: a method, a construction, an operator, an accessor, an inserted `Clone()` or `Drop()` | one per argument, by the parameter's Tier; one for the receiver, by the member's level on `this`; each lasts until the call returns, or until its task is awaited |
| a call of a member that reads from context | one more argument: a Lease of the installed value |
| reading or writing a copyable field | Read or Write of that field |
| a member called on a struct held in a field | Read of that field when the member cannot change its receiver; Write otherwise. Lent to the task instead where the call's task is not awaited at once |
| a member called on any other copyable value held in a field | Read of that field |
| assigning an owned value | Replace of the target; Move of the source |
| a compound assignment, `++` or `--` | Read of the target where it is reached; the uses of the value; then Write of the target, looked up again |
| `:=:`, `:=`, `=:` | Replace of each location taken from, which must be Live. A swap makes its two together, and neither location may be reached through the other. A take reads and refills its source first |
| a declaration from an owned value | Move into an `owned` name; otherwise a grant to the name, to the end of its scope |
| `x is T n` | a grant to `n`, for the pattern's scope |
| `x is owned T n` | Move of `x`, on the matching branch |
| `return` | Move |
| `await` | the end of the grants the task holds |
| the end of a scope, and an early exit from one | in reverse order of declaration: the end of a Lease name's Grant, the await of a task local, End of a value. Before any of these, the await of a task that still holds a Grant from it |
| a capture by a lambda or a local function | none: refused (Requirement 2.5) |
| a call of a local function | a use of `this` at the local function's level, beside the uses its parameters give |
| a test that binds no name | Read |
| a bare `ref` argument that names a copyable field | Borrow of that field, for the call |
| a `readonly ref` local or argument that names a copyable field | Live View of that field, for the name's scope or the call |
| `??`, `??=`, `?.`, a `switch` arm | Read for the test. What takes the result uses each place the result may be |
| a tuple literal | Move of each owned element |
| a temporary | End when the full expression that yields it has been evaluated, on every way out, unless something took it |
| an async block | at its creation, a Grant for each value its body takes as an argument or reads from context, until the block's task is awaited. Any other use of an owned local or a Lease of the enclosing scope is refused (Requirement 12.3) |
| a `with` installation | a Move from the holder into the scope. Inside, the holder's name and the binding name the installed value at `borrowed`, so Move, Replace, End and Slot Borrow are refused. At the exit a value with a `Drop()` ends and its holder stays Moved; any other value goes back to its holder (Requirement 20.1). A `with` over a Lease is a Grant to the scope, and both names use the scope's Lease at the Grant's Tier (Requirement 20.8) |

A Move whose source is a Lease's own name becomes a call of `Clone()` (Requirement 6.5), which runs
when the call that takes the operand runs. A conversion
that names no function adds no use (Requirement 21.11).

The order inside a statement is Requirement 21.7: calls run in the order written, and a named place
is used at the step of the operation that takes it. Nothing is held between an operand and its call,
so there is no state for "evaluated but not yet used".

#### Every node kind

The table above is by construct. This one is by model node kind, and it is the contract for the
uses table in code: one row per kind, nothing decided anywhere else. Each kind answers two questions.

**As an operand**, what does the thing that takes it see?
- **a place:** a named place, used when the operation that takes it runs (Requirement 21.7);
- **its operand:** the same value as the operand it wraps, so the taking use goes through to it;
- **a temporary:** a new Owned_Value that the full expression owns until something takes it;
- **a copy:** a Copyable_Value, read where it is reached. Every kind that yields one is a copy, and
  the column says so only where a kind can yield either.

**When it runs**, which uses does it make? "By its Tier" means the action Requirement 21.4 gives the
parameter. "Refused" means a compile error under the requirement named.

| Node kind | As an operand | Uses when it runs |
|---|---|---|
| `LocalReferenceExpression`, `ThisExpression` | a place | none |
| `FieldReferenceExpression`, `BackingFieldReferenceExpression` | a place: a field of `this`. A static field is a copy: it never holds an Owned_Value (Requirement 1.10) | Read of the field when it yields a copy |
| `MemberAccessExpression` on a field or a tuple element | a place: the receiver's place and that field | Read of the field when it yields a copy |
| `MemberAccessExpression` that names a method, a static member or an enum variant | none | none: a call's row uses its receiver |
| `MemberAccessExpression` on a property, `PropertyReferenceExpression`, `ExtensionPropertyAccessExpression` | a temporary | a getter call: the receiver at the getter's level. As the target of an assignment, a setter call at `borrowed` |
| `MemberAccessExpression` with `?.` | as its unconditional form | Read of the receiver for the test, then the uses of its unconditional form, made on every path |
| `IndexExpression` | a temporary | an indexer call: the receiver at the accessor's level, each index by its Tier. An index from the end also calls the `Count` getter, and a range calls the slicing member: each is a call on the receiver at its own level. An array element is a copy: arrays hold no Owned_Value (Requirement 4.5) |
| `ElementReadExpression` | by what it reads: a `foreach` item is a temporary, new each iteration; an element of a deconstructed tuple is a place, that field of the tuple; an error value is a copy | none |
| `InvocationExpression` | a temporary when the result is `owned` | the receiver at the member's level on `this`, and a call that names an instance member with no receiver has `this` as its receiver. A receiver that is a copyable field is judged by Requirement 21.4's two rows for it, not by a level: a struct by whether the member can change it, anything else as a Read. A member that returns `ref` or `readonly ref` is refused such a receiver, and a `ref` argument that names such a field (Requirement 9.4); each argument by its Tier; one more argument for each context value the member reads (Requirement 20); for a local function, `this` at its level. A .NET member: each owned argument is a Move, a linear argument, an owned receiver and a result of an Owned_Value type are refused (Requirement 11). Each grant lasts until the call returns, or until its task is awaited. An await is a call of a task's `Drop()`: it ends the Grants keyed on the local it names. In a sync context the binder awaits a call at once, so its Grants end with it |
| `NewExpression`, `ObjectInitializerAssignment` | a temporary | each argument by its Tier, then each initializer entry in order, as an assignment to that member of the new value. An entry that names no member is a call of `Add` on the new value |
| `AsyncExpression` | a temporary: the task | the lifted call's uses, each lasting until the task is awaited (Requirement 12.6). The Grants are keyed on the local the task is bound to, and binding it also makes a Live View of that local until the await, so the local cannot be assigned, moved or lent by slot meanwhile (Requirement 12.5). A task nothing takes is awaited at the end of its full expression. Any other taker is refused |
| `AsyncBlockExpression` | a temporary: the task | at creation, one Grant for each use its body makes of an enclosing owned local or Lease as a Lease argument, at that argument's Tier, and one for each value it reads from context, until the task is awaited. Any other use of an owned local or a Lease of the enclosing body, a Move included, is refused (Requirement 12.3). Its body is walked as its own graph. The task is held as an `AsyncExpression`'s is |
| `LambdaExpression`, `FunctionReferenceExpression`, `MethodGroupExpression` | a copy: a function value | a capture of an owned local, a Lease or an owned receiver is refused (Requirements 2.5 and 20.6). An instance member named with no receiver captures `this`, and so does a lambda or a local function that has a level on `this` (Requirement 21.6). A lambda's body is walked as its own graph |
| `AssignmentExpression` | a place: its target, when it assigns an Owned_Value; else a copy | to an Owning_Slot: the value's use (a Move, or a `Clone()` call from a Lease name), then Replace of the target. To a copyable field: Write of that field. To a property or an indexer: a setter call. To a Lease name: refused (Requirement 21.9). `??=`: Read of the target for the test, then the assignment on the path where it is `void` |
| `CompoundAssignmentExpression` | a copy | its expansion (Requirement 21.7): Read of the target where reached, the value's uses, then Write of the target looked up again. A declared operator is a call |
| `SwapExpression` | none | Replace of each location, made together; each must be Live, and neither may be reached through the other (Requirement 8.3) |
| `ReplaceExpression` | a temporary: the old value | the value's use, then Replace of the slot, which must be Live |
| `CloneExpression` | a temporary where it clones; else its operand | it marks a position where Requirement 6.5 or 6.6 may copy, and the check decides by the holder of the source. From a Lease name: a `Clone()` call, the source at `Clone()`'s level, a Live View that has ended when the taking call's own uses are judged. From an owner: no call, and the taking use moves the source. The model holds no undecided clone |
| `ImplicitConversionExpression`, `CastExpression` | its operand when it names no function; else a temporary | a declared operator: a call, the operand by its parameter's Tier. A newtype conversion, which is one whose operator the compiler made for a newtype: a copy, judged as Requirement 21.11 states. A conversion of an Owned_Value to an Ordinary_Type: refused (Requirement 2) |
| `AsExpression` | its operand | Read of the operand, for the test. An identity or a widening runs no test, and is no Read |
| `ResultIdentityExpression`, `SpreadExpression` | its operand | none |
| `ResultPropagationExpression` | its operand's payload | Read of the operand for the test; on failure, an early exit from every scope it leaves (Requirement 21.8) |
| `ResultConstructionExpression` | a copy | an Owned_Value payload is refused (Requirement 5.2, Gap G2) |
| `CoalesceExpression` | each of its two operands | Read of the left operand, for the test |
| `SwitchExpression`, `SwitchArm` | each arm's result | Read of the scrutinee; each arm's pattern row, with the guard and the result inside the pattern's scope |
| `IsPatternExpression` | a copy | Read of the scrutinee; then the pattern's row |
| `BinaryExpression`, `UnaryExpression` | a copy, or a temporary from a declared operator | a declared operator: a call, each operand by its Tier. A comparison of an Owned_Value with `void` or with another: Read of each. Built-in arithmetic: none |
| `TupleLiteralExpression` | a temporary when an element is an Owned_Value | Move of each owned element into the tuple |
| `ArrayLiteralExpression`, `AnonymousObjectExpression` | a copy | an Owned_Value element goes to a destination with no Tier: refused (Requirements 2 and 4.5) |
| `InterpolatedStringExpression`, `InterpolatedStringHole`, `InterpolatedStringText` | a copy | an Owned_Value in a hole is a .NET member called on an owned receiver: refused (Requirement 11.2) |
| `DefaultExpression` | a temporary | none |
| `ArrayCreationExpression`, `StackallocExpression`, `RangeExpression`, `LiteralExpression`, `RegexLiteralExpression`, `VoidLiteralExpression`, `TypeLiteralExpression`, `TypeReferenceExpression`, `NamespaceReferenceExpression`, `MethodReferenceExpression` | a copy or none | none |
| `ErrorExpression`, `UnresolvedExpression`, `UnboundLambdaExpression`, `UnboundContextualExpression` | none | none: an earlier stage reported them. The children of an `ErrorExpression` are still walked |
| `LocalDeclarationStatement` | | with `owned`, or from a construction or an `owned` result: the initializer's use, a Move or a `Clone()` call. With a Lease Tier: a Grant to the name, to the end of its scope. A Lease of a class type declared from a temporary, from a field of one, or from a value nothing owns is refused (Requirement 21.9). A `borrowed` name of a struct type is a `Clone()` call and no Grant: it holds its own copy, uses it at `borrowed`, and the copy ends with its scope (Requirement 7.1). With no Tier, from another Place: the Tier Requirement 13 infers. With no initializer: an owner is Moved until assigned, and a Lease local is refused. A `ref` local that names a location holding an Owned_Value, or a field of one, is refused; a `readonly ref` local that names a copyable field of one is a Live View of that field, to the end of its scope (Requirement 9.4). A local of an Ordinary_Type declared from an Owned_Value is refused (Requirement 2) |
| `TupleDeconstructionStatement` | | from an owner: Move of the whole tuple, and each name owns its element (Requirement 10.5). From a Lease: each name is a local declared from its element, inferred as any local is and never above the source's Tier. An element conversion is a call that takes the element by its parameter's Tier |
| `ExpressionStatement` | | End of a temporary its expression left untaken. A call whose task nothing takes is a Discarded_Task: its Grants are keyed on the enclosing `Block` and end at that block's `Leave`, before anything the block declared ends (Requirement 12.5) |
| `ReturnStatement` | | Move of the value. A Lease name is refused: an `owned` return is no clone destination (Requirement 6.5). A `ref` or `readonly ref` return that names a location holding an Owned_Value, or a field of one, is refused (Requirement 9.4). Then an early exit |
| `Block`, `ForStatement` | | at its exit, the end-of-scope row for what it declared. A `for` initializer's names belong to a scope around the loop |
| `IfStatement`, `WhileStatement` | | End of a temporary its condition left untaken, when the condition has been evaluated. A pattern variable's scope is the rest of the condition and the branch or body that runs on a match |
| `ForEachStatement` | | the collection is the receiver of `GetEnumerator()`, at its level, for that call; a .NET enumerable on an owned receiver is refused (Requirement 11.2). An enumerator that is an Owned_Value is a temporary the loop owns: `MoveNext` and `Current` are calls on it at their levels, and it ends where the loop exits, on every way out. The loop variable is a new local each iteration, declared from the item. An element conversion is a call that takes the item by its parameter's Tier |
| `WithBlockStatement` | | the value becomes a Place of the scope. From an owner or a temporary the scope takes it, a Move from its holder, and the scope's Place is used at `borrowed`: a Move, a Replace, an End and a Slot Borrow of it are refused by the holder table, and a second installation cannot move it. From a Lease, `this` or a field the scope holds a Grant from it, `borrowed` where a read under the installation needs it and `frozen` otherwise, never above what the source can grant, and the scope's Place is used at that Tier (Requirement 20.8). Inside the body the binding, and a reference to the place the value was taken from, both name the scope's Place, and a context read is a Lease of it. At the exit a taken value whose type has a `Drop()` ends and its holder stays Moved; any other taken value goes back to its holder, a Replace; a temporary ends; a Grant ends |
| `BreakStatement` | | an early exit from every scope it leaves |
| `LocalFunctionStatement` | | none where declared. Its body is walked as its own graph, with its own level on `this`; a capture of an owned local or a Lease is refused (Requirement 2.5) |
| `UnsupportedStatement` | | none |
| `TypeTestPattern` | | with a name, over a place: a Grant to it from the scrutinee, at the Tier Requirement 10.1 gives. With a name, over a temporary: the name takes the temporary and owns it (Requirement 10.2). With `owned`: Move of the scrutinee at the match, into the name or, with no name, into the pattern's scope (Requirement 10.3). An owned name's value ends where the pattern's scope ends. With neither `owned` nor a name: nothing beyond the Read of the test |
| `CatchAllPattern` | | with a name: as a `TypeTestPattern` with a name. A discard: none |
| `PropertyPattern`, `PropertySubpattern` | | each member read is a field Read or a getter call on the scrutinee. A subpattern that binds an Owned_Value member is refused (Requirement 10.4). A name for the whole scrutinee: as a `TypeTestPattern` with a name |
| `TuplePattern`, `ListPattern`, `ListPatternElement` | | each element read is a Read or an accessor call on the scrutinee. An element pattern that binds an Owned_Value is refused (Requirement 10.4) |
| `ComparisonPattern`, `RegexPattern` | | none: they compare copies |
| `ConjunctionPattern`, `DisjunctionPattern`, `NegatedPattern` | | the rows of their operands |

An awaited task has no node of its own. Wherever a task is awaited, by an explicit `await`, by its
`Drop()` or by the await a scope's end inserts, the Grants it holds end.

A row is handed its node, and may ask which node takes it and which statement it is in. It sees
nothing else of the body. Six rules hold for every row:

- **Several places.** An operand that may be one of several places, as `a ?? b`, a `switch` and an
  `as` over them are, is a use of each of them, made at the step of what takes it. After a join a
  move or a Grant made on one path counts on every path, so judging each place loses nothing.
- **`?.`.** The uses of the access are made on every path. Where the receiver is `void` nothing
  runs, and a use counted there refuses nothing the join after it would not refuse.
- **What ends a Grant** is one of three things: the name it was made to (a Lease local, a pattern
  variable or a `with` binding), the local a task is bound to, or the step itself, for a call that
  returns.
- **The destination's type.** A row that hands an Owned_Value to a destination reads the
  destination's declared type from the model: the parameter's, the local's, the field's, the
  return's or the element's. A destination of an Ordinary_Type has no Tier, and the use is refused
  (Requirement 2) whether or not the model put a conversion node in between.
- **Every call reads context.** Each row that runs a member's body makes one more argument for
  each context value that member reads: a method call, a construction, an accessor, an operator, a
  conversion, and a `Clone()` or a `Drop()` the compiler inserts (Requirement 20.2). The
  `InvocationExpression` row says it once; it holds for all of them.
- **An End is a call.** Where a value whose type has a `Drop()` ends, that `Drop()` runs, and the
  End makes the uses a call of it makes.

#### The steps the walk needs

The walk stands on `Flow/`, so every use is attached to a step of the body's `FlowGraph`. A use is
attached to the `Evaluate` step of the node whose operation makes it, unless a table below names
another step. Today's graph has no step at nine points where one is needed. `FlowGraphBuilder` gains
two step kinds for them, `Run` and `End`. It changes no step it emits today, so the rules that
replay the graph now see the same steps in the same order.

`Run` carries a node whose operation runs before steps that follow it in the graph:

| `Run` carries | Emitted | The uses attached to it |
|---|---|---|
| a `NewExpression` that has initializer entries | after its arguments' steps, before its entries' | the construction call. Each entry's assignment stays on the entry's own step |
| an `IsPatternExpression`, a `SwitchExpression` | after the scrutinee's steps, before any step of a pattern | the Read of the test |
| a `PropertySubpattern`, a `ListPatternElement`, an element of a `TuplePattern` | before the steps of the pattern it holds | the member read: a field Read or an accessor call on the scrutinee |
| a `CompoundAssignmentExpression` | after the steps of its target's parts, before its value's | the Read of the target. Its `Evaluate` step is the Write |
| a `WithBlockStatement` | after its value's steps, before its binding's `Introduce` | the installation |

`End` carries a node, and says that what the node scoped ends on this path:

| `End` carries | Emitted | What ends |
|---|---|---|
| an `ExpressionStatement` | after its expression's steps | its untaken temporaries, and the names of the patterns in it |
| the condition of an `IfStatement`, a `WhileStatement` or a `ForStatement` | at the head of each of the condition's two exits | the condition's untaken temporaries |
| an `IfStatement`, a `WhileStatement` or a `ForStatement` | at the head of the exit taken when its condition is false; at the end of the branch or body taken when it is true, which for a `ForStatement` is after its step expressions; and on each early exit from that branch or body, after the `Leave` of the branch's or body's own block and before the `Leave` of any block outside the statement | the names of the patterns in its condition |
| a `SwitchArm` | after its result's steps; and at the head of the path where its guard fails | the names of its pattern and its guard |
| the root, when the root is an expression | after its steps | the owned parameters |

Every other end falls on a step the graph has today:

- a `Block`'s `Leave`, which is emitted on every way out of the block, first ends the Grants of
  the block's Discarded_Tasks, then ends what the block declared, in reverse order of declaration. The `Leave` of the root block then ends the owned
  parameters, in reverse order. The `Leave` of a `WithBlockStatement`'s body is the `with` exit;
- the `Declare` step of a declaration, the last `Introduce` of a deconstruction and the `Evaluate`
  of a `return` end the untaken temporaries of their own full expression and the names of the
  patterns in it;
- the `Evaluate` of the `return` that a `!` makes on failure first ends the temporaries its full
  expression has yielded and nothing has taken: the earlier operands, at every level, of the
  operations the `!` is inside.

A pattern's name is in scope where the binder puts it: the rest of its condition and the branch or
body that runs when the condition holds, the rest of its arm, or otherwise the rest of its
statement. `if (!(x is T n)) { } else { }` does not bring `n` into the `else` branch. A name from a
`for` loop's condition reaches the loop's body and its step expressions. Such a name was declared
before anything the branch or body declares, so it ends after them: its `End` follows the `Leave`
of the branch's own block on every way out.

A constructor has several roots: each chain argument, and its block. They are walked in that order,
each from the state the one before ended in, and the chain call's uses are made between the last
argument and the block. So a parameter the chain moved is Moved in the block. A field of `this`
before its first assignment is definite assignment's to judge, not the check's (Requirement 21.1):
the check gives it no state, so one mistake is reported once, by that analysis.

### 4. One walk

`Flow/`'s solver walks the body's flow graph. Its value at a point holds, for each Place, whether it
was moved, and which Grants are outstanding: each Grant's Tier and what ends it. Two paths join by
keeping the moves and the Grants of both. At each step the walk looks each use up in the tables,
reports a refusal, and applies the use. A refused use is not applied: the Place keeps the state it
had, so one mistake is reported once. Two uses of one call that refuse each other are reported
once, at the later operand, naming the earlier.

Once every Tier is known, the check is one walk. Inference runs the walk more than once:

- a local declared from a construction or an `owned` result is `owned`, with nothing to infer. So
  is a local declared with no initializer, which is Moved until it is assigned;
- the Tier of any other `var` local (Requirement 13) is the first Tier in the order that its source
  can grant and under which the walk refuses no use that the declaration causes. A declaration
  causes a refusal when the Grant or the Move it made is the reason, or when the refused use is
  made through its local. A refusal with any other reason does not count;
- the inferred locals of a body are solved together (owned-fields Requirement 18.12). Each starts
  at its first Tier. The walk runs. Of the declarations that caused a refusal, the first in source
  order has its local lowered one Tier, and the walk runs again. Each run lowers one local and a
  local has four Tiers, so it ends. A local that is refused under `readonly ref` too has no Tier,
  and that refusal is what Requirement 13.2 reports;
- a local declared from an operand that may be one of several places takes a Tier that each of
  them can grant;
- a member's level on `this` is collected from the same uses (part 2).

One judgment is made where a type argument is supplied, not at the call: whether a call through a
constraint would run a default implementation on an owned receiver (Requirement 2.3). The receiver's
type is known only there.

### What each requirement becomes

| Requirement | In the check |
|---|---|
| 2 | a destination with no Tier has no action, so the use is refused |
| 6.5 | a Move from a Lease's name is a `Clone()` call |
| 7 | the Borrow and Slot Borrow columns; a `borrowed` struct argument is a `Clone()` call, and a `linear` or `affine` struct is lent in place |
| 8 | Replace on a Live owning slot |
| 9 | the Move column says no for a field and for a `borrowed ref` holder |
| 10 | a grant to a name; `is owned` is a Move |
| 11 | a .NET parameter is a Move; a .NET member has no level on `this`, so the call is refused |
| 12 and 20 | the length of a grant; a read from context is one more argument |
| 13 | the first Tier the walk accepts |
| 19 | End runs the drop of the member the union holds |

Requirements 1, 3, 4 and 5 are judged at declarations and are not part of the check.

Some criteria in the requirements above are not the check's either. Each has another owner, and
none of them is a second ownership analysis of a body:

| Criterion | Owner |
|---|---|
| 2.3, 20.3, 20.7, and a filler that needs a higher level than its abstract member (21.6) | declaration rules over the signatures the pass built |
| 6.2, that an ordinary `Clone()` returns a Fresh value | the signature pass, which proves "every return is Fresh" |
| 7.3 and 8.9, what the caller forgets after a slot is written | the refinement analysis |
| 8.4, 8.7 and 8.8, that an exchange's operands are distinct, writable and defaultable | the binder's rule for the exchange operators |
| 8.6, whether a value may end unconsumed where an exchange ends it | drop-semantics' discipline rules. The check says only where the value ends |
| 9.2, a field moved out inside the type's own `Drop()` | one more row of the holder table: `this` inside its own `Drop()` is the owner's row with Move allowed on its fields. Nothing ends `this` inside a member |
| 2.5, 12.3 and 20.6, captures | the uses table, over the nested body's own graph |

A task needs no rule of its own (Requirement 12.5), though a task is not an Owned_Value. The local
a task is bound to is a Place from its declaration to its await. Binding it makes the call's Grants
last until that local is awaited, and makes a Live View of the local itself for the same length.
Its uses are these actions: passing it as an argument is a Read; returning it, or storing it in a
field, a collection or a literal, is a Move; assigning it is a Replace; `ref` of it is a Slot
Borrow. The state table refuses the last three while the task holds a Grant. Requirement 12.5 also
refuses, for the local's whole life, assigning it, passing it by `ref`, aliasing it and capturing
it: those four are refusals in the rows for an assignment, an argument, a `ref` local and a
capture. A member's own signature says whether a call of it holds a Lease it read from context, so
"leaving a reading member's call" (Requirement 20.5) is the same Move, refused at the `return`. A
Discarded_Task has no local: its Grants last until its block's `Leave`.

### Reports, and what the emitter reads

A refusal has one of three reasons, and each is one diagnostic that main already has. The messages
are rewritten to name the Place, the action, and the reason:

| Reason | Diagnostic | It names |
|---|---|---|
| the Place, or a value it is reached through, was moved | `UseAfterMove` | the Place, and where it was moved |
| a Grant is outstanding | `LeaseViolation` | the Grant's Tier, its holder, and where it was made |
| the holder's Tier does not allow the action | `ThisTierInsufficient` for a receiver, `IncompatibleLend` otherwise | the holder, its Tier, and the Tier the use needs |

A refusal is reported at the operand. Requirement 13.2's error is reported at the use that refused
the local under `readonly ref`.

The check changes nothing in the model. Beside its reports it publishes two results, and the
lifetime plan and the emitter read them as the emitter reads the lifetime plan today:

- **for each body, an annotation:** the Tier inferred for each `var` local, and for each
  `CloneExpression` whether it is a `Clone()` call;
- **for each member, its signature:** its level on `this` and what it reads from context. The Tiers
  of its parameters and result are on its declaration already.

No lowering or emitter file asks the check a question about a use. Each of the emitter's ownership
questions is answered by one of those results, by a declaration, or by a type:

| The emitter asks | It reads |
|---|---|
| is a drop owed for this local, and is it a view or an owner | the local's Tier: written, or from the annotation |
| is this copy made | the annotation's answer for the `CloneExpression` |
| is a struct receiver passed by location; does a member consume `this`; does an async member keep `this` in a cell; which operands a lift evaluates | the called member's level on `this` |
| must a call in a synchronous context be settled where it stands (Requirement 12.2) | the callee's parameter Tiers, its level on `this` and what it reads from context: whether the call lends anything |
| how a `borrowed` argument is passed: by reference, by copy or by location | the parameter's Tier and the argument's type |
| where a value ends: at a scope's exit, where it is overwritten, or where a pattern takes it | the lifetime plan, which reads the Tiers above |

A `readonly ref` name of a struct is a view of the place, so it is a C# `ref readonly` local wherever
C# allows one. Where C# does not, the backend reports its own limit; the check has no part in it.

**Who places a `CloneExpression`.** The binder does, from declarations and types alone, and it asks
no analysis. It places one at a destination Requirement 6.5 names (a local written `owned`, a field
of an Owned_Value, an `owned` parameter, a parameter a .NET member declares) whose operand is not
Fresh by its own syntax and whose type can be cloned, and at a `borrowed` parameter of a struct type
that is lent by copy (Requirement 7.1). It places none at a `return`, at the value an exchange
stores, or at a local with no Tier written. The node marks a position where a copy may be made. The
check decides each one:

| The `CloneExpression` stands at | Its source is | The check's answer |
|---|---|---|
| a destination of Requirement 6.5 | a Lease name | a `Clone()` call; the source stays as it was |
| a destination of Requirement 6.5 | anything else: an owner's name, a temporary, a field | no call; the taking use moves the source, and the tables judge that Move |
| a `borrowed` struct parameter | a place | a `Clone()` call; the copy is lent for the call and ends with it |
| a `borrowed` struct parameter | a temporary | no call; the temporary is the copy |
| either | one of several places | a `Clone()` call when any of them needs one. It is then a Read of each of them, and none is moved |

`this` is a Lease name here unless its member writes `with owned`: a level is the least that every
use needs (Requirement 21.6), and the clone needs less than the move.

An operand at such a destination that the binder gave no `CloneExpression`, because its type cannot
be cloned, is a Move. From a Lease the holder table refuses it.

### Size, tests and what it replaces

The check is the two tables, the signature pass, the uses table, the walk and its reports, in
`Source/Mist/ProgramAnalysis/Ownership/`. The uses table may be split by node family to keep each
file under the repository's size limit. It stays one table with one entry point, and a file that
judges a statement's shape outside it is not part of the design.

- **Tier 1:** every cell of the two tables, every row of Requirement 21.4, each signature default of
  21.6, and the judgment of one use: a moved value and its fields, a lent field and its parent at
  any depth, siblings, and a place moved on one path and lent on another.
- **Tier 2, the walk over hand-built graphs:** a branch and a loop for each of 21.1's joins; pairs
  and triples of uses in one call (a value, its parent and its field, at each pair of Tiers); each
  grant length; the order at a scope's end and at an early exit; a task awaited on one path.
- **Tier 2, the uses table:** one hand-built body for each row.
- **Tier 2, the signature pass:** recursion across types, a getter with an inferred promise, a member
  that fills an abstract member at a higher level, and a local declared from `this`.
- **The emitter's tier:** the order of Requirement 21.7 is run-time behaviour, so it is proven where
  the code is emitted: a named place used when its call runs, a copyable value read where it is
  reached, an inserted `Clone()`, and the expansion of a compound assignment.
- No generated programs. `samples/Ownership` in `AllFeaturesV2` shows only that the programs in it
  are accepted.

On main it replaces the ownership flow rules (`OwnershipFlow.*`, 8 files and 2,064 lines) and the
rules beside them: `OwnershipAnalyzer`, `TierAnalyzer`, `OwnedDestinations`, `LocalOwnership`,
`ThisTiers` and `RefAliases`. Each is read once, then deleted, or kept only for what the declaration
rules need. No rule of the first ownership-v3 implementation is carried over.

The binder, the lifetime plan and the emitter call helpers that live inside those classes today.
The ones that answer a question about an expression's shape or about a type, and none about a use,
move to a home of their own before the classes go: what an expression is once its wrappers are
removed, which operands a `??` or a `switch` may yield, what a member's receiver is, whether a type
is a value. The lifetime plan reads the annotation where it reads `LocalOwnership.For` today.

The emitter changes in one place, for Requirement 21.7. Where a later operand of a call or an
assignment contains a call or an `await`, the emitter computes that operand into a temporary before
it reaches for an owned place named earlier. A compound assignment through an owned value is emitted as
its expansion, with the target's calls and indexes held in temporaries. Today it emits C#'s order, which reads the place first.

### Where this goes beyond the earlier text

These points in Requirements 6, 9, 12 and 21 follow from the rules above but were written nowhere
before, or change a kept passage. Each is stated with its reason.

**1. Replace is refused while the place is lent (21.2).** A live view lets the owner change the
object. Storing a different object would end the one the viewer still holds. The same holds for an
owned field under a live view of its parent, which ownership-system Requirement 4.6 used to count as
a write.

```mist
var g = new Gauge(1);

// g is LentReadonly until r's scope ends.
readonly ref Gauge r = g;

// Allowed: the owner may change the object under a live view.
g.V = 5;

// Refused: this would end the Gauge that r still views.
g = new Gauge(2);
```

**2. The End and Slot Borrow columns, joins, and the order at a scope's end (21.1, 21.2, 21.8).**
Ownership-v2's table had six actions and one state per variable. A value moved on one path and lent
on another must pass both rows. At a scope's end what it declared ends in reverse order of
declaration, the order drop-semantics already gives drops, so a Lease name ends before the value it
was declared from.

**3. A narrowing with `as` yields the same value where it succeeds (21.11).** A move through it
moves the operand whether or not the test succeeds. `a is owned Dog d` moves only on a match (Requirement 10.3), and is
the form to use when the value must survive a failed test.

```mist
// Animal and Dog are owned classes, and Dog extends Animal.
var a = MakeAnimal();

// a is Moved here. When it is not a Dog, the Animal ends here.
owned Dog? d = a as Dog;
```

**4. A member's level (21.6).**
- It counts every use of `this`, not only a use of a field: `this` passed, matched or installed.
- It is never less than `readonly ref`, so a member that touches no field still cannot be called on
  a moved value.
- Inside a constructor `this` is used at `borrowed`, so a constructor cannot move the object it is
  building into another owner.
- For a method the level decides what a Lease may call. The older rule, that a Lease reaches only
  readonly members, no longer applies to methods.

**5. An abstract member with no clause needs `borrowed` (21.6).** It has no body to prove a level
from. A member that fills it may not need more than it states. Requirement 6.8 has Standard write
the level on `IClonable<T>.Clone()`, so that a clone can be taken through a `frozen` or
`readonly ref` Lease. A `Clone()` of an owned type that changes its receiver then no longer fills
`IClonable<T>`. The level is not a purity promise: a `Clone()` that counts its calls in a static
still fills it, and an ordinary type's members have no level, so the banked `Clone()` bodies of
`samples/NewtypeClones` are unaffected.

```mist
public abstract IClonable<T>
{
    T Clone() with readonly ref;
}
```

**6. No bare `ref` alias reaches into an owned value (9.4).** A `ref` local and a `ref` return are
both refused there. The earlier text judged a `ref` local as the location it named, which is unsound
once that location's owner is replaced. A bare `ref` argument that names a copyable field is a Borrow
of that field for the call, and a `readonly ref` alias of one is a Live View of it.

```mist
public owned class Counter
{
    public int Count;

    // Refused at the return.
    public ref int Slot()
    {
        return ref this.Count;
    }
}

static void Run()
{
    var c = new Counter();

    // Refused: r would keep naming this Counter's storage after c is replaced.
    ref int r = c.Count;
}
```

**7. A task that holds a Lease stays in that Lease's scope (12.5, 12.6).** Requirement 20.5 says
this for a Lease read from context. A Lease passed as an argument is the same case. The call is awaited
directly, or its result is bound to a local declared for it. That local is not assigned again,
passed by `ref`, aliased or captured, and only an await in the member's own body ends the Lease.

```mist
// Refused: the task holds c, and c's Lease ends when Later returns.
static Task<int> Later(frozen Conn c)
{
    return async Use(c);
}
```

**8. Where a clone is inserted (6.5, 21.9).** Only into the destinations ownership-v2 Requirement 6.9
names. A local declared without a Tier from a Lease is a Lease, never a clone. An `owned` return of a
Lease is written with `Clone()`. An inserted `Clone()` runs when the call that takes it runs.

**9. A getter's readonly promise sets its level (21.5, 21.6).** A getter that keeps a readonly
promise needs `readonly ref`, whether the promise is written or proven from the getter's own body.
Purity Requirement 3 said a promise costs an ordinary caller nothing; for an accessor of an owned type
it now decides what the caller needs.

- An abstract member has no body, so only a promise it writes counts.
- A getter whose body uses `this` at more than `readonly ref`, such as one that lends a field
  `frozen`, needs `borrowed`. If it writes the promise instead, that line of its body is refused.

```mist
public owned class Probe
{
    public int V;

    // Proven readonly from its own body: needs readonly ref.
    public int Twice
    {
        get
        {
            return this.V * 2;
        }
    }
}
```

**10. A Lease name is bound once (21.9).** That was already so for `frozen`, `readonly ref` and a
`with` binding. It now holds for `borrowed` too, a local or a parameter. A Lease then has one source
and lasts exactly its name's scope. One consequence: no loop can walk an owned linked structure
through a Lease, because the cursor cannot advance. Recursion does it, and so does the consuming
form `while (cur is owned Node n)`.

```mist
var a = new Gauge(1);
var b = new Gauge(2);

// a is LentRef until y's scope ends.
borrowed var y = a;

// Refused: a Lease name is not assigned again.
y = b;
```

**11. A compound assignment is its expansion (21.7).** Flow-sensitive-refinement-inference
Requirement 8.2 fixed the element a compound target names before the value ran. With an owned value
on the way to the target, that would write into a value the right side has ended. So the store finds
the place again, as a plain assignment does. The target's calls and index expressions still run once.

```mist
// Reads V of the Gauge h.Inner holds now.
// Tune(h) then leaves a new Gauge in h.Inner.
// The store writes V of that new Gauge.
h.Inner.V += Tune(h);
```

**12. A copyable field is a place of its own (21.4, 21.10).** Reading or writing it is a use of that
field, so a lent sibling does not refuse it. A member called on a struct held in a field runs on the
field in place: it is a Write of the field unless the member cannot change its receiver, because it
keeps a readonly promise or because .NET declares it or its struct `readonly`. A call on a
reference held in a field only reads the field.

```mist
public struct Vec
{
    public int X;

    // Changes its own value: not readonly.
    public void Inc()
    {
        this.X = this.X + 1;
    }
}

public owned class Rig
{
    public Vec Pos;
}

static void Poke(frozen Rig r)
{
    // Refused: a Write of r.Pos, and r is frozen.
    r.Pos.Inc();
}
```

**13. Smaller statements that are also new.** Each is one line in the requirements:

- a field of `this` before its first assignment is definite assignment's to judge, and a field is
  Moved only inside its type's own `Drop()` (21.1, 21.10);
- a temporary is owned by the full expression that yields it and ends with it (Glossary);
- a pattern variable's scope starts at the match, and a matched `is owned` whose branch does not run
  ends its value at the end of the condition (10.3, 21.8);
- a local function and an extension member have a level on `this` as a method does (21.6);
- installing a value with `with` needs it Live, a Slot Borrow of it is refused inside the scope, and
  the holder of a value with a `Drop()` is Moved after it (20.1);
- a swap's two locations may not be reached through each other (8.3);
- what a scope declared ends in reverse order of declaration, with a task awaited before anything it
  still holds a Grant from (21.8);
- a newtype conversion of an owned value is judged as the copy it is, and a result through a
  constraint bound to an owned type is `owned` (21.11, 21.5).

**14. What an implementer's reading asked, and the answer the text now gives.** Each closes a place
where the text forced a guess. None changes a ruling:

- an operand that may be one of several places, as `a ?? b` is, is a use of each of them (21.7).
  The one program this refuses that a path-by-path reading would accept moves the left operand
  inside the right one;
- inside a `with` scope the holder's name and the binding both use the installed value as a
  `borrowed` holder does, and a value with no `Drop()` goes back to its holder at the exit (20.1,
  21.3). This is the "scope owner with borrowed access" drop-semantics Requirement 5.9 allows;
- a struct receiver is lent in place at the member's level, and a `borrowed` name of a struct holds
  its own copy and uses it as `borrowed` (7.1, 7.2);
- on an Owned_Type that is neither linear nor affine, `Drop()` is an ordinary member (21.6);
- a local declared with no initializer is `owned` (21.9), and a Lease is not declared from a field
  of a temporary (21.9);
- from a Lease of a tuple, a deconstruction's names are Leases of its elements (10.5);
- a bare `ref` argument that names a location holding an Owned_Value is refused (9.4), as
  ownership-v2 Requirement 9.9 already had it;
- moving an enclosing owned local into an async block is refused, since only a Lease argument is
  allowed there (12.3);
- a call statement whose task nothing takes holds its Grants until its block exits, which is where
  structured-concurrency Requirement 6.1 awaits it (12.5);
- a member that returns `ref` is not called with a `ref` argument that names a copyable field of an
  owned value, nor on such a field: its result could name the field after the call (9.4);
- a struct held in a field is lent to a task that a call on it produces, until the await (21.4);
- a member of a .NET struct that .NET declares `readonly` only reads the field it is called on, and
  so does any call on a reference held in a field (21.4);
- a lambda or a local function that uses `this`, made into a function value, captures `this` (21.6);
- `x is owned T` with no name moves `x`, and the value ends with the pattern's scope (10.3);
- an assignment of an owned value, used as an operand, stands for its target (the node table);
- a task is bound by a declaration whose whole initializer is the call (12.5);
- a linear value inside a union is not passed to .NET either, and a tuple element is not moved out
  (11.1, 9.1);
- a pattern outside a condition lasts for the rest of its statement, and one in a condition lasts
  for the branch that runs when the condition holds, which is where the binder puts the name
  (21.8).

## Where the rules live

| Requirement | Stage | Notes |
|---|---|---|
| 1, 3, 4, 5 | Stage 5 declaration rules | Owned-type and Copyable_Value judgments, inheritance, Tiers on ordinary types, the field rule, the generic-argument rule. `ConstraintResolver` already resolves `where T : owned`. |
| 2, 9, 10, 11, 12, 13, 20, 21 | Stage 5, the ownership check (`ProgramAnalysis/Ownership/`) | Every use of an owned value inside a body: hand-outs, moves out of slots, pattern leases, .NET calls, async and context leases, local inference |
| 6 | ProgramModel construction (`CloneDerivation`), Stage 5 | Clone's owned return, the Fresh check on ordinary `Clone()` bodies, purity's use of it (`PurityJudge`, `Origins.OfClone`) |
| 7 | Grammar (`borrowed ref` specifier, the `ref borrowed` refusal), Stage 5 | The Owning_Slot check, struct lending, fact invalidation at the call |
| 8 | Grammar (tokens and productions), ProgramModel, emitter | Lowered as the table above shows |
| 10.3 | Grammar (the `MovingTypePattern` alternative of `PrimaryPattern`) | `is owned T x` |
| 19 | Stage 5 lifetimes (`Flow/Lifetime*`, `DisciplineAnalyzer`), emitter drop insertion | A union-typed local, parameter or field is dropped by the member it holds; a move elides the drop |

Diagnostic numbers are minted when each rule is implemented, from the next free number at that time.
MIST0486 (`OwnedValueShared`, the hand-out refusal of Requirement 2) and MIST0506 (`NotClonable`)
are on main. The runtime-dependent-values branch mints MIST0486 to MIST0504 and MIST0506 for its own
diagnostics, so the two numbers that collide are re-minted when that branch merges.

## Testing

Each refusal is owned by the rule that reports it, and is proven at that rule's tier:

- Tier 1 against the decision. For the ownership check that is the two tables, the action each
  position is, and each signature default ("The ownership check" above);
- Tier 2 for rules that walk a body: the ownership check's walk over hand-built bodies, and the
  Fresh check on `Clone()`.

The exchange operators' lowering order is proven at the emitter's tier. `samples/Ownership` banks the
observable behaviour once it is implemented (Requirement 17.4). No new Tier 5 or Tier 6 test is needed
beyond that sample.
