# Bitwise and Shift Operators

## Introduction

Mist has no bitwise operators today: `a & b`, `a | b`, `~a` and `a << 2` are all syntax errors. This document
adds them for whole numbers.

```mist
int flags = 5;
int low = flags & 1;
int both = flags | 2;
int moved = 1 << 3;
```

`low` is 1, `both` is 7 and `moved` is 8.

[Packed types](../packed-types/requirements.md) uses the same operators on flags. The two can be built
separately, whole numbers first.

> **Status: draft for the owner to read. Nothing here is implemented.** The owner's words, 2026-12-24: "I still
> think having the full bitwise operators are useful for Mist for other types of math." The rules below are
> this draft's.

### Details worth a look

1. `a & b == c` means `(a & b) == c`. In C# it means `a & (b == c)`, which is almost never wanted (Requirement 3).
2. A shift by more than the number has bits is refused when the program is compiled. In C#, `1 << 32` is 1
   (Requirement 2).

## Requirements

### Requirement 1: The Operators

#### Acceptance Criteria

1. `a & b`, `a | b`, `a ^ b` and `~a` SHALL apply to every whole number type.
2. THE result type of `&`, `|` and `^` SHALL be the one `+` gives for the same operands, and the result type of
   `~` SHALL be its operand's. A `byte & byte` is a `byte`, and `~` on a `byte` is a `byte`.
3. `a << n` and `a >> n` SHALL have the type of `a`. Bits shifted out SHALL be dropped. `>>` SHALL fill with 0
   for an unsigned type and with the sign for a signed one.
4. `&=`, `|=`, `^=`, `<<=` and `>>=` SHALL work wherever `+=` does.
5. IF an operand is not a whole number, THEN THE Compiler SHALL report an error at it. `bool` SHALL keep `&&`,
   `||` and `!` and gain none of these.

### Requirement 2: How Far a Shift Goes

```mist
int Pick(int bits, int n)
{
    return bits >> (n & 31);
}
```

#### Acceptance Criteria

1. THE right side of a shift SHALL be a whole number from 0 to one less than the bits of the left side: 0 to 31
   for an `int`. IF the Compiler cannot prove it, THEN it SHALL report the error it reports for any value that
   may fall outside a range.

### Requirement 3: Precedence

#### Acceptance Criteria

1. From tightest to loosest, these operators SHALL come after `+` and `-` in this order: `<<` and `>>`, `&`,
   `^`, `|`. All of them SHALL bind tighter than `==`, `<`, `is` and the other comparisons.

### Requirement 4: What Is Known About a Result

#### Acceptance Criteria

1. WHERE `b` is known to be from 0 to `k`, `a & b` SHALL be known to be from 0 to `k`. So `x & 7` is accepted
   where `int >= 0 and < 8` is expected.
2. WHERE both sides are constants, the result SHALL be a constant.
3. Nothing else SHALL be known about a result beyond its type.

### Requirement 5: Constants in Enums

#### Acceptance Criteria

1. An enum member's value MAY be a constant built with these operators: `Execute = 1 << 3`.

### Requirement 6: What Stays the Same

#### Acceptance Criteria

1. `|` between types SHALL stay a union, in a declaration, in a type argument and after `is`.
2. `^1` in an index or a range SHALL stay "from the end".
3. `List<List<int>>` SHALL keep closing both types.
4. Every program that compiles today SHALL compile and print the same.

### Requirement 7: Sample and Book

#### Acceptance Criteria

1. A sample named `BitwiseOperators` SHALL demonstrate Requirements 1 to 5 with labelled output and SHALL be
   part of `AllFeaturesV2`. THE book's operator chapter SHALL cover them.

## Not Covered

- `>>>`. Convert to the unsigned type and use `>>`.
- Declaring these operators on a type of your own.
- Floating-point numbers.
