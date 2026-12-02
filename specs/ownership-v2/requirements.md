# Requirements Document

## Introduction

[Ownership-v3](../ownership-v3/requirements.md) revises this spec: only an owned type can be owned. Where the two conflict, ownership-v3 holds. Each revised passage carries a note saying what holds now.

This document specifies the requirements for **Ownership v2** — a second-generation ownership system for the Mist programming language. This is a redesign of the existing deep ownership system (spec: `deep-ownership-types`) based on fundamental design insights discovered during implementation.

**Core semantic shift:** Ownership moves from a type-level property to an instance/binding-level property. Any type can be owned at the binding level via `owned var`. The `owned` keyword on types survives with a new meaning: a cooperation contract where the type author guarantees that all mutations maintain ownership invariants internally.

> **Revised by [ownership-v3](../ownership-v3/requirements.md) Requirements 1.1 and 15.1.** Ownership is a property of the type again. Only an owned type can be owned, and `owned` on a binding of an ordinary type is a compile error.

**What this redesign changes:**
- Removes the v1 owned-type field restriction (all fields must be owned types)
- Removes the `owned` field modifier on individual fields
- Removes struct ownership inference (any type can be owned at binding level)
- Removes `MIST_OWN_FIELD_NOT_OWNED (historical)` diagnostic
- Removes the structural "is this type eligible for ownership" check (the old meaning of `MIST_OWN_TYPE_REQUIRES_OWNED (historical)`)
- Adds method call tier restrictions for non-owned types on owned bindings
- Adds field assignment provenance enforcement on owned bindings
- Adds `IClonable<T>` interface for shared-to-owned bridging
- Redefines `owned` on types as a cooperation contract

**What stays the same:**
- `owned var x = ...` — instance-level ownership binding
- `owned T param` — caller must move ownership in
- `owned T` return — handing out a fresh owned value
- Move semantics (`owned var y = x` makes x dead)
- Lending system (borrowed, frozen, readonly ref from owned bindings)
- Ownership state truth table (Live, LentReadonly, LentFrozen, LentRef, Moved)
- Zero runtime cost — purely compile-time enforcement, erased in emitted C#

## Glossary

- **Owned_Binding**: A variable declaration using `owned var x = ...` or `owned T x = ...`. The binding guarantees the variable is the unique owner of the value and its entire object graph. Valid for any type (owned or non-owned).
  > **Revised by [ownership-v3](../ownership-v3/requirements.md) Requirement 1.4.** An owned binding is valid only for an owned type.
- **Owned_Type**: A class or struct declared with the `owned` modifier. The type author guarantees cooperation with ownership semantics — all field assignments inside the type come from move operations or fresh allocations. This is a contract, not a field restriction.
  > **Revised by [ownership-v3](../ownership-v3/requirements.md) Requirements 1 and 4.1.** An owned type is owned from its creation, and each of its fields has an owned type, an Unchangeable type or a type parameter constrained `owned`, `linear` or `affine`.
- **Non_Owned_Type**: A type without the `owned` modifier. When held in an owned binding, non-owned types appear readonly — only direct field assignment (with provenance proof) and readonly methods are available.
  > **Revised by [ownership-v3](../ownership-v3/requirements.md) Requirement 3.1.** An ordinary type is never held in an owned binding and carries no tier.
- **Cooperation_Contract**: The guarantee an owned type author makes: the compiler verifies that all field assignments inside the type's methods come from owned sources (parameters declared `owned`, constructor calls, or owned-returning functions). No external aliases leak into the object graph through mutations.
- **Field_Assignment_Provenance**: The rule that when assigning to a field of an owned-bound instance, the source must be owned (move from an owned binding, constructor call, or owned-returning function). If the source is not owned but implements `IClonable<T>`, the compiler implicitly calls `.Clone()` to produce an owned value.
  > **Revised by [ownership-v3](../ownership-v3/requirements.md) Requirements 4.1 and 6.5.** Provenance binds only the fields of an owned type. Implicit cloning applies only when the source is a lease of an owned value; no shared source of an owned type exists.
- **IClonable**: An interface `IClonable<T>` that bridges from shared to owned. When assigning to an owned destination from a non-owned source, if the type implements `IClonable<T>`, `.Clone()` produces a fresh owned value.
  > **Revised by [ownership-v3](../ownership-v3/requirements.md) Requirement 6.** No shared source of an owned type exists, so `Clone()` does not bridge a shared value into ownership. An owned type's `Clone()` returns `owned T`; an ordinary type's returns a Fresh `T`.
- **Unchangeable**: Said of a type whose values cannot change once constructed: a value type none of whose fields holds a Changeable_Object, `string`, an enum, `void`, or a `readonly` type that holds nothing changeable.
- **Changeable_Object**: An object whose type is not Unchangeable.
- **Readonly_Method**: A method that does not mutate any field of `this`. Determined by readonly inference or explicit annotation.
- **Mutable_Method**: A method that mutates at least one field of `this`.
- **Move_Semantics**: The act of transferring a value from one binding to another. After a move, the source binding is dead and inaccessible.
- **Compiler**: The Mist compiler pipeline including lexer, parser, semantic model, and type checker.
- **Type_Checker**: The analysis phase that enforces ownership rules at compile time.
- **Parser**: The syntax analysis phase that recognizes ownership-related keywords.
- **CSharp_Emitter**: The backend that generates C# code from the Mist semantic model.

## Requirements

### Requirement 1: Owned Binding — Non-Substructural Types Can Be Owned

> **Revised by [ownership-v3](../ownership-v3/requirements.md) Requirements 1.4 and 15.1.** Only an owned type can be held in an owned binding. `owned` on a binding of an ordinary type is a compile error, so binding-level ownership of ordinary types is removed.

**User Story:** As a Mist developer, I want to declare any non-substructural type as owned at the binding level, so that I can get unique ownership guarantees regardless of whether the type is declared `owned`.

#### Acceptance Criteria

1. WHEN a variable is declared with the `owned` specifier (e.g., `owned var x = new Foo()`), THE Parser SHALL attach an owned ownership specifier to the variable declaration node.
2. WHEN a variable is declared with the `owned` specifier and an explicit type (e.g., `owned Foo x = new Foo()`), THE Parser SHALL attach an owned ownership specifier to the variable declaration node.
3. WHEN an owned binding is declared with an initializer whose type is a non-substructural type (an unrestricted type or a type declared `owned`), THE Type_Checker SHALL accept the declaration — the type does not need to be declared `owned`.
   > **Revised by [ownership-v3](../ownership-v3/requirements.md) Requirement 1.4.** The type must be an owned type. An ordinary type is refused.
4. IF an owned binding is declared with an initializer whose type is a substructural type (`linear`, `affine`, or `relevant`), THEN THE Type_Checker SHALL report a compile error indicating that the `owned` binding specifier cannot be applied to substructural types — those types already carry their own usage discipline through drop semantics, and layering ownership tracking on top is neither necessary nor sound.
   > **Revised by [ownership-v3](../ownership-v3/requirements.md) Requirements 1 and 3.1.** A `linear` or `affine` type is an owned type, so `owned` applies to it. A `relevant` type is an ordinary type, so `owned` on it stays a compile error.
5. WHEN an owned binding is declared, THE Type_Checker SHALL verify that the initializer is a value-producing expression that yields unique ownership: a constructor call (`new`), a call to a function returning an owned value, or a move from another owned binding (see Requirement 6 for move rules including implicit cloning).
6. IF an owned binding is declared with an initializer that does not yield unique ownership AND cannot be resolved via move semantics (Requirement 6), THEN THE Type_Checker SHALL report a compile error indicating that an owned binding requires a uniquely-owned value.

### Requirement 2: Method Call Rules — Non-Owned Types on Owned Bindings

> **Removed by [ownership-v3](../ownership-v3/requirements.md) Requirement 3.4.** No owned binding of an ordinary type exists, so these method call rules have nothing to apply to.

**User Story:** As a Mist developer, I want the compiler to restrict what methods I can call on an owned binding of a non-owned type, so that mutable operations that could break ownership invariants are prevented without requiring the type to opt in.

#### Acceptance Criteria

1. WHEN a non-owned type is held in an owned binding, THE Type_Checker SHALL permit readonly method calls on the instance.
2. WHEN a non-owned type is held in an owned binding, THE Type_Checker SHALL hide all mutable methods — the instance appears readonly from the binding's perspective.
3. WHEN a non-owned type is held in an owned binding, THE Type_Checker SHALL permit direct field assignment where the source satisfies field assignment provenance (Requirement 4) — this is the mechanism by which non-owned types in owned bindings can still have their fields updated safely.
4. IF code attempts to call a mutable method on a non-owned type held in an owned binding, THEN THE Type_Checker SHALL report a compile error indicating that mutable methods are not available on non-owned types held in owned bindings, and suggesting either declaring the type `owned` (cooperation contract) or using direct field assignment.

### Requirement 3: Method Call Rules — Owned Types on Owned Bindings

**User Story:** As a Mist developer, I want owned types to have full method access when held in owned bindings, so that the type author's cooperation contract grants full mutability.

