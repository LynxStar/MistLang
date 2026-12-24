# Packed Structs, Exploration 1: A Packed Group Inside an Ordinary Struct

MIST-4210. One of three explorations; this one keeps the ordinary struct and marks a region of it as packed.
Everything here that decides something is **my proposal**, not a decision. The compiler changes on this branch
are rough and exist to test the report.

Every program named below is in `specs/packed-structs/explore-groups-programs/` and was run on this branch
with `./run.sh <name>` from that folder (a 300 second limit, output through `head -c 1000000`). "Run" means the
output or diagnostic shown is the real one. "Designed" means nothing was run.

## The worst weakness first

**The design is weakest at the need that started the work: flags.**

A flags value is used as a whole: combine two, ask whether one contains another, compare, print, pass to .NET.
A packed group only gives *fields*. In program 1, which ran:

- "Are all of `ReadWrite` on?" had to be written by hand, one field at a time:
  `(Read || !wanted.Read) && (Write || !wanted.Write) && (Execute || !wanted.Execute)`. Add a fourth flag and
  forget this line, and it is silently wrong. Mist has no `&` to write it another way
  (`p9d-no-bitwise-and-today`: `error MIST0120: Unexpected character '&'`).
- Comparing two values is `p.Bits == q.Bits`, through the group's number. The struct itself has no `==`
  (`p9c-struct-equality-today`: `error MIST0200: Operator '==' cannot be applied to operands of type 'Pair'
  and 'Pair'.`).
- Printing gives `P1Permissions.Permissions`, the type's name, like any struct.
- Combining two values (`ReadWrite` plus `Execute`) has no spelling other than setting each field.

Each of these can be fixed by giving a struct that is *only* one packed group some operations of its own. But
then the group is no longer "a region of an ordinary struct": it is a whole packed type with extra braces, which
is exploration 2's design. What is special about this design, a group *beside* ordinary fields, is not something
flags need. For .NET flags it is also more to write than the array form `specs/flags-enums` gives today
(program 4).

Where the design is strong is programs 2, 3 and 5: device state, an outside format, and many small records.

## The design I would keep

```mist
public struct DeviceState
{
    packed(ushort)              // layout is the compiler's business; the number cannot be reached
    {
        public bool Enabled;
        public bool Ready;
        public Priority Level;  // type Priority = int >= 0 and < 8, so 3 bits
        public Mode State;      // three members, so 2 bits
    }

    public int ErrorCount;      // an ordinary field
}

public struct Header
{
    packed(ushort) Word         // named: the layout is a promise, and the number is reachable as Word
    {
        public Version Version : 4;
        reserved 1;
        public Kind Kind : 3;
        public byte Length at 8;
    }
}
```

1. **A packed field acts like a property.** It is read, assigned, set in an object initializer and matched in a
   pattern like any member. It cannot be passed by `ref`. No ownership or borrowing rule changes.
2. **Fields fill from the lowest bit**, in the order written. `reserved N;` skips bits. `at N` places a field at
   a bit and refuses an overlap.
3. **The width comes from the type.** `bool` is 1 bit; an enum of whole numbers takes the bits of its highest
   member; a whole number with a range takes the bits of its highest value; `byte`, `ushort` and `uint` take
   8, 16 and 32. `: N` writes the width out and must be at least what the type needs.
4. **Two kinds of group, told apart by a name.** An unnamed group is private layout: nothing outside can see
   the number, so the compiler may lay it out as it likes and an enum that grows is harmless. A named group
   promises its layout: the name is a read-only member holding the number, `From<Name>(number)` reads a number
   back as an optional, and every enum or ranged field must write its width.
5. **Clear storage is the default.** Every packed field's type must allow 0. So a struct with a packed group
   always has a default and can be made with `new T[n]`, even with enum and ranged fields.
6. **No invalid value.** A number whose bits are not a valid value of some field gives an absent struct.
   Reserved bits are carried: they survive reading, changing fields and writing back.

## The six programs

### 1. Permissions: run

`p1-permissions`. The group is named so that two values can be compared.

