# Implementation Plan

Carbonek project MIST is the record of this work; this list is the spec's own breakdown, not a queue.

The work is in four pieces. Each lands on `capacity/packed-types` with its tests, and leaves every program that compiles
today compiling and printing the same, apart from those the requirements and the design name.

| Piece | Needs |
|---|---|
| 1. Bitwise operators and patterns | -- |
| 2. Enums stored in place, and stampable enums, ranges and newtypes | -- |
| 3. Packed structs and groups | 2 |
| 4. Packed enums and .NET flags enums | 1, 2, 3 |

- [x] 1. Bitwise operators and patterns (MIST-4393)
  - The operators of [bitwise-operators](../bitwise-operators/requirements.md) over whole numbers.
  - `== m` as a pattern, and an `_` arm after arms that already cover every value.
  - _Requirements: 9.7 for types other than a Packed_Enum; bitwise-operators; "Specs That Change", rows pattern-matching
    and switch-expressions 7_

- [x] 2. Enums stored in place, and stampable enums, ranges and newtypes (MIST-4394)
  - [x] 2.1 Store every enum as a small number, with the `default` member as 0.
  - [x] 2.2 Keep what a program can see: text, equality, `is` and `switch`, numbers and casts, keys, unions, optionals,
    generics, extension methods, attributes, the order static values are set up in, JSON, `Interlocked` and `Object`.
  - [x] 2.3 Admit an enum with a `default` member, a refinement that holds the default, and a newtype of a stampable type.
  - [x] 2.4 Extend the `StampableTypes` sample and the stampability chapter of the book.
  - _Requirements: 2.4, 2.5, 3.5; "Specs That Change", rows stampability and enums 9_

- [x] 3. Packed structs and groups (MIST-4395)
  - `packed struct`, `packed(N)`, groups and skipped bits; layout, reading and writing a Component, references to one,
    conversion to and from a number, and comparison.
  - _Requirements: 1, 2.1 to 2.3 for structs, 3.1 to 3.4, 4 to 8_

- [x] 4. Packed enums and .NET flags enums (MIST-4396)
  - `packed enum`, its operators, `is`, backing types and Lengths; .NET flags enums used as packed enums, which makes
    them stampable; the bracket form removed.
  - The `PackedTypes` sample and the book's chapter.
  - _Requirements: 2.3 for enums, 9 to 14; "Specs That Change", the other rows_
