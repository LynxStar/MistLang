# Packed Types

## Introduction

`packed` stores small values together. A `bool` needs one bit, a range from 0 to 7 needs three, and an enum
of three members needs two. Stored as ordinary fields they take 1, 4 and 8 bytes today.

```mist
public type Level = int >= 0 and < 8;
public enum Mode { default Idle, Active, Paused }

public packed struct DeviceState
{
    public bool Enabled;
    public Mode State;
    public Level Priority;
}
```

A `DeviceState` needs 6 bits and takes one byte. Its fields are read and assigned like any others.

On an enum, `packed` makes a set of flags. Each plain member is one bit, and a value may have several on:

```mist
public packed enum Permission
{
    default None,
    Read,
    Write,
    Execute,
    Delete,

    All             = Read | Write | Execute | Delete,
    AllExceptDelete = All & ~Delete,
}

Permission mine = Permission.Read | Permission.Write;

if(mine is Permission.Read and not Permission.Delete)
{
    Open();
}
```

.NET's `[Flags]` enums are used as packed enums. That replaces the bracket form of
[flags-enums](../flags-enums/requirements.md).

> **Status: built at the owner's word of 2026-12-24, and on `main` since 2026-12-25.** An earlier
> version of a different design is on `capacity/packed-structs` and does not match this document.

### What the owner has ruled (2026-12-24)

- Packing is written on the type, `packed struct`, and can also be a group inside a struct.
- The length is optional. "packed(x) does 2 things": it is a compile-time error to put in more than fits, and
  it "adds reserve bytes as needed to make it fill empty space". It is counted in bytes.
- "No widths" on fields. A field's bits come from its type.
- Only structs can pack, not classes. What goes inside must be stampable. "Not all stampable is packed, but
  all packed are" stampable. An open type is allowed in one place, `where T : stampable`.
- Enums and ranges become stampable "when there is a good default", and so does a newtype of a stampable type.
- "stampable packs recursively when possible in a packed region but stays unpacked outside of it."
- "A packed type can be passed by ref but not the individual packed components."
- Two tasks may write neighbouring packed fields, and one write can be lost.
- Converting to and from a number is included, to match a protocol or to leave room in an enum.
- No second new word. Skipped bits are written `_ : 1;`.
- Every packed struct has `==` and `!=`.
- "packed can be used on an enum is the solution" for flags, tested with `is`. .NET flags "are
  projected/exposed to mist as though they were packed enums", and the bracket form is removed.
- A packed enum may have a backing type, `packed enum Permission : ushort`, and "the number conversion routines
  with ushort are now supported."
- "packed(x) could still be useful but only for things that aren't likely to have an existing backing type."
- "packed enum should be allowed to get arbitrarily large. packed(8096) should be allowed."
- A pattern may say `== m` for an exact match.
- An `_` arm that can never be hit is allowed, "because it's precoding in the catch all if something" expands in the
  future.

### Details this draft fills in

None of these is a ruling. Build them as written; the owner can still change each.

1. A packed struct converts to and from a number only when its length is written and its fields and skipped
   bits fill it exactly (Requirement 7). A field that grows or shrinks is then an error, and no field needs a
   width.
2. `x is None` is true when nothing is on (Requirement 9.2).
3. `~` on a Mist packed enum flips only the bits its members own (Requirement 10.3).
4. A number with a bit that no member owns is not a value of a Mist packed enum (Requirement 11.4).
5. A `switch` that has an arm for each flag and one for nothing on needs no `_` (Requirement 9.6).
6. A packed enum with neither a backing type nor a length does not convert to a number at all (Requirement 11.6).
   On an enum, a length of 1, 2, 4 or 8 bytes is an error that names the backing type to use (Requirement 11.5).

## Glossary

- **Packed_Struct**: a struct declared with `packed`.
- **Packed_Group**: `packed { ... }` or `packed(N) { ... }` inside an ordinary struct.
- **Packed_Region**: the storage of a Packed_Struct or a Packed_Group.
- **Component**: a field stored in a Packed_Region, or any field reached through one, as `Where` and `Where.X`
  in `marker.Where.X`.
