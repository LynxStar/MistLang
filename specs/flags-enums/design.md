# Design Document

> **Replaced by [packed-types](../packed-types/requirements.md), Requirements 9 to 12.**
> The bracket syntax described below is historical and is refused. Build values with `|`,
> test members with `is`, change flags with `|=`, `&=` and `^=`, and write `default` for zero.


## Overview

A .NET flags enum stays an `EnumType`. The model gains one fact about it and three expressions; the emitter
writes the C# operators; Stage 5 learns that such an enum has values besides its members.

```
[Flags] FileAttributes ──EnumProjector──▶ EnumType.IsFlags ──▶ binder, Stage 5, emitter
```

Only two places know .NET or C#. `EnumProjector`, in the ambient provider, turns .NET's mark into `IsFlags`. The
emitter turns the three expressions into C#. Nothing between them looks for an attribute, and nothing in the
frontend or Stage 5 mentions one.

What a program gets is in `requirements.md`. Names below are suggestions, except where they name existing code.

## The Model

### The fact

`EnumType` and its public contract `IEnumType` gain `bool IsFlags`, set by `EnumProjector` when the .NET metadata
carries `System.FlagsAttribute`. No Mist declaration sets it.

Today `BodyEmitter` asks the same question by searching the projected enum's attributes for
`System.FlagsAttribute` when it emits a cast. That search is deleted and the cast reads `IsFlags`.

### `FlagSet`

One small class answers two questions about an enum's members, over their values as unsigned 64-bit patterns cut to
the width of the underlying type:

| Question | Used by |
|---|---|
| the Flag_Members, lowest flag first, one per flag | the loop |
| does this member have no flag on | the refusals of Requirements 4.4 and 5.4 |

It needs no scope, no provider and no syntax, so it is proven at Tier 1. .NET enums can hold negative values, two
names for one value, and masks with flags no member names alone; the class takes all of them.

### Expressions

| Node | Type | Meaning |
|---|---|---|
| `FlagsLiteralExpression(elements)` | E | the flags of all elements |
| `FlagReadExpression(receiver, flags)` | `bool` | every flag of `flags` is on in `receiver` |
| `FlagChangeExpression(flags, on)` | E | the right side of a write; see below |

The first is not an `ArrayLiteralExpression` with an odd type, and the second is not an `IndexExpression`. The rules
that read those two assume that storage was created, or that an element of storage is reached.

**The write reuses `CompoundAssignmentExpression`.** `x[m] = value` is bound as a compound assignment to `x`, with an
operator kind of its own (`SetFlags`) and a `FlagChangeExpression` as its value. A compound assignment is already "find
the target once, read it, write it", and 72 files in the compiler name that node: readonly, setters, purity, borrowed
values, definite assignment, what is known about a variable. All of them then judge the write, which is what makes
Requirement 5.3 hold without a second list of cases. A new kind of write would have to be added to each, and tests
notice a missing one only in `BodyWalker` and the ownership table `UsesTable`.

Two things differ from the other compound assignments, and need care:

- **When the old value is read.** `x.Count += f()` reads `Count` before it calls `f`, today and in C#. Requirement 5.5
  reads after. The analysis may keep the earlier order: it then asks for `x` to be assigned before `value` runs, as
  `x = [x, m]` does. Emission has to follow the later one.
- **What the expression yields.** `Type` on this node is documented as the storage type. Here it is `bool`, and what is
  stored is `ResultType`, E. A rule that takes `Type` for the target's type has to ask the target.

### Loops

`EnumerableElement.Of` must not start answering for a Flags_Enum. `ParamsCollection.IsHandedWhole` asks it whether an
argument already is a sequence, and `Many(FileAttributes.Hidden)` with `params FileAttributes[]` would stop
compiling. A second question, `EnumerableElement.OfLoop`, answers E for a Flags_Enum and defers to `Of` otherwise. The
loop's binder, its emitter and the three Stage 5 readers of a loop's element ask that one.

## Binding

### Array literals

`LiteralBinder.BindArrayLiteral` already receives the expected type. The decision is one function of that type. The
rows are tried in order:

| Expected type | The literal is |
|---|---|
| none | an array |
| an array, a type an array converts to, or a union with such a member | an array, or today's error |
| a Flags_Enum E, or a refinement of one | a Combination of E |
| a union with exactly one Flags_Enum member E | a Combination of E, placed in the union |
| anything else | an array, and today's error |

A program that compiles today never reaches the third row.

Four positions give no expected type to an array literal today, or one that is no use: the right side of `??`, the
other operand of `==` and `!=`, a cast's operand and an attribute argument. Each passes the type down only when it is
a Flags_Enum, so no other literal changes. All four refuse an array literal for a Flags_Enum today, which was checked.

For `[...] == x` the literal is bound after the other operand's type is known, and still evaluated first.

### Overloads

Two paths lead to an overload today, and both have to stay as they are for the first choice:

- A non-empty literal is bound before the choice, so its type is an array when candidates are compared.
- An empty literal is tried under each candidate. With `Show(FileAccess)` and `Show(string[])`, `[]` fails under the
  first, so the call reaches the second. Once `[]` can be a `FileAccess`, it would fit both.

So the first choice is made with the third and fourth rows of the table switched off. Only when it finds no candidate
that can be called, and some argument is a literal that is empty or whose elements are all one Flags_Enum's, is the
choice made once more with those rows on and the literals given no type of their own. `new T(...)` follows the same two
steps among the constructor constraints of `T`; a `[]` that no constraint could take as a flags value stays refused there.

MIST-3301 (Unverified) records that a non-empty array literal matches no overload even for ordinary arrays.
Requirement 3.3 is stated so that both can be delivered in either order.

### Indexing

`IndexBinder` checks for a Flags_Enum receiver before it looks for an indexer. A .NET enum declares none, and Mist's
extension blocks hold only methods and properties, so nothing is hidden. The index is bound with E expected, which is
what allows `x[[FileAccess.Read, FileAccess.Write]]`.

When the access is a write, the receiver is what is written. It is bound as an assignment target, not as a receiver.

### Casts

`(E)number` keeps the type `E?` and today's result. Only the way the emitter recognizes a Flags_Enum changes.

## Stage 5

Most rules see an ordinary value: a literal of type E, a `bool`, an assignment to `x`. `BodyWalker` and
`UsesTable` get a row for each new node; `BodyWalkerCoverageTest` and `UsesTableCoverageTests` fail without it.

After a write, nothing stays known about the variable's value. The compound path already does this.

### Completeness

One rule takes an enum's values to be its members. `MatchedValues` numbers the members 0, 1, 2, ... as the whole set.
For a Flags_Enum the set gets **one more point, for "anything else"**, which no member pattern names:

| | Points for `FileAccess` |
|---|---|
| today | `Read`, `Write`, `ReadWrite` |
| then | `Read`, `Write`, `ReadWrite`, anything else |

A list of members leaves the last point uncovered, and `_`, `var` and the type itself cover it. `FiniteCoverage` finds
the point and names it `_`. `MatchedValues.Held`, which cuts the set down for a refinement, keeps the point unless the
refinement states exactly which members it holds.

The combinations need no points of their own: no arm can name one that has no member.

`TupleCorrelation` asks the same set whether a pattern may match. One more point can only make it say "may" more often,
which is its safe answer.

`x[m]` in a guard proves nothing further: `_ when access[FileAccess.Write]` is a guarded arm and does not count
towards completeness.

## Emission

A .NET enum stays the C# enum it is, so its operators, text, equality and patterns are .NET's.

| Mist | C# |
|---|---|
| `[FileAccess.Read, FileAccess.Write]` | `(FileAccess.Read \| FileAccess.Write)` |
| `[]` | `(FileAccess)0` |
| `x[m]` | `(x & m) == m`, with `m` in a local unless it is a constant or a local already |
| `x[m] = true`, where `m` is a constant or a local | `x \|= m` |
| `x[m] = false`, where `m` is a constant or a local | `x &= ~m` |
| `x[m] = value` on a variable otherwise | a helper that takes `ref x`, `m` and `value`, and reads `x` when it runs |
| `x[m] = value` on a property or an indexer otherwise | receiver, index, `m` and `value` in locals, then one get, combine, one set |
| `(FileAttributes)number` | `(FileAttributes?)(number)`, as today |
| `int n = x` | `int n = (int)x` |
| `foreach(FileAccess one in x)` | a loop over the Flag_Members that are on in a copy of `x` taken first |

**Order of the write.** The first two write rows may read `x` first because nothing runs between the read and the write.
The helper keeps the order of Requirement 5.5 because C# finds `ref x` before it evaluates the later arguments, and the
helper reads through it only when called. `CarriedOperator` already binds a receiver and an index once for operators
C# has no compound form for; the property row extends that with `m` and `value`. An `await` in `m` or `value` cannot
cross a `ref`, so it is evaluated into a local first, with the receiver and index saved as for any other assignment.

**A getter that answers differently each time.** The property row calls it once, after `value`. The result is that one
answer with the flags of `m` changed. Binding the write as `x = [x, m]` or as two reads would mix two answers.

**The loop's test** belongs in the loop's source, not around the body, so `continue` and `break` in the body mean what they
mean in every other loop.

### The number conversion

`EmitEntering` writes a value into a slot. For an enum entering its underlying type it writes nothing extra today, which
is right for a Mist enum, whose class declares the conversion, and wrong for a .NET enum. It writes the cast when the
enum is .NET's. The operands of a comparison with a number get the same cast.

Arithmetic is left as it is. `$"{DayOfWeek.Monday + 1}"` prints `Tuesday` today; a cast on that operand would make it 2.

## Alternatives Considered

**A separate set type.** `Flags<FileAccess>` beside `FileAccess` would keep "a `FileAccess` is one member" true. Every
.NET signature that takes a flags enum would then need a conversion, and one member would no longer be a value of the
set. The owner's description, that a combination is a member nobody wrote, says the opposite.