#### Acceptance Criteria

1. WHEN an owned type is held in an owned binding, THE Type_Checker SHALL permit all method calls (readonly and mutable) on the instance.
2. WHEN an owned type is held in an owned binding, THE Type_Checker SHALL permit direct field assignment where the source satisfies field assignment provenance (Requirement 4).
3. THE Type_Checker SHALL permit mutable method calls on owned types because the cooperation contract guarantees that all internal mutations maintain ownership invariants — the compiler verifies this guarantee by checking that all field assignments within the type's method bodies come from owned sources (this is not blind trust; the contract is enforced at the type definition site).

### Requirement 4: Field Assignment Provenance

> **Revised by [ownership-v3](../ownership-v3/requirements.md) Requirements 1.4 and 4.1.** Provenance binds only the fields of an owned value, which accept only a value proven owned. An ordinary type is never owned, so its field assignments carry no provenance rule.

**User Story:** As a Mist developer, I want the compiler to enforce that when I assign to a field of an owned-bound instance, the source value is also owned, so that non-owned aliases cannot leak into the owned graph.

#### Acceptance Criteria

1. WHEN assigning to a field of an instance held in an owned binding, THE Type_Checker SHALL require that the source expression yields an owned value: a move from an owned binding, a constructor call (`new`), or a call to a function returning `owned T`. Move semantics (Requirement 6) apply — including implicit cloning for non-owned sources that implement `IClonable<T>`.
   > **Revised by [ownership-v3](../ownership-v3/requirements.md) Requirement 6.5.** Implicit cloning applies only when the source is a lease of an owned value.
