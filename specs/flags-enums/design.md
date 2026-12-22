# Design Document

## Overview

A flags enum stays an `EnumType`. The model gains one fact about it, two expressions and one form of
`foreach`; Stage 5 learns that such an enum has more values than members; the emitter writes a number.

```
 flags enum Access { ... }  ──EnumTypeBuilder──┐
                                               ├──▶ EnumType.IsFlags ──▶ binder, Stage 5, emitter
 [Flags] FileAttributes     ──EnumProjector────┘
```

Only two places know .NET or C#. `EnumProjector`, in the ambient provider, turns .NET's mark into
`IsFlags`. The emitter turns `IsFlags` into C#. Nothing between them looks for an attribute, and nothing in
the frontend or Stage 5 mentions one.

This document is a proposal. Names below are suggestions, except where they name existing code.

## The Model

### The fact

`EnumType` and its public contract `IEnumType` gain `bool IsFlags`.

- `EnumProjector` sets it when the .NET metadata carries `System.FlagsAttribute`.
- `EnumTypeBuilder` sets it when the declaration has the word `flags`.

Today `BodyEmitter` asks the same question by searching the projected enum's attributes for
`System.FlagsAttribute` when it emits a cast. That search is deleted and the cast reads `IsFlags`.

### Member shapes

One small class, `FlagSet`, answers every question about members, over member values as unsigned 64-bit
patterns:

| Question | Used by |
|---|---|
| which flags are on in any member | casts, completeness |
| the Flag_Members, lowest flag first, one per flag | `foreach`, completeness |
| is this member an Empty_Member | the refusals of Requirements 6.4 and 7.4 |
| which flags of a member have no Flag_Member | declaration check |
| the next unused flag for a type | member values |

It is a function of the member values and the underlying type. It needs no scope, no provider and no syntax,
so all of it is proven at Tier 1.

### Expressions

- **Building.** `FlagsLiteralExpression(elements)` of type E. It is not an `ArrayLiteralExpression` with an odd
  type: every rule that reads an array literal today assumes storage is created.
- **Reading.** `FlagReadExpression(receiver, flags)` of type `bool`. It is not an `IndexExpression`, whose
  readers assume an indexer or an element of storage.
- **Writing.** `FlagWriteExpression(target, flags, value)`. It has the shape of `CompoundAssignmentExpression`:
  the target is found once, read, and written. Everything that judges a compound assignment's target
  (readonly, setters, borrowed values, purity, definite assignment, what is known about the variable's
  value) judges this one by the same routine. That is what makes Requirement 7.3 "exactly where
  `x = [x, m]` is accepted" hold without a second list of cases.
- **Looping.** `ForEachStatement` records that its source is a Flags_Enum. `EnumerableElement` answers E for
  the element type and stays silent about `IEnumerable`.

Each new expression kind has to be added to the body walkers. `BodyWalkerCoverageTest` fails when one is not.

## Syntax

```
rule EnumDeclaration : HasModifiers = attributes:AttributeList* modifiers:Modifier* flags:"flags"? ENUM name:IDENTIFIER ...
```

An inline word in a Storm rule matches an identifier with that spelling, as `"Func"` does today, so `flags` is
not reserved. The pretty printer writes the word back. The TextMate grammar and the book's highlighter gain it.

`(Access)[Access.Read]` already parses as a cast: `(int[])[4, 5]` compiles today. The price is an existing one:
`(rights)[Access.Read]` with needless parentheses is also read as a cast, as `(xs)[0]` is today.

## Binding

### Declarations

`EnumMemberBinder` computes values today by counting on from the previous member. For a Flags_Enum:

1. Bind the members written as whole numbers.
2. Walk the members in order. A member with no value takes `FlagSet`'s next unused flag. Members written as
   arrays are skipped.
3. Resolve the members written as arrays, following references, with the existing check for a member that
   depends on itself.
4. Check each finished value against Requirements 3.5 to 3.7.

Step 2 does not need step 3, which is why Requirement 3.1 leaves array-valued members out: an array can only
name flags that some other member already took, by Requirement 3.5. Without that rule the values would depend
on themselves.

The backing type is checked before any of this, so a `flags enum Permission : string` reports one error, not one
per member.

`DeclarationShapeAnalyzer.CheckEnum` compares only literal values today, so `Copy = Access.Write` escapes
MIST0167. For a Flags_Enum it compares the finished values.

### Array literals

`LiteralBinder.BindArrayLiteral` already receives the expected type. The decision is one function of that
type:

| Expected type | The literal is |
|---|---|
| none | an array |
| an array, a type an array converts to, or a union with such a member | an array |
| a Flags_Enum E | a Combination of E |
| a union with exactly one Flags_Enum member E, and no member that takes an array | a Combination of E, placed in the union |
| anything else | an array, and today's error |

