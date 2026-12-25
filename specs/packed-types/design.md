# Packed Types Design

[The requirements](requirements.md) are built in four pieces, listed in [tasks.md](tasks.md). This document covers
the piece that is built: how an enum is stored, and which types are stampable. The pieces for packed structs and packed
enums add their own sections here.

## How an Enum Is Stored

A value of a Mist enum is one small number that says which member it is. In C# it is a `readonly struct` with one field.

```mist
public enum Direction : string { North = "N", default South = "S" }
```

```csharp
public readonly struct Direction : System.IEquatable<Direction>
{
    private byte numberλ { get; init; }

    public static readonly Direction North = new Direction { numberλ = 1 };
    public static readonly Direction South = new Direction { numberλ = 0 };

    private static readonly string NorthλHeld = "N";
    private static readonly string SouthλHeld = "S";

    public string Value => numberλ switch { 1 => NorthλHeld, _ => SouthλHeld };

    [JsonConstructor]
    public Direction(string value) => this = (Direction?)value ?? throw new JsonException("...");
    ...
}
```

- **The number is a position, not the member's value.** The `default` member is 0, the member after it is 1, and so on
  round to the member before it. Where none is marked, the first member is 0. So bits that are all 0 always read as a
  member, and as the default where there is one (Requirement 3.5). `EnumNumbers` decides this.
- **It is the smallest that numbers the members**: `byte` up to 256 members, `ushort` up to 65,536, otherwise `uint`.
- **What a member holds is kept once**, in a static field beside the member. `Value`, the cast from a value and the
  text all read it from there. A `string`, a class or a union underlying type therefore costs nothing in each value of the
  enum.
- **Two values are equal when their numbers are.** Two members with one constant value are an error (`MIST0167`). Where
  values are computed, two members can still turn out to hold equal values, and then those are compared as well.
- **Static values are set up in the order they were.** A member whose value is being made while another reads it follows
  the rules in [the enums design](../enums/design.md). Where a value can be read before it is made, its field holds a
  box that is empty until then, so that an unmade value is still told apart from a made one.

### Where C# asks for an object

Some operations in C# go by which object a value is, and a value stored in place is a new object each time it is held as
one. `EnumObjects` keeps the ones Mist can see working as they did:

- `==` and `!=` between two `Object` values call `MistEnums.Same`, which compares type and number.
- `Interlocked.Exchange` and `Interlocked.CompareExchange` refuse a struct when the program runs. A call whose location may
  hold an enum, is a type parameter, or is an `Object` goes to a helper instead. It exchanges the 1, 2, 4 or 8 bytes of
  the enum or optional enum as one number, and hands every other type to .NET. A `Mode?` in a struct may lie at an
  address the processor cannot exchange at once; there the helper takes a lock.
- `x is Mode.Paused`, where `x` is an `Object`, tests the type and then the member.

The helper reads the number through an interface, `MistEnum`. It is written, and the enums implement it, only in a program
that compares objects or calls one of the two methods.

### Measured sizes

In bytes, for one value, from `Unsafe.SizeOf<T>()` on a 64-bit machine. "Before" is the compiler at `42b763f57`, where a
value was a reference to an object.

| Type | Before | After |
|---|---|---|
| `enum Mode { Active, default Idle, Paused }` | 8 | 1 |
| `enum Plain { One, Two }`, with no `default` member | 8 | 1 |
| `enum Code { default Ok = 200, Missing = 404, Broken = 500 }` | 8 | 1 |
| `enum Colour : string` | 8 | 1 |
| `enum Mixed : int \| string` | 8 | 1 |
| `enum Corner : Pt`, where `Pt` is a class | 8 | 1 |
| `enum Large : int`, with 300 members | 8 | 2 |
| `Mode?` | 8 | 2 |
| `(Mode, Mode)` | 16 | 2 |
| `struct Two { Mode A; Mode B; }` | 16 | 2 |
| `struct Tagged { int N; Mode A; }` | 16 | 8 |
| making an array of 1,000 `Mode` | 8,112 | 1,112 |

The last row is the memory allocated by one `new Array<Mode, 1000>(...)`.

No Mist enum is stored as a reference. There is no exception.

## What Is Stampable

[The stampability design](../stampability/design.md) states the rule and how it is proven. `Stampability` answers for
an enum, a refinement and a newtype as Requirement 2.4 says. `DeclaredZero` answers the emitter's question, whether C#'s
zero is the default, the same way, so `new T[n]` needs no code for each element.

## Choices Made While Building

None of these is a ruling. Each is what fitted the requirements best where they are silent.

1. **All enums are stored one way**, those with no `default` member included. Their zero is the first member. That is not a
   default: no Mist construct makes such a value, and they stay refused where a stampable type is needed.
