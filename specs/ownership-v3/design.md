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

The exemption has one limit (Requirement 1.12). A `borrowed`, `frozen` or `readonly ref` name of a
Mutable_Owned_Struct is a Lease of its lender even when the struct is a Copyable_Value. The lender is
held and the Lease is judged as any Lease is. With no Tier the value is still a copy.

A union or tuple with such a struct among its members is a Lendable_Composite (Requirement 4.4). It
is given the standing the struct has on its own: an Owned_Type, so that `borrowed` and `frozen` can be
written on it, whose values are never Owned_Values. The second half is what keeps `(Gauge, List<int>)`
and `Gauge | Box` usable with no keyword. Neither is Unchangeable, so as plain Owned_Types they would
be Owned_Values: every parameter of one would need a Tier and a `List` could not hold one. Where an
Owned_Type would hold the composite, the other members are judged as well, since that owner's promise
covers everything it holds. `readonly ref` is left as the alias it is on an Ordinary_Type, because a
program may assign the lender while such an alias lives.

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

An owned struct, linear or not, is never copied to make an object borrow: the lent name denotes the
lender's value. Struct `this` is the receiver's location for the same reason. The spelling follows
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
in ref-parameters' sense, so `a[i] :=: a[j]` works on an `int[]`. For `=:`, Requirement 8.5 also
admits an auto-property whose accessors name the same backing slot. The declaration supplies
the slot and the access checks, so the emitter exchanges the stored value and its state as it
would for a field.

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
an owned `List<owned int>` alongside ordinary `List<int>`, and a `Result` with an owned payload become
possible. Gaps G1 to G3 are exactly what that work restores. Requirement 14.2 makes their probes acceptance criteria of that spec.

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
  on `this` counts at the called member's level, read from that member's signature. A local or a
  pattern name declared from `this` or from one of its fields counts at the level that name's own
  uses need, which cuts the circle between a name's Tier and the member's level. `this` at a
  position where the binder placed a `CloneExpression` counts at `Clone()`'s level: the clone needs
  less than the move, and the level is the least.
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
  linear or affine receiver, and needs `borrowed` on any other type. Each reads from context what the members it calls read.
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
| a compound assignment, `++` or `--` | its expansion. A Copyable_Value target: Read of the target where it is reached; the uses of the value; then Write of the target, looked up again. An Owned_Value target: the uses of the value; the operator's call, which uses the target by its parameter's Tier; then, once that call has returned, the store |
| `:=:`, `:=`, `=:` | Replace of each location taken from, which must be Live. A swap makes its two together. A take reads and refills its source first. That the locations are distinct and that one is not reached through the other is the exchange shape rule's to judge, not a use |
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
| `??`, a `switch` arm | Read for the test. What takes the result uses each place the result may be |
| `??=` | Read for the test and a store on the absent path |
| `?.` | the uses of its unconditional form. The test is no use of its own: the access's use of the receiver covers it |
| a tuple literal | Move of each owned element |
| a temporary | End when the full expression that yields it has been evaluated, on every way out, unless something took it |
| an async block | at its creation, a Grant for each enclosing value, `this` among them, that its body takes as a Lease argument or reads from context, until the block's task is awaited. Any other use of an owned local, a Lease or `this` of the enclosing scope is refused (Requirement 12.3) |
| a `with` installation | a Move from the holder into the scope. Inside, the holder's name and the binding name the installed value at `borrowed`, so Move, Replace, End and Slot Borrow are refused. At the exit a value with a `Drop()` ends and its holder stays Moved; any other value goes back to its holder (Requirement 20.1). A `with` over a Lease is a Grant to the scope, and both names use the scope's Lease at the Grant's Tier (Requirement 20.8) |

