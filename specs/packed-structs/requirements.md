# Requirements Document

## Introduction

Some values are made of small parts: a few yes-or-no answers, a level from 0 to 7, a mode with three members.
Stored as ordinary fields they take a byte or more each. This specification lets a struct keep such fields
together in one whole number, and use them as the fields they are.

```mist
public struct DeviceState
{
    packed(ushort)
    {
        public bool Enabled;
        public bool Ready;
        public Priority Level : 3;
        public Mode State : 2;
    }

    public int ErrorCount;
}

DeviceState d = new DeviceState();
d.Level = 7;
d.Enabled = true;
```

The four fields in the braces share two bytes. Each is read and assigned like any field. Changing one leaves
the others as they were.

> **Status: a proposal, with a first version built on `capacity/packed-structs`.** The owner asked for the
> work with the words quoted next. Every rule below is this document's proposal, and none of it is decided.

### What the owner has said (2026-12-23)

- "Yes, build it"
- "That brief is not authoriative it was an idea to explore. So designing it and exploring the space should
  be part of it."

The brief is `owner-note.md`. Three explorations tried three designs on six programs; `comparison.md` puts
them side by side and says why this design is proposed.

## For the owner

These are the choices that shape everything else, the most important first. Each has a recommendation, which
the first version follows, and what the other answer would mean. Changing any of 3, 4, 5 or 8 later is a
small change. Changing 1 or 2 is not.

### 1. Packing is written as a group inside a struct

**Recommended.** `packed(ushort) { ... }` is the only new thing to write. Fields inside it share the storage;
fields outside it are ordinary.

```mist
public struct Permissions
{
    packed(byte)
    {
        public bool Read;
        public bool Write;
        public bool Execute;
    }

    public static readonly Permissions ReadWrite = new Permissions { Read = true, Write = true };
}
```

The other answer marks the whole struct, `packed(byte) struct Permissions { ... }`. It saves the inner braces
here. It needs a second type whenever packed and ordinary fields belong together, as in `DeviceState` above.
It can be added later as a short way to write "a struct that is one group"; the reverse cannot.

### 2. A struct that is only its group is one number

**Recommended.** When a struct stores nothing but one group, two values compare with `==`, the struct casts
to its number, and the number casts back to an optional.

```mist
Permissions p = Permissions.ReadWrite;
p.Execute = true;

bool same = p == Permissions.ReadWrite;   // false
byte stored = (byte)p;                    // 7
Permissions? loaded = (Permissions)stored;
Permissions? bad = (Permissions)200;      // absent: bits 3, 6 and 7 belong to no field
```

A struct with anything beside the group, such as `DeviceState`, has none of the three: it is not one number.
The other answer gives the group a name and reads the number through it. That needs an invented name for the
way back, and the way back resets whatever else the struct holds.

### 3. A width is written wherever the type does not fix it

**Recommended.** `bool` is one bit and `byte` is eight. A range and an enum write theirs: `Priority Level : 3;`.
The width must hold every value of the type.

```mist
public enum Mode { default Idle, Active, Paused }

packed(ushort)
{
    public Mode State : 2;
    public bool Ready;
}
```

Add two members to `Mode` and the compiler stops at `State`: 2 bits no longer hold it. `Ready` does not move.
The layout can be read from the group alone.

The other answer takes every width from the type, which is the candidate as it was first shown. It is less
to write. Then the same change to `Mode` moves `Ready` up a bit with no message, and a number stored by the
earlier program reads as a different value. Making the width optional later breaks no program. Making it
required later breaks many.

### 4. Bits that no field owns are always 0

**Recommended.** A number with such a bit on is not a value, so its cast is absent. A program that must carry
unknown bits gives them a field.

```mist
public type Version = int >= 0 and < 16;
public enum Kind { default Data, Ack, Nack, Ping, Pong }

public struct Header
{
    packed(ushort)
    {
        public Version Version : 4;
        reserved 1;
        public Kind Kind : 3;
        public byte Length;
    }
}

Header? plain = (Header)10851;      // version 3, kind Ping, length 42
Header? marked = (Header)10867;     // absent: the reserved bit is on
```

The other answer carries the bit through every change and writes it back. Then two headers that print the same
and hold the same fields can be unequal, and nothing in the program shows why.

### 5. Every packed field has a default, and `new T[n]` is allowed

