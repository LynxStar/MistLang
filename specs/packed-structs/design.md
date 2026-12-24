# Design Document

## Overview

Everything here is a **proposal**, as `requirements.md` is. What a program gets is there. This document says
how the compiler is arranged to give it. Names are suggestions, except where they name existing code.

A struct with a packed group stays a `StructType`. The model gains the group, and three small facts follow
from it:

```
packed(ushort) { ... } ──builder──▶ PackedGroup ──▶ PackedLayout ──▶ Stage 5 (refusals)
                                        │                 └────────▶ emitter (shifts and masks)
                                        └──▶ binder (==, casts)
```

- **The group** is one hidden field of the storage type, and one member for each packed field.
- **The layout**, where each field sits and which numbers are values of it, is computed once from the group
  and read by both Stage 5 and the emitter, so the two cannot disagree.
- **Only the emitter knows C#.** The frontend and Stage 5 speak of fields, widths and storage. A later
  backend may store a group any way that keeps the requirements.

## The Model

### The group

`StructType` gains `PackedGroups`, a list of `PackedGroup`:

| Member | Meaning |
|---|---|
| `Storage` | a private `Field` of the storage type, in the struct's field list, which no name in source reaches |
| `Entries` | in the order written: a packed field with its written width, or a count of reserved bits |

Because the storage is an ordinary field, everything that asks what a struct stores already has the right
answer: a struct with a `packed(ushort)` group stores a `ushort`. Copying, cloning, stamping an array,
flattening a base struct into a derived one and judging stampability read that field and need no change.

### The packed field

A packed field is a `Property` whose `Packed` names its entry. Its accessors are automatic, so every rule
that judges a read or a write treats it as stored state of its type: purity, readonly contexts, initializers,
flow. It has **no backing storage of its own**: `Property.HasBackingStorage` is false for it, so no rule
and no lowering counts it as storage a second time.

It is not a `Field` for one reason. The compiler takes the address of a field in many places for its own
purposes, in lowering as well as in Stage 5, and a packed field has no address. Exploration 2 kept fields
as fields and had to find such places one at a time. Every one of them already does the right thing for a
property: one read, one write, no reference.

Diagnostics and the specification still say "packed field". `MIST0209` names it so.

### `PackedLayout`

One class, in `ProgramAnalysis/Packed/`, turns a group into slots. It needs no scope and no syntax, so it is
proven at Tier 1.

| Per field | Meaning |
|---|---|
| offset, width | from the entries before it and its own written or needed width |
| kind | `bool`, whole number, or enum |
| signed | the type admits a value below 0 |
| admitted | the ranges of numbers that are values of the type; for an enum, its members' numbers |
| default | the number of the field's default, from its initializer or its type |

and for the group: the bits its storage has, the bits its entries take, and its refusals, each with the
entry it is about. The admitted ranges of a refinement come from `Refinements/`, the one home of what a
predicate admits.

### A struct that is only its group

`PackedGroups.OnlyGroup(type)` answers the group of a Group_Only_Struct and null for every other type: one
group, no other instance field, no stored property, no base struct. The binder asks it for `==` and for the
casts; the emitter asks it for the same two.

## Grammar

One member form and its two entries. No token is added, so no word is reserved:

```
PackedGroupDeclaration = word:IDENTIFIER ( storage:TypeReference ) { entries:PackedEntry* }
PackedEntry            = modifiers type name (: bits)? (= initializer)? ;      as PackedField
                       | word:IDENTIFIER count:INTEGER_LITERAL ;               as PackedGap
```

The builder checks that the first word is `packed` and the gap's word is `reserved`, and reports the right
spelling otherwise. No existing member starts with a name, a parenthesized type and a brace, so no program
that parses today parses differently. The pretty printer learns the form.

## Binding