2. **The number is a position rather than the member's value.** The value would need 2 bytes for `Code`, and could not
   store a `string` enum at all.
3. **.NET code that answers `default(T)` now gives a member.** `new List<Mode>().FirstOrDefault()` gave a value of type
   `Mode` that was no member, printed as nothing and equalled none. It now gives `Idle`. That follows from Requirement
   3.5: all bits 0 read as the default. The same holds where the answer is put in a `Mode?`: `Mode? found =
   modes.FirstOrDefault();` was absent for an empty list and is now `Idle`. Ask for `List<Mode?>` to tell "none" apart.
4. **An `out` value of a .NET method keeps its absence.** `dictionary.TryGetValue(key, out found)` with a `Mode? found`
   leaves `found` absent when the key is missing. .NET writes zero bits there, which now read as `Idle`. So where a call
   that answers `false` leaves zero bits, the emitted code makes the variable absent. The variable is written after
   the call returns.
5. **An enum satisfies `where T : class` and `where T : struct`.** The first is so that programs written against it still
   compile. The C# word `class` is left out of a type parameter that some use fills with an enum.
6. **A type parameter that .NET declares `class` refuses an enum**, as in `WeakReference<Mode>`, whether named directly or
   reached through a Mist type parameter. C# has no way to put a value stored in place there. The error is `MIST0178` and
   gives the reason.
7. **A Mist attribute for classes may still be written on an enum.** Its emitted `AttributeUsage` gains `Struct` where some
   Mist enum carries it. A .NET attribute that .NET allows on classes alone, such as `ClassInterface`, is refused, as it
   is on a struct.
8. **A .NET `[Flags]` enum is not stampable yet.** It becomes so with packed enums (piece 4), when Mist treats one as a
   packed enum and its default is nothing on. Until then it has no default in Mist, and the message says so.
9. **A refinement whose default cannot be judged is refused**, with a message that says it is not known to hold the
   default. This happens where a predicate reads a property that runs code,
   or a field whose declaration gives it a value.
10. **An enum or a newtype is still not the domain of a dependent parameter.** A readonly struct that holds one is,
    because such a struct is stampable.
11. **An enum read by a serializer is the member that holds the value read.** It used to be a separate object that held the
    value, so `Deserialize<Mode>("{\"Value\":2}")` equalled `Mode.Paused` and printed `2`. It now prints `Paused`. The same
    goes for an enum .NET makes with `Activator.CreateInstance`.
12. **A value read that no member holds is a `JsonException`.** `{"Value":9}` used to make a `Mode` that was no member, and there
    is no number to store for one. The same goes for `{}` where no member holds the zero of the underlying type, and for
    `null` where a `Mode` is asked for and not a `Mode?`. A class that is read is a new object, equal to no member's own
    unless the class defines equality. So for an enum of a class, or of a union with one, the member is the one whose
    value alone has the same JSON text. Where the program gives two members equal values, as in
    `enum Dyn : int { default A = Program.N(1), B = Program.N(1) }`, the value does not say which was written. A member
    whose value alone would not read back as itself is then written with its name, `{"Value":1,"Member":"B"}`. All other
    JSON is unchanged.
13. **.NET treats an enum as it treats any struct.** What a .NET method does with one is .NET's affair, and no code is
    emitted to change it:
    - Each time an enum is held as an `Object` it is a new object, so `Object.ReferenceEquals(m, m)` is `False` and
      `Monitor.Exit(m)` throws after `Monitor.Enter(m)`. Lock on an object made for the purpose. `==`, `is` and `switch` in
      Mist compare the member, through `MistEnums.Same` and the patterns above, and need no identity.
    - `JsonIgnoreCondition.WhenWritingDefault` leaves out a property that holds the default member.
    - `JsonIgnoreCondition.WhenWritingNull` written on a property of a `Mode` is refused when the program runs.
    - `ReferenceHandler.Preserve` writes no `$id` for an enum.
14. **A call given a `Mode?` runs the overload Mist chose.** A `Mode?` does not convert to `int`, so of `Pick(int)` and
    `Pick(Object)` only the second takes one (method-overloading 3.2). While an enum was a class, C# chose again and ran
    `Pick(int)`: `Pick(m)` printed `int`, threw a `NullReferenceException` where `m` was absent, and did not compile where
    the result was used as what `Pick(Object)` returns. An optional struct has no such conversion in C# either, so
    `Pick(Object)` now runs in all three. In the same way `Console.WriteLine(m)` prints `Active` where it printed `1`, and
    of `P(Mode)` and `P(Object)` the second runs. "Prints the same" and method-overloading 3.2 cannot both hold here, and
    keeping the old result would mean writing a call that Mist did not choose.