- **Length**: the N of `packed(N)`, in bytes.
- **Needed_Bits**: how many bits a type's values need (Requirement 3).
- **Skip**: an entry `_ : N;`, which takes N bits and names nothing.
- **Packed_Enum**: an enum declared with `packed`.
- **Backing_Type**: the whole number type written after a Packed_Enum's name, as `ushort` in
  `packed enum Permission : ushort`.
- **Flag**: one bit of a Packed_Enum or a .NET flags enum. A flag is **on** in a value or it is not.
- **Flags_Type**: a Packed_Enum or a .NET enum marked `[Flags]`.
- **Compiler**: the Mist compiler, from source text to emitted code.

## Requirements

### Requirement 1: Declaring Packed Storage

**User Story:** As a Mist developer, I want to say that a struct's fields share storage, so that many small
values take little memory.

```mist
public packed(2) struct Header { ... }

public struct Device
{
    packed
    {
        public bool Enabled;
        public Mode State;
    }

    public string Name = "";
}
```

#### Acceptance Criteria

1. THE Compiler SHALL accept `packed` and `packed(N)` before `struct` in a struct declaration, after its
   other modifiers. Every instance field of the struct, and the storage behind every automatic property,
   SHALL be in its Packed_Region.
2. THE Compiler SHALL accept `packed { ... }` and `packed(N) { ... }` as members of a struct that is not
   packed. A struct MAY hold several groups and ordinary members beside them. A group holds fields and Skips.
3. N SHALL be a whole number literal of at least 1. IF it is anything else, THEN THE Compiler SHALL report an
   error at it that says the length is counted in bytes. The language SHALL set no upper limit on N, for a
   struct, a group or an enum.
4. IF `packed` is written on a class or an abstract type, or a Packed_Group is written in one, THEN THE
   Compiler SHALL report an error at `packed` that says only a struct or an enum can be packed.
5. `packed` SHALL stay an ordinary name everywhere else. A program that uses it as the name of a type, member,
   parameter or local SHALL compile as it does today.
6. A Packed_Struct SHALL be a struct in every other way: methods, computed properties, constructors, static
   members, operators, inheritance and generics follow their own specs.
7. WHERE a struct inherits from another, the base's entries SHALL come first, its Skips included. A base's Length
   SHALL NOT be inherited. A Packed_Struct SHALL pack the fields it inherits with its own. An ordinary struct that
   inherits a Packed_Struct SHALL keep that part packed and its own fields ordinary.

### Requirement 2: What Can Be Packed

**User Story:** As a Mist developer, I want to be told which field cannot be packed and why, so that I can
move it out.

```mist
public packed struct Tagged<T> where T : stampable
{
    public bool Ready;
    public T Value;
}
```

#### Acceptance Criteria

1. Every field in a Packed_Region SHALL have a stampable type. IF one does not, THEN THE Compiler SHALL report
   an error at the field that names its type and the reason. A struct declared with an ownership word, or one that
   holds such a struct, SHALL be refused here even though it is stampable: reading a Component copies it.
2. A field's type MAY name a type parameter that is declared `where T : stampable`. IF it names any other open
   parameter, a type or a value, THEN THE Compiler SHALL report an error at the field. A range up to an open
   `N` is refused by this rule.
3. Every Packed_Struct and every Packed_Enum SHALL be stampable without the word. A `stampable` constraint
   SHALL accept them.
4. [stampability](../stampability/requirements.md) SHALL change in three ways, inside packed storage and
   outside it:
   - an enum with a `default` member SHALL be stampable;
   - a refinement SHALL be stampable when the type it narrows is, and that type's default is one of its values;
   - a newtype SHALL be stampable when its source is.

   An enum with no `default` member and a range without 0 SHALL stay refused. So SHALL a .NET enum that is not
   marked `[Flags]`, such as `DayOfWeek`, because .NET marks no default.
5. WHERE 4 makes a type stampable, `new T[n]` SHALL be accepted for it, and every element SHALL hold its
   default.

### Requirement 3: How Many Bits a Type Needs

**User Story:** As a Mist developer, I want the compiler to work out each field's size, so that I never write
one.

#### Acceptance Criteria

