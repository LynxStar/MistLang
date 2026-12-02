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
| a member called on a copyable value held in a field | Read of that field when the member keeps a readonly promise; Write otherwise |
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
| `??`, `??=`, `?.`, a conditional, a `switch` arm | Read for the test; then the uses of the operand that runs, on its own path |
| a tuple literal | Move of each owned element |
| a temporary | End when the full expression that yields it has been evaluated, on every way out, unless something took it |
| an async block | at its creation, a Grant for each value its body takes as an argument or reads from context, until the block's task is awaited. Any other use of an owned local or a Lease of the enclosing scope is refused (Requirement 12.3) |
| a `with` installation | needs the value Live. Then it is held for the scope: Move, Replace, End and Slot Borrow are refused. At the exit a value with a `Drop()` ends and its holder is Moved (Requirement 20.1). A `with` over a Lease is a Grant to the scope (Requirement 20.8) |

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
| `FieldReferenceExpression`, `BackingFieldReferenceExpression` | a place: a field of `this` | Read of the field when it yields a copy |
| `MemberAccessExpression` on a field or a tuple element | a place: the receiver's place and that field | Read of the field when it yields a copy |
| `MemberAccessExpression` on a property, `PropertyReferenceExpression`, `ExtensionPropertyAccessExpression` | a temporary | a getter call: the receiver at the getter's level. As the target of an assignment, a setter call at `borrowed` |
| `MemberAccessExpression` with `?.` | as its unconditional form | Read of the receiver for the test, then the access on the path where it holds a value |
| `IndexExpression`, `ElementReadExpression` | a temporary | an indexer call: the receiver at the accessor's level, each index by its Tier. An array element is a copy: arrays hold no Owned_Value (Requirement 4.5) |
| `InvocationExpression` | a temporary when the result is `owned` | the receiver at the member's level on `this`; each argument by its Tier; one more argument for each context value the member reads (Requirement 20); for a local function, `this` at its level. A .NET member: each owned argument is a Move, an owned receiver is refused (Requirement 11). Each grant lasts until the call returns, or until its task is awaited |
| `NewExpression`, `ObjectInitializerAssignment` | a temporary | each argument by its Tier, then each initializer entry in order, as an assignment to that member of the new value |
| `AsyncExpression` | a temporary: the task | the lifted call's uses, each lasting until the task is awaited (Requirement 12.6) |
| `AsyncBlockExpression` | a temporary: the task | at creation, a Grant for each value its body takes as an argument or reads from context, until the task is awaited. Any other use of an owned local or a Lease of the enclosing body is refused (Requirement 12.3). Its body is walked as its own graph |
| `LambdaExpression`, `FunctionReferenceExpression`, `MethodGroupExpression` | a copy: a function value | a capture of an owned local, a Lease or an owned receiver is refused (Requirements 2.5 and 20.6). A lambda's body is walked as its own graph |
| `AssignmentExpression` | a copy or none | to an Owning_Slot: the value's use (a Move, or a `Clone()` call from a Lease name), then Replace of the target. To a copyable field: Write of that field. To a property or an indexer: a setter call. To a Lease name: refused (Requirement 21.9). `??=`: Read of the target for the test, then the assignment on the path where it is `void` |
| `CompoundAssignmentExpression` | a copy | its expansion (Requirement 21.7): Read of the target where reached, the value's uses, then Write of the target looked up again. A declared operator is a call |
| `SwapExpression` | none | Replace of each location, made together; each must be Live, and neither may be reached through the other (Requirement 8.3) |
| `ReplaceExpression` | a temporary: the old value | the value's use, then Replace of the slot, which must be Live |
| `CloneExpression` | a temporary where it clones; else its operand | from a Lease name: a `Clone()` call, the source at `Clone()`'s level. From an owner: no call, and the taking use moves the source (Requirements 6.5 and 6.6) |
| `ImplicitConversionExpression`, `CastExpression` | its operand when it names no function; else a temporary | a declared operator: a call, the operand by its parameter's Tier. A newtype conversion: a copy, judged as Requirement 21.11 states. A conversion of an Owned_Value to an Ordinary_Type: refused (Requirement 2) |
| `AsExpression` | its operand | Read of the operand, for the test |
| `ResultIdentityExpression`, `SpreadExpression` | its operand | none |
| `ResultPropagationExpression` | its operand's payload | Read of the operand for the test; on failure, an early exit from every scope it leaves (Requirement 21.8) |
| `ResultConstructionExpression` | a copy | an Owned_Value payload is refused (Requirement 5.2, Gap G2) |
| `CoalesceExpression` | its left operand on the path where that holds a value, its right operand on the other | Read of the left operand, for the test |
| `SwitchExpression`, `SwitchArm` | the result of the arm that runs, on its path | Read of the scrutinee; each arm's pattern row, with the guard and the result inside the pattern's scope |
| `IsPatternExpression` | a copy | Read of the scrutinee; then the pattern's row |
| `BinaryExpression`, `UnaryExpression` | a copy, or a temporary from a declared operator | a declared operator: a call, each operand by its Tier. A comparison of an Owned_Value with `void` or with another: Read of each. Built-in arithmetic: none |
| `TupleLiteralExpression` | a temporary when an element is an Owned_Value | Move of each owned element into the tuple |
| `ArrayLiteralExpression`, `AnonymousObjectExpression` | a copy | an Owned_Value element goes to a destination with no Tier: refused (Requirements 2 and 4.5) |
| `InterpolatedStringExpression`, `InterpolatedStringHole`, `InterpolatedStringText` | a copy | an Owned_Value in a hole is a .NET member called on an owned receiver: refused (Requirement 11.2) |
| `DefaultExpression` | a temporary | none |
| `ArrayCreationExpression`, `StackallocExpression`, `RangeExpression`, `LiteralExpression`, `RegexLiteralExpression`, `VoidLiteralExpression`, `TypeLiteralExpression`, `TypeReferenceExpression`, `NamespaceReferenceExpression`, `MethodReferenceExpression` | a copy or none | none |
| `ErrorExpression`, `UnresolvedExpression`, `UnboundLambdaExpression`, `UnboundContextualExpression` | none | none: an earlier stage reported them. The children of an `ErrorExpression` are still walked |
| `LocalDeclarationStatement` | | with `owned`, or from a construction or an `owned` result: the initializer's use, a Move or a `Clone()` call. With a Lease Tier: a Grant to the name, to the end of its scope. With no Tier, from another Place: the Tier Requirement 13 infers. With no initializer: an owner is Moved until assigned, and a Lease local is refused (Requirement 21.9) |
| `TupleDeconstructionStatement` | | from an owner: Move of the whole tuple, and each name owns its element (Requirement 10.5). From a Lease: each name is a Lease of its element |
| `ExpressionStatement` | | End of a temporary its expression left untaken |
| `ReturnStatement` | | Move of the value. A Lease name is refused: an `owned` return is no clone destination (Requirement 6.5). Then an early exit |
| `Block`, `ForStatement` | | at its exit, the end-of-scope row for what it declared. A `for` initializer's names belong to a scope around the loop |
| `IfStatement`, `WhileStatement` | | End of a temporary its condition left untaken, when the condition has been evaluated. A pattern variable's scope is the rest of the condition and the branch or body that runs on a match |
| `ForEachStatement` | | the collection is the receiver of the iteration members, at their level; a .NET enumerable on an owned receiver is refused (Requirement 11.2). The loop variable is a new local each iteration |
| `WithBlockStatement` | | the `with` installation row |
| `BreakStatement` | | an early exit from every scope it leaves |
| `LocalFunctionStatement` | | none where declared. Its body is walked as its own graph, with its own level on `this`; a capture of an owned local or a Lease is refused (Requirement 2.5) |
| `UnsupportedStatement` | | none |
| `TypeTestPattern` | | with a name: a Grant to it from the scrutinee, at the Tier Requirement 10.1 gives. With `owned` and a name: Move of the scrutinee at the match (Requirement 10.3). With no name: nothing beyond the Read of the test |
| `CatchAllPattern` | | with a name: as a `TypeTestPattern` with a name. A discard: none |
| `PropertyPattern`, `PropertySubpattern` | | each member read is a field Read or a getter call on the scrutinee. A subpattern that binds an Owned_Value member is refused (Requirement 10.4). A name for the whole scrutinee: as a `TypeTestPattern` with a name |
| `TuplePattern`, `ListPattern`, `ListPatternElement` | | each element read is a Read or an accessor call on the scrutinee. An element pattern that binds an Owned_Value is refused (Requirement 10.4) |
| `ComparisonPattern`, `RegexPattern` | | none: they compare copies |
| `ConjunctionPattern`, `DisjunctionPattern`, `NegatedPattern` | | the rows of their operands |