**Recommended.** A packed field starts as an ordinary field would: its initializer, or `false`, 0, or its
enum's default member. A packed field with none of these is refused, whether or not the struct has a
constructor.

```mist
public struct DeviceState
{
    packed(ushort)
    {
        public bool Enabled;
        public Priority Level : 3 = 2;
        public Mode State : 2;
    }
}

var many = new DeviceState[1000000];    // two bytes an element; every element has Level 2
```

This is the one place a packed field is treated better than an ordinary one. The same three fields, unpacked,
are refused by `new T[n]` today (`MIST0225`), because `specs/stampability` excludes ranges and enums by kind.
A group stores a number, which that spec accepts, and its default is always a valid value. The other answer
keeps the refusal, and a million small records are then built one at a time.

### 6. .NET flags enums keep the array form

**Recommended.** This version changes nothing about `FileAttributes` and its kind. `specs/flags-enums` stands.

```mist
FileAttributes found = File.GetAttributes(path);
found[FileAttributes.ReadOnly] = false;
File.SetAttributes(path, found);
```

A .NET flags enum cannot become a packed struct without losing something: its type at a .NET call, the bits
.NET has no name for, or members such as `ReadWrite` that name two flags. The proposed next step is smaller:
let `found.ReadOnly = false` mean the line above. Then a .NET flags value and a Mist struct of `bool` fields
read alike where they are used. It is not in this version.

### 7. Two tasks may write neighbouring packed fields, and one write can be lost

**Recommended for now: allowed, and said plainly.**

```mist
Parallel.Invoke(() => { shared.State.Enabled = true; }, () => { shared.State.Ready = true; });
```

With ordinary fields both writes land. With packed fields each write reads the shared number, changes its
own bits and stores the whole number, so one can undo the other. Mist has no rule today about what two tasks
may share, and such a rule belongs to ownership and borrowing, which this work does not change. The braces
of the group show which fields are affected, so a later rule has something to name.

### 8. Nothing is added for text, or for "are all of these on"

**Recommended for now.** A struct with a group prints its type's name, as every struct does. Asking whether
all of a named combination are on is a method the struct writes.

```mist
public bool Has(Permissions all)
{
    return (Read || !all.Read) && (Write || !all.Write) && (Execute || !all.Execute);
}

bool both = p is { Read: true, Write: true };   // a combination written in place needs no method
```

The hand-written method is this version's weak point: add a fourth flag, forget the method, and it is
silently wrong. Two cures are proposed under "Not Covered". Neither is a rule about storage, so neither is
decided here.

## What happens today

Measured at `77e27b340` with the compiler built from that commit.

| Program | Today |
|---|---|
| `packed(ushort) { public bool Enabled; }` in a struct | `MIST0123`, a parse error |
| `p == q` on two structs | `MIST0200` |
| `Flip(ref s.Count)` where `Count` is a property | `MIST0209` |
| `$"{p}"` on a struct, with or without a `ToString` method | the type's name |
| `(Mode)7` on an enum with three members | absent |
| `new Plain[3]` where `Plain` has an enum field or a ranged field | `MIST0225` |
| a struct field whose enum has no default member | `MIST0181` |
| a struct field whose range excludes 0 | `MIST0287` |
| `packed` and `reserved` as names of locals, fields and methods | accepted |

## Glossary

- **Packed_Group**: a `packed(T) { ... }` member of a struct.
- **Storage_Type**: the whole number type `T` a Packed_Group names.
- **Packed_Field**: a field declared inside a Packed_Group.
- **Width**: the number of bits a Packed_Field takes.
- **Needed_Width**: the fewest bits that hold every value of a Packed_Field's type.
- **Reserved_Bits**: bits of the storage that no Packed_Field takes, written `reserved N;` or left over above
  the last field.
- **Group_Only_Struct**: a struct that has no base struct, is not a `ref struct`, and whose only instance
  storage is one Packed_Group. Static members, methods and computed properties do not count as storage.
- **Number** of a Group_Only_Struct value: the whole number whose bits are the Packed_Fields at their
  positions and 0 elsewhere.
- **Compiler**: the Mist compiler, from source text to emitted code.

## Requirements

### Requirement 1: Declaring a Packed Group

**User Story:** As a Mist developer, I want to mark the fields of a struct that share compact storage, so
that the size and the sharing are visible where the struct is declared.