| Expression | Change |
|---|---|
| `d.Level`, `d.Level = 3`, `new T { Level = 3 }`, `d is { Level: 3 }` | none: a property |
| `a == b`, `a != b` | `OperatorAdmissibility` admits two operands of one Group_Only_Struct, after a declared operator is looked for |
| `(ushort)h` | a built-in explicit conversion from a Group_Only_Struct to its storage type |
| `(Header)n` | a built-in explicit conversion whose type is `Header?`, as the cast to an enum is |

Nothing else binds differently.

## Stage 5

One new rule, `PackedGroupAnalyzer`, reports what the layout refuses and what the declaration may not hold.
Each decision is a function over the group that a Tier 1 test calls directly.

`StorageLocations` gains one row, so that a reference to a packed field is refused with wording of its own.

`CastAnalyzer` admits the two conversions.

Stampability needs no change: the group's storage is a field of a whole number type.

**Why a missing default is refused even with a constructor.** The backend may leave new storage clear. Clear
storage has to be a value of every packed field, or `new T[n]` would hold a value its type does not admit;
exploration 2 met exactly that. Requiring a default for every packed field makes it so, with no rule about
which structs may be array elements.

## Emission

A group is its storage field. A packed field is a C# property over it:

| Mist | C# |
|---|---|
| `packed(ushort) { ... }` | `private ushort` field |
| `public bool Ready;` at bit 1 | `public bool Ready { readonly get => ((storage >> 1) & 1) != 0; set => storage = (storage & ~mask) \| (bits << 1); }` |
| a whole number field | the bits, sign-extended when the type is signed |
| an enum field | the member with that number |
| `a == b` | compares the two storage fields |
| `(ushort)h` | the storage, with the defaults put back (below) |
| `(Header)n` | a generated check of every field's bits and of the reserved bits, then the storage |

**Clear storage is the default.** A field whose default is not 0 is stored as the difference from its
default: its bits exclusive-or the default's bits. Clear storage then means "every field at its default", so
`new T()`, `new T[n]`, a nested struct field and C#'s own `default` all hold the right value with no code at
all, and an array of a million is one allocation. A field whose default is 0, which is nearly every field,
is stored as it is. The two conversions apply the same exclusive-or, so the Number is always the layout's
number and never shows this.

This is why a packed field's initializer must be a constant (Requirement 5.2).

**Measured sizes** go here once the first version runs: a million of a group alone, and beside an `int`.

## Alternatives Considered

See `comparison.md` for the three explorations. Within this design:

**Named groups**, `packed(ushort) Word { ... }`, with the number read as `h.Word`. It reaches the number of a
group in a struct that holds more. The way back, `Header.FromWord(n)`, needs an invented name and resets the
rest of the struct. A program that needs a group's number can give the group a struct of its own.

**Widths from types alone.** Choice 3 in `requirements.md`.

**Carried reserved bits.** Choice 4.

**A packed field as a field in the model.** Above, under "The packed field".

**A packed field with accessors written in Mist.** The group could lower to ordinary Mist properties over a
`ushort` field. Mist has no shifts or masks, exploration 3 showed the arithmetic form costs a `switch` arm
for each value, and the layout would be invisible to Stage 5 again.

**Text built in.** Exploration 2 printed `Read, Write`. A struct's text is the same question for every
struct, and a `ToString` method on a struct does not change what it prints today.

## Conflicts Found Between Existing Records

| Records | Conflict | This document |
|---|---|---|
| stampability Non-Goals and Requirement 5.5 here | that spec does not admit refinements and enums; a group of them can be an array element | no conflict in the rule: the group's storage is a whole number, which that spec accepts. The effect is new and is choice 5 |
| definite-assignment 4.1b and the emission above | a stamp that is not zero is replicated into every slot | a group's default is always clear storage, so nothing is replicated for it |
| defaultability 2 and Requirement 5.3 here | a field with no default may be assigned by every constructor instead | a packed field may not; stated as a difference |

## Edits Other Documents Will Need

Made when the owner accepts the design, not before.