1. THE Needed_Bits of a type SHALL be:

   | Type | Needed_Bits |
   |---|---|
   | `bool` | 1 |
   | a whole number type, `char`, `float`, `double`, `decimal` | all of its bits: 8 for `byte`, 32 for `int` |
   | a refinement of a whole number type whose lowest and highest values are known | the fewest that hold both |
   | any other refinement | those of the type it narrows |
   | an enum whose members are all whole number constants, no two the same | the fewest that hold its lowest and highest member |
   | any other enum | the fewest that number its members in order, from 0 |
   | a Packed_Enum | all the bits of its Backing_Type, or 8 for each byte of its Length; with neither, one for each bit up to its highest flag |
   | a Packed_Struct or a Packed_Group | the sum of its entries, Skips included, or 8 for each byte of its Length |
   | any other struct, or a tuple | the sum of its fields and its Packed_Groups |
   | an alias or a newtype | those of its source, without fields that the newtype's clauses leave out |

   A newtype of a Packed_Struct or a Packed_Enum is one itself. A refinement or an enum with a value below 0 SHALL
   be counted in two's complement.
2. A .NET struct SHALL be counted by its fields, as a Mist struct is. IF one holds a pointer or a number whose size
   depends on the machine, such as `IntPtr`, THEN THE Compiler SHALL report an error at the field that uses it.
3. An ordinary struct SHALL be packed when it is a field in a Packed_Region, and its own fields with it, at
   every depth. Everywhere else it SHALL keep its ordinary layout.
4. THE Needed_Bits of a type parameter SHALL be those of the type it is closed with. Two closings MAY
   therefore have different sizes.
5. How a value is kept in its bits SHALL be visible only through Requirement 7. Bits that are all 0, as .NET leaves
   in an array it makes, SHALL read as a value of every field: for an enum with no member 0, its default.

### Requirement 4: Layout

**User Story:** As a Mist developer, I want to know where each field is, so that I can match a format somebody
else defined.

```mist
public type Version = int >= 0 and < 16;
public enum Kind { default Data, Ack, Nack, Ping, Pong }

public packed(2) struct Header
{
    public Version Version;
    _ : 1;
    public Kind Kind;
    public byte Length;
}
```

`Version` is bits 0 to 3, bit 4 is skipped, `Kind` is bits 5 to 7 and `Length` is bits 8 to 15.

#### Acceptance Criteria

1. Entries SHALL take the bits of the region in the order written. The first entry SHALL start at the lowest
   bit. This order is part of the language and SHALL be the same on every machine and in every backend.
2. `_ : N;` SHALL take N bits, where N is a whole number literal of at least 1. It MAY be written any number
   of times. It is an entry of a Packed_Region and nothing else; elsewhere it stays the error it is today.
3. A field SHALL NOT write a width. IF one does, THEN THE Compiler SHALL report an error at the width that
   says the type decides the bits, and that `_ : N;` leaves room.
4. A region with no Length SHALL take the fewest whole bytes that hold its entries, and at least one.
5. A region with a Length SHALL take exactly that many bytes. The bits after its last entry SHALL be padding.
6. IF the entries need more bits than the Length has, THEN THE Compiler SHALL report an error at the first
   entry that does not fit, giving the bits needed and the bits there are.
7. WHERE the entries depend on a type parameter, criterion 6 SHALL be judged for each closing. The error SHALL be
   reported at the type argument that does not fit, where the program writes it, and SHALL name the packed type.
8. An array of a Packed_Struct SHALL take its size for each element, with nothing between elements.

### Requirement 5: Using a Component

**User Story:** As a Mist developer, I want a packed field to read and write like any field, so that I have
nothing to learn where it is used.

```mist
marker.Visible = true;
marker.Where.X = 3;
```

#### Acceptance Criteria

1. A Component SHALL be read, assigned, assigned with a compound operator, set in an object initializer or a
   constructor, and matched in a property pattern wherever an ordinary field could be. This SHALL hold at
   every depth.
2. Assigning a Component SHALL leave every other field of the region as it was.
3. Reading a Component whose type is a struct SHALL give a copy in its ordinary layout.
4. An assignment SHALL be judged against the field's type exactly as it is for an ordinary field.
5. WHERE two tasks write different Components of one region at the same time, one write MAY be lost. The book
   SHALL say so. THE Compiler SHALL report nothing.

### Requirement 6: References

**User Story:** As a Mist developer, I want one rule for `ref`, so that I need not know which fields share a
byte.