A Move whose source is a Lease's own name is refused by the holder table. Where the binder placed a
`CloneExpression` over it, at a destination Requirement 6.5 names, it is a call of `Clone()`
instead, which runs when the call that takes the operand runs ("Who places a `CloneExpression`",
below). A conversion that names no function adds no use (Requirement 21.11).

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
| `MemberAccessExpression` with `?.` | as its unconditional form | the uses of its unconditional form, made on every path. The test is no use of its own: the access's use of the receiver covers it |
| `IndexExpression` | a temporary | an indexer call: the receiver at the accessor's level, each index by its Tier. An index from the end also calls the `Count` getter, and a range calls the count getter the binder recorded for it and then the slicing member: each is a call on the receiver at its own level. An array element is a copy: arrays hold no Owned_Value (Requirement 4.5) |
| `ElementReadExpression` | by what it reads: a `foreach` item is a temporary, new each iteration; an element of a deconstructed tuple is a place, that field of the tuple; an error value is a copy | none |
| `InvocationExpression` | a temporary when the result is `owned` | the receiver at the member's level on `this`, and a call that names an instance member with no receiver has `this` as its receiver. A receiver that is a copyable field is judged by Requirement 21.4's two rows for it, not by a level: a struct by whether the member can change it, anything else as a Read. A member that returns `ref` or `readonly ref` is refused such a receiver, and a `ref` argument that names such a field (Requirement 9.4); each argument by its Tier; one more argument for each context value the member reads (Requirement 20); for a local function, `this` at its level. A .NET member: each owned argument is a Move, a linear argument, an owned receiver and a result of an Owned_Value type are refused (Requirement 11). Each grant lasts until the call returns, or until its task is awaited. An await is a call of a task's `Drop()`: it ends the Grants keyed on the local it names. In a sync context the binder awaits a call at once, so its Grants end with it |
| `NewExpression`, `ObjectInitializerAssignment` | a temporary | each argument by its Tier, then each initializer entry in order, as an assignment to that member of the new value. An entry that names no member is a call of `Add` on the new value |
| `AsyncExpression` | a temporary: the task | the lifted call's uses, each lasting until the task is awaited (Requirement 12.6). The Grants are keyed on the local the task is bound to, and binding it also makes a Live View of that local until the await, so the local cannot be assigned, moved or lent by slot meanwhile (Requirement 12.5). What may take the task is the "pending task" rule below |
| `AsyncBlockExpression` | a temporary: the task | at creation, one Grant of each enclosing owned local, Lease or `this` that its body takes as a Lease argument, a receiver included, at the Tier the body needs of it, and one for each value it reads from context, until the task is awaited. Any other use of one of them in the body, a Move included, is refused (Requirement 12.3). Its body is walked as the "nested body" rule below states. The task is held as an `AsyncExpression`'s is |
| `LambdaExpression`, `FunctionReferenceExpression`, `MethodGroupExpression` | a copy: a function value | a capture of an owned local, a Lease or an owned receiver is refused (Requirements 2.5 and 20.6). An instance member named with no receiver captures `this`, and so does a lambda or a local function that has a level on `this` (Requirement 21.6). A lambda's body is walked as its own graph |
| `AssignmentExpression` | a copy when ordinary | If the result is used and is or contains an Owned_Value or a linear or affine value, refuse at the assignment. A discarded result is allowed. To an Owning_Slot: the value's use (a Move, or a `Clone()` call from a Lease name), then Replace of the target. To a copyable field: Write of that field. To a property or an indexer: a setter call. To a Lease name: refused (Requirement 21.9). `??=`: Read of the target for the test, then the assignment on the path where it is `void` |
| `CompoundAssignmentExpression` | a copy when ordinary | The same result-use refusal as the assignment row. Its expansion (Requirement 21.7). A Copyable_Value target: Read of the target where reached, the value's uses, then Write of the target looked up again. An Owned_Value target, whose operator is declared: the value's uses, then the operator's call, which uses the target by its parameter's Tier, then the store as an assignment's, judged after that call has returned |
| `SwapExpression` | none | Replace of each location, made together; each must be Live. That neither is reached through the other is the exchange shape rule's (Requirement 8.3): the row judges no shape |
| `ReplaceExpression` | a temporary: the old value | the value's use, a Move, then Replace of the slot, which must be Live. The value an exchange stores is no clone destination, so a Lease name is refused (Requirement 6.5) |
| `CloneExpression` | a temporary where it clones; else its operand | it marks a position where Requirement 6.5 or 6.6 may copy, and the check decides by the holder of the source. From a Lease name: a `Clone()` call, the source at `Clone()`'s level, a Live View that has ended when the taking call's own uses are judged. From an owner: no call, and the taking use moves the source. The node carries no decision: the answer is in the annotation ("Who places a `CloneExpression`"). `CopiesOwnedFields` and `IsLifted` say which copy the emitter writes, and change nothing here |
| `ImplicitConversionExpression`, `CastExpression` | its operand when it names no function; else a temporary | a declared operator: a call, the operand by its parameter's Tier. A newtype conversion, which is one whose operator the compiler made for a newtype: a copy, judged as Requirement 21.11 states. A conversion of an Owned_Value to an Ordinary_Type: refused (Requirement 2). A conditional cast runs a test, and is a Read of its operand as `as` is |
| `AsExpression` | its operand | Read of the operand, for the test. An identity or a widening runs no test, and is no Read |
| `ResultIdentityExpression`, `SpreadExpression` | its operand | none |
| `ResultPropagationExpression` | its operand's payload | Read of the operand for the test; on failure, an early exit from every scope it leaves (Requirement 21.8) |
| `ResultConstructionExpression` | a copy | the payload operand's use by its type: Read of a Copyable_Value, Move of an Owned_Value. The row refuses nothing: the type-argument rule refuses an Owned_Value payload type where the `Result` type is closed (Requirement 5.2, Gap G2) |
| `CoalesceExpression` | each of its two operands | Read of the left operand, for the test |
| `SwitchExpression`, `SwitchArm` | each arm's result. A result that is a place reached through one of the arm's own names stands for what that name was bound to: under a name the pattern lent, the same place under the scrutinee, and where the scrutinee is a selection of no one place, a Lease of each place it may be, so a Move of it is a Move of the name (Requirements 10.1 and 21.3); under a name that owns its value, a temporary, which the arm hands on to the full expression where it would have ended it | for each arm: Read of the scrutinee for its test, then its pattern's row, with the guard and the result inside the pattern's scope. After an arm written `owned` whose guard can fail, the flow graph carries the Move along its guard-failure path to the next arm: a test or binding of the scrutinee is refused, and a discard makes no Read. A guard known not to fail has no such path |
| `IsPatternExpression` | a copy | Read of the scrutinee; then the pattern's row |
| `BinaryExpression`, `UnaryExpression` | a copy, or a temporary from a declared operator | a declared operator: a call, each operand by its Tier. A comparison of an Owned_Value with `void` or with another: Read of each. Built-in arithmetic: none |
| `TupleLiteralExpression` | a temporary when an element is an Owned_Value | Move of each owned element into the tuple. A tuple literal is no clone destination, so a Lease name is refused (Requirement 6.5) |
| `ArrayLiteralExpression`, `AnonymousObjectExpression` | a copy | an Owned_Value element goes to a destination with no Tier: refused (Requirements 2 and 4.5) |
| `InterpolatedStringExpression`, `InterpolatedStringHole`, `InterpolatedStringText` | a copy | an Owned_Value in a hole is a .NET member called on an owned receiver: refused (Requirement 11.2) |
| `DefaultExpression` | a temporary | none |
| `ArrayCreationExpression`, `StackallocExpression`, `RangeExpression`, `LiteralExpression`, `RegexLiteralExpression`, `VoidLiteralExpression`, `TypeLiteralExpression`, `TypeReferenceExpression`, `NamespaceReferenceExpression`, `MethodReferenceExpression` | a copy or none | none |
| `ErrorExpression`, `UnresolvedExpression`, `UnboundLambdaExpression`, `UnboundContextualExpression` | none | none: an earlier stage reported them. The children of an `ErrorExpression` are still walked |
| `LocalDeclarationStatement` | | with `owned`, or from a construction or an `owned` result: the initializer's use, a Move or a `Clone()` call. With a Lease Tier: a Grant to the name, to the end of its scope. A Lease of a class type declared from a temporary, from a field of one, or from a value nothing owns is refused (Requirement 21.9). With no Tier, from another Place: the Tier Requirement 13 infers. With no initializer: an owner holds nothing until it is assigned, and a Lease local is refused. Reading it before then is definite assignment's to refuse, as a field of `this` in a constructor is, so the row gives it no mark of its own and one mistake is reported once. A `ref` local that names a location holding an Owned_Value, or a field of one, is refused; a `readonly ref` local that names a copyable field of one is a Live View of that field, to the end of its scope (Requirement 9.4). A local of an Ordinary_Type declared from an Owned_Value is refused (Requirement 2) |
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
| `TypeTestPattern` | | with a name, over a place: a Grant to it from the scrutinee, at the Tier Requirement 10.1 gives. With a name, over a temporary: the name takes the temporary and owns it (Requirement 10.2). With `owned`: Move of the scrutinee at the match, into the name (Requirement 10.3); the binder refuses one that names no variable. An owned name's value ends where the pattern's scope ends. With neither `owned` nor a name: nothing beyond the Read of the test |
| `CatchAllPattern` | | with a name: as a `TypeTestPattern` with a name. A discard: none |
| `PropertyPattern`, `PropertySubpattern` | | each member read is a field Read or a getter call on the scrutinee. A subpattern that binds an Owned_Value member is refused (Requirement 10.4). A name for the whole scrutinee: as a `TypeTestPattern` with a name |
| `TuplePattern`, `ListPattern`, `ListPatternElement` | | each element read is a Read or an accessor call on the scrutinee. A list pattern first reads the length, and a slice element calls the slicing member. An element that tests and binds nothing is not read. An element pattern that binds an Owned_Value is refused (Requirement 10.4). A `TuplePattern` written `owned` moves the scrutinee as a `TypeTestPattern` does, and its name for the whole scrutinee is as a `TypeTestPattern`'s name |
| `ComparisonPattern`, `RegexPattern` | | none: they compare copies |
| `ConjunctionPattern`, `DisjunctionPattern`, `NegatedPattern` | | the rows of their operands |

An awaited task has no node of its own. Wherever a task is awaited, by an explicit `await`, by its
`Drop()` or by the await a scope's end inserts, the Grants it holds end.

A row is handed its node, and may ask which node takes it, which statement it is in, which root of
its member that is, and where a local it names is declared. It sees nothing else of the body. A name's holder is its Tier: the one
written, the one Requirement 13 infers, or, for a binding of the member's own `with` clause, the
Tier the member's signature gives that context read. Eight rules hold for every row:

- **Several places.** An operand that may be one of several places, as `a ?? b`, a `switch` and an
  `as` over them are, is a use of each of them, made at the step of what takes it. After a join a
  move or a Grant made on one path counts on every path, so judging each place loses nothing.