```mist
public struct Permissions
{
    packed(byte) Bits
    {
        public bool Read;
        public bool Write;
        public bool Execute;
    }

    public static readonly Permissions None = new Permissions();
    public static readonly Permissions ReadWrite = new Permissions { Read = true, Write = true };

    public bool HasAll(Permissions wanted)
    {
        return (Read || !wanted.Read) && (Write || !wanted.Write) && (Execute || !wanted.Execute);
    }
}

var p = Permissions.ReadWrite;
p.Execute = true;                                   // turn one on
p.Write = false;                                    // turn one off
p.Read                                              // is one on
p.HasAll(Permissions.ReadWrite)                     // all of a combination, written by hand
p is { Read: true, Write: true }                    // or a property pattern, for a combination written in place
p.Bits == q.Bits                                    // compare
p switch { { Read: false, Write: false, Execute: false } => "nothing", { Write: true } => "can change it", ... }
```

Output:

```text
start: rw- bits 3
execute on: rwx bits 7
write off: r-x bits 5
read is on: True
has all of ReadWrite: False
after write on, has all of ReadWrite: True
a property pattern sees read and write
same as q: True
same as ReadWrite: False
printed: P1Permissions.Permissions
None: nothing
ReadWrite: can change it
only execute: can run it
only read: can only look
```

`rw-` is `Describe()`, a method the program wrote. The `switch` uses property patterns, which Mist already has.

### 2. Device state: run

`p2-device-state`. The struct above, with the group named `Word` so the program can print the number.

```text
new: enabled False, ready False, level 0, state Idle, errors 0, word 0
level 7: enabled False, ready False, level 7, state Idle, errors 0, word 28
paused: enabled False, ready False, level 7, state Paused, errors 0, word 92
all set: enabled True, ready True, level 7, state Paused, errors 41, word 95
level 0: enabled True, ready True, level 0, state Paused, errors 41, word 67
idle, level 5: enabled True, ready True, level 5, state Idle, errors 41, word 23
disabled: enabled False, ready True, level 5, state Idle, errors 41, word 22
initializer: enabled False, ready True, level 3, state Active, errors 2, word 46
copy changed: enabled False, ready True, level 1, state Active, errors 2, word 38
original: enabled False, ready True, level 3, state Active, errors 2, word 46
read back: 3 Active
```

Each change leaves the neighbours alone at the lowest and highest value of the 3-bit and 2-bit fields. `new
DeviceState()` works although `Mode` has no default as an ordinary field (see program 5).

### 3. An outside format: run

`p3-outside-format`. The `Header` struct above; `Kind` has five members, 0 to 4.

```mist
Header? read = Header.FromWord(wire);
if (read is Header h)
{
    h.Length = 200;
    Send(h.Word);
}
```

```text
from the wire: 10819 is version 3, kind Ping, length 42
length changed: word 51267, version 3, kind Ping, length 200
written back: 51267 is version 3, kind Ping, length 200
kind 7: 10979 is not a header
kind 5: 10915 is not a header
reserved bit set: 10835 is version 3, kind Ping, length 42
reserved bit after two changes: word 403
highest values: word 65391
kind cleared: word 65295, version 15, length 255
```

An invalid kind gives an absent header. A number with the reserved bit set is a header, and the bit is still set
after two fields change (403 is `0x193`: length 1, kind 4, reserved bit on, version 3). **My proposal** is that
reserved bits are carried, because a newer writer may use them and a reader that passes the value on should not
erase them. The cost: two headers that differ only in a reserved bit have different numbers. The alternative,
"a reserved bit must be 0 or the number is absent", was not built.

### 4. .NET flags: partly run

`p4-net-flags`. What ran: the array form of today, and a packed group **written by hand** over the same number.
What is only designed: the importer writing that struct from the .NET enum.

```mist
public struct Attributes        // the importer would write this from System.IO.FileAttributes
{
    packed(int) Bits
    {
        public bool ReadOnly;
        public bool Hidden;
        public bool SystemFile;
        public bool Directory at 4;
        public bool Archive;
    }
}

int number = File.GetAttributes(path);
Attributes? read = Attributes.FromBits(number);
if (read is Attributes a)
{
    a.ReadOnly = false;
    File.SetAttributes(path, (FileAttributes)a.Bits ?? []);
}
```