```mist
Refresh(ref header);
Refresh(ref header.Length);
marker.Where.Shift(3);
```

The first line is accepted. The other two are refused.

#### Acceptance Criteria

1. A whole Packed_Struct SHALL be passed by `ref` and `out`, and held in a `ref` local, wherever an ordinary
   struct can.
2. A Component SHALL NOT be: not as a `ref` or `out` argument, a `ref` local or a `ref` result. THE Compiler
   SHALL report an error at the expression that says the field is packed. This SHALL hold even for a field
   that has whole bytes to itself.
3. A call on a Component SHALL be refused exactly where the same call on a `readonly` variable of its type is
   refused, because the method would change a copy. A method that changes nothing is accepted. Assigning a computed
   property of a Component is such a call.
4. A Component SHALL be passed to a `readonly ref` parameter exactly as the value of a property is.

### Requirement 7: Converting a Packed Struct to and from a Number

**User Story:** As a Mist developer, I want to turn a header into the number a protocol sends, so that the
struct can stand for the format.

```mist
ushort word = 10851;
Header? read = (Header)word;

if(read is Header h)
{
    h.Length = 200;
    ushort back = (ushort)h;
}
```

`h` starts as version 3, kind `Ping` and length 42. `back` is 51299.

#### Acceptance Criteria

1. A Packed_Struct SHALL convert to and from a number WHEN its Length is written, is at most 8, and its fields
   and Skips fill it exactly. IF a program writes the cast for a Packed_Struct that does not qualify, THEN THE
   Compiler SHALL report an error at the cast that says which part is missing. For unfilled bits it SHALL give
   the count and the entry that fills them, such as `_ : 5;`. A generic struct SHALL be judged for each closing.
2. `(T)value` SHALL be accepted for every whole number type `T` with at least as many bits as the Length, and
   SHALL give the number with those bits. Skipped bits SHALL be 0. WHERE `T` is signed and has exactly that
   many bits, the highest bit SHALL be its sign.
3. `(S)number` SHALL have the type `S?`. It SHALL be absent when a field's bits are not a value of that
   field's type, and when the number has a bit on above the Length. Skipped bits SHALL be read as 0.
4. For every value `x` of such a struct, converting to a number and back SHALL give a value equal to `x`, except
   where a field is a floating-point NaN, which equals nothing.
5. Neither conversion SHALL be implicit.
6. A Packed_Group SHALL NOT convert, and neither SHALL a struct that holds one.
7. WHERE the struct declares a cast for the same two types, that one SHALL be used.

Criterion 1 stops a change of size from going unnoticed. When an enum or a range in `Header` grows or shrinks by a
bit, the struct no longer fills two bytes, and the compiler stops. It does not see a change that keeps the size, such
as two fields of one size changing places, or a member inserted in the middle of an enum that writes no numbers.

### Requirement 8: Comparing Packed Structs

**User Story:** As a Mist developer, I want to compare two packed values with `==`, so that a field I add later
is never forgotten.

#### Acceptance Criteria

1. `a == b` and `a != b` SHALL be accepted when both are the same Packed_Struct type. An operand SHALL NOT be
   converted to make the types match, as a derived struct to its base. They SHALL be equal when
   every field is equal. A struct inside SHALL be compared with its own `==` where it declares one, and field by
   field where it does not. WHERE that `==` does not return `bool`, at any depth, THE Compiler SHALL report an
   error at `a == b` or `a != b`. Reading and writing the field SHALL stay valid.
2. Skipped bits and padding SHALL NOT count.
3. WHERE the struct declares an `==` that takes the two operands, that one SHALL be used.
4. Two equal values SHALL be one key in a `Dictionary` or a `HashSet`. So hashing goes by the fields and not by the
   stored bits: 0.0 and -0.0 are equal and are stored differently.
5. An ordinary struct SHALL be compared as it is today, a struct that holds a Packed_Group included.

### Requirement 9: Packed Enums and `is`

**User Story:** As a Mist developer, I want to ask for a flag by name, so that a test reads the way I would say
it.

```mist
string text = mine switch
{
    Permission.All => "everything",
    Permission.Write => "can write",
    Permission.Read => "can read",
    _ => "no access to the content"
};
```

#### Acceptance Criteria