2. IF the source expression for a field assignment on an owned-bound instance is a reference type that is not owned and cannot be resolved via move semantics (Requirement 6), THEN THE Type_Checker SHALL report a compile error indicating that field assignment on an owned binding requires an owned source.
3. WHEN the source expression is a value type (struct), THE Type_Checker SHALL judge it by Requirement 6 AC 11: a copy of a struct is a construction from its fields, which needs no provenance of its own beyond what its `owned` fields hold. Linear and affine structs instead obey the single-holder moves in [drop-semantics Requirement 1.8](../drop-semantics/requirements.md#requirement-1-substructural-type-modifiers).
   > **Revised by [ownership-v3](../ownership-v3/requirements.md) Requirement 6.6.** This holds for owned structs. An ordinary struct is never owned and holds no owned field.
4. WHEN the source expression is a primitive type, THE Type_Checker SHALL permit the assignment without provenance restriction.

### Requirement 5: Owned Type Declaration — Cooperation Contract

**User Story:** As a Mist type author, I want to declare my type as `owned` to signal that I proactively cooperate with ownership semantics, so that users of my type get full mutable access when holding it in an owned binding.

#### Acceptance Criteria

1. WHEN a class is declared with the `owned` modifier (e.g., `owned class Foo`), THE Parser SHALL attach an owned type modifier to the type declaration node.
2. WHEN a struct is declared with the `owned` modifier (e.g., `owned struct Bar`), THE Parser SHALL attach an owned type modifier to the type declaration node.
3. WHEN a type is declared `owned`, THE Type_Checker SHALL verify the cooperation contract: all field assignments inside the type's methods and constructors must have sources that are owned. Move semantics (Requirement 6) apply — including implicit cloning for non-owned sources that implement `IClonable<T>`.
   > **Revised by [ownership-v3](../ownership-v3/requirements.md) Requirement 6.5.** Implicit cloning applies only when the source is a lease of an owned value.
4. IF a method body or constructor in an owned type assigns to a field from a non-owned source that cannot be resolved via move semantics (Requirement 6), THEN THE Type_Checker SHALL report a compile error identifying the assignment, the non-owned source, and explaining that owned types must maintain ownership invariants in all mutations.
5. THE Type_Checker SHALL NOT restrict what field types an owned type can have — any type is permitted as a field in an owned type.
   > **Removed by [ownership-v3](../ownership-v3/requirements.md) Requirements 4.1 and 4.2.** A field of an owned type has an owned type, an Unchangeable type or a type parameter constrained `owned`, `linear` or `affine`. Any other field type is a compile error.
6. IF the `owned` modifier is applied to an interface or trait declaration, THEN THE Type_Checker SHALL report a compile error stating that the `owned` modifier cannot be applied to interfaces or traits.

### Requirement 6: Owned Binding — Move Semantics

**User Story:** As a Mist developer, I want owned bindings to support move semantics so that ownership can be cleanly transferred between locations while preventing use-after-move errors.

#### Acceptance Criteria

1. WHEN an owned binding is assigned to another owned binding (e.g., `owned var y = x`), THE Type_Checker SHALL treat this as a move — the source binding becomes dead and inaccessible.
2. WHEN an owned binding is assigned to an unrestricted binding (e.g., `var y = x`), THE Type_Checker SHALL treat this as a move — the source binding becomes dead, and the destination holds the value without ownership tracking.
   > **Revised by [ownership-v3](../ownership-v3/requirements.md) Requirements 2.1 and 2.4.** Assigning an owned value to a shared reference is a compile error. Nothing moves: the source keeps its ownership and its state. A local declared with `var` infers a tier instead (ownership-v3 Requirement 13).
3. WHEN an owned binding is passed to a parameter marked `owned`, THE Type_Checker SHALL move ownership to the callee and mark the caller's binding as dead.
4. IF code reads, writes, passes as an argument, or takes a reference to an owned binding after it has been moved, THEN THE Type_Checker SHALL report a use-after-move error identifying the binding name, the move location, and the invalid access location.
5. WHEN an owned binding is moved in one branch of a conditional but not another, THE Type_Checker SHALL treat the binding as moved at the join point after the conditional.
6. WHEN an owned binding is moved inside a loop body, THE Type_Checker SHALL report an error unless the binding is re-assigned a new owned value within the same iteration after the move.
7. WHEN a method returns an `owned` value, THE Type_Checker SHALL transfer ownership to the receiving binding at the call site.
8. A move SHALL only be permitted when the variable is in the **Live** state. IF the variable is in LentReadonly, LentFrozen, LentRef, or Moved state, THE Type_Checker SHALL reject the move.
9. WHENEVER a move into an owned destination is required and the source is not already owned, THE Compiler SHALL check if the source type implements `IClonable<T>`. IF it does, THE Compiler SHALL automatically insert a `.Clone()` call to produce a fresh owned value. IF it does not, THE Type_Checker SHALL report a compile error. This is the single mechanism by which non-owned values become owned — it applies uniformly to all owned binding initializations, field assignments on owned instances, and owned parameter passing.
   > **Revised by [ownership-v3](../ownership-v3/requirements.md) Requirement 6.5.** Implicit cloning applies only when the source is a lease of an owned value. No shared source of an owned type exists.
10. THE Type_Checker SHALL treat a `default(T)` expression, and a bare `default` literal where the target type is known (e.g., `owned T x = default`), as a value that yields unique ownership — `default` produces a freshly-allocated, fully-independent value graph (recursive `__CreateDefault()` with only literal leaf values), so it is a valid owned source equivalent to a constructor call.
11. WHEN the source of a move into an owned destination is a value type (struct), THE Type_Checker SHALL judge the copy as a construction from the source's fields, so the copy is a fresh value. A field that is not `owned` is copied as a constructor argument is, and may share its object as such a field may in any construction. An `owned` field that holds a Changeable_Object, in the struct or in a struct or tuple it holds, SHALL be read as [owned-fields Requirement 2](../owned-fields/requirements.md#requirement-2-owned-field-access-through-shared-vs-owned-parent) reads an owned field: when the source is owned the copy moves it (6.1 to 6.3), and otherwise it is cloned. IF such a field must be cloned and its type does not implement `IClonable<T>`, THEN THE Type_Checker SHALL report a compile error naming the field and its type. An Unchangeable struct therefore needs nothing, its copy already being its clone (Requirement 8 AC 8). Linear and affine structs instead obey the single-holder moves in [drop-semantics Requirement 1.8](../drop-semantics/requirements.md#requirement-1-substructural-type-modifiers).
    > **Revised by [ownership-v3](../ownership-v3/requirements.md) Requirements 1.6 and 6.6.** This holds for owned structs. An ordinary struct cannot hold an owned value, so it has no `owned` field to move or clone.

### Requirement 7: Ownership State Transition Rules

> **Restated by [ownership-v3](../ownership-v3/requirements.md) Requirement 21.** The table holds for every place: an owning slot, a field of an owned value, and a lease. It gains three actions: Slot Borrow, Replace and End. Assigning a new value to a Moved local is a Replace, which the Moved state allows.

**User Story:** As a Mist developer, I want the compiler to enforce a clear set of rules about what actions are permitted based on the current ownership state of a variable, so that I can reason about access guarantees at each point in my program.

#### Acceptance Criteria

The following truth table defines the permitted actions for each variable ownership state. THE Type_Checker SHALL enforce these rules exactly:

| Variable State | Read | Write | Live View | Freeze | Borrow | Move |
|---|---|---|---|---|---|---|
| **Live** | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ |
| **LentReadonly** | ✅ | ✅ | ✅ | ✅ | ❌ | ❌ |
| **LentFrozen** | ✅ | ❌ | ✅ | ✅ | ❌ | ❌ |
| **LentRef** (borrowed out) | ❌ | ❌ | ❌ | ❌ | ❌ | ❌ |
| **Moved** | ❌ | ❌ | ❌ | ❌ | ❌ | ❌ |

**State definitions (from the owner's perspective):**

- **Live**: Sole owner with exclusive access. All actions permitted.
- **LentReadonly**: Sole owner with one or more live views (readonly refs) outstanding. Read/write/lend permitted. Move/borrow rejected because both create a recipient that assumes exclusive access.
- **LentFrozen**: Sole owner with frozen leases outstanding. Read/additional-freeze/live-view permitted. Write/move/borrow rejected.
- **LentRef** (borrowed out): Sole owner with exclusive access temporarily lent to a borrower. No actions permitted until the borrow returns.
- **Moved**: The value has been moved to another binding. This variable is dead and inaccessible.

**Specific enforcement rules:**

1. WHEN a variable is in the **Live** state, THE Type_Checker SHALL permit all actions: read, write, lending as live view, lending as frozen, lending as borrowed, and moving.
2. WHEN a variable is in the **LentReadonly** state, THE Type_Checker SHALL permit read, write, lending as live view, and lending as frozen. THE Type_Checker SHALL reject borrow and move.
3. WHEN a variable is in the **LentFrozen** state, THE Type_Checker SHALL permit read, lending as live view, and lending as frozen. THE Type_Checker SHALL reject write, borrow, and move.
4. WHEN a variable is in the **LentRef** (borrowed out) state, THE Type_Checker SHALL reject all actions.
5. WHEN a variable is in the **Moved** state, THE Type_Checker SHALL reject all actions and report a use-after-move error.

### Requirement 8: IClonable Interface — Shared-to-Owned Bridge

**User Story:** As a Mist developer, I want a standard mechanism to produce a fresh owned value from a non-owned source, so that I can populate owned bindings and fields from shared data safely.

#### Acceptance Criteria

1. THE standard library SHALL define an `IClonable<T>` interface with a single method: `public owned T Clone()`.
   > **Revised by [ownership-v3](../ownership-v3/requirements.md) Requirements 6.1 and 6.2.** An owned type's `Clone()` returns `owned T` and implements `IClonable<T>`, whose `Clone()` returns `T`. An ordinary type's `Clone()` returns a Fresh `T`, and every return in its body must be Fresh.
2. WHEN assigning to an owned destination (owned binding or field of an owned-bound instance) from a non-owned source, THE Type_Checker SHALL check if the source type implements `IClonable<T>`.
   > **Revised by [ownership-v3](../ownership-v3/requirements.md) Requirement 6.5.** The non-owned source is a lease of an owned value: a `borrowed`, `frozen` or `readonly ref` binding. No other non-owned source of an owned type exists.
3. IF the source type implements `IClonable<T>`, THE Type_Checker SHALL accept the assignment — `.Clone()` is invoked (implicitly or explicitly) to produce a fresh owned value.
   > **Revised by [ownership-v3](../ownership-v3/requirements.md) Requirement 6.5.** This applies when the source is a lease of an owned value.
4. IF the source type does not implement `IClonable<T>` and the source is not already owned, THEN THE Type_Checker SHALL report a compile error indicating that the value cannot be proven unique and suggesting implementation of `IClonable<T>`.
   > **Revised by [ownership-v3](../ownership-v3/requirements.md) Requirement 6.5.** This error stays for a lease whose type cannot be cloned. A shared reference of an ordinary type never moves into an owned destination.
5. WHEN the source of a move into an owned destination is a value held in a lent tier (`borrowed`, `frozen`, or `readonly ref`) whose type implements `IClonable<T>`, THE Compiler SHALL implicitly insert a `.Clone()` call to produce a fresh owned value. Cloning from a lent reference SHALL NOT consume or move the underlying value — the lender retains its value after the lend returns.
6. THE Compiler SHALL auto-derive `IClonable<T>`, providing its `Clone()`, for a class or struct declared in Mist source that declares no `Clone()` of its own, WHEN every instance field of the type and of each of its base classes is one of:
   - a field whose type is Unchangeable;
   - an `owned` field ([owned-fields Requirements 1](../owned-fields/requirements.md#requirement-1-owned-field-declaration--syntax-and-parsing) and [3](../owned-fields/requirements.md#requirement-3-owned-type-implies-all-fields-are-owned), so every field of an Owned_Type), whose type implements `IClonable<T>` by declaration, by conformance or by auto-derivation;
     > **Revised by [ownership-v3](../ownership-v3/requirements.md) Requirement 1.6.** An ordinary type holds no owned field, so this case covers only the fields of an owned type.
   - a field whose type is a struct or a tuple each of whose fields meets this criterion.

   A union or optional field is judged constituent by constituent, `void` always meeting the criterion. The bootstrap value types (`Int32`, `Boolean`, `Float64`, etc.) and `String` SHALL implement `IClonable<T>` as base cases. A constructed generic type is judged with its type arguments substituted, so `Box<int>` can derive where `Box<Style>` does not; a type parameter that stands unsubstituted meets the criterion only where its constraints make every argument meet it.
7. WHEN an instance field of a type, or of one of its base classes, does not meet 8.6, THE Compiler SHALL NOT auto-derive `IClonable<T>` for that type. In particular a field that is not `owned` and holds a Changeable_Object prevents it: another field may hold the same object, or the field may lead back to the object being cloned, and whether a copy shares or duplicates that object is the developer's decision. The developer makes the field `owned` or implements `Clone()`, or the type is not clonable.
   > **Revised by [ownership-v3](../ownership-v3/requirements.md) Requirements 1.6 and 4.1.** An `owned` field on an ordinary type is a compile error, so its author implements `Clone()` or the type is not clonable.
8. THE CSharp_Emitter SHALL emit `.Clone()` calls where implicit cloning occurs, except for a value type that holds no Changeable_Object, whose copy already is the clone.
9. THE auto-derived `Clone()` SHALL return a fully unique copy: no Changeable_Object reachable from the copy is reachable from the original. An object whose `Clone()` is declared rather than derived, one reached through an abstract type included, is copied by calling that `Clone()`. How the copy is made is left to the emitter.
10. WHEN a class that has subclasses auto-derives, its `Clone()` SHALL copy the value's actual class: a `Dog` held as an `Animal` is copied as a `Dog`, every field of `Dog` included, and the result is typed `owned Animal`. The class SHALL auto-derive only when it and every subclass, direct or indirect, meet 8.6; a subclass that does not SHALL prevent the derivation for each of its base classes. A subclass that derives has its own `Clone()`, returning its own type; a call binds by the receiver's declared type, as for any member, and either copies the actual class.
    > **Revised by [ownership-v3](../ownership-v3/requirements.md) Requirements 6.1 and 6.2.** An owned class's `Clone()` returns `owned T`. An ordinary class's `Clone()` returns a Fresh `T`, so a `Dog` held as an `Animal` is still copied as a `Dog`, and the result is a Fresh `Animal`, not an `owned Animal`.
11. WHEN a type declares a parameterless `Clone()`, THE Compiler SHALL call it wherever the type is cloned and SHALL NOT auto-derive one. What it copies is the developer's to decide; its `owned` return is held to the rule for every owned-returning member, so the value it returns must be one nothing else holds. A class whose base class declares `Clone()` SHALL NOT auto-derive one either, since its own would redeclare an inherited member.
    > **Revised by [ownership-v3](../ownership-v3/requirements.md) Requirements 6.1 and 6.2.** On an owned type the declared `Clone()` returns `owned T`. On an ordinary type it returns `T`, and THE Compiler verifies that every return in its body is Fresh.
12. A `Drop()` method, or a `linear`, `affine` or `relevant` modifier, SHALL neither cause nor prevent auto-derivation.
13. An auto-derived `Clone()` SHALL be callable as a declared one is, SHALL satisfy `IClonable<T>` wherever a conformance is required, a constraint included, and SHALL be the type's `Clone` for [newtypes Requirement 10](../newtypes/requirements.md#requirement-10-conversions-of-a-mutable-class-source).

### Requirement 9: Interaction with Existing Lending Tiers

**User Story:** As a Mist developer, I want owned bindings to integrate cleanly with the existing borrowed/frozen/readonly ref lending system, regardless of whether the type is an owned type or not.

#### Acceptance Criteria

1. WHEN an owned binding is lent as `borrowed`, THE Type_Checker SHALL transition the owner to the LentRef state.
2. WHEN an owned binding is lent as `frozen`, THE Type_Checker SHALL transition the owner to the LentFrozen state.
3. WHEN an owned binding is lent as `readonly ref`, THE Type_Checker SHALL transition the owner to the LentReadonly state.
4. WHEN an owned binding is passed to an `owned` parameter, THE Type_Checker SHALL mark the source binding as moved.
5. WHEN an unrestricted binding is passed to a `readonly ref` parameter, THE Type_Checker SHALL permit the call.
   > **Removed by [ownership-v3](../ownership-v3/requirements.md) Requirement 3.4.** No shared reference to an owned value exists. On an ordinary type, `readonly ref` is a readonly alias of a storage location and grants no tier (ownership-v3 Requirement 3.2).
6. WHEN an unrestricted binding is passed to a `borrowed` or `frozen` parameter, THE Type_Checker SHALL report an error indicating that an unrestricted binding cannot guarantee exclusive access.
   > **Removed by [ownership-v3](../ownership-v3/requirements.md) Requirement 3.4.** `borrowed` and `frozen` apply only to an owned type. On an ordinary type they are compile errors at the declaration.
7. IF an owned binding already has an outstanding `borrowed` loan and code attempts a second lend of any tier, THEN THE Type_Checker SHALL report an error.
8. WHILE an owned binding has one or more outstanding `frozen` loans, THE Type_Checker SHALL permit additional `frozen` or `readonly ref` loans but SHALL reject a `borrowed` loan or a move. (Note: the restriction on borrowed loans and moves applies only while frozen loans are actually outstanding — once all frozen loans expire, the binding returns to Live state and all actions are permitted.)
9. WHEN an owned binding, or an `owned` field ([owned-fields Requirements 1](../owned-fields/requirements.md#requirement-1-owned-field-declaration--syntax-and-parsing) and [3](../owned-fields/requirements.md#requirement-3-owned-type-implies-all-fields-are-owned)), whose type is not Unchangeable is passed to a bare `ref` parameter, including a CLR by-ref parameter projected as `ref` ([clr-ref-interop Requirement 2](../clr-ref-interop/requirements.md#requirement-2-project-clr-ref-parameters-as-mist-ref-parameters)), THE Type_Checker SHALL report an error. A bare `ref` carries no ownership semantics, so the callee could keep the object or store a shared one back into the binding or field, and it would no longer be the object's sole owner. To change the value in place the developer lends it as `borrowed`; to replace it, the developer passes it to an `owned` parameter and receives the new value from an `owned` return. An owned binding or owned field whose type is Unchangeable MAY be passed to a bare `ref` parameter, since nothing changeable can be shared through it.

### Requirement 10: Removal of v1 Owned-Type Field Restriction

> **Revised by [ownership-v3](../ownership-v3/requirements.md) Requirement 4.** An owned type has a field restriction again: each field has an owned type, an Unchangeable type or a type parameter constrained `owned`, `linear` or `affine`.

**User Story:** As a Mist type author, I want owned types to be free to declare any field type, so that the cooperation contract focuses on behavioral safety rather than structural restriction.

#### Acceptance Criteria

1. WHEN an owned type declares a field of any reference type (class, interface, trait), THE Type_Checker SHALL permit the field without requiring the field's type to itself be an owned type.
2. THE Type_Checker SHALL NOT report `MIST_OWN_FIELD_NOT_OWNED (historical)` or any equivalent diagnostic that restricts field types of owned type declarations.
3. THE Type_Checker SHALL NOT report the `MIST_OWN_TYPE_REQUIRES_OWNED (historical)` diagnostic — this specific diagnostic (which enforced the v1 structural "is this type eligible for ownership" check) is removed entirely.
4. WHEN an existing codebase uses `owned` type declarations with non-owned field types, THE Compiler SHALL accept these declarations without error under v2 rules.

### Requirement 11: Removal of Owned Field Modifier

**User Story:** As a Mist developer, I want the `owned` field modifier removed entirely, because binding-level ownership makes per-field ownership annotation redundant. There is no backwards compatibility — code using the old modifier must be upgraded.

#### Acceptance Criteria

1. THE `owned` modifier on field declarations SHALL be removed from the grammar entirely — it is no longer a valid field modifier.
2. IF a field declaration uses the `owned` modifier (e.g., `owned MyClass data;`), THE Parser or Type_Checker SHALL report a hard compile error indicating that the `owned` field modifier is no longer supported. No deprecation warning, no silent acceptance.
3. THE `MIST_OWN_FIELD_NOT_OWNED (historical)` diagnostic SHALL be completely removed from the compiler — all diagnostic code, error message definitions, and references to this diagnostic SHALL be deleted from the codebase entirely.

### Requirement 12: Removal of Struct Ownership Inference

> **Revised by [ownership-v3](../ownership-v3/requirements.md) Requirements 1.1 and 3.1.** No struct is inferred owned, as criterion 1 states. A struct is held `owned` only when it is an owned type; `owned` on an ordinary struct is a compile error, so criteria 2 and 4 are removed.

**User Story:** As a Mist developer, I want struct ownership inference removed because any type can now be owned at the binding level, making inference unnecessary.

#### Acceptance Criteria

1. THE Type_Checker SHALL NOT infer ownership status for struct declarations — there is no concept of a struct "being inferred as an owned type."
2. WHEN a struct is used in an owned binding (e.g., `owned var p = new Point(3, 4)`), THE Type_Checker SHALL accept the declaration regardless of the struct's field types.
3. WHEN a struct is declared with the explicit `owned` modifier, THE Type_Checker SHALL treat it as an owned type with the cooperation contract (same as classes).
4. WHEN a struct without the `owned` modifier is held in an owned binding, THE Type_Checker SHALL apply non-owned type rules as defined in Requirement 2.

### Requirement 13: Ownership Diagnostics

**User Story:** As a Mist developer, I want clear compile-time error messages for ownership violations under the v2 rules, so that I can understand and fix issues quickly.

#### Acceptance Criteria

1. WHEN a mutable method is called on a non-owned type held in an owned binding, THE Type_Checker SHALL report an error identifying the method name, the type name, and explaining that non-owned types appear readonly in owned bindings.
   > **Removed by [ownership-v3](../ownership-v3/requirements.md) Requirement 3.4.** Requirement 2 is removed, so this diagnostic has nothing to report.
2. WHEN a field assignment on an owned-bound instance uses a non-owned source, THE Type_Checker SHALL report an error identifying the field, the source expression, and explaining the provenance requirement.
   > **Revised by [ownership-v3](../ownership-v3/requirements.md) Requirement 4.1.** This applies only to a field of an owned value.
3. WHEN a use-after-move occurs, THE Type_Checker SHALL report an error identifying the binding name, the move location, and the invalid access location.
4. WHEN an owned type's method body assigns to a field from a non-owned source, THE Type_Checker SHALL report an error identifying the method, the field, and the non-owned source.
5. WHEN an owned type's constructor assigns to a field from a non-owned source, THE Type_Checker SHALL report the same error as method bodies (cooperation contract violation).
6. WHEN the `owned` field modifier is encountered, THE Type_Checker SHALL report a hard compile error stating that the modifier is no longer supported (not a warning — see Requirement 11).
7. WHEN an IClonable clone is needed but the type does not implement IClonable, THE Type_Checker SHALL report an error naming the first field or subclass that prevents auto-derivation (Requirements 8.6, 8.7 and 8.10) and why, and suggesting that the field be made `owned` or that the type implement `Clone()`.
   > **Revised by [ownership-v3](../ownership-v3/requirements.md) Requirement 1.6.** On an ordinary type the suggestion is to implement `Clone()`. An `owned` field on an ordinary type is a compile error.
8. WHEN the `owned` binding specifier is applied to a substructural type (`linear`, `affine`, or `relevant`), THE Type_Checker SHALL report an error identifying the binding and the substructural type, explaining that substructural types manage their own usage discipline and cannot be combined with `owned` binding tracking.
   > **Revised by [ownership-v3](../ownership-v3/requirements.md) Requirements 1 and 3.1.** This holds for `relevant` types, which are ordinary. A `linear` or `affine` type is an owned type, and `owned` applies to it.

### Requirement 14: C# Emission Strategy

**User Story:** As a language developer, I want ownership v2 to be purely compile-time with no runtime cost, so that the emitted C# is clean and performant.

#### Acceptance Criteria

1. THE CSharp_Emitter SHALL NOT emit any runtime ownership tracking (no reference counting, no state fields, no runtime assertions).
2. THE CSharp_Emitter SHALL emit all owned bindings as standard C# variable declarations.
3. THE CSharp_Emitter SHALL NOT emit the `owned` keyword in generated C# — ownership annotations are erased.
4. WHEN an owned binding is moved, THE CSharp_Emitter SHALL emit a standard assignment (no nulling of source, no runtime move tracking).
5. THE CSharp_Emitter SHALL emit owned type declarations as standard C# class or struct declarations without any ownership-related attributes.
6. THE CSharp_Emitter SHALL emit `IClonable<T>` as a standard C# interface with a `Clone()` method.
7. WHEN implicit cloning occurs, THE CSharp_Emitter SHALL emit an explicit `.Clone()` call at the assignment site.

### Requirement 15: TextMate Grammar Update

**User Story:** As a Mist developer using VS Code, I want ownership-related keywords to be syntax-highlighted correctly under v2 semantics, so that I get visual cues for the ownership system.

#### Acceptance Criteria

1. THE TextMate grammar SHALL recognize `owned` preceding `class` or `struct` as a storage modifier keyword (scope `storage.modifier.mist`).
2. THE TextMate grammar SHALL highlight the identifier following `owned class` or `owned struct` as a type name (scope `entity.name.type.class.mist` or `entity.name.type.struct.mist` respectively).
3. THE TextMate grammar SHALL recognize `owned` preceding a variable type or `var` as a storage modifier keyword (scope `storage.modifier.mist`).
4. THE TextMate grammar SHALL match `owned` only at word boundaries to avoid false matches within identifiers.
5. THE TextMate grammar SHALL NOT require any changes for IClonable — it follows existing interface highlighting patterns.

### Requirement 16: Sample Application

**User Story:** As a Mist developer, I want a comprehensive sample application demonstrating the ownership system, so that I can see every supported usage pattern and verify correctness.

#### Acceptance Criteria

1. THE old ownership samples `samples/DeepOwnershipTypes/` and `samples/OwnershipSystem/` SHALL both be deleted entirely. Their `RunDemo()` calls SHALL be removed from `samples/AllFeatures/Program.mist` and their `[[references]]` entries removed from `samples/AllFeatures/mist.toml`.
2. A sample project SHALL exist at `samples/Ownership/Program.mist` with a corresponding `mist.toml` where `name = "Ownership"`. It is the single ownership sample — not labeled as a version.
3. The sample SHALL demonstrate each of the following patterns: owned binding of a non-owned type (restricted access), owned binding of an owned type (full access), field assignment provenance enforcement, IClonable bridging from shared to owned (explicit and implicit, including from lent tiers), move semantics, lending tiers from owned bindings (borrowed, frozen, readonly ref), mutable method access on owned types in owned bindings, the cooperation contract in action, `default` as an owned source (both explicit `default(T)` and bare `default` with an explicitly-typed owned LHS), unrestricted aliasing (the baseline owned bindings prevent), value types satisfying all four lending tiers, a borrowed recipient reading/writing/re-lending, and truth-table state demonstrations (Live, LentReadonly, LentFrozen).
   > **Revised by [ownership-v3](../ownership-v3/requirements.md) Requirement 17.** The patterns that put a tier on an ordinary type are refused: an owned binding of a non-owned type, IClonable bridging from a shared source, a shared reference to an owned value, and value types under every tier. Ownership-v3 Requirement 17 governs the sample.
4. Each demonstrated pattern SHALL print a unique labeled prefix to stdout so that correctness of each pattern is independently observable.
5. The sample SHALL expose a `public static void RunDemo()` method in `Ownership.Program` that executes all demonstrations.
6. `samples/AllFeatures/Program.mist` SHALL call `Ownership.Program.RunDemo()` to include the feature in the full-suite sample run, and `samples/AllFeatures/mist.toml` SHALL include a `[[references]]` entry with `path = "../Ownership"`.
7. The sample SHALL compile and run without errors or warnings using the Mist compiler.

#### Proof Code

> **Revised by [ownership-v3](../ownership-v3/requirements.md) Requirement 17.** The program is the sample as it stands,
> `samples/Ownership/Program.mist` and `samples/Ownership/ExchangeDemos.mist`, and its expected output is the sample's
> section of `samples/__baselines__/AllFeaturesV2.out`.

```mist
using Standard;

namespace Ownership;

public class Widget
{
    public int Value;
    public string Label;

    public Widget(int value, string label)
    {
        this.Value = value;
        this.Label = label;
    }

    public int GetValue()
    {
        return Value;
    }

    public string Describe()
    {
        return $"Widget({Value}, {Label})";
    }

    public void SetValue(int v)
    {
        this.Value = v;
    }
}

// ─── Owned binding of an OWNED type (full mutable access) ─────────────────────

public owned class Engine
{
    int Rpm;
    int Temperature;

    default {}

    public Engine(int rpm, int temperature)
    {
        this.Rpm = rpm;
        this.Temperature = temperature;
    }

    public int GetRpm()
    {
        return Rpm;
    }

    public string Describe()
    {
        return $"Engine(Rpm={Rpm}, Temp={Temperature})";
    }

    public void Rev(int amount)
    {
        this.Rpm = Rpm + amount;
        this.Temperature = Temperature + amount / 10;
    }
}

// PROOF: Owned type in owned binding has full mutable method access
// PROOF: Mutable methods ARE callable (unlike non-owned types)
// PROOF: Cooperation contract enables full access without restriction
public class OwnedTypeBindingDemo
{
    public static void Run()
    {
        owned var engine = new Engine(1000, 80);
        Console.WriteLine($"[owned-type-binding] initial={engine.Describe()}");

        engine.Rev(500);
        Console.WriteLine($"[owned-type-binding] after rev={engine.Describe()}");

        engine.Rev(200);
        Console.WriteLine($"[owned-type-binding] after second rev={engine.Describe()}");

        var rpm = engine.GetRpm();
        Console.WriteLine($"[owned-type-binding] getRpm={rpm}");
    }
}

// ─── Field assignment provenance ──────────────────────────────────────────────

public owned class Container
{
    Engine Inner;

    public Container(owned Engine inner)
    {
        this.Inner = inner;
    }

    public string Describe()
    {
        return $"Container(Inner={Inner.Describe()})";
    }

    public void Replace(owned Engine replacement)
    {
        this.Inner = replacement;
    }
}

// PROOF: Field assignment provenance — source must be owned
// PROOF: Constructor call (new) satisfies provenance
// PROOF: Move from owned binding satisfies provenance
// PROOF: Owned-parameter move satisfies provenance inside methods
public class ProvenanceDemo
{
    public static void Run()
    {
        owned var c = new Container(new Engine(1, 10));
        Console.WriteLine($"[provenance] initial={c.Describe()}");

        owned var replacement = new Engine(2, 20);
        c.Replace(replacement);
        Console.WriteLine($"[provenance] after replace={c.Describe()}");

        owned var c2 = new Container(new Engine(3, 30));
        Console.WriteLine($"[provenance] c2={c2.Describe()}");
    }
}

// ─── IClonable bridging ───────────────────────────────────────────────────────

public owned class Config : IClonable<Config>
{
    public int Timeout;
    public string Host;

    public Config(int timeout, string host)
    {
        this.Timeout = timeout;
        this.Host = host;
    }

    public owned Config Clone()
    {
        return new Config(Timeout, Host);
    }

    public string Describe()
    {
        return $"Config(Timeout={Timeout}, Host={Host})";
    }
}

// PROOF: After clone, original and clone are independent
public owned class ConfigVault
{
    Config Setting;

    public ConfigVault(owned Config setting)
    {
        this.Setting = setting;
    }

    public void Replace(owned Config setting)
    {
        this.Setting = setting;
    }

    public string Describe()
    {
        return $"Vault(Setting={Setting.Describe()})";
    }
}

public class ClonableDemo
{
    public static void Run()
    {
        var source = new Config(30, "localhost");
        Console.WriteLine($"[iclonable] source={source.Describe()}");

        owned var myConfig = source.Clone();
        Console.WriteLine($"[iclonable] cloned={myConfig.Describe()}");

        source.Timeout = 60;
        Console.WriteLine($"[iclonable] source after modify={source.Describe()}");
        Console.WriteLine($"[iclonable] clone unaffected={myConfig.Describe()}");

        source.Timeout = 90;
        Console.WriteLine($"[iclonable] source after second modify={source.Describe()}");

        owned var vault = new ConfigVault(source.Clone());
        Console.WriteLine($"[iclonable] vault from source={vault.Describe()}");

        source.Host = "remote";
        Console.WriteLine($"[iclonable] source after host change={source.Describe()}");
        Console.WriteLine($"[iclonable] vault unaffected={vault.Describe()}");

        vault.Replace(source.Clone());
        Console.WriteLine($"[iclonable] vault after replace={vault.Describe()}");
    }
}

// ─── Implicit clone from lent tiers (borrowed / frozen / readonly ref) ────────

// PROOF: A borrowed, frozen, or readonly ref parameter can be lifted to an owned
//        binding via implicit clone — the lent reference implements IClonable, so
//        the compiler inserts .Clone() to produce an independent owned value.
// PROOF: Cloning from a lent tier does NOT consume or move the underlying value —
//        the lender retains its value after the borrow/freeze/readonly-ref returns.
public class CloneFromLentDemo
{
    public static void FromBorrowed(borrowed Config c)
    {
        owned Config mine = c;
        Console.WriteLine($"[clone-lent] from borrowed={mine.Describe()}");
    }

    public static void FromFrozen(frozen Config c)
    {
        owned Config mine = c;
        Console.WriteLine($"[clone-lent] from frozen={mine.Describe()}");
    }

    public static void FromReadonlyRef(readonly ref Config c)
    {
        owned Config mine = c;
        Console.WriteLine($"[clone-lent] from readonly ref={mine.Describe()}");
    }

    public static void Run()
    {
        owned var original = new Config(15, "origin");

        FromBorrowed(original);
        FromFrozen(original);
        FromReadonlyRef(original);

        Console.WriteLine($"[clone-lent] original intact={original.Describe()}");
    }
}

// ─── Lending tiers from owned bindings ────────────────────────────────────────

// PROOF: Owned bindings participate in all lending tiers (borrowed, frozen, readonly ref)
// PROOF: State transitions work correctly (Live → LentRef, Live → LentFrozen, etc.)
public class LendingDemo
{
    public static void AcceptReadonly(readonly ref Engine e)
    {
        Console.WriteLine($"[lending] readonly ref={e.Describe()}");
    }

    public static void AcceptFrozen(frozen Engine e)
    {
        Console.WriteLine($"[lending] frozen={e.Describe()}");
    }

    public static void AcceptBorrowed(borrowed Engine e)
    {
        e.Rev(100);
        Console.WriteLine($"[lending] borrowed mutated={e.Describe()}");
    }

    public static void Run()
    {
        owned var e = new Engine(2000, 90);

        AcceptReadonly(e);
        Console.WriteLine($"[lending] after readonly={e.Describe()}");

        AcceptFrozen(e);
        e.Rev(50);
        Console.WriteLine($"[lending] after frozen+rev={e.Describe()}");

        AcceptBorrowed(e);
        Console.WriteLine($"[lending] after borrowed={e.Describe()}");
    }
}

// ─── Unrestricted aliasing ────────────────────────────────────────────────────

// PROOF: Unrestricted bindings alias the same object — mutation through one is
//        visible through the other. This is the baseline that owned bindings prevent.
public class AliasingDemo
{
    public static void Run()
    {
        var a = new Widget(1, "aliased");
        var b = a;
        b.SetValue(42);
        Console.WriteLine($"[aliasing] a={a.Describe()}");
        Console.WriteLine($"[aliasing] b={b.Describe()}");
        Console.WriteLine($"[aliasing] same object={a.GetValue() == b.GetValue()}");
    }
}

// ─── Value types satisfy all lending tiers ────────────────────────────────────

public owned struct Vec2
{
    public int X;
    public int Y;

    public Vec2(int x, int y)
    {
        this.X = x;
        this.Y = y;
    }

    public string Describe()
    {
        return $"Vec2({X}, {Y})";
    }
}

// PROOF: A value type (struct) satisfies readonly ref, frozen, borrowed, AND owned
//        parameters because it is copied — passing it never aliases the original.
public class ValueTypeTiersDemo
{
    public static void AcceptReadonly(readonly ref Vec2 v) { Console.WriteLine($"[value-tiers] readonly ref={v.Describe()}"); }
    public static void AcceptFrozen(frozen Vec2 v) { Console.WriteLine($"[value-tiers] frozen={v.Describe()}"); }
    public static void AcceptBorrowed(borrowed Vec2 v) { Console.WriteLine($"[value-tiers] borrowed={v.Describe()}"); }
    public static void AcceptOwned(owned Vec2 v) { Console.WriteLine($"[value-tiers] owned={v.Describe()}"); }

    public static void Run()
    {
        var v = new Vec2(3, 4);
        AcceptReadonly(v);
        AcceptFrozen(v);
        AcceptBorrowed(v);
        AcceptOwned(v);
        Console.WriteLine($"[value-tiers] original intact={v.Describe()}");
    }
}

// ─── Borrowed recipient can read, write, and re-lend ──────────────────────────

// PROOF: A borrowed recipient has exclusive access — it can read, write, and
//        lend the value further as readonly ref, frozen, or borrowed.
public class BorrowedRecipientDemo
{
    public static void Observe(readonly ref Engine e) { Console.WriteLine($"[borrowed-recipient] re-lent readonly={e.Describe()}"); }
    public static void Freeze(frozen Engine e) { Console.WriteLine($"[borrowed-recipient] re-lent frozen={e.Describe()}"); }
    public static void ReBorrow(borrowed Engine e)
    {
        e.Rev(10);
        Console.WriteLine($"[borrowed-recipient] re-lent borrowed mutated={e.Describe()}");
    }

    public static void UseBorrowed(borrowed Engine e)
    {
        Console.WriteLine($"[borrowed-recipient] read={e.GetRpm()}");
        e.Rev(100);
        Console.WriteLine($"[borrowed-recipient] write={e.Describe()}");
        Observe(e);
        Freeze(e);
        ReBorrow(e);
    }

    public static void Run()
    {
        owned var engine = new Engine(700, 70);
        UseBorrowed(engine);
        Console.WriteLine($"[borrowed-recipient] owner after return={engine.Describe()}");
    }
}

// ─── Truth-table state demonstrations ─────────────────────────────────────────

// PROOF: Live state permits read, write, live view (readonly ref), freeze, borrow, move.
// PROOF: LentReadonly (owner has lent a readonly ref) permits read, write, live view, freeze.
// PROOF: LentFrozen (owner has lent a frozen) permits read, live view, freeze — write is blocked
//        only while the frozen lease is outstanding; after it returns the owner can write again.
public class TruthTableDemo
{
    public static void View(readonly ref Engine e) { Console.WriteLine($"[truth-table] view={e.GetRpm()}"); }
    public static void Freeze(frozen Engine e) { Console.WriteLine($"[truth-table] freeze={e.GetRpm()}"); }

    public static void Run()
    {
        owned var e = new Engine(1000, 100);
        Console.WriteLine($"[truth-table] live read={e.GetRpm()}");
        e.Rev(100);
        Console.WriteLine($"[truth-table] live write={e.Describe()}");
        View(e);
        Freeze(e);

        e.Rev(50);
        Console.WriteLine($"[truth-table] after frozen returns, write={e.Describe()}");
    }
}

// ─── Move semantics ──────────────────────────────────────────────────────────

// PROOF: Move from owned to owned makes source dead
// PROOF: Move from owned into an inferred local makes source dead
// PROOF: Move into function parameter makes caller binding dead
public class MoveDemo
{
    public static void ConsumeEngine(owned Engine e)
    {
        e.Rev(1000);
        Console.WriteLine($"[move] consumed={e.Describe()}");
    }

    public static void Run()
    {
        owned var e1 = new Engine(3000, 100);
        owned var e2 = e1;
        Console.WriteLine($"[move] after owned-to-owned={e2.Describe()}");

        owned var e3 = new Engine(4000, 110);
        var e4 = e3;
        Console.WriteLine($"[move] after owned-to-inferred={e4.Describe()}");

        owned var e5 = new Engine(5000, 120);
        ConsumeEngine(e5);
        Console.WriteLine($"[move] transfer complete");
    }
}

// ─── default as an owned source ───────────────────────────────────────────────

// PROOF: default(T) produces a fresh unique graph — valid owned source
// PROOF: bare `default` with an explicitly-typed owned LHS also yields ownership
// PROOF: each default produces an independent instance (no shared aliasing)
public class DefaultDemo
{
    public static void Run()
    {
        owned var e1 = default(Engine);
        Console.WriteLine($"[default] explicit default(T)={e1.Describe()}");

        owned Engine e2 = default;
        Console.WriteLine($"[default] bare default={e2.Describe()}");

        e1.Rev(100);
        Console.WriteLine($"[default] e1 after rev={e1.Describe()}");
        Console.WriteLine($"[default] e2 unaffected={e2.Describe()}");
    }
}

// ─── Owned type with field-type restriction ───────────────────────────────────

public owned class Vault
{
    public owned string Secret;

    public int AccessCount;

    public Vault(owned string secret)
    {
        this.Secret = secret;
        this.AccessCount = 0;
    }

    public void RotateSecret(owned string newSecret)
    {
        this.Secret = newSecret;
        this.AccessCount = this.AccessCount + 1;
    }

    public string Describe()
    {
        return $"Vault(accesses={AccessCount}, secret={Secret})";
    }
}

// PROOF: owned type satisfies field-type restriction (String is IClonable, int is value type)
// PROOF: owned type methods require owned binding at call site (all fields implicitly owned)
// PROOF: owned type cooperation contract still enforced
public class OwnedTypeFieldRestrictionDemo
{
    public static void Run()
    {
        owned var vault = new Vault("top-secret-123");
        Console.WriteLine($"[owned-type-restrict] initial={vault.Describe()}");

        vault.RotateSecret("new-secret-456");
        Console.WriteLine($"[owned-type-restrict] rotated={vault.Describe()}");

        vault.Secret = "replaced-789";
        Console.WriteLine($"[owned-type-restrict] replaced={vault.Describe()}");
    }
}

// ─── This-tier inference and explicit annotation ──────────────────────────────

public owned class Account
{
    public owned string Name;
    public owned int Balance;

    public Account(owned string name, owned int balance)
    {
        this.Name = name;
        this.Balance = balance;
    }

    public void Deposit(owned int amount)
    {
        this.Balance = this.Balance + amount;
    }

    public string Summary()
    {
        return $"Account({Name}, balance={Balance})";
    }

    public string PeekName() with frozen
    {
        return this.Name;
    }

    public string Close() with owned
    {
        return $"Closed account: {Name} with balance {Balance}";
    }
}

// PROOF: Method with inferred this-tier=borrowed requires owned/borrowed binding at call site
// PROOF: Method with inferred this-tier=readonly ref is callable from any binding
// PROOF: Explicit 'with frozen' annotation works at call site
// PROOF: 'with owned' consumes the receiver (caller's binding is dead after call)
public class ThisTierDemo
{
    public static void Run()
    {
        owned var acct = new Account("Alice", 100);

        Console.WriteLine($"[this-tier] summary={acct.Summary()}");

        acct.Deposit(50);
        Console.WriteLine($"[this-tier] after deposit={acct.Summary()}");

        Console.WriteLine($"[this-tier] peek={acct.PeekName()}");

        var inferred = new Account("Bob", 200);
        Console.WriteLine($"[this-tier] inferred summary={inferred.Summary()}");

        owned var closing = new Account("Charlie", 300);
        var result = closing.Close();
        Console.WriteLine($"[this-tier] closed={result}");
        // WOULD FAIL: closing.Summary(); // use-after-move — closing was consumed by Close()
    }
}

// ─── Ownership inference on local bindings ────────────────────────────────────

public class OwnershipInferenceDemo
{
    public static void Inspect(borrowed Account value)
    {
        value.Deposit(1);
        Console.WriteLine($"[inference] copy={value.Summary()}");
    }

    public static void Run()
    {
        var inferred = new Account("Inferred", 50);
        inferred.Deposit(25);
        Console.WriteLine($"[inference] inferred owned={inferred.Summary()}");

        // The inferred loan aliases the account; its mutation survives the inner scope.
        owned var original = new Account("Original", 100);
        {
            var copy = original;
            Inspect(copy);
        }
        Console.WriteLine($"[inference] original still live={original.Summary()}");

        var simple = "just a string";
        var alias = simple;
        Console.WriteLine($"[inference] simple={simple}");
        Console.WriteLine($"[inference] alias={alias}");
    }
}

// ─── Main orchestrator ────────────────────────────────────────────────────────

public class Program
{
    public static void Main(string[] args)
    {
        RunDemo();
    }

    public static void RunDemo()
    {
        Console.WriteLine("--- Ownership ---");
        OwnedTypeBindingDemo.Run();
        ProvenanceDemo.Run();
        ClonableDemo.Run();
        CloneFromLentDemo.Run();
        LendingDemo.Run();
        AliasingDemo.Run();
        ValueTypeTiersDemo.Run();
        BorrowedRecipientDemo.Run();
        TruthTableDemo.Run();
        MoveDemo.Run();
        DefaultDemo.Run();
        OwnedTypeFieldRestrictionDemo.Run();
        PartialMoveDemo.Run();
        FieldLendingDemo.Run();
        ThisTierDemo.Run();
        OwnershipInferenceDemo.Run();
        SlotBorrowDemo.Run();
        ExchangeDemo.Run();
        PatternDemo.Run();
        Console.WriteLine("--- Ownership Done ---");
    }
}
```

```mist
using Standard;

namespace Ownership;

public owned class TwoFields
{
    public Engine Left;
    public Engine Right;

    public TwoFields(owned Engine left, owned Engine right)
    {
        this.Left = left;
        this.Right = right;
    }
}

public class PartialMoveDemo
{
    public static void Run()
    {
        owned var pair = new TwoFields(new Engine(100, 10), new Engine(200, 20));

        owned var extracted := pair.Left;
        Console.WriteLine($"[partial-move] taken={extracted.Describe()}");
        Console.WriteLine($"[partial-move] left holds its default={pair.Left.Describe()}");
        Console.WriteLine($"[partial-move] right still live={pair.Right.Describe()}");

        owned var cloned = pair.Right.Clone();
        cloned.Rev(1000);
        Console.WriteLine($"[partial-move] clone of right changed={cloned.Describe()}");
        Console.WriteLine($"[partial-move] right after clone={pair.Right.Describe()}");

        extracted.Rev(5);
        owned var vacated = pair.Left =: extracted;
        Console.WriteLine($"[partial-move] left restored={pair.Left.Describe()}");
        Console.WriteLine($"[partial-move] replaced default={vacated.Describe()}");
    }
}

public class FieldLendingDemo
{
    public static void Run()
    {
        owned var pair = new TwoFields(new Engine(300, 30), new Engine(400, 40));
        {
            frozen var frozenLeft = pair.Left;
            Console.WriteLine($"[field-lending] frozen left={frozenLeft.Describe()}");
            Console.WriteLine($"[field-lending] right during freeze={pair.Right.Describe()}");

            pair.Right = new Engine(450, 45);
            Console.WriteLine($"[field-lending] right after write={pair.Right.Describe()}");
            Console.WriteLine($"[field-lending] frozen left unchanged={frozenLeft.Describe()}");
        }

        pair.Left.Rev(1);
        Console.WriteLine($"[field-lending] left written after freeze ends={pair.Left.Describe()}");
    }
}

public owned class Session
{
    int Id;
    public Session(int id) { this.Id = id; }

    public int GetId()
    {
        return Id;
    }
}

public owned class Desk
{
    Session current;

    public Desk(owned Session first)
    {
        this.current = first;
    }

    public void Cycle()
    {
        SlotBorrowDemo.Rotate(ref this.current);
    }

    public int CurrentId()
    {
        return this.current.GetId();
    }
}

public class SlotBorrowDemo
{
    public static void Rotate(borrowed ref Session s)
    {
        owned Session old = s =: new Session(2);
        Console.WriteLine($"[slot-borrow] rotated out Session({old.GetId()})");
    }

    public static void Clear(borrowed ref Session? s)
    {
        owned Session? old = s =: void;
        if (old is Session gone)
        {
            Console.WriteLine($"[slot-borrow] cleared Session({gone.GetId()})");
        }
    }

    public static void Run()
    {
        owned var session = new Session(1);
        Rotate(ref session);
        Console.WriteLine($"[slot-borrow] caller's local now holds Session({session.GetId()})");

        owned var desk = new Desk(new Session(1));
        desk.Cycle();
        Console.WriteLine($"[slot-borrow] desk's field now holds Session({desk.CurrentId()})");

        owned Session? slot = void;
        slot ??= new Session(3);
        Console.WriteLine($"[slot-borrow] narrowed to Session({slot.GetId()})");
        Clear(ref slot);
        if (slot is Session still)
        {
            Console.WriteLine($"[slot-borrow] still Session({still.GetId()})");
        }
        else
        {
            Console.WriteLine("[slot-borrow] tested again after the call: empty");
        }
    }
}

public owned class Node
{
    public int Value;
    public Node? Next;

    public Node(int value, owned Node? next)
    {
        this.Value = value;
        this.Next = next;
    }
}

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

public linear class Page
{
    public int Number;

    public Page(int number)
    {
        this.Number = number;
    }

    public void Drop()
    {
        Console.WriteLine($"[page] Page({Number}) released");
    }
}

public linear class Logger
{
    Page current;
    int next;

    public Logger()
    {
        this.current = new Page(1);
        this.next = 2;
    }

    public owned Page Rotate()
    {
        var number = this.next;
        this.next = number + 1;
        return this.current =: new Page(number);
    }

    public void Turn()
    {
        var number = this.next;
        this.next = number + 1;
        this.current =: new Page(number);
        Console.WriteLine("[exchange] after the replace statement");
    }

    public int CurrentNumber()
    {
        return this.current.Number;
    }
}

public class ExchangeDemo
{
    public static void Run()
    {
        owned var stack = new Stack();
        stack.Push(1);
        stack.Push(2);
        stack.Push(3);
        var first = stack.Pop();
        var second = stack.Pop();
        var third = stack.Pop();
        var fourth = stack.Pop();
        Console.WriteLine($"[exchange] popped {first}, {second}, {third}; empty after={fourth is void}");

        owned var left = new Engine(10, 1);
        owned var right = new Engine(20, 2);
        left :=: right;
        Console.WriteLine($"[exchange] swapped left={left.Describe()} right={right.Describe()}");

        {
            owned var log = new Logger();
            owned var rotated = log.Rotate();
            Console.WriteLine($"[exchange] replace result used: Page({rotated.Number}) out, Page({log.CurrentNumber()}) in");
            log.Turn();
            Console.WriteLine($"[exchange] replace result dropped: Page({log.CurrentNumber()}) in");
        }
        Console.WriteLine("[exchange] logger scope ended");
    }
}

public class PatternDemo
{
    public static void Consume(owned Page p)
    {
        Console.WriteLine($"[pattern] consumed Page({p.Number})");
    }

    public static void Run()
    {
        owned Page? kept = new Page(7);
        if (kept is Page seen)
        {
            Console.WriteLine($"[pattern] leased Page({seen.Number})");
        }

        if (kept is Page again)
        {
            Console.WriteLine($"[pattern] lender still holds Page({again.Number})");
        }

        if (kept is owned Page mine)
        {
            Consume(mine);
        }
        Console.WriteLine("[pattern] after the moving pattern");

        owned Page? other = new Page(8);
        if (other is owned Page held)
        {
            Console.WriteLine($"[pattern] moved Page({held.Number}) into the branch");
        }
        Console.WriteLine("[pattern] after the branch");
    }
}
```

**Expected output (full program):**
```
--- Ownership ---
[owned-type-binding] initial=Engine(Rpm=1000, Temp=80)
[owned-type-binding] after rev=Engine(Rpm=1500, Temp=130)
[owned-type-binding] after second rev=Engine(Rpm=1700, Temp=150)
[owned-type-binding] getRpm=1700
[provenance] initial=Container(Inner=Engine(Rpm=1, Temp=10))
[provenance] after replace=Container(Inner=Engine(Rpm=2, Temp=20))
[provenance] c2=Container(Inner=Engine(Rpm=3, Temp=30))
[iclonable] source=Config(Timeout=30, Host=localhost)
[iclonable] cloned=Config(Timeout=30, Host=localhost)
[iclonable] source after modify=Config(Timeout=60, Host=localhost)
[iclonable] clone unaffected=Config(Timeout=30, Host=localhost)
[iclonable] source after second modify=Config(Timeout=90, Host=localhost)
[iclonable] vault from source=Vault(Setting=Config(Timeout=90, Host=localhost))
[iclonable] source after host change=Config(Timeout=90, Host=remote)
[iclonable] vault unaffected=Vault(Setting=Config(Timeout=90, Host=localhost))
[iclonable] vault after replace=Vault(Setting=Config(Timeout=90, Host=remote))
[clone-lent] from borrowed=Config(Timeout=15, Host=origin)
[clone-lent] from frozen=Config(Timeout=15, Host=origin)
[clone-lent] from readonly ref=Config(Timeout=15, Host=origin)
[clone-lent] original intact=Config(Timeout=15, Host=origin)
[lending] readonly ref=Engine(Rpm=2000, Temp=90)
[lending] after readonly=Engine(Rpm=2000, Temp=90)
[lending] frozen=Engine(Rpm=2000, Temp=90)
[lending] after frozen+rev=Engine(Rpm=2050, Temp=95)
[lending] borrowed mutated=Engine(Rpm=2150, Temp=105)
[lending] after borrowed=Engine(Rpm=2150, Temp=105)
[aliasing] a=Widget(42, aliased)
[aliasing] b=Widget(42, aliased)
[aliasing] same object=True
[value-tiers] readonly ref=Vec2(3, 4)
[value-tiers] frozen=Vec2(3, 4)
[value-tiers] borrowed=Vec2(3, 4)
[value-tiers] owned=Vec2(3, 4)
[value-tiers] original intact=Vec2(3, 4)
[borrowed-recipient] read=700
[borrowed-recipient] write=Engine(Rpm=800, Temp=80)
[borrowed-recipient] re-lent readonly=Engine(Rpm=800, Temp=80)
[borrowed-recipient] re-lent frozen=Engine(Rpm=800, Temp=80)
[borrowed-recipient] re-lent borrowed mutated=Engine(Rpm=810, Temp=81)
[borrowed-recipient] owner after return=Engine(Rpm=810, Temp=81)
[truth-table] live read=1000
[truth-table] live write=Engine(Rpm=1100, Temp=110)
[truth-table] view=1100
[truth-table] freeze=1100
[truth-table] after frozen returns, write=Engine(Rpm=1150, Temp=115)
[move] after owned-to-owned=Engine(Rpm=3000, Temp=100)
[move] after owned-to-inferred=Engine(Rpm=4000, Temp=110)
[move] consumed=Engine(Rpm=6000, Temp=220)
[move] transfer complete
[default] explicit default(T)=Engine(Rpm=0, Temp=0)
[default] bare default=Engine(Rpm=0, Temp=0)
[default] e1 after rev=Engine(Rpm=100, Temp=10)
[default] e2 unaffected=Engine(Rpm=0, Temp=0)
[owned-type-restrict] initial=Vault(accesses=0, secret=top-secret-123)
[owned-type-restrict] rotated=Vault(accesses=1, secret=new-secret-456)
[owned-type-restrict] replaced=Vault(accesses=1, secret=replaced-789)
[partial-move] taken=Engine(Rpm=100, Temp=10)
[partial-move] left holds its default=Engine(Rpm=0, Temp=0)
[partial-move] right still live=Engine(Rpm=200, Temp=20)
[partial-move] clone of right changed=Engine(Rpm=1200, Temp=120)
[partial-move] right after clone=Engine(Rpm=200, Temp=20)
[partial-move] left restored=Engine(Rpm=105, Temp=10)
[partial-move] replaced default=Engine(Rpm=0, Temp=0)
[field-lending] frozen left=Engine(Rpm=300, Temp=30)
[field-lending] right during freeze=Engine(Rpm=400, Temp=40)
[field-lending] right after write=Engine(Rpm=450, Temp=45)
[field-lending] frozen left unchanged=Engine(Rpm=300, Temp=30)
[field-lending] left written after freeze ends=Engine(Rpm=301, Temp=30)
[this-tier] summary=Account(Alice, balance=100)
[this-tier] after deposit=Account(Alice, balance=150)
[this-tier] peek=Alice
[this-tier] inferred summary=Account(Bob, balance=200)
[this-tier] closed=Closed account: Charlie with balance 300
[inference] inferred owned=Account(Inferred, balance=75)
[inference] copy=Account(Original, balance=101)
[inference] original still live=Account(Original, balance=101)
[inference] simple=just a string
[inference] alias=just a string
[slot-borrow] rotated out Session(1)
[slot-borrow] caller's local now holds Session(2)
[slot-borrow] rotated out Session(1)
[slot-borrow] desk's field now holds Session(2)
[slot-borrow] narrowed to Session(3)
[slot-borrow] cleared Session(3)
[slot-borrow] tested again after the call: empty
[exchange] popped 3, 2, 1; empty after=True
[exchange] swapped left=Engine(Rpm=20, Temp=2) right=Engine(Rpm=10, Temp=1)
[exchange] replace result used: Page(1) out, Page(2) in
[page] Page(2) released
[exchange] after the replace statement
[exchange] replace result dropped: Page(3) in
[page] Page(1) released
[page] Page(3) released
[exchange] logger scope ended
[pattern] leased Page(7)
[pattern] lender still holds Page(7)
[pattern] consumed Page(7)
[page] Page(7) released
[pattern] after the moving pattern
[pattern] moved Page(8) into the branch
[page] Page(8) released
[pattern] after the branch
--- Ownership Done ---
```

### Requirement 17: Round-Trip Parsing

**User Story:** As a language developer, I want ownership annotations to survive parse-print cycles so that tooling can reliably reconstruct source.

#### Acceptance Criteria

1. FOR ALL valid owned type declarations (`owned class Foo`, `owned struct Bar`), parsing then pretty-printing then parsing again SHALL produce an equivalent syntax tree.
2. FOR ALL valid owned binding declarations (`owned var x = ...`, `owned Foo x = ...`), parsing then pretty-printing then parsing again SHALL produce an equivalent syntax tree.
3. FOR ALL valid IClonable interface implementations, parsing then pretty-printing then parsing again SHALL produce an equivalent syntax tree.
4. IF parsing the pretty-printed output produces parse errors, THE round-trip property SHALL be considered violated.

### Requirement 18: Book Documentation

**User Story:** As a Mist developer, I want the language book to document the ownership system, so that I can learn its syntax and semantics from the official reference.

#### Acceptance Criteria

1. THE book SHALL document the ownership system in `advanced/ownership.md`, covering the cooperation contract, method call rules for owned vs non-owned types, field assignment provenance, and IClonable. The chapter SHALL be written as the single authoritative description of ownership — no references to prior versions or migration.
2. THE book chapter SHALL document: ownership as a binding-level property, the owned type cooperation contract, method visibility rules for non-owned types in owned bindings, field assignment provenance, move semantics, and IClonable bridging (including implicit cloning).
   > **Revised by [ownership-v3](../ownership-v3/requirements.md) Requirement 1.1.** The book documents ownership as a property of the type.
3. All code examples SHALL be compiled snippets following the Book Snippet Policy.
4. THE book's SUMMARY.md SHALL reference the `advanced/ownership.md` chapter.

### Requirement 19: Breaking Changes from v1 (No Backwards Compatibility)

**User Story:** As a Mist language maintainer, I want v2 to be a clean break from v1 with no backwards compatibility shims, so that the language stays simple and old unsupported patterns are clearly rejected rather than silently tolerated.

#### Acceptance Criteria

1. THE Compiler SHALL NOT provide any backwards-compatibility behavior for v1 ownership patterns — there are no deprecation warnings, no silent acceptance of removed constructs, and no compatibility flags.
2. WHEN code uses the removed `owned` field modifier, THE Compiler SHALL report a hard compile error (Requirement 11), not a warning.
3. WHEN code relies on the v1 owned-type field restriction (expecting non-owned fields to be rejected at the type-declaration site), THE Compiler SHALL silently accept the field types — the v1 restriction no longer exists (Requirement 10). Any code that depended on that rejection for correctness must be re-validated by the developer.
4. WHEN code relies on v1 struct ownership inference semantics that differ from v2 binding-level ownership, THE developer SHALL update the code — the Compiler provides no inference-compatibility mode.
5. `owned var` bindings and move semantics that were valid in v1 SHALL remain valid in v2 (these mechanics are unchanged), but this is a consequence of the design overlap, not an explicit compatibility guarantee.