The rows are tried in this order, which is Requirement 5.2: a program that compiles today never reaches the
third row.

Positions that give an expected type today need nothing new. These do not give one to an array literal yet and
have to: the right side of `??`, the other operand of `==` and `!=`, a cast's operand and an attribute
argument. Each passes the type down only when it is a Flags_Enum, so no other literal changes.

### Overloads

`ArgumentBinder` binds a non-empty array literal before choosing an overload, so its type is `E[]` when
candidates are compared. That stays. Only when that choice finds no callable candidate, and some argument is a
literal whose elements are all a Flags_Enum's, is the choice made once more with those literals given no type of
their own, as `[]` is treated today.

MIST-3301 (Unverified) records that a non-empty array literal chooses among several overloads wrongly even for
ordinary arrays. Requirement 5.3 is stated so that both can be delivered in either order.

### Indexing

`IndexBinder` checks for a Flags_Enum receiver before it looks for an indexer. An enum has none, so nothing is
hidden. The index is bound with E expected, which is what allows `x[[Access.Read, Access.Write]]`.

### Casts

`OperatorBinder.Cast` gives `(E)number` the type `E?` today, for both kinds of enum. That stays. What changes
is the test it stands for:

| Enum | Present when |
|---|---|
| ordinary | the number is a member's value |
| Mist_Flags_Enum | the number has no flag outside the Flag_Members |
| NET_Flags_Enum | always |

## Stage 5

Several rules take an enum's values to be its members. For a Flags_Enum that is false, and each has to ask:

| Rule | Today | For a Flags_Enum |
|---|---|---|
| `MatchedValues` | numbers the members 0, 1, 2, ... as the whole set of values | numbers the combinations by packing its flags side by side, so n flags give 0 to 2^n - 1 as one range; a NET_Flags_Enum has one more point, for "anything else", that no arm can name |
| `FiniteCoverage` | searches those points for one with no arm | the same search; the point it finds is written as an array literal, or `_` |
| `ExhaustivenessAnalyzer` | accepts a list of all members | follows from the two above |
| `RefinementDecision`, `RefinementAnalyzer.Facts` | a value not known may be outside the members | unchanged, and already right |
| `EnumConstants` | a member's number | unchanged |

The whole set is a range, so an enum with many flags costs nothing extra to describe. `FiniteCoverage` already gives
up past 512 arms' worth of pieces (`BoxLimit`) and asks for `_`. An enum with nine flags needs that many arms to be
complete without one. Nobody writes them, so the limit costs no real program.

`x[m]` in a guard proves nothing further: `_ when rights[Access.Write]` is a guarded arm and does not count
towards completeness. Learning from it is possible later and is not promised.

## Emission

Everything in this section is the C# backend's business. No requirement depends on it.

### The recommendation: a C# enum

An ordinary Mist enum is emitted as a sealed record class with one object per member. A Mist_Flags_Enum should be
emitted as a C# enum instead, marked `[Flags]`, over the same underlying type:

```csharp
[Flags]
public enum Access : int { None = 0, Read = 1, Write = 2, ReadWrite = 3, Execute = 4 }
```

| | Record class | C# enum |
|---|---|---|
| A combination | a new object each time | a number |
| Equality and hashing | on objects, by value | on numbers |
| Text | written by us | .NET's, which is Requirement 9.2 word for word |
| Pattern arms | need a comparison in a guard | constants |
| Attribute arguments | not allowed by C# | allowed |
| A .NET caller | sees a class with a `Value` | sees an ordinary flags enum |

It is also what the owner described: "backed by a number for efficiency reasons". Flags enums must be whole
numbers, so the reason ordinary enums are classes (their values can be strings and structs) does not apply.

The cost is that many places in the backend take "declared in Mist" to mean "a record class". Each has to ask
instead whether the enum is written as a C# enum: it is from .NET, or it has `IsFlags`. One function answers, and
these call it:

- `EnumEmitter`, `EnumMemberSpelling`, `BooleanPatternConditions`, `BodyEmitter` (pattern tests, `MIST0011`),
  `TypeEmitter.Declarations`
- `UnionEntry`, `InvariantCulture`, `DefaultSynthesis`, `CarrierVisibility`, `CastLowering`

Two sites outside the backend ask the same thing by naming the ambient assembly: `ClrInboundLifting.HoldsNull` in
the frontend, and the value-type and `System.Enum` answers in `ConstraintAnalyzer`. They need to know only
whether a value of the enum can be null in storage, which for a Flags_Enum is no. They ask `IsFlags`, a language
fact, and learn nothing new about C#.

### Shapes

