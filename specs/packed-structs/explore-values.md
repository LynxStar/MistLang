# Packed Structs, Exploration 3: Flags as Sets of Values

MIST-4212. One of three explorations of `owner-note.md`, written against `exploration.md`. This one starts
from the values and adds no way to lay out a struct. Everything it decides is a proposal of this exploration,
not a decision.

**The answer in short.** Mist does not need declared packed storage for flags: programs 1 and 4 run on this
branch without it. It does not need it to reach a size either: a struct packed by hand over a `ushort` field
holds program 2's four fields in two bytes today, and the struct writes no position and each width once
(`p2field`). It needs it so that the compiler knows where the fields are. By hand, in programs 2, 3 and 5,
these slips build with no warning and give wrong values: two fields over the same bits (`p2same`, `p3lap`),
a setter that names another field (`p2name`), a width too small for its type (`p2cut`), and more fields than
the store holds (`p2full`). This design has nothing to offer those three.

## What was built, and what was not

Measured on this branch, compiler changes in commit `52a42bc4e` on top of `77e27b340`: 7 files under
`Source/`, 178 lines added, 13 removed. No grammar change, no new model type, no new Stage 5 rule, no new
diagnostic.

| Part | State |
|---|---|
| A Mist enum that is a set of its members, written `enum Permissions : bool[]` | built, roughly |
| `x.Member` and `x.Member = value` on a value of any flags enum, .NET's or Mist's | built |
| Building a flags value as a struct, `new FileAttributes { ReadOnly = true }` | designed only |
| A compiler that packs small fields by itself | designed only; its result was written by hand and measured |

The rough parts, so that nobody takes them for more:

- A set enum is emitted as an object, one shared object for each number, not as a number. This kept every
  other part of the emitter unchanged. A real version stores the number. Nothing below about memory is
  measured on a set enum for that reason.
- A set enum holds at most 31 members, and the error for more borrows the wording of another rule (`m11`).
- A member's value is not checked. In `m11b` a member written `Two = 5` and a combination that names a later
  member both compile, and the program stops when it starts with a `TypeInitializationException`. A real
  version refuses both at the member.
- The member form tries the flag before any other member of the value, so a flag hides a method of the same
  name (`m16`). The proposal under Part 2 is the opposite.
- No tests, no format check, no full test run, no sample, no book text, as the brief allows. The whole
  solution builds with no warning. The existing `ClrFlags` sample prints the same 95 lines with the compiler
  before and after the change.

The programs are in `specs/packed-structs/explore-values-programs/`, one folder each, named as in this
report. Copy a folder to a scratch directory and run it with
`dotnet Source/Mist.CLI/bin/Debug/net10.0/osx-arm64/mist.dll run <folder> --quiet`. Diagnostics below are
shortened to `Program.mist(line,column)`.

## The worst weakness first

**The design answers the yes-or-no case and nothing else.** A set has members that are on or off. A priority
from 0 to 7, a mode with three members and a header with a 4-bit version are not sets, so the design has no
syntax for them, and by its own rule it may not add any. What is left for them is the third part, the
compiler that packs by itself, and that part cannot carry the weight:

- It cannot promise a size. Program 2 asks for two bytes. A compiler that packs when it can gives two bytes
  until somebody takes a `ref` to a field, and then gives more, with no message.
- It cannot give positions. Program 3 is defined by somebody else's positions.
- It was not built here, so every statement about it below is a design, not a result.

The other weaknesses, in order:

1. **One member and any combination are one type.** `Permissions` is the set type, so a method cannot ask for
   exactly one permission, and a `switch` that lists every member is not complete. See "Alternatives".
2. **Two tasks that change different flags of one value can lose a change, with no diagnostic.** This is
   already true of the array form on `main` (`t12`). The member form makes it look even more like two
   separate fields.
3. **A set's numbers leak and move.** `int n = Before.Write;` gives 2, and 4 once a member is added before
   `Write` (`m13`). The rough version allows the conversion; the proposal is to refuse it.

## The design

### Part 1: a set type over an enum's members

```mist
public enum Permissions : bool[]
{
    Read,
    Write,
    Execute,
    ReadWrite = [Permissions.Read, Permissions.Write]
}
```

A member with no value is one yes-or-no answer. A member written as an array literal of earlier members is a
named combination. Every combination is a value of the type, named or not, as the owner's note asks. The
compiler chooses the storage and the positions; the program never states them.

Everything else is the array form of `specs/flags-enums`, which now applies to a Mist enum as well: `[a, b]`
builds a value, `x[m]` reads, `x[m] = value` changes, `foreach` visits the flags that are on, `==` compares,
`[]` is nothing on.

The spelling `: bool[]` is a placeholder that needed no grammar. It follows the owner's words in
`specs/flags-enums`: "A flag enum is really a bool array for it's backing type". Today that base is refused
(`t10`, `MIST0166`), so the spelling is free. The first draft of `flags-enums` recommended a word,
`flags enum`. The choice of spelling changes nothing else in this report.

Proposals for a real version:

- A set enum always has a zero, nothing on, so it gets a default without writing one, and `new Permissions[3]`
  is allowed. Today a default needs `default None = []` (`m6b`), and an array of any enum is refused (`m6`,
  `MIST0225`).
- A number that has a bit no member names gives an absent value. Built: `(Permissions)8` is absent (`m5`).
- A set does not convert to a number unless its positions are stated. Stating positions is declared storage,
  which belongs to the other two explorations.

### Part 2: a flags value read as a struct of `bool` fields

```mist
FileAttributes found = File.GetAttributes(path);
found.ReadOnly = false;
if(found.Hidden) { ... }
```

