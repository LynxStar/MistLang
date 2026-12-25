# Operators

Whole numbers support `&` (bitwise and), `|` (bitwise or), `^` (exclusive or), `~` (complement), `<<` and `>>`. Boolean expressions use `&&`, `||` and `!`. Ordinary enums cannot be bitwise operands; their underlying numbers do not convert implicitly for these operators.

The binary bitwise result has the type addition gives the operands. A fitting constant takes the other operand's type, so masking a `byte` with `0x0F` produces a `byte`. Complement preserves its operand's width, including when a constant takes a contextual type. The compound forms `&=`, `|=`, `^=`, `<<=` and `>>=` evaluate their target once.

A shift preserves the left operand's type and drops bits that leave that width. A right shift fills with zero for unsigned numbers and with the sign for signed numbers. The count must be proved between zero and one less than that width. An unbounded count is a compile-time error; masking an `int` count with 31 proves the required range.

From tighter to looser, precedence is addition and subtraction, shifts, `&`, `^`, `|`, comparisons, then Boolean operators. Thus `flags & 1 == 1` compares the masked value with one.

A mask bounded from zero to `k` proves that `x & mask` is also between zero and `k`, whichever side holds the mask. Right-shifting a nonnegative bounded value by a constant reduces its upper bound. Constant operands produce a constant result, including in enum member values. Other bitwise results carry only their type's bounds.

{{#tabs }}
{{#tab name="Mist" }}
```mist
{{#include ../../snippets/basics/operators/bitwise.mist}}
```
{{#endtab }}
{{#tab name="Emitted C#" }}
```csharp
{{#include ../../snippets/basics/operators/bitwise.cs}}
```
{{#endtab }}
{{#endtabs }}

`|` still joins types in type positions. Parenthesize a bitwise-or value used as a pattern bound to distinguish it from that separator. Prefix `^1` still counts from the end of a sequence, and adjacent `>>` still closes nested generic types in a type position.

The exact pattern `== constant` works in `is`, switch arms and combinations with `and`, `or` and `not`. For ordinary types it matches the same values as the constant alone. It does not introduce equality bounds on types: `int == 5` is an error. A final `_` or `var` arm is accepted even after complete coverage, including over a Boolean or in generic code. An unguarded catch-all still makes following arms errors.