| Mist | C# |
|---|---|
| `[Access.Read, Access.Write]` | `(Access.Read \| Access.Write)` |
| `[]` | `(Access)0` |
| `x[m]` | `(x & m) == m`, with `m` in a local unless it is a constant or a local already |
| `x[m] = value` on a variable | a helper taking `ref x`, `m` and `value` |
| `x[m] = value` on a property | receiver, `m` and `value` in locals, then read, combine, set |
| `(Access)number`, Mist | the mask test, then `(Access?)number` or `(Access?)null` |
| `(FileAttributes)number` | `(FileAttributes?)(number)`, as today |
| `int n = x` | `int n = (int)x`; today's emission omits the cast for .NET enums and C# refuses it |
| `foreach(Access one in x)` | a loop over the Flag_Members, testing a copy of `x` taken first |

The bitwise operators promote `byte` and `short` enums correctly in C#, since an enum's operators give the enum.

The `foreach` tests belong in the loop's source, not around the body, so `continue` and `break` in the body mean
what they mean in every other loop.

The mask test sees the operand after it has become the underlying type. Nothing is cut off on the way: the enums
spec's Requirement 15.4 refuses an operand that would need narrowing.

### `[Flags]` on a Mist enum

`FlagsAttribute` is a .NET name, so only the backend may report Requirement 1.6. `AttributeEmitter` meets every
attribute with its resolved type, and reports it there instead of leaving it to the C# compiler. The finding is at
the attribute, not at generated code.

## Alternatives Considered

**A separate set type.** `Flags<Access>` beside `Access` would keep "an `Access` is one member" true. Every .NET
signature that takes a flags enum would then need a conversion, and one member would no longer be a value of the
set. The owner's description, that a combination is a member nobody wrote, says the opposite.

**Treating every enum as combinable.** No opt-in, no new word. It would take away the guarantee every existing enum
has, and with it a complete `switch` without `_`.

**`x is Access.Read` meaning "at least".** It reads well for one flag. It would change what `is` gives for .NET
flags today, contradict the enums spec's Requirement 8.1, make the arms of a `switch` overlap, and make
`x is Access.None` always true.

**Keeping unnamed flags in a Mist_Flags_Enum.** `(Access)64` could be a present value, as for .NET. Then no `switch`
over a Mist flags enum could ever be complete without `_`, and a stored number from a newer version would pass
silently as a value the program cannot describe. .NET's enums have to be open because .NET makes the values. Ours
do not.

**Giving unwritten members the values 0, 1, 2, 3.** This is what C# does with `[Flags]`, and the source of its
best-known mistake: the third member silently equals the first two combined.

**Refusing a Combined_Member's unnamed flags only when read.** Moving Requirement 3.5 from the declaration to each
loop and print would report the mistake far from where it is.

## Step 2 in Outline

Not specified; recorded so that step 1 does not get in its way.

| Written | Means in step 1's terms |
|---|---|
| `a \| b` | `[a, b]` with the type E, `var` included |
| `a & b` | the flags on in both |
| `~a` | every flag the enum names that is off in `a` |
| `x \|= b` | `x = [x, b]` |
| `x &= b` | `x = x & b` |

**Types and patterns.** `A | B` between types is a union, and the grammar reads it wherever a type may stand,
including the right side of `is`, a pattern arm and a cast. Those keep that meaning: `x is Access.Read |
Access.Write` is not a flags test, and patterns already have `or`. In an expression position a union type can also
stand today, as a type literal. Step 2 has to separate `Access.Read | Access.Write` from `Cat | Dog` there by what
the names refer to, not by how they look.

**Parentheses.** `(Access.Read | Access.Write)[Access.Read]` would parse as a cast to a union type, because a cast
is tried first. Step 2 needs a guard like `ParenthesizedIndexRead`.

**Precedence.** `|` and `&` should bind tighter than `==`. C#'s order, where `a & b == b` means `a & (b == b)`, is a
known trap and nothing obliges us to copy it.

**`^`.** The ranges spec says "Mist defines no bitwise-exclusive-or operator", because `^` counts from the end. Step
2 adds none. Flipping one flag is `x[m] = !x[m];`.

**`~` on a .NET enum.** In C#, `~x` turns on flags nobody named. In the table above it does not. Values that carry an
Unnamed_Flag need a rule; it is step 2's to write.

What step 1 does to leave this open: it parses no operator, keeps `x is [Access.Read]` an error, and makes every
Mist value a combination of named flags, so `~` always has an answer.

## Conflicts Found Between Existing Records

