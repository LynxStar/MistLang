# Requirements Document

## Introduction

This document specifies **Ownership v3**: only an owned type can be owned. It revises
[ownership-v2](../ownership-v2/requirements.md), [owned-fields](../owned-fields/requirements.md),
[deep-ownership-types](../deep-ownership-types/requirements.md) and
[ownership-system](../ownership-system/requirements.md) wherever they disagree with it, and amends
the other specs Requirement 16 lists. Where an earlier spec and this one conflict, this one holds.

Ownership-v2 made ownership a property of a binding: any type could be held `owned`, and an ordinary
type could carry `owned` fields. That left two holes:
- a copy of a struct could duplicate an owned field;
- an owned value could be handed out as a shared reference while it was still counted as owned.

Both come from the same root. An owned field reached through a parent that is not itself owned
cannot be trusted. So an owned field is worth something only when its parent is always owned, and a
type whose instances must always be owned is an owned type.

So ownership becomes a property of the type again:

- An owned type is owned from the moment it is created, and every field it holds is owned or cannot
  change.
- An ordinary type is never owned, carries no ownership tier and holds no owned value.
- A changeable owned value is never a shared reference, whether from a variable, a field or `this`.

The design rests on three invariants, and every rule below enforces one of them:

1. An owned object has exactly one owner, held in exactly one place.
2. An owned place accepts only an object proven to be owned.
3. No ownership level (owned, borrowed, frozen, readonly ref) is granted unless the source's state
   proves it.

The keywords make each proof local. A caller proves it may grant the level it passes; the callee
trusts the keyword and does only what that level allows. A use is judged from the state of the value
it uses and the signature of what it calls, and no rule opens another member's body (Requirement 21).
Where a spec says a fact about a member is inferred, the member proves it from its own body, and the
fact then counts as written in its signature. No rule here walks a call graph or an object graph.
One rule is not local: what a member reads from context, and the Tier of that read, is derived from
the whole program (Requirement 20), as structured context's availability already is, because a
member with no context clause stays transparent.

**What this spec removes:**
- ownership of ordinary types at the binding level (ownership-v2 Requirements 1 and 2,
  deep-ownership-types Requirements 7 and 8);
- owned values in fields of ordinary types (owned-fields Requirements 1 and 2, deep-ownership-types
  Requirements 9.2 and 10);
- partial moves out of fields (owned-fields Requirement 16);
- every ownership tier on ordinary types, including purity's `frozen` inputs and `owned` returns of
  ordinary types;
- the any-type-with-a-Clone route into an owned type's fields (owned-fields Requirement 4.2).

**What it adds:**
- the slot borrow `borrowed ref`;
- the exchange operators `:=:`, `:=` and `=:`;
- ownership rules for inheritance, type patterns, async members and the .NET boundary;
- unions and optionals that carry their members' disciplines (Requirement 19);
- a record of the gaps this spec opens, which generic disciplines must close before they land
  (Requirement 14).

**What stays:**
- owned types, their moves and their lending tiers (`owned`, `borrowed`, `frozen`, `readonly ref`);
- the ownership state truth table, which Requirement 21 restates for every place and completes;
- a state for each field of an owned value, and a field lent to a call or to a name (owned-fields
  Requirement 16, as Requirement 21.10 keeps it);
- copying a struct into an owned place is a construction (ownership-v2 Requirement 6.11);
- auto-clone (ownership-v2 Requirements 8.6 to 8.13);
- the refusal of a bare `ref` for a changeable owned value (ownership-v2 Requirement 9.9);
- this-tier inference (owned-fields Requirement 17);
- zero runtime cost.

## Glossary

- **Owned_Type**: A type that is any of:
  - a class or struct declared `owned`, `linear` or `affine` (linear and affine imply owned,
    [drop-semantics](../drop-semantics/requirements.md) Requirement 1);
  - a subclass of an Owned_Type;
  - a union or tuple with an Owned_Value member, and a Lendable_Composite (Requirement 4.4);
  - an array with an Owned_Value element (Requirement 4.5);
  - a newtype, alias or refinement of an Owned_Type.
- **Ordinary_Type**: Any type that is not an Owned_Type. Interfaces and other abstract types, `Func`
  types, arrays of ordinary or copyable elements, and every type parameter not constrained `owned`, `linear` or `affine` are ordinary.
- **Unchangeable**: As ownership-v2 defines it. `int` and the other primitives are Owned_Types
  (`readonly owned struct`) that are also Unchangeable.
- **Copyable_Value**: A value of an Unchangeable type that is not `linear` or `affine` and has no
  declared or synthesized `Drop()`. Any copy of it is a unique value.
- **Owned_Value**: A value of an Owned_Type that is neither a Copyable_Value nor a value of a
  Lendable_Composite. The restrictions of this spec bind Owned_Values.
- **Mutable_Owned_Struct**: A struct declared `owned` that is not declared `readonly`. A change can
  be made through a `borrowed` name of one. `int` and the other primitives are `readonly`, so they
  are not Mutable_Owned_Structs.
- **Lendable_Composite**: A union or tuple that has no Owned_Value type among its members and has
  among them a Mutable_Owned_Struct or another Lendable_Composite. `Gauge?`, `(Gauge, int)`,
  `Gauge | Box` and `(Gauge, List<int>)` are Lendable_Composites when `Gauge` is a
  Mutable_Owned_Struct whose fields are plain numbers and `Box` is an ordinary class. A newtype,
  alias or refinement of one is one. It is an Owned_Type, so it can be lent, and its values are never
  Owned_Values (Requirement 4.4).
- **Shared_Reference**: A reference with no ownership keyword. The compiler cannot know how many
  holders it has, so it assumes the worst case.
- **Tier**: One of `owned`, `borrowed`, `borrowed ref`, `frozen` or `readonly ref`.
- **Lease**: A `borrowed`, `borrowed ref`, `frozen` or `readonly ref` binding or parameter. It refers
  to an Owned_Value without owning it, or to a value Requirement 1.12 names.
- **Storage_Location**: As [ref-parameters](../ref-parameters/requirements.md) defines it: a local, a
  parameter, a field or an array element. A property or an indexer is not a Storage_Location.
- **Owning_Slot**: A Storage_Location that owns its contents:
  - an owned local or an owned parameter;
  - a `borrowed ref` parameter;
  - a field of an Owned_Type reached through `this` in a member whose `this` tier is `owned` or
    `borrowed`;
  - a field of an Owned_Type reached through an owned, `borrowed` or `borrowed ref` binding.
- **Object_Borrow**: `borrowed T`. It lends the object and returns the same instance to the lender.
- **Slot_Borrow**: `borrowed ref T`. It lends the Storage_Location, so the callee may leave a different
  value in it.
- **Exchange_Operator**: `:=:` (swap), `:=` (take) or `=:` (replace).
- **Fresh**: Said of a value an expression creates. That is:
  - a construction;
  - `default`;
  - an array or collection literal;
  - the result of a `Clone()` that Requirement 6.2 has verified;
  - the result of a call to a member whose every return is Fresh.
- **Gap**: A capability this spec removes that later work is required to restore.
- **Place**: Something with a state (Requirement 21.1): an Owning_Slot; a field or a tuple element of
  an Owned_Value, through whatever binding it is reached and whether its own type is owned or
  copyable; a Lease; or a temporary. A temporary is an Owned_Value an expression yields that nothing
  has taken yet. The full expression that yields it owns it: a statement's expression, a condition or
  an initializer. It ends when that expression has been evaluated, on every way out of it, unless
  something took it.
- **Holder**: The binding through which a value is used: its owner, or a Lease.
- **Level**: What a member needs of `this`: `owned`, `borrowed`, `frozen` or `readonly ref`. It is a
  Tier, and never `borrowed ref`.
- **Grant**: The Lease that a Borrow, a Slot Borrow, a Freeze or a Live View gives, with the length
  Requirement 21.8 states.
- **Use**: One action of Requirement 21.2 on one Place.
- **Lease name**: A `borrowed`, `frozen` or `readonly ref` local, parameter or pattern variable, and
  `this` in a member whose level is one of those three: owned-fields Requirement 17.9 makes `this`
  the member's implicit parameter at its level. A `borrowed ref` parameter is not one: it is an
  Owning_Slot.

## Requirements

### Requirement 1: Only Owned Types Are Owned

**User Story:** As a Mist developer, I want ownership to be a property of the type, so that an owned
value's whole graph is uniquely held and I can trust it without inspecting how it was built.

#### Acceptance Criteria

1. THE Compiler SHALL treat a type as owned if and only if it is an Owned_Type.
2. Ownership SHALL be inherited:
   - a subclass of an Owned_Type is an Owned_Type, with or without the `owned` modifier;
   - IF an Owned_Type names an ordinary base class, THEN THE Compiler SHALL report a compile error.
     Inside the base's members `this` would be a Shared_Reference.
   - An affine class SHALL be refused at its declaration if an unrestricted owned base
     permits repeated calls to an instance `Drop()` on the same receiver. This includes
     a Drop declared further up the base chain. A base with no such method is compatible
     with this rule, as is a base whose Drop consumes its receiver. The derived class may
     declare its own consuming Drop in either compatible case.
3. THE Compiler SHALL treat every value of an Owned_Type as owned from its creation. That covers:
   - a construction;
   - `default`;
   - a Fresh `Clone()` result (Requirement 6);
   - an `owned` return;
   - a value an Exchange_Operator yields.
4. IF the `owned` specifier is applied to a local, parameter, return or field whose type is an
   Ordinary_Type, THEN THE Compiler SHALL report a compile error stating that only an owned type can
   be owned.
5. THE Compiler SHALL keep owned-fields Requirement 3: every field of an Owned_Type is owned without
   the keyword.
6. IF an instance field of an Ordinary_Type has an Owned_Value type, THEN THE Compiler SHALL report a
   compile error. This is the removal of owned fields on ordinary types.
7. IF a parameter of an Owned_Value type has no Tier, THEN THE Compiler SHALL report a compile error
   naming the valid Tiers.
8. A return of an Owned_Value type SHALL be `owned`, and THE Compiler SHALL report a compile error for
   any other Tier or for no Tier. ownership-system Requirement 11.5 already forbids `readonly ref` and
   `frozen` returns. Requirement 9.4 covers `ref` returns.
9. WHEN a local of an Owned_Value type is declared without a Tier, whether written with `var` or with
   an explicit type, THE Compiler SHALL infer its Tier as Requirement 13 states.
10. IF a static field has an Owned_Value type, THEN THE Compiler SHALL report a compile error: a static
    field is reachable from everywhere, so its value would be shared. This extends the existing
    refusal of a static field marked `owned`.
11. IF a member gives a parameter or a result no position for a Tier, THEN that member SHALL NOT take
    or give an Owned_Value, and THE Compiler SHALL report a compile error. This covers:
    - a local function's result;
    - a lambda's parameter;
    - a property;
    - an indexer;
    - the result of an operator or of a conversion operator, which has no position for `owned`.

    A read from context is not covered: Requirement 20 governs it.
12. THE Compiler SHALL apply none of Requirements 2, 5.2, 7.1, 9, 10, 11 and 12 to a Copyable_Value
    or to a value of a Lendable_Composite, and SHALL NOT require a Tier on one, with one exception.
    A `borrowed`, `frozen` or `readonly ref` name of a Mutable_Owned_Struct, and a `borrowed` or
    `frozen` name of a Lendable_Composite, SHALL be a Lease of its lender (Requirement 7.1) even
    though the value is not an Owned_Value, and every rule this spec states for a Lease and for its
    lender SHALL apply to it as to a Lease of an Owned_Value. A Tier stays optional on such a value:
    a local or parameter of it with no Tier holds its own copy.

