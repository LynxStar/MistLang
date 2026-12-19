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

A `Task<T>` is relevant, so a relevant type can hold it. An array that owns
linear or affine values carries their discipline. An array of borrowed pages
releases its loans when it ends. The original owners drop the pages.
See [storing owned and borrowed values](ownership.md#storing-owned-and-borrowed-values).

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

Give a generic field a constraint that fits its container.
A linear box can use `where T : linear` for a field that needs exactly
one drop. It can also use `where T : owned` for a field that holds an
owned type without a linear or affine discipline. A linear box with an
unconstrained `T` field is refused with `MIST0241`.

Here `LinearBox<FileHandle>` holds a linear handle and `OwnedBox<Gauge>`
holds an owned gauge. Each constructor takes ownership of its argument.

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

For a conventional parameter, the argument must pass both the discipline and ownership checks.

| Type argument | `linear` | `affine` | `relevant` | `owned` |
|---|---|---|---|---|
| `linear` | ✓ | ✓ | ✗ | ✗ |
| `affine` | ✗ | ✓ | ✗ | ✗ |
| `relevant` | ✗ | ✗ | ✓ | ✗ |
| Owned with no drop discipline | ✗ | ✗ | ✗ | ✓ |
| Ordinary with no drop discipline | ✗ | ✗ | ✗ | ✗ |

A `linear` type satisfies an `affine` constraint, because exactly-once (linear) is a stronger guarantee that implies at-most-once (affine). Exactly-once implies at-least-once too, so the discipline check for `relevant` also admits a linear type. A conventional `relevant` parameter permits shared aliases. Its separate ownership check refuses an owned linear argument with `MIST0536`. A projected parameter preserves the actual qualification.

A linear owner can store either argument admitted by `where T : affine`. Its single Drop satisfies both. An affine owner with the same field fails at its declaration because it may skip the Drop that a linear argument requires. The same rule checks optional fields, owned array elements and property backing storage. A retained borrowed element leaves its Drop obligation with its lender.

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

A value of a type parameter constrained `owned`, `linear` or `affine`
can move into its container through an `owned` parameter, as the
constructors in these examples show.