| Records | Conflict | This document |
|---|---|---|
| enums 4.4 and MIST0167 | the spec accepts two members with equal values; the compiler refuses them when both are literals and misses an alias | asks for flags enums (Question 3); leaves ordinary enums alone |
| enums 7.1 and the compiler | `int n = FileAttributes.Hidden;` should convert; the C# compiler refuses what we emit | Requirement 11.1; task 2 |
| switch-expressions 6.1 and the compiler | arms must cover every value; a member list over a .NET flags enum is accepted and can stop the program | follows the spec; the one program that changes |
| attributes chapter of the book, attributes-and-test-command 3.1, and the compiler | `[Flags] enum Permissions { }` is shown as valid; it does not compile | Requirement 1.6; the book row is corrected |
| enums 1.3 and the grammar | the spec writes a member's value after `:`; the grammar takes `=` | uses `=`, which compiles |
| array-literals 11 and the compiler | a literal can be used "anywhere an expression is valid"; as an argument to a method with several overloads it matches none (MIST-3301, `MIST0390`) | independent; see Overloads |

## Edits Other Documents Will Need

Made when the task that causes them lands, not before.

| Document | Edit |
|---|---|
| enums 4 | flags enums number their members by Requirement 3 here |
| enums 9 | a flags enum is emitted as a C# enum |
| enums 15 | 15.9 is replaced by Requirement 11 here; 15.5 and 15.6 exclude flags enums |
| array-literals 5 | a literal where a flags enum is expected is not an array |
| target-typed-new 3 | the added positions; 3.4 on overloads |
| switch-expressions 6, tuple-positional-switch-patterns 2 | listing every member does not complete a flags enum |
| iterators-enumerables 3 | `foreach` over a flags enum |
| assembly-type-provider, the enum criterion | the projected enum records whether it is a flags enum |
| attributes-and-test-command 3 and 4 | `[Flags]` on a Mist enum; array literals as flags arguments |
| pattern-matching | the list-pattern error for a flags enum |
| standard-library 13.1, ranges-and-indices 1.5 | step 2 only |
| book, Enums | a section on flags enums |
| book, attributes | the row with `[Flags]`, and the sentence that attributes are not interpreted if Question 1 is answered B |
| book, diagnostics reference | the new errors |

## Diagnostics

Numbers are minted at delivery.

| Error | Stage | Example text |
|---|---|---|
| backing type | frontend | `'Permission' is a flags enum, so its type must be a whole number; 'string' is not.` |
| member value form | frontend | `Write a whole number or an array of members, such as [Access.Read, Access.Write].` |
| no flag left | frontend | `'Ninth' has no flag left: 'byte' has room for 8. Write 'flags enum Access : ushort'.` |
| flag with no name | Stage 5 | `'All' turns on flags no member names on its own: 2, 4.` |
| two names, one value | Stage 5 | today's MIST0167 |
| index names no flag | Stage 5 | `'Access.None' has no flag to test. Write 'rights == []' to ask whether nothing is on.` |
| array where a flags value is expected | Stage 5 | today's MIST0157, with `Write the members as an array literal here.` |
| list pattern | frontend | today's MIST0356, with `Write 'x == [Access.Read]' or 'x[Access.Read]'.` |
| incomplete `switch` | Stage 5 | today's error, with `'[Door.Locked, Door.Alarmed]' has no arm: members of a flags enum can be combined.` |
| `[Flags]` on a Mist enum | backend | `Write 'flags enum Access'; '[Flags]' marks .NET enums only.` |

## Testing Strategy

The rules are mostly questions about a set of numbers, so most tests are Tier 1.

| What | Tier | Where |
|---|---|---|
| `FlagSet`: next flag, room per type, missing names, order, aliases, sign bit | 1 | program model tests |
| literal decision table above, one row per expected type | 1 | over hand-built types |
| cast test per kind of enum | 1 | program model tests |
| completeness: combinations, the open .NET point, nesting in optional and tuple | 1 | beside `ExhaustivenessDecisionTests`, on hand-built models |
| emitted text of each shape | 1 | beside `CastEmissionTests` |
| projection of a .NET flags enum and an ordinary one | 2 | provider tests, from the interop fixtures |
| member values, literal, read, write and loop through the binder | 2 | binding fragments |
| write judged as a write: readonly, setters, purity | 2 | the existing walkers' fragments |
| parse and print `flags enum` | the tier of the neighbouring round-trip tests | parsing tests |
| the whole feature, running | 6 | the one `AllFeaturesV2` baseline, through the `Flags` sample |

`Test/Mist.Tests.InteropFixtures/EnumConstantFixtures.cs` already has a `[Flags]` enum over `ulong` with a member on
the top flag. One fixture more is needed: a .NET flags enum with an alias, a mask and an unnamed flag. No Tier 4 or
Tier 5 test is asked for beyond the sample.