#### Example

```mist
public owned class Engine
{
    int Rpm;
    public Engine(int rpm) { this.Rpm = rpm; }
}

public class Counter { int Count; }
public class Garage { Engine Main; }                 // refused: an owned value in an ordinary type
public owned class Turbo : Counter { }               // refused: an owned type with an ordinary base

owned var e = new Engine(3000);                      // fine: owned from creation
owned var c = new Counter();                         // refused: Counter is an ordinary type
void Inspect(Engine e) { }                           // refused: an Engine parameter needs a tier
int Read(readonly ref Engine e) { return 0; }        // fine
```

### Requirement 2: A Changeable Owned Value Is Never a Shared Reference

**User Story:** As a Mist developer, I want every hand-out of an owned value as a shared reference
refused, so that "owned" always means exactly one holder.

#### Acceptance Criteria

1. IF an Owned_Value would be bound, assigned, passed, returned, stored or captured where a
   Shared_Reference is expected, THEN THE Compiler SHALL report a compile error. This applies whether
   the value comes from a variable, a field or `this`.
2. THE Compiler SHALL apply criterion 1 to every Ordinary_Type destination, including:
   - a local, parameter or field typed as an interface or another abstract type;
   - a `Func` type;
   - a type parameter not constrained `owned`, `linear` or `affine`.

   There is no dynamic dispatch over Owned_Values. Generic code constrained `owned` serves instead
   (Requirement 5).
3. IF a default implementation of an abstract type is called on an Owned_Value receiver, THEN THE
   Compiler SHALL report a compile error. Inside it `this` is the abstract type, which is a
   Shared_Reference. Implementing an abstract type stays permitted (Requirement 5.3).
4. THE refusal in criterion 1 SHALL NOT end the source's ownership or change its state. This replaces
   ownership-v2 Requirement 6.2, under which assigning an owned binding to an unrestricted binding was
   a move.
5. THE Compiler SHALL keep refusing a capture of an owned binding or a Lease, as
   [first-class-functions](../first-class-functions/requirements.md) and
   [local-functions](../local-functions/requirements.md) already require.
6. Requirement 11.1 SHALL take precedence over criteria 1 and 2 for a parameter a .NET member
   declares.

### Requirement 3: No Ownership Tier on an Ordinary Type

**User Story:** As a Mist developer, I want ownership keywords to apply only where ownership exists,
so that a keyword never promises something the compiler cannot prove.

#### Acceptance Criteria

1. IF `owned`, `borrowed`, `borrowed ref` or `frozen` is applied to a local, parameter, return, field
   or `Func`-typed variable whose type is an Ordinary_Type, THEN THE Compiler SHALL report a compile
   error. A `frozen` loan needs an owner that can prove nothing else changes the object, and an
   Ordinary_Type has no owner.
2. ON an Ordinary_Type, `readonly ref` SHALL remain a readonly alias of a Storage_Location, with the
   meaning ref-parameters and [clr-ref-interop](../clr-ref-interop/requirements.md) give it. It grants
   no ownership Tier.
3. A bare `ref` SHALL keep its ref-parameters meaning on every type. Ownership-v2 Requirement 9.9
   continues to refuse it for an Owned_Value.
4. THE Compiler SHALL remove ownership-v2 Requirements 2, 9.5 and 9.6 (method call and lending rules
   for ordinary types on owned or unrestricted bindings), since no such binding exists any more.
5. In [purity](../purity/requirements.md), a scope SHALL still own what it creates (the glossary entry
   "Owned (by a scope)").
   - A `frozen` input, an `owned` parameter and an `owned` return of an Ordinary_Type no longer exist.
   - So a pure scope cannot hand a changeable ordinary object to a pure helper that reads it.
   - It also cannot own an ordinary object a factory returns, except a Fresh `Clone()` result.
   - These are Gap G1.

   An author who needs a factory's result owned declares the type `owned`.

#### Example

```mist
public static pure int Seeded()
{
    var l = new List<int>();   // the scope's own: it created l
    l.Add(1);                  // a local member on its own instance
    return l.Count;            // reading its own list
}

public static pure int Size(frozen List<int> xs) { return xs.Count; }   // refused: G1
```

### Requirement 4: Fields of an Owned Type

**User Story:** As a type author, I want each field judged from its declared type's settled standing,
so that an owned type's guarantee is decided at its declaration and never by walking the graph from
the owner.

#### Acceptance Criteria

1. THE Compiler SHALL accept a field of an Owned_Type only when the field's declared type is one of:
   - an Owned_Type;
   - an Unchangeable type;
   - a type parameter constrained `owned`, `linear` or `affine`.

   Otherwise THE Compiler SHALL report a compile error at the field. The judgment SHALL read the
   standing settled at the field type's own declaration, and SHALL NOT be recomputed from the owner.
2. THE Compiler SHALL drop two earlier rules:
   - the route owned-fields Requirement 4.2 allowed, a field of any type with a `Clone()`;
   - ownership-v2 Requirement 5.5, which put no restriction on field types.
3. A `linear` or `affine` type SHALL satisfy criterion 1 like every Owned_Type. The
   [substructural-field-discipline](../substructural-field-discipline/requirements.md) matrix SHALL
   apply on top. This narrows that spec's Requirements 1 and 9.2 and drop-semantics Requirement 11.3.
   A linear or affine type can no longer hold:
   - an ordinary changeable class;
   - a `relevant` type;
   - a `Task<T>`.

   A `Task` is held by a `relevant` type instead.
4. A union or tuple type that has an Owned_Value type among its members SHALL be owned, and each of
   its other members SHALL satisfy criterion 1. A union or tuple whose members are all
   Copyable_Value types SHALL itself be a Copyable_Value type. A Lendable_Composite SHALL be an
   Owned_Type whose values are not Owned_Values. It stands as its Mutable_Owned_Struct member
   stands when that struct is used on its own, except where a point below says otherwise:
   - **With no Tier,** as the type of a local, a parameter, a result, a field of an
     Ordinary_Type, a static field, an element, or an argument for a type parameter with no
     ownership constraint, it SHALL be judged as an Ordinary_Type is. A local or parameter of it
     holds its own value.
   - **With a Tier.** Each Tier SHALL be accepted on a name of it wherever that Tier is accepted on
     a name of the struct, and none SHALL be required. A `borrowed` or `frozen` name of it is a
     Lease of its lender (criterion 1.12 and Requirement 7.1), and owes nothing when its scope
     ends. A value of it is lent from wherever a value of the struct is lent from, whether or not
     the lender is written `owned`. A `borrowed ref` parameter of it takes any Storage_Location
     that holds one, with or without a Tier.
   - **`owned`** on a name of it changes nothing. The name holds its own value as a name with no
     Tier does, a copy is made wherever its value is handed on, and nothing is Moved from it.
   - **`readonly ref`** on it SHALL keep the meaning Requirement 3.2 gives it on an Ordinary_Type:
     a readonly alias of a Storage_Location, and no Lease.
   - **Where this spec asks whether a type satisfies criterion 1,** it SHALL do so only where
     each of its members does, a member that is itself a Lendable_Composite being judged the
     same way. That covers a field of an Owned_Type, another member of an owned union or tuple,
     and a `TResult` under Requirement 5.4. `Gauge?` satisfies it. `Gauge | Box` and
     `(Gauge | Box, int)` do not when `Box` is an ordinary changeable class.
   - **It SHALL NOT close a type parameter constrained `owned`, `linear` or `affine`.**

   Consequences:
   - `Node?`, which is `Node | void`, is owned when `Node` is, and its values are Owned_Values.
   - `Gauge?`, `(Gauge, int)`, `Gauge | Box` and `(Gauge, List<int>)` are Lendable_Composites when
     `Gauge` is a Mutable_Owned_Struct whose fields are plain numbers and `Box` is an ordinary
     class. A `borrowed Gauge?` or `borrowed Gauge | Box` parameter is accepted and denotes the
     lender's value (Requirement 7.1). With no keyword, `List<Gauge | Box>` and a parameter, a
     result and a field of an ordinary class of these types are accepted, and each holds its own
     value.
   - `int?` and `(int, List<int>)` stay ordinary and take no Tier, because `int` is a `readonly`
     struct: nothing can be changed through a name of it.

   A union carries its members' disciplines as well as their ownership (Requirement 19).
5. An intrinsic array whose element is an Owned_Value SHALL itself be owned. Each occupied
   location owns its element. The array carries the element's linear or affine discipline and
   follows the field-containment rules when stored. An initializer must produce an independently
   owned value for every invocation. An array literal moves each owned input into storage.
   Exchange (Requirement 8) preserves ownership across rearrangement and replacement. A plain
   overwrite of an occupied owned element, a move by reading the index, and an escaping element
   loan SHALL be refused. A linear array's cleanup SHALL release each remaining element once,
   also when another element's `Drop()` throws. The last exception thrown then leaves the cleanup.
   An array of ordinary or copyable elements remains ordinary.
6. An owned array with elements of type `borrowed T` retains an exclusive lease on each
   supplied lender. An array of `frozen T` retains a freeze. Each lender may read the
   value and grant further freezes. Writing, borrowing exclusively, moving and consuming
   Drop are refused until every retained freeze ends. An array of `readonly ref T`
   can retain a live view of an owned class instance. The owner may write to the
   instance while a live view is held. Moving, replacing or dropping the instance
   requires all live views to have ended. A typed array literal can capture named
   lenders directly. A write to an optional lease-qualified element requires a current
   proof of absence at that index. A lender must outlive the holder. Dropping the array releases these grants. Each original
   owner retains its cleanup obligation. A transfer must preserve every retained grant
   and its lifetime bound.
   A swap between elements of one local array or a private or readonly array field owned by
   `this` preserves the holder of both leases. Both slots must be writable through the
   receiver. Each lender remains leased until its holder ends.
7. A synchronous instance method may declare `with borrow(value)` on a by-value
   `borrowed` parameter, or `with frozen(value)` on a by-value `frozen` or `borrowed`
   parameter. `with readonly ref(value)` retains a live view from a `readonly ref`,
   `frozen` or `borrowed` input. The parameter determines the access required during the call. The capture
   determines the lease retained afterwards. The caller must prove that its lender outlives
   the receiver and must account for that grant until the receiver ends, on every normal
   return path. Receiver access follows its own `with` clause. Inside the method,
   the parameter may be stored in a proven-empty slot of the receiver's private or readonly,
   owned array field holding that mode. A retained exclusive borrow suspends the parameter.
   A retained freeze permits reads. Omitting the capture clause forbids
   this store. A consuming drop may dispose of the backing storage but cannot export it
   with its outstanding leases. An implementation of an abstract method may use a
   lease parameter only with the access its public slot grants. This applies whether or not
   the method captures the parameter. Any lease it retains must have the mode declared
   by that slot.
