# Packed Structs: The Three Explorations Compared

MIST-4209. Three explorations each built a rough version of one design and tried it on the six programs of
`exploration.md`. This document puts them side by side and says which design `requirements.md` proposes and
why. Everything it concludes is a **proposal**.

| | Exploration | Branch | Report |
|---|---|---|---|
| G | A packed group inside an ordinary struct (MIST-4210) | `origin/capacity/packed-explore-groups` | `explore-groups.md` |
| T | A whole struct is packed (MIST-4211) | `origin/capacity/packed-explore-types` | `explore-types.md` |
| V | Flags as sets of values (MIST-4212) | `origin/capacity/packed-explore-values` | `explore-values.md` |

## What was run again

Each branch was copied to a scratch folder and built, and every program it ships was run again with its own
compiler, under a time limit.

| | Programs run again | Result |
|---|---|---|
| G | all 20 | Every output and diagnostic is the report's. `p6e-two-tasks` lost a write again. |
| T | all 31 | Every output and diagnostic is the report's. `p6e`, two tasks, printed a wrong pair again (`A=True B=True`). |
| V | all 63 | The outputs quoted in this document were compared line by line and are the report's: `p1`, `p4`, `p2field`, `p2same`, `p3`, `m1`, `m5`, `m13`, `t12`, `m9b`. The rest ran and were not compared one by one. |

Programs that V's report ran with the compiler of `77e27b340` were run here with V's own compiler, where that
code is unchanged.

Facts about Mist today that the proposal rests on were run on this branch at `77e27b340`, before any change:
`==` on two structs is `MIST0200`; a `ref` to a struct's property is `MIST0209`; a struct prints its type's
name, even when it declares a `ToString` method; `(Mode)7` on a three-member enum is absent; an ordinary
struct with an enum field and a ranged field has its defaults in `new T()`, in a nested struct field and in
generic code, and is refused by `new T[3]` (`MIST0225`).

## The short answer

**No exploration is the answer alone. G and T are one design seen from two sides, and together they cover
programs 1, 2, 3 and 5. V is right about .NET flags and about nothing else.**

- G marks a region of a struct. It is best where packed and ordinary fields sit together (program 2) and
  for an outside format (program 3). It gives a flags value nothing to be compared or converted with, and its
  own report says the cure is "a whole packed type with extra braces, which is exploration 2's design".
- T marks the whole struct. It is best where the value is used whole: `==`, the number, an absent value for
  a bad number (programs 1 and 3). It needs a second type and a base struct for program 2, and it lets a
  growing enum move fields with no diagnostic.
- V adds no storage at all. Programs 1 and 4 run. It has nothing for programs 2, 3 and 5, and its own report
  says so first.

The proposal takes G's group as the one thing to write, and T's whole-value operations for a struct that is
nothing but its group. It takes G's written widths, T's rule that a bad number is absent, and V's advice to
leave .NET flags enums as they are.

## Program 1: permissions

```mist
// G                                        // T
public struct Permissions                   public struct Permissions : byte
{                                           {
    packed(byte) Bits                           public bool Read;
    {                                           public bool Write;
        public bool Read;                       public bool Execute;
        public bool Write;                  }
        public bool Execute;
    }                                       // V
}                                           public enum Permissions : bool[]
                                            {
                                                Read, Write, Execute,
                                                ReadWrite = [Permissions.Read, Permissions.Write]
                                            }
```

| Step | G | T | V |
|---|---|---|---|
| Turn one on or off | `p.Execute = true;` | the same | the same |
| Ask whether one is on | `p.Read` | the same | the same |
| A named combination | a `static readonly` preset | the same | a member with an array literal |
| All of a combination on | a method written by hand, one clause a field | the same | built in: `p.ReadWrite` |
| Compare two values | `p.Bits == q.Bits` | `p == q` | `p == q` |
| Print one | the type's name | `Read, Write` | `Read, Write`; `0` for nothing on |
| `switch` | property patterns | property patterns | member arms, and a guard for single flags |
| As a number | `p.Bits` | `(byte)p` | allowed in the rough version; the report proposes to refuse it |

**Best: V**, then T. V is the only one with a built-in "all of these". **Fails: G.** The group gives fields
and nothing for the whole value. In G and T the hand-written test goes wrong silently when a fourth flag is
added and the method is not touched.

What V costs: one member and every combination are one type, so a method cannot ask for exactly one
permission and a `switch` that names every member is not complete. A set enum is also a second kind of enum.

## Program 2: device state

```mist
// G                                        // T
public struct DeviceState                   public packed(ushort) struct DeviceBits
{                                           {
    packed(ushort)                              public bool Enabled;
    {                                           public bool Ready;
        public bool Enabled;                    public Priority Level;
        public bool Ready;                      public Mode State;
        public Priority Level : 3;          }
        public Mode State : 2;
    }                                       public struct Device : DeviceBits
                                            {
    public int ErrorCount;                      public int ErrorCount;
}                                           }
```