1. WHERE `m` names a member with a flag on, `x is m` SHALL be true exactly when every flag that is on in `m`
   is on in `x`. Other flags of `x` SHALL NOT matter. `x == m` stays the test for exactly these flags.
2. WHERE `m` names a member with nothing on, `x is m` SHALL be true exactly when nothing is on in `x`.
3. Such patterns SHALL combine with `and`, `or` and `not`.
4. A true `x is m` SHALL NOT tell the Compiler that `x` equals `m`.
5. An arm of a `switch` SHALL match by the same rules, and the first arm that matches SHALL be the one that
   runs. An arm after another that takes all its values SHALL be the error of
   [switch-expressions](../switch-expressions/requirements.md), Requirement 7: `Permission.All` after
   `Permission.Read` can never run. A pattern that no value matches, such as `Permission.All and not Permission.Read`,
   SHALL be the error of that Requirement too.
6. A `switch` over a Packed_Enum SHALL be complete when it has an arm without a guard for each single flag and one for
   nothing on, or an arm for everything else, and in no other case.
7. `== m` SHALL be a pattern, wherever `< 8` can be one in an `is` or an arm. It SHALL match exactly when the value
   `== m`, with no other flag on, and SHALL combine with `and`, `or` and `not`. Over any other type it SHALL match what
   the constant alone matches. So an arm `== Permission.Read` MAY stand before an arm `Permission.Read` and can never
   run after it. It is not added to the bounds of a type: `int == 5` stays an error.

   ```mist
   string text = mine switch
   {
       == Permission.Read => "read only",
       Permission.Read => "can read",
       _ => "no access"
   };
   ```

8. `|` SHALL NOT join members after `is`. IF it does, THEN THE Compiler SHALL report an error that names `and`
   and `or`. There `|` joins types and means "either", while between values it means "both".

### Requirement 10: Declaring and Changing a Packed Enum

**User Story:** As a Mist developer, I want flags and their named sets in one declaration, so that a set has a
home beside the flags it is made of.

```mist
public packed enum Access : byte
{
    default None,
    Read,
    _,
    Execute = 1 << 3,
    Run = Read | Execute,
}

Access a = Access.Read;
a |= Access.Execute;
a &= ~Access.Read;
```

#### Acceptance Criteria

1. THE Compiler SHALL accept `packed` and `packed(N)` before `enum`. The members' values SHALL be found in the
   order written:
   - a `default` member with no value SHALL have nothing on;
   - any other member with no value SHALL have one flag on, the lowest bit above every bit used so far;
   - `_` SHALL use up one bit and declare nothing, and `_ : N` SHALL use up N;
   - a member with a value SHALL have the flags its value has on. The value SHALL be a constant built from
     whole numbers of 0 or more, members declared above it and the
     [bitwise operators](../bitwise-operators/requirements.md). Only a number uses up new bits.

   `~` in a value flips the flags of the whole enum, those declared below it included. It uses up no bits, so it never
   moves another member.
2. `|`, `&`, `^` and `~` SHALL apply to values of one Flags_Type and give a value of that type. `|=`, `&=` and
   `^=` SHALL assign the result. An operator SHALL NOT turn a Packed_Enum into its number: `p + 1`, `p < q` and
   `p == 3` are errors.
3. For a Packed_Enum declared in Mist, `~x` SHALL turn on exactly the flags some member owns that are off in
   `x`. So `~None` is every flag.
4. THE default of a Packed_Enum SHALL be its `default` member, or nothing on when no member is marked.
5. `foreach` SHALL visit each flag that is on, from the lowest, as a value of the enum. Named sets SHALL NOT be
   visited. It SHALL visit the flags that were on when the loop started. The enum is not thereby a sequence, and is
   not accepted where an `IEnumerable` is expected.
6. THE text of a value SHALL be the text .NET gives a `[Flags]` enum with the same members, at every size and
   however the value is printed. That is the name of the member with exactly its flags. Otherwise it is the names
   found by taking, from the member with the highest value down, each one whose flags are all still left; they are
   listed lowest first and joined by a comma and a space. Otherwise it is `0`. With `AB = A | B`, the value
   `A | B | C` is `AB, C`.