An awaited task has no node of its own. Wherever a task is awaited, by an explicit `await`, by its
`Drop()` or by the await a scope's end inserts, the Grants it holds end.

### 4. One walk

`Flow/`'s solver walks the body's flow graph. Its value at a point holds, for each Place, whether it
was moved, which Grants are outstanding (each Grant's Tier and what ends it, a name's scope or a
task), and whether a `with` scope holds it. Two paths join by keeping the moves and the Grants of
both. At each step the walk looks each use up in the tables, reports a refusal, and applies the use.

Once every Tier is known, the check is one walk. Inference runs the walk more than once:

- a local declared from a construction or an `owned` result is `owned`, with nothing to infer;
- the Tier of any other `var` local (Requirement 13) is the first Tier in the order that its source
  can grant and under which the walk refuses no use of the local or of the Place it was declared
  from. A refusal elsewhere in the body does not count. Where no Tier fits, the walk runs once more
  under `readonly ref` to find the use Requirement 13.2 reports;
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

### Size, tests and what it replaces

The check is about five files in `Source/Mist/ProgramAnalysis/Ownership/`: the two tables, the
signature pass, the uses table, the walk and its reports.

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
from. A member that fills it may not need more than it states. Requirement 6.8 has Standard mark
`IClonable<T>.Clone()` readonly, which it is not today, so that a clone can be taken through a
`frozen` or `readonly ref` Lease. A `Clone()` that changes its receiver then no longer fills
`IClonable<T>`.

```mist
public abstract IClonable<T>
{
    readonly T Clone();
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
field in place: it is a Write of the field unless the member keeps a readonly promise.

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

- inside a constructor a field is Moved until its first assignment, so `this` cannot be used as a
  whole before every field is assigned (21.1, 21.10);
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
