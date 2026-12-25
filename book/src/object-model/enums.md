# Enums

Enums in Mist define named constant sets with an underlying type. Unlike C# enums which are limited to integral types, Mist enums can have any readonly type as their underlying type — including strings, structs, classes, and even type unions.

## Name-Only Enums

When no underlying type is specified and members have no explicit values, the enum uses `byte` as its underlying type and auto-assigns sequential values starting from 0.

{{#tabs }}
{{#tab name="Mist" }}
```mist
{{#include ../../snippets/object-model/enums/name-only.mist}}
```
{{#endtab }}
{{#tab name="Emitted C#" }}
```csharp
{{#include ../../snippets/object-model/enums/name-only.cs}}
```
{{#endtab }}
{{#endtabs }}

Name-only enums are the simplest form — you list the member names and the compiler handles the rest.

## Mixed Explicit and Implicit Values

An enum can mix members with explicit values and members without. Members without a value increment from the last explicit value.

{{#tabs }}
{{#tab name="Mist" }}
```mist
{{#include ../../snippets/object-model/enums/mixed-values.mist}}
```
{{#endtab }}
{{#tab name="Emitted C#" }}
```csharp
{{#include ../../snippets/object-model/enums/mixed-values.cs}}
```
{{#endtab }}
{{#endtabs }}

`NotFound` has no explicit value, so it receives 401 — one more than the preceding `BadRequest` (400). This mirrors the auto-increment behavior familiar from C-style enums.

## Typed Enums

An enum with an explicit underlying type annotation declares the type after a colon. Each member specifies its value after a colon separator.

{{#tabs }}
{{#tab name="Mist" }}
```mist
{{#include ../../snippets/object-model/enums/typed.mist}}
```
{{#endtab }}
{{#tab name="Emitted C#" }}
```csharp
{{#include ../../snippets/object-model/enums/typed.cs}}
```
{{#endtab }}
{{#endtabs }}

### Union Underlying Types

The underlying type can be a type union, allowing members to hold values of different types within the same enum.

{{#tabs }}
{{#tab name="Mist" }}
```mist
{{#include ../../snippets/object-model/enums/union-underlying.mist}}
```
{{#endtab }}
{{#tab name="Emitted C#" }}
```csharp
{{#include ../../snippets/object-model/enums/union-underlying.cs}}
```
{{#endtab }}
{{#endtabs }}

Each member's value is implicitly converted into the union type. We'll cover type unions in detail in the [Type Unions](../type-system/type-unions.md) chapter.

## String Enums with Auto-Inferred Values

When an enum's underlying type is `string`, members without explicit values automatically use their variant name as the string value. This is convenient for enums where the string representation matches the member name.

{{#tabs }}
{{#tab name="Mist" }}
```mist
{{#include ../../snippets/object-model/enums/string-auto-inference.mist}}
```
{{#endtab }}
{{#tab name="Emitted C#" }}
```csharp
{{#include ../../snippets/object-model/enums/string-auto-inference.cs}}
```
{{#endtab }}
{{#endtabs }}

`Permission` uses all-implicit values — each member gets its own name as the string value. `Environment` mixes explicit and implicit: `Development` maps to `"dev"` and `Production` maps to `"prod"`, while `Staging` defaults to `"Staging"`. This only applies to `string`-backed enums; numeric enums still auto-increment from 0.

## User-Defined Underlying Types

Enums can use user-defined structs or classes as their underlying type, provided the type is `readonly`. Each member's value is an instance of that type.

### Struct Underlying Type

{{#tabs }}
{{#tab name="Mist" }}
```mist
{{#include ../../snippets/object-model/enums/struct-underlying.mist}}
```
{{#endtab }}
{{#tab name="Emitted C#" }}
```csharp
{{#include ../../snippets/object-model/enums/struct-underlying.cs}}
```
{{#endtab }}
{{#endtabs }}

### Class Underlying Type

{{#tabs }}
{{#tab name="Mist" }}
```mist
{{#include ../../snippets/object-model/enums/class-underlying.mist}}
```
{{#endtab }}
{{#tab name="Emitted C#" }}
```csharp
{{#include ../../snippets/object-model/enums/class-underlying.cs}}
```
{{#endtab }}
{{#endtabs }}

The underlying type must be `readonly` — this ensures enum values are immutable after construction. All types used as enum underlying types must be explicitly marked `readonly`.

## Implicit Conversion

Enum values implicitly convert to their underlying type. You can assign an enum member directly to a variable of the underlying type without a cast.

{{#tabs }}
{{#tab name="Mist" }}
```mist
{{#include ../../snippets/object-model/enums/implicit-conversion.mist}}
```
{{#endtab }}
{{#tab name="Emitted C#" }}
```csharp
{{#include ../../snippets/object-model/enums/implicit-conversion.cs}}
```
{{#endtab }}
{{#endtabs }}

This is a widening conversion — the enum value is always a valid instance of its underlying type, so the conversion is safe and implicit. An enum over a union converts to that whole union: with `enum Mixed : int | string`, `Mixed.Text` assigns or passes as an `int | string` holding its string. An enum also enters a union that holds its underlying type, as the value it wraps. The reverse (narrowing from the underlying type back to the enum) is not allowed — there's no guarantee an arbitrary value of the underlying type corresponds to a named enum member.

## Pattern Matching

Enum values support pattern matching with the `is` keyword.

{{#tabs }}
{{#tab name="Mist" }}
```mist
{{#include ../../snippets/object-model/enums/pattern-matching.mist}}
```
{{#endtab }}
{{#tab name="Emitted C#" }}
```csharp
{{#include ../../snippets/object-model/enums/pattern-matching.cs}}
```
{{#endtab }}
{{#endtabs }}

`d is Direction.North` checks equality — it's the same as `d == Direction.North`. Two values are equal when they are the same member or their members hold equal values, whatever the underlying type is.

## How an Enum Is Stored

When each member has a distinct constant number and the backing type is one of the eight C# integer types, Mist emits a .NET enum. It takes the width of that type. A name-only enum takes one byte and an `int` enum takes four. .NET can sort these values, parse their names and use them as dictionary keys. By default, `System.Text.Json` writes a number. With `JsonStringEnumConverter` it writes a name.

Such an enum also meets the constraint `System.Enum`, so `Enum.GetNames<Mode>()`, `Enum.GetValues<Mode>()` and `JsonStringEnumConverter<Mode>` work, and so does your own `where T : Enum`. An enum stored as a struct is refused there with `MIST0178`, which gives the reason.

A number read from .NET can have no matching member. It prints as a number. A Mist cast still looks for a member and returns an absent value when there is no match.

Other enums use a struct that stores the member position. This includes string and union values, values computed at run time, members that share a number, and the member name `value__` reserved by C#. Up to 256 members fit in one byte. The underlying values are shared. JSON carries a `Value` property and reading it selects the first equal member. If none matches, the constructor throws `JsonException`.

An enum is not an object of its own, so it cannot be used as a lock: `Monitor.Enter(mode)` locks a copy. Lock on an object made for the purpose.

An enum that marks a [`default` member](../advanced/default-keyword.md#enum-default-variant-designation) is [stampable](../type-system/stampability.md#enums-ranges-and-newtypes), so `new Mode[100]` is allowed and every element holds that default.

Mist initializes storage with the declared default even when its number is nonzero. A .NET method returning the zero value of a native enum gives number zero, which can be a different member or have no name.