**`x is FileAccess.Read` meaning "at least".** It reads well for one flag. It would change what `is` gives today,
contradict the enums spec's Requirement 8.1, make the arms of a `switch` overlap, and make `x is FileAttributes.None`
always true.

**Refusing to change a flag of a property,** as a struct's own indexer is refused there. A struct's indexer is the
program's code running on a copy, so the change would be lost. Here the language stores the new value with the setter,
as `options.Count += 1` does.

**Reading the old value first,** as `+=` does. `this.rights[m] = await Ask();` would then undo any change made while it
waited, and so would a `value` that itself changes `x`. Brackets on the left of `=` already read last for a struct's
indexer, which was measured.

**A finding of its own for an incomplete `switch`.** It would let a flags `switch` be an error while others warn. MIST-106
asks the owner for one severity; a second one here would answer it in part.

## Conflicts Found Between Existing Records

| Records | Conflict | This document |
|---|---|---|
| enums 7.1 and the compiler | `int n = FileAttributes.Hidden;` should convert; the C# compiler refuses what is emitted, for every .NET enum | Requirement 9.1; task 2 |
| enums 7.2 and the compiler | an enum argument should be accepted where its number is expected; with several overloads it matches none, for Mist enums too | left alone; see "Not Covered" |
| switch-expressions 6.1 and the compiler | arms must cover every value; a list of members over a .NET flags enum passes and can stop the program | Requirement 12; task 9 |
| switch-expressions 6.6 and the compiler | an incomplete `switch` is an error in the spec and a warning in the compiler | takes the compiler's severity; MIST-106 |
| array-literals 11 and the compiler | a literal can be used "anywhere an expression is valid"; as an argument to a method with several overloads it matches none (MIST-3301) | independent; see Overloads |
| the book's attributes chapter and the compiler | `[Flags] enum Permissions { }` is shown as valid | MIST-3399 |

## Edits Other Documents Will Need

Made by the task named, not before.

| Document | Edit | Task |
|---|---|---|
| assembly-type-provider, the enum criterion | the projected enum records whether it is a flags enum | 1 |
| array-literals 5 | a literal where a flags enum is expected is not an array | 3 |
| target-typed-new 3 | the added positions; 3.4 on overloads | 3 |
| pattern-matching | the list-pattern error for a flags enum | 3 |
| iterators-enumerables 3 | `foreach` over a flags enum | 6 |
| attributes-and-test-command 4 | array literals as flags arguments | 7 |
| enums 15.9 | its last sentence, that Mist's representation is not decided, points here | 8 |
| book, .NET interop | a section on flags enums, with compiled snippets | 8 |
| switch-expressions 6, tuple-positional-switch-patterns 2 | listing every member does not complete a .NET flags enum | 9 |
| book, .NET interop, and switch expressions | the same | 9 |

## Diagnostics

Numbers are minted at delivery. A task that adds a diagnostic also adds its row to the book's diagnostics reference.

| Error | Stage | Example text | Task |
|---|---|---|---|
| an array variable where a flags value is expected | Stage 5 | today's MIST0157, with `Write the members as an array literal here.` | 3 |
| list pattern | frontend | today's MIST0356, with `Write 'x == [FileAccess.Read]'.`, and from task 4 also `or 'x[FileAccess.Read]'` | 3, 4 |
| index names no flag | Stage 5 | `'FileAttributes.None' has no flag to test. Write 'found == []' to ask whether nothing is on.` | 4 |
| a flag used as a variable | frontend | `A flag is not a variable of its own. Assign it with '=', or pass 'x'.` | 4 |
| incomplete `switch` | Stage 5 | today's MIST0148, naming `_` and saying that members of 'FileAccess' can be combined | 9 |

## Testing Strategy

| What | Tier | Where |
|---|---|---|
| `FlagSet`: order, aliases, masks, negative values, the top flag of `ulong` | 1 | program model tests |
| the literal table above, one row per expected type | 1 | over hand-built types |
| `OfLoop` and `Of` for the same enum | 1 | `EnumerableElementConformanceTests` |
| completeness: the extra point, alone and in an optional and a tuple; a refinement | 1 | `ExhaustivenessDecisionTests` |
| projection of a .NET flags enum and an ordinary one | 2 | `ClrEnumConstantProjectionTests` |
| literal, read, write, loop and attribute argument through the binder | 2 | binding fragments |
| the write judged as a write: readonly, setters, purity, borrowed values | 2 | `CompoundAssignmentAnalysisTests` |
| the emitted text of each shape | 2 | beside `CastEmissionTests` |
| the whole feature, running, including the order of a write through a property | 6 | the one `AllFeaturesV2` baseline, through the `ClrFlags` sample |

`Test/Mist.Tests.InteropFixtures/EnumConstantFixtures.cs` already has a `[Flags]` enum over `ulong` with a member on
the top flag. One fixture more is needed: a flags enum with an alias, a mask whose flags are not all named, and a
negative member. No Tier 3, 4 or 5 test is asked for.