- **`?.`.** The uses of the access are made on every path. Where the receiver is `void` nothing
  runs, and a use counted there refuses nothing the join after it would not refuse. The test makes
  no use of its own.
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
- **An End is a call.** Where a value whose type has a `Drop()` ends, that `Drop()` runs. The End
  is itself the use of the Place, and the call adds what `Drop()` reads from context ("The steps
  the walk needs").
- **A pending task.** A call whose task is not awaited at once yields a pending task: an
  `AsyncExpression`, an `AsyncBlockExpression`, and a call of an async member in an async context.
  Where that task holds a Grant, one of three things takes it: an `await`; a declaration whose
  whole initializer it is, which binds it to that local; or an expression statement, which makes it
  a Discarded_Task that holds its Grants until its block's `Leave`. Any other taker, a `return` and
  an argument among them, is refused (Requirement 12.5). A task that holds no Grant is a value like
  any other.
- **A nested body.** A lambda, a local function and an async block are each walked as their own
  graph, from a state in which every enclosing Place the body names, `this` among them, is Live.
  What the body needs of each is part of its signature, found as a member's level on `this` is: the
  least Tier that every use of it there needs.
  - In a lambda or a local function, needing anything of an enclosing owned local or Lease is a
    capture, and is refused (Requirements 2.5 and 20.6). What a local function needs of `this` is
    its level, used at each call of it. A lambda that needs `this` captures it.
  - In an async block the one use allowed of an enclosing owned local, a Lease or `this` is as a
    Lease argument, a receiver included (Requirements 12.3 and 12.6). The block's task holds one
    Grant of each, at the Tier the body needs, from the block's creation to its await. Its Grant of
    `this` counts toward the enclosing member's level.

#### The steps the walk needs

The walk stands on `Flow/`, so every use is attached to a step of the body's `FlowGraph`. A use is
attached to the `Evaluate` step of the node whose operation makes it, unless a table below names
another step. A statement that has no `Evaluate` step puts its uses on the step it does have: a
`LocalDeclarationStatement` on its `Declare`, a `TupleDeconstructionStatement` on its `Introduce`
steps with the use of the whole tuple on the first, a `WithBlockStatement` on its `Run`.

Today's graph has no step at several points where one is needed. `FlowGraphBuilder` gains two step
kinds for them, `Run` and `End`. It changes no step it emits today, so the rules that replay the
graph now see the same steps in the same order.

`Run` carries a node whose operation runs before steps that follow it in the graph:

| `Run` carries | Emitted | The uses attached to it |
|---|---|---|
| a `NewExpression` that has initializer entries | after its arguments' steps, before its entries' | the construction call. Each entry's assignment stays on the entry's own step |
| an `IsPatternExpression` | after the scrutinee's steps, before any step of its pattern | the Read of the test |
| a `SwitchArm` | on the path that reaches the arm, before any step of its pattern | the Read of that arm's test. Each arm tests the scrutinee again, so a scrutinee an earlier arm moved is refused here. An arm whose pattern is a discard tests nothing and makes no Read, so it may follow an arm that moved the scrutinee |
| a `ListPattern` | before the steps of its elements | the read of the length |
| a `PropertySubpattern`, an element of a `TuplePattern`, a `ListPatternElement` that tests or binds something | before the steps of the pattern it holds | the member read: a field Read or an accessor call on the scrutinee; for a slice, the call of the slicing member |
| a pattern written `owned` | on its matched path, before its `Bind` | the Move of the scrutinee (Requirement 10.3) |
| a `CompoundAssignmentExpression` | after the steps of its target's parts, before its value's | for a Copyable_Value target, the Read of the target. For an Owned_Value target, nothing: the operator's use of it is made when the operator runs |
| an `AssignmentExpression` written `??=` | after the steps of its target's parts, before the paths split | the Read of the target for the test. The store stays on the assignment's `Evaluate`, on the path where the target was `void` |
| a `WithBlockStatement` | after its value's steps, before its binding's `Introduce` | the installation |
| a `ForEachStatement` | after its collection's steps, before the first iteration | the `GetEnumerator()` call. The `MoveNext` and `Current` calls of each iteration are on that iteration's `Introduce` |

`End` carries a node, and says that what the node scoped ends on this path:

| `End` carries | Emitted | What ends |
|---|---|---|
| an `ExpressionStatement`; a step expression of a `ForStatement` | after its expression's steps | its untaken temporaries, and the names of the patterns in it |
| the condition of an `IfStatement`, a `WhileStatement` or a `ForStatement`; the guard of a `SwitchArm` | at the head of each of its two exits | its untaken temporaries |
| an `IfStatement`, a `WhileStatement` or a `ForStatement` | at the head of the exit taken when its condition is false, after the condition's own `End`; and at the end of the branch or body taken when it is true, after the `Leave` of that branch's own block, which for a `ForStatement` is after its step expressions | the names of the patterns in its condition |
| a `ForEachStatement` | at the head of the loop's exit | the enumerator |
| a `SwitchArm` | after its result's steps; and at the head of the path taken when the arm is not chosen, because its pattern or its guard failed | the names of its pattern and its guard |
| a root that is an expression | after its steps | its untaken temporaries and the names of the patterns in it. Where that root is a member's whole body, the owned parameters end after them. A chain argument and an initializer are not a member's body |

An early exit is a `return`, a `break`, or the return a failing `!` makes. It emits
the `End` of every scope in the table that it leaves, innermost first, each after the `Leave` of
the blocks inside that scope and before the `Leave` of any block outside it. So a `return` inside
the branch of an `if` whose condition binds a name ends that name after the branch's locals and
before the locals of the block that holds the `if`; and a `!` that fails inside a condition ends
the condition's temporaries and then the statement's names. Ending something twice does nothing the
second time, so an `End` at a loop's exit that a `break` also reaches is harmless.

Four placements follow from how the graph is built:

- a condition or a guard that is a literal has one exit that can be reached, so its `End` stands
  once, after its `Evaluate`. A `for` with no condition has no `End` for one;
- the `Run` of a `ListPattern` stands before the match is decided, so both outcomes pass it: the
  length is read either way;
- an element of a `TuplePattern` has no node of its own, and the pattern it holds may carry a
  `Run` itself. So an element's `Run` carries the element's position in its tuple, not the
  pattern;
- an early exit from inside a `foreach` loop's collection, or a `with` block's value, leaves no
  scope of that statement: its `Run` has not happened.

Every other end falls on a step the graph has today:

- a `Block`'s `Leave`, which is emitted on every way out of the block, first ends the Grants of
  the block's Discarded_Tasks, then ends what the block declared, in reverse order of declaration.
  The `Leave` of a member's root block then ends the owned parameters, in reverse order. The
  `Leave` of a `WithBlockStatement`'s body is the `with` exit;
- the `Declare` step of a declaration, the last `Introduce` of a deconstruction and the `Evaluate`
  of a `return` end the untaken temporaries of their own full expression and the names of the
  patterns in it;
- where a `!` fails inside a declaration, a deconstruction or a `return`, which have no `End` step,
  the `Evaluate` of the return it makes first ends the names of the patterns in that full
  expression and the temporaries it has yielded and nothing has taken: the earlier operands, at
  every level, of the operations the `!` is inside.

A Place has a state from the step that makes it to its End, and none before or after:

- it starts Live at the step that makes it: a local at its `Declare` or its `Introduce`, a pattern
  name at its `Bind`, a parameter and `this` where the first root starts, a temporary at the step
  of the expression that yields it, which for a `NewExpression` with initializer entries is its
  `Run`. Whatever state reached that step for the same Place is
  replaced. Round a loop's back edge that is the last iteration's, which is over: each pass of
  `while (k) { Sink(new Gauge(1)); }` makes a new temporary;
- an End removes the state. The tables above name what is dropped there, the untaken temporaries.
  The state of every temporary of the expression is removed with them, taken or not, and so is
  the state of a name whose value was moved on. An End the state table refuses, because a Grant
  is outstanding, is reported and removes the state too;
- so a second End finds no state and does nothing. A Place that has a state on only some of the
  paths into a join keeps it: the other paths never made it, as `a && F(new Gauge(1))` makes no
  `Gauge` when `a` is false.

A pattern's name is in scope where the binder puts it: the rest of its condition and the branch or
body that runs when the condition holds, the rest of its arm, or otherwise the rest of its
statement. `if (!(x is T n)) { } else { }` does not bring `n` into the `else` branch. A name from a
`for` loop's condition reaches the loop's body and its step expressions. Such a name was declared
before anything the branch or body declares, so it ends after them.

A step's uses are an ordered list of calls. The uses of one call are judged together (Requirement
21.7), and each call is judged in the state the call before it left. Most steps hold one call. These
hold more:

- an operand that is a `Clone()` call the check decided on: the clone, then the call that takes it;
- a compound assignment whose operator is declared: the operator call, then the store;
- a step that ends several things: each `End` in turn, in the order the tables above give;
- an `End` of a Place: the End itself is the use of the Place, and the state table lets it stand
  on a Place that was moved on some path, where it ends nothing. The `Drop()` that runs where the
  value is still held adds only what that member reads from context. It makes no second use of the
  Place.

A member has one or more roots. A method, an accessor, a lambda, a local function and an async
block have one: their block or their expression. A constructor has each chain argument and then its
block. They are walked in that order, each from the state the one before ended in, and the chain
call's uses are made between the last argument and the block. So a parameter the chain moved is
Moved in the block. A field or property initializer is a root of its own, walked alone from the
empty state: it can name no parameter or local of a constructor. Its value is stored in the field,
so the root's value is a Move into that field, and `Gauge B = this.A;` is refused as any move out
of a field is (Requirement 9.1). A field of `this` before its first assignment is definite
assignment's to judge, not the check's (Requirement 21.1): the check gives it no state, so one
mistake is reported once, by that analysis.