```text
the array form of specs/flags-enums:
  read-only: True
  read-only after clearing: False
a packed group over the same number:
  read-only: True
  read-only after clearing: False
a bit .NET has no name for:
  read-only: True, number 1073741825
  through .NET and back: 1073741826, the unnamed bit is still on: True
```

The array form is `found[FileAttributes.ReadOnly] = false;`, one line. The group form goes number, optional
struct, field, number, enum. The unnamed bit (bit 30) is carried by the group like any reserved bit.

Designed, not run:

- **Importing.** Each .NET member with exactly one bit becomes a `bool` field `at` that bit. A member with
  several bits (`ReadWrite = 3`) becomes a `static readonly` preset. Bits no member names stay reserved and are
  carried. The struct keeps the .NET enum as its foreign identity, so it passes to and from .NET without the
  two conversions above.
- **`AttributeTargets` in an attribute.** The array form `[AttributeUsage([AttributeTargets.Class,
  AttributeTargets.Method])]` compiles and runs in this program. In the group design the argument would be
  `new AttributeTargets { Class = true, Method = true }`, which is an object creation in a place that needs a
  constant. I see no good answer, and I count it against the design.
- **Member names.** `FileAttributes.System` would become a field named `System`. A struct with a field named
  `System` fails today in the emitted C# (`p9b-field-named-system-today`, an ordinary field, no packed group):
  `error MIST0003: An object reference is required for the non-static field, method, or property
  'Plain.System'`. That is an existing fault, and the importer would walk into it; the program uses `SystemFile`.

### 5. Many small records: run

`p5-many-records`, with `p5b-ordinary-fields-today` and `p5c-no-zero` beside it.

```text
a million of the group alone: 2000024 bytes
a million of the group beside an int: 8000024 bytes
a million with ordinary fields: 12000024 bytes
last: 7 Paused 0 Idle
mixed: True 9 False 0
new T[3]: 3 False 0 Idle 0
generic method: 7 Paused
generic class: True 4 9
generic container: 2 True True Active
```

- **Size.** Two bytes a record for the group alone. Beside an `int` it is 8, not 6, because the `int` aligns the
  struct: a group next to a wider ordinary field gives back much of the saving, and nothing warns of it. The
  "ordinary fields" struct uses `int` for the level and state, since the enum and the ranged type cannot be in an
  array at all today (next point).
- **`new T[3]`, generic method, generic class, `List<T>`** all work with no new rule, because the struct holds
  one number and its fields are properties.
- **This is more than ordinary fields can do today.** `p5b-ordinary-fields-today` puts `Mode` and `Priority` in
  ordinary fields and is refused three times:

  ```text
  Program.mist(12,5): error MIST0181: Field 'State' of 'WithEnum' has no default, which 'WithEnum' needs because it declares no constructor: its type 'Mode' has none. ...
  Program.mist(26,17): error MIST0225: Cannot create a bare array 'new WithEnum[size]' because field 'State' of 'WithEnum' has type 'Mode', which is not stampable. ...
  Program.mist(28,17): error MIST0225: Cannot create a bare array 'new WithRange[size]' because field 'Level' of 'WithRange' has type 'Priority', which is not stampable. ...
  ```

  In a packed group the same two types have a default (their 0) and the array is allowed. That is a real
  gain, and also a rule I have added without asking: `specs/stampability` excludes enums and refinements by
  kind, and a packed group walks around the exclusion. **My proposal** is to keep it, since clear storage is
  provably a valid value of every field, but the owner should know it is there.
- **A field whose type does not allow 0** is refused at the field (`p5c-no-zero`), next to what the same type
  gets as an ordinary field:

  ```text
  Program.mist(19,5): error MIST0287: 'Row' of 'OrdinarySeat' has no default, which 'OrdinarySeat' needs because it declares no constructor: its type 'Slot' would start from the zero of 'int', which 'Slot' does not admit. ...
  Program.mist(12,9): error MIST0724: Packed field 'Row' has type 'Slot', which does not allow 0, and clear storage is the default of a packed group.
  ```

  The ordinary field can be rescued with an initializer or a constructor. The packed field cannot in the rough
  version: an initializer on a packed field is refused. See "Not built".

### 6. Mistakes: run, all five