`x.Member` on a value of a flags enum means `x[E.Member]`, for reading and for `=`. It is a second spelling
of the array form and adds no rule: the binder builds the same two nodes, so every existing rule and refusal
applies unchanged. It works for .NET flags enums and for set enums.

What it can hide. A .NET enum value has a few members in Mist today: `found.ToString()`,
`found.GetHashCode()` and `found.GetType()` run (`t15`, today's compiler: `ReadOnly, Hidden 3`, then
`System.IO.FileAttributes`). `HasFlag`, `CompareTo`, `Equals` and `GetTypeCode` are `MIST0301`, and
`ToString("X")` is `MIST0385` (`m8`, `t16`), with the compiler before the change and after it. The member
form hides one of these only when a flag has the same name. No member of `FileAttributes` has, and `t15`
prints the same on this branch.

When a flag does have such a name, the rough version lets the flag win, because it tries the flag before any
other member. With `enum Odd : bool[] { Read, GetHashCode }`, `p.GetHashCode()` is refused (`m16`):
`Program.mist(15,21): error MIST0364: A value of type 'bool' is not a function, so it cannot be called.`
`p.GetHashCode` with no call reads the flag, and a set enum with no such member keeps both methods (`m16b`).
A .NET flags enum with such a member was not tried. The proposal for a real version is the opposite of what
was built: when a flags enum has a member and an instance member of one name, the instance member wins and
the flag is reached with brackets.

A change through the dot is an expression, as with brackets: `bool was = p.Read = false;` (`m14`, which
prints `Write False`).

A combined member reads as "all of them on": `p.ReadWrite` is false when only `Write` is on (`p1`).
`found.None` is refused with the array form's own error (`m8`, `MIST0701`).

Not built: `new FileAttributes { ReadOnly = true, Hidden = true }` (`m15`, `MIST0381` before and after),
`found is { ReadOnly: true }`, and `maybe.Hidden` on an optional value, which stays `MIST0301` (`m8`).

### Part 3: a compiler that packs small fields by itself

Designed only. A struct is written as today:

```mist
public struct DeviceState
{
    public bool Enabled;
    public bool Ready;
    public Priority Level;   // int >= 0 and < 8
    public Mode State;       // three members
    public int ErrorCount;
}
```

The emitter may store `Enabled`, `Ready`, `Level` and `State` in one number and emit accessors, when nothing
in the program can tell: no `ref` to one of those fields, and the struct does not cross to .NET as a struct.
No rule of the language changes and nothing is learned.

What the measurements say about it:

- The saving is real. A million structs of two `bool` and two `int` fields take 12,000,024 bytes; with the
  two `bool` fields in one `ushort` they take 8,000,024 (`p5size`). Nine `bool` fields take 9,000,024 bytes
  against 1,000,024 for one byte (`d5b`).
- A `ref` to a struct's `bool` field works today (`p2`, `t01`), so the condition "no `ref`" is not empty.
  For a public struct in a library the compiler cannot see every user, so such a struct is never packed, or
  packing it breaks a program that compiled before.
- Packing would add the lost change of weakness 2 to programs that are correct today. Two tasks that write
  two `bool` fields of one struct never interfere today (`t12`); packed, they would, and no rule of Mist
  refuses the program. This is a change in what a running program does, made silently, and it is the reason
  this exploration does not recommend automatic packing of fields that can be written.
- Only a compiler-chosen layout could store a field whose type does not allow 0, such as `int >= 1 and <= 8`,
  as the value minus one, so that all bits off is valid. It would not help: today the field is refused for
  lack of a default before any layout is chosen (`d5a`, `MIST0287`).

## The six programs

### 1. Permissions — run

`p1`, on this branch. The enum is the one under Part 1.

```mist
private static string Describe(Permissions p)
{
    return p switch
    {
        Permissions.ReadWrite => "read and write, nothing else",
        Permissions.Read => "read only",
        _ when p.Execute => "can execute",
        _ => "something else"
    };
}

Permissions p = Permissions.ReadWrite;
Console.WriteLine($"start: {p}");

p.Execute = true;
Console.WriteLine($"execute on: {p}");

p.Read = false;
Console.WriteLine($"read off: {p}");

Console.WriteLine($"is write on: {p.Write}");
Console.WriteLine($"is read on: {p.Read}");
Console.WriteLine($"are read and write both on: {p.ReadWrite}");

Permissions q = [Permissions.Execute, Permissions.Write];
Console.WriteLine($"same as [Execute, Write]: {p == q}");
Console.WriteLine($"same as ReadWrite: {p == Permissions.ReadWrite}");

Console.WriteLine($"switch: {Describe(p)}");
Console.WriteLine($"switch: {Describe(Permissions.ReadWrite)}");
Console.WriteLine($"switch: {Describe([Permissions.Read])}");
Console.WriteLine($"switch: {Describe([])}");

Permissions none = [];
Console.WriteLine($"nothing on: {none}");

p[Permissions.Read] = true;
Console.WriteLine($"array form, read on: {p}, asks {p[Permissions.ReadWrite]}");

foreach(Permissions one in p)
{
    Console.WriteLine($"on: {one}");
}
```

Output:

```text
start: ReadWrite
execute on: Read, Write, Execute
read off: Write, Execute
is write on: True
is read on: False
are read and write both on: False
same as [Execute, Write]: True
same as ReadWrite: False
switch: can execute
switch: read and write, nothing else
switch: read only
switch: something else
nothing on: 0
array form, read on: Read, Write, Execute, asks True
on: Read
on: Write
on: Execute
```

Two things to notice. Nothing on prints `0`, as .NET prints it, unless the enum names it (`m6b` prints
`None`). And `p == Permissions.ReadWrite` in a `switch` arm means exactly those flags, as for every enum.