### 4. One walk

`Flow/`'s solver walks the body's flow graph. Its value at a point holds, for each Place, whether it
was moved, and which Grants are outstanding: each Grant's Tier and what ends it. Two paths join by
keeping the moves and the Grants of both. At each step the walk looks each use up in the tables,
reports a refusal, and applies the use. A refused use is not applied: the Place keeps the state it
had, so one mistake is reported once. Two uses of one call that refuse each other are reported
once, at the later operand, naming the earlier.

Because a refused use is not applied, a loop's entry is only ever added to from one pass to the
next, so the walk ends on every body, valid or not. Where several moves or Grants refuse one use,
the reason reported is the outermost moved value, then the Grant of the most restrictive Tier,
then the earliest in source order.

Once every Tier is known, the check is one walk. Inference runs the walk more than once:

- a local declared from a construction or an `owned` result is `owned`, with nothing to infer. So
  is a local declared with no initializer, which holds nothing until it is assigned;
- the Tier of any other local with no Tier written (Requirements 1.9 and 13) is the first Tier in
  the order `owned`, `borrowed`, `frozen`, `readonly ref` that its source can grant and under which
  the walk makes no refusal charged to it;
- a refusal is charged to one inferred local at most. Where its reason is a Move or a Grant that
  an inferred local's declaration made, it is charged to that local. Otherwise, where the refused
  use is made through an inferred local, it is charged to that one. Any other refusal is charged
  to none, and is reported as it stands;
- the inferred locals of a body are solved together (owned-fields Requirement 18.12). Each starts
  at the first Tier its source can grant. The walk runs. The first charged refusal in source order
  has its local lowered one Tier. A local is never above what its source can grant, so every local
  declared from the lowered one, directly or through others, is lowered with it as far as that
  takes. The walk runs again. Each run lowers a local and a local has four Tiers, so it ends;
- a local charged while at `readonly ref` has no Tier. That refusal is the first use in source
  order that is invalid under `readonly ref`, which is where Requirement 13.2 reports. The local
  stays at `readonly ref`, and its later refusals are charged to nothing;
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
| 6.5 | a Move from a Lease name is a `Clone()` call where the binder placed a `CloneExpression`, and is refused anywhere else |
| 7 | the Borrow and Slot Borrow columns; a `borrowed` struct argument, of any discipline, is lent in place |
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
| 8.2, 8.3, 8.4, 8.7 and 8.8, that an exchange's operands are locations, are distinct, are not reached through each other, and are writable and defaultable | one Stage 5 shape rule for the exchange operators, with the assignability and defaultability rules. They judge what the operands are, never a use |
| 8.6, whether a value may end unconsumed where an exchange ends it | drop-semantics' discipline rules. The check says only where the value ends |
| 9.2, a field moved out inside the type's own `Drop()` | one more row of the holder table: `this` inside its own `Drop()` is the owner's row with Move allowed on its own fields, and on no field of a value one of them holds. Nothing ends `this` inside a member |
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

A refusal has one of three reasons, and each is one diagnostic the catalogue holds. The messages
name the Place, the action, and the reason, and where a requirement states what a message says
(9.1, 20.9) it says that:

| Reason | Diagnostic | It names |
|---|---|---|
| the Place, or a value it is reached through, was moved | `UseAfterMove` | the Place, and where it was moved |
| a Grant is outstanding | `LeaseViolation` | the Grant's Tier, its holder, and where it was made |
| the holder's Tier does not allow the action | `ThisTierMismatch` for a receiver at a call; `ThisTierInsufficient` for a use of `this` that the member's own written level does not allow; `IncompatibleLend` otherwise | the holder, its Tier, and the Tier the use needs |

Where the holder's Tier is the reason and the catalogue has a narrower diagnostic for the action,
that one is used. A Write, Replace, Exchange or Slot Borrow of a field through a `frozen` or
`readonly ref` Lease is `WriteThroughReadingLease`.
A Move from a Lease name, which is a store, a `return` or a pass to where it could be kept, is
`LentReferenceEscapes`, and a Move out of a field is `MoveOutOfOwningSlot`, which names `:=` and
`=:` as Requirement 9.1 asks. A receiver's refusal at a call is `ThisTierMismatch`, a consuming
call on a name held `borrowed`, `frozen` or `readonly ref` among them. A consuming call on an
installed value, including through its pattern binding, uses `InstalledValueConsumed`. A consuming
call on a field or a `borrowed ref` name uses `MoveOutOfOwningSlot`.

A row's own refusal, one the node-kind table marks "refused", is reported with the diagnostic the
catalogue holds for the requirement the row names.

| Requirement | Diagnostic |
|---|---|
| 2: an Owned_Value handed to a destination with no Tier | `OwnedValueShared` |
| 2.5, 12.3 and 20.6: a capture by a lambda or a local function; a use inside an async block that is not a Lease argument | `CapturedBinding` |
| 6.5 and 6.6: an inserted owned-struct copy with no clone and a refused field copy | `NotClonable` |
| 7.4: a Slot Borrow of something that is no Owning_Slot | `NotAnOwningSlot` |
| 9.4: a bare `ref` to a location that holds an Owned_Value | `OwnedPassedByRef`, `ValuePassedByBareRef` |
| 10.3 and 10.4: a moving pattern on a value its holder may not move; an owned member bound by a pattern | `MovingPatternSourceNotOwner`, `OwnedMemberBoundByPattern` |
| 11: a .NET member on an owned receiver; an obligation passed to .NET; an owned result .NET cannot prove | `ClrMemberOnOwnedValue`, `ObligationPassedToClr`, `ClrResultUnproven` |
| 12.5: a pending task that holds a Grant, taken by anything but an await, its own declaration or a statement; and the local such a task is bound to, assigned, passed by `ref`, aliased or captured at any point of its life | `PendingTaskEscapes` |
| 13.2: no Tier fits | `NoTierFits` |
| 20.1: an installed value moved, replaced or lent by slot inside its scope | `InstalledValueConsumed` |
| 21.9: a Lease of a value nothing owns; an assignment to a Lease name | `LeaseOfUnownedValue`, `LeaseNameReassigned` |
| the `AssignmentExpression` and `CompoundAssignmentExpression` rows: a used result that is or contains an Owned_Value or a linear or affine value | `AssignmentValueUsed` |

The reports add the following descriptors. The frozen text or premise of the catalogued
diagnostic does not describe these cases.