| Mistake | Program | What Mist says |
|---|---|---|
| Too many bits | `p6a-too-many-bits` | `Program.mist(17,9): error MIST0724: This packed group needs 15 bits and its storage 'Byte' has 8. Field 'Channel' would take bits 7 to 14.` |
| No fixed width | `p6b-no-fixed-width` | Six fields, six refusals, each at its field (below) |
| A reference to a packed field | `p6c-reference` | `Program.mist(34,19): error MIST0209: Cannot take a reference to property 'Enabled': it is not a storage location, so it cannot be passed as a ref argument. Only a variable, a field, an array or span element, or a result returned by ref can be.` |
| An enum gains a member | `p6d-enum-grows` | Refused in a named group, allowed in an unnamed one (below) |
| Two tasks write neighbours | `p6e-two-tasks` | **Nothing. It compiles, runs, and loses writes.** |

No fixed width:

```text
Program.mist(13,9): error MIST0724: Packed field 'Name' has type 'String', which has no fixed width. A packed field is a bool, an enum of whole numbers, or a whole number with a range.
Program.mist(14,9): error MIST0724: Packed field 'Count' has type 'Int32', which has no fixed width from 0 up. Give it a range, for example 'type Small = int >= 0 and < 8;', or use byte, ushort or uint.
Program.mist(15,9): error MIST0724: Packed field 'Ratio' has type 'Double', which has no fixed width. A packed field is a bool, an enum of whole numbers, or a whole number with a range.
Program.mist(16,9): error MIST0724: Packed field 'Paint' has enum type 'Colour', whose members are not all whole numbers from 0 up, so it has no fixed width.
Program.mist(17,9): error MIST0724: Packed field 'Slot' has type 'Positive', which does not allow 0, and clear storage is the default of a packed group.
Program.mist(18,9): error MIST0724: Packed field 'Items' has type 'Array<Int32, unknown>', which has no fixed width. A packed field is a bool, an enum of whole numbers, or a whole number with a range.
```

An enum gains a member. `Mode` now has five members and needs 3 bits:

```text
Program.mist(12,9): error MIST0724: Packed field 'State' is written as 2 bits and its type 'Mode' needs 3: it reaches 4.
Program.mist(22,9): error MIST0724: Packed field 'State' is in a group whose number 'Word' can be read, so its width is written: 'Mode State : 3;'. Then a type that grows is refused here instead of moving the fields after it.
```

The third struct in that program has the same fields in an unnamed group and draws no refusal: `State` grows
to 3 bits and `Ready` moves up, and no program can tell, because the number cannot be reached. This is the reason
for the named and unnamed split, and it is **my proposal**. Its hole: a struct with an unnamed group that is
written to disk by .NET serialisation or handed to native code still exposes the layout, and Mist cannot see
that.

Two tasks. One task writes `Left`, the other writes `Right`, both through the same object. With ordinary fields
every write is read back. With two packed fields in one `uint`:

```text
plain field: every write was read back: True
packed field: some writes were lost to the neighbour: True
both tasks finished
```

This ran twice with the same answer, but it depends on timing: a run where no write is lost is possible. Mist
compiled it without a word. Refusing it needs a rule about what two tasks may share, which is ownership and
borrowing, and those are off limits here. **This is the design's second real weakness**, and I think all three
explorations have it. What can be said for this design: the `packed(...) { }` braces show exactly which fields
share storage, so a later rule has an obvious thing to name.

## Alternatives tried

### How a group is written

| Form | Status | Verdict |
|---|---|---|
| `packed(ushort) { ... }` (the candidate) | Run: programs 5, 6, 8 | **Keep**, for private layout. |
| `packed(ushort) Word { ... }`, a named group | Run: programs 1, 2, 3, 4, 7 | **Keep**, for promised layout. The name answers "how do I reach the number" for one group, two groups (`p7-alternatives`: `Flags` and `Levels` in one struct) and a group beside ordinary fields, with no new syntax at the use. |
| Storage as an ordinary field, each packed field naming it: `private ushort word; public bool Enabled in word;` | Designed | **Drop.** The storage name is repeated on every field, ordinary fields can sit between packed ones so the bit order stops being readable, and the sharing boundary the owner's note wants visible is gone. |

