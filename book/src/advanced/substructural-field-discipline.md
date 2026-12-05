# Substructural Field Discipline

The previous chapter introduced drop semantics — how each substructural discipline determines when and how often `Drop()` fires. This chapter builds on that foundation to answer a harder question: **which types can a container safely hold as fields?**

A field's lifecycle is bound to its container. When the container is dropped, its fields are dropped too. This means the container's drop guarantee must be compatible with what each field requires. The compiler enforces this through the **discipline-compatibility matrix**.

## The Drop Guarantee

Each discipline makes a specific promise about how many times `Drop()` fires on the container:

| Discipline | Drop fires... |
|---|---|
| `linear` | Exactly once |
| `affine` | 0 or 1 times |
| `relevant` | 1 or more times |
| No discipline | 0 to many times |

A field's discipline requires certain guarantees from its container. A `linear` field needs exactly one drop. A `relevant` field needs at least one. An `affine` field needs at most one. A field with no discipline doesn't care.

A linear or affine container is also an [owned type](./ownership.md#owned-types).
Its fields hold owned values or values that cannot change. A relevant
container is an ordinary type and can hold shared references.

## The Compatibility Matrix

The matrix follows from matching container promises against field requirements, and from the ownership rule:

| Container ↓ \ Field → | `linear` | `affine` | `relevant` | owned | unchangeable | ordinary changeable |
|---|---|---|---|---|---|---|
| **`linear`** | ✓ | ✓ | ✗ | ✓ | ✓ | ✗ |
| **`affine`** | ✗ | ✓ | ✗ | ✓ | ✓ | ✗ |
| **`relevant`** | ✗ | ✗ | ✓ | ✗ | ✓ | ✓ |
| **`owned` with no drop discipline** | ✗ | ✗ | ✗ | ✓ | ✓ | ✗ |
| **ordinary with no drop discipline** | ✗ | ✗ | ✗ | ✗ | ✓ | ✓ |

A `Task<T>` is relevant, so a relevant type can hold it. An array is
ordinary and cannot hold owned values, including linear and affine ones.

{{#tabs }}
{{#tab name="Mist" }}
```mist
{{#include ../../snippets/advanced/substructural-field-discipline/compatibility-matrix.mist}}
```
{{#endtab }}
{{#tab name="Emitted C#" }}
```csharp
{{#include ../../snippets/advanced/substructural-field-discipline/compatibility-matrix.cs}}
```
{{#endtab }}
{{#endtabs }}

`Label` is a `readonly` class, so nothing in it can change once it is built, and the linear container may hold it. `Tally` can change, so it is a shared reference that any number of holders may reach: the relevant container may hold it and the linear one may not. Both locals are released at the end of `Main`, `feed` first:

```text
Each container holds what its discipline can promise:
RelevantHolder.Drop()
Subscription(3).Drop()
LinearHolder.Drop()
Resource(1).Drop()
Token(2).Drop()
```

## Drop Guarantee Reasoning

An affine container may never be dropped, so it cannot hold a field
that must be dropped. A relevant container may be dropped more than once.
Its fields must be safe to drop repeatedly. A container with no drop
discipline gives its fields no cleanup guarantee.

{{#tabs }}
{{#tab name="Mist" }}
```mist
{{#include ../../snippets/advanced/substructural-field-discipline/drop-guarantee-reasoning.mist}}
```
{{#endtab }}
{{#tab name="Emitted C#" }}
```csharp
{{#include ../../snippets/advanced/substructural-field-discipline/drop-guarantee-reasoning.cs}}
```
{{#endtab }}
{{#endtabs }}

When you attempt an invalid combination, the compiler produces a targeted error message explaining exactly which invariant would be violated:

```
error MIST0240: Affine type 'MyContainer' cannot contain linear field 'Handle':
    the container may never be dropped, which the field's discipline does not allow.
```

## Generic Substructural Constraints

Without generics, the matrix is straightforward — you can see the field's discipline directly in the type. But what about `linear class Box<T> { T Value; }`? The compiler doesn't know what `T` is at definition time.

The solution is **substructural constraints**: `where T : linear`, `where T : affine`, or `where T : relevant`. These tell the compiler what discipline the type argument must have, allowing it to verify the matrix at the definition site.

Without a constraint, the compiler rejects the field:

```
error MIST0241: Linear type 'Box<>' contains field 'Value' of unconstrained
    type parameter 'T'. Add a substructural constraint, such as 'where T : linear'.
```

With the constraint, the compiler treats `T` as having that discipline for the matrix check:

{{#tabs }}
{{#tab name="Mist" }}
```mist
{{#include ../../snippets/advanced/substructural-field-discipline/generic-constraints.mist}}
```
{{#endtab }}
{{#tab name="Emitted C#" }}
```csharp
{{#include ../../snippets/advanced/substructural-field-discipline/generic-constraints.cs}}
```
{{#endtab }}
{{#endtabs }}

Substructural constraints can be combined with other constraints — `where T : linear, class` is valid (the type must be linear and a reference type). However, you cannot combine multiple substructural constraints on the same parameter — `where T : linear, affine` is an error.

## Constraint Satisfaction Subtyping

When instantiating a generic type, the type argument must satisfy the constraint. The satisfaction rules follow the discipline lattice:

| Type argument discipline | Satisfies `linear`? | Satisfies `affine`? | Satisfies `relevant`? |
|---|---|---|---|
| `linear` | ✓ | ✓ | ✗ |
| `affine` | ✗ | ✓ | ✗ |
| `relevant` | ✗ | ✗ | ✓ |
| no discipline | ✗ | ✗ | ✗ |

A `linear` type satisfies an `affine` constraint, because exactly-once (linear) is a stronger guarantee that implies at-most-once (affine). Exactly-once implies at-least-once too, yet a `linear` type does not satisfy a `relevant` constraint: a `linear` type is owned, and a type parameter constrained `relevant` is ordinary, so the generic code would treat its values as shared references. That instantiation is refused with `MIST0536`.

So you can pass a `linear` type to a generic that only requires `affine`, while a relevant box takes a relevant type:

{{#tabs }}
{{#tab name="Mist" }}
```mist
{{#include ../../snippets/advanced/substructural-field-discipline/constraint-satisfaction.mist}}
```
{{#endtab }}
{{#tab name="Emitted C#" }}
```csharp
{{#include ../../snippets/advanced/substructural-field-discipline/constraint-satisfaction.cs}}
```
{{#endtab }}
{{#endtabs }}

An `affine` type only satisfies `affine` (not `linear` or `relevant`). A `relevant` type only satisfies `relevant` (not `linear` or `affine`). A type with no discipline satisfies no substructural constraint at all. A value of a type parameter constrained `linear` or `affine` is owned, so it is moved into its container through an `owned` parameter, as `AffineHolder` and `LinearBox` take theirs.