| Added | Requirement | Previous diagnostic | Frozen text and where it fails |
|---|---|---|---|
| MIST0616 | 21.3, an operation without a specific report or lend target | MIST0230 `IncompatibleLend` | “Cannot pass {sourceKind} {source} to {targetKind} parameter '{parameter}'” names a parameter even when the operation takes none. |
| MIST0617 | 21.3 and 21.9, lending to a local or pattern binding | MIST0230 `IncompatibleLend` | “The argument is lent with less access than the parameter's discipline requires.” The destination is a binding. |
| MIST0618 | 21.3 and 21.6, an effective receiver tier with no written level or parameter | MIST0232 `ThisTierInsufficient` | “The method's 'with' clause declares one access tier to 'this', but the operations in its body need a higher one.” A method or accessor can have an effective receiver tier without a written clause. |
| MIST0619 | 11, an implicit foreign operation | MIST0596 `ClrMemberOnOwnedValue` | “Cannot call .NET member '{member}'” requires a selected member. Interpolation and a target-supplied list pattern may carry only the operation. |
| MIST0620 | 20.4 and 20.8, insufficient access for a context read | MIST0230 `IncompatibleLend` and MIST0229 `LeaseViolation` are the nearest holder reports | “The argument is lent with less access than the parameter's discipline requires.” “A lease of this variable is still outstanding, and the operation would conflict with the access the lease grants.” An installed holder may lack access before a grant exists, and the consumer reads from context. |
| MIST0621 | 2.1 and 2.2, an ordinary destination beyond named fields | MIST0486 `OwnedValueInNonOwningField`, the current number for the planned `OwnedValueShared` | “A non-owning field cannot retain a value held by an owned binding.” A parameter, local, result or literal can also be the destination. Merged into MIST0486 when the switch renames it `OwnedValueShared`. |
| MIST0622 | 21.9, assignment to a lease name | MIST0229 `LeaseViolation` | “A lease of this variable is still outstanding, and the operation would conflict with the access the lease grants.” Assignment to the lease name itself is refused even without an outstanding grant from it. |
| MIST0623 | 9.4, passing anything other than a named owned binding or owned field by bare reference: a lease, a slot borrow, a field through a reading lease, an owned receiver, an unnamed owned operand | MIST0509 `OwnedPassedByRef` | “'{name}' would no longer be its sole owner” needs a name, and its kind slot names only an owned binding or an owned field. “Lend it as 'borrowed' to change it in place, or pass it to an 'owned' parameter and take the replacement from an 'owned' return.” A reading lease grants neither remedy. |
| MIST0624 | 2.5, 12.3 and 20.6, capture of a receiver or context value | MIST0269 `CapturedBinding` | “Cannot capture {discipline} variable '{variable}'” requires a variable. A receiver selected by an expression or a value read from context can lack a variable to name. |
| MIST0625 | the `AssignmentExpression` and `CompoundAssignmentExpression` rows, a used result that is or contains an Owned_Value or a linear or affine value | MIST0508 `LentReferenceEscapes` is the nearest | “a {tier} reference is lent only until the scope it was given to ends, so it cannot be stored, returned or passed where it could be kept.” An assignment result grants no Lease, and the refusal applies even to an immediate read. |

`CapturedBinding` is reported by `EscapeAnalyzer` today, from the Tier
a local writes. The check reports it from the Tier a name has, written or inferred, and for
`this`. So at the switch-over `EscapeAnalyzer` keeps only the captures that are not ownership's: a
ref struct, and a `ref` or `readonly ref` local of a value that is not an Owned_Value. One routine
judges each capture.

A refusal is reported at the operand. Where two refusals are compared for which is first, source
order decides. A refusal at a `Leave` or an `End`, which has no operand, is reported where the
Place that ends was made, and names where the outstanding Grant was made. That is the declaration
of a local, a parameter or a pattern name, the binding in the `with` clause for an installed value,
and the expression that yields it for a temporary. Requirement
13.2's error is reported at the use that refused the local under `readonly ref` and takes the place of that refusal's step report.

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
| whether a struct receiver is lent by location, whether a member consumes `this`, and which operands a lift evaluates | the called member's level on `this` |
| does an emitted async member keep its receiver in a cell | the emitted C# signature's receiver-write fact and argument aliasing rules |
| must a call in a synchronous context be settled where it stands (Requirement 12.2) | the callee's parameter Tiers, its level on `this` and what it reads from context: whether the call lends anything |
| how a `borrowed` argument is passed | the parameter Tier, the selected lender and projections, and the emitted signature |
| does a conversion copy (Requirement 21.11) | the conversion operator's declaration |
| where a value ends: at a scope's exit, where it is overwritten, or where a pattern takes it | the lifetime plan, which reads the Tiers above |

C# argument transport also uses the backend's precomputed async-promotion result. A member written
synchronously in Mist can have an emitted async signature so it can finish dropped tasks without
blocking a thread. When the signature cannot carry a C# `ref`, plan how to reach the original
storage for the lifetime of the loan. Use the same plan for a written or promoted async member.

Start from `LenderStorage`. Record the root, projections, access rights, evaluation steps and
lifetime of each possible location. Distinguish an existing location, a genuine temporary
and a location the backend cannot represent. A choice records its selected branch. Compose
projections through choices without evaluating a selector twice.

For example, a switch between `T?` and `T` can be followed by `??` and a pattern. The optional
branch keeps its payload projection. The standalone branch keeps its own storage and is
logically present. Only an absent result evaluates the fallback. Narrowing or forwarding
to `borrowed T?` preserves the chosen location even when the arms use different representations.

Use a direct reference when legal. Across suspension retain safe roots, branch tags, receivers
and indices, then reconstruct the reference at use or share the owner's actual storage cell.
Preserve index and getter effects at their original evaluation points. A new cell holding
a copy can lose writes, and copying back only on successful return misses aliases and exceptions.
Failure to encode a location never makes that location a temporary.

Backend planning records receiver writes on the emitted C# signature. The C# receiver uses a cell
where writing through a copy would lose a change, or where a ref argument can alias the receiver.
Setters and indexers also retain the receiver location while their arguments are evaluated.
A `borrowed` level grants permission to write and can also be required when forwarding a receiver
to a borrowed parameter that only reads. The storage decision uses the prepared write fact while
the ownership level governs the loan. Ordinary structs have no ownership level on `this`, so
planning retains the C# receiver-storage analysis for them, including abstract defaults emitted
for a particular ordinary struct.

A `readonly ref` name of a struct is a view of the place, so it is a C# `ref readonly` local wherever
C# allows one. Where C# does not, the backend reports its own limit; the check has no part in it.

**Who places a `CloneExpression`.** The binder does, from declarations and types alone, and it asks
no analysis. It places one at a destination Requirement 6.5 names (a local written `owned`, a field
of an Owned_Value, an `owned` parameter, a parameter a .NET member declares) whose operand is not
Fresh by its own syntax and whose type can be cloned. It places none at a `return`, at a `borrowed`
parameter, at the value an exchange stores, or at a local with no Tier written. The node marks a position where a copy may be made. The
check decides each one:

| The `CloneExpression` stands at | Its source is | The check's answer |
|---|---|---|
| a destination of Requirement 6.5 | a Lease name | a `Clone()` call; the source stays as it was |
| a destination of Requirement 6.5 | anything else: an owner's name, a temporary, a field | no call; the taking use moves the source, and the tables judge that Move |
| a destination of Requirement 6.5 | one of several places | a `Clone()` call when any of them needs one. It is then a use of each of them at `Clone()`'s level, as the call's receiver, and none is moved |

`this` is a Lease name wherever its member's level is `borrowed`, `frozen` or `readonly ref`:
owned-fields Requirement 17.9 makes `this` the member's implicit parameter at that level, and the
binder places a `CloneExpression` on `this` at such a destination today. An inferred level counts
that position at `Clone()`'s level, since a level is the least that every use needs (Requirement
21.6). Where the level is `owned`, written or raised there by another use, `this` is the owner's
name and the answer is no call: `Sink(this)` moves it, as it moves an `owned` parameter.

An operand at such a destination that the binder gave no `CloneExpression`, because its type cannot
be cloned, is a Move. From a Lease the holder table refuses it. If the binder requests a struct
construction that copies its owned fields, the row reports `NotClonable` at the copy node when that
construction runs as a clone from a Lease (Requirement 6.6, criterion 5), the type's instantiation
cannot be cloned, and the field-copy judgment supplies a refusal. From its owner the copy is a move
of the source, so no clone runs and nothing is reported.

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
assignment contains a call, an `await`, an assignment or an exchange, the emitter computes that
operand into a temporary before it reaches for an owned place named earlier. Each of the four can
store a different value in that place, and C# would already have read the old one:
`Keep(a, a =: b)` must hand `Keep` the value `a` holds when `Keep` runs, not the one it replaced. A compound assignment through an owned value is emitted as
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
- a struct receiver is lent in place at the member's level, and a `borrowed`, `frozen` or
  `readonly ref` name of a struct denotes its lender's value (7.1, 7.2);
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
- `x is owned T` names its variable: with none, the binder refuses it, as the first
  implementation did (10.3);
- an assignment of an owned value, used as an operand, stands for its target (the node table);
- a task is bound by a declaration whose whole initializer is the call (12.5);
- a linear value inside a union is not passed to .NET either, and a tuple element is not moved out
  (11.1, 9.1);
- a pattern outside a condition lasts for the rest of its statement, and one in a condition lasts
  for the branch that runs when the condition holds, which is where the binder puts the name
  (21.8).

