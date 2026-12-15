# Ownership v3 switch branch proof blocks

MIST-2222 updates block 0 in each of four requirements documents. Sample and baseline line numbers refer to the switch branch at `50e38ff24`.

## Changed blocks

| Spec | Block | Old first line | New first line | Matching lines |
| --- | --- | --- | --- | --- |
| [drop-semantics](../../drop-semantics/requirements.md#proof-code) | Mist | `` // DropSemantics — Demonstrates drop semantics across all substructural disciplines. `` | `` // DropSemantics — Demonstrates drop semantics across all substructural disciplines. `` | [DropSemantics/Program.mist](../../../samples/DropSemantics/Program.mist) 1–305 |
| [ownership-v2](../../ownership-v2/requirements.md#proof-code) | Mist | `` // ─── Owned binding of a NON-OWNED type (restricted access) ──────────────────── `` | `` // ─── Unrestricted aliasing ──────────────────────────────────────────────────── `` | [Ownership/Program.mist](../../../samples/Ownership/Program.mist) 278–293 |
| [ownership-v2](../../ownership-v2/requirements.md#proof-code) | Output | `` [non-owned-binding] readonly method=10 `` | `` [aliasing] a=Widget(42, aliased) `` | [AllFeaturesV2.out](../../../samples/__baselines__/AllFeaturesV2.out) 1904–1906 |
| [purity](../../purity/requirements.md#proof-code) | Mist | `` // PROOF: `local` on a type makes every instance member promise to touch only its instance: Add is `` | `` // PROOF: `local` on a type makes every instance member promise to touch only its instance: Add is `` | [Purity/Program.mist](../../../samples/Purity/Program.mist) 16–64 |
| [purity](../../purity/requirements.md#proof-code) | Output | `` [core] Seeded()=3 `` | `` [core] Seeded()=3 `` | [AllFeaturesV2.out](../../../samples/__baselines__/AllFeaturesV2.out) 2275–2276 |
| [substructural-field-discipline](../../substructural-field-discipline/requirements.md#proof-code) | Mist | `` // SubstructuralFieldDiscipline — Demonstrates corrected field containment rules `` | `` // SubstructuralFieldDiscipline — Demonstrates corrected field containment rules `` | [SubstructuralFieldDiscipline/Program.mist](../../../samples/SubstructuralFieldDiscipline/Program.mist) 1–305 |
| [substructural-field-discipline](../../substructural-field-discipline/requirements.md#proof-code) | Output | `` === Substructural Field Discipline Sample === `` | `` === Substructural Field Discipline Sample === `` | [AllFeaturesV2.out](../../../samples/__baselines__/AllFeaturesV2.out) 1619–1655 |

- **Drop semantics.** The full sample still covers the same cleanup scenarios. The `LinearBox<T>` constructor, `Drop()` result, and `FileHandle` transfers now state the tiers required by v3 1.7 and 1.8. The existing output matches baseline lines 1561–1618. The code block matches the earlier block at `aa16b2f07`.
- **Ownership v2.** `NonOwnedBindingDemo` and its `[non-owned-binding]` lines were removed because v3 1.4, 3.4 and 15.1 remove ownership at the binding level for ordinary types. `AliasingDemo` is the surviving example of the old block's unrestricted `Widget` mutation. It uses the same `Widget.SetValue` and `Describe` calls and shows the mutation through both aliases. The `Widget` declaration survives at sample lines 5–30, and `RunDemo` invokes `AliasingDemo` at line 594. The ordinary-type owned binding, its readonly-only access, its field provenance assignments, and its move have no surviving `Widget` demonstration. The later aliasing example in the spec also describes this surviving case.
- **Purity.** The same `Counter` and `CoreDemo` still demonstrate locally created state and pure calls. V3 3.1 and 3.5 remove `owned` on the ordinary `List<int>` and `Counter` locals and remove the `Size(frozen List<int>)` demonstration and its two output lines. Both updated blocks match `aa16b2f07`.
- **Substructural field discipline.** The full sample retains compatible field and generic cases. V3 4.1 and 4.3 remove the linear-with-relevant, linear-with-ordinary, affine-with-ordinary and linear-with-`Task<T>` demonstrations. V3 5.2 removes the linear-satisfies-relevant case. The nearby surviving cases include ordinary field storage in a relevant container, `Task<T>` storage in a relevant container and linear satisfying affine. The linear container still demonstrates `ValueTask<T>` storage, taking the optional task with `:=` before awaiting it as v3 9.5 requires. The current sample provides the seven comment-line differences from the earlier code block at `aa16b2f07`.

## Surrounding passages superseded by ownership v3

The quotations come from the four requirements documents at `50e38ff24`. Compound criteria are quoted with their surviving clauses where needed to identify the passage. The numbered replacements refer to the [ownership v3 requirements](../requirements.md).

### Drop semantics

[Drop semantics requirements](../../drop-semantics/requirements.md)

**Requirements 1.8, 2.2, 8.2 and 17.2.** V3 1.7 and 1.8 require tiers on owned parameters and results, with the Copyable_Value exception in 1.12. V3 5.4 allows a consumed `ValueTask<T>` to give up an owned result. Under v3 17.2 the generic `LinearBox<T>.Drop()` in the proof now yields `owned T`. The struct move rule at 1.8 continues to apply, with v3 21.4 specifying the destination tiers.

> 8. WHEN a `linear` or `affine` value is a struct, a `ref struct`, or a constructed struct, THE Compiler SHALL apply the same single-holder moves as for a class: initializing or assigning another local, passing to an `owned` parameter, calling a `with owned` receiver, storing into an owned field, returning, and calling `Drop()` consume the value and leave the source binding inaccessible; later reads, writes, passes and member accesses SHALL report `MIST_PA_USE_AFTER_MOVE` at the use, naming whether the value was moved or dropped. A physical copy in the backend is an implementation detail hidden by flow analysis. Neither discipline may be an array element, whatever the shape ([substructural-field-discipline Requirement 1.8](../../substructural-field-discipline/requirements.md#requirement-1-discipline-compatible-field-containment)).

> 2. THE `Drop()` method SHALL support any return type, including `void` (e.g., `public void Drop()`, `public T Drop()`, `public int Drop()`).

> 2. THE `Drop()` method on `ValueTask<TResult>` SHALL have signature `public TResult Drop()` and SHALL await the value task to completion, returning the result.

> 2. The sample SHALL demonstrate: linear type with void Drop, linear type with `T Drop()` (return value), affine type with `with` block, relevant type with multiple aliases, auto-drop at scope exit, drop elision on move, drop elision on return, reverse drop ordering, nested scope ordering, synthetic drop for containing types, field drop restriction, lending interaction, and cleanup that follows the path taken (a move into another local, a drop or return on one branch, and a consumed binding given a fresh value).

**`Drop_As_Move` glossary entry and Requirements 3.1–3.2.** Under v3 21.2, `Drop()` consumes the value and leaves the place Moved. Reads and writes through that place are refused while it is Moved. Replace is permitted and makes the place Live again. This also qualifies the wording about an inaccessible source binding in 1.8. The proof drops `f` and then assigns a fresh `FileHandle` to the same local. [DropSemantics/Program.mist, lines 258–260](../../../samples/DropSemantics/Program.mist#L258-L260)

> - **Drop_As_Move**: For owned types (affine, linear), calling `Drop()` consumes the value — the variable is inaccessible afterward.

> 1. WHEN `Drop()` is called on a local variable of an affine or linear type, THE Compiler SHALL treat the call as consuming the value — the variable is inaccessible after the call.
> 2. IF a variable is accessed after `Drop()` has been called on it (and the type is affine or linear), THEN THE Compiler SHALL report a compile-time error (use-after-drop).

**Requirement 5.8–9.** V3 20.1 protects every installed Owned_Value against replacement and consumption for the whole scope, including through its original holder.

> 8. WHEN a `with` form installs an owned linear or affine value, THE Compiler SHALL release the exact instance it installed, evaluated once before the push and saved, not whatever the source holder names at the pop. Reinitializing the holder inside the scope SHALL NOT change which instance the scope releases; the fresh value SHALL have independent cleanup through the holder's own scope. A `with` over a lease, a `ref`, or a field view SHALL acquire no cleanup obligation, as today.
> 9. WHILE a `with` keeps a linear or affine value installed, THE Compiler SHALL refuse at the operation any attempt to consume that value -- `Drop()`, a move to an owned destination, an owned return, or any other move -- and SHALL follow its aliases so another name cannot bypass the restriction. THE Compiler SHALL admit a non-consuming use of the installed value and a lease of it through either the original name or a named `with`/context binding, and SHALL NOT report use-after-move for the installed value solely because it was installed. The internal representation MAY be a scope owner with borrowed access; it is NOT a language-level mandatory move of the source. A second owning installation of the same installed value SHALL be refused; an explicit lease MAY provide a non-owning nested context. Passing the installed value to a plain by-value parameter SHALL be refused; a borrowed, frozen or ref parameter is required.

**Requirements 6.4 and 11.2–4.** V3 4.1 and 4.3 require an admissible field type and a compatible drop discipline. Relevant fields and ordinary changeable fields are excluded from linear and affine types.

> 4. IF a linear or relevant value is assigned to a field, THE containing type SHALL inherit the drop obligation (see Requirement 10: Synthetic Drop).

> 2. THE Compiler SHALL permit owned types (including affine and linear types) to contain affine or linear fields.
> 3. THE Compiler SHALL permit any type to contain relevant fields (relevant types are aliasable and idempotent — no invariant violation).
> 4. THE Compiler SHALL permit any type to contain unrestricted fields.

**Historical Requirement 9.6.** Under v3 21.3 and 21.8, `ReadFd(readonly ref FileHandle f)` holds a Lease whose grant ends when the call returns. The caller still owns and drops the handle at scope exit. Under [current Requirement 9](../../drop-semantics/requirements.md#requirement-9-interaction-with-ownership-system), a method or local function drops a retained owned linear parameter exactly once at exit. A move transfers the linear cleanup obligation with ownership. An owned affine parameter may be forgotten at exit or explicitly dropped if its type has a `Drop()` method. Under Requirements 2.7, 4.8 and 5.4, `Drop()` runs at most once per affine value, and the `with` family is the only trigger for automatic cleanup at the value's own scope exit. A `with` installation of a droppable affine value drops it exactly once. Droppable affine fields follow [Requirement 10](../../drop-semantics/requirements.md#requirement-10-synthetic-drop-and-field-containment) during the containing type's `Drop()`.

> 6. WHEN a function receives a linear/affine parameter, THE Compiler SHALL insert `Drop()` at end of function if the parameter was not moved or returned.

**Requirements 10.7–10.8.** V3 9.2 and 21.2 let a type's own `Drop()` move a field and leave its place Moved. `LinearBox<T>.Drop()` returns `Value` to its caller. Automatic field cleanup at method exit applies to the droppable fields the container still holds.

> 7. WHEN a programmer provides a manual `Drop()` on a type with droppable fields, THE Compiler SHALL track which droppable fields have been explicitly dropped within the `Drop()` body. At the end of the `Drop()` body, THE Compiler SHALL insert `Drop()` calls for any droppable fields that were not explicitly dropped by the programmer.
> 8. THE drop order for auto-inserted field drops in a manual `Drop()` SHALL be: declaration order for remaining un-dropped fields, inserted at the end of the method body.

### Ownership v2

[Ownership v2 requirements](../../ownership-v2/requirements.md)

**Introduction and glossary.** V3 1.1–6 and 15.1 tie ownership to the type and make ownership of its fields implicit. V3 3.4 removes the access mode for an ordinary type held in an owned binding. V3 4.1 narrows field admissibility and 6.1–6.5 replace the shared-to-owned bridge with Fresh ordinary clones and cloning of owned Leases.

> **Core semantic shift:** Ownership moves from a type-level property to an instance/binding-level property. Any type can be owned at the binding level via `owned var`. The `owned` keyword on types survives with a new meaning: a cooperation contract where the type author guarantees that all mutations maintain ownership invariants internally.

> - Removes the v1 owned-type field restriction (all fields must be owned types)

> - Removes struct ownership inference (any type can be owned at binding level)

> - Removes the structural "is this type eligible for ownership" check (the old meaning of `MIST_OWN_TYPE_REQUIRES_OWNED (historical)`)
> - Adds method call tier restrictions for non-owned types on owned bindings
> - Adds field assignment provenance enforcement on owned bindings
> - Adds `IClonable<T>` interface for shared-to-owned bridging
> - Redefines `owned` on types as a cooperation contract

> - `owned var x = ...` — instance-level ownership binding

> - **Owned_Binding**: A variable declaration using `owned var x = ...` or `owned T x = ...`. The binding guarantees the variable is the unique owner of the value and its entire object graph. Valid for any type (owned or non-owned).
> - **Owned_Type**: A class or struct declared with the `owned` modifier. The type author guarantees cooperation with ownership semantics — all field assignments inside the type come from move operations or fresh allocations. This is a contract, not a field restriction.
> - **Non_Owned_Type**: A type without the `owned` modifier. When held in an owned binding, non-owned types appear readonly — only direct field assignment (with provenance proof) and readonly methods are available.
> - **Cooperation_Contract**: The guarantee an owned type author makes: the compiler verifies that all field assignments inside the type's methods come from owned sources (parameters declared `owned`, constructor calls, or owned-returning functions). No external aliases leak into the object graph through mutations.
> - **Field_Assignment_Provenance**: The rule that when assigning to a field of an owned-bound instance, the source must be owned (move from an owned binding, constructor call, or owned-returning function). If the source is not owned but implements `IClonable<T>`, the compiler implicitly calls `.Clone()` to produce an owned value.
> - **IClonable**: An interface `IClonable<T>` that bridges from shared to owned. When assigning to an owned destination from a non-owned source, if the type implements `IClonable<T>`, `.Clone()` produces a fresh owned value.

**Requirements 1.3–4 and 2.** V3 1.4, 3.1, 3.4, 15.1 and 21.4 disallow owned ordinary bindings, allow owned move destinations for linear and affine values, and remove the method and field access rules for an owned ordinary receiver.

> **User Story:** As a Mist developer, I want to declare any non-substructural type as owned at the binding level, so that I can get unique ownership guarantees regardless of whether the type is declared `owned`.

> 3. WHEN an owned binding is declared with an initializer whose type is a non-substructural type (an unrestricted type or a type declared `owned`), THE Type_Checker SHALL accept the declaration — the type does not need to be declared `owned`.
> 4. IF an owned binding is declared with an initializer whose type is a substructural type (`linear`, `affine`, or `relevant`), THEN THE Type_Checker SHALL report a compile error indicating that the `owned` binding specifier cannot be applied to substructural types — those types already carry their own usage discipline through drop semantics, and layering ownership tracking on top is neither necessary nor sound.

> **User Story:** As a Mist developer, I want the compiler to restrict what methods I can call on an owned binding of a non-owned type, so that mutable operations that could break ownership invariants are prevented without requiring the type to opt in.

> 1. WHEN a non-owned type is held in an owned binding, THE Type_Checker SHALL permit readonly method calls on the instance.
> 2. WHEN a non-owned type is held in an owned binding, THE Type_Checker SHALL hide all mutable methods — the instance appears readonly from the binding's perspective.
> 3. WHEN a non-owned type is held in an owned binding, THE Type_Checker SHALL permit direct field assignment where the source satisfies field assignment provenance (Requirement 4) — this is the mechanism by which non-owned types in owned bindings can still have their fields updated safely.
> 4. IF code attempts to call a mutable method on a non-owned type held in an owned binding, THEN THE Type_Checker SHALL report a compile error indicating that mutable methods are not available on non-owned types held in owned bindings, and suggesting either declaring the type `owned` (cooperation contract) or using direct field assignment.

**Requirements 3.1–3, 4.1–3 and 5.3–5.** V3 1.4–6, 4.1–4.3, 6.5–6.6, 9.1 and 21.2–21.6 use the declared field type, the owning slot, the permitted source and the receiver level to judge access and replacement. The requirements for field provenance on an owned binding of an ordinary type and the blanket admission of field types are superseded.

> **User Story:** As a Mist developer, I want owned types to have full method access when held in owned bindings, so that the type author's cooperation contract grants full mutability.

> 1. WHEN an owned type is held in an owned binding, THE Type_Checker SHALL permit all method calls (readonly and mutable) on the instance.
> 2. WHEN an owned type is held in an owned binding, THE Type_Checker SHALL permit direct field assignment where the source satisfies field assignment provenance (Requirement 4).
> 3. THE Type_Checker SHALL permit mutable method calls on owned types because the cooperation contract guarantees that all internal mutations maintain ownership invariants — the compiler verifies this guarantee by checking that all field assignments within the type's method bodies come from owned sources (this is not blind trust; the contract is enforced at the type definition site).

> **User Story:** As a Mist developer, I want the compiler to enforce that when I assign to a field of an owned-bound instance, the source value is also owned, so that non-owned aliases cannot leak into the owned graph.

> 1. WHEN assigning to a field of an instance held in an owned binding, THE Type_Checker SHALL require that the source expression yields an owned value: a move from an owned binding, a constructor call (`new`), or a call to a function returning `owned T`. Move semantics (Requirement 6) apply — including implicit cloning for non-owned sources that implement `IClonable<T>`.
> 2. IF the source expression for a field assignment on an owned-bound instance is a reference type that is not owned and cannot be resolved via move semantics (Requirement 6), THEN THE Type_Checker SHALL report a compile error indicating that field assignment on an owned binding requires an owned source.
> 3. WHEN the source expression is a value type (struct), THE Type_Checker SHALL judge it by Requirement 6 AC 11: a copy of a struct is a construction from its fields, which needs no provenance of its own beyond what its `owned` fields hold. Linear and affine structs instead obey the single-holder moves in [drop-semantics Requirement 1.8](../../drop-semantics/requirements.md#requirement-1-substructural-type-modifiers).

> **User Story:** As a Mist type author, I want to declare my type as `owned` to signal that I proactively cooperate with ownership semantics, so that users of my type get full mutable access when holding it in an owned binding.

> 3. WHEN a type is declared `owned`, THE Type_Checker SHALL verify the cooperation contract: all field assignments inside the type's methods and constructors must have sources that are owned. Move semantics (Requirement 6) apply — including implicit cloning for non-owned sources that implement `IClonable<T>`.
> 4. IF a method body or constructor in an owned type assigns to a field from a non-owned source that cannot be resolved via move semantics (Requirement 6), THEN THE Type_Checker SHALL report a compile error identifying the assignment, the non-owned source, and explaining that owned types must maintain ownership invariants in all mutations.
> 5. THE Type_Checker SHALL NOT restrict what field types an owned type can have — any type is permitted as a field in an owned type.

**Requirement 6.2, 6.9–6.11.** V3 2.1–2.4 and 13.1–13.3 refuse a shared destination for a changeable owned value and keep its ownership on failure. A tierless local of an owned type gets an inferred tier. V3 1.3–1.6 bounds the rule for default by the type's standing, and 6.5–6.6 allow implicit clones from qualifying Lease names and preserve move or clone for owned structs. An ordinary struct cannot contain an owned field.

> 2. WHEN an owned binding is assigned to an unrestricted binding (e.g., `var y = x`), THE Type_Checker SHALL treat this as a move — the source binding becomes dead, and the destination holds the value without ownership tracking.

> 9. WHENEVER a move into an owned destination is required and the source is not already owned, THE Compiler SHALL check if the source type implements `IClonable<T>`. IF it does, THE Compiler SHALL automatically insert a `.Clone()` call to produce a fresh owned value. IF it does not, THE Type_Checker SHALL report a compile error. This is the single mechanism by which non-owned values become owned — it applies uniformly to all owned binding initializations, field assignments on owned instances, and owned parameter passing.
> 10. THE Type_Checker SHALL treat a `default(T)` expression, and a bare `default` literal where the target type is known (e.g., `owned T x = default`), as a value that yields unique ownership — `default` produces a freshly-allocated, fully-independent value graph (recursive `__CreateDefault()` with only literal leaf values), so it is a valid owned source equivalent to a constructor call.
> 11. WHEN the source of a move into an owned destination is a value type (struct), THE Type_Checker SHALL judge the copy as a construction from the source's fields, so the copy is a fresh value. A field that is not `owned` is copied as a constructor argument is, and may share its object as such a field may in any construction. An `owned` field that holds a Changeable_Object, in the struct or in a struct or tuple it holds, SHALL be read as [owned-fields Requirement 2](../../owned-fields/requirements.md#requirement-2-owned-field-access-through-shared-vs-owned-parent) reads an owned field: when the source is owned the copy moves it (6.1 to 6.3), and otherwise it is cloned. IF such a field must be cloned and its type does not implement `IClonable<T>`, THEN THE Type_Checker SHALL report a compile error naming the field and its type. An Unchangeable struct therefore needs nothing, its copy already being its clone (Requirement 8 AC 8). Linear and affine structs instead obey the single-holder moves in [drop-semantics Requirement 1.8](../../drop-semantics/requirements.md#requirement-1-substructural-type-modifiers).

**`Move_Semantics` glossary entry, Requirements 6.1 and 6.3–6.4, and Requirement 7's Moved state and criterion 5.** V3 16.1 revises the truth table to cover every place. V3 21.1 also classifies an unassigned local as Moved. Under v3 21.2, a move gives up the old value and leaves the source place Moved. Reads and in-place writes are refused in that state. Replace stores a new value and makes the place Live again. End has no value to clean up there.

> - **Move_Semantics**: The act of transferring a value from one binding to another. After a move, the source binding is dead and inaccessible.

> 1. WHEN an owned binding is assigned to another owned binding (e.g., `owned var y = x`), THE Type_Checker SHALL treat this as a move — the source binding becomes dead and inaccessible.

> 3. WHEN an owned binding is passed to a parameter marked `owned`, THE Type_Checker SHALL move ownership to the callee and mark the caller's binding as dead.
> 4. IF code reads, writes, passes as an argument, or takes a reference to an owned binding after it has been moved, THEN THE Type_Checker SHALL report a use-after-move error identifying the binding name, the move location, and the invalid access location.

> - **Moved**: The value has been moved to another binding. This variable is dead and inaccessible.

> 5. WHEN a variable is in the **Moved** state, THE Type_Checker SHALL reject all actions and report a use-after-move error.

**Requirements 8.1–8.5 and 8.9–8.11.** V3 6.1–6.3 and 6.8 define the `IClonable<T>` slot and distinguish owned results from Fresh ordinary results. Under v3 2.2 and 6.3, calls to an Owned_Type's declared or derived `Clone()` name the concrete type or a type parameter constrained `owned`, `linear` or `affine`. An Owned_Value cannot reach code typed against `IClonable<T>` or another abstract type. V3 3.1 bars ordinary objects from supplying a `borrowed` or `frozen` ownership source. V3 6.5 permits implicit cloning only from an eligible Lease name of an Owned_Value into an eligible owned destination.

> **User Story:** As a Mist developer, I want a standard mechanism to produce a fresh owned value from a non-owned source, so that I can populate owned bindings and fields from shared data safely.

> 1. THE standard library SHALL define an `IClonable<T>` interface with a single method: `public owned T Clone()`.
> 2. WHEN assigning to an owned destination (owned binding or field of an owned-bound instance) from a non-owned source, THE Type_Checker SHALL check if the source type implements `IClonable<T>`.
> 3. IF the source type implements `IClonable<T>`, THE Type_Checker SHALL accept the assignment — `.Clone()` is invoked (implicitly or explicitly) to produce a fresh owned value.
> 4. IF the source type does not implement `IClonable<T>` and the source is not already owned, THEN THE Type_Checker SHALL report a compile error indicating that the value cannot be proven unique and suggesting implementation of `IClonable<T>`.
> 5. WHEN the source of a move into an owned destination is a value held in a lent tier (`borrowed`, `frozen`, or `readonly ref`) whose type implements `IClonable<T>`, THE Compiler SHALL implicitly insert a `.Clone()` call to produce a fresh owned value.

> An object whose `Clone()` is declared rather than derived, one reached through an abstract type included, is copied by calling that `Clone()`.

> 10. WHEN a class that has subclasses auto-derives, its `Clone()` SHALL copy the value's actual class: a `Dog` held as an `Animal` is copied as a `Dog`, every field of `Dog` included, and the result is typed `owned Animal`. The class SHALL auto-derive only when it and every subclass, direct or indirect, meet 8.6; a subclass that does not SHALL prevent the derivation for each of its base classes. A subclass that derives has its own `Clone()`, returning its own type; a call binds by the receiver's declared type, as for any member, and either copies the actual class.
> 11. WHEN a type declares a parameterless `Clone()`, THE Compiler SHALL call it wherever the type is cloned and SHALL NOT auto-derive one. What it copies is the developer's to decide; its `owned` return is held to the rule for every owned-returning member, so the value it returns must be one nothing else holds. A class whose base class declares `Clone()` SHALL NOT auto-derive one either, since its own would redeclare an inherited member.

**Requirement 9.5–6 and 9.9.** V3 3.1–3.4 separates storage aliases from ownership tiers and removes the ordinary-binding lending rules. V3 7.3–7.7 and 9.4 add `borrowed ref` for replacement through a loan and treat a bare `ref` to a Copyable_Value field as a borrow of that field.

> **User Story:** As a Mist developer, I want owned bindings to integrate cleanly with the existing borrowed/frozen/readonly ref lending system, regardless of whether the type is an owned type or not.

> 5. WHEN an unrestricted binding is passed to a `readonly ref` parameter, THE Type_Checker SHALL permit the call.
> 6. WHEN an unrestricted binding is passed to a `borrowed` or `frozen` parameter, THE Type_Checker SHALL report an error indicating that an unrestricted binding cannot guarantee exclusive access.

> 9. WHEN an owned binding, or an `owned` field ([owned-fields Requirements 1](../../owned-fields/requirements.md#requirement-1-owned-field-declaration--syntax-and-parsing) and [3](../../owned-fields/requirements.md#requirement-3-owned-type-implies-all-fields-are-owned)), whose type is not Unchangeable is passed to a bare `ref` parameter, including a CLR by-ref parameter projected as `ref` ([clr-ref-interop Requirement 2](../../clr-ref-interop/requirements.md#requirement-2-project-clr-ref-parameters-as-mist-ref-parameters)), THE Type_Checker SHALL report an error. A bare `ref` carries no ownership semantics, so the callee could keep the object or store a shared one back into the binding or field, and it would no longer be the object's sole owner. To change the value in place the developer lends it as `borrowed`; to replace it, the developer passes it to an `owned` parameter and receives the new value from an `owned` return. An owned binding or owned field whose type is Unchangeable MAY be passed to a bare `ref` parameter, since nothing changeable can be shared through it.

**Requirements 10, 12.2–4 and 19.3–5.** V3 1.1–1.6, 3.4, 4.1–4.2, 13.1–13.3 and 15.1 govern field admissibility, explicitly owned structs and local inference. Ordinary structs cannot acquire ownership at the binding, and old programs using that feature are refused.

> **User Story:** As a Mist type author, I want owned types to be free to declare any field type, so that the cooperation contract focuses on behavioral safety rather than structural restriction.

> 1. WHEN an owned type declares a field of any reference type (class, interface, trait), THE Type_Checker SHALL permit the field without requiring the field's type to itself be an owned type.
> 2. THE Type_Checker SHALL NOT report `MIST_OWN_FIELD_NOT_OWNED (historical)` or any equivalent diagnostic that restricts field types of owned type declarations.
> 3. THE Type_Checker SHALL NOT report the `MIST_OWN_TYPE_REQUIRES_OWNED (historical)` diagnostic — this specific diagnostic (which enforced the v1 structural "is this type eligible for ownership" check) is removed entirely.
> 4. WHEN an existing codebase uses `owned` type declarations with non-owned field types, THE Compiler SHALL accept these declarations without error under v2 rules.

> **User Story:** As a Mist developer, I want struct ownership inference removed because any type can now be owned at the binding level, making inference unnecessary.

> 2. WHEN a struct is used in an owned binding (e.g., `owned var p = new Point(3, 4)`), THE Type_Checker SHALL accept the declaration regardless of the struct's field types.
> 3. WHEN a struct is declared with the explicit `owned` modifier, THE Type_Checker SHALL treat it as an owned type with the cooperation contract (same as classes).
> 4. WHEN a struct without the `owned` modifier is held in an owned binding, THE Type_Checker SHALL apply non-owned type rules as defined in Requirement 2.

> 3. WHEN code relies on the v1 owned-type field restriction (expecting non-owned fields to be rejected at the type-declaration site), THE Compiler SHALL silently accept the field types — the v1 restriction no longer exists (Requirement 10). Any code that depended on that rejection for correctness must be re-validated by the developer.
> 4. WHEN code relies on v1 struct ownership inference semantics that differ from v2 binding-level ownership, THE developer SHALL update the code — the Compiler provides no inference-compatibility mode.
> 5. `owned var` bindings and move semantics that were valid in v1 SHALL remain valid in v2 (these mechanics are unchanged), but this is a consequence of the design overlap, not an explicit compatibility guarantee.

**Requirement 13.1–2, 13.4–5, 13.7–8.** V3 1.4–1.6, 3.4, 4.1, 6.5 and 21.4 replace diagnostics that assume binding-level ownership of ordinary types, cloning from shared sources or a blanket prohibition on declaring linear and affine move destinations `owned`. The field diagnostics now judge the slot and source.

> 1. WHEN a mutable method is called on a non-owned type held in an owned binding, THE Type_Checker SHALL report an error identifying the method name, the type name, and explaining that non-owned types appear readonly in owned bindings.
> 2. WHEN a field assignment on an owned-bound instance uses a non-owned source, THE Type_Checker SHALL report an error identifying the field, the source expression, and explaining the provenance requirement.

> 4. WHEN an owned type's method body assigns to a field from a non-owned source, THE Type_Checker SHALL report an error identifying the method, the field, and the non-owned source.
> 5. WHEN an owned type's constructor assigns to a field from a non-owned source, THE Type_Checker SHALL report the same error as method bodies (cooperation contract violation).

> 7. WHEN an IClonable clone is needed but the type does not implement IClonable, THE Type_Checker SHALL report an error naming the first field or subclass that prevents auto-derivation (Requirements 8.6, 8.7 and 8.10) and why, and suggesting that the field be made `owned` or that the type implement `Clone()`.
> 8. WHEN the `owned` binding specifier is applied to a substructural type (`linear`, `affine`, or `relevant`), THE Type_Checker SHALL report an error identifying the binding and the substructural type, explaining that substructural types manage their own usage discipline and cannot be combined with `owned` binding tracking.

**Requirements 16.3 and 18.1–2.** V3 17.1–17.2 rewrites or removes demonstrations and snippets that assume ordinary-type ownership, shared-to-owned cloning or unrestricted field types, under v3 1–6 and 15.1. Copyable values are exempt from tier requirements under 1.12. An owned struct can still demonstrate the tiers under 7.1, and the sample now uses an explicit clone for the owned argument.

> 3. The sample SHALL demonstrate each of the following patterns: owned binding of a non-owned type (restricted access), owned binding of an owned type (full access), field assignment provenance enforcement, IClonable bridging from shared to owned (explicit and implicit, including from lent tiers), move semantics, lending tiers from owned bindings (borrowed, frozen, readonly ref), mutable method access on owned types in owned bindings, the cooperation contract in action, `default` as an owned source (both explicit `default(T)` and bare `default` with an explicitly-typed owned LHS), unrestricted aliasing (the baseline owned bindings prevent), value types satisfying all four lending tiers, a borrowed recipient reading/writing/re-lending, and truth-table state demonstrations (Live, LentReadonly, LentFrozen).

> 1. THE book SHALL document the ownership system in `advanced/ownership.md`, covering the cooperation contract, method call rules for owned vs non-owned types, field assignment provenance, and IClonable. The chapter SHALL be written as the single authoritative description of ownership — no references to prior versions or migration.
> 2. THE book chapter SHALL document: ownership as a binding-level property, the owned type cooperation contract, method visibility rules for non-owned types in owned bindings, field assignment provenance, move semantics, and IClonable bridging (including implicit cloning).

### Purity

[Purity requirements](../../purity/requirements.md)

**Introduction, input table and glossary.** V3 3.1 and 3.5 keep purity's scope ownership of fresh allocations and limit frozen and moved-in class inputs to owned types. V3 6.4 also counts a verified Fresh clone as created by the scope. The introductory `Seeded` example still spells the invalid `owned var l = new List<int>()`, and its `Size` signature still spells the removed `frozen List<int>` input.

> | Input | Origin | May a pure scope read its state? | May it write it? |
> | --- | --- | --- | --- |
> | class, `frozen` | external, but fixed for its lifetime | yes | no |
> | class, `owned` | moved in, so the scope's own | yes | yes |

> `Seeded` is proven pure from declarations alone. The owned binding proves `Seeded` owns `l`, and `Add` promises to touch nothing but `l`, so everything `Add` touches is inside `Seeded`.

> - **Owned (by a scope)**: What a scope created during its evaluation, what was moved into it through an `owned` parameter or binding, a struct it holds by value (but not what that struct's reference-typed fields point at), and, for a local function or lambda, what it captured that its enclosing scope owns.

**Requirements 3.1–3.2 and 8.4.** V3 21.5–21.6 uses a written readonly promise to set the level of an owned accessor or an abstract member where applicable. The inferred abstract promise in 8.4 remains a promise and sets no level. V3 16.1 identifies these passages.

> 1. A modifier from this document SHALL be a promise the member makes about itself. It SHALL add no requirement on an ordinary caller -- no ownership tier, no loan, no modifier -- and SHALL change neither how a call binds nor what is emitted.
> 2. Only a scope that is itself `readonly`, `local` or `pure`, or an expression the language requires to be pure (Requirement 12), SHALL consult these promises, and only to decide which calls it may make.

> 4. WHEN an abstract member declares a promise, every implementation SHALL keep it. WHEN it declares none, it SHALL be inferred to keep exactly the promises every implementation in the program keeps.

**Call table and Requirements 6.3–6.4, 7.1–7.2 and 17.2.** V3 3.5 and Gap G1 in 14.1 remove the ordinary-type forms of frozen inputs, owned parameters and owned returns. The owned-type Lease rules remain. A pure scope can still manipulate the ordinary `List<int>` and `Counter` it just created.

> | Calling... | Allowed on... | Because |
> | --- | --- | --- |
> | a `local readonly` member | an instance the scope owns, or a `frozen` input | it reads only that instance, which cannot change under it |

> 3. A pure scope SHALL call only what the "What a pure scope may call" table admits: a Pure_Member on anything, a Local_Readonly_Member on an instance it owns or a `frozen` input, and a Local_Member on an instance it owns.
> 4. WHEN a pure scope passes an argument to a Local_Member that may store it in an instance the scope owns, the argument SHALL be owned by the scope or unable to change. A `frozen` reference SHALL NOT be stored, since the owned instance may outlive the loan.

> 1. A pure scope MAY read literals, `void`, enum variants, what it owns, the state of a `frozen` input, and any Stable_Field of any object it can reach, including a `readonly` static.
> 2. A pure scope SHALL NOT read a field that is not a Stable_Field of an External object that is not a `frozen` input: reading the current contents of a reference it does not hold frozen is not pure, because the same reference can show different contents at different times.

> 2. The sample SHALL exercise: a pure scope owning a list it builds and adds to; a pure scope reading a `frozen` input lent from an owned binding; a Local_Type driven by a pure scope through an owned binding; a pure higher-order member given a lambda, a `pure` lambda and a method group; a Pure_Function_Type named through an alias, converted to the plain function type and to a CLR delegate; a pure lambda capturing a `readonly` local; a constructorless type whose field initializer calls a pure constructor, defaulted twice and shown independent, and one holding a `List<T>`, taken by `default` and by `new` (Requirement 12.1); a Pure_Type called on a receiver the scope neither owns nor holds frozen; accessors stating their own promises; a `local readonly` local function; a pure member calling a member whose promise is inferred (Requirement 8.2); a readonly member changing what it created (Requirement 11); and case mapping and number formatting in a pure scope (Requirement 13.2).

### Substructural field discipline

[Substructural field discipline requirements](../../substructural-field-discipline/requirements.md)

**Introduction and Requirements 1.1–1.2 and 9.2.** V3 4.1 and 4.3 apply the discipline matrix after checking the field's type. Linear and affine containers cannot hold changeable ordinary fields, relevant fields or `Task<T>`. A relevant container may still hold `Task<T>` with an admissible result type. V3 12.5 and 20.5 add the Lease scope restriction described under Requirement 9.9 below.

> Additionally, with the corrected field containment matrix in place, the `MIST_TC_0110 (historical)` diagnostic (which blanket-prohibits `Task<T>` in fields/properties) becomes obsolete. `Task<T>` has relevant discipline and `ValueTask<T>` has linear discipline — the matrix already enforces that only containers with compatible disciplines may hold them (relevant/linear containers for Task, linear-only for ValueTask), which guarantees the same structured-concurrency invariants as a bare Task local. This spec removes `MIST_TC_0110 (historical)` and relies on the matrix rules instead.

> 1. WHEN a **linear** container declares a field, THE DropAnalyzer SHALL permit fields of any discipline (linear, affine, relevant, unrestricted) because the container's exactly-once drop satisfies all field invariants.
> 2. WHEN an **affine** container declares a field, THE DropAnalyzer SHALL permit only affine and unrestricted fields. IF the field's discipline is linear or relevant, THEN THE DropAnalyzer SHALL report exactly one compile-time error per incompatible field, indicating that affine containers may never be dropped and therefore cannot satisfy the field's at-least-once drop requirement.

> 2. WHEN `Task<T>` (relevant discipline) is used as a field type in a relevant or linear container, THE DropAnalyzer SHALL permit the field because the discipline-compatibility matrix (Requirement 1 AC 1, AC 3) allows relevant fields in relevant and linear containers.

**Requirement 1.5.** V3 4.1 applies the owned-type field admissibility check to explicitly owned containers. An unrestricted container may hold a changeable ordinary field. An explicitly owned container's field must be an owned type, an unchangeable type, or a type parameter constrained `owned`, `linear` or `affine`.

> 5. WHEN an **owned** container (explicit `owned` keyword, no substructural modifier) declares a field, THE DropAnalyzer SHALL apply the same permissible-field rules as an unrestricted container (criteria 4), because `owned` alone provides no substructural drop guarantee.

**Introduction and Requirements 3.5, 3.9, 4.2–4.7.** V3 4.1 and 4.3 accept type parameters constrained `owned`, `linear` or `affine` for the ownership check and then apply discipline compatibility. The sample's `LinearValueTaskHolder<T> where T : owned` uses a `ValueTask<T>?` field under 4.4 and 5.4. The older text makes a substructural constraint mandatory across the stated cases and describes discipline alone as sufficient.

> 2. Requiring substructural constraints on generic type parameters used as fields in substructural containers (or rejecting the declaration).

> 5. WHEN a type parameter has a `linear` constraint, THE Compiler SHALL treat it as having the `Linear` discipline for the purposes of the field containment check defined in the substructural compatibility table (container may hold any discipline).

> 9. IF a type parameter has no substructural constraint and is used as a field in a type with a substructural discipline, THEN THE Compiler SHALL emit a diagnostic error indicating that the type parameter requires a substructural constraint to be held in that container.

> 2. IF the type parameter has no substructural constraint, THEN THE DropAnalyzer SHALL treat it as unrestricted for the containment check.
> 3. IF a type parameter used as a field in a substructural container (linear, affine, or relevant) has no substructural constraint, THEN THE DropAnalyzer SHALL report a compile-time error indicating that the type parameter needs a constraint, regardless of whether the container's discipline would permit unrestricted fields in the concrete-type case.
> 4. WHEN a linear container declares a field of type `T` with no substructural constraint, THE DropAnalyzer SHALL report: "Linear type '{ContainerName}' contains field '{FieldName}' of unconstrained type parameter '{T}'. Add a substructural constraint (e.g., 'where {T} : linear') to ensure the field's discipline is compatible."
> 5. WHEN an affine container declares a field of type `T` with no substructural constraint, THE DropAnalyzer SHALL report: "Affine type '{ContainerName}' contains field '{FieldName}' of unconstrained type parameter '{T}'. Add a substructural constraint (e.g., 'where {T} : affine') to ensure the field's discipline is compatible."
> 6. WHEN a relevant container declares a field of type `T` with no substructural constraint, THE DropAnalyzer SHALL report: "Relevant type '{ContainerName}' contains field '{FieldName}' of unconstrained type parameter '{T}'. Add a substructural constraint (e.g., 'where {T} : relevant') to ensure the field's discipline is compatible."
> 7. WHEN a type parameter has a substructural constraint, THE DropAnalyzer SHALL determine the field's effective discipline from the constraint and apply the Requirement 1 compatibility matrix. IF the constraint's discipline is compatible with the container's discipline per that matrix, THEN THE DropAnalyzer SHALL permit the field. IF it is not compatible, THEN THE DropAnalyzer SHALL report the corresponding Requirement 2 diagnostic for the container/field discipline mismatch.

**Requirements 5.3, 5.5 and 6.3.** V3 5.2 and 16.1 remove linear satisfying a relevant constraint. Linear still satisfies an affine constraint.

> 3. WHEN a type argument is provided for a type parameter with a `relevant` constraint, THE Compiler SHALL verify the type argument has `Relevant` or `Linear` discipline. IF the type argument has neither `Relevant` nor `Linear` discipline, THEN THE Compiler SHALL report a diagnostic indicating that the type argument does not satisfy the 'relevant' constraint on that type parameter.

> 5. IF the type argument is itself a type parameter with its own substructural constraint, THEN THE Compiler SHALL accept the type argument when its constraint is equal to or stricter than the required constraint according to the discipline satisfaction hierarchy (linear satisfies all; affine satisfies only affine; relevant satisfies only relevant; unconstrained satisfies none).

> **User Story:** As a language designer, I want the substructural constraint satisfaction to follow the discipline lattice, so that linear types (which guarantee exactly-once) can satisfy both affine (≤1) and relevant (≥1) constraints.

> 3. WHEN a type argument with `linear` discipline is provided for a type parameter constrained to `relevant`, THEN THE constraint checker SHALL accept the type argument (exactly-once ⊆ at-least-once).

**Requirements 7.2 and 8.2.** V3 4.1, 4.3, 5.2, 9.5 and 17.2 remove the inadmissible examples from the sample and book. The proof still shows the permitted relevant-task field and the linear task field taken by exchange before awaiting.

> 2. The sample SHALL demonstrate at minimum the following valid combinations: a linear container with linear, affine, relevant, and unrestricted fields; an affine container with affine and unrestricted fields; a relevant container with relevant and unrestricted fields; at least one generic substructural container with a constrained type parameter (e.g., `where T : affine`); at least one instantiation site that satisfies the generic constraint; a relevant container holding a `Task<T>` field (proving MIST_TC_0110 (historical) removal — Task is relevant, relevant containers hold relevant fields); a linear container holding a `Task<T>` field (linear holds anything); and a linear container holding a `ValueTask<T>` field (ValueTask is linear, linear containers hold linear fields).

> 2. THE book section SHALL demonstrate: the discipline compatibility matrix (which containers can hold which fields), the reasoning behind each rule (drop guarantee analysis), how to use substructural constraints on generic type parameters, and constraint satisfaction subtyping (linear satisfies both affine and relevant).

**Requirements 9.4 and 9.6–9.8.** V3 4.1 and 4.3 require an admissible field type as well as a compatible drop discipline. For both 9.4 and 9.8(b), v3 5.4 also requires `ValueTask<T>` to have an admissible result type. Owned result types are allowed because retrieving the result consumes the task. Other result types must satisfy 4.1. The proof's `LinearValueTaskHolder<int>` uses the permitted `ValueTask<int>` form. A `ValueTask<List<int>>` field is refused because `List<int>` is an ordinary changeable type. V3 1.7–1.9 and 9.5 govern tier and consumption requirements for owned tasks in 9.6, v3 5.2 and 5.4 qualify the generic admissions in 9.7, and v3 4.3 removes 9.8(a)'s admission of `Task<T>` in a linear container. [SubstructuralFieldDiscipline/Program.mist, line 297](../../../samples/SubstructuralFieldDiscipline/Program.mist#L297)

> 4. WHEN `ValueTask<T>` (linear discipline) is used as a field type in a linear container, THE DropAnalyzer SHALL permit the field because the discipline-compatibility matrix (Requirement 1 AC 1) allows linear fields in linear containers.

> 6. THE Compiler SHALL continue to permit `Task<T>` and `ValueTask<T>` in local variables, method parameters, and return types (existing behavior preserved).
> 7. WHEN a generic type parameter constrained to `relevant` (e.g., `where T : relevant`) is instantiated with `Task<T>`, THE constraint checker SHALL accept the type argument because `Task<T>` has relevant discipline. WHEN a generic type parameter constrained to `linear` is instantiated with `ValueTask<T>`, THE constraint checker SHALL accept the type argument because `ValueTask<T>` has linear discipline.
> 8. THE existing test files `TaskStorageRestrictionDiagnosticTests.cs` and `TaskStorageRestrictionPropertyTests.cs` SHALL be updated to verify: (a) `Task<T>` IS permitted in relevant and linear container fields without any diagnostic, (b) `ValueTask<T>` IS permitted in linear container fields without any diagnostic, and (c) `Task<T>` in affine or unrestricted container fields and `ValueTask<T>` in affine, relevant, or unrestricted container fields produce the standard discipline-compatibility diagnostic from Requirement 2 (not `MIST_TC_0110 (historical)`).

**Requirement 9.9.** V3 4.3 still permits a relevant task field in a relevant container, as `RelevantTaskHolder<int>` demonstrates. V3 5.2 also checks the result type at instantiation and refuses `Task<Engine>` for an owned `Engine` even when the container and field disciplines are compatible. Under v3 12.5 and 20.5, even with an admissible result type and containing field, the compiler refuses field storage that would let the task leave the scope of a Lease it holds. This applies to Leases passed as arguments or read from context. The task in `RelevantTaskHolder<int>` holds no Lease. [SubstructuralFieldDiscipline/Program.mist, line 288](../../../samples/SubstructuralFieldDiscipline/Program.mist#L288)

> 9. IF any code path previously guarded by `MIST_TC_0110 (historical)` becomes reachable after removal, THEN THE DropAnalyzer's discipline-compatibility matrix SHALL handle it correctly — no new diagnostic ID is needed because the matrix rules from Requirement 1 already cover all cases.

The proof checks compare the blocks with sample source and the checked-in baseline. The switch-branch report records the sample compilation failures at this base, so the matching slices do not establish fresh stdout for those failing samples. [Switch-branch validation](switch-branch.md)