V has no syntax for it. Its report packs the struct by hand over a `ushort` field in four versions. The best
is 86 lines for four fields over a 31-line helper. Four slips in it build with no warning and print wrong
values, three of them one word or one number, and a fifth does the same in the hand-written header of
program 3.

**Best: G.** One declaration, and the braces show which fields share the two bytes. T works but needs a
second type, and flat names need a base struct, of which a struct has one. **Fails: V.**

Both G and T change one field and leave its neighbours, at the lowest and highest value of each width.

## Program 3: an outside format

```mist
// G                                        // T
public struct Header                        public struct Header : ushort
{                                           {
    packed(ushort) Word                         public Version Version;
    {                                           private Zero reserved;
        public Version Version : 4;             public Kind Kind;
        reserved 1;                             public byte Length;
        public Kind Kind : 3;               }
        public byte Length at 8;
    }
}
```

| | G | T | V |
|---|---|---|---|
| Read from a number | `Header.FromWord(n)`, an optional | `(Header)n`, an optional | a method written by hand |
| Write back | `h.Word` | `(ushort)h` | a method written by hand |
| An invalid kind | absent | absent | absent, by the hand-written check |
| The reserved bit set | a header; the bit is carried and written back | absent | absent, by the hand-written check |
| Where is each field | written: widths, `reserved`, `at` | counted by the reader; the report adds a comment | written twice, or once in the best version |

**Best: G for the declaration, T for the conversion.** G's group reads like the format's own table. T's cast
is how Mist already turns a number into an enum, and it needs no invented name such as `FromWord`. G's
`FromWord` also fails when the struct holds more than the group: it builds a whole struct from one group's
number and resets the rest. **Fails: V**, which can only do it by hand, where an overlapping position builds
with no warning, refuses a valid header and reads an invalid one.

The two disagree on the reserved bit. See "For the owner" in `requirements.md`, choice 4.

## Program 4: .NET flags

| | G | T | V |
|---|---|---|---|
| Clear read-only on a `FileAttributes` | by hand: number, optional struct, field, number, enum | by hand, the same five steps | `found.ReadOnly = false;` |
| A bit .NET has no name for | carried | carried, by a field written for every bit | carried |
| `AttributeTargets` in an attribute | no good answer: the argument must be a constant | the same | the array form, unchanged |
| Importing the enum as a packed struct | designed only | designed only; fails on names (`MIST0722`) | dropped: it loses unnamed bits |

**Best: V, by a distance.** It leaves the enum as .NET's type and reads one flag through a dot. That is 178
lines in the compiler and no new rule: the binder builds the same nodes as `found[FileAttributes.ReadOnly]`.
**Fail: G and T**, and both reports say so first. A .NET flags enum cannot become a packed struct without
losing either its identity at a call, its unnamed bits, or its combined members.

All three agree that the array form of `specs/flags-enums` does all of program 4 today.

## Program 5: many small records

| | G | T | V |
|---|---|---|---|
| A million device states | 2,000,024 bytes | 2,000,096 bytes | 2,000,024 by hand; not measured for its own design |
| Beside an `int` | 8,000,024 | not printed | 8,000,024 by hand |
| The same with ordinary fields | 12,000,024, with `int` in place of the enum and the range | 12,000,024, likewise | 24,000,184 with the enum field |
| `new T[3]` | allowed: clear storage is the default | allowed when the struct has a default; the array is filled with it | refused today for an ordinary struct (`MIST0225`) |
| Generic method, generic class, `List<T>` | work, no new rule | work, no new rule | work |
| A field whose type does not allow 0 | refused at the field, always | refused as for an ordinary field; a constructor rescues it, and then the array is refused | refused as today |
| A default that is not 0 | refused | works: `new Starts[2]` holds `Active` | as today |

**Best: T**, which keeps the defaults of ordinary fields, including an enum whose default member is not its
first. G is simpler and stricter. Both found the same thing: a packed struct can be made with `new T[n]`
where the same fields, unpacked, cannot. Each report flags that as a rule added without asking.

T's first rule called every packed struct stampable, and `new NoZero[2]` then held a value its type does not
admit. The proposal must not repeat that.

## Program 6: mistakes

| Mistake | G | T | V |
|---|---|---|---|
| Too many bits | refused at the field that crosses the end | refused at the first field that does not fit | cannot be written; by hand it is silent |
| A type with no fixed width | refused at each field | refused at each field | cannot be written |
| A reference to a packed field | `MIST0209`, worded for a property | `MIST0209`, worded for a packed field | `MIST0703` for a flag; nothing for automatic packing |
| An enum gains a member | refused where the number can be reached and the width is written | **nothing**: the field after it moves, and a stored 8 reads as another value | **nothing**: a stored number changes meaning |
| Two tasks write neighbours | **nothing**: a write is lost | **nothing**: a write is lost | **nothing**: a write is lost, today too with the array form |

**Best: G**, because a written width turns the growing enum into an error at the field. Nobody refuses the two
tasks. All three say the same about it: refusing it is a rule about what tasks may share, which is ownership
and borrowing, and those were off limits.

