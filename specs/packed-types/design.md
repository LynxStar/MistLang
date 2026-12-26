# Packed Types Design

[The requirements](requirements.md) are built in four pieces, listed in [tasks.md](tasks.md). This document covers enum representation, stampability, packed structs and packed groups.
Packed enum values add the representation described in choices 35 and 36 below.

## How an Enum Is Stored

`NativeEnum` selects a C# enum when the backing type is integral and the members have distinct constant
numbers. It folds the bound values: arithmetic, characters, references to other members, and `default` of
an enum, which is the number of its declared default. The declaration
keeps the backing type, names and numbers. A name-only enum has a `byte` backing. A declared default
can be any member, and omitting the default has no effect on representation.

The following cases use a `readonly struct` with one field.

| Declaration | Why the struct is needed |
|---|---|
| A string, character, Boolean, fraction, class, struct, union or other nonintegral backing | C# CS1008 allows only `byte`, `sbyte`, `short`, `ushort`, `int`, `uint`, `long` and `ulong`. |
| A value C# has no constant for: a call such as `B = Program.Compute()`, a `static readonly` field, `"abc".Length`, a `switch` expression, or a cast through a newtype | C# CS0133 requires a constant. |
| Values defined through each other in a circle | C# CS0110 refuses a circular definition. |
| A member named `value__` | C# CS0076 reserves the name for the backing field. |
| Equal numbers that pass Mist's duplicate check | A C# enum stores only the number, losing which name was used. |

For the last case, this Mist program prints `A B True`. With the same declaration and body in C# it
prints `A A True`. A lookup by number cannot recover both names.

```mist
using Standard;
namespace Probe;
public enum Same : int { A = 1, B = 1 + 0 }
public class Program
{
    public static void Main()
    {
        Console.WriteLine($"{Same.A} {Same.B} {Same.A == Same.B}");
    }
}
```

Here is the struct layout for a string backing.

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

The helper recognizes native enums in the emitted assembly and compares boxed values by type and number.
Structs supply their position through `MistEnum` when a program needs the helper. Locations larger than
eight bytes, including a nullable 64-bit enum, use the same lock as unaligned locations.

### Measured sizes

In bytes, for one value, from `Unsafe.SizeOf<T>()` on a 64-bit machine. "Before" is the compiler at `42b763f57`, where a
value was a reference to an object.

| Type | Before | After |
|---|---|---|
| `enum Mode { Active, default Idle, Paused }` | 8 | 1 |
| `enum Plain { One, Two }`, with no `default` member | 8 | 1 |
| `enum Code { default Ok = 200, Missing = 404, Broken = 500 }` | 8 | 4 |
| `enum Colour : string` | 8 | 1 |
| `enum Mixed : int \| string` | 8 | 1 |
| `enum Corner : Pt`, where `Pt` is a class | 8 | 1 |
| `enum Large : int`, with 300 members | 8 | 4 |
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
zero is the default. For a native enum this means the declared default has number zero. In that case
`new T[n]` needs no fill. Otherwise `DefaultSynthesis` names the default member and `StorageStamping`
fills arrays and stack spans. This choice follows the type into generic slots, tuple elements and struct fields.

## Choices Made While Building

None of these is a ruling. Each is what fitted the requirements best where they are silent.

1. **A native enum follows C# at the .NET boundary.** Sorting, parsing, dictionary keys and JSON converters
   use the declared numbers and names. An enum with no default remains ineligible for stampable storage.
2. **Mist conversions follow the binding.** The emitter writes the numeric cast when the selected slot or
   operator needs one. A cast in the other direction checks membership with `Enum.IsDefined`.
3. **.NET supplies its own zero.** For `enum Late { First, default Second, Third }`, an empty list's
   `FirstOrDefault()` gives `First`, while Mist fills an array with `Second`. For `Code` above .NET gives
   the unnamed number 0. A present zero stays present in an optional.
4. **An `out` value of a .NET method keeps its absence.** `dictionary.TryGetValue(key, ref found)` with a `Mode? found`
   leaves `found` absent when the key is missing. .NET writes zero bits there. So where a call
   that answers `false` leaves zero bits, the emitted code makes the variable absent. The variable is written after
   the call returns.
5. **An enum satisfies `where T : class` and `where T : struct`.** The first is so that programs written against it still
   compile. The C# word `class` is left out of a type parameter that some use fills with an enum.