| Document | Edit |
|---|---|
| stampability, Requirement 2 | a packed group is storage of its storage type |
| defaultability, Requirement 2 | a packed field always has a default |
| struct-inheritance | a group is inherited with its fields |
| cast-operators | the two built-in conversions of a Group_Only_Struct |
| ref-parameters | a packed field is not a storage location |
| the book | a chapter; not in this version |

## Diagnostics

Numbers from `MIST0730`; no other branch uses that block. A task that adds one also adds its row to the
book's diagnostics reference, which is generated.

| Error | Stage | Example text |
|---|---|---|
| not a group | frontend | `'pack(...) { ... }' is not a member. A group of fields that share storage is written 'packed(type) { ... }'.` |
| not `reserved` | frontend | `'gap 3;' is not a packed field. Bits that no field takes are written 'reserved 3;'.` |
| group outside a struct | Stage 5 | `A packed group belongs in a struct, and 'Holder' is a class.` |
| storage is not a whole number | Stage 5 | `'double' cannot hold a packed group. Its storage is one of byte, sbyte, ushort, short, uint, int, ulong or long.` |
| a modifier a packed field cannot take | Stage 5 | `Packed field 'Count' cannot be static: a packed group is part of each value.` |
| no fixed width | Stage 5 | `Packed field 'Name' has type 'string', which has no fixed number of bits. A packed field is a bool, a whole number, a whole number with a range, or an enum of whole numbers.` |
| width not written | Stage 5 | `Packed field 'State' has type 'Mode', which needs 2 bits today and may grow. Write its width: 'Mode State : 2;'.` |
| width too small | Stage 5 | `Packed field 'State' is written as 2 bits and its type 'Mode' needs 3.` |
| does not fit | Stage 5 | `This packed group needs 17 bits and 'ushort' has 16. 'Length' would take bits 9 to 16.` |
| no default | Stage 5 | `Packed field 'Row' has no default: its type 'Slot' does not admit 0. Give it an initializer, such as 'Slot Row : 4 = 1;'.` |
| initializer is not a constant | Stage 5 | `The initializer of packed field 'Level' must be a literal or an enum member.` |
| a reference to a packed field | Stage 5 | today's `MIST0209`, saying `packed field 'Enabled', which shares its storage with the other fields of its group` |

## Testing Strategy

| What | Tier | Where |
|---|---|---|
| `PackedLayout`: offsets, needed widths at every boundary, signed ranges, enums, 64 bits, each refusal | 1 | `ProgramAnalysis/Packed/` tests over hand-built types |
| the default's number, with and without an initializer | 1 | the same |
| which numbers are values: each kind, reserved bits, the highest bit | 1 | the same |
| `OnlyGroup`: one group, two groups, an extra field, a stored property, a base | 1 | over hand-built structs |
| `==` and the casts admitted and refused | 1 | `OperatorAdmissibility` and the cast decision, over hand-built types |
| the reference refusal's wording | 1 | `StorageLocations` over a hand-built access |
| the declaration rules: class, modifiers, misspelled words | 2 | the builder over a parsed member, with a stub provider |
| the grammar: the form parses, prints and parses again; `packed` and `reserved` stay names | 2 | parser tests |
| slot arithmetic: read, write, neighbours kept, at the lowest, highest and boundary values of every width from 1 to 64 and at every offset | 1 | `PackedSlot`, by property test; the compiler uses the same functions to compute a group's default bits |
| the emitted text of an accessor and of each conversion, for each kind of field | 1 | the emitter's function of a slot, compared with expected C# text |
| the whole feature, running | 6 | the one `AllFeaturesV2` baseline, through the `PackedStructs` sample |

"Changing one field leaves its neighbours" is proven twice. The masks and shifts are one function of a slot,
driven by a property test over every width and offset with no compiler involved. The emitter prints those
same constants, and the sample then runs them: it sets every packed field of one group to its lowest and
highest value and prints the neighbours.

No Tier 3, 4 or 5 test is asked for.