7. The language SHALL set no limit on how many flags a Packed_Enum has, with a Length or without one. One with a
   Backing_Type has at most the bits of that type. The operators, `is`, `==`, `foreach` and named sets SHALL work
   at every size. The C# backend has one: .NET loads no array whose elements are larger than 65,535 bytes, so its
   emitter refuses an enum with more than 524,280 bits with `MIST0733` (`design.md`, choice 39). No earlier stage
   judges a size against .NET.
8. An enum without `packed` SHALL stay as it is: one of its members at a time.
9. Every flag SHALL have a member that is that flag alone. IF a member's value turns on a flag that has none, as
   `Both = 3` does with nothing else declared, THEN THE Compiler SHALL report an error at the member.
10. Two members SHALL NOT have the same flags on. THE Compiler SHALL report the error it reports for any enum,
    `MIST0167`.

### Requirement 11: Backing Types, Lengths and Numbers

**User Story:** As a Mist developer, I want to say which number a set of flags is, so that I can save it, send
it, and leave room for flags I add later.

```mist
public packed enum Permission : ushort
{
    default None,
    Read,
    Write,
    Execute,
}

ushort stored = Permission.Read | Permission.Write;
Permission? loaded = (Permission)stored;
```

`stored` is 3, and `loaded` is `Read` and `Write`.

#### Acceptance Criteria

1. A Packed_Enum MAY have a Backing_Type, written as it is for any enum. It SHALL be a whole number type. IF it
   is not, THEN THE Compiler SHALL report an error at it.
2. A Packed_Enum with a Backing_Type SHALL take all of that type's bits, in packed storage and out of it. IF a
   member needs a bit the Backing_Type does not have, THEN THE Compiler SHALL report an error at the member.
   Adding a flag that fits SHALL move nothing in a struct that holds the enum.
3. A Packed_Enum with a Backing_Type SHALL convert to and from numbers as any Mist enum with that type does
   ([enums](../enums/requirements.md), Requirements 7 and 15): implicitly to the Backing_Type and to what that
   type widens to, and back with the cast `(E)number`, whose type is `E?`.
4. `(E)number` SHALL be absent when the number has a bit on that no member owns. A bit skipped with `_` SHALL be
   read as off. Every combination of owned bits SHALL be present, whether or not a member names it.
5. A Packed_Enum MAY have a Length in place of a Backing_Type, for a size no whole number type has, such as 3
   bytes or 16:

   ```mist
   public packed(3) enum Channels
   {
       default None,
       Left,
       Right,
   }
   ```

   Criterion 2 SHALL hold for it with the Length's bits. WHERE the Length is at most 8, it SHALL convert to and
   from numbers with a written cast in each direction, to any whole number type with at least as many bits, and
   criterion 4 SHALL hold. IF the Length is 1, 2, 4 or 8, THEN THE Compiler SHALL report an error that names the
   Backing_Type of that size. IF a Length and a Backing_Type are both written, THEN THE Compiler SHALL report an
   error at the Length.
6. A Packed_Enum with neither, or with a Length above 8, SHALL NOT convert to or from a number. IF a program
   converts one, THEN THE Compiler SHALL report an error that says why, and for the first says to write a
   Backing_Type.
7. WHERE the Backing_Type is signed, its highest bit MAY be a flag, and a value with that flag on is a number
   below 0.

### Requirement 12: .NET Flags Enums

**User Story:** As a Mist developer calling .NET, I want its flags to work like mine, so that I learn one set
of rules.

```mist
FileAttributes found = File.GetAttributes(path);

if(found is FileAttributes.ReadOnly)
{
    found &= ~FileAttributes.ReadOnly;
    File.SetAttributes(path, found);
}

[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public class MarkAttribute : Attribute
{
}
```

#### Acceptance Criteria

1. A .NET enum marked `[Flags]` SHALL follow Requirements 9, 10 and 11 wherever a value of it is used, with the
   differences below. Its members, their numbers and its Backing_Type SHALL be the ones .NET declares, and
   Requirements 10.9 and 10.10 SHALL NOT apply to them. A .NET enum without the mark SHALL stay an ordinary enum.
   It stays one type: a .NET member that takes or returns it keeps its signature.
2. A value .NET returns MAY have a flag on that no member names. THE program SHALL keep that flag when it
   stores, copies, combines or converts the value, or passes it back. `~x` SHALL therefore flip every bit of
   the number, so that `f &= ~m` changes only the flags of `m`. `foreach` SHALL pass over a flag that no member is
   alone.