8. For a projected class with one `@discipline T`,
   `with @discipline(value)` on a by-value parameter of that slot applies its
   closed qualification. An affine bound admits both affine and linear arguments. The
   shell has the actual argument's discipline in each closing. Every field must fit
   that shell for every admitted assignment, keeping the projected slot correlated
   with itself and other parameters independent. A fixed affine shell cannot own a
   linear element. The owned, borrowed, frozen and readonly ref readings of the declaration
   must pass the ordinary ownership checks even when only one is instantiated.
   In `Array<T | void, N>` the same guarded assignment moves an owned input or
   retains the declared lease on a borrowed, frozen or readonly ref input. Each path through the owning
   method accounts for the input, including dropping an owned linear input if the method exits without storing it. An owned affine input may be left undropped.
   For an unconstrained slot, a bare copyable argument such as `int` selects an ordinary
   shell. Explicit `owned int` selects an owned shell while the integer stays copyable.
   A bare Owned_Value or an explicitly owned argument selects the owning reading.
   The usual field rules apply to the projected shell.
   A plain relevant class argument selects shared storage when the slot's written constraints admit it.
   A successful store adds a reference to the backing array. Existing aliases can still read and mutate
   the value. Each occupied relevant element receives its idempotent `Drop()` when the list drops.
   The caller's relevant locals retain their ordinary scope-exit drops. `with @discipline(value)`
   introduces no lease for this reading. A method shared with owning readings can omit its receiver
   clause and use the existing receiver inference. Explicit affine and linear bounds keep their
   existing admission rules.

#### Example

```mist
public owned class Node
{
    int Value;          // fine: Unchangeable
    string Label;       // fine: Unchangeable
    Node? Next;         // fine: a union of an owned type and void
}

public owned class Packet { byte[] Bytes; }                      // refused: an array is ordinary (G3)
public linear class LinearTaskHolder<T> { Task<T> Pending; }     // refused: Task<T> is relevant
public relevant class RelevantTaskHolder<T> { Task<T> Pending; } // fine: a relevant type is ordinary
```

### Requirement 5: Generic Code Over Owned Types

**User Story:** As a Mist developer, I want to write generic code for owned types, so that helpers do
not have to be repeated for each owned type.

#### Acceptance Criteria

1. A type parameter constrained `owned` (the existing constraint) SHALL accept an Owned_Type argument
   that is neither `linear` nor `affine`. A linear or affine argument SHALL need the parameter
   constrained `linear` or `affine`, so that generic code cannot forget a substructural obligation.
   Inside the generic declaration, values of a parameter with any of the three constraints SHALL
   follow every rule of this spec.
2. IF an Owned_Value type is supplied for a type parameter with none of those constraints, THEN THE
   Compiler SHALL report a compile error at the instantiation, except as criteria 3 and 4 state.
   Examples are `List<Engine>`, `Result<Token, string>`, `Task<Engine>` and `Func<Engine, int>`.
   These are Gaps G2 and G3.
3. An Owned_Type MAY name an abstract type instantiated with an Owned_Value type in the list of
   abstract types it implements, as in `public owned class Engine : IClonable<Engine>`. An Owned_Value
   never reaches code typed against that abstract type (Requirement 2.2), so the instantiation only
   checks the implementation.
4. The intrinsic `ValueTask<TResult>` SHALL accept an Owned_Value type as `TResult`, because its
   result is reachable only by consuming the linear task. Any other `TResult` SHALL satisfy
   Requirement 4.1. So `ValueTask<Engine>`, `ValueTask<int>` and `ValueTask<void>` are accepted, and
   `ValueTask<List<int>>` is refused (Gap G3).
5. A generic Owned_Type's other type arguments SHALL satisfy Requirement 4.1.
6. A projected parameter can be owned in one instantiation and ordinary in another.
   Apply [generic discipline and borrow contracts](../generic-discipline-and-borrow-contracts/requirements.md)
   to its fields, captures and conditional members. The ordinary ownership state table still applies.

#### Example

```mist
public static owned T Fresh<T>(readonly ref T source) where T : owned, IClonable<T>
{
    return source.Clone();   // owned: a Fresh value of an owned type is owned
}
```

### Requirement 6: Clone

**User Story:** As a Mist developer, I want `Clone()` to give an exclusive, fully unique object for an
owned type and a fresh object for an ordinary type, so that a clone is always safe to own or change.

#### Acceptance Criteria

1. An Owned_Type's `Clone()` SHALL return `owned T`, a fully unique copy. THE Compiler SHALL accept
   it as implementing `IClonable<T>`, whose `Clone()` returns `T`. This revises ownership-v2
   Requirement 8.1 and the exact-match rule of ownership-system Requirement 9.1 for this one case.
2. An Ordinary_Type's `Clone()` SHALL return a Fresh `T`. THE Compiler SHALL verify that every return
   in its body is Fresh, and SHALL report a compile error at any return that is not. For example,
   `public Cache Clone() { return Shared; }` is refused.
3. Every call to an Owned_Type's `Clone()` names the concrete type or a type parameter constrained
   `owned`, `linear` or `affine`, and yields `owned T`. An Owned_Value never reaches code typed
   against `IClonable<T>` (Requirement 2.2).
4. THE purity analysis SHALL count a verified Fresh `Clone()` result as created by the scope, as it
   counts `new`.
5. Auto-clone (ownership-v2 Requirements 6.9, 8.2 to 8.4 and 8.6 to 8.13) SHALL apply when the source
   of a move into an owned destination is a Lease of an Owned_Value. A clone is not a move, so
   Requirement 9 does not refuse it. No shared source of an Owned_Type exists.
   - The owned destination is one ownership-v2 Requirement 6.9 names: an `owned` local, a field of
     an Owned_Value or an `owned` parameter. Requirement 11.1 adds a parameter a .NET member
     declares. An `owned` return and the value an Exchange_Operator stores are not among them: there
     the developer calls `Clone()`.
   - The source is a Lease name. A field, and a `borrowed ref` parameter, are refused by
     Requirement 9.1 instead, and the developer calls `Clone()`.
   - A local declared with `var` is never made owned by a clone (Requirement 21.9).
   - The inserted `Clone()` is a call like any other, judged from `Clone()`'s signature
     (Requirement 21.5).
6. THE Compiler SHALL keep ownership-v2 Requirement 6.11 for owned structs: copying one into an owned
   place is a construction. From its owner the copy is a move of the source (Requirement 9.3). From a
   Lease it is a clone (criterion 5).
7. Expressing criteria 1 and 2 in a single generic signature for `IClonable<T>` needs generic
   disciplines. Until then the rule is stated per kind of type.
8. Standard SHALL declare `IClonable<T>.Clone()` at the level `readonly ref`, written
   `with readonly ref`, so that a clone can be taken through a `frozen` or `readonly ref` Lease
   (Requirement 21.6). It states no purity promise, so a `Clone()` that writes a static still fills
   it. A `Clone()` of an Owned_Type that changes its receiver needs a higher level and does not
   fill it. A member of an Ordinary_Type has no level, so its `Clone()` fills it as before.

### Requirement 7: Object Borrow and Slot Borrow

**User Story:** As a Mist developer, I want `borrowed` to lend the object and `borrowed ref` to lend
the slot, so that I can tell from the signature whether I get the same object back.

#### Acceptance Criteria

1. An Object_Borrow `borrowed T` SHALL lend the object, depending on the kind of type:
   - **a class:** it lends the reference. The lender gets the same instance back; the instance may
     have changed, and its owned fields may now hold new instances.
   - **a struct:** it lends the lender's value. The `borrowed` name denotes that value, not a copy
     of it: a change made through the name is a change to the lender's value, and the lender is
     held while the name lives as a class lender is. A `frozen` or `readonly ref` name of a struct
     denotes the lender's value in the same way, and no change can be made through it. A `linear`
     or `affine` struct is an owned struct and is lent the same way.
   - **a union, an optional or a tuple:** it lends the lender's value, as a struct is lent. A
     `borrowed` name of one denotes the lender's union, optional or tuple, and a change made
     through the name, through a pattern variable bound from it or through one of its elements is
     a change to the lender's value. A `frozen` name of one denotes the lender's value in the same
     way, and no element, member or field of the value can be written or replaced through it. A
     member that is an ordinary class stays a Shared_Reference inside it: the object it refers to
     can still be changed, since no Tier of the name reaches that object. WHEN
     a value of a member type is lent to a `borrowed` parameter of a union or optional type, as a
     `Gauge` local is to a `borrowed Gauge | Meter` or a `borrowed Gauge?` parameter, the name
     SHALL denote the lender's value all the same.
2. In a member of an owned struct, `this` SHALL denote the receiver's Storage_Location. A member
   whose `this` tier is `borrowed` changes the receiver, not a copy. The receiver is lent in place
   at the member's level, as a class receiver is.
3. A Slot_Borrow `borrowed ref T` SHALL lend the Storage_Location. The callee MAY change the value in
   place, or leave a different value of the location's declared type in it. Afterwards the caller
   SHALL keep only what that declared type guarantees. It forgets every other fact it held about the
   location, including a narrowed type and the values of `init` members, as it would after `=`.
4. THE Compiler SHALL accept only an Owning_Slot in the Live state as a Slot_Borrow argument. IF the
   argument is the Storage_Location of a `borrowed`, `frozen` or `readonly ref` binding, THEN THE
   Compiler SHALL report a compile error: that location holds a Lease, not ownership.
5. A `borrowed ref` parameter MAY be passed on as `borrowed ref`, `borrowed`, `frozen` or
   `readonly ref`. A `borrowed` parameter SHALL NOT be passed on as `borrowed ref`.
6. The call site SHALL write `ref` before a Slot_Borrow argument, as in `Rotate(ref this.current)`.
7. A Slot_Borrow SHALL apply only to Owned_Types (Requirement 3). On an Ordinary_Type a bare `ref`
   serves.
8. The specifier SHALL be written `borrowed ref`, in the order of `readonly ref`. A parameter written
   `ref borrowed`, the order the parameter grammar accepts today, SHALL be reported as a compile
   error naming `borrowed ref`. This revises ref-parameters Requirements 1.4, 9.1 and 14.6, which
   warn that `ref` with `borrowed` is redundant because "ref already implies a borrow". That text predates
   ownership-v2 Requirement 9.9. `ref` with `frozen` keeps its warning where the parameter is valid,
   on a Copyable_Value. Criterion 1.7 and Requirement 3.1 judge that parameter as they judge any
   specifier: on an Owned_Value it has no Tier, and on an Ordinary_Type its `frozen` is refused.
9. A borrow that selects existing storage SHALL keep the selected location as its lender through
   narrowing, optional or union injection, pattern binding, generic forwarding, a `switch`, a `??`
   and any combination of them. Evaluate each receiver, index and selector once in language order.
   Only the selected path supplies the location. A write through the loan SHALL reach that lender
   and leave unselected lenders unchanged by the borrow. Requirement 21 still checks every
   possible Place statically.
10. A temporary with no lender MAY receive storage for its lifetime. A separate copy of an existing
    lender SHALL NOT hide a write or change what aliases observe, including on exceptional exits.
    The same rule applies to both struct and class closings of a generic member.

#### Example

```mist
public owned class Session
{
    int Id;
    Session? Next;
    public Session(int id) { this.Id = id; this.Next = void; }
}

void Rotate(borrowed ref Session s)
{
    owned Session old = s =: new Session(2);   // the caller's location now holds Session 2
}

void Steal(borrowed Session s)
{
    owned Session mine = s =: new Session(2);  // refused: s's own location holds a lease
    owned Session? next := s.Next;             // fine: s's fields are owning slots
}
```

### Requirement 8: The Exchange Operators