**15. What a second implementer's reading asked.** Again each closes a guess and none changes a
ruling:

- the binder places a `CloneExpression` from declarations and types alone, and only there can a
  Move from a Lease name become a `Clone()` call (6.5). A tuple literal, the value an exchange
  stores and a `return` are not such places;
- each arm of a `switch` tests the scrutinee again, so an arm reached after an earlier arm moved
  the scrutinee is refused (10.3, 10.6);
- an arm's result that is reached through the arm's own name stands for what the name was bound
  to, as a narrowing with `as` stands for its operand (point 3);
- the rule for a task that holds a Grant covers a plain call of an async member in an async
  context, not only a lifted one, and does not touch a task that holds nothing (12.5);
- `this` is one of the Leases an async block may use only as a Lease argument (12.3);
- a `?.` test is no use of its own, and a compound assignment through a declared operator stores
  after the operator's call has returned (21.7);
- a value that ends where it may already have been moved ends nothing on that path, so a value
  consumed in one branch needs no `else` (21.2);
- a refusal while inferring is charged to the declaration whose Move or Grant is its reason, and a
  local is never above what its source can grant, so lowering one lowers those declared from it
  (13);
- a field initializer's value is a Move into the field (9.1).

**16. What the check of those answers asked.** Three places still needed a statement:

- a Place has a state only from the step that makes it to its End, so each pass of a loop starts
  its locals and its temporaries over (21.1);
- `this` is a Lease name in a member whose level is not `owned`. Owned-fields Requirement 17.9
  makes it the member's implicit parameter, and the binder treats it so on main, so `Sink(this)`
  clones the receiver and does not consume it (6.5, 21.6);
- a capture is `CapturedBinding`, the diagnostic main reports for one, and the check is the one
  routine that judges a capture of an Owned_Value (2.5).

**17. What the exchange packets asked.** Three places:

- a take whose receiving location is reached through its source is refused for an Owned_Value
  (8.4). `cur.Next := cur;` fills `cur` with its default before it stores, so the store would find
  another location than the one written, or none: the reason Requirement 8.3 gives for a swap.
  `cur := cur.Next;` reaches the source through the receiver, reads it first, and is accepted. The
  exchange shape rule judges it. Its diagnostic is its own, since a take refuses one direction and
  the swap's message speaks of both;
- that a swap's two locations do not reach each other has one owner, the exchange shape rule. The
  uses table's row makes the two Replace uses and judges no shape (8.3);
- "reached only through a `borrowed ref` parameter" (8.2) needs no rule of its own. For an
  Owned_Value, Requirement 9.4 refuses a bare `ref` to its location and the holder table refuses
  a Replace through any Lease but `borrowed ref` and a `borrowed` name's fields. For an
  Ordinary_Type, Requirement 8.8 applies no ownership rule, so a `ref` parameter is an operand.

**18. What a review of the check's seam asked.** None of these changes a criterion. Each says how
the two tables, the walk and the rows carry one:

- **an exchange needs its location Live (8.7, 21.2).** An assignment may fill a Moved local, so
  Replace is allowed on Moved. An exchange may not. The tables carry it as an action of its own,
  Exchange, with Replace's cells and "no" in the Moved row. The rows for `:=:`, `:=` and `=:` make
  an Exchange where the table of node kinds says "Replace ... must be Live";
- **an operand that may be one place on two paths is one use of it (21.7).** `k switch { 0 => a,
  1 => b, _ => a }` taken by an `owned` parameter is a Move of `a` and a Move of `b`, not two Moves
  of `a` that refuse each other;
- **a row's own refusal comes out of the walk's judgment of its step**, beside the tables'
  refusals, so both are collected once, by the one replay;
- **two uses of one call that refuse each other** are reported as that pair and nothing else: the
  later use, and the earlier beside it. Which of the two would stop the other is not part of the
  report;
- **a `with` scope that names no binding (20.1, 20.8)** still has a Place for what it holds. No
  local stands for it, so the Place's root is the installation itself and carries the Tier the
  value is used at inside the scope. A name or a field path that the scope took resolves to that
  Place wherever it is written inside the scope, and every row that forms a Place asks for it;
- **a member's signature carries its readonly promise**, written or inferred, and a member of an
  ordinary struct has a signature for it. Requirement 21.4's row for a member called on a struct
  held in a field reads the promise there;
- **the local a task is bound to (12.5)** is refused an assignment, a `ref`, an alias and a
  capture for its whole life, the part after its await included. The tables have nothing left to
  refuse those with once the await ended the Grants, so the rows refuse them, and to do it a row
  may ask where a local is declared and what its initializer granted.

**19. What a review of the call rows asked.** Again none changes a criterion:

- **a taker of the value and a taker of the location (21.4, 21.7, 21.10).** A copyable field
  reached through an Owned_Value is a copy to whatever takes its value and a place to whatever
  takes its location: the target of a store, a `ref` argument or `ref` local, a member that runs
  on it in place. The seam has one function for each, and only the second makes a use of a copy;
- **a copyable field that is no struct is read where it is reached (21.7).** A member called on
  it uses nothing more, so `h.Label.Append(Consume(h))` reads `h.Label` before the move. Only a
  struct held in a field is used by the call, in place;
- **an inserted `Clone()` over one of several places (6.5)** uses each of them at `Clone()`'s
  level. The clone table said "Read of each", which would let a `Clone()` that needs `borrowed`
  run on a `frozen` name;
- **a call of a function value (2.1, 2.2, 5.2).** Its parameter types are Ordinary_Type
  destinations with no Tier, so an Owned_Value handed to one is refused as shared;
- **an argument is paired with its parameter as the binder paired it**, a value pack that is not
  last included (variadics Requirement 4.4);
- **awaiting a `ValueTask<T>` yields its owned result (5.4, 11.3).** The task's `Drop()` is an
  intrinsic whose contract the emitter supplies, not a .NET member whose result is unproven;
- **a task local "passed by `ref`" (12.5)** is one passed to any parameter that takes a
  reference: `ref`, `out`, `readonly ref` or `borrowed ref`;
- **an `as`, or a conversion that names no function, that yields a Copyable_Value** is a copy.
  Its operand was read for the test; nothing is moved or shared;
- **a member projected out of a spread** is the same place, and has the same signature, at every
  access: a field is keyed by the aggregate it is stored in and its position, and a property by
  its declaration;
- **a call may yield a value no expression stands for**: a `foreach`'s enumerator, the value a
  pattern's getter returns. The call says what its result is rooted at (the statement, the
  subpattern), and that root is the temporary's Place;
- **a range index reads the count** the binder recorded for it, then calls the slicing member.

**20. What the statement, pattern and nested rows asked.** None changes a criterion. Each is the
reading the rows now hold:

- **an expression that is a member's whole body is returned.** Where the member has a result, the
  `End` of that root first makes the uses a `return` of it makes: a Move, a Lease name refused, a
  `ref` result judged as a `ref` return is. Then its temporaries, its pattern names and the owned
  parameters end. `Engine Take() => this.Inner;` is refused as `return this.Inner;` is;
- **a temporary still lent where its full expression ends is refused there (12.5, 21.8).**
  `var t = Use(new Gauge(1));` lends a temporary to a task that outlives the statement, and
  nothing holds the temporary until the await. Naming it first is the program's fix. The same
  holds for a Lease name bound to a field of a temporary, as `Make().Inner is Engine e` binds;
- **a deconstruction from any Lease, `borrowed ref` among them, is the Lease form (10.5).** From
  an owner each name owns its element, and inference never lowers one of them. An element
  conversion runs before the tuple is moved;
- **a `foreach`.** The loop variable is the first name of each round and ends last in it. The
  collection's temporaries end where the loop exits, after the enumerator;
- **a `with` exit** comes after the body block's own ends: its discarded tasks, then its locals,
  then the exit. A temporary under the installed value that the scope did not take, as in
  `with (Make().Inner) { }`, ends at the exit after the scope's Grant has ended;
