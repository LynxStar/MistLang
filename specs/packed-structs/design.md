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

`ConcreteType` gains `PackedGroups`, a list of `PackedGroup`. It is on the type that structs and classes
share, so that a group written in a class is modelled too and Stage 5 can refuse it there:

| Member | Meaning |
|---|---|
| `Storage` | a private `Field` of the storage type, in the struct's field list, which no name in source reaches. Its name starts with `ǀ`, a letter that C# accepts and a Mist name cannot hold, then the group's position and the struct's whole name: namespace, outer types and number of type parameters. A derived struct holds its base's storage beside its own, so two structs must never share the name, and a field the program declares must never meet it |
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

The specification and the new diagnostics say "packed field", and `MIST0209` names it so. Four older rules
that fire on a property keep their wording for it: `MIST0210`, `MIST0254`, `MIST0259` and `MIST0168`
(`requirements.md`, "Not Covered").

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
predicate admits. Its sets end at the largest `long`, where "at most that number" and "no upper bound" read
alike. So a range over `ulong` is read by `PackedUnsigned`, with the same set algebra and every number moved
down by 2^63, which keeps the order and loses no number. A default is read as a number of any size for the
same reason.

### A struct that is only its group

`PackedGroups.OnlyGroup(type)` answers the group of a Group_Only_Struct and null for every other type: one
group, no other instance field, no stored property, no base struct, not a `ref struct`. Two decisions rest on
it and nothing else does: `CompareAsNumbers(left, right)` and `Conversion(operand, target)`. The binder, Stage 5
and the emitter all ask those two, so they cannot disagree about which struct is one number.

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

Nothing else binds differently. A cast operator or an `==` that the struct declares is found first, as it is
for every type, so a struct keeps the last word about its own conversions.

## Stage 5

One new rule, `PackedGroupAnalyzer`, reports what the layout refuses and what the declaration may not hold.
Each decision is a function over the group that a Tier 1 test calls directly.

`StorageLocations` gains two rows, one for each way a member is named, so that a reference to a packed field
is refused with wording of its own.

`CastAnalyzer` admits the two conversions. A number that the storage type would not take is refused there
with a diagnostic of its own, `MIST0743`, which names the storage type.

A `readonly struct` that inherits a group is refused at the struct, as one that declares a group is refused at
the group. Building showed the need: without it the mistake reached the C# compiler.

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
| an enum field | the member with that number, through the conversion the enum already has from its number |
| `a == b` | the two Numbers compared where the comparison is written, and only where the binder selected no declared operator. The struct holds no C# `==` of its own, so the C# compiler never chooses between it and an `==` the struct declares over `object`, an optional or a union |
| `(ushort)h` | a hidden method of the struct: the storage, with the defaults put back (below). Its name and the next one's start with `ǀ`, as the storage's does, so no member the program declares meets them |
| `(Header)n` | a hidden static method: a check of the reserved bits and of every field whose width holds a pattern that is no value, then the storage |

The check of a field is written over its bits, never over its value, so one form serves every kind:
`((bits >> 5) & 0x7) is not (<= 0x4)` for a 3-bit enum of five members. `PackedField.Patterns` gives the runs
of bits that are values, and a Tier 1 test holds the emitted check to `PackedLayout.Admits` for every number
of a 16-bit group.

**Places that took an automatic property for storage.** A packed field has automatic accessors and no storage
of its own, so five places in the backend learn the difference, each by one condition:
`PropertyEmitter` (hands the property to `PackedEmitter`), `StructAncestorFactory.HoldsState`,
`UnsafeReach.IsAuto`, `CloneCopyEmitter.AutoProperties` and `ConstructionLowering.TracksPropertyStorage`.
In the frontend `TypeMemberLookup` hides the storage field from names in source.

**Clear storage is the default.** A field whose default is not 0 is stored as the difference from its
default: its bits exclusive-or the default's bits. Clear storage then means "every field at its default", so
`new T()`, `new T[n]`, a nested struct field and C#'s own `default` all hold the right value with no code at
all, and an array of a million is one allocation. A field whose default is 0, which is nearly every field,
is stored as it is. The two conversions apply the same exclusive-or, so the Number is always the layout's
number and never shows this.

This is why a packed field's initializer must be a constant (Requirement 5.2).

**Measured sizes.** Bytes allocated for an array of a million, measured with the first version:

| Element | Bytes |
|---|---|
| a struct that is one `packed(ushort)` group of two `bool`s, a 3-bit range and a 2-bit enum | 2,000,024 |
| the same group beside an `int` | 8,000,024 |
| the same four fields unpacked, beside nothing | 12,000,024 |

Beside an `int` the group's two bytes are padded to four. These are the C# backend's numbers and no
requirement promises them.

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

