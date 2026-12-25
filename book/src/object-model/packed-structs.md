# Packed Structs

A `packed struct` stores its instance fields together, starting at the lowest bit. A Boolean
uses one bit. A bounded whole-number range and an enum use the fewest bits that hold their
values. Other numbers retain every bit. Structs, tuples and newtypes pack recursively inside
a packed field and keep their ordinary layout when read out of it.

{{#tabs }}
{{#tab name="Mist" }}
```mist
{{#include ../../snippets/object-model/packed-structs/header.mist}}
```
{{#endtab }}
{{#tab name="Emitted C#" }}
```csharp
{{#include ../../snippets/object-model/packed-structs/header.cs}}
```
{{#endtab }}
{{#endtabs }}

The optional length is in bytes. This header reserves exactly two bytes. Without a length,
the compiler uses the fewest whole bytes that hold the entries, with a minimum of one.
`_ : 1;` skips one bit. Fields never state a width: their types decide it. If an entry no
longer fits, compilation reports it rather than moving into additional bytes.

An ordinary struct can contain several `packed { ... }` or `packed(N) { ... }` groups beside
its ordinary fields. A group holds fields and skips. A `ref struct` can hold groups too, but it cannot
be packed itself, because every packed type is stampable and a `ref struct` is not. Only stampable types can be stored in a
packed region; ownership-bearing structs cannot be components, because reading them makes a
copy. Generic storage accepts `where T : stampable`, and each closed type has its own layout.

Read and assign fields normally, including nested fields, compound assignments, object
initializers and property patterns. Reading a struct component produces an ordinary copy.
Assigning one component preserves its neighbours. Concurrent writes to neighbouring components
can lose one another's changes: protect the whole region when tasks must coordinate.

The whole packed struct can be passed by reference. An individual component cannot be a `ref`
or `out` argument, a `ref` local or a `ref` result, even if it occupies whole bytes. A readonly
method can be called on a struct component; a mutating method is refused because it would
change a copy. A `readonly ref` parameter refuses a component as it refuses a property.
The exchange operators `:=:`, `:=` and `=:` work on components as on ordinary fields.
Each receiver is evaluated once, neighbouring fields keep their values, and a take leaves the
field holding its type's default.

A property of a packed struct works as it does in any struct. The storage of an automatic property is
packed, and reading the property gives a copy, so `marker.Place.X = 3` is an error when `Place` is a
property. Assign the whole property instead.

Explicit numeric casts require a written length of at most eight bytes and fields and skips
that fill it exactly. Converting from a number returns an optional packed value: an invalid
field encoding or a bit above the length makes it absent. Skipped bits are ignored on input
and cleared on output. A signed target of the same width uses its highest bit as the sign.

Every packed struct supports `==` and `!=`. Equality compares its fields, ignoring padding and
skips; a nested struct's declared equality operator takes precedence. Hashing agrees with
equality, including positive and negative floating-point zero. NaN compares unequal.

## Packed Enums

Packed enums and .NET flags are the next piece of this feature. Their designed pattern rule is
that a named set asks for at least those flags: `is AllExceptDelete` also matches `All`.
Ordinary enums in packed structs continue to hold exactly one member.