`packed`, `reserved` and `at` are not keywords. `p7-alternatives` has a method and a local both called `packed`
and prints `packed is still a name: 5`. The rough grammar reads `word(type) { ... }` as a group and checks the
word afterwards, so a misspelling is caught (`p7b-refused`): `error MIST0724: 'reserved(...) { ... }' is not a
member; a group of fields that share storage is written 'packed(type) { ... }'.`

### Where a field's width comes from

| Form | Status | Verdict |
|---|---|---|
| From the type (the candidate) | Run | **Keep** as the default. One fact, stated once: `Priority` is 0 to 7 everywhere, including in the group. Assigning 9 is refused by the existing refinement rule (`p7b-refused`: `error MIST0271: Value '9' does not satisfy refinement '>= 0 and <= 7' on type 'Priority'.`). |
| Written, `Mode State : 2;` | Run | **Keep**, as a check on top of the type, not instead of it. Required in a named group. It is what turns "the enum grew" from a silent shift into an error. It also leaves room on purpose (`: 4` for a three-member enum). |
| Sized number types, `uint<3>` | Designed | **Drop for now.** It adds a family of types to the whole language to serve one feature, and a ranged type already says the same thing with a better name. |

A written width on a plain `int` (`int Level : 3;`) is refused in the rough version (`int` "has no fixed width
from 0 up"). Letting the width narrow the type silently would make `d.Level = 9` either a truncation or a
hidden check; I would not allow it.

### How positions and gaps are fixed for someone else's layout

| Form | Status | Verdict |
|---|---|---|
| Fill from the lowest bit, `reserved N;` for gaps | Run: program 3 | **Keep.** Reads top to bottom like the format's own table. |
| `at N` on a field | Run: programs 3, 4, 7 | **Keep.** Needed for sparse layouts such as .NET flags, where five named bits sit in 32. An overlap is refused (`p7b-refused`): `error MIST0724: Packed field 'Late' is placed at bit 2, which field 'Level' already holds; the next free bit is 4.` |
| A private field as padding, `private bool spare;` | Run: `p7-alternatives` | **Works with no syntax at all**, but the padding has a name and a type and the struct can read it. Fine for "not used yet", wrong for "must not be touched". Keep as a consequence, not as the way. |

Not answered: byte order. The group is a number; turning the number into bytes for a file or a socket is a
separate step and stays outside the feature. That is **my proposal**, and it matches the note's "separate the
numeric representation from byte serialization".

### How the number is reached

| Form | Status | Verdict |
|---|---|---|
| Convert the whole struct, when it is only one group (the candidate) | Designed | **Drop as the only way.** It says nothing for two groups or a group beside ordinary fields, which is this design's whole point. |
| The group's name is a read-only member; `From<Name>(number)` gives an optional | Run: programs 1 to 4, 7 | **Keep the read side.** `d.Word` is obvious. Assigning to it is refused by the existing rule (`p7b-refused`: `error MIST0215: Cannot assign to 'DeviceState.Word': it has no 'set' or 'init' accessor.`). **The write side is awkward** when the struct holds more than the group: `Two.FromLevels(raw)` makes a whole `Two` from one group's number and leaves the rest at its default (`p7-alternatives`: `one group read back, the rest default: flags 0, level 7, errors 0`). A real version needs "set this group from a number, in place, and tell me if it was valid", and I have no pretty spelling for it. |
| Operators the struct writes itself over the named number | Run: `p7-alternatives` | **Works today with no feature:** `operator ==`, `operator !=` and `explicit operator ushort` written in the struct print `True`, `False`, `65287`. So the built-in can stay small. |
| The number is freely writable and a field with invalid patterns reads as an optional | Designed | **Not kept, but the honest rival.** It can hold and pass on a header whose kind it does not know, which my proposal cannot (an unknown kind makes the whole header absent). It costs an optional on every read of that field. For formats that grow, the owner may prefer it. |

Mist's own precedent is on the side of the optional: a cast from a number to an enum already gives an optional
(`p9-enum-cast-today` prints `2 Paused Void`).

## What to compare

### How it reads, and how much there is to learn

Someone who knows Mist structs has three things to learn: the `packed(type) { }` block, that a field inside is
not a storage location, and that naming the block exposes the number. Uses read exactly like ordinary fields,
which is good for reading and bad for one thing: `d.Enabled = true` gives no sign that it rewrites the storage
its neighbours share.

### What the compiler says about each mistake

See program 6. Four of five are refused by Mist at the construct; none reaches the C# compiler. The fifth, two
tasks, is not refused at all. Rough edges in the wording: every new refusal shares one number, `MIST0724`; types
are spelled `Byte` and `Int32` instead of `byte` and `int`; and the `ref` refusal calls the packed field a
"property", which the user did not write.

### How much of Mist it changes

Measured on this branch: 17 files, 538 lines added, 3 changed.

- **Grammar:** one member form and its entries, about 15 lines, no new keyword.
- **Model:** a group and its entries; a packed field is a `Property` with no body and no storage, and the group
  owns one ordinary private `Field` of the storage type.
- **Rules:** one Stage 5 rule that computes the layout and reports. The emitter reads the same layout, so the
  two cannot disagree.
- **Emission:** one small emitter writes the shifts and masks. Only it knows C#.

Rules it leans on without changing them, each seen in a run: properties cannot be passed by `ref` (MIST0209);
a member with no setter cannot be assigned (MIST0215); a readonly local's members cannot be assigned
(MIST0207); refinement checks on assignment (MIST0271); object initializers; property patterns in `is` and
`switch`; struct copies; struct inheritance (`p8-constructor-and-base` prints `derived: True 3 True 1 0`);
constructors (`constructor: False 6 1`); defaults and bare arrays, because the storage is a number.

Three existing places needed a one-line exception each (one in the binder, two in struct lowering), because
they take "a property with no body" to mean something else: a body still to bind, or an automatic property
with storage. A real version should give the packed field its own member kind
rather than borrow `Property`, or those places will keep being found one at a time.

### What it cannot express, and what it makes easy to get wrong

Cannot express:

- Whole-value operations on flags: union, contains, equality, printing (the worst weakness).
- A flags value as an attribute argument.
- Negative numbers in a field, a packed struct inside a packed group, a field with a default other than 0.
  These are not built rather than impossible; see below.
- A group in a class. The rough version refuses it (`p7c-not-built`); nothing in the design needs that.

Easy to get wrong:

- A hand-written "contains" that misses a field added later.
- Putting a small group beside an `int` and expecting 6 bytes (it is 8).
- Sharing a struct between tasks and writing two packed fields.
- Treating an unnamed group's layout as stable because it happens not to have changed.
- `FromLevels` on a struct with other state, which quietly resets the rest.

### The questions in section 6 of the owner's note

1. **Groups, whole struct, or both?** Groups. A struct that is only one group covers the whole-struct case in
   storage, but not in operations, which is the worst weakness above.
2. **Is the backing size always declared?** Yes, always: `packed(ushort)`. Inferring it was not tried.
3. **The width mechanism.** The field's type gives the values and the width; `: N` is an optional check,
   required when the number is exposed. No sized number types.
4. **Offsets, gaps, signed fields, byte order, alignment.** Offsets by order or `at N`; gaps by `reserved N`.
   Signed storage works for `packed(int)` in program 4, up to bit 30; a field on the sign bit was not tried.
   Signed *fields* are refused in the rough version. Byte order is outside the feature. Alignment of the enclosing struct is left to the
   backend, and program 5 shows it matters.
5. **Which types are eligible; invalid patterns.** `bool`, enums of whole numbers from 0, whole numbers with a
   range from 0, `byte`, `ushort`, `uint`. A pattern that is not a value can only arrive through
   `From<Name>`, which gives an absent struct, so a held struct never has one.
6. **References and borrows.** None to a packed field, by the existing property rule. So no lease ever needs to
   cover a group. I did not test what borrowing the *whole struct* does while a packed field is assigned; it
   should be whatever it is for a property today.
7. **Compound updates, atomicity, shared state.** Open, and shown to be a live problem by `p6e-two-tasks`.
   Setting several fields is several read-modify-writes in the rough version; an object initializer could
   build the number once. Nothing is atomic and nothing claims to be.
8. **Making flags pleasant without a new type kind.** Not achieved. This design makes flag *fields* pleasant
   and flag *values* clumsy.
9. **Imported .NET flags.** Designed only: one-bit members as `bool` fields `at` their bit, composites as
   presets, unnamed bits carried (run by hand in program 4, bit 30 survives), the .NET enum kept as the foreign
   identity. Two members with the same value would need one field and an alias; not designed.
10. **What the C# backend can do faithfully.** Everything built: a storage field of the declared type and
    properties that shift and mask. A million records take 2,000,024 bytes. Nothing needed the runtime or IL
    changes.

## Not built in the rough version

- An initializer on a packed field, and so any default other than clear storage. A design that keeps bare
  arrays would store each field as "different from its default", so that clear storage still means the declared
  defaults; that only works for unnamed groups.
- Signed fields, nested packed structs as fields, groups in classes. `p7c-not-built` tries these four and
  prints:

  ```text
  Program.mist(19,9): error MIST0724: Packed field 'Started' has an initializer, which the exploration does not build. All bits clear is the default of a packed group.
  Program.mist(27,5): error MIST0724: A packed group belongs in a struct, and 'Holder' is not one.
  Program.mist(20,9): error MIST0724: Packed field 'Offset' has type 'Signed', which has no fixed width from 0 up. Give it a range, for example 'type Small = int >= 0 and < 8;', or use byte, ushort or uint.
  Program.mist(21,9): error MIST0724: Packed field 'Nested' has type 'Inner', which has no fixed width. A packed field is a bool, an enum of whole numbers, or a whole number with a range.
  ```
- The importer for .NET flags, and conversions that carry the foreign identity.
- Setting one group from a number in place.
- Proper diagnostics: one number for all, CLR type spellings, "property" in MIST0209.
- The formatter: the pretty printer was not taught the new member and was not run.
- Generic structs with a group, and a group whose storage type is a type parameter, were not tried.
- No tests, no sample, no book text, no format check, as the brief allows. The whole solution builds with no
  warnings, and `samples/AllFeaturesV2` printed its baseline exactly (3403 lines) on the final build.

## What Mist does today, from programs that ran

All on this branch; none of these programs uses a packed group except where said.

| Fact | Program |
|---|---|
| An enum in an ordinary struct field has no default (MIST0181) and cannot be in a bare array (MIST0225) | `p5b-ordinary-fields-today` |
| A ranged type that allows 0 in an ordinary struct field cannot be in a bare array (MIST0225) | `p5b-ordinary-fields-today` |
| A ranged type that does not allow 0 has no default as an ordinary field (MIST0287) | `p5c-no-zero` |
| A cast from a number to an enum gives an optional, absent for a number no member has | `p9-enum-cast-today` |
| A struct prints as its type's name | `p1-permissions` |
| `==` on two structs is refused (MIST0200) | `p9c-struct-equality-today` |
| The lexer has no `&` (MIST0120) | `p9d-no-bitwise-and-today` |
| Property patterns work in `is` and `switch` on a struct | `p1-permissions` |
| `operator ==` needs `operator !=` beside it (MIST0170, seen while writing `p7-alternatives`; the program as committed has both) | `p7-alternatives` |
| A struct field named `System` fails in the emitted C# (MIST0003) | `p9b-field-named-system-today` |
| The array form of .NET flags reads, clears and passes back `FileAttributes`, and works in an attribute | `p4-net-flags` |
| Two tasks writing two ordinary fields of one object compile and lose nothing | `p6e-two-tasks` |

Two things seen and not kept as programs: Mist has no `? :` (a parse error, MIST0123, when program 1 first used
it), and `new Thread(() => ...)` fails in the emitted C# with `cannot convert from 'System.Action' to
'System.Threading.ParameterizedThreadStart'` (MIST0003), so `p6e-two-tasks` uses `Parallel.Invoke`.

## Running the programs again

```bash
dotnet build Mist.slnx
cd specs/packed-structs/explore-groups-programs
./run.sh p1-permissions
```

`run.sh` uses the built compiler without rebuilding, stops after 300 seconds, and cuts output at a million
bytes. Programs that are meant to be refused print the diagnostics and nothing else.