- **which `Drop()` members run at an End** is one lookup, for an End and for a `with` exit
  alike: the type's own `Drop()`, or the one .NET disposes it by, or a base type's; failing those,
  the drops of its fields in turn (drop-semantics Requirement 10.1 and 10.5). A union runs the
  drop of each member it may hold and a tuple of each element (Requirement 19). A type parameter
  constrained `owned`, `linear`, `affine` or `relevant` runs the `Drop()` of whichever type closes
  it. That is a call dispatched through a type parameter's constraint, which reads what any member
  it can run reads (20.3), so the lookup names the drops of every type of the program that can be
  supplied for the parameter. A `with` scope that took such a value ends it and its holder stays
  Moved;
- **a `Drop()`'s context reads are made at every End of a value of its type.** The walk keeps
  where a Place may have been moved, not where it must have been, so a member that hands the
  value on along every path is still charged those reads. This refuses more than the text asks
  and never less;
- **patterns.** A member read under a pattern that narrowed an owned union to a copy reads the
  copy (19.1). A name of a Copyable_Value over an owned scrutinee is a Read and no Grant. A
  pattern variable bound from a Lendable_Composite is neither: it denotes the member in place,
  with or without a Tier on the scrutinee (Requirement 7.1).
  Requirement 10.4 also refuses a union member bound to one of its copyable constituents, an
  owned slice, an owned indexer result, and the element names of a named tuple pattern over
  owned elements. A name over a temporary owns it (10.2), so a later arm's test of that temporary
  is refused where a guard let the first arm fail, exactly as after an `owned` pattern (10.3);
- **a refinement's predicate is matched against the scrutinee of the test it runs under.** The
  model gives each test its own predicate nodes: a node of a body stands at one position of it;
- **every use under the `async` functor follows Requirement 12.3, at any depth of its operand.**
  The whole operand runs inside the task, its arguments included. A Lease argument of a call
  nested in it is held until the task is awaited; any other use of an enclosing owned local,
  Lease or `this` is refused, whether or not the functor lifts. A struct field that a member runs
  on in place is lent as 12.6 states;
- **a local bound to a pending task (12.5)** is one whose whole initializer is a call, an async
  block or any expression under the functor, where that task holds a Grant;
- **a second installation of an installed value** is a Move, which the holder table refuses
  (drop-semantics Requirement 5.9). A Lease declared from the installed value may be installed;
- **a `with` scope that names no binding and installs a Lease** is held `frozen`, or
  `readonly ref` where its source is, unless a read under it needs `borrowed` (20.8). The routine
  that checks the body finds that, as it infers a local's Tier;
- **a context read is matched by the call's own context types**, which the binder closed, so a
  generic member's read of `T` finds the installation of the type `T` was closed to;
- **what a local function needs of `this` is its level**, never a capture where it is declared.

**21. What the store rows and the merged table asked.** None changes a criterion:

- **a property or an indexer takes no Owned_Value (1.11)**, so a store of one through a setter,
  and an initializer entry that names a property, hands it to a destination with no Tier and is
  refused as shared;
- **a compound assignment over an Owned_Value target stands for its target**, as the assignment
  it expands to does (21.7). The table of node kinds said "a copy", under which
  `Sink(a += b)` would use nothing of `a`;
- **the test of a `??=` runs before its value.** It has a `Run` step of its own, before the
  paths split, so `a ??= Consume(a)` reads `a` first, and a test of a moved target is reported
  on either path;
- **a store is one call**: the value's use and the target's Replace are judged together, so
  `a.Next = a` is refused as two uses of one call that refuse each other;
- **an arm's result reached through names the arm itself bound** stands for what the chain of
  those names ends at: the scrutinee's place where every name on the way was lent, the owning
  name where one of them owns its value. Where an arm is passed over, an owning name it would
  have handed on ends with the full expression: both placements of the arm's `End` are one
  step;