```mist
public struct Sample
{
    packed(uint)
    {
        public bool Ready;
        private byte spare;
        reserved 7;
        public short Offset;
    }

    public string Label = "";
}
```

#### Acceptance Criteria

1. THE Compiler SHALL accept `packed(T) { ... }` as a member of a struct, where `T` is one of `byte`,
   `sbyte`, `ushort`, `short`, `uint`, `int`, `ulong` and `long`.
2. Each entry of the braces SHALL be a Packed_Field, `modifiers Type Name;` with an optional `: N` after the
   name and an optional `= initializer` after that, or `reserved N;`.
3. `packed` and `reserved` SHALL stay ordinary names. A program that uses either as the name of a type, a
   member, a parameter or a local SHALL compile as it does today.
4. A struct SHALL be able to hold several Packed_Groups, and ordinary members beside them. Each group has
   its own storage.
5. IF `T` is not one of the eight types, THEN THE Compiler SHALL report an error at `T` that lists them.
6. IF a Packed_Group is written in a class or an abstract type, THEN THE Compiler SHALL report an error at
   the group.
7. IF a member has the shape of a group and another word in place of `packed`, or an entry has the shape of
   `reserved N;` and another word, THEN THE Compiler SHALL report an error that names the right spelling.
8. A Packed_Field SHALL take an accessibility modifier and no other. IF it is written `static`, `readonly`
   or with an ownership word, THEN THE Compiler SHALL report an error at the field.
9. IF a Packed_Group is written in a `readonly struct`, THEN THE Compiler SHALL report an error at the group.
   IF a `readonly struct` inherits one from a base struct, THEN THE Compiler SHALL report the same error at
   the struct. See "Not Covered".
10. A Packed_Field's name SHALL follow the rules of every member name: two members of one name are refused
    as they are today.

### Requirement 2: Types and Widths

**User Story:** As a Mist developer, I want each packed field to say how many bits it takes, so that I can
read the layout from the group alone.

```mist
public type Priority = int >= 0 and < 8;
public type Change = int >= -4 and <= 3;
public enum Mode { default Idle, Active, Paused }

packed(uint)
{
    public bool Enabled;            // 1 bit
    public byte Length;             // 8 bits
    public Priority Level : 3;      // 0 to 7
    public Change Delta : 3;        // -4 to 3
    public Mode State : 4;          // 2 would do; 4 leaves room
}
```

#### Acceptance Criteria

1. A Packed_Field's type SHALL be one of:
   - `bool`, whose Needed_Width is 1;
   - a whole number type, whose Needed_Width is its size: 8 for `byte` and `sbyte`, 16, 32 or 64 for the
     others;
   - a refinement of a whole number type, whose Needed_Width is the fewest bits that hold its lowest and
     highest value, in two's complement when the lowest is below 0;
   - an enum declared in Mist whose members are all whole numbers, whose Needed_Width is found the same way
     from its lowest and highest member.
2. IF a Packed_Field has any other type, THEN THE Compiler SHALL report an error at the field that names the
   type and lists what a packed field can be. This covers `string`, floating-point types, `char`, structs,
   tuples, arrays, optionals, type parameters and .NET enums.
3. A Packed_Field of `bool` or of a whole number type SHALL take its Needed_Width when no width is written.
4. A Packed_Field of a refinement or of an enum SHALL write its width. IF it does not, THEN THE Compiler
   SHALL report an error at the field that gives the Needed_Width and the corrected declaration.
5. A written width SHALL be a whole number from 1 to 64. IF it is not, THEN THE Compiler SHALL report an
   error at the field. IF it is less than the Needed_Width, THEN THE Compiler SHALL report an error at the
   field that gives both numbers. A width never narrows a type:
   `int Count : 4;` is refused, and a range such as `int >= 0 and < 16` is the way to say it.
6. A written width greater than the Needed_Width SHALL be accepted. The field holds the values of its type
   and no others.
7. `reserved N;` SHALL take N bits, where N is a whole number from 1 to 64. IF it is not, THEN THE Compiler
   SHALL report an error at the entry.
8. WHEN the type of a Packed_Field later needs more bits than its written width, as when an enum gains
   members, THE Compiler SHALL report the error of criterion 5. No field moves.