**User Story:** As a Mist developer, I want to take a value out of a slot only by putting another in,
so that no owned slot is ever empty and no intrinsic is needed.

#### Acceptance Criteria

1. THE grammar SHALL add the tokens `:=:`, `:=` and `=:`. None of them appears in a valid program
   today.
2. Each operand that an operator reads or writes SHALL be a Storage_Location named from the current
   scope: a local, a parameter, a field path or an array element. Replace may also name the backing
   storage of an auto-property under criterion 5. A Storage_Location outside the current scope SHALL
   be reached only through a `borrowed ref` parameter.
3. **Swap.** `a :=: b;` SHALL be a statement that exchanges the contents of two writable
   Storage_Locations of the same type. For an Owned_Value type they SHALL be two distinct Owning_Slots,
   and neither SHALL be reached through the other: `cur :=: cur.Next;` is refused, because the second
   store would find another location than the one the first read named.
4. **Take.** `a := b;` SHALL be a statement:
   - it SHALL read `b`'s value, store `b`'s default in `b`, end the old value of `a` (criterion 6),
     and then store the value read into `a`;
   - `b`'s type SHALL be defaultable, and `T?` always is, since it fills with `void`;
   - `a` and `b` SHALL be distinct;
   - for an Owned_Value type, `a` SHALL NOT be reached through `b`: `cur.Next := cur;` is refused,
     because the store would find another location than the one written once `cur` holds its
     default. `cur := cur.Next;` is accepted;
   - `a` MAY be a new local. Its declared type SHALL be `b`'s type (`owned Node? top := this.head;`),
     or it is inferred from `b` (`owned var top := this.head;`).
5. **Replace.** `slot =: value` SHALL be an expression:
   - it SHALL evaluate `value`, then read the slot's old value, then store `value` in the slot, and
     yield the old value;
   - it SHALL have the precedence of `=` and associate to the right, so `old = s =: v` is
     `old = (s =: v)`;
   - a result that is not used SHALL end at the end of its statement (criterion 6);
   - an auto-property SHALL be accepted as the slot when its getter and write accessor are both
     automatic and accessible, and a write through that accessor is legal at the expression.
     Judge the read and replacement as operations on the same backing slot, with the field rules
     for ownership, evaluation order and construction state.

   A replace with a default value is a take written as an expression:
   `new Node(value, this.head =: void)`.
6. A value an operator ends, whether the old value of a take's receiver or an unused replace result,
   SHALL be handled as a value reaching the end of its scope at that point, under drop-semantics'
   scope-exit rules for its discipline. Where those rules would refuse a value's scope ending
   unconsumed, the operator SHALL be refused.
   For a relevant value, apply [drop-semantics §4](../drop-semantics/requirements.md#requirement-4-auto-drop-insertion-at-scope-exit)
   to the construction state as well as the payload. Swap exchanges both states. Take transfers
   the source state and clears it at the vacated location. Replace yields the old state with the
   displaced value and installs the new state with its input. An unused result ends at statement
   exit. A never-constructed default owes no release even after transfer into a local.
7. FOR an Owned_Value type, an Exchange_Operator is both a write and a move of each location it takes
   from, so:
   - each such location SHALL be an Owning_Slot in the Live state of the ownership truth table;
   - each SHALL be writable, so not a `readonly` field and not an `init` member outside construction;
   - the value put in SHALL be proven owned;
   - the value the operator yields, or hands to the receiving location, SHALL be owned.
8. FOR an Ordinary_Type, THE Compiler SHALL apply no ownership rule. Each location SHALL still be
   writable, and take SHALL still need a defaultable type. `a[i] :=: a[j]` on an `int[]` is accepted.
9. AFTER an Exchange_Operator writes a location, THE Compiler SHALL forget the facts it held about
   that location, as it does after `=`.
10. THE operators SHALL be lowered by the emitter. Standard SHALL NOT need an intrinsic or a library
    function for swap, take or replace.

#### Example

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

### Requirement 9: No Move Out of an Owning Slot Except by Exchange

**User Story:** As a Mist developer, I want a field or a lent slot never left empty, so that an owned
object is always complete.

#### Acceptance Criteria

1. IF code moves an Owned_Value out of a field, a tuple element or a `borrowed ref` parameter other
   than through an Exchange_Operator, THEN THE Compiler SHALL report a compile error that names `:=` and `=:`. For
   example, `owned var x = this.Field;` is refused. This removes partial moves and the composite Moved
   state (owned-fields Requirement 16, criteria 2, 6 to 8, 11 and 16). The refusal holds through
   whatever binding the field is reached, and Requirement 6.5 does not turn it into a clone.
2. Criterion 1 SHALL NOT apply inside a type's own `Drop()`. That `Drop()` consumes the whole object,
   and drop-semantics Requirements 10.7 and 12.2 let it consume the object's fields.
3. Moving out of an owned local or an owned parameter SHALL keep the rules of ownership-v2
   Requirement 6.
4. A bare `ref` carries no ownership (ownership-v2 Requirement 9.9), so no alias reaches into an
   Owned_Value unseen. This criterion concerns the Owned_Value that holds a location, so criterion
   1.12 does not switch it off for a Copyable_Value field.
   - IF a `ref` local would alias a location that holds an Owned_Value, or a field of an Owned_Value,
     THEN THE Compiler SHALL report a compile error. A `ref` local names storage, and nothing would
     keep the value that owns that storage in place while the alias lives.
   - IF a `ref` or `readonly ref` return would alias such a location, THEN THE Compiler SHALL report
     a compile error at the return. This extends ownership-v2 Requirement 9.9 to returns. No
     signature says which location a returned alias names, so no caller could judge it.
   - IF a bare `ref` argument, of any direction, names a location that holds an Owned_Value, THEN
     THE Compiler SHALL report a compile error (ownership-v2 Requirement 9.9). `borrowed ref` is
     the specifier that lends such a location.
   - A bare `ref` argument that names a Copyable_Value field of an Owned_Value SHALL be a Borrow of
     that field for the length of the call. Two such arguments MAY name two fields of one value.
   - IF a member that returns `ref` or `readonly ref` is called with a `ref` or `readonly ref`
     argument that names a Copyable_Value field of an Owned_Value, or on a receiver that is such a
     field, THEN THE Compiler SHALL report a compile error. The result may name that field, and it
     would outlive the call's Grant.
   - A `readonly ref` local or argument that names a Copyable_Value field of an Owned_Value SHALL be
     a Live View of that field, for the name's scope or the length of the call. The value that holds
     the field cannot be moved, replaced or ended meanwhile (Requirement 21.10).
5. Awaiting a task held in a field is a move out of that field, so criterion 1 applies to it. A field
   that is awaited is declared optional and taken first:
   `owned ValueTask<T>? pending := this.Pending;`.
6. Taking an Owned_Type apart by consuming it is the pending design of Requirement 18. Until then the
   Exchange_Operators and `Drop()` are the only ways a field's Owned_Value leaves its object.

### Requirement 10: Type Patterns on Owned Values

**User Story:** As a Mist developer, I want a type test to leave my value usable unless I ask to move
it, so that testing never consumes by accident.

#### Acceptance Criteria

1. WHEN a type pattern `x is T name`, or any other pattern that binds the scrutinee itself to a name,
   matches an Owned_Value, THE Compiler SHALL bind `name` as a Lease of `x` for the pattern's scope
   (Requirement 21.8).
   - **Tier:** the Lease's Tier is the Tier through which `x` is reached, capped at `borrowed`. For a
     local or a parameter that is its own Tier. For a field it is the Tier of the binding, or of
     `this`, through which the field is reached.
   - **Grant:** the ownership truth table SHALL grant the Lease from `x`'s state, as it grants a
     borrow, and `x` keeps ownership.
   - **While `name` is in scope:** `x` is in the lent state of that Tier (Requirement 21.8). Under a
     `borrowed` Lease it cannot be used at all, not even read; the program uses `name`. Under a
     `frozen` Lease it can still be read.
2. WHEN the scrutinee is a temporary owned value, such as a call result, the pattern variable SHALL be
   its owner, since nothing else holds it.
3. WHEN the pattern is written `x is owned T name`, THE Compiler SHALL move `x` into `name` on a match.
   `x` is consumed in the matching branch, and `name` is owned. `x` SHALL be an owned local, an owned
   parameter or a temporary. A field is refused under Requirement 9.1. The move is made at the match.
   A pattern written `owned` SHALL name its variable: `x is owned T`, with no name or with a
   discard, gives the moved value nowhere to go and is a compile error.
   Where a further condition then fails, the branch does not run, and `name` ends with its value at
   the end of the condition.
4. IF a property, positional or `var` subpattern binds an Owned_Value member, THEN THE Compiler SHALL
   report a compile error. An example is `x is Node { Next: var rest }`. A member is lent to a name
   by a declaration or by a type pattern on the field itself (Requirement 21.10), not by a
   subpattern.
5. A tuple deconstruction declaration such as `var (a, b) = pair;` consumes the whole tuple and SHALL
   remain permitted. From a Lease of a tuple, each name SHALL be a Lease of its element, at a Tier
   no higher than the source's.
6. The patterns of a `switch` expression's arms SHALL follow criteria 1 to 4. Mist has no `switch`
   statement. After an arm whose pattern is written `owned` and whose `when` guard can fail, the
   scrutinee may have been moved and ended (criterion 3). A later arm that tests or binds the
   scrutinee SHALL be refused. A discard arm `_` MAY follow. Where the guard of a plain pattern
   fails, the arm does not run, and a later arm MAY test or bind the scrutinee.
   - When an arm with a pattern variable runs, a temporary scrutinee SHALL end with that variable
     (criterion 2).
   - When a plain pattern, including `var name`, binds a temporary scrutinee and its guard fails,
     the switch SHALL retain the value if a later arm can test or bind it. If only discard arms
     follow, the value SHALL end with the binding at the end of the failed guard, before evaluating
     any discard guard or result.
   - A temporary scrutinee still held by the switch when an arm runs without binding it SHALL end
     at switch exit, after evaluation of that arm's result.
   - A switch SHALL apply the same release points to a temporary yielded by a nested switch or
     coalescing expression, including a value yielded by the inner arm's own owning binding.

### Requirement 11: The .NET Boundary

**User Story:** As a Mist developer, I want owned values to cross into .NET only as unique copies or
moves, so that .NET code can never alias an object Mist still counts as owned.

#### Acceptance Criteria

1. WHEN an Owned_Value is passed to a parameter a .NET member declares, of any type, THE Compiler SHALL
   treat it as a move into an `owned` parameter: the argument is consumed. This covers `object`, an
   interface, and a generic parameter. To keep the original, the caller passes a `Clone()`. IF the
   value is `linear`, or a union that can hold a `linear` value (Requirement 19), THEN THE Compiler
   SHALL report a compile error instead: .NET would never drop
   it, and drop-semantics Requirement 6.1 allows no way to forget a linear value. That holds for a
   clone Requirement 6.5 would insert as well.
2. IF a .NET-declared member is called on an Owned_Value receiver, THEN THE Compiler SHALL report a
   compile error. Examples are `engine.ToString()` and the `ToString` call that `$"{engine}"` makes.
   A Mist member serves instead.
3. IF a .NET-declared member returns a value of an Owned_Value type, THEN THE Compiler SHALL report a
   compile error, because nothing proves the value unique. The exception is an intrinsic type whose
   contract the emitter supplies, such as `ValueTask<TResult>`, which .NET returns fresh for each call.
4. A .NET `ref` parameter SHALL stay refused for an Owned_Value, under ownership-v2 Requirement 9.9.

### Requirement 12: Async Members

**User Story:** As a Mist developer, I want owned values and leases to stay sound across tasks, so that
concurrency never duplicates an owner.

#### Acceptance Criteria

1. IF an async member's result is an Owned_Value type, THEN THE Compiler SHALL report a compile error.
   Its task is a `Task<T>`, which may be awaited more than once
   ([structured-concurrency](../structured-concurrency/requirements.md)), so the result would be handed
   out more than once. This is part of Gap G3.
2. A Lease passed to an async member SHALL last until the task that call produces is awaited, and the
   lender SHALL stay in the corresponding lent state until then. In a sync context the call is awaited
   at once, so the Lease ends with the call.
3. An async block, or an expression under the `async` functor, SHALL NOT use an owned local or a
   Lease of the enclosing scope, `this` among them, except as a Lease argument under criterion 2.
   Moving one into the block is refused. Requirement 2.5 already refuses a capture.
4. Criteria 2 and 3 SHALL apply to an Owned_Value read from context as Requirement 20 states.
5. A task that holds a Lease passed as an argument SHALL be judged as Requirement 20.5 judges a task
   that holds a Lease read from context:
   - the call SHALL be awaited directly, or its result bound to a local declared for it, as in
     `var t = Use(a);`. That local SHALL NOT be assigned again, passed by `ref`, aliased by a `ref`
     local, or captured by a lambda or a local function. The call SHALL be the whole
     initializer: reached through a `switch`, a `??` or any other expression it is refused;
   - a call statement whose result nothing takes is a Discarded_Task (structured-concurrency
     Requirement 6.1). It holds what it was granted until its block exits, where it is awaited
     before anything that block declared ends;
   - any other first holder of the result is refused: an argument, a literal, and a local that
     already exists;
   - the Lease ends where the member's own body awaits the call or that local. An await inside an
     async block, a lifted expression, a lambda or a local function does not end it;
   - a task still pending where its lender's scope exits SHALL be awaited there, before the lender
     ends. The lender may be a Lease name;
   - a task that would leave the scope of a Lease it holds, by being returned or stored in a field or
     a collection, SHALL be refused;
   - a task passed as an argument stays in its caller's scope (structured-concurrency
     Requirement 7.7) and still holds its Leases when that call returns.
