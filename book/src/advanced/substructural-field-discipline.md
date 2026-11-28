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

Ownership adds a second requirement. `linear` and `affine` imply `owned`, so a linear or affine container is an [owned type](./ownership.md#owned-types), and every field of an owned type must be an owned type or a type whose values cannot change. A `relevant` type, like a type with no discipline, is an ordinary type, and an ordinary type holds no owned value. So the matrix splits the fields with no discipline into three columns: owned types, unchangeable types such as `int`, `string` or a `readonly` class holding nothing changeable, and ordinary changeable types, whose values are shared references.

## The Compatibility Matrix

The matrix follows from matching container promises against field requirements, and from the ownership rule:

| Container ↓ \ Field → | `linear` | `affine` | `relevant` | owned | unchangeable | ordinary changeable |
|---|---|---|---|---|---|---|
| **`linear`** | ✓ | ✓ | ✗ | ✓ | ✓ | ✗ |
| **`affine`** | ✗ | ✓ | ✗ | ✓ | ✓ | ✗ |
| **`relevant`** | ✗ | ✗ | ✓ | ✗ | ✓ | ✓ |
| **no discipline** | ✗ | ✗ | ✗ | ✗ | ✓ | ✓ |

- **Linear containers** satisfy every drop requirement, since exactly-once covers them all, but a linear container is owned, so it owns its whole graph: it holds linear, affine and other owned fields, and data that cannot change. A `relevant` field or a changeable shared reference has no place in it. `Task<T>` is relevant, so a task is held by a `relevant` type instead.
- **Affine containers** may never be dropped (0 drops is valid), so they cannot hold fields that require at least one drop (linear, relevant). Like linear containers, they are owned and hold no shared reference.
- **Relevant containers** may be dropped multiple times, so they cannot hold fields that require at most one drop (linear, affine). They are ordinary, so they hold no owned value, and they may hold shared references.
- **Containers with no discipline** make no guarantees at all — only fields with no discipline are safe, and as ordinary types they hold no owned value. A container with no discipline that is declared `owned` is still refused a linear, affine or relevant field, and as an owned type it holds only owned fields and unchangeable data.

An array is a container with no discipline too, so an array literal or `new T[n]` whose element type is `linear` or `affine` is refused with `MIST0458`.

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

Each rejection in the matrix has a clear justification rooted in what would go wrong at runtime:

**Affine container + linear/relevant field:** An affine value may be forgotten (never dropped). If it holds a linear field, that field's `Drop()` never fires — violating exactly-once. If it holds a relevant field, the at-least-once guarantee is also violated.

**Relevant container + linear/affine field:** A relevant value may be dropped multiple times (it's aliasable). If it holds a linear field, that field's `Drop()` would fire more than once — violating exactly-once. If it holds an affine field, the at-most-once guarantee is violated.

**Container with no discipline + any substructural field:** A value with no discipline has no drop guarantee at all. It might never be dropped, or it might be dropped many times. No substructural field can safely live here.

**Linear or affine container + relevant or changeable ordinary field:** The container is owned, so it must own its whole graph. A relevant value or a changeable ordinary object is a shared reference that other holders may reach, so the field is refused with `MIST0237`, whatever its drop count would allow.

**Relevant container, or one with no discipline, + owned field:** An ordinary container is itself a shared reference, so an owned field reached through it could not be trusted to have one holder. The field is refused with `MIST0531`.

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

## Summary

The substructural field discipline ensures that composite types remain sound by matching container drop guarantees against field requirements:

1. **Linear containers** hold linear, affine and other owned fields, and unchangeable data — exactly-once covers every drop requirement, and the container owns its whole graph.
2. **Affine containers** hold affine and other owned fields, and unchangeable data — because they might never drop, and they too are owned.
3. **Relevant containers** hold relevant fields and fields with no discipline, but no owned value — because they might drop multiple times, and they are ordinary.
4. **Containers with no discipline** hold only fields with no discipline — they make no promises.

For generics, substructural constraints (`where T : linear/affine/relevant`) let the compiler verify the matrix at definition time rather than waiting for instantiation. A linear type can be used where an affine one is required.