9. A range over `ulong` SHALL hold exactly the numbers it states, below and above the largest `long`:
   `ulong <= 9223372036854775807` holds no number above that one, and `ulong <= 10000000000000000000` is a
   type of 64 bits. IF a bound of the range is not a whole number constant, THEN the type has no
   Needed_Width and criterion 2 applies.

### Requirement 3: Layout

**User Story:** As a Mist developer, I want to know where each field is, so that the number matches a format
somebody else defined.

#### Acceptance Criteria

1. Entries SHALL take the bits of the storage in the order written, the first from the lowest bit.
2. IF the entries of a Packed_Group take more bits than its Storage_Type has, THEN THE Compiler SHALL report
   an error at the first Packed_Field or `reserved` entry that does not fit. The error SHALL give the bits
   needed, the bits the storage has, and the bits that entry would take.
3. Entries MAY take fewer bits than the storage has. The bits left over are Reserved_Bits.
4. THE layout SHALL depend on nothing outside the group: not on the members of an enum, not on the bounds of
   a range, not on other members of the struct.
5. Byte order is outside this specification. A group is a number; writing a number as bytes is a separate
   step.

### Requirement 4: Using a Packed Field

**User Story:** As a Mist developer, I want a packed field to read and write like any field, so that I have
nothing to learn where it is used.

```mist
var d = new DeviceState { Ready = true, Level = 3 };
d.Level = 7;
d.Enabled = !d.Enabled;

string text = d switch
{
    { Enabled: true, Level: 7 } => "urgent",
    { Enabled: true } => "on",
    _ => "off"
};
```

An enum member inside such a pattern, `{ State: Mode.Active }`, is refused today for every field, packed or
not (`MIST0011`). That limit is the pattern's and is not changed here.

#### Acceptance Criteria

1. A Packed_Field SHALL be read, assigned, set in an object initializer, assigned in a constructor of its
   struct and matched in a property pattern wherever a field of the same type and accessibility could be.
2. Assigning a Packed_Field SHALL leave every other field of the struct as it was, packed or not, and
   SHALL leave Reserved_Bits 0. This SHALL hold at the lowest and the highest value of every width.
3. An assignment to a Packed_Field SHALL be judged as an assignment to a field of its type is: a value its
   refinement does not admit is refused as today, and so is an assignment through a readonly local.
4. A compound assignment, `++` and `--` SHALL work on a Packed_Field wherever they work on a property of
   the same type.
5. A Packed_Field is not a storage location. `ref`, `out` and a `ref` local SHALL be refused at the
   expression, and the error SHALL say that the field shares its storage with others. The whole struct may
   be passed by `ref` as today.
6. A copy of a struct SHALL copy its Packed_Fields. Changing the copy SHALL NOT change the original.
7. A struct with a Packed_Group SHALL work as a type argument, as a field of another struct or class, as an
   array element and as a base struct, wherever a struct with a field of the Storage_Type would. A base
   struct MAY have the derived struct's name, in another namespace or with another number of type
   parameters, and MAY have a Packed_Group of its own.
8. THE Compiler SHALL NOT change any rule of ownership or borrowing for this feature.

### Requirement 5: Defaults

**User Story:** As a Mist developer, I want a packed field to start as an ordinary field would, so that
`new T()` holds no surprise.

```mist
public enum Mode { Idle, default Active, Paused }

public struct Start
{
    packed(byte)
    {
        public bool Enabled = true;
        public Mode State : 2;
    }
}

Start s = new Start();              // Enabled is true, State is Active
```

#### Acceptance Criteria

1. A Packed_Field with an initializer SHALL start with that value. One without SHALL start with the default
   of its type: `false`, 0, or the member its enum marks `default`.
2. A Packed_Field's initializer SHALL be a literal, a negated literal or an enum member. IF it is anything
   else, THEN THE Compiler SHALL report an error at the initializer.
3. IF a Packed_Field has no initializer and its type has no default, because its enum marks no member or its
   range excludes 0, THEN THE Compiler SHALL report an error at the field. A constructor that assigns the
   field SHALL NOT lift this error.
4. `new T()` on a struct with no constructor, `default(T)`, an element of `new T[n]`, a field of another
   struct or class that has no initializer, and `default(T)` in generic code SHALL each hold these defaults
   for every Packed_Field.
5. A Packed_Group SHALL count as storage of its Storage_Type for `specs/stampability`. `new T[n]` SHALL be
   accepted for a struct whose other storage is stampable, and every element SHALL hold the defaults.