The same program as an ordinary struct of three `bool` fields runs today (`t01`), with these differences: it
prints `T01.Permissions`, not the flags; `==` is `MIST0200` (`t02`); and each `bool` field takes a byte
(`d5b`).

### 2. Device state — run as an ordinary struct; the packing is only designed

`p2`, the struct under Part 3, with today's compiler and unchanged on this branch:

```text
True True 7 Active 3
new T(): False False 0 Idle 0
generic method: 7
generic container: Active
through a ref: False
```

As a struct of ordinary fields it is not in two bytes, and nothing this design adds can say "two bytes". A
set does not help: `Level` and `State` are not yes-or-no.

What the compiler would have to generate was written by hand, to see what Mist offers without the feature.
It was written four times, each better than the one before. The first (`p2hand`, today's compiler):

```mist
type Word = int >= 0 and < 65536;

public struct DeviceState
{
    private Word bits = 0;
    public int ErrorCount;

    private void Store(int next)
    {
        if(next is Word word)
        {
            bits = word;
        }
    }

    public bool Ready
    {
        get { return bits / 2 % 2 == 1; }
        set { Store(bits - bits / 2 % 2 * 2 + Bit(value) * 2); }
    }

    public Priority Level
    {
        get
        {
            if(bits / 4 % 8 is Priority level)
            {
                return level;
            }

            return 0;
        }
        set { Store(bits - bits / 4 % 8 * 4 + value * 4); }
    }
    ...
}
```

```text
True True 7 Active 3 raw 63
neighbours kept: True True 0 Active 3 raw 35
neighbours kept: False True 0 Paused 3 raw 66
```

It works. Three things about this first version are its own and not Mist's. The store is an `int` with a
refinement, which is four bytes. Every position is written twice, once in the getter and once in the setter.
And nothing ties the two: a setter that writes `Level` at 2 where its getter reads at 4 builds with
"0 warning(s)" and prints `before: True True 0 raw 3`, then `after Level = 4: True False 2 raw 9` (`p2slip`,
written over a `ushort` like the second version). The later versions remove all three.

**Second: a `ushort` store, two bytes** (`p2short`, today's compiler; the same output on this branch). The
arithmetic is that of `p2hand` on a `ushort` field, in a `DeviceBits` struct that a `Device` struct holds
beside an `int` error count:

```text
True True 7 Active raw 63
neighbours kept: True True 0 Active raw 35
neighbours kept: False True 0 Paused raw 66
2000024 bytes for 1000000
with an int error count beside it: 8000024 bytes for 1000000
```

The three states and raw numbers are those of `p2hand`. The last two lines are the sizes of
`new DeviceBits[1000000]` and `new Device[1000000]`.

**Third: each position written once** (`p2once`, today's compiler). Positions and widths are
`static readonly` fields of the type `ushort >= 1`, and one `Read` and one `Write` do the arithmetic for
every field. A `switch` brings a `Priority`'s number or an enum into the `ushort`:

```mist
type Place = ushort >= 1;

public struct DeviceBits
{
    private ushort bits = 0;

    private static readonly Place LevelAt = 4;
    private static readonly Place StateAt = 32;
    private static readonly Place ThreeBits = 8;
    ...

    private static ushort Read(ushort store, Place at, Place wide)
    {
        return store / at % wide;
    }

    private static ushort Write(ushort store, Place at, Place wide, ushort value)
    {
        return store - store / at % wide * at + value * at;
    }

    private static ushort Small(int value)
    {
        return value switch { 1 => 1, 2 => 2, 3 => 3, 4 => 4, 5 => 5, 6 => 6, 7 => 7, _ => 0 };
    }

    public Priority Level
    {
        get { ... }
        set { bits = Write(bits, LevelAt, ThreeBits, Small(value)); }
    }
    ...
}
```

It prints the three states above and `2000024 bytes for 1000000`.

**Fourth: no position written in the struct** (`p2field`, today's compiler). A small struct describes one
field, and each field is placed after the one before it:

```mist
public struct Field
{
    public Place At = 1;
    public Place Wide = 2;

    public static Field After(Field before, Place wide)
    {
        ushort at = before.At * before.Wide;
        if(at is Place place)
        {
            return new Field { At = place, Wide = wide };
        }

        return new Field { At = 1, Wide = wide };
    }

    public ushort Read(ushort store)
    {
        return store / At % Wide;
    }

    public ushort Write(ushort store, ushort value)
    {
        return store - store / At % Wide * At + value % Wide * At;
    }
    ...
}

public struct DeviceBits
{
    private ushort bits = 0;

    private static readonly Field EnabledField = Field.First(2);
    private static readonly Field ReadyField = Field.After(EnabledField, 2);
    private static readonly Field LevelField = Field.After(ReadyField, 8);
    private static readonly Field StateField = Field.After(LevelField, 4);

    public Priority Level
    {
        get
        {
            int wide = LevelField.Read(bits);
            if(wide is Priority level)
            {
                return level;
            }

            return 0;
        }
        set { bits = LevelField.Write(bits, Small(value)); }
    }
    ...
}
```

```text
True True 7 Active raw 63
neighbours kept: True True 0 Active raw 35
neighbours kept: False True 0 Paused raw 66
2000024 bytes for 1000000
```

This is the best hand-written form this exploration found. `DeviceBits` writes no position and writes each
width once, as its number of values (8 for three bits), and a million take two bytes each. The only position
in the file is the 1 at which `Field` puts a first field. In the file, `Field` is 31 lines, written once for
every packed struct, and `DeviceBits` is 86 lines for four fields.

What Mist asked for on the way, each from a program on today's compiler:

- **A divisor has to exclude 0 by its type.** With `ushort` parameters, `return store / at % wide;` is
  `MIST0157` at `Program.mist(10,16)`:
  `Cannot implicitly convert type 'Result<ushort, DivisionError>' to 'ushort'.` (`t20`). With `ushort >= 1`
  it divides plainly (`p2once`).
- **A position cannot be the product of two others in an initializer.** `ReadyAt = EnabledAt * OneBit` is
  `MIST0272`, "without proving its refinement '>= 1'" (`p2derive`). So `After` narrows the product with a
  pattern, and has to invent a result for the case that fails.
- **One `int` literal makes a `ushort` expression an `int`.** `bits = bits - bits % 2 + Bit(value);` is
  `Program.mist(21,22): error MIST0157: Cannot implicitly convert type 'int' to 'ushort'.` (`t17`).
- **An `int` value reaches a `ushort` through a `switch` with one arm for each value** (`p2once`). Four other
  ways are refused. The cast is `MIST0149` (`t13`). The `is ushort` pattern that this message recommends
  passes Mist and then fails in the emitted C# (`t13b`), with
  `error MIST0003: An expression of type 'int' cannot be handled by a pattern of type 'ushort'.`
  That is a defect of the compiler, reported as MIST-4227, and not a rule of the language. A value of the
  refinement `Word` does not convert to a `ushort` field (`MIST0157`), and `Convert.ToUInt16` is not there
  (`MIST0301`, both in `t13c`). `p2short` used a counting loop, which the `switch` replaces.
- **There is no single `&`** (`t18`, `MIST0120: Unexpected character '&'`), so every field is `/` and `%`.
- **Each getter proves its range again** with a pattern, and invents a fallback that can never be reached.
- **A `ref` to such a property is `MIST0209`** (`d2c`).

**What nothing checks.** Each program below is `p2field`, or `p2once` where the row says so, with the one
change named. Each builds with "0 warning(s)" on today's compiler and prints wrong values. The correct first
line is `True True 7 Active raw 63`.

| Slip | Program | What it prints |
|---|---|---|
| Two fields placed after the same field: `StateField = Field.After(ReadyField, 4)` | `p2same` | `True True 7 Idle raw 31`: `State` was set to `Active` and `Level = 7` wrote over it. Later `neighbours kept: False True 2 Paused raw 10`: `State = Mode.Paused` made `Level` read 2. |
| A setter that names another field: `Level`'s setter calls `ReadyField.Write` | `p2name` | `True True 0 Active raw 35`, then `neighbours kept: True False 0 Active raw 33`: `Level` never changes, and `Level = 0` turned `Ready` off. |
| A width too small for the type: `Level` given 4 values where `Priority` has 8 | `p2cut` | `True True 3 Active raw 31`: 7 is stored as 3. The neighbours are kept, because this `Write` cuts the value to its width. |
| The same slip in `p2once`, whose `Write` does not cut | `p2narrow` | `True True 3 Paused raw 79`: 7 reads as 3, and `State` went from `Active` to `Paused`. |
| More fields than the store holds: a field of 1024 values and a one-bit field added after `State`, 18 bits in all | `p2full` | `count set to 600 reads 88, raw 11330`, then `last set, and enabled, set to false above, reads True, raw 11331`: the last field landed on `Enabled`. |
| The widths declared below the positions that use them, in a version with derived `Place` fields | `p2order` | `True True 7 Idle raw 7`: every position is 1. An initializer that reads a `static readonly` field declared after it sees 0, although the type is `ushort >= 1` (`t19`). This is a defect of the compiler, reported as MIST-4284, and not a rule. `p2chain` is the same program with the widths first, and is correct. |
| A wrong position, in the version that writes them as numbers: `StateAt = 16` in `p2once` | `p2overlap` | `True True 7 Active raw 31`, then `neighbours kept: True True 0 Idle raw 3`: `Level = 0` turned `State` from `Active` to `Idle`. |

One wrong number is refused, a position that does not fit the store's type. `StateAt = 65536` is
`Program.mist(23,45): error MIST0157: Cannot implicitly convert type 'int' to 'Place'.` (`p2far`).

So the size can be had by hand today, and so can positions that nobody writes twice. The checking cannot.
The compiler does not know which bits a field has, which accessors belong to it, how many values its type
has, or how many bits the store has.

### 3. An outside format — run by hand; the design adds nothing

`p3`, today's compiler. The header is an ordinary struct, and reading it from a number is a method that
returns an optional:

```mist
public static Header? Read(int word)
{
    if(word < 0 || word > 65535)
    {
        return void;
    }

    if(word / 2048 % 2 == 1)
    {
        return void;
    }

    if(word / 4096 is Version version && word % 256 is Length length && (Kind)(word / 256 % 8) is Kind kind)
    {
        return new Header { Ver = version, Type = kind, Size = length };
    }

    return void;
}

public int Write()
{
    int kind = Type;
    return Ver * 4096 + kind * 256 + Size;
}
```

```text
valid: version 2, kind Pong, length 5
valid: with length 200 it is 9160
kind 6: 9733 is not a header
reserved bit on: 11013 is not a header
```

Mist's existing rules give the right behaviour: an invalid kind and a set reserved bit both give an absent
value, with no exception. But the positions 4096, 2048 and 256 are the whole format, and `p3` writes them
once to read and once to write.

`p3once` (today's compiler) writes each once. Positions and widths are `static readonly` fields of
`type Place = int >= 1;`, such as `KindAt = 256` and `KindWide = 8`. One helper,
`Part(int word, Place at, Place wide)`, returns `word / at % wide` for `Read`, and `Write` returns
`Ver * VersionAt + kind * KindAt + Size * LengthAt`. It prints the same four lines.

Nothing checks the named positions against each other. `p3lap` is `p3once` with `KindAt = 128`, which is
inside the length. It builds with "0 warning(s)" and prints `valid: 8965 is not a header`, then
`kind 6: version 2, kind Close, length 5`: a valid header is refused and an invalid one is read.

In this design the program is **not possible** as anything better than `p3once`.

### 4. .NET flags — run

`p4`, on this branch:

```mist
[AttributeUsage([AttributeTargets.Class, AttributeTargets.Method])]
public class MarkAttribute : Attribute
{
}

string path = Path.GetTempFileName();
File.SetAttributes(path, [FileAttributes.ReadOnly, FileAttributes.Hidden]);

FileAttributes found = File.GetAttributes(path);
int number = found;
Console.WriteLine($"found: {found} = {number}");

FileAttributes extra = (FileAttributes)(number + 8) ?? [];
int extraNumber = extra;
Console.WriteLine($"with bit 8, which .NET has no name for: {extra} = {extraNumber}");

Console.WriteLine($"read-only on: {extra.ReadOnly}, hidden on: {extra.Hidden}, system on: {extra.System}");
extra.ReadOnly = false;
int cleared = extra;
Console.WriteLine($"read-only cleared: {extra} = {cleared}");

EnumerationOptions options = new EnumerationOptions();
options.AttributesToSkip = extra;
int held = options.AttributesToSkip;
Console.WriteLine($".NET holds: {held}");
options.AttributesToSkip.System = true;
int changed = options.AttributesToSkip;
Console.WriteLine($"a .NET property, system on: {changed}");

found.ReadOnly = false;
File.SetAttributes(path, found);
Console.WriteLine($"the file now: {File.GetAttributes(path)}");
File.Delete(path);

AttributeTargets targets = [AttributeTargets.Class, AttributeTargets.Method];
Console.WriteLine($"targets: {targets}, class: {targets.Class}, all: {targets.All}");
```

```text
found: ReadOnly, Hidden = 3
with bit 8, which .NET has no name for: 11 = 11
read-only on: True, hidden on: True, system on: False
read-only cleared: 10 = 10
.NET holds: 10
a .NET property, system on: 14
the file now: Hidden
targets: Class, Method, class: True, all: False
```

The attribute argument is the array form, unchanged; an attribute argument is a constant, and the member
form has nothing to say there.

**Compared with the array form** (`t03`, today's compiler, the same steps written with brackets):

```text
found: ReadOnly, Hidden = 3
with a bit .NET has no name for: 11 = 11
read-only cleared: 10 = 10
is read-only on: False
.NET holds: 10
on: Hidden
```

The results are the same, because the member form is the array form. `found.ReadOnly = false` against
`found[FileAttributes.ReadOnly] = false` saves naming the type again and reads as the owner's note wants a
flags value to read. The array form still does what the member form cannot: a flag chosen by a variable
(`found[wanted]`), several at once (`found[[a, b]]`), building, and looping.

One fact about .NET, not about Mist: `t03` then passes the value 10 to `File.SetAttributes`, and .NET stops
the program with `ArgumentException: Invalid File or Directory attributes value`. Mist kept the bit; .NET
refused it. `p4` therefore passes the value with the unnamed bit to `EnumerationOptions`, which keeps it.

### 5. Many small records — run in part; the packing is only designed

| Question | Result |
|---|---|
| Size of a million | 24,000,184 bytes for the device state as it is today, two `bool`, two `int` and one enum field (`t14`, today; a Mist enum field holds a reference, and the emitted C# of `p2` declares `sealed record class Mode`). 12,000,024 bytes without the enum field; 8,000,024 for one `ushort` and one `int` (`p5size`, today). The device state packed by hand in a `ushort` takes 2,000,024 bytes, and the same 8,000,024 with its `int` error count beside it (`p2short`, today). So two bytes and an `int` are a third of today's size, and Mist reaches them by hand. |
| `new T[3]` | Refused today for the device state, twice over (`t14` fills its array with `new Array<WithEnum, 1000000>(i => new WithEnum())`, which is allowed): a field of a refined type is "not stampable" even when the type allows 0 and the field has an initializer (`p2arr`, `MIST0225`), and so is a field of an enum that names a default (`p5enum`, `MIST0225`). This holds for an ordinary struct, so all three explorations meet it. The struct packed by hand has only a `ushort` field, and `new DeviceBits[1000000]` and `new Device[1000000]` are both allowed (`p2short`, today). |
| Generic method, generic container | Work over the struct (`p2`) and over a set enum (`m6b`): `generic container: ReadWrite True`. |
| A field whose type does not allow 0 | `MIST0287` at the field today, and `MIST0225` for the array (`d5a`). Unchanged by this design. |
| A set enum as a field and in an array | With `default None = []`: `new T(): None 0`, then `struct field: Write 0` after `h.Rights.Write = true` (`m6b`). Without it, `MIST0181` at the field (`m12`). `new Permissions[3]` is `MIST0225` either way (`m6`, and `m6c` with the default). |

### 6. Mistakes

| Mistake | In this design |
|---|---|
| Too many bits for the storage | Cannot be written for a struct: nobody states a size. In a struct packed by hand it can be written, and nothing is refused: the field past the end loses its top and the one after it lands on the first field (`p2full`, today). For a set enum with more members than the compiler's largest number: run, `m11`, `Program.mist(6,150): error MIST0400: Enum variant 'A31' would take inferred value 2147483648, which does not fit base type 'int'. Give it an explicit value, or widen the base type.` The limit of 31 and the wording are the rough version's; the proposal is 64 and an error that says the set is full. |
| A field type with no fixed width | Cannot be written. A set's members are all one answer wide. With automatic packing a `string` field is simply left unpacked. |
| A reference to a packed field | Run, `m1` (an argument) and `m2` (a `ref` local). From `m1`: `Program.mist(20,19): error MIST0703: A flag is not a variable of its own. Assign it with '=', or pass 'p'.` This is the array form's rule, reached unchanged. With automatic packing there is no error: the `ref` works and the struct is not packed. |
| An enum that gains a member and moves the fields after it | Nothing is refused. Run, `m13`: `Write is 2, and 4 once Append is added before it`, and `a stored 4 read by the old program: Execute`. A stored number silently changes meaning. The proposal, not built, is that a set enum has no conversion to or from a number, so there is nothing to move. |
| Two tasks that write neighbouring fields | Nothing is refused, and a change is lost. Run on `main`'s compiler with the array form, `t12`: `two bool fields ended wrong in some round: False`, `two flags of one value ended wrong in some round: True`. The member form gives the same on this branch, for a .NET value and for a set enum (`m9b`): `member form, two flags of one .NET value ended wrong in some round: True`, `member form, two flags of one set enum value ended wrong in some round: True`. These lines depend on timing: each run makes 300 rounds, and a quiet host could print `False`. |

Other refusals, all existing rules reached through the member form (`m10`): a readonly field, `MIST0262`; a
property with no setter, `MIST0215`; a member of the enum itself, `Permissions.ReadWrite.Execute = true`,
`MIST0210`.

## A .NET value with a bit nobody named, through every form

The value is `ReadOnly` and `Hidden` with bit 8 on: 11.

| Form | What happens to bit 8 | From |
|---|---|---|
| Array form: store, copy, change another flag, pass to .NET | kept: 11, then 10 after `ReadOnly` is cleared, and .NET holds 10 | `t03`, today |
| Array form: text and loop | prints `11`, the number; the loop visits `Hidden` and passes over bit 8 | `t03`, today |
| Member form, `extra.ReadOnly = false` | kept: 10, and .NET holds 10 | `p4` |
| Member form through a .NET property, `options.AttributesToSkip.System = true` | kept: 14 | `p4` |
| Member form: can the program see the bit? | No. There is no name to write after the dot. It is seen only as a number, `int n = extra;` | `p4` |
| A set enum declared in Mist, read from a number with such a bit | absent, never a value: `8 is absent` | `m5` |
| Built as a struct, `new FileAttributes { ... }` | designed only: it starts from nothing on, so it has no such bit | `m15` |
| Copied into a real struct of `bool` fields and back | **lost**: `from .NET: 11, through a struct of bool fields and back: 2` | `u1` |

The last row is the reason Part 2 is a way of reading the enum's own number and not a conversion to a struct.
Any design that imports a .NET flags enum as a real struct with one field for each named flag needs somewhere
to keep the rest.

## What to compare

**How the code reads, and how much there is to learn.** For flags, one sentence: a flags value has a `bool`
for each member, written after a dot. A reader who knows structs can read programs 1 and 4 with no
explanation. To write a set enum there is one more thing, the declaration, and it reuses the enum they know.
The array form remains for the cases the dot cannot reach, so in the end there are two spellings of one
operation, which is more to learn than either alone. For everything that is not a flag there is nothing to
learn, because there is nothing.

**What the compiler says about each mistake.** The table under program 6. Two cannot be written, one has a
good existing error, and two are accepted silently. Both silent ones lose data.

**How much of Mist it changes.** Measured for the two built parts: no grammar, no model type, no Stage 5
rule, no diagnostic; 178 lines in 7 files. It leans on the whole of `specs/flags-enums`: the three flag
expressions, the write as a compound assignment and so every rule that judges a write, the refusals
`MIST0701` and `MIST0703`. A real version adds: the rules for a set enum's members, its default and
stampability, emission as a number, the missing-arm rule below, and construction and patterns in struct
form. Automatic packing would be emission only, and large: every read, write and initializer of a packed
field.

**What it cannot express.** A field wider than one answer. A stated size, other than the one an ordinary
`ushort` field packed by hand already states (`p2short`). Stated positions, and so any outside format. A
reserved bit. A flag of a .NET value that has no name.

**What it makes easy to get wrong.**

- Sharing a flags value between tasks, as above.
- `p.ReadWrite` asks whether all are on; someone may read it as "is `p` equal to `ReadWrite`".
- A `switch` that names every member looks complete and is not. It builds with "0 warning(s)", for a set
  enum on this branch (`m4`) and for .NET's `FileAccess` with the compiler before the change (`m4b`, built
  with `mist build`, since `--quiet` hides warnings), although `flags-enums` Requirement 12 asks for
  `MIST0148`.
- Storing a set enum as a number, as above.
- Naming a flag after a method the value has. In the rough version a flag named `GetHashCode` takes
  `p.GetHashCode()` away (`m16`).

**The questions in section 6 of the owner's note.**

| Question | This design |
|---|---|
| 1. Groups, whole structs, or both | Avoids it. Neither is declared. |
| 2. Is the backing size declared | Never. The compiler chooses. That is the design, and its limit. |
| 3. How is a width declared | Not at all for flags: every member is one answer. For other fields the existing types would give the width to a packing compiler (a refinement's range, an enum's member count), which is the candidate's idea too. |
| 4. Offsets, gaps, signed fields, byte order | Avoids it for Mist values. For .NET values they are .NET's and are kept as they are. |
| 5. Which types are eligible, and invalid bit patterns | Sets: only yes-or-no. An invalid number gives an absent value for a set enum (`m5`); a .NET flags enum takes any number, as `flags-enums` Requirement 9.3 says. |
| 6. References and borrows | Answered by an existing rule: a flag is not a variable (`MIST0703`), and a change is a write to the whole value. No ownership rule changes. |
| 7. Compound updates and atomic writes | Open, and shown to matter (`t12`). The design has no answer. |
| 8. What makes the flags case pleasant without a new kind | Answered: the dot, the array literal, named combinations as members. But a set enum is a new kind of enum, whatever it is called. |
| 9. .NET flags: aliases, combinations, unnamed bits, identity | Answered, mostly by `flags-enums`: the type stays .NET's, unnamed bits are kept, combinations read as "all on". Two names for one flag were not tried here. |
| 10. What the C# backend can do | All of it for flags: a .NET enum stays a C# enum. A set enum would be one too. |

## Alternatives tried

**A set type beside the enum, `Flags<Permission>`, as in Pascal and Nim.** Designed, not built. It keeps
`Permission` a closed enum with a complete `switch`, and makes "exactly one" and "any combination" two types,
which answers weakness 1. Dropped as the main proposal for three reasons. A named combination such as
`ReadWrite` has no home, because the set type has no body. A .NET flags enum cannot be split this way without
a conversion at every .NET call, which `flags-enums` already rejected, so Mist would have two models of one
idea. And one member would no longer be a value of the set. It is the better choice if the owner cares more
about complete `switch`es than about one model.

**The enum itself as the set type, as in Swift's `OptionSet`.** Kept and built. It is what a .NET flags enum
already is, so there is one model.

**Emitting a set enum as a C# enum.** The right representation, and not built: it needs every place in the
emitter that treats a Mist enum as an object to learn a second kind. A search found six places that tell a
.NET enum from a Mist one; there may be more. The rough version keeps the object shape instead, which is why
its memory was not measured.

**The member form.** Kept. It costs almost nothing and reads as the owner's note asks.

**Importing a .NET flags enum as a real struct of `bool` fields.** Dropped: it loses unnamed bits (`u1`), it
cannot pass back to .NET without a conversion, and a combined member such as `ReadWrite` or `All` is not a
field.

**Packing by hand with properties.** Tried as the fallback for programs 2 and 3, in four versions of the
device state (`p2hand`, `p2short`, `p2once`, `p2field`) and two of the header (`p3`, `p3once`). It runs and
it is correct. With a `ushort` store it reaches two bytes today. In its best form the struct writes no
position and each width once, and a `switch` brings an `int` into the `ushort`. Dropped as an answer all the
same, for one reason: the compiler knows nothing about the layout, so the slips listed under program 2 build
with no warning and give wrong values (`p2same`, `p2name`, `p2cut`, `p2full`, and `p3lap` for the header).
The rest are costs, and none of them asks for declared storage. There is no single `&` (`t18`), so the
arithmetic is `/` and `%`. Bringing an `int` in takes a `switch` arm for each value (`p2once`). And the
hand-written form met two compiler defects, MIST-4227 (`t13b`) and MIST-4284 (`t19`, `p2order`), which need
a repair and not a design.

**Automatic packing.** Dropped as a recommendation, for the reasons under Part 3: it cannot promise a size,
it turns off silently, and it would add lost changes to programs that are correct today. It could be right
for fields that are never written after construction, which this exploration did not look into.

## What each part needs from the packed layouts next door

- **The member form needs nothing**, and gives something: `x.Flag` and `x.Flag = value` are how a `bool`
  field of a packed struct reads too. If a packed design is chosen, a .NET flags enum and a Mist packed
  struct of `bool` fields read alike at the place of use, with no further work.
- **A set enum needs nothing while it stays a set.** The moment it must become a number with stated
  positions, it is a packed struct of `bool` fields with a stated size, and should be written as one. A set
  enum is then only worth having for what a struct lacks today: `==`, a `switch` arm, text that names the
  flags, a loop, and a literal. If the packed design gives a packed struct `==` and text, a separate set enum
  has little left.
- **A .NET flags enum, to become a packed struct on import,** needs four things from the layout: bits with no
  field that are still kept and passed back; names that cover several fields or the same field twice
  (`ReadWrite`, `All`, aliases); the .NET type kept as the value's identity, so that it passes to .NET with
  no conversion; and a signed backing number taken as plain bits. The member form over the enum's own number
  gets all four for free, which is the case for leaving .NET flags as they are whatever is chosen for Mist's
  own values.
- **Automatic packing needs the neighbours' whole emission**, the backing number and the accessors, without
  their syntax. And it conflicts with their rule that a packed field acts like a property: a `ref` that works
  today would stop working with no word in the source to explain why.

## Does Mist need declared packed storage at all?

| Program | Needed? |
|---|---|
| 1. Permissions | No. Runs here without it. |
| 2. Device state | Not for the two bytes, and not to keep positions out of the source: a `ushort` field packed by hand has both today (`p2field`), and takes 8,000,024 bytes for a million with the error count (`p2short`). Yes for the checking: by hand, two fields over the same bits, a setter that names another field, a width too small for its type and more fields than the store holds each build with no warning (`p2same`, `p2name`, `p2cut`, `p2full`). |
| 3. An outside format | Yes, for the checking and nothing else. The positions are the format. Mist reads and writes it by hand today with each position written once (`p3once`). A position that overlaps another builds with no warning, refuses a valid header and reads an invalid one (`p3lap`). |
| 4. .NET flags | No. Runs here without it, and declared storage would have to work to match it (unnamed bits, combinations, identity). |
| 5. Many small records | The same answer as program 2. The size is there by hand today, 2,000,024 bytes for a million (`p2field`) and 8,000,024 with the error count (`p2short`). The checking is not. |
| 6. Mistakes | Three of the five exist only because storage is declared. The two that remain here, a member added in the middle and two tasks, are worse here: silent. |

So: **Mist does not need declared packed storage for flags. It does not need it to reach a size or a
position, or to write each position only once. It needs it for the compiler to know the layout of values
that are more than yes-or-no and of formats defined elsewhere.** By hand today the layout is an agreement
between a struct's accessors that the compiler cannot see. Programs show four things it would check with a
declared layout and does not check now:

- that no two fields share bits (`p2same`, `p3lap`, and `p2overlap` where positions are numbers);
- that a field's accessors use that field's bits (`p2name`);
- that a width holds every value of the field's type (`p2cut`, `p2narrow`);
- that the fields fit the store (`p2full`).

Each slip builds with no warning, and all but `p2full` are one word or one number. Each is also an ordinary
bug, and a test that sets every field to its largest value and reads them all back would find it; no such
test was written here. A declared layout would not catch everything either: no design can tell that a
format's positions are wrong when they agree with each other.

Whether that is need enough is a judgement. This exploration's is yes for programs 2, 3 and 5, and the yes
rests on checking alone. Size and positions are not reasons: `p2field` has both. A reader who finds `p2field`
acceptable, 86 lines for four fields over a 31-line helper with these slips left to tests, has that program
to answer no with.

This exploration's proposal to whoever compares the three is to take the member form for .NET flags as it
is, to let the chosen packed design carry programs 2, 3 and 5, and to decide between a set enum and a packed
struct of `bool` fields for program 1 by one question: whether a packed struct gets `==`, a `switch` arm,
and text that names its fields. If it does, the set enum is not needed.

## Facts measured about Mist today

All with the compiler built from `77e27b340`, before this exploration's change.

| Fact | Program |
|---|---|
| A struct of `bool` fields with a `static readonly` preset and an initializer works; it prints its type name; a `ref` to a field works | `t01` |
| `==` on two structs is `MIST0200` | `t02` |
| The array form keeps an unnamed bit through a change and a .NET property; it prints the number; the loop passes over it | `t03` |
| `found.ReadOnly`, `found.None` and `found.HasFlag(...)` on a .NET flags value are `MIST0301` | `t04`, `m8` |
| `found.ToString()`, `found.GetHashCode()` and `found.GetType()` on a .NET flags value run | `t15` |
| `found.CompareTo(...)`, `found.Equals(...)` and `found.GetTypeCode()` are `MIST0301`; `found.ToString("X")` is `MIST0385` | `t16` |
| An enum with the base `bool[]` is `MIST0166` | `t10` |
| A `ref` to a struct's property is `MIST0209` | `d2c` |
| A struct with a refined field, or with an enum field, cannot be made with `new T[3]`: `MIST0225` | `p2arr`, `p5enum` |
| A field whose type does not allow 0 is `MIST0287` | `d5a` |
| Sizes of a million elements, the device state with its enum field included | `p5size`, `d5b`, `t14` |
| Two tasks writing two flags of one shared value lose a change; two `bool` fields do not; neither is refused | `t12` |
| A `switch` over `FileAccess` that names every member and has no `_` gets no warning | `m4b` |
| An `int` does not narrow to `ushort` with a cast: `MIST0149` | `t13` |
| `if(wide is ushort small)` on an `int` passes Mist and fails in the emitted C#: `MIST0003` (MIST-4227) | `t13b` |
| A value of a refinement of `int` assigned to a `ushort` field is `MIST0157`; `Convert.ToUInt16` is `MIST0301` | `t13c` |
| The device state as a struct, the hand-packed struct and the header by hand all run | `p2`, `p2hand`, `p3` |
| `ushort` arithmetic stays `ushort`, so a struct packed by hand over a `ushort` field runs. A million take 2,000,024 bytes, and 8,000,024 with an `int` beside it. `new T[1000000]` is allowed for both | `p2short` |
| One `int` literal in a `ushort` expression makes it `int`: `MIST0157` | `t17` |
| A single `&` is refused: `MIST0120` | `t18` |
| A hand-packed setter that writes at the wrong position builds with no warning and changes a neighbouring field | `p2slip` |
| A `switch` with literal arms returns a `ushort` from an `int` and from an enum. With positions as `static readonly` fields of type `ushort >= 1` and one `Read` and `Write`, each position is written once. A million take 2,000,024 bytes | `p2once` |
| Dividing a `ushort` by a `ushort` parameter gives a `Result<ushort, DivisionError>`: `MIST0157` | `t20` |
| A `static readonly` field of type `ushort >= 1` cannot be initialized with the product of two others: `MIST0272` | `p2derive` |
| It can be initialized by a method that narrows the product with a pattern, when the fields it reads are declared above it | `p2chain` |
| When they are declared below it, it builds with no warning and they read as 0 (MIST-4284) | `t19`, `p2order` |
| A struct that describes one field, with each field placed after the one before, packs the device state with no position written in the device's struct. A million take 2,000,024 bytes | `p2field` |
| In that form, two fields after the same field, a setter that names another field, a width too small for its type, and more fields than the store holds each build with no warning and print wrong values | `p2same`, `p2name`, `p2cut`, `p2full` |
| With positions as numbers, a wrong position or a width too small for its type builds with no warning and changes a neighbouring field | `p2overlap`, `p2narrow` |
| A position of 65536 in a `ushort >= 1` field is `MIST0157` | `p2far` |
| The header with each position written once runs. With one position inside another field it builds with no warning, refuses a valid header and reads an invalid one | `p3once`, `p3lap` |

Seen on the way and not part of this work: a struct field named `System` makes the emitted C# fail with
`MIST0003` ("An object reference is required for the non-static field, method, or property
'Attributes.System'"). `u1` avoids it by naming the field `Sys`.
