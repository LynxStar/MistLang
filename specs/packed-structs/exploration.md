# Packed Structs: Exploration Guide

The owner wants a better answer than the flags workaround Mist has today, and thinks it may be a struct
whose fields share compact storage. `owner-note.md` holds the idea. In the owner's words (2026-12-23):
"That brief is not authoritative it was an idea to explore. So designing it and exploring the space should
be part of it." Nothing in the note, and nothing below, is a decision.

Three explorations each build a rough working version of a different design and try it on the programs below.
A fourth job compares them, writes the design and builds it.

## Example programs

Every exploration writes the same programs in its own syntax. They are stated as intent on purpose.

1. **Permissions.** Read, write and execute, each on or off, with a named combination for read and write.
   Turn one on, turn one off, ask whether one is on, ask whether all of a combination are on, compare two
   values, print one, use one in a `switch`.
2. **Device state.** On or off, ready or not, a priority from 0 to 7 and a mode with three members, in two
   bytes, beside an ordinary `int` error count.
3. **An outside format.** A 16-bit header word that somebody else defined: a 4-bit version, one reserved bit,
   a 3-bit kind of which five values are valid, an 8-bit length. Read it from a number, change the length,
   write it back. Then a number with an invalid kind, and one with the reserved bit set.
4. **.NET flags.** Take `FileAttributes` from `File.GetAttributes`, clear read-only, pass it back, with a bit
   on that .NET has no name for. Use `AttributeTargets` in an attribute. Compare with the array form that
   `specs/flags-enums` gives today.
5. **Many small records.** An array of a million device states: its size in memory, `new T[3]`, a generic
   method and a generic container over it, and a field whose type does not allow 0.
6. **Mistakes.** Too many bits for the storage, a field type with no fixed width, a reference to a packed
   field, an enum that gains a member and moves the fields after it, two tasks that write neighbouring fields.

## What to compare

- How the code reads to someone who has never seen the feature, and how much there is to learn.
- What the compiler says about each mistake in program 6.
- How much of Mist it changes: grammar, model, rules, emission. Which existing rules it can lean on.
- What it cannot express, and what it makes easy to get wrong.
- The questions in section 6 of the owner's note. Say which ones the design answers, which it avoids, and
  which stay open.

## One candidate

This one was shown to the owner, who liked it enough to start the work. It is a candidate like the others.

```text
public struct DeviceState
{
    packed(ushort)
    {
        public bool Enabled;
        public bool Ready;
        public Priority Level;   // int >= 0 and < 8, so 3 bits
        public Mode State;       // three members, so 2 bits
    }

    public int ErrorCount;
}
```

Its ideas: widths come from the field types; fields fill from the lowest bit; a packed field acts like a
property, so it cannot be passed by reference and no ownership rule changes; a struct that is only one group
converts to its number, and a number converts back to an optional.

## Facts measured at `d3b4124c2`

- Fields with refined types, object initializers that set some of the fields, `public static readonly` presets
  and enum fields with a default work on structs.
- A `ref` to a struct's field works. A `ref` to a struct's property is refused with `MIST0209`.
- `==` on two structs is `MIST0200`, and a struct has no `Equals` (`MIST0301`).
- The lexer has no `&` (`MIST0120`).