6. An initializer SHALL be judged against the field's type as any initializer is.

### Requirement 6: A Struct That Is Only Its Group

**User Story:** As a Mist developer, I want a struct that is one number to compare and convert as one, so
that I can store it, send it, and tell two values apart.

```mist
Header? read = (Header)word;
if(read is Header h)
{
    h.Length = 200;
    ushort back = (ushort)h;
}
```

#### Acceptance Criteria

1. `a == b` and `a != b` SHALL be accepted when both operands have the same Group_Only_Struct type. They
   SHALL compare every Packed_Field and nothing else. WHERE the struct declares an `==` that accepts the
   two operands, that operator SHALL run and SHALL give the comparison its type, however its parameters are
   written: the struct itself, `object`, an optional or a union. An `==` it declares for other operands, as
   `Bits<T>` declaring one over two `Bits<int>`, SHALL leave every other pair comparing as this criterion
   says.
2. `(T)value`, where `value` is a Group_Only_Struct whose Storage_Type is `T`, SHALL give its Number.
3. `(S)number`, where `S` is a Group_Only_Struct and `number` could be assigned to a variable of its
   Storage_Type, SHALL have the type `S?`. It SHALL be present exactly when every Packed_Field's bits are a
   value of that field's type and every Reserved_Bit is 0. IF `number` is a whole number that could not be
   assigned to the Storage_Type, as an `int` variable cast to a struct over `ushort`, THEN THE Compiler SHALL
   report an error at the cast that names the Storage_Type.
4. For every value `x` of a Group_Only_Struct `S` with Storage_Type `T`, `(S)(T)x` SHALL be present and equal
   to `x`.
5. WHERE the Storage_Type is signed, the Number SHALL have the same bits. A field on the highest bit makes
   the Number negative.
6. Neither conversion SHALL be implicit.
7. A struct that is not a Group_Only_Struct SHALL have none of these, and SHALL be refused as it is today:
   `MIST0200` for `==`, and the existing error for the cast, `MIST0149`. A `ref struct` is among them: it
   cannot be optional (`MIST0248`), so its cast back would have no type.
8. THE Compiler SHALL produce no way for a program to fail when it runs in Requirements 4 to 6.
9. Two optionals SHALL compare as they do today, which is not at all: `Header? == Header?` is `MIST0200`,
   as `int? == int?` is.

### Requirement 7: Mistakes

**User Story:** As a Mist developer, I want each mistake named where I made it, so that I never read a C#
error for a Mist feature.

#### Acceptance Criteria

1. Every refusal in Requirements 1 to 6 SHALL be a Mist diagnostic at the construct named there. None SHALL
   reach the C# compiler.
2. The five mistakes of the exploration guide SHALL stand as follows:

   | Mistake | Outcome |
   |---|---|
   | Too many bits for the storage | refused, Requirement 3.2 |
   | A field type with no fixed width | refused, Requirement 2.2 |
   | A reference to a packed field | refused, Requirement 4.5 |
   | An enum that gains a member | refused at the field when it no longer fits; otherwise nothing moves, Requirement 2.8 |
   | Two tasks that write neighbouring fields | allowed; see "For the owner", choice 7. Tried by hand: over 20,000 rounds every ordinary write landed and some packed writes were lost |

3. An enum's members keep whatever numbers the enum gives them. A member inserted in the middle of an enum
   that writes no values renumbers the members after it, in a packed field as anywhere else an enum is
   stored as a number. Writing the values on the enum fixes them. This is the enum's rule and is not changed.

### Requirement 8: What Stays the Same

**User Story:** As a Mist developer, I want every program I have to keep working, so that the feature costs
me nothing until I use it.

#### Acceptance Criteria

1. A program that compiles today SHALL compile, print the same and give the same findings.
2. A struct with a Packed_Group SHALL be a struct in every other way: methods, properties, constructors,
   operators, presets, generics, inheritance and patterns follow their own specs. Every member name it
   could have without the group, it SHALL be able to have with it.
3. .NET flags enums and the array form of `specs/flags-enums` SHALL NOT change.
4. A struct with a Packed_Group SHALL print as every struct prints.

### Requirement 9: Sample

**User Story:** As a Mist developer, I want a running example, so that I can see the feature work.

#### Acceptance Criteria

