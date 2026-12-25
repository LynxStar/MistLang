# Ticket Desk

Two complete programs show how Mist features work together. The first uses
refinements and automatic cleanup to manage seat reservations. The second
uses variadic types and pure functions to generate seat labels.

## Reserve a Seat

The desk's type carries its number of rows and seats per row. Its nested `Seat` type accepts labels such as `A7`. `Reserve` checks that the seat exists in this venue, that there is room, and that the seat is available. The third reservation below reaches the capacity guard.

{{#tabs }}
{{#tab name="Mist" }}
```mist
{{#include ../../snippets/introduction/ticket-desk.mist}}
```
{{#endtab }}
{{#tab name="Emitted C#" }}
```csharp
{{#include ../../snippets/introduction/ticket-desk.cs}}
```
{{#endtab }}
{{#endtabs }}

**Output**

```text
Mist Meetup: guest 42, seat A1
Mist Meetup: guest 7, seat A2
Sold out
Desk closed with 2 reservations
```

The [newtype](../type-system/newtypes.md) keeps user IDs distinct from ordinary integers, while the [generic alias](../type-system/type-aliases.md) fixes the request dictionary's key and leaves its value type open. Numeric [refinements](../type-system/refinement-types.md) bound the venue to rows A–Z and seats 1–9. The [dependent type](../type-system/dependent-types.md) carries the chosen dimensions. The `is` pattern checks each incoming string against the nested regex refinement before it reaches `Reserve`.

[Structured context](../advanced/structured-context.md) supplies the event name.
The [linear discipline](../advanced/drop-semantics.md#linear-types) calls
`Drop()` once when the desk leaves scope. It prints the final count.
A linear type is also an [owned type](../advanced/ownership.md#owned-types).
The desk stores its bookings in a string of the seats taken and an integer
count. Updating a booking replaces those values.

## Build and Check Seat Labels

One [variadic](../type-system/variadics.md) record holds either a row and seat number, or a row, seat number, and offset. `Map` expands those fields into a callback with the matching parameters. The [`pure` type](../advanced/purity.md#promises-on-a-type) makes its fields readonly and its methods pure. Requiring a pure callback keeps external side effects out of these transformations.

{{#tabs }}
{{#tab name="Mist" }}
```mist
{{#include ../../snippets/introduction/seat-labels.mist}}
```
{{#endtab }}
{{#tab name="Emitted C#" }}
```csharp
{{#include ../../snippets/introduction/seat-labels.cs}}
```
{{#endtab }}
{{#endtabs }}

**Output**

```text
A7
A8
Expected a seat such as A7
Expected a seat such as A7
```

`ReadSeat` takes [`unknown`](../advanced/unknown-type.md). You can pass it a formatted label, a malformed string, or even an integer. Its [switch](../type-system/switch-expressions.md) checks the regex refinement and returns a [union](../type-system/type-unions.md) containing either a proven `Seat` or an error string. Both alternatives print directly. Each program starts at its marked [top-level statements](top-level-statements.md).