6. **A type parameter that .NET declares `class` refuses an enum**, as in `WeakReference<Mode>`, whether named directly or
   reached through a Mist type parameter. C# has no way to put a value stored in place there. The error is `MIST0178` and
   gives the reason.
7. **A Mist attribute for classes may still be written on an enum.** Its emitted `AttributeUsage` gains `Enum`,
   `Struct` or both according to the declarations that carry it. A .NET attribute that .NET allows on classes alone, such as `ClassInterface`, is refused, as it
   is on a struct.
8. **A .NET `[Flags]` enum is stampable.** Mist treats it as a packed enum and its default is nothing on.
   An unmarked .NET enum still has no declared default and remains ineligible for stamped storage.
9. **A refinement whose default cannot be judged is refused**, with a message that says it is not known to hold the
   default. This happens where a predicate reads a property that runs code,
   or a field whose declaration gives it a value.
10. **An enum or a newtype is still not the domain of a dependent parameter.** A readonly struct that holds one is,
    because such a struct is stampable.
11. **JSON uses the .NET representation.** A native enum writes a number by default. The earlier object
    form `{"Value":2}` no longer reads. An unnamed number such as 9 stays 9, as for a .NET enum.
12. **A struct reads the first member equal to the supplied value.** A deserialized class can be a
    new reference even when the data is the same. If equality fails for a composite value, the constructor
    tries the first member with the same serialized value. If no member matches it throws `JsonException`.
13. **Boxing creates a new object.**
    - Each time an enum is held as an `Object` it is a new object, so `Object.ReferenceEquals(m, m)` is `False` and
      `Monitor.Exit(m)` throws after `Monitor.Enter(m)`. Lock on an object made for the purpose. `==`, `is` and `switch` in
      Mist compare the member, through `MistEnums.Same` and the patterns above, and need no identity.
    - `JsonIgnoreCondition.WhenWritingDefault` leaves out a property that holds the all-zero value.
    - `JsonIgnoreCondition.WhenWritingNull` written on a property of a `Mode` is refused when the program runs.
    - `ReferenceHandler.Preserve` writes no `$id` for an enum.
14. **Overloads follow the binder.** With `Pick(int)` and `Pick(Object)`, Mist binds the object overload
    for both `Mode` and `Mode?`. Spelling the parameter type also keeps a struct's implicit conversion
    from selecting a different method. A lone `Pick(int)` still takes a non-optional numeric enum.
    `Console.WriteLine(Mode.Active)` prints `Active`, as the same C# enum does. Mist’s binder picks
    the object overload. Interpolation also prints `Active`.

15. **A native enum satisfies `where T : Enum`.** `Enum.GetNames<Mode>()` and `JsonStringEnumConverter<Mode>` compile and
    give what the same C# enum gives. `NativeEnum` alone knows which enums C# can hold, so the ambient provider hands its
    answer to each `EnumType` as `WhyNotAmbient`, and the constraint rule asks that. A struct enum is refused with the
    reason. While bodies bind, a member's value may not be known yet; the enum is then admitted, and analysis judges the
    same type argument again.
    - Of `F<T>(T) where T : Enum` and `F<T>(T) where T : struct`, a Mist enum takes the second, as it did when it met only
      that one. C# cannot declare such a pair. For a .NET enum the call stays ambiguous.
    - An overloaded method group that no overload can fill because of this bound gives the same `MIST0178`, at the group,
      also where it is an argument of an overloaded or inferred call. Inside a tuple argument the same explanation applies
      only when the other elements and arguments fit that candidate. An independent mismatch keeps the general overload
      diagnostic. A group that fails for another reason keeps `MIST0387`.
    - A refinement of an enum does not satisfy the constraint, for a Mist enum or a .NET one: `GetValues` would
      return values the refinement excludes.

16. **The internal enum encoding is separate from protocol numbers.** XOR with the default keeps
    zero-initialized buffers valid without changing the numbers exposed by explicit conversions.
17. **Packed codecs are typed.** Ordinary Mist structs carry codecs inside their own declaration, where private
    nested types are nameable. Imported structs use `UnsafeAccessor` field stubs, including private readonly fields.
    A .NET struct with an inaccessible nested storage type retains the reflection fallback described below.
18. **An operator uses the hash its type supplies.** Imported .NET components use their own `GetHashCode`.
    A Mist component that declares an equality operator and a `GetHashCode` uses that hash too. Without a
    declared hash, its contribution is zero: an operator can ignore fields, so a field hash need not agree.