6. A call the `async` functor lifts SHALL hold what it was granted until its task is awaited, as
   criterion 2 states for a Lease. For this requirement the receiver of a call is one of its
   arguments, lent at the member's level on `this`. Where the lifted call itself produces a task,
   what it was granted is held until that inner task is awaited too. A struct held in a field of
   an Owned_Value is lent to such a task as Requirement 21.4 states. That concerns the Owned_Value
   that holds the field, so criterion 1.12 does not switch it off. The task of an async block
   SHALL hold, from the
   block's creation until that task is awaited, every Grant its body takes as an argument under
   criterion 3 or reads from context.
7. The storage identity required by Requirements 7.9 and 7.10 SHALL survive suspension, including
   suspension while evaluating a later argument. Selecting an argument with `switch` or `??`
   differs from selecting a resulting task under criterion 5. A backend refusal for an unsupported
   location SHALL identify the affected use and give a rewrite that preserves evaluation order.
   A successful return alone is insufficient if a write is lost on an exceptional exit.

### Requirement 13: Ownership Inference on Locals and Context Bindings

**User Story:** As a Mist developer, I want `var` to infer the tier an owned local needs, never a
shared reference.

#### Acceptance Criteria

1. THE Compiler SHALL keep owned-fields Requirement 18 for locals of an Owned_Value type, changing
   criteria 2 and 4: the downgrade order is `owned`, `borrowed`, `frozen`, `readonly ref`, and stops
   there. A Shared_Reference is never inferred.
2. IF no Tier in that order fits a local's uses, THEN THE Compiler SHALL report a compile error at the
   first use that is invalid under `readonly ref`.
3. A local of an Ordinary_Type SHALL be a Shared_Reference, and no Tier SHALL be inferred for it. This
   removes owned-fields Requirement 18.6, 18.7 and 18.10 for Ordinary_Types.
4. A `with` binding of an Owned_Value SHALL NOT be inferred. It names the installed value, held as
   Requirements 20.1 and 20.8 state, under
   [structured-context](../structured-context/requirements.md)'s rules for installed values.

### Requirement 14: Gaps This Spec Opens, and the Gate

**User Story:** As the language owner, I want every capability this spec takes away recorded with the
work that must restore it, so that the restoring work cannot land without it.

#### Acceptance Criteria

1. THE following SHALL be recorded as Gaps. Generic disciplines, which make a type parameter's
   discipline follow its argument, are the work that restores each one.

   | Gap | Lost | Probe that shows it is restored |
   |---|---|---|
   | G1 | A pure helper reading a changeable ordinary input, and a pure caller owning a generic container a factory returns | `pure int Size(frozen List<owned int> xs)` compiles and a pure scope calls it with a list it owns; a pure scope owns the `List<owned int>` an `owned List<owned int> Make()` returns |
   | G2 | A `Result` carrying an owned payload ([exceptions](../exceptions/requirements.md) Requirement 2.6) | `Result<Token, string> Make(int id)` compiles where `Token` is linear, and inspecting it moves the payload once |
   | G3 | Generic and array containers of owned values; owned containers of changeable ordinary payloads; functions and async results over owned values | `List<Engine>`, `Engine[]`, `Func<Engine, int>`, `ValueTask<List<int>>` and an async member returning `owned Engine` compile, and an owned type holds a `byte[]` field |

2. THE spec that introduces generic disciplines SHALL include each probe in criterion 1 among its
   acceptance criteria, and SHALL NOT be delivered until each probe passes.
3. Until G2 is restored, a fallible function that creates an Owned_Value SHALL return a union such as
   `Token | string`. A union follows its members' ownership (Requirement 4.4) and their disciplines
   (Requirement 19), so a linear `Token` held in the union is still dropped exactly once. Exceptions
   Requirement 2.6 is unmet in that interval.