- **a list pattern read that the target supplies** (an array's, a string's, a span's, a .NET
  collection's) is refused on an Owned_Value scrutinee (11.2), is a Read in place of a struct
  held in a field, and is nothing on a copy;
- **under a functor that lifts**, the whole operand runs inside the task. A temporary made
  under it is the task's own: the enclosing statement does not end it, and the task holds no
  Grant of it. Of each enclosing Place the task holds ONE Grant, at the strongest Tier that the
  lifted call or any call nested under the operand lends it at, as an async block's task does.
  Where the functor does not lift, its operand is an async member's call and its arguments are
  the caller's;
- **the drops lookup returns for every type.** In one lookup each definition is expanded once.
  Where the lookup meets that definition again, closed over other arguments, it takes the drops
  of those arguments in place of the definition's fields. That can name a drop no field holds,
  which refuses more and never less;
- **a local named inside its own initializer** is bound to nothing yet, so it is no local a
  pending task is bound to.

**22. What the body check and the reports asked.** None changes a criterion:

- **a pattern name over a place is not inferred (10.1).** Its Tier is the Tier its scrutinee is
  reached through, capped at `borrowed`. It follows a local that is lowered and a `with` scope
  that is raised, and no refusal lowers it. So `if (g is Gauge n) { Look(g); }` on an owner `g`
  is refused, as 10.1 says: under a `borrowed` Lease the program uses `n`;
- **a local is never above what its source can grant where it is declared.** That is the holder's
  row and also the state the source is in there. Where the refused use is an inferred local's
  own declaring use, and the state that refuses it allows a weaker lending action, that local is
  the one lowered. So `var a = h.Inner; var b = h.Inner;` settles at `frozen` for both. In every
  other case the two charge rules of part 4 apply;
- **a `with` scope is raised before any local is charged.** Its Tier depends on no local, and
  the refusal that raises it is the holder's, which the first walk shows;
- **a body reports every context value it reads, handed in or not.** A read of a type that
  nothing in the body installs, and that the member was not yet known to read, is a use of a
  Place of its own for that type. The signature pass hands a member the reads its signature has
  so far; one found on a pass is handed in on the next, where every use of it meets in one
  Place;
- **a need of a nested body is of an enclosing local or of `this`, never of a field of one.** A
  nested body's uses of enclosing Places are walked in that body as the owner's, so two uses of
  one call and a use after a move are judged there, and the holder of each enclosing Place is
  judged where the body is created;
- **a Grant that a task bound to a local holds** counts toward a level on `this` and toward a
  context read at its own action. Only the Grant a declaration makes to the name it declares is
  counted at what that name's own uses need;
- **the two reports about `this`.** A receiver the holder's Tier refuses at a call is
  `ThisTierMismatch`: it names the member, the level it requires, the receiver and the access
  the receiver provides. `ThisTierInsufficient` is the other case, a use of `this` that the
  member's own written level does not allow. The reports table above says "for a receiver" of
  the second; read it as this item states;
- **a moving pattern on a field or on a `borrowed ref` name** is `MoveOutOfOwningSlot`, which
  names `:=` and `=:` (9.1, 10.3). `MovingPatternSourceNotOwner` is for a Lease name, `this` and
  an installed value;
- **what a use and a row refusal carry for their report.** A use says what it is made for: the
  parameter an argument fills, the member a receiver is called on, the context type and the
  member a context read goes through (20.9). A row refusal names the one thing its node does
  not: the destination, the member, the lender. Neither takes part in a judgment.

**23. What the signature pass and the report facts asked.** None changes a criterion:

- **which members have a level.** An instance member of an Owned_Type, and an extension member
  whose receiver type is one, has a level, never below `readonly ref`. A static member, a
  constructor, an async block and a member of an Ordinary_Type have none. A member .NET declares
  has none; an intrinsic member of an Owned_Type has what its declaration writes. A member of an
  abstract type that has a default body has none: an abstract type is an Ordinary_Type, and
  Requirement 2.3 refuses its default implementation on an owned receiver;
- **a declared `Drop()` of an Owned_Type needs at least `borrowed`**, as a synthesized one does.
  The moves out of its own fields that Requirement 9.2 allows it are allowed by no level, so they
  cannot set one;
- **"every return is Fresh" is a fact of every body**, not only of a member with an `owned`
  result. A call, for it, is what Requirement 20.2 says a call is: a returned property or index
  read, a declared operator and a declared conversion are Fresh where the member they run says
  so. A returned local is not Fresh, whatever it was declared from. No model member exists for a
  synthesized `Drop()`: the drops lookup answers field by field, and the pass gives a signature
  to each declared `Drop()` only;
- **what a constructor reads from context** is what its block reads, what the constructor it
  chains to reads, written or not, and what the field initializers it runs read. A type that
  declares no constructor has that sum under the type itself, and a construction that names no
  constructor asks it;
- **a derived `Clone()` reads** what the `Clone()` of each value its fields may hold reads: each
  member of a union, each element of a tuple, and for a field typed by a type parameter what the
  `IClonable<T>` slot reads;
- **a root no member owns**, the value of a default-block entry or of an enum member, is a root
  of its own, and a lambda or an async block that is such a value is a nested body under it with
  a signature of its own;
- **the pass ends because it only raises.** It keeps the higher of a body's old level and the one
  the body proved, and the stronger of two Tiers of a read, whether or not a proof would ever
  fall;
- **a consuming call on a field or on a `borrowed ref` name** is `MoveOutOfOwningSlot`, as every
  other Move out of one is (9.1). The reports table's "a consuming call on a Lease name" is
  about a name held `borrowed`, `frozen` or `readonly ref`;
- **a pending task that holds a context Lease** names, where it escapes, the context type and
  the member the read goes through (20.9).

**24. What the assembled check asked.** None changes a criterion:

- **the check's answers are held once for a compiled program**, and a reader asks them by what it
  has in hand: a member for its signature, a local for its Tier, a `CloneExpression` for whether
  it runs `Clone()`. No reader names a body;
- **a Tier is published only for a name that holds an Owned_Value (13.3), or that criterion 1.12
  makes a Lease.** A local of an Ordinary_Type is a Shared_Reference and has none, whatever the
  walk recorded for it;
- **a `Drop()` that writes a level below `borrowed` is checked at the level it writes.** The
  moves out of its own fields that Requirement 9.2 allows belong to a `Drop()` that may end the
  object: one with no level written, or one that writes `borrowed` or more;
- **a default-block entry is an initializer of the field it names**: its value is a Move into
  that field, judged against the field's type, with `this` held as an initializer holds it;
- **a derived `Clone()` reads through every slot the copy copies**: the slots the clone
  derivation judges, an auto-property's backing slot and a `Result`'s payloads among them;
- **a chained constructor's context reads are closed by the chain**, written or not, so a read
  the base declares of its type parameter is a read of what the deriving type closed it to;
- **a context read remembers one member it goes through**, the first in source order, for the
  report Requirement 20.9 asks. It is no part of what makes two reads, or two signatures, the
  same;
- **a construction that names no constructor reads context through the type**, and a report
  names it by the type's name, as it names a declared constructor.

**25. What the first drop and clone ports asked.** None changes a criterion:

- **the check's drops lookup names every drop the emitted program runs when a value ends.** It
  walks the slots the emitter releases: fields, the backing storage of auto-properties, and for a
  struct the slots its base structs declare. For a derived class with droppable slots of its own
  and a base that declares `Drop()`, the lookup includes those slots and the base's `Drop()`. A
  slot typed by a type parameter the emitter releases (`linear`, `affine` or `relevant`) names
  the drops of every type that can be supplied for it (item 20). The answer does not depend on
  the order of a type's fields: a definition is cut only where it re-enters its own expansion;
- **the lookup may name a drop that does not run.** Which ends run a `Drop()` is
  drop-semantics' to say: a scope's exit drops a linear or a relevant value, and a `with` exit
  drops any value the scope took whose type has one. The check charges a `Drop()`'s context reads
  at every End of a value whose type has one, a tuple's elements and an affine value at a
  scope's exit among them. That refuses more than runs and never less;
- **a union local's drop at a scope's exit needs the local's Tier.** A `frozen` or `borrowed`
  name of a union holds a Lease and drops nothing; only its owner does (Requirement 19.2: a
  member's `Drop()` runs exactly once). So the emitter reads the check's Tier for the local
  before it releases one;
- **an ordinary type's derived `Clone()` returns a Fresh value that is not `owned` (6.2)**, and
  the purity analysis counts a verified Fresh `Clone()` result as created by the scope whether
  or not it is `owned` (6.4).

**26. What the lifetime plan's read of the check asked.** None changes a criterion:

- **the lifetime plan and the emitter ask one type for a local's Tier**: the Tier the name
  writes, else the Tier the check inferred. It answers only for a name whose type is an
  Owned_Value (3.2, 13.3) or that criterion 1.12 makes a Lease, which drops nothing at its
  scope's exit. A `readonly ref`, `frozen` or `borrowed` written on a name of an
  Ordinary_Type gives that name no Tier, and what its scope's exit owes is what its declaration
  says: a relevant local keeps its drop (drop-semantics 4.4);
- **a `with` scope's binding is held `borrowed` whether the scope took its value or holds a
  Lease (20.1)**, so the Tier cannot say whether the scope's exit ends the value. That is a fact
  of the scope, published beside the Tiers (20.8);
- **an ask the check makes of itself is answered from the declaration.** The check reads
  purity's promises, purity counts the drops a scope's exit runs, and the lifetime plan behind
  that count asks for a local's Tier. While the check is being made, a name is held as it is
  written: a written Tier, else an owner. That count can include a drop that does not run, where
  the finished check infers a Lease for a `var` name, and cannot leave out one that does: a
  written Lease is a Lease in the finished check too. Every ask from outside the making gets the
  finished check, whoever asks first;
- **a declared `Drop()` does not end the drops lookup.** The cleanup still reaches the slots
  the type owes. A class chains to its base's `Drop()`. A struct's effective `Drop()` covers the
  complete struct after its declared or inherited body runs (drop-semantics Requirement 10).
  A value a `Drop()` hands back is dropped in turn where its cleanup is owed, and the lookup
  names that too;
- **a base's slots are closed by the arguments the deriving type gives its base**, through a
  generic deriving type as well, so `Full : Crate<Reader>` names `Reader`'s `Drop()`;
- **a value typed as a class names the drops of every subclass**, since the `Drop()` that runs
  is the one of the object the value holds; a slot typed by an abstract type that declares
  `Drop()` names that slot;
- **the lookup returns for every type**: each distinct type is expanded once in a lookup, and a
  definition met inside its own expansion, concrete or abstract, answers by the drops of its
  arguments;
- **a value typed by an abstract type that declares `Drop()` names its conformers.** It may hold
  any concrete type of the program that reaches that abstract type: directly, through an
  abstract type that extends it, through a base class, or through a conformance declaration. The
  lookup names the slot, then what it names for each such type in the order the program declares
  them, and the member a conformance maps `Drop()` to. The conformers are indexed once for a
  compiled program, beside its subclasses;
- **a generic subclass held through its base, and a generic conformer, answer by their own
  parameters.** A slot typed by such a parameter is constrained, and then it names the drops of
  every type of the program that can be supplied for it (item 20, Requirement 20.3), or it is
  unconstrained and Requirement 5.2 lets no Owned_Value into it. Where the closing in hand fixes
  the parameter, as `Sink<Closes>` fixes the `T` of `Bin<T> : Sink<T>`, the answer still covers
  `Closes`, because `Closes` is one of the types that can be supplied.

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

The descriptors the new rules and the check report are in the catalogue. MIST0486 is
`OwnedValueInNonOwningField` on main, and the switch-over renames it `OwnedValueShared`, the
hand-out refusal of Requirement 2. MIST0506 (`NotClonable`) is on main. The runtime-dependent-values
branch mints MIST0486 to MIST0504 and MIST0506 for its own diagnostics, so the two numbers that
collide are re-minted when that branch merges.

## Testing

Each refusal is owned by the rule that reports it, and is proven at that rule's tier:

- Tier 1 against the decision. For the ownership check that is the two tables, the action each
  position is, and each signature default ("The ownership check" above);
- Tier 2 for rules that walk a body: the ownership check's walk over hand-built bodies, and the
  Fresh check on `Clone()`.

The exchange operators' lowering order is proven at the emitter's tier. `samples/Ownership` banks the
observable behaviour once it is implemented (Requirement 17.4). No new Tier 5 or Tier 6 test is needed
beyond that sample.