## How the code reads, and how much there is to learn

| | To learn | At the place of use |
|---|---|---|
| G | the `packed(type) { }` block; a field in it is not a storage location; a name exposes the number | exactly like a field |
| T | the struct names a number; a field's type decides its bits | exactly like a field |
| V | for flags, one sentence: a flags value has a `bool` for each member | the dot, beside the array form: two spellings of one operation |

G shows which fields share storage. T shows it only by the type. In T's kept spelling, `struct Permissions :
byte`, there is no word a newcomer can look up, and `:` means two things on a struct.

## How much of Mist each changes

Measured by each report on its own branch.

| | Files, lines | Grammar | Model | Rules | Emission |
|---|---|---|---|---|---|
| G | 17 files, 538 lines | one member form, no new keyword | a group; a packed field is a property with no storage | one new rule | one emitter |
| T | 19 files, 598 lines | three lines; the kept form adds no word | one fact on the struct; fields stay fields | one new rule, and three existing ones taught | one emitter, four hooks; one `ref` the emitter took by itself had to be found |
| V | 7 files, 178 lines | none | none | none | the set enum is emitted as an object, roughly |

G leans on the rules for properties: no `ref`, no assignment through a readonly local, patterns, object
initializers. T leans on the rules for fields, and then has to find every place the compiler takes a field's
address for its own purposes. G's way is the safer one, and the proposal follows it.

## What each cannot express

- **G:** whole-value operations on flags; a flags value as an attribute argument; a default other than clear
  storage; negative numbers; a packed struct inside a group.
- **T:** a .NET flags enum; two packed regions flattened into one struct; a field at a stated position; a
  width narrower than the type.
- **V:** a field wider than one answer; a stated size; a stated position; a reserved bit.

## The questions in section 6 of the owner's note

| # | Question | G | T | V | Proposal |
|---|---|---|---|---|---|
| 1 | Groups, a whole struct, or both | groups | whole struct | neither | groups; a struct that is only its group is used whole |
| 2 | Is the size always declared | yes | yes | never | yes |
| 3 | How a width is declared | the type; `: N` as a check, required when the number is exposed | the type; `: N` may widen | not at all | the type says what fits; `: N` is written wherever the type does not fix it |
| 4 | Offsets, gaps, signed fields, byte order | order, `reserved N`, `at N`; no signed fields; byte order outside | order only; a gap is a private field; signed fields work; byte order outside | avoided | order and `reserved N`; signed fields; byte order outside; `at N` proposed for later |
| 5 | Eligible types; invalid bits | `bool`, enums and ranges from 0; a bad number is absent | the same, with negatives and nested packed structs; a bad number is absent | yes-or-no only | `bool`, whole numbers, ranges, enums; a bad number is absent |
| 6 | References and borrows | none to a packed field | none to a packed field | a flag is not a variable | none to a packed field; no ownership rule changes |
| 7 | Compound updates, atomic writes | open | open | open | open; see choice 7 |
| 8 | Flags pleasant without a new kind | not achieved | partly | achieved, with a new kind of enum | on, off, test, compare; "all of these" stays a method |
| 9 | Imported .NET flags | designed only | not answered | answered: leave the enum alone | leave the enum alone; the member form proposed for later |
| 10 | What the C# backend can do | all that was built | all that was built | all of it for flags | all of it |

## Why each lost as the whole answer

**G** lost on program 1, the need that started the work. A group has no `==`, no number of its own without a
name, and `From<Name>` breaks when the struct holds anything else. Its fix for clear-storage defaults also
refuses an enum whose default member is not 0, which an ordinary field accepts.

**T** lost on program 2 and on mistakes. Two declarations and a base struct stand where G has one struct. Its
positions depend on other types and move silently. Both its spellings cost something: `: byte` reuses the base
clause, and `packed(byte) struct` reserved the word in the rough version.

**V** lost on programs 2, 3 and 5, by its own account. It also showed, with programs, why a declared layout is
worth having at all: by hand the size and the positions can be had today, and what cannot be had is the
compiler checking that no two fields share bits, that a width holds its type, and that the fields fit.

## What the proposal takes from each

| From | Taken | Left |
|---|---|---|
| G | the group as the one construct; `reserved N`; written widths; the packed field as a member with no storage of its own; "no word is reserved" | the named group and `From<Name>`; `at N` (later); carried reserved bits; "clear storage only" defaults |
| T | `==` and the casts for a struct that is one number; a bad number is absent; bits no field owns must be 0; signed fields; defaults that are not 0 | the type-level spelling (proposed for later as a short form); widths from types alone; text; nested packed structs (later) |
| V | .NET flags enums stay .NET's; the member form as the next step for them; the list of slips a declared layout exists to catch | the set enum; automatic packing |

## Limits of this comparison

- Sizes are each exploration's own measurement on its own compiler. The reruns printed the same numbers.
- The two-tasks programs depend on timing. One run each lost a write; a run that loses none is possible.
- "Files, lines" counts rough code with no tests, so it ranks the designs and does not predict the real cost.