1. A sample named `PackedStructs` SHALL demonstrate Requirements 1 to 6 with labelled output, and SHALL be
   part of `AllFeaturesV2`. Its output SHALL NOT depend on the machine, the operating system, timing or any
   file.
2. THE sample SHALL hold programs 1, 2 and 3 of the exploration guide, and SHALL change each packed field of
   one group to its lowest and highest value and print its neighbours.

## The Six Programs

How each program of `exploration.md` stands in this version. The outputs of 1, 2 and 3 are in the sample.

| Program | Stands |
|---|---|
| 1. Permissions | Runs. On, off and test are field code. The named combination is a preset. Compare is `==`. "All of a combination" is a method, or a pattern for one written in place. It prints its type's name; the sample prints through a method of its own. The `switch` uses property patterns. |
| 2. Device state | Runs, as the struct at the top of this document. |
| 3. An outside format | Runs. `(Header)10851` is version 3, kind `Ping`, length 42. With the length changed to 200 it casts back to 51299. `(Header)10979`, kind 7, is absent. `(Header)10867`, the reserved bit, is absent. |
| 4. .NET flags | Unchanged. The array form does all of it today, attribute arguments included. A packed struct written by hand can mirror a .NET enum through its number, and nothing checks the mirror. See choice 6. |
| 5. Many small records | Runs, sizes aside. `new T[3]`, a generic method, a generic class and `List<T>` work. A field whose type does not allow 0 is refused unless it has an initializer. A group alone takes its storage's size for each element; beside an `int` the struct takes 8 bytes, because the `int` aligns it. Sizes are the backend's and are measured in `design.md`, not promised here. |
| 6. Mistakes | Requirement 7. |

## Programs That Change

None. The new member form is a parse error today, and no existing rule changes for a struct that does not use
it. `packed` and `reserved` stay names (Requirement 1.3).

## Not Covered

Each of these is a proposal for a later version, or a limit of this one.

**A short form for a struct that is one group.** `packed(byte) struct Permissions { ... }`, meaning the struct
of choice 1. It would remove the inner braces from every flags type.

**"All of these are on", and joining two values.** Two cures for choice 8. One: let a Group_Only_Struct whose
fields are all `bool` take the array form of `specs/flags-enums`, so that `p[Permissions.ReadWrite]` asks and
`[a, b]` joins. Two: the bitwise operators. The owner's note keeps packed fields from depending on the
second.

**Text for a struct.** `Read, Write` instead of the type's name. It is a question about every struct, not
about packing.

**The member form for .NET flags enums.** Choice 6.

**Positions written on a field**, such as `public bool Directory at 4;`. `reserved N;` says the same today.
A written position would also turn a reordering into an error.

**A packed struct as a packed field.** A Group_Only_Struct has a width, its storage's. Assigning through it,
`acl.Owner.Write = true`, needs a rule of its own.

**`readonly` packed fields, and a group in a `readonly struct`.** Refused in this version (Requirement 1.8
and 1.9). An ordinary readonly field is assigned in a constructor and never again; a packed field is written
by storing the whole number.

**Groups in classes.** Nothing in the design forbids them. The first version builds structs only.

**.NET enums and `char` as packed fields.** Each needs its own answer for which numbers are values.

**A `ulong` range with no 0 and a bound above the largest `long`.** `ulong > 3 and <= 10000000000000000000`
needs a written default (Requirement 5.3), and Mist cannot yet prove any literal against a bound that large,
for a packed field or for any variable (`MIST0272`). So this one shape cannot be declared. The same range
with 0 in it can, and so can any range whose bounds a `long` holds.

**A packed field and an abstract type.** A packed field fills a property slot of an abstract type,
`int Level { get; set; }`, which an ordinary field does not (`MIST0183`). It follows from how a packed field
is read and written, and this version leaves it so. Refusing it would be one rule.

**What older messages call a packed field.** `MIST0209` says "packed field". Four older rules say what they
say of a property: `MIST0210`, `MIST0254` and `MIST0259` speak of a property or a setter, and `MIST0168`
says a packed field named in a default block "is not a field".

**Attributes on a packed field.**

**A default block entry for a packed field.** The field's own initializer states its default.

**Inferring the storage's size.** The size is always written.

**Atomic groups.** A group whose writes cannot be lost between tasks, with operations of its own. Choice 7
is the reason to want one.

**A rule for what two tasks may share.** Ownership and borrowing.

**A book chapter.**
