# Packed Structs, Exploration 2: Packing Belongs to the Type

MIST-4211. One of three explorations for MIST-4209. This one makes a whole struct packed over a number type
it names, and combines structs where packed and ordinary fields are both wanted.

Everything the design decides below is this exploration's proposal, not a decision.

- Built on `capacity/packed-explore-types`, from `77e27b340`. The compiler changes are rough and exist to
  test the design.
- Every program marked **run** is in `specs/packed-structs/explore-types-programs/<name>/`. Its output below
  is the real output, captured with the compiler built from this branch.
- Rerun one with `dotnet build Mist.slnx`, then copy its folder somewhere outside the repository and run
  `dotnet Source/Mist.CLI/bin/Debug/net10.0/osx-arm64/mist.dll run <folder> --quiet`.

## The worst weakness

**It does not reach .NET flags, which are the first need.** A packed struct is a new Mist type. A .NET flags
enum such as `FileAttributes` is a type .NET owns, and the design gives no way for the one to be the other.
Program 4 shows the two ways out and why neither is good:

- Write a packed struct by hand that mirrors the enum and convert through the number at every call
  (`p4own`, run). It works and keeps the bit .NET has no name for, but the program has to restate .NET's
  layout, and nothing checks that it is right.
- Have the import layer present every .NET flags enum as a packed struct (designed only). Then
  `FileAttributes.ReadOnly` has to be both a field of a value (`found.ReadOnly = false`) and a value of the
  type (`File.SetAttributes(path, FileAttributes.ReadOnly)`, which works today). Mist refuses a type with two
  members of one name: `MIST0722` (`p4clash`, run).

So with this design Mist keeps the array form of `specs/flags-enums` for .NET and adds packed structs for
its own types. That is two ways to hold a set of yes-or-no answers, which is what the owner wanted to avoid.

Two more weaknesses are serious, and the other packed designs probably share them:

- **A field's position depends on other types, silently.** Adding two members to an enum moved the field
  after it. The number 8, stored by the earlier program, then read as a different value, with no diagnostic
  (`p6dbefore` and `p6dafter`, run).
- **Two tasks that write neighbouring fields lose updates, and Mist says nothing.** Three of five runs of
  `p6e` ended with a wrong field. The same program over an ordinary struct was right every time.

## The design in short

All of this is proposal.

1. A struct names a whole number type and is then packed: all its instance fields share that one number.
   Two written forms were built, `struct Permissions : byte` and `packed(byte) struct Permissions`.