| Number | Error | Stage | Example text |
|---|---|---|---|
| `MIST0730` | not a group | frontend | `'pack(...) { ... }' is not a member. A group of fields that share storage is written 'packed(type) { ... }', and a constructor names each of its parameters.` |
| `MIST0731` | not `reserved` | frontend | `'gap 3;' is not a packed field. Bits that no field takes are written 'reserved 3;'.` |
| `MIST0732` | group outside a struct | Stage 5 | `A packed group belongs in a struct, and 'Holder' is a class.` |
| `MIST0733` | group in a `readonly struct`, declared or inherited | Stage 5 | `A packed group cannot be in readonly struct 'Fixed'. A packed field is written by storing its whole group, and a readonly struct stores nothing after it is made.` At the group, or at the struct that inherits it |
| `MIST0734` | storage is not a whole number | Stage 5 | `'double' cannot hold a packed group. Its storage is one of byte, sbyte, ushort, short, uint, int, ulong or long.` |
| `MIST0735` | a modifier a packed field cannot take | Stage 5 | `Packed field 'Last' cannot be 'static'. A packed field takes 'public', 'private', 'protected' or 'internal' and no other modifier.` |
| `MIST0736` | no fixed width | Stage 5 | `Packed field 'Name' has type 'string', which has no fixed number of bits. A packed field is a bool, a whole number, a whole number with a range, or an enum of whole numbers declared in Mist.` |
| `MIST0737` | width not written | Stage 5 | `Packed field 'State' has type 'Mode', which needs 2 bits today and may grow. Write its width: 'Mode State : 2;'.` |
| `MIST0738` | width too small | Stage 5 | `Packed field 'Count' is written as 4 bits and its type 'int' needs 32.` |
| `MIST0739` | width or `reserved` count outside 1 to 64 | Stage 5 | `The number of bits of packed field 'Flag' must be a whole number from 1 to 64.` |
| `MIST0740` | does not fit | Stage 5 | `This packed group needs 9 bits and 'byte' has 8. 'Last' would take bits 8 to 8.` |
| `MIST0741` | no default | Stage 5 | `Packed field 'Which' has no default: its type 'Bare' marks no member 'default'. Give it an initializer, such as 'Bare Which : 1 = Bare.One;'.` |
| `MIST0742` | initializer is not a constant | Stage 5 | `The initializer of packed field 'Computed' must be a literal, a negated literal or an enum member.` |
| `MIST0743` | a number the storage type would not take | Stage 5 | `Cannot cast 'int' to 'Header'. 'Header' is one packed group, so a cast to it takes a number of its storage type 'ushort', and 'int' does not convert to 'ushort' implicitly. Cast the number to 'ushort' first.` |
| `MIST0209` | a reference to a packed field | Stage 5 | today's diagnostic, saying `packed field 'Enabled', which shares its storage with the other fields of its group` |

The two frontend errors are the only ones that need the words as written. Every other rule is judged in
Stage 5 over the model: a group in a class, a modifier and a storage type are recorded by the builder and
refused there, so each is a decision a Tier 1 test calls.

## Testing Strategy

| What | Tier | Where |
|---|---|---|
| `PackedLayout`: offsets, needed widths at every boundary, signed ranges, enums, 64 bits, each refusal | 1 | `ProgramAnalysis/Packed/` tests over hand-built types |
| the default's number, with and without an initializer | 1 | the same |
| which numbers are values: each kind, reserved bits, the highest bit | 1 | the same |
| `OnlyGroup`: one group, two groups, an extra field, a stored property, a base, a `ref struct`, a class | 1 | over hand-built structs |
| `==` and the casts admitted and refused | 1 | `OperatorAdmissibility` and the cast decision, over hand-built types |
| the reference refusal's wording | 1 | `StorageLocations` over a hand-built access |
| the declaration rules: a class, a `readonly struct`, modifiers | 1 | the analyzer's decision over a hand-built group |
| each refusal reported once, at its place, with its text | 2 | the analyzer run over a hand-built declaration |
| the misspelled words; what the builder makes of a group | 2 | the builder over hand-built syntax nodes, with a stub provider |
| the storage's name: never shared by two structs or two groups, never one a source can write | 1 | `PackedGroupBuilder.StorageName` |
| a range over `ulong` on either side of the largest `long`, through nested refinements | 1 | `PackedLayout` over hand-built refinements |
| which comparisons are written as two Numbers: those the binder gave no operator, over one Group_Only_Struct | 1 | `PackedEmitter.Compares` over hand-built comparisons |
| the comparison as written, alone and inside a larger condition; a selected operator written as itself | 2 | `BodyEmitter.Render` over hand-built expressions |
| the grammar: the form parses, prints and parses again; `packed` and `reserved` stay names | 2 | parser tests |
| slot arithmetic: read, write, neighbours kept, at the lowest, highest and boundary values of every width from 1 to 64 and at every offset | 1 | `PackedSlot`, by property test; the compiler uses the same functions to compute a group's default bits |
| the emitted text of an accessor and of each conversion, for each kind of field | 1 | the emitter's function of a slot, compared with expected C# text |
| what the emitted check refuses is what the layout refuses, for every number of a 16-bit group | 1 | the same |
| the whole feature, running | 6 | the one `AllFeaturesV2` baseline, through the `PackedStructs` sample |

"Changing one field leaves its neighbours" is proven twice. The masks and shifts are one function of a slot,
driven by a property test over every width and offset with no compiler involved. The emitter prints those
same constants, and the sample then runs them: it sets every packed field of one group to its lowest and
highest value and prints the neighbours.

No Tier 3, 4 or 5 test is asked for.