4. THE following SHALL be removed without a restoring work named. Each comes back only through a spec
   of its own:
   - a linear or affine type holding an ordinary changeable, `relevant` or `Task` field
     (Requirement 4.3);
   - dynamic dispatch over Owned_Values through an abstract type, including default implementations
     (Requirements 2.2 and 2.3);
   - an Owned_Type with an ordinary base class (Requirement 1.2);
   - a static field of an Owned_Value type (Requirement 1.10);
   - properties, indexers, local-function results and lambda parameters of an Owned_Value type
     (Requirement 1.11);
   - calling a .NET member on an Owned_Value, including `ToString` and interpolation
     (Requirement 11.2);
   - a tuple that holds a linear, affine or `relevant` value, except a tuple literal that a
     deconstruction splits at once (Requirement 19 with drop-semantics' disciplines: only a union
     carries its members' disciplines, so no rule drops a tuple member by member);
   - calling, on an Owned_Value, a member of an extension block whose receiver is `unknown` or a
     bare type parameter (Requirements 2.2 and 5.2). An extension block has no constraint clause, so
     none of its type parameters can be constrained `owned`, `linear` or `affine`.

### Requirement 15: What Is Removed, and the Record for Owned Fields

**User Story:** As a future designer, I want to know why owned fields on ordinary types were removed
and what would justify bringing them back.

#### Acceptance Criteria

1. THE Compiler SHALL remove:
   - owned values in fields of Ordinary_Types (owned-fields Requirements 1 and 2,
     deep-ownership-types Requirements 9.2 and 10);
   - partial moves (owned-fields Requirement 16);
   - the binding-level ownership of ordinary types (ownership-v2 Requirements 1 and 2);
   - shared bindings of owned types (deep-ownership-types Requirements 7 and 8).
2. An owned field on an Ordinary_Type SHALL return only once a real case is stated: a type used both
   ways, where only its owned instances need the field. A reintroduction SHALL meet all three of these
   conditions:
   - It SHALL NOT bring back the problem this spec solves: an owned field reached through a shared
     parent cannot be trusted.
   - It SHALL NOT make the owned field worthless, for example by making it unusable whenever its
     parent is shared.
   - It SHALL NOT avoid the problem while keeping the field valuable by a requirement identical to
     owned types, such as forcing the parent always to be owned.

### Requirement 16: Amendments to Other Specs

**User Story:** As a reader of the specs, I want each earlier spec's conflicting text identified, so
that I know which statement holds.

#### Acceptance Criteria

1. THE following passages SHALL be read as revised by this spec:

   | Spec | Passages | Revised by |
   |---|---|---|
   | ownership-system | 3.5 to 3.8 and 4 to 7 (tiers on any type), 9.1 (exact specifier match), 14 (value types) | Requirements 3, 6.1 and 7.1 |
   | deep-ownership-types | 7, 8, 9.2, 9.3 and 10 | Requirements 1, 2 and 15 |
   | ownership-v2 | 1, 2, 4 (provenance on bindings of ordinary types), 5.5, 6.2, 8.1 to 8.4, 8.10, 8.11, 9.5, 9.6 and 12 | Requirements 1 to 6 |
   | owned-fields | 1, 2, 4.2, 16 (criteria 2, 6 to 8, 11, 16, 23 and 24), and 18.2, 18.4, 18.6, 18.7 and 18.10 | Requirements 4, 9, 13, 15 and 21.10 |
   | ownership-v2 | 7 (the truth table, stated for a variable) and 9.1 to 9.3, 9.7 and 9.8 (the lent states) | Requirement 21, which restates them for every place and adds the actions they lack |
   | ownership-system | 4.1, 4.2 and 5.1 (a Lease reaches only readonly members): for a method the member's level on `this` decides instead, and for a property or indexer accessor the declaration does | Requirement 21.6 |
   | purity | 3.1 and 3.2 (a promise adds no ownership tier for an ordinary caller, and only a promised scope consults it), for the level of an accessor and of an abstract member; 8.4 (the promise inferred for an abstract member), which sets no level | Requirement 21.6 |
   | ref-parameters | 5 (a `ref` local) and 6.3 (a `ref` return of a field reached through `this`), for a location inside an Owned_Value | Requirement 9.4 |
   | local-functions | 4.4 (`this` inside a local function): the local function has a level on `this`, and each call of it is a use of `this` | Requirement 21.6 |
   | owned-fields | 17.1 (the level counts a use of an instance field) and 17.5 (a method that uses no owned field needs no level): the level counts every use of `this` and is never less than `readonly ref` | Requirement 21.6 |
   | ownership-system | 4.6 and 13.4 (under a live view the owner may still change the object), for replacing an owned field | Requirement 21.2 |
   | drop-semantics | 5.8 (the holder of an installed value may be reinitialized inside the scope) | Requirement 20.1 |
   | structured-concurrency | 7 (a task local is an ordinary variable), for a local that holds a task that holds a Lease | Requirement 12.5 |
   | ref-parameters | 5 (a `readonly ref` local), for one that names a Copyable_Value field of an Owned_Value | Requirement 9.4 |
   | flow-sensitive-refinement-inference | 8.2 (the element a compound target names is both read and written), for a target reached through an Owned_Value that the value replaces: the store finds the place again | Requirement 21.7 |
   | ownership-system | design: "Scope-based lifetime model", kept as the length of a named Lease | Requirement 21.8 |
   | first-class-functions | 17.3 and 17.4 (a `readonly ref` or `frozen` variable is not reassigned), kept for every Lease name of an Owned_Value; 17.5 (the borrow tier's variable may be reassigned), which does not carry over: a `borrowed` name is bound once too | Requirement 21.9 |
   | purity | `frozen` inputs, `owned` parameters and `owned` returns of ordinary types; Requirement 6.3 and 6.4 and the input table | Requirement 3.5; Gap G1 |
   | substructural-field-discipline | 1 (a linear container holds any discipline) and 9.2 (`Task<T>` in a linear container); 5.3, 5.5 and 6.3 (a linear argument satisfies `relevant`) | Requirements 4.1, 4.3 and 5.2 |
   | drop-semantics | 11.3 and 11.4 (any type may contain relevant and unrestricted fields) | Requirements 4.1 and 4.3 |
   | first-class-functions | 17 (any ownership specifier on a `Func` variable) | Requirement 3.1 |
   | ref-parameters | 1.4, 9.1 and 14.6 (`ref` with `borrowed` or `frozen` is redundant), 9.3 (a `ref` to a `borrowed` variable) | Requirements 3.1, 3.3 and 7.8 |
   | exceptions | 2.6 (an owned payload) | Unmet until Gap G2 is restored |
   | book-content-authoring | 35.1, 35.2 and 35.5 (tiers on any type; structs satisfy every tier), 36.2 and 37.1 | Requirements 1.3, 1.4, 1.12, 3.1 and 7 |
   | ownership-keyword-revision | 7.3 to 7.5 and 8.1 to 8.5, and design Property 1 (tiers on any type and field) | Requirements 1.6 and 3.1 |
   | flow-sensitive-refinement-inference | design: the `owned var b = new Box()` example, and "an owned or exclusively held object" | Requirement 1.4 |
   | newtypes | design: a mutable class with owned fields | Requirement 1.6 |
   | structured-context | "Installed value access and cleanup", in the requirements and the design (the plain-parameter policy) | Requirements 1.7 and 3.3 |
   | structured-context | for a context value of an owned type: the introduction ("child tasks inherit the current context"); 3.1 (the clause takes no Tier); 7.1 ("read-only local variable": the binding is a Lease whose Tier Requirement 20.4 states, and only the name is not reassignable, as 7.5 says); 8.6 and 9.7 (a call through an abstract type is judged by the abstract signature's clauses); 9.3 and 10 | Requirement 20 |
   | structured-concurrency | 7.5 (no task in a field: a `relevant` type may hold one, but not a task that holds a Lease) and 7.6 (a task may be returned), for a task that holds a Lease | Requirements 4.3, 12.2, 12.5 and 20.5 |
   | first-class-functions | 7.7 (a method group converts to a function value) and 11 (captures), for a member that reads an owned context value | Requirement 20.6 |
   | drop-semantics | 5.9 (only a linear or affine installed value is protected from being consumed) | Requirement 20.1 |
   | disposable-drop-interop | 5.3 (a type holding an `IDisposable` field and a droppable field) | Requirements 1.6, 4.1 and 4.3 |
   | readonly-locals | 1.5 (`readonly owned var x`) | Requirements 1.4 and 3.1 |
   | top-level-statements | design: "Interaction with Ownership System" (owned variables at top level) | Requirements 1.4 and 13 |

2. Each spec in criterion 1 SHALL be edited to point to this spec at every passage it lists. Any
   passage in those specs that grants ownership to an Ordinary_Type, puts a Tier or an owned value on
   one, or permits a partial move SHALL be revised the same way, whether listed or not.

### Requirement 17: Samples, Book and Baseline

**User Story:** As a maintainer, I want every sample and book snippet that uses a removed feature
rewritten or removed, so that `AllFeaturesV2` and the book state only what the language allows.

#### Acceptance Criteria

1. Every sample and book snippet that uses the ownership keywords (`owned`, `borrowed`, `frozen` and
   `readonly ref`) or the `linear`, `affine` and `relevant` modifiers SHALL be checked against this
   spec. That is these samples:
   - `AsyncDropChaining`
   - `AutomaticClone`
   - `ClrRefReadonly`
   - `DropSemantics`
   - `FullAccessibilityModel`
   - `NewtypeClones`
   - `OpenUnions`
   - `Ownership` (its `StructCopyDemo.mist` was removed when the samples were brought into v3 form)
   - `Purity`
   - `ReadonlyLocals`
   - `RefParameters`
   - `ResourceTransfer`
   - `ResultFoundation`
   - `SubstructuralFieldDiscipline`

   It is also these 47 book snippets:
   - the 22 under `advanced/ownership` (the folder's 23rd, `derived-subclass-clone`, uses none of them;
     five more there, whose subject was a removed feature, were deleted: `non-owned-readonly`,
     `jagged-ownership`, `owned-field-declaration`, `partial-move` and `field-restoration`; `unrestricted`
     is now `shared-references`);
   - the 3 under `advanced/purity`;
   - the 8 under `advanced/drop-semantics`;
   - the one under `advanced/nested-scoping`;
   - the 2 under `advanced/readonly-contexts`;
   - the 3 under `advanced/ref-parameters`;
   - the 2 under `type-system/newtypes`;
   - the 4 under `advanced/substructural-field-discipline`;
   - `introduction/ticket-desk.mist`;
   - `advanced/dotnet-interop/ref-readonly-results.mist`.

   Each use this spec refuses SHALL be rewritten, or its demonstration removed.
2. The changes already known are these:

   | Where | What changes |
   |---|---|
   | `samples/Ownership/Program.mist` | Owned fields on ordinary types and binding-level ownership of ordinary types are gone; `PartialMoveDemo`, now in `ExchangeDemos.mist`, takes the field with `:=` (`owned var extracted := pair.Left;`) and refills it with `=:` in place of the partial move; `SlotBorrowDemo`, `ExchangeDemo` and `PatternDemo` are added (criterion 4), and `FieldLendingDemo` with the rewrite |
   | `samples/Ownership/StructCopyDemo.mist` | An owned field in an ordinary struct |
   | `samples/AutomaticClone` | Owned fields on ordinary types |
   | `samples/Purity/Program.mist` | `owned var` of `List`, `Counter` and `Dial` (in `Seeded`, `Counted`, `Run` and `Turned`), and the `frozen List<int>` input of `Size` |
   | `samples/NewtypeClones` and `samples/OpenUnions` | `owned T Clone()` on ordinary classes, which becomes a Fresh `T Clone()` |
   | `samples/DropSemantics` and `samples/ResourceTransfer` | Linear parameters and returns with no Tier (Requirements 1.7 and 1.8) |
   | `samples/SubstructuralFieldDiscipline` | `LinearHoldsPlain`, `AffineHoldsPlain`, `LinearHoldsRelevant`, `LinearTaskHolder<T>`, and `LinearValueTaskHolder<T>`'s awaited field (Requirement 9.5) |
   | `samples/ResultFoundation/Resources.mist` | `Result<Token, string>` and `owned Result<int, Token>`, which become unions (Requirement 14.3) |

3. THE baseline `samples/__baselines__/AllFeaturesV2.out` SHALL change only by the lines of the
   demonstrations criterion 1 rewrites or removes. Each changed line SHALL be listed in the delivery's
   evidence.
4. `samples/Ownership` SHALL gain demonstrations once they are implemented, banked under
   `samples/AGENTS.md`, of:
   - the Slot_Borrow;
   - the three Exchange_Operators;
   - both pattern forms.

### Requirement 18: Pending Design: Consuming Destructure

**User Story:** As a Mist developer, I want to take an owned value apart by consuming it, so that I
can move all of its fields out at once without exchanging each one.

#### Acceptance Criteria

1. Consuming destructure SHALL be designed after every other requirement of this spec is settled. It
   is the spec's stretch goal.
2. Its design SHALL keep the three invariants of the introduction. The source SHALL be consumed as a
   whole, so no partially moved object remains. A type's own `Drop()` (Requirement 9.2) and tuple
   deconstruction (Requirement 10.5) already consume a value this way.

### Requirement 19: Unions Carry Their Members' Disciplines

**User Story:** As a Mist developer, I want an optional or a union that holds a linear, affine or
relevant value to be treated as that value, so that `Token?` and `Token | string` never lose a
resource.

#### Acceptance Criteria

1. A value of a union type, an optional included, SHALL be treated at every point as the member it
   holds. Wherever drop-semantics calls `Drop()` on a value of a member's discipline, THE Compiler
   SHALL call it on a union-typed value that holds that member, and SHALL do nothing when the value
   holds a member with no `Drop()`, such as `void` or `string`. That covers:
   - the end of a scope, for a linear or relevant member;
   - the end of a `with` block, for any member with a `Drop()`;
   - a value an assignment replaces, or an Exchange_Operator ends (Requirement 8.6).
   The active member's construction state follows it through injection, selection and extraction.
   An untouched relevant payload retains its exemption under drop-semantics Requirement 4.
2. A linear member's `Drop()` SHALL still run exactly once. Moving the union, or moving its payload
   out with `u is owned T x` (Requirement 10.3), SHALL elide the union's own drop on that path, as a
   move elides it for a value held directly.
3. A union with a linear or affine member SHALL have one holder, and THE Compiler SHALL track its
   moves as it tracks the member's.
4. A field of a union type SHALL be treated as a field of its members' disciplines:
   - in its type's `Drop()`, declared or synthesized;
   - in the substructural-field-discipline matrix, where the strictest member decides.
5. The interim of Requirement 14.3 SHALL hold for a linear payload, as the example shows.

#### Example

```mist
public static owned Token | string Open(int id)
{
    if (id < 0) { return "negative id"; }
    return new Token(id);
}

public static void Use()
{
    owned var opened = Open(7);
    if (opened is owned Token token)
    {
        Console.WriteLine(token.Id);
    }                                 // token is dropped here, once
}                                     // on the other path opened holds a string: nothing is dropped
```

### Requirement 20: An Owned Value in Context Is Lent to Every Reader

**User Story:** As a Mist developer, I want an owned value I install with `with` to be lent to
everything that reads it from context, so that nothing can use it once the `with` scope has released
it.

#### Acceptance Criteria

1. A `with` scope that installs an Owned_Value SHALL hold it for the whole scope and SHALL release it
   when the scope exits, as [drop-semantics](../drop-semantics/requirements.md) Requirement 5 states.
   Nothing else releases it. WHILE the scope lasts, THE Compiler SHALL refuse every operation that
   moves, drops, exchanges out or replaces the installed value, of any Owned_Type, through the `with`
   binding, the holder it was taken from or any alias. A Slot Borrow of its location is refused as
   well, since the callee could replace it. Installing the value needs it Live, as a move does.
   Inside the scope the `with` binding, and a reference to the place the value was taken from,
   both name the installed value, and each uses it as a `borrowed` holder does (Requirement 21.3).
   A read from context is a Lease of that same value. When the scope exits, a value whose
   type has a `Drop()` ends there and a holder it was taken from is Moved; a value with no `Drop()`
   goes back to its holder, which is Live again. This revises drop-semantics
   Requirement 5.8, which let the holder be reinitialized inside the scope.
2. A read of an Owned_Value from context SHALL be a Lease of the installed value. THE Compiler SHALL
   treat every call of a reading member, under every rule of this spec, as a call that passes the
   value in context at that call as a Lease argument.
   - A member reads a context value when it declares a context clause for it, or when it calls a
     reading member at a point where no `with` scope in its own body has that context type installed,
     through any number of calls.
   - A call is any operation that runs a member's body: a method invocation, a construction with `new`
     together with the field initializers it runs, a property or indexer access, an operator, a
     conversion, and a `Drop()` the compiler inserts. Each is made at the point where the program
     runs it. The `Drop()` that releases an installed value runs after the scope has taken the value
     out of context, so it does not read that value from context.
   - The value in context at a call is the installation in force at that point of the calling member's
     body: the most recent `with` statement for that context type that precedes the call in the same
     or an enclosing block, or the innermost `with` block whose body contains the call, whichever was
     installed later. A `with` statement installs nothing for the calls before it. Where no
     installation is in force and the calling member itself reads the value, it is the Lease that
     member holds from its own caller.
3. THE Compiler SHALL derive what a member reads from context from the whole program. A member with no
   context clause stays transparent, as
   [structured-context](../structured-context/requirements.md) Requirements 9.3 and 10 state: its
   written signature does not change, and what it reads is inferred, as its `this` Tier is. A call
   dispatched through an abstract type, a type parameter's constraint or a trait's structural match
   reads what any member it can run reads: every filler of every type that can be its receiver, and
   any default implementation such a receiver uses.
4. A context clause of an Owned_Value type SHALL take no written Tier. Requirements 1.7 and 1.11 SHALL
   NOT refuse it, nor refuse a property, an indexer, an operator, a constructor or a local function
   for a read it makes from context. Each call of a reading member SHALL pass a Lease that is `frozen`
   when the members that call can reach only read the value, and `borrowed` when one of them changes
   it or uses it where only `borrowed` admits it. Each call is judged by what it reaches, not by the
   program's other readers. The Lease SHALL never be `readonly ref`, which would let the installer
   change the value while a pending reader reads it, and never `owned`: a read from context cannot
   move, drop or replace the installed value. So calls that only read may be pending together, and a
   call that changes the value excludes every other use of it until its Lease ends: at the call's
   return in a sync context, and when its task is awaited otherwise (Requirement 12.2). Two uses at
   once are decided exactly as for two Lease arguments of those Tiers.
5. Requirements 12.2 and 12.3 SHALL apply to that Lease as to a Lease passed as an argument. A task
   that a call of a reading member produces holds the Lease until the task is awaited. So does a task
   that an async block or an `async` functor produces, for every Lease its body reads from context.
   The installed value stays lent until then. A task that holds the Lease and is still pending when
   the scope that installed the value exits SHALL be awaited there, before the value is released. A
   task that would leave that scope while it holds the Lease, or, inside a reading member, leave that
   member's own call, SHALL be refused.
6. A lambda, a local function used as a value, or a method converted to a function value SHALL be
   treated as capturing that Lease when its body reads an Owned_Value from context. Requirement 2.5
   refuses the capture.
7. IF a member that fills a Native_Slot ([clr-slot-filling](../clr-slot-filling/requirements.md)) or
   implements a member of a .NET-declared interface reads an Owned_Value from context, THEN THE
   Compiler SHALL report a compile error. .NET may call that member when nothing has the value
   installed, or while the value is lent.
8. WHEN a `with` scope installs a Lease instead of an owned value (a `with` over a Lease, a `ref`, a
   field view or `this`):
   - the source SHALL stay lent for the whole scope, and an operation that would move, exchange,
     replace or drop the value the source holds SHALL be refused. The scope holds a Grant from the
     source: `borrowed` where a read under the installation needs it and `frozen` otherwise, and
     never more than the source can grant. Inside the scope the `with` binding, and a reference to
     the source, both name the installed Lease and use it at that Tier;
   - a read from context SHALL be a Lease no stronger than the one installed, and SHALL end no later.
     A read that only reads SHALL be admitted under any installed Tier, at the installed Tier where
     that is weaker than `frozen`. A read that changes the value SHALL be refused unless the installed
     Lease is `borrowed` or `borrowed ref`;
   - installing a binding or `this` SHALL count, wherever that binding's or `this`'s Tier is inferred,
     as a use of it at the Tier the reads under that installation need. For a Lease with a written
     Tier, a read that needs more SHALL be refused at the call that makes it.
9. A refusal under this requirement SHALL be reported once, at the operation the cited requirement
   refuses, and SHALL name the context type and a member through which the read is reached.
10. A context value of an Ordinary_Type is unaffected.

#### Example

```mist
public linear class Conn
{
    public int Id;
    public Conn(int id) { this.Id = id; }
    public void Drop() { Console.WriteLine($"closed {this.Id}"); }
}

static async int Fetch() with Conn c { await Task.Delay(30); return c.Id; }                 // reads the Conn
static async int Bump() with Conn c { await Task.Delay(30); c.Id = c.Id + 1; return c.Id; } // changes it

static Task<int> Later() { return async Fetch(); }  // refused: Later reads the Conn through Fetch,
                                                    // and the task would outlive Later's call

static async void Run()
{
    with var conn = new Conn(1);
    var a = Fetch();
    var b = Fetch();                  // accepted: both only read
    await Bump();                     // refused: Bump changes the Conn while a and b are pending
    await a;
    await b;
    var d = Bump();                   // accepted: nothing else is pending
    conn.Id = 9;                      // refused: d is pending and changes the Conn
    await d;
    func<int> f = () => Fetch();      // refused: the lambda would capture the Lease
}                                     // the Conn is closed here, once, after every reader has ended
```

### Requirement 21: How a Use Is Judged

**User Story:** As a Mist developer, I want every use of an owned value judged by one table, from the
state of the value and the signature of what is called, so that I can tell from a call and the
declaration it names whether it compiles.

#### Acceptance Criteria

1. **States.** On each path through a body, each Place SHALL be in exactly one state at each point:
   Live, LentReadonly, LentFrozen, LentRef or Moved.
   - A Place with Grants of more than one Tier outstanding is in the most restrictive of their
     states, in the order LentReadonly, LentFrozen, LentRef.
   - A local that has not been assigned yet is Moved: it holds nothing.
   - A field of `this` inside a constructor is definite-assignment's to judge before its first
     assignment (definite-assignment Requirement 1): that analysis refuses a read of the field, a
     use of `this` as a whole before every non-defaultable field is assigned, and a field left
     unassigned at the end. The first assignment of a field ends no value.
   - Where paths join, a use SHALL be allowed only if it is allowed in the state the Place has on
     each of them. A Place moved on one path and lent on another is refused whatever either state
     refuses.

   This restates ownership-v2 Requirement 7 for every Place, not only for a variable.
2. **Actions.** Every use of an Owned_Value SHALL be one of the actions below, and THE Compiler SHALL
   allow it only where this table says yes:

   | State | Read | Write | Live View | Freeze | Borrow | Slot Borrow | Move | Replace | End |
   |---|---|---|---|---|---|---|---|---|---|
   | Live | yes | yes | yes | yes | yes | yes | yes | yes | yes |
   | LentReadonly | yes | yes | yes | yes | no | no | no | no | no |
   | LentFrozen | yes | no | yes | yes | no | no | no | no | no |
   | LentRef | no | no | no | no | no | no | no | no | no |
   | Moved | no | no | no | no | no | no | no | yes | yes |

   - **Read** copies a Copyable_Value out of the value, or tests the value: its type, or whether it
     is `void`. **Write** changes a Copyable_Value in place.
   - **Live View**, **Freeze**, **Borrow** and **Slot Borrow** grant `readonly ref`, `frozen`,
     `borrowed` and `borrowed ref`.
   - **Move** gives the value up, and leaves the place Moved.
   - **Replace** stores a new value in the place and leaves the place Live. The value it held ends
     there, or, with an Exchange_Operator, is handed on. An Exchange_Operator is a Replace of each
     location it takes from, and needs that location Live as well (Requirement 8.7).
   - **End** is what happens to the value where its holder's scope exits (drop-semantics, and
     Requirement 19 for a union).

   The Read to Borrow and Move columns are ownership-v2 Requirement 7's table.
3. **The holder's level.** A use through a Lease SHALL also need the Lease's Tier to allow the action.
   A field is used at the level of the binding it is reached through.

   | Holder | Read | Write | Live View | Freeze | Borrow | Slot Borrow | Move | Replace |
   |---|---|---|---|---|---|---|---|---|
   | the owner | yes | yes | yes | yes | yes | yes | yes | yes |
   | `borrowed ref` | yes | yes | yes | yes | yes | yes | no | yes |
   | `borrowed` | yes | yes | yes | yes | yes | its fields only | no | its fields only |
   | `frozen` | yes | no | yes | yes | no | no | no | no |
   | `readonly ref` | yes | no | yes | no | no | no | no | no |

   This puts in one place what Requirement 7.5 and owned-fields Requirement 17.15 state. "Its fields
   only" is the Glossary's Owning_Slot: a field reached through a `borrowed` binding owns its
   contents, while the binding's own location holds a Lease (Requirement 7.4). A field is never moved
   out (Requirement 9.1). A Move from a Lease name into an owned destination is a `Clone()` call
   instead, where Requirement 6.5 allows one.

   Two holders are not in the table because each is one of its rows. Inside a `with` scope that
   installed it, an owned value is held as `borrowed` holds, through its holder's name and through
   the binding (Requirement 20.1). Inside a type's own `Drop()`, `this` is held as the owner
   holds, and its fields MAY also be moved out (Requirement 9.2).
4. **Which action a use is.** The position the value is used in SHALL decide the action:

   | Where the value is used | Action |
   |---|---|
   | an `owned` parameter, local, field, tuple element or return; a parameter a .NET member declares | Move |
   | a `borrowed` parameter or name | Borrow. A struct is lent as a class is: the name denotes the lender's value (Requirement 7.1) |
   | a `borrowed ref` parameter | Slot Borrow |
   | a `frozen` parameter or name | Freeze |
   | a `readonly ref` parameter or name | Live View |
   | the receiver of a member | the action of the member's level on `this` (criterion 6). A struct receiver is lent in place at that level, never copied (Requirement 7.2) |
   | a Copyable_Value field read, or written | Read, or Write, of that field |
   | a member called on a struct held in a field, which runs on the field in place | Read of that field when the member cannot change its receiver: it keeps a readonly promise, written or inferred from its own body, or .NET declares the member or its struct `readonly`. Write otherwise. Where the call's task is not awaited at once, the field is lent to the task instead, by a Live View or a Borrow (Requirement 12.6) |
   | a member called on any other Copyable_Value held in a field | Read of that field |
   | a test that binds no name: `x is T`, `x is void`, `x == void` | Read |
   | a bare `ref` argument that names a Copyable_Value field | Borrow of that field (Requirement 9.4) |
   | a `readonly ref` local or argument that names a Copyable_Value field | Live View of that field (Requirement 9.4) |
   | a value installed with `with` | the state a Move needs; then held for the scope (Requirement 20.1) |
   | an Owning_Slot assigned an Owned_Value | Replace. A Lease name is never assigned (criterion 9) |
   | a destination with no Tier | none: refused (Requirement 2) |

5. **Signatures only.** THE Compiler SHALL judge a call from the state of what the caller uses and
   from the signature of the member called: the Tiers of its parameters and its result, its level on
   `this`, the promises it states and the facts below. It SHALL NOT read the body of the member
   called, nor any summary of that body other than a fact a spec says is inferred. A call through an
   abstract type or a type parameter's constraint SHALL be judged from the abstract member's
   signature. Where that member's result is a type parameter the call binds to an Owned_Type, the
   result is `owned` (Requirements 1.3 and 6.3).

   A member SHALL prove each inferred fact from its own body and the signatures of what it calls.
   The fact then counts as written in its signature, for a caller in the same assembly or another.
   The inferred facts are:
   - a method's level on `this` when it writes no `with` clause (owned-fields Requirement 17);
   - what a member reads from context, and at which Tier (Requirement 20.3 and 20.4);
   - whether a member is readonly or keeps a purity promise it does not write (readonly-contexts
     Requirement 10 and [purity](../purity/requirements.md));
   - whether every return of a member is Fresh (Glossary).

   The Tier of a local (Requirement 13) is inferred too. It concerns no caller. What an abstract
   member reads from context is the one fact not proven from a single body: Requirement 20.3 derives
   it from every member that can fill it. An inferred promise counts as written for a member that
   has a body. For an abstract member, purity Requirement 8.4 infers a promise from every
   implementation in the program, and that inference does not set its level: criterion 6 reads only
   what an abstract member writes.
6. **A member's level on `this`** SHALL be one of `owned`, `borrowed`, `frozen` and `readonly ref`.
   For an instance member of an Owned_Type it is never less than `readonly ref`: every call on an
   Owned_Value uses the value. The level is:
   - for a method, the level its `with` clause writes, and with no clause the level owned-fields
     Requirement 17 infers: the least level that every use of `this` in its body needs. That counts
     a use of a field, a call on `this` at the called member's level, and `this` passed, matched or
     installed in context. `this` passed to a destination of Requirement 6.5 counts at `Clone()`'s
     level where its type can be cloned: the clone needs less than the move. A local function has
     a level on `this` of its own, proven from its own body as a method's is, and each call of it
     is a use of `this` at that level. So has a lambda.
     One that makes no use of `this` has no level. A function value made from a lambda or a local
     function that has a level captures `this`, which Requirement 2.5 refuses in an Owned_Type. For a method this
     level decides what a Lease may call, in place of the readonly-member rule of ownership-system
     Requirements 4.1, 4.2 and 5.1;
   - for a getter, `readonly ref` when it is an auto accessor, when it writes a readonly promise
     (`local readonly`, `pure`, or `readonly` on the property or indexer), or when its own body
     proves one: purity Requirement 8.2 infers a readonly promise for it, and its body uses `this`
     at no more than `readonly ref`. Otherwise it is `borrowed`. A getter that writes a promise is
     held to `readonly ref`, and one that keeps none may change its object. In an abstract type
     `get;` declares an abstract accessor, not an auto accessor;
   - for a setter or an `init` accessor, `borrowed`;
   - for an abstract member or an intrinsic member, which has no body to prove a level from: the
     level its `with` clause writes; with no clause and a written readonly promise (`readonly`, `local readonly` or `pure`),
     `readonly ref`; with neither, `borrowed`. IF a member that fills an abstract member needs a
     higher level than the abstract member states, THEN THE Compiler SHALL report a compile error at
     the filling member;
   - for a member of an extension block, whose receiver is its `this`: the level its `with` clause
     writes, and with no clause the level inferred for a method. An extension property's getter
     follows the getter rule;
   - for a `Clone()` the compiler derives, `readonly ref`. It states no purity promise.

   Inside a constructor and a field initializer, `this` is used at `borrowed`: the object is not yet
   anyone's to move. A call of `Drop()` is judged as drop-semantics Requirement 3 states: it consumes
   an affine or linear receiver. On any other Owned_Type `Drop()` is an ordinary member, called at
   its level.
7. **When a use is made.** WHEN an operand names the place of an Owned_Value (a local, a parameter,
   `this` or a field path), THE Compiler SHALL make that use when the operation that takes it runs:
   the call, for a receiver or an argument, and the store, for the target of an assignment. Naming the
   place before then is not a use and holds nothing.
   - Calls SHALL still run in the order written. A `Clone()` the compiler inserts for an operand runs
     when the call that takes the operand runs, after the calls written among that call's operands.
   - A Copyable_Value is read where it is reached.
   - An operand that may be one of several Places, as `a ?? b` and a `switch` are, is a use of each
     of them.
   - A `Clone()` the compiler inserts views its source only while it runs: that view has ended when
     the taking call's own uses are judged.
   - A compound assignment is its expansion: `t op= v` is `t = t op v`, and `t++` is `t = t + 1`.
     A Copyable_Value target is read where it is reached, and an Owned_Value target is used by its
     operator's call when that call runs. The value runs, and the store then looks the target's
     place up again. The calls and index expressions of the target still run once
     (flow-sensitive-refinement-inference Requirement 8.2).
   - The uses one call makes SHALL be made together when it runs, and each SHALL also be allowed in
     the state the call's other uses leave: each of its other Grants as outstanding, and a value it
     moves as Moved. So a `borrowed` or `borrowed ref` Grant, or a move, excludes every other use of
     the same value, of a value it is reached through and of its fields, while `frozen` and
     `readonly ref` Grants may share a value (ownership-v2 Requirements 9.7 and 9.8).
8. **How long a grant lasts.** The lender SHALL be in the grant's state for the grant's length, and
   SHALL return to its earlier state when the grant ends:
   - a grant to a call lasts until the call returns, and where the call produces a task, until that
     task is awaited (Requirement 12);
   - a grant to a name (a Lease local, a pattern variable or a `with` binding) lasts until the end of
     that name's scope, whether or not the name is used again. A pattern variable's scope starts
     where its pattern matches. In the condition of an `if` or a loop it covers the rest of the
     condition and the branch or body that runs when the condition holds. In a `switch` arm it
     covers the rest of the arm. Anywhere else it covers the rest of its statement;
   - where a scope exits, what it declared ends in reverse order of declaration, as drop-semantics
     Requirements 4.5 and 13.1 state: a Lease name's Grant ends, a task local is awaited, and a value
     ends. A body's owned parameters end at its exit, after every local, in reverse order. A task that still holds a Grant from a name or a value SHALL be awaited before that name
     or value ends (Requirement 12.5). An early exit, by `return`, `break` or `!`, ends
     every scope it leaves in the same way.
9. **Lease names.**
   - A Lease name SHALL NOT be assigned after its declaration, whatever its Tier. A Lease has one
     source, and to borrow another value the program declares another Lease.
   - A Lease local SHALL be declared with its source: `frozen Gauge f;` is refused.
   - A Lease local of a class type SHALL NOT be declared from a Fresh value, from a field of one,
     or from any value nothing owns. A pattern variable that binds a temporary is its owner
     (Requirement 10.2), and the value ends where the pattern's scope ends. An argument is not a declaration: a temporary MAY be lent to a
     call, and ends after it. A `borrowed` name of a struct type denotes its lender's value
     (Requirement 7.1).
   - A local declared from a construction or an `owned` result is `owned`: nothing else could own
     the value. So is a local declared with no initializer. Requirement 13 chooses a Tier only for
     a local declared from another Place. Where the initializer may be one of several Places, the
     Tier SHALL be one that each of them can grant.
   - A local declared without a Tier from a Lease, with `var` or with a type, SHALL be a Lease of
     the same value, at a Tier the source can grant. It is never made `owned` by a clone.
10. **Fields.**
    - A field of an Owned_Value MAY be lent to a call or to a name, as in `frozen var f = c.M1;` and
      `c.M1 is Engine e`. The field is in the grant's state for the grant's length (owned-fields
      Requirement 16.3 to 16.5).
    - Sibling fields SHALL keep their own states (owned-fields Requirement 16.22). A Copyable_Value
      field is a Place too: reading or writing it is a use of that field, not of the value as a
      whole, so a lent sibling does not refuse it.
    - A use of a field SHALL also be allowed by the state of each value it is reached through
      (owned-fields Requirement 16.19 to 16.21). A field of a Moved value cannot be used at all:
      Replace and End are allowed on a Moved Place itself, never through one (owned-fields
      Requirement 16.18).
    - A use of a value as a whole is every use of it other than a use of one of its fields: passing,
      lending, moving, replacing, exchanging or ending it, installing it in context, or calling a
      member on it. It SHALL also be allowed by the state of each field reachable through the value,
      at any depth. So a value is as restricted as its most restricted field (owned-fields
      Requirement 16.9, 16.10 and 16.12 to 16.14). A value with a Moved field cannot be used as a
      whole at all. A field is Moved only inside its type's own `Drop()` (Requirement 9.2).
    - A call on a value that has a lent field is a use of the whole value, judged from the called
      member's signature like any other. Owned-fields Requirement 16.23 and 16.24, which judged it by
      the fields the member touches, are removed: no signature states which fields a member touches.
11. **Conversions.** A conversion that names no function is not a use: an upcast, a widening into a
    union or an optional, an identity cast, or a narrowing with `as`. Where it succeeds its result is
    the same value, and whatever takes the result uses the operand. A move through a narrowing moves
    the operand whether or not it succeeds. A newtype conversion of an Owned_Value
    ([newtypes](../newtypes/requirements.md) Requirements 2.4, 2.5 and 10) is judged as the copy it
    is: for a struct as Requirement 6.6 judges a copy, a Move from its owner and a clone from a
    Lease, and for a class as a `Clone()` call. A conversion operator a program declares is a call,
    judged from its parameter's Tier.

#### Example

```mist
public owned class Gauge
{
    public int V;
    public int Hits;

    public Gauge(int v)
    {
        this.V = v;
        this.Hits = 0;
    }

    // An auto accessor: needs readonly ref.
    public int Limit { get; }

    // Changes its object, so it keeps no readonly promise: needs borrowed.
    public int Counted
    {
        get
        {
            this.Hits = this.Hits + 1;
            return this.V;
        }
    }
}

public owned class Holder
{
    public Gauge Inner;
    public Gauge Spare;

    public Holder()
    {
        this.Inner = new Gauge(1);
        this.Spare = new Gauge(2);
    }
}

static void Look(frozen Gauge g)
{
    Console.WriteLine(g.V);
}

// May change h, and may leave a new Gauge in h.Inner.
static int Tune(borrowed Holder h)
{
    h.Inner = new Gauge(90);
    return 4;
}

static void Run()
{
    // h owns the Holder: Live. Both fields are Live.
    var h = new Holder();

    // Tune(h) runs first: a borrow of h, which ends when it returns.
    // The store then writes V of the Gauge h.Inner holds now.
    h.Inner.V = Tune(h);

    // h.Inner is LentFrozen until f's scope ends. h.Spare stays Live.
    frozen var f = h.Inner;

    // Allowed: the sibling is Live.
    h.Spare.V = 5;

    // Refused: h.Inner is LentFrozen.
    h.Inner.V = 5;

    // Refused: a borrow of the whole Holder while one field is lent.
    var n = Tune(h);

    // Refused: Counted needs borrowed, and f is frozen.
    var c = f.Counted;

    // Allowed: an auto accessor needs only readonly ref, which frozen grants.
    var l = f.Limit;

    Look(f);
}
```

### Out of Scope

- Generic disciplines: a type parameter whose discipline varies by instantiation (Requirement 5.6).
- Judging a call on a value by which of its fields the called member touches (owned-fields
  Requirement 16.23 and 16.24, which Requirement 21.10 removes). No signature states it.
- Lending an owned member through a property, positional or `var` subpattern (Requirement 10.4).
- Per-method `this` tiers beyond owned-fields Requirement 17 as it stands.
