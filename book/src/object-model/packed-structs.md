# Packed Structs and Enums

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

A `packed enum` holds a set of flags. A plain member gets the next bit; a `default` member
without a value has nothing on. `_` skips one bit and `_ : N` skips N. A member may name a
constant combination of earlier members with `|`, `&`, `^`, `~` and shifts. Every owned bit
must also have a member naming that bit alone. A complement flips only owned bits, including
flags declared later in the enum.

{{#tabs }}
{{#tab name="Mist" }}
```mist
{{#include ../../snippets/object-model/packed-structs/permissions.mist}}
```
{{#endtab }}
{{#tab name="Emitted C#" }}
```csharp
{{#include ../../snippets/object-model/packed-structs/permissions.cs}}
```
{{#endtab }}
{{#endtabs }}

`is` asks for at least the flags in a named set: `is AllExceptDelete` is true of `All`.
A zero member matches only nothing on. Use `is == Permission.Read` or `==` for exact equality.
Patterns combine with `and`, `or` and `not`; containment does not establish equality for a
refinement. Switch arms use the same rules, so put a named set before a flag that it contains.
An arm for each single flag and one for zero makes a Mist packed enum switch complete.

Use `|=`, `&= ~` and `^=` to add, remove and toggle flags. A loop visits the original set of
single flags, lowest first, even when its body changes the value. Named sets are not visited.
Text follows .NET flags formatting, including names for combined sets. Packed enums are
stampable, work in arrays and packed components, and can be passed by `ref` as whole values.

A backing type, such as `ushort`, fixes the width and permits ordinary enum numeric widening.
A cast back gives an optional: unowned bits make it absent, while skipped bits read as off.
Signed backing types may use their highest bit as a flag. A length such as `packed(3) enum`
reserves that many bytes; lengths 1, 2, 4 and 8 instead require the matching backing type.
A length of at most eight bytes permits explicit numeric casts to and from sufficiently wide
whole numbers. Without either a backing or a length, or with a longer length, numeric
conversion is refused. Arithmetic does not implicitly turn a packed enum into its number.

There is no language limit on the number of flags. The C# backend emits native flags enums
where C# can hold them and byte-valued structs for wider sets. .NET loads
no array whose elements take more than 65,535 bytes, so that backend refuses a packed enum
above that size, and an array or a `List` of a larger packed struct, with `MIST0733`.
.NET flags use the same constructs, but preserve all backing bits, even unnamed ones, and
always accept numeric casts. See [.NET interop](../advanced/dotnet-interop.md#flags-enums).
A newtype of a packed enum has its own nominal flag members and the same bit layout. It copies to
its source implicitly; a cast back copies the source directly. A generic newtype uses byte storage
because C# cannot declare a generic enum. Ordinary enums continue to hold exactly one member.