2. Fields fill the number from the lowest bit, in the order written. Each takes the width its type states:
   `bool` 1 bit; `byte`, `ushort` and the other whole number types their own size; a refinement with both
   bounds the fewest bits that hold its highest value (two's complement if it admits negatives); an enum
   whose members are whole numbers the fewest bits that hold its highest member; another packed struct the
   size of its number type.
3. A field may write a wider width, `private Zero reserved : 5;`. A width never narrows a type.
4. Everything else is an ordinary struct: construction, object initializers, `static readonly` presets,
   methods, patterns, `switch`, defaults, generics, arrays.
5. A packed field is read and assigned like a field and cannot be referenced: `ref` to one is `MIST0209`.
   No ownership rule changes.
6. `(ushort)value` gives the number. `(Header)number` gives `Header?`, absent when a field's bits are not a
   value of its type or a bit with no field is on.
7. `==` and `!=` compare the numbers. Text is the names of the `bool` fields that are on and `Name=value`
   for the others.
8. A struct that needs packed and ordinary fields holds a packed struct as a field, or has it as its base
   struct. With a base, the packed names are the struct's own.

## The six programs

### 1. Permissions: run (`p1`, and `p1a` for the other written form)

```mist
public struct Permissions : byte
{
    public bool Read;
    public bool Write;
    public bool Execute;

    public static readonly Permissions None = new Permissions();
    public static readonly Permissions ReadWrite = new Permissions() { Read = true, Write = true };

    public bool Has(Permissions all)
    {
        return (!all.Read || Read) && (!all.Write || Write) && (!all.Execute || Execute);
    }
}

private static string Describe(Permissions p)
{
    return p switch
    {
        { Read: true, Write: true, Execute: true } => "everything",
        { Write: true } => "can write",
        { Read: true } => "read only",
        _ => "nothing useful"
    };
}

Permissions p = Permissions.ReadWrite;
p.Execute = true;                       // turn one on
p.Write = false;                        // turn one off
bool on = p.Read;                       // ask whether one is on
bool all = p.Has(Permissions.ReadWrite);
bool same = p == q;
byte stored = (byte)p;
```

Output, identical for `p1` and `p1a`:

```text
start: Read, Write
turn execute on: Read, Write, Execute
turn write off: Read, Execute
is read on: True
is write on: False
all of ReadWrite on: False
all of ReadWrite on after write on: True
same value built another way: True
differs from ReadWrite: True
switch: everything
switch: can write
switch: read only
switch: nothing useful
as a number: 7
none prints: none
```

What it shows:

- Turning a flag on or off and asking for one read as plain field code. Nothing new to learn.
- The `switch` uses property patterns, which work on ordinary structs today (`p0`, run).
- **"Are all of a combination on" had to be written by hand**, as `Has`, one clause for each field. Mist
  has no `&`, so it cannot be written once for every packed struct. A real version would have to provide it.
  This is the place where the design is clearly worse for flags than the array form, where
  `x[FileAccess.ReadWrite]` is built in.
- A value with one flag on has no short name. It is `new Permissions() { Read = true }`, or a preset
  written for each flag.

### 2. Device state: run (`p2`)

```mist
public enum Mode { default Idle, Active, Paused }
public type Priority = int >= 0 and < 8;

public packed(ushort) struct DeviceBits
{
    public bool Enabled;
    public bool Ready;
    public Priority Level;
    public Mode State;
}

// Form 1: the packed struct is a field. Its names are one step away.
public struct DeviceState
{
    public DeviceBits Bits;
    public int ErrorCount;
}

// Form 2: the packed struct is the base. Its names are the struct's own.
public struct Device : DeviceBits
{
    public int ErrorCount;
}
```

```text
new: Level=0, State=Idle errors=0
set: True False 5 Paused 3
number: 85
neighbours kept: Level=7, State=Paused number=92
neighbours kept: Ready, Level=0, State=Idle number=2
flat: True False 6 Active 9
flat, its packed part: Enabled, Level=6, State=Active number=57
initializer: Ready, Level=2, State=Idle errors=1
```

- `Enabled` is bit 0, `Ready` bit 1, `Level` bits 2 to 4, `State` bits 5 and 6. 85 is 1 + 5×4 + 2×32.
- The two "neighbours kept" lines set `Level` to its highest and lowest value and change the fields on both
  sides of it.
- `e.Enabled` on `Device` needs no extra step. `DeviceBits only = e;` gives the packed part, by the
  conversion struct inheritance already has.
- Seven of the sixteen bits are used. The rest must be zero in a number that is converted (rule 6).

### 3. An outside format: run (`p3`; other forms in `p3b`)

```mist
public type Version = int >= 0 and < 16;
public type Zero = int >= 0 and < 1;

public enum Kind { default Data, Ack, Nack, Ping, Pong }

// bit 15 ........ 8 | 7 .. 5 | 4        | 3 ..... 0
//     length        | kind   | reserved | version
public struct Header : ushort
{
    public Version Version;
    private Zero reserved;
    public Kind Kind;
    public byte Length;
}

Header? read = (Header)word;
if(read is Header h)
{
    h.Length = 200;
    ushort back = (ushort)h;
}
```

```text
4162: version=2 kind=Nack length=16
4162: length changed to 200, written back as 51266
4322: not a header
4178: not a header
highest of everything: 65423 Version=15, reserved=0, Kind=Pong, Length=255
kind lowered, neighbours kept: 65295 Version=15, reserved=0, Kind=Data, Length=255
```

- 4322 has kind 7, which no member has. 4178 has the reserved bit on. Both give an absent value, and no
  program can hold a `Header` whose kind is not a `Kind`.
- The layout comment had to be written by hand. Nothing in the declaration says "bit 5"; a reader counts.
- The proposed text prints the private `reserved` field. A real version should leave private fields out.
- `p3b` (run) shows the other forms: a five-bit gap that must be zero (`private Zero reserved : 5;`), a
  gap that is kept instead of refused (`private bool kept;`), an enum whose own type states three bits
  (`enum Kind : Three`), and an enum field widened where it is used (`public Small Flag : 4;`):

  ```text
  1184259
  1184259: Version=3, reserved=0, Kind=Ack, Flag=On, Length=9 back=1184259
  1184291: absent
  1188355: absent
  1192451: absent
  1249795: Version=3, reserved=0, Kind=Ack, Flag=On, kept, Length=9 back=1249795
  ```

  1184291 has a gap bit on. 1188355 and 1192451 hold 2 and 3 in the four bits of a two-member enum.
  1249795 has the kept bit on and converts back to the same number.

### 4. .NET flags: the packed form is designed only; two parts run

**The array form today** (`p4`, run on this branch, where that code is unchanged):

```mist
[AttributeUsage([AttributeTargets.Class, AttributeTargets.Method])]
public class MarkAttribute : Attribute { }

FileAttributes? given = (FileAttributes)(int)1073741857;   // ReadOnly, Archive, and bit 30, which has no name
FileAttributes found = given ?? [];
found[FileAttributes.ReadOnly] = false;
int back = found;
FileAttributes both = [FileAttributes.Hidden, FileAttributes.System];
```

```text
given: 1073741857
read-only on: True
read-only cleared: 1073741856 number=1073741856
Hidden, System True
```

The program builds the value from a number rather than calling `File.GetAttributes`, so that its output
does not depend on a file. `File.GetAttributes` and `File.SetAttributes` themselves were not run.

**A packed struct written by hand to mirror the enum** (`p4own`, run):

```mist
public type Rest = int >= 0 and < 67108864;

public struct Attributes : int
{
    public bool ReadOnly;
    public bool Hidden;
    public bool SystemFile;
    private bool unnamed3;
    public bool Directory;
    public bool Archive;
    private Rest rest;
}

int number = found;                      // FileAttributes to its number
Attributes? read = (Attributes)number;
if(read is Attributes mine)
{
    mine.ReadOnly = false;
    int back = (int)mine;
    FileAttributes? returned = (FileAttributes)back;
}
```

```text
as a packed struct: ReadOnly, Archive, rest=16777216
read-only cleared, back to .NET: 1073741856 number=1073741856
```

The unnamed bit survives because the struct has a field for every bit. Each crossing is two conversions,
one of which gives an optional. This is the weakness at the top of the report.

**What importing would need** (designed only):

- The import layer makes a packed struct for each .NET enum marked `[Flags]`: a `bool` field for each
  member with one bit, at that bit; a preset for each member with several bits; hidden fields for the bits
  no member names, so that they are kept. The struct converts to and from the .NET enum without a cast
  at a call.
- It fails on names. `FileAttributes.ReadOnly` must stay a value, because programs pass it today, and must
  become a field. `p4clash` (run) declares both:

  ```text
  p4clash/Program.mist(10,69): error MIST0302: The member 'ReadOnly' on 'Attributes' is ambiguous between field 'P4clash.Attributes.ReadOnly', field 'P4clash.Attributes.ReadOnly'.
  p4clash/Program.mist(10,5): error MIST0722: Type 'Attributes' already declares a member named 'ReadOnly'. Only methods share a name, and only with other methods.
  ```

- An attribute argument must be a constant. `[AttributeUsage([AttributeTargets.Class, ...])]` works today.
  A packed struct value is built by assignments, so a constant form would have to be added for it.
- Members with several bits, members with one value under two names, and negative values (flags-enums
  Requirement 1.3) each need a rule. None was explored.

**Compared with the array form:** the array form already does all of program 4 and keeps .NET's type. The
packed form reads better for a type Mist declares (`p.Write = false` against `p[Permissions.Write] = false`)
and worse at "all of these" (hand-written `Has` against `x[m]`).

### 5. Many small records: run (`p5`, `p5b`, `p5c`)

```mist
var states = new DeviceBits[1000000];
var plain = new PlainBits[1000000];      // bool, bool, int, byte as ordinary fields
var three = new DeviceBits[3];
var flat = new Device[3];                // packed base and an int
var chosen = Second<DeviceBits>(three[0], three[1]);
var box = new Box<DeviceBits>(chosen);
var list = new List<DeviceBits>();
```

```text
a million packed: 2000096 bytes
a million unpacked (bool, bool, int, byte): 12000024 bytes
last: Level=7, State=Paused first: Level=0, State=Idle plain: 0
new T[3]: Level=0, State=Idle | Ready, Level=0, State=Idle | Level=0, State=Idle
new Device[3]: True 4 False
generic method: Ready, Level=0, State=Idle
generic container: Enabled, Ready, Level=0, State=Idle
List<DeviceBits>: Ready, Level=0, State=Idle count=1
```

- Sizes are what `GC.GetAllocatedBytesForCurrentThread` reported around each allocation: two bytes an
  element against twelve.
- The comparison struct uses `int` and `byte` because today an ordinary struct with a refined field or an
  enum field cannot be made by `new T[n]` at all: `MIST0225`, "field 'Level' of 'Plain' has type
  'Priority', which is not stampable" (`p0b`, run). The packed struct can, because its default is one number.
- Generic methods, a generic class and `List<T>` needed no change. A packed struct is a struct.

Defaults and a field whose type does not allow 0 (`p5b`, run):

```mist
public enum Mode { Idle, default Active, Paused }
public type Slot = int >= 1 and <= 8;

public struct Starts : byte { public bool Enabled; public Mode State; }
public struct NoZero : byte { public bool Enabled; public Slot Where; public NoZero(Slot start) { Where = start; } }
```

```text
new Starts(): State=Active number=2
new Starts[2]: State=Active number=2
new NoZero(3): Where=3 number=6
the number 0 as a NoZero: False
```

- A default that is not zero bits works in `new T()` and in `new T[2]`: the array is filled with the default.
- `NoZero` without its constructor is refused by the rule ordinary structs have (`p5d`, run):

  ```text
  p5d/Program.mist(10,5): error MIST0287: 'Where' of 'NoZero' has no default, which 'NoZero' needs because it declares no constructor: its type 'Slot' would start from the zero of 'int', which 'Slot' does not admit. Give 'Where' a value 'Slot' admits, by an initializer or a default block entry, or give 'NoZero' a constructor that assigns it and no default block.
  ```

- With the constructor it has no default, so `new NoZero[2]` is refused (`p5c`, run):

  ```text
  p5c/Program.mist(34,20): error MIST0225: Cannot create a bare array 'new NoZero[size]' because it is a packed struct with no default. Use 'new Array<NoZero, Size>(i => ...)' to supply a value for each element, or use an array literal with explicit elements.
  ```

- The first rough rule called every packed struct stampable. `new NoZero[2]` then printed `Where=0`, a value
  the type does not admit. The rule above replaced it. A real version must take the same care.

### 6. Mistakes: run, one program for each

| Mistake | Program | What the compiler says |
|---|---|---|
| Too many bits | `p6a` | `MIST0725`, at the first field that does not fit |
| A field type with no fixed width | `p6b` | `MIST0726` at each such field; `MIST0727` for a number type that is not whole |
| A reference to a packed field | `p6c`, `p6c3` | `MIST0209`, at the reference |
| An enum gains members | `p6dbefore`, `p6dafter` | **Nothing.** The fields after it move |
| Two tasks write neighbouring fields | `p6e` | **Nothing.** Updates are lost when it runs |

```text
p6a/Program.mist(13,5): error MIST0725: Packed struct 'Crowded' needs 9 bits and 'byte' holds 8. Field 'Late' is the first that does not fit.
```

```text
p6b/Program.mist(16,5): error MIST0726: Field 'Name' of packed struct 'Loose' has type 'string', which has no fixed number of bits: only bool, whole numbers, enums of whole numbers and packed structs have a fixed number of bits.
p6b/Program.mist(17,5): error MIST0726: Field 'Where' of packed struct 'Loose' has type 'Point', which has no fixed number of bits: only bool, whole numbers, enums of whole numbers and packed structs have a fixed number of bits.
p6b/Program.mist(18,5): error MIST0726: Field 'Maybe' of packed struct 'Loose' has type 'int | void', which has no fixed number of bits: only bool, whole numbers, enums of whole numbers and packed structs have a fixed number of bits.
p6b/Program.mist(19,5): error MIST0726: Field 'Ratio' of packed struct 'Loose' has type 'double', which has no fixed number of bits: only bool, whole numbers, enums of whole numbers and packed structs have a fixed number of bits.
p6b/Program.mist(20,5): error MIST0726: Field 'Paint' of packed struct 'Loose' has type 'Colour', which has no fixed number of bits: its members are not all whole numbers of 0 or more.
p6b/Program.mist(23,21): error MIST0727: Packed struct 'Odd' names 'double', which is not a whole number type. Name one of byte, sbyte, ushort, short, uint, int, ulong or long.
```

`p6c` passes a packed field by `ref` from outside the struct, from a method of the struct, and binds a
`ref` local to one. The ordinary field beside it, `d.Plain.Enabled`, is accepted in the same places:

```text
p6c/Program.mist(11,27): error MIST0209: Cannot take a reference to packed field 'Enabled', which shares its storage with the other fields of 'Bits': it is not a storage location, so it cannot be passed as a ref argument. Only a variable, a field, an array or span element, or a result returned by ref can be.
p6c/Program.mist(37,25): error MIST0209: Cannot take a reference to packed field 'Enabled', which shares its storage with the other fields of 'Bits': it is not a storage location, so it cannot be passed as a ref argument. Only a variable, a field, an array or span element, or a result returned by ref can be.
p6c/Program.mist(38,31): error MIST0209: Cannot take a reference to packed field 'Enabled', which shares its storage with the other fields of 'Bits': it is not a storage location, so it cannot be bound to ref local 'held'. Only a variable, a field, an array or span element, or a result returned by ref can be.
```

`p6c3` shows the same refusal for a packed field reached through a base struct, and a width that narrows:

```text
p6c3/Program.mist(34,20): error MIST0209: Cannot take a reference to packed field 'Enabled', which shares its storage with the other fields of 'Bits': it is not a storage location, so it cannot be passed as a ref argument. Only a variable, a field, an array or span element, or a result returned by ref can be.
p6c3/Program.mist(21,5): error MIST0728: Packed struct 'Narrow': field 'Small' written as 7 bits when its type 'byte' needs 8; narrowing a type by its width is not built in the exploration.
```

**The enum that grows.** `p6dbefore` has `enum Mode { default Idle, Active, Paused }` between two `bool`
fields. `p6dafter` is the same program with `Failed` and `Retired` added:

```text
== p6dbefore
ready alone is the number 8
the number 8, stored by the earlier program, reads as: State=Idle, Ready
== p6dafter
ready alone is the number 16
the number 8, stored by the earlier program, reads as: State=Retired
```

No diagnostic, and the stored number is still a valid value, so the conversion does not give an absent one
either. The mistake is only caught when the wider enum no longer fits the number type (`MIST0725`). The
remedy the design has is a width that does not depend on the member count, stated by the enum
(`enum Mode : Three`: `p6dpinned3` with three members and `p6dpinned` with five, both run, both print
`ready alone is the number 16`) or at the field (`public Mode State : 3;`). Nothing makes a program use it. A proposal for the
owner: require a stated width for an enum field that is not the last field. It was not built.

**Two tasks.** `p6e` shares one object between two tasks. One flips field `A` two million times, the other
field `B`. The same is done to an ordinary struct in the same object. It compiles with no finding. Five runs:

```text
packed, both flipped an even number of times: A=False B=False
unpacked, the same: A=False B=False
packed, both flipped an even number of times: A=False B=True
unpacked, the same: A=False B=False
packed, both flipped an even number of times: A=True B=False
unpacked, the same: A=False B=False
packed, both flipped an even number of times: A=False B=True
unpacked, the same: A=False B=False
packed, both flipped an even number of times: A=False B=False
unpacked, the same: A=False B=False
```

The result differs from run to run. Mist already lets two tasks write one object's fields; packing turns
"each field is right" into "neither field can be trusted". Refusing it needs a rule about what tasks share,
which belongs to the ownership work this exploration may not touch. That is a weakness to report, and it
was not built around.

## What to compare

### How it reads, and how much there is to learn

- A reader who knows Mist structs has two things to learn: the struct names a number, and a field's type
  decides its bits. Every use of a packed struct is ordinary struct code.
- The declaration does not show positions. For an outside format the reader counts bits, and the author
  writes a comment (program 3).
- `struct Permissions : byte` contains no word a newcomer can look up. `packed(byte) struct` does.
- Mixed structs need a second type and a name for it. `state.Bits.Enabled` or a base struct; the candidate
  in the guide needs neither.

### How much of Mist it changes

Measured on this branch: 19 files under `Source/`, 598 lines added and 1 removed.

| Part | Change |
|---|---|
| Grammar | Three lines: the number type after `:`, the `packed(T)` modifier, the width after a field's name. One new token for the modifier form, none for the `:` form |
| Model | One property on the struct type. Fields stay fields |
| Binding | Two additions: `==` on a packed struct, and the type of a cast to one |
| Rules (Stage 5) | One new analyzer with four diagnostics; packed fields added to the existing "not a storage location" rule; the cast rule; stampability |
| Layout | One class computes offsets and widths, reading refinement bounds through the existing `Refinements/` code |
| Emission | One new file; fields become C# properties over one backing field. Four small hooks elsewhere |

Existing rules it leans on, each seen working in a program above: object initializers, `static readonly`
presets, property patterns and `switch`, defaults and definite assignment (`MIST0181`, `MIST0287`),
stampability and array filling, struct inheritance and its conversion to the base, generics, refinement
bounds, the enum lookup that gives an optional, `MIST0209` and `MIST0210`.

No ownership or borrowing rule was changed.

Emission was the part that did not come free. The emitter takes a C# `ref` to a struct-typed field when one
is assigned, and C# refused that for a packed field (`MIST0003`, seen in `pnest` before the fix). One such
place was found and fixed. Others may exist; a real version has to find them all.

### What it cannot express, and what it makes easy to get wrong

Cannot express:

- A .NET flags enum (program 4).
- Two separately packed regions flattened into one struct. A struct has one base, so only one packed part
  can lend its names; the others are fields.
- A field at a stated position. Positions follow from order and widths.
- A packed field with an optional, floating-point, string or ordinary struct type (`p6b`).
- A width narrower than the type (`p6c3`). `int Small : 4` is refused rather than cut off.
- "All of these are on" without writing it for each type (program 1).

Easy to get wrong:

- Changing an enum or a refinement used by a packed struct moves later fields (`p6d`).
- Reordering fields changes the number. Nothing marks a struct as "this layout is somebody else's".
- A reserved field typed `bool` is kept, one typed `Zero` is refused when on. The difference is one word.
- Sharing a packed struct between tasks (`p6e`).

### The questions in section 6 of the owner's note

| # | Question | This design |
|---|---|---|
| 1 | Groups, whole struct, or both | Answers: whole struct only. Groups are made by combining structs |
| 2 | Is the backing size always declared | Answers: yes, always named. Inferring it was not explored |
| 3 | The minimal width declaration | Answers: the field's type, through refinements and enums that exist. An optional width on the field, for gaps and room to grow |
| 4 | Offsets, gaps, signed fields, endianness, alignment | Partly. Offsets from order, lowest bit first. Gaps are private fields. Signed fields are two's complement (`psigned`, run). Endianness is avoided: the struct converts to a number, and writing a number as bytes is a separate matter. Alignment is the number type's |
| 5 | Which types are eligible; invalid bits | Answers: rule 2. Invalid bits cannot be held: the conversion from a number gives an absent value |
| 6 | References and borrows | Answers: no reference to a packed field (`MIST0209`). Assignment through a nested packed field is refused in the rough version (`MIST0210`). No lease rule was needed or changed |
| 7 | Compound updates, atomicity, shared state | Open. Each assignment is a read, change and write of the whole number. Building a value with an object initializer and assigning it once is the whole-group update. Nothing is atomic, and `p6e` shows the cost |
| 8 | Making flags pleasant without a new kind | Partly. On, off and test are pleasant. Combination tests and single-flag values are not (program 1) |
| 9 | Imported .NET flags | Not answered. See the worst weakness |
| 10 | What the C# backend can do faithfully | Everything built here: a C# struct with one number field and properties. Two-byte elements were measured (program 5). Nothing needed a runtime change |

## Alternatives tried

### How the type is declared

| Form | State | Verdict |
|---|---|---|
| `struct Permissions : byte` | Run (`p1`) | **Keep.** It reads like `enum Mode : byte`, which Mist has, and adds no word |
| `packed(byte) struct Permissions` | Run (`p1a`) | Drop. Same behaviour, but the rough version reserves `packed`, and `var packed = 3;` then fails with `MIST0123` (`p5word`, run). Every word in Mist's grammar is reserved the same way, so keeping the word usable as a name means new parser work |

`p5word`'s output:

```text
p5word/Program.mist(9,13): error MIST0123: Unexpected 'packed' at line 9. No grammar rule accepts it here, so the parser stopped before the end of the file.
```

The cost of the kept form is that `:` now means two things on a struct, a base struct or a number type.
They cannot be confused by the compiler, since number types are keywords. A packed struct with a base,
which parses as `struct Both : ushort : Low`, is refused in the rough version (`p6x`).

### Nesting

| Form | State | Verdict |
|---|---|---|
| An inner packed struct takes the full size of its number type | Run (`pnest`) | **Keep.** The inner value is its number, unchanged, inside the outer one |
| An inner packed struct takes only the bits its fields use | Designed only | Drop. Adding a field to the inner struct would move the outer struct's fields, which is the enum problem again |

```text
Owner=(Read, Write), Group=(none), Sticky number=65539
read through: True False
Owner=(Read, Write), Group=(Read), Sticky number=65795
owner with a bit it has no field for: False
```

Reading through (`acl.Owner.Write`) and replacing an inner value (`acl.Group = group;`) work. Assigning
through, `o.Low.Flag = true;`, is refused in the rough version (`p6c2`, run):

```text
p6c2/Program.mist(31,14): error MIST0210: Cannot assign to a field of packed field 'Low', which shares its storage with the other fields of 'Outer': the left-hand side of an assignment must be a variable, a field, a property, an indexer, an array or span element, or a result returned by ref.
```

`p6c2` also holds two other mistakes, and prints these with the line above:

```text
p6c2/Program.mist(32,24): error MIST0210: Cannot assign to a field of the result of 'Make': the left-hand side of an assignment must be a variable, a field, a property, an indexer, an array or span element, or a result returned by ref.
p6c2/Program.mist(15,5): error MIST0725: Packed struct 'Outer' needs 17 bits and 'ushort' holds 16. Field 'top' is the first that does not fit.
```

A real version should accept the assignment through and do the read, change and write itself, as
flags-enums Requirement 5 does for a flag of a property.

### Reaching the inner names without the extra step

| Form | State | Verdict |
|---|---|---|
| A field: `state.Bits.Enabled` | Run (`p2`) | **Keep.** Needs nothing |
| A base struct: `struct Device : DeviceBits`, then `e.Enabled` | Run (`p2`, `p5`) | **Keep.** Struct inheritance already means "has the fields of". Limit: one base |
| A marked field whose names are lifted, such as `public use DeviceBits Bits;` | Designed only | Drop. New syntax for what the base form does. It would be the only way to flatten two packed parts |

### Widths

| Form | State | Verdict |
|---|---|---|
| The field's type states it | Run (all programs) | **Keep.** Values and width cannot disagree, and `(T)number` knows which numbers are values |
| A width on the field that may only widen: `Small Flag : 4` | Run (`p3b`) | **Keep**, for gaps and room to grow |
| A width on the field that narrows: `int Count : 4` | Refused (`p6c3`) | Drop. `Count = 20` would have to be cut off or refused, and refusing it is what a refinement already does |
| A type that is a width, such as `uint<3>` | Designed only | Not needed while refinements exist. `int >= 0 and < 8` says the same and is checked today |

### Positions

| Form | State | Verdict |
|---|---|---|
| From the lowest bit, in the order written | Run | **Keep** as the default |
| Written on the field, such as `public Kind Kind at 5;` | Designed only, not built | Worth adding for outside formats: reordering fields or changing an earlier type would then be an error instead of a silent move. Time ran out before a second form was built |

### Gaps

| Form | State | Verdict |
|---|---|---|
| A private field whose type admits only 0 | Run (`p3`) | **Keep.** A reserved bit that is on gives an absent value |
| A private `bool` or number field | Run (`p3b`, `p4own`) | **Keep.** The bits are carried and written back |
| A private zero field with a written width, for several bits | Run (`p3b`) | **Keep.** Without it a five-bit gap is five fields |
| Bits above the last field | Run (`pnest`) | Must be zero, or the value is absent. Proposal; "kept" is the other choice, and .NET flags would need it |

A gap needs a name in every form, because the grammar gives a field one.

### Whether an enum or a refined type states its own width

| Form | State | Verdict |
|---|---|---|
| An enum's members decide: the fewest bits for the highest member | Run (`p2`) | Keep as the default. It is what moves when the enum grows |
| The enum's own type decides: `type Three = int >= 0 and < 8; enum Kind : Three` | Run (`p3b`, `p6dpinned`) | **Keep.** An enum over a refined type compiles today; the design only reads it |
| The field decides: `public Small Flag : 4;` | Run (`p3b`) | Keep, for an enum the struct's author does not own |
| A refinement's bounds decide | Run (`p2`, `p3`, `psigned`) | **Keep** |
| A refinement states more bits than its bounds need | Only at the field, as above | A refined type cannot say this about itself without new syntax |

## What the rough version does not do

Described, not built:

- An initializer on a packed field is refused (`MIST0728`). Defaults come from the field types.
- A packed struct with a base, or with a stored property, is refused (`p6x`, run):

  ```text
  p6x/Program.mist(10,1): error MIST0728: Packed struct 'Both': a base struct is not built in the exploration.
  p6x/Program.mist(15,1): error MIST0728: Packed struct 'Stored': a stored property is not built in the exploration.
  ```

- Assignment through a nested packed field is refused (`MIST0210`).
- A width written on a field of an ordinary struct is accepted and ignored: `public int Count : 4;` holds
  1000 (`pwidth`, run, prints `1000`). A real version must refuse it.
- `packed` is reserved.
- `Has`, a constant form for attribute arguments, patterns that test several flags, and everything about
  importing .NET flags.
- The text of a value and `==` are produced by emission in the rough version. In a real version they are
  language rules and belong to the frontend.
- No tests, no format check, no sample, no book text, no full test run. `dotnet build Mist.slnx` succeeds
  with no warnings. `HelloMist`, `StructInheritance`, `ClrFlags` and `Enums` still compile and run on this
  branch; their output was not compared with the baseline.

## What Mist does today

Each line is from a program that was run. `p0`, `p0a` and `p0b` use no packed struct.

| Fact | Program |
|---|---|
| A struct with `bool`, refined and enum fields, an object initializer, a `static readonly` preset and a nested struct field compiles and runs | `p0` |
| Property patterns work on a struct, in `is` and in `switch` | `p0` |
| A struct prints as its type name, `P0.Bits` | `p0` |
| `==` on two structs is `MIST0200` | `p0a` |
| A `ref` to a struct's property is `MIST0209` | `p0a` |
| A `ref` to an ordinary struct's field is accepted, as an argument and as a `ref` local | `p6c`, lines 36 and 39, which get no diagnostic |
| A struct field whose enum has no `default` member is `MIST0181` | `p0a` |
| `new T[3]` of a struct with a refined field is `MIST0225` | `p0b` |
| An enum may name a refined type, `enum Kind : Three` | `p3b` |
| A type cannot declare two members of one name, `MIST0722` | `p4clash` |
| The array form of .NET flags keeps a bit with no name through a change of another flag | `p4` |
| Two tasks may write fields of one shared object with no finding | `p6e` |

`p0`'s output:

```text
True False 5 Idle 3
P0.Bits
both
True
```

`p0a` and `p0b`:

```text
p0a/Program.mist(38,30): error MIST0200: Operator '==' cannot be applied to operands of type 'Other' and 'Other'.
p0a/Program.mist(40,20): error MIST0157: Cannot implicitly convert type 'Other' to 'int'.
p0a/Program.mist(10,5): error MIST0181: Field 'State' of 'Plain' has no default, which 'Plain' needs because it declares no constructor: its type 'Mode' has none. Give the field an initializer or a default block entry, or give 'Plain' a constructor that assigns it and no default block.
p0a/Program.mist(40,20): error MIST0209: Cannot take a reference to property 'Value': it is not a storage location, so it cannot be passed as a ref argument. Only a variable, a field, an array or span element, or a result returned by ref can be.
p0b/Program.mist(20,21): error MIST0225: Cannot create a bare array 'new Plain[size]' because field 'Level' of 'Plain' has type 'Priority', which is not stampable. Use 'new Array<Plain, Size>(i => ...)' to supply a value for each element, or use an array literal with explicit elements.
```

`psigned`, a refinement that admits negatives, in three bits:

```text
Enabled, Change=-4, Last number=25
Enabled, Change=3, Last number=23
Change=-1, Last number=30
```

One thing seen on the way and not part of this design: an ordinary struct with a field named `System` fails
with `MIST0003` from the C# compiler on this branch (`psys`, run). It was not checked on `main`.

```text
psys/out/Psys/Program.cs: error MIST0003: An object reference is required for the non-static field, method, or property 'Plain.System'
```

## Recommendation to the comparison

Take from this exploration:

- Widths from field types, with refinements and enums as they are. It needed no new type syntax, and it is
  what makes `(T)number` give an absent value for bad bits.
- The base-struct form for mixing. It gives the flat names of the guide's candidate with no new syntax.
- The measurements: two bytes an element, defaults that are not zero, stampability tied to having a default.

Do not take it as the answer for .NET flags. If one design has to cover both, this is not it.