19. **Equal-number enum members keep their identities.** Such an enum belongs to the ordinal row
    of Requirement 3.1, even when every value is a whole-number constant. The coordinator's reading
    for MIST-4414 preserves every written member, as ordinary enum storage does. Protocol conversions
    use those ordinal bits; XOR with the default still makes all-zero internal storage read its declared default.

20. **A narrower number can supply a wider protocol field.** The conversion into a packed struct accepts
    every whole number type. Its own bit pattern is zero-extended to the packed length, including a signed
    source's existing sign bit. Converting out still requires a number at least as wide as that length.
    A refinement of a number counts with the bits of the number it narrows, so `(S)n` reads all of `n`.
    Converting out to a refinement is accepted only when it holds every number of that length. Otherwise the
    program casts to the plain number and narrows it with a pattern, as `MIST0732` says at the cast.
21. **Generic layout includes enclosing parameters.** A nested packed type also specializes the generic
    declarations enclosing it. Numeric casts in generic bodies are judged at each reached callable or type
    closing; an open parameter is never measured as a zero-width field to decide a cast.
22. **The language layout is unbounded; contiguous C# storage is not.** Lengths and offsets remain arbitrary
    integers in the layout model. The emitter reports `MIST0733` at a length or region when its byte count
    exceeds `Int32.MaxValue`, before writing it. `StructLayoutAttribute.Size` is an `int`; C# rejects
    `Size = 3000000000` with CS0266, and dividing such a value between fields does not make a loadable CLR
    value type. A .NET 10 probe with two 1,500,000,000-byte fields throws `TypeLoadException` (0x80131522).
    This is a target representation refusal, not a limit imposed on the language's layout arithmetic.
    An inline byte array of 268,435,455 elements also throws `TypeLoadException` ("Size of field ... is too
    large"), although C# accepts it. An explicit-size byte buffer loads at that size and at 300,000,000
    bytes, so inline arrays are not used. Runtime bit offsets and composite sizes use 64-bit integers;
    scalar shifts remain bounded by each scalar's own width. The length still counts bytes.
    The CLR also refuses arrays of very large structs independently of their loadable value layout:
    `new Big[1]` for an explicit-size 300,000,002-byte C# struct throws `TypeLoadException` ("base value
    type is too large"). The same type can be held by reference in a byte buffer and its fields read
    and written. Mist retains that target limitation rather than substituting a different array layout, and
    the emitter reports it as choice 39 describes.

23. **Inherited storage follows its effective receiver.** The storage of an inherited field or automatic
    property is packed when any struct between its declaration and the receiver packs it. Validation uses the substituted type
    at the original entry, including inherited open parameters. An ordinary base keeps its own storage and
    behavior. Bodies inherited into a packed struct use the same component writeback and reference/mutation
    rules as directly declared bodies; a replaced body that is not emitted is not judged there.
24. **Automatic object equality reserves its emitted signature.** A static `Equals(object)` remains callable
    under a generated C# name beside the instance override. The existing overload naming table carries that
    name to calls, method groups, inherited declarations and specialized copies. A by-value `readonly`
    parameter has the same emitted signature.

25. **A component is a field, or a field reached through fields.** An automatic property stays a property: its
    storage is packed, and reading it gives a copy. So `x.I.A = 6` through a property `I` is `MIST0210` and
    `x.I.Bump()` changes a copy, as in a struct that is not packed. This holds for every accessor form, inside
    and outside the struct. Assigning the property itself runs its setter, also where the property belongs to a
    component, because the setter only stores the value. Inside an accessor, `field` names the storage, which is a
    component.
26. **One routine says whether an expression names packed storage.** `PackedComponents.Root` answers from the
    receiver, and the binder records the implicit one on a bare field or property name. `Written` adds the
    automatic property that an assignment may end in. A body inherited from an ordinary base is judged again for
    the packed struct that inherits it, and each use is reported once, however many structs inherit it.
27. **`System.Text.Json` writes the public fields of a packed struct.** They are C# properties, and the serializer
    writes properties. It leaves out the fields of a struct that is not packed, because those are C# fields. C#
    cannot let fields share bits, so a packed field cannot be a C# field.
28. **Exchange operators read and write components as fields.** `:=:`, `:=` and `=:` accept a component
    wherever they accept an ordinary field, including nested paths and inherited bodies. The emitter captures
    each containing location once, reads values, and writes only the component bits into the current region.
    The runtime helpers take references to containing locations and cached typed component slots, so C# can
    preserve selection across an await without retaining a component reference. Swap selects left then right
    before reading; replace evaluates its value before selecting the slot.
    Take fills the source with its declared default, including an enum's nonzero default member. Ordinary
    readonly, defaultability, same-location and property refusals still apply. No component reference is made.
    Inside a generic body the helper names the closing being written, not the open declaration.
29. **A ref struct can hold packed groups but cannot be packed itself.** Every packed type is stampable (Requirement
    2.3), and a ref struct never is: it cannot be a type argument, an optional or an array element. So `packed` on one
    is `MIST0732` at `packed`. A ref struct with a group cannot be boxed either, so the helpers get a reference to
    the first byte of the region, with the component's offset and shape. That reference is made and used inside
    one call and never outlives it.
30. **One routine finds the installed .NET runtime.** `InstalledRuntime` answers for the C# references and for the
    storage of .NET structs. A compiler published as a single file has no core library file beside it, so it reads
    the shared framework installed on the machine.

31. **Closed codecs do not copy ordinary generic declarations.** A packed field can hold `Holder<int>` while
    `Holder<T>` keeps its one generic C# declaration, ordinary layout, type name and recursive methods. Each
    reached closed layout adds named static codec methods inside that declaration. Their signatures name the
    closing they encode when that declaration can name the closing. Otherwise the codec is emitted at the
    packed use, which can name its private arguments, and reaches source fields through `UnsafeAccessor`.
    The declaration holds a codec only where C# lets an `internal` method there have the closing in its signature:
    `Q<Hid>` with a private `Hid` beside a public `Q` is less accessible than `Q`, so its codec stands at the use.
    An accessor holder is declared by `AccessorHolder`, as for every other field Mist reaches this way. It carries
    the C# type parameters of the declaration it reaches, enclosing ones first, with their constraints and with
    `TN` for a length parameter `N`. A declaration around it that is emitted once per closing has no generic form
    in C#, so the holder names that copy and carries only the parameters that are still generic. Such a copy holds
    the codecs of its own closing alone. The runtime counts the parameters of every type around a holder, so the
    holder of a codec inside a generic declaration stands outside that declaration. No body, enclosing generic declaration or ordinary use is specialized for a codec.
    Types that own packed storage still specialize, together with their generic enclosing declarations.
    A nested codec measures the type after substituting its enclosing closing. An open or invalid shape is
    never emitted as a zero-width codec; the backend refuses that internal state.
    Accessor signatures use declared storage types, including inherited substitutions, rather than measuring
    an open packed layout. Their C# spelling enters the reached declaration's pack widths and parameter context,
    independently of the caller's widths. Tuple and spread storage retain the same parameter positions as their fields.
32. **Imported generic field accessors use generic holders.** `UnsafeAccessor` matches the declaring type's
    generic parameter positions. A generic accessor method uses method parameters instead and throws
    `MissingFieldException`, as a direct C# probe does on .NET 10 and 11. A generic holder preserves the field signature.

33. **Component equality uses an operator the component's own type declares.** The overload selection of a
    written `==` chooses among those, with the closing, wider operands and optional operands. A component that only
    inherits an operator is compared and hashed field by field (Requirement 8.1), its base's fields included: the
    base's operator would ignore the fields the component adds. So the operator and the hash of choice 18 always
    come from one type, and equal values stay one key (Requirement 8.4). The codec casts
    operands to the selected parameter types and uses the backend's operator-method route where required.
    Hashing follows choice 18. This selection applies to ordinary components. A packed struct's generated
    same-type operator compares its own fields, including inherited fields, without converting the whole
    value to a base. It also takes precedence over declared wider or optional overloads: those remain callable
    for operands matching their signatures. A declared exact same-type operator takes precedence over the
    generated operator. This rule follows Requirements 8.1 and 8.3. Where the operator selected for a
    component does not return Boolean, as `SqlInt32`'s does not, Stage 5 refuses `==` and `!=` on the packed
    struct at the comparison with `MIST0732`. That holds at any depth the generated comparison reaches, and for
    what the program closes a type parameter with. A struct inside whose own `==` returns Boolean is not
    looked into. The declaration stays valid, so a program that only reads and writes such a component compiles.
    Operators taking `Object` retain C#'s boxing cost; direct typed field equality does not add boxing.

34. **Pack projections select aggregate storage.** A projection uses its recorded aggregate field and
    element index: `C.Shape2` selects `C.Shape.Item2`, whether a field or a property declares the pack,
    including when that element contains another projection or a deeper field. Every write and exchange
    resolves this path before selecting its accessor or slot. A path absent from the measured shape is an
    internal compiler failure rather than a request for an undeclared slot.

35. **Packed enum constants have an unbounded domain.** Their declaration evaluator uses `BigInteger`
    rather than the fixed-width arithmetic of an executable integer expression. References reach earlier
    members only. A complement is evaluated against the final owned mask, after later plain flags are
    allocated, and does not advance the allocation cursor. A number does, also where a complement masks it:
    in `A, B = 2 & ~A, C` the value of `B` is 2 and `C` is 4. The owned mask is the largest set of flags in
    which each one is on in a member whose own numbers name it, so `~4` alone does not declare the flag 4.
    Allocation and ownership are reconciled before the width, skips and member values are fixed. With
    `A, B = 1 << (2 & ~A), C, D = 2`, they settle at 1, 4, 8 and 2: the later `D` makes the shift count 2,
    and the following implicit `C` must stand above `B`.
36. **Wide packed enum values contain bytes.** A packed enum that C# can represent uses a native `[Flags]`
    enum and its integral backing. Wider declarations use a value struct with contiguous byte storage;
    its bitwise operations and equality work on those bytes without allocating a backing object.
    Static member initialization and text formatting may allocate. A loop snapshots the value before
    selecting the single-bit members in bit order. Byte codecs carry the same value into packed regions.

37. **Flag patterns describe sets of bits, not intervals of member positions.** Reachability and
    completeness use a reduced ordered decision diagram, with shared nodes for equal branches.
    A bare member constrains its on bits; zero and `== member` constrain every bit. This permits
    complements and conjunctions without enumerating combinations. Numeric refinement learning
    deliberately declines containment patterns. Imported flags retain every backing bit and require
    a fallback for completeness, including inside an optional.

38. **Packed enum number conversion validates the protocol bits.** A declared backing type retains
    ordinary enum widening. A length alone requires explicit casts and an integral type at least as
    wide. Conversion back returns an optional, rejects bits outside the owned and skipped masks,
    and clears skipped bits. Signed backing values use their backing-width two's-complement bits.
    The same masks apply when a packed struct decodes a component.
39. **The wide enum tables obey the CLR's array element limit.** A .NET 10 Reflection.Emit probe
    permits arrays of explicit-size structs at 65,535 bytes and throws `TypeLoadException` at
    65,536 bytes ("base value type is too large"). Wide enum text tables hold values in arrays,
    so the emitter refuses larger declarations with `MIST0733` at the member or length. `StorageLimits` holds
    every such number, and no earlier stage knows one: Stage 5 refuses only a skip or a shift past
    134,217,728 flags, the most the compiler itself counts, since each member's value is a number that long.
    The same check refuses the other places .NET 10 stops with `TypeLoadException`: an array of a value above
    65,535 bytes, a `new` of a .NET collection that keeps its values in an array (`List`, `Queue`, `Stack`,
    `HashSet`, `Dictionary`, `SortedList`), and a class whose fields pass 134,217,720 bytes. It follows type parameters to what the program closes them with. A size is a
    lower bound without C#'s padding, so a value within a few bytes of a limit can still fail when the program
    runs. The language's size arithmetic stays unbounded. Constants list the positions of their on bits,
    avoiding a full byte initializer for every single flag.
40. **Representable enums expose the native enum base members.** Ambient lookup supplies `System.Enum`
    as a base only when the backend can emit that enum natively. Imported enums retain their native
    base. Methods such as `HasFlag` therefore bind and convert their arguments through the same
    native base relationship as C#.

41. **An explicit enum length is also its ordinary byte size.** C# enum storage has only the
    primitive backing sizes. A length such as three bytes therefore uses the byte struct even
    when its flags fit in a machine word. It cannot widen silently to a four-byte native enum.
42. **Legacy flag forms survive binding only for migration diagnostics.** Their bound nodes retain
    the receiver, flags and expected type so Stage 5 can show the replacement at the written form,
    including attributes and contextual overload positions. They never reach successful emission.
    Genuine arrays keep their existing meaning and overload preference.

43. **Attribute arguments require a native enum representation.** Members joined by `|` are C#
    constants for every representable packed enum. Wider sets, explicit nonprimitive byte lengths
    and a member named `value__` require a struct. C# rejects an attribute parameter of a struct
    type with CS0181 at its use; Stage 5 reports `MIST0732` at the packed argument instead.
44. **Flag comparisons select a union entry before testing its bits.** The comparison itself
    remains a value test and establishes no binding or equality fact. Optional and unrelated
    entries fail the enum type test; combinations keep the ordinary short-circuit rules.
    Taking a flags value without a designated zero member fills it with the empty set.

45. **A packed-enum newtype is a nominal flag clone.** Its own members retain the source's bits,
    default, backing and reserved length. It uses the same native-enum or byte-value representation
    as its source. A lossless copy reaches the source implicitly; a cast back copies the source
    value directly, without an optional lookup. Numeric casts still follow Requirement 11.
    Native enum copies use C# enum casts; byte-valued copies use `Unsafe.BitCast` between equal
    layouts. Cloning occurs before signatures bind, just as class and struct newtypes do.
    A generic newtype retains its parameters and uses the byte struct: C# cannot declare a generic enum.
46. **A member's value cannot decide what its own `~` means.** In `A, B = 2 ^ ~A`, the flag 2 is on in `B`
    only while the enum does not have it. No value satisfies that, so `MIST0732` at the member says to write
    the flag as a number. The same holds for `A, B = ~0 << 1`, whose value would add a flag no number names.
    A complemented shift count can also contradict the allocation of following implicit flags. In
    `A, B = 1 << (2 & ~A), C`, owning flag 2 moves `C` above it and removes its only owner; not owning it
    puts `C` back at 2. A repeated allocation state is `MIST0732` at the changing member and asks for
    explicit numeric values for the dependent members.
47. **Nothing in a packed enum member's value is a cast.** The parser reads `(R | W) ^ X` as a cast of `^X`
    to `R | W`. In a member's value the parentheses always hold a value, even when a type has the same name,
    and the operators around it keep their usual order: `(R | W) ^ R | X` is `((R | W) ^ R) | X`.
48. **An enum without `packed` answers flag operators with the packed enum hint.** A member still cannot take
    its value from another member by its bare name. Under `&`, `|`, `^`, `~`, `<<` or `>>` the name has its enum's
    type, so `Q = X | Y` gets the same `MIST0200` as `Q = E.X | E.Y`: "Use a packed enum for flags".
49. **A default is registered only for a closing the program has.** `DefaultClosings` pairs the closings of
    separate declarations when a type names parameters of both, and C# can name every such pair of an ordinary
    generic. A type emitted once per closing has only the copies `UnionSpecialization` planned, so
    `JointClosings` drops a pair that has no copy, wherever it would be named: in the shared registry and in a
    registration a body makes. A generic nested in a copied type is itself generic, so the plan does not list its
    closings. It is kept when some use in the program closes it together with that copy. Where a limit cuts the
    list of uses short, the list proves nothing and the closing is kept. A range and its base are one type in C#
    but close separate copies, so `CopiedArguments` tells them apart wherever an argument reaches a copied type.
    A stampable range has no `default` of its own. In bare storage it starts from its base's zero, and the struct
    around it keeps the defaults its other fields declare. A closing over a private enum is registered by the body
    that can name it, as one over a private struct is.
50. **An exchange or a reference names a pack's element in the tuple that stores it.** `Item1` is a C# property
    and has no reference, so `a.Item1 :=: b` refers to `a.Item.Item1`. `StoredField` answers for every place
    that spells a field, so an element in a static holder, an inherited body or an accessor to private storage
    is found by its pack. An element and the same position of the pack are one location: `a.Item1 := a.Item.Item1`
    is `MIST0519`, as `a.X := a.X` is. An element of a pack declared as a property is a property, and an exchange
    of it is `MIST0516`. Inside a type or a method whose pack is still open, `this.Item1` has the type of the
    pack's first element, `Ts[0]`, so it can be exchanged, bound to a `var`, passed and called like a value of a
    type parameter. A bare `Item1` that finds no name in scope uses the same projection on `this` where an
    instance is available. A closing whose pack is too short to hold the element is refused with `MIST0409` when it is
    emitted, because the closings that do hold it are valid programs. For `where Ts : default`, a take
    leaves the default of the selected element. A generic copy stores one default factory per element, in pack order.
    A copy specialized to concrete types already knows each default and needs no factory for the pack.
    Where more types follow a pack of unknown length, as in `Bag<Ts..., bool>`, no type is right for `Item1` in every
    closing: it is the pack's first element, or `bool` when the pack is empty. `Item1` keeps the spread `Ts...` as
    its type there, and reads and assignments carry the value between it and the first element of the same pack.
    An exchange has to name the location, so `:=:`, `=:` and `:=` refuse `Item1` and every element after the pack with
    `MIST0516`, as an operand and on the path to one. The value that `=:` stores can read `a.Item1`. A projection
    such as `a.Item2` always names the second slot. If the declared `bool` lands elsewhere, storing that projection
    as the `bool` is `MIST0516` in that closing. Storing it as an `object` is not, because an `object` takes any
    element. A read of it inside a larger value, such as `$"{a.Item2}"`, is a read like any other.
    Through the tuple, `a.Item.Item2` names the declared `bool`. Its position follows the expanded pack, even
    when that pack is empty. Reads, writes and packed exchange slots all count the expanded prefix.
    Only a position naming the spread itself can be missing. `a.Item.Item1 :=: b.Item.Item1` swaps two references without writing their type and is
    admitted in ordinary storage. In packed storage, and for `=:` and `:=`, it is `MIST0516` too.
    C# refuses a spread in a `readonly` struct member that stores into `this`, so a method or an accessor that does
    it is not inferred `readonly`. No other spread changes what is inferred: a constructor that spreads into a pack,
    its own or inherited, directly or through a method of its class, stays usable in a default and in a pure scope.
51. **A pack is stampable when it is constrained `stampable`.** Its constraint holds for every element, so the
    tuple `(Ts...)` is as stampable as a stored `T` with the constraint. Until its length is known the tuple has
    no size, and its shape is open like that of a type parameter: the size, the byte length and an overflow are
    judged for each closing (Requirements 3.4 and 4.7). A packed pack is one component, the tuple, so its elements
    lie next to each other with no unused bits, and an element is written by writing the tuple back.
    An ordinary type that stores a pack has a default when every element of its closing has one. C# writes one copy
    of the type for each length, and each copy's default takes one `Func<T>` for each element, as a type that
    stores `Ts[0]` takes one for that element. So `new Bag<Mode, int>()`, a field of it and every element of an
    array of it start alike.
52. **Packed storage starts with the values its fields' types declare.** With `struct Pd { int N = 3; }`, a packed
    field of type `Pd`, `(Pd, int)`, or `T` closed with `Pd` starts with `N` at 3, in `new()`, in `default` and in every
    element of an array. All other bits start at 0, which every enum and range reads as its default
    (Requirement 3.5). `DeclaredStart` looks for such a value in everything the field holds. Without one the field
    needs no default of its own, so a packed struct over an enum with no `default` member can be made with `new()`.
    An ordinary struct that declares a constructor has no default either. In `new S[2]`, in a `stackalloc` and in a
    static that nothing assigns, each of its fields starts at the default the field's type declares, so an enum field
    never starts at a member the program did not choose. An initializer such as `int N = 3` belongs to the
    constructor, so it does not apply there.

## Packed Struct and Group Layout

The frontend records each `PackedRegion` and its ordered entries. Lengths and skips are `BigInteger`
values; a region is not limited to a machine word. Stage 5 derives `PackedShape` and `PackedLayout`
from the resolved types. An entry's offset starts at the preceding entry's end. Inherited entries
come first. A declared byte length determines the region's reserved storage, while an omitted
length rounds the entries up to whole bytes, with a minimum of one byte.

The backend emits a byte-aligned buffer per region, with `StructLayout.Size` reserving its bytes and
`Pack = 1` preserving array stride. Instance fields and stored properties
become accessors into that buffer. Generic declarations with packed storage use the backend's
existing specialization mechanism, so each closed type has its own buffer sizes and accessors.
Ordinary structs retain their normal representation outside packed storage. Inside a component,
their fields are described recursively, including tuples, newtypes and imported struct fields.

Scalar accessors emit constant byte offsets, shifts and masks directly. A store masks only the bits
assigned to that component. A 64-bit value crossing a byte boundary touches nine bytes; the width of a
region does not affect the operation. The embedded `PackedBits` helper provides the same operation for a
runtime bit offset, in byte-sized chunks with a scalar accumulator of at most 64 bits. Offsets remain
64-bit values and independent chunks can cover a value of any length. Neither helper allocates.

`PackedCodecEmitter` emits typed read, write, equality and hash methods for composite values. A read
starts with CLR-zero storage and fills its fields, bypassing constructors, initializers and accessor
bodies. A write visits the corresponding fields. Ordinary Mist structs carry those methods inside their
own declaration, so private nested types need no exposed C# signature. An ordinary generic struct keeps its generic declaration. A closed codec lives there when its signature is
nameable there, and otherwise at the packed use. Private fields use typed field accessors when a codec lives
outside their declaration, without changing ordinary generic bodies or the accessibility of source types. Imported private fields use
`UnsafeAccessorKind.Field`; a constructed imported struct's accessor lives in a generic static class,
so its field signature uses type parameters rather than method parameters. `DateTime`, `Guid` and
`KeyValuePair<byte, int>` use this route without runtime reflection.

The fallback is selected only when an imported component contains a field type C# cannot name. It is
emitted only for programs using such a component. The recorded exception is `Interop.Hidden` in the
interoperability probe: its private nested `Interop.Hidden.Part` contains `int X`. Naming that type
in a field accessor produces C# CS0122, even though its enclosing public struct is stampable. That whole
component retains the V2 reflection codec, including its allocations and bit representation. The rule
also covers other imported structs with the same accessibility constraint; ordinary Mist private types
use their own typed codecs. `DateTime`, `Guid` and constructed `KeyValuePair` do not take the fallback.

Floating-point values retain their IEEE bits. `decimal` reads its three coefficient words and sign/scale,
and writes the four words from the span overload of `decimal.GetBits`, using stack storage. Integral
ranges use the smallest unsigned or two's-complement domain that contains their bounds. Enums use their
constant numbers when available and distinct, and positions otherwise. Typed switches encode and decode
members; an ordinal enum's stored identity is read with `Unsafe.As`, without invoking its equality operator.
The internal encoding XORs the default's bits, so zero-filled storage reads the declared default.
Numeric protocol conversions undo this encoding, check each field's domain and predicate directly, and
use an eight-byte stack buffer when reading a protocol number.

Nested field paths have generated accessors into the same region, including scalar paths below a private
type. Every intermediate component nameable from the packed owner also has a slot; a private signature keeps
that slot private. An internal generic bridge returns that same cached reference with the caller's component
type, so the enclosing type and copied inherited bodies can use the slot without exposing a private type
in an internal signature. The bridge casts a reference and neither boxes a value nor allocates. An unnameable intermediate is skipped while its nameable descendants remain reachable.
Tuple element aliases select their positional storage names for both accessors and exchange slots. Tuple
newtypes count and encode their synthesized fields even though those fields have no source declaration node. Native C# assignments and compound assignments preserve evaluation order, including awaited right
operands. Operations that need to retain the containing location use `PackedAccess` with static cached
reader/writer delegates. A slot is allocated once per closed type, never per operation. Exchanges read
both values before writing and preserve any neighbouring changes at each store. Ref structs pass the
region's first byte rather than becoming generic type arguments. No individual component reference escapes.
Automatic equality also supplies typed `Equals` and `IEquatable<T>` entry points, avoiding boxing in
.NET equality comparers. Written object equality and existing `IEquatable<T>` conformances keep their
implementations; an explicitly boxed argument still follows ordinary .NET boxing rules.
A compound update selects its receiver once, reads the component and computes the new value in the enclosing
body; no lambda captures `this`, a reference or an `await`.

A path stops at a property: its result is an ordinary
value, and a class returned there retains its own writable locations. Storage metadata also supplies the
fields of intrinsic Standard structs such as `Index` and `Range`, rather than their projected properties.

Numeric casts require an explicit length of at most eight bytes and an exact fill. Conversion
from a number checks each field's domain and the bits above the region. Skipped bits are ignored
on input and cleared on output. A declared conversion takes precedence when its parameter accepts the
operand; an unrelated overload does not prevent the built-in numeric route. A refined packed target still
owes its predicate at compile time, as an ordinary refined target does. Newtype copies reach packed
fields and automatic-property storage through their generated getters and setters, including inherited
storage, rather than asking for C# fields that do not exist. Equality visits fields, uses a nested struct's declared equality
operator where present, and ignores skipped bits and padding. Floating-point equality uses `==`,
so a NaN remains unequal to itself. The generated object equality override is retained beside unrelated
`Equals` overloads and omitted when that signature is already among the emitted methods, inherited ones included.