3. `(E)number` SHALL always be present, as it is today, and the text of a value SHALL be .NET's.
   Its default SHALL be nothing on, whether or not a member names that, so `default` replaces `[]`.
4. A `switch` over one SHALL be complete only when it has an arm for everything else, because of criterion 2.
5. In packed storage it SHALL take all the bits of its Backing_Type, as Requirement 11.2 says.
6. THE bracket form SHALL be removed: `x[m]`, `x[m] = value`, and an array literal as a value of a flags enum.
   Each SHALL be an error that shows the new form.
7. An attribute argument SHALL accept members joined with `|`, of a .NET flags enum and of a Mist Packed_Enum.
8. Arithmetic and comparison with a number that a .NET enum accepts today SHALL stay accepted, in place of what
   Requirement 10.2 says.

### Requirement 13: What Stays the Same

#### Acceptance Criteria

1. A program that uses no .NET flags enum and compiles today SHALL compile and print the same.
2. Every refusal in this document SHALL be a Mist diagnostic at the construct named. None SHALL reach the C#
   compiler.
3. THE Compiler SHALL change no rule of ownership or borrowing for this feature.

### Requirement 14: Sample and Book

#### Acceptance Criteria

1. A sample named `PackedTypes` SHALL demonstrate Requirements 1 to 11 with labelled output and SHALL be part
   of `AllFeaturesV2`. It SHALL set each field of one packed struct to its lowest and highest value and print
   its neighbours.
2. THE `ClrFlags` sample and the .NET chapter of the book SHALL use the new form.
3. THE book SHALL have a chapter on packed structs and packed enums. It SHALL say that `is` with a named set asks for
   those flags at least: `is AllExceptDelete` is true of `All`.

## Programs That Change

Only programs that use a .NET flags enum.

| Program | Today | With this document |
|---|---|---|
| `both is FileAccess.Read`, where `both` is `Read` and `Write` | `False` | `True` |
| a `switch` with arms `Read`, `Write` and `_`, given `both` | the `_` arm | the `Read` arm |
| a `switch` whose `ReadWrite` arm comes after its `Read` arm | compiles | an error: the arm can never run |
| a `switch` over a flags enum with no `_` arm | no finding | the finding every incomplete `switch` gets |
| `f[FileAccess.Read]`, `f[m] = false`, and `[FileAccess.Read, FileAccess.Write]` or `[]` as a value | works | an error that shows the new form |

The first two change what a running program prints, with no message. A test of a small number kept in some of the
bits, such as `access is MethodAttributes.Family`, has to become `access is == MethodAttributes.Family`. The others are
reported when the program is compiled.

## Specs That Change

| Spec | Change |
|---|---|
| flags-enums | replaced by this document |
| pattern-matching | `== m` is a pattern, as Requirement 9.7 says |
| switch-expressions 7 | an `_` or `var` arm is accepted after arms that already cover every value, for every type. Today it is an error over a `bool` and accepted elsewhere. An arm after an `_` stays an error |
| stampability, Non-Goals and 2.6 | enums, refinements and newtypes are admitted as Requirement 2.4 says |
| enums 9 | an enum can no longer be a class in C#: a stampable type is stored in place |
| enums 15.9 | its example of the bracket form |
| defaultability 3.8 | a Packed_Enum with no `default` member, and a .NET flags enum, default to nothing on |
| iterators-enumerables 3.6 | `foreach` over a Mist Packed_Enum as well, and points here |
| array-literals 5.6, target-typed-new 3.8, attributes-and-test-command 4.7 | an array literal is never a flags value |

## Not Covered

- **Asking for a set held in a variable.** `is` takes a member's name. For a variable, write
  `(mine & needed) == needed`.
- **A type for exactly one flag.** One flag and a set of flags have the same type, as in .NET.
- **Optionals and unions in packed storage.** Neither is stampable.
- **.NET enums without `[Flags]` in packed storage.** They have no default, so they are not stampable either.
- **Byte order.** A packed struct converts to a number. Writing a number as bytes is a separate step.
- **`==` on ordinary structs.**
- **A rule for what two tasks may share.**
- **Shrinking fields of ordinary structs to whole bytes without `packed`.**
