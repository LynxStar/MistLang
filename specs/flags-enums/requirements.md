# Requirements Document

> **Replaced by [packed-types](../packed-types/requirements.md), Requirements 9 to 12.**
> The bracket syntax described below is historical and is refused. Build values with `|`,
> test members with `is`, change flags with `|=`, `&=` and `^=`, and write `default` for zero.


## Introduction

Some values answer several yes-or-no questions at once: a file is read-only, and hidden, and not a
system file. .NET stores such a value as an enum marked `[Flags]`: one number, one bit per question.
Mist can receive these values today and cannot do much with them. It cannot build a combination except by
casting a number, and it cannot ask whether one flag is on.

This specification covers **using** the flags enums that .NET declares. A combination is written, read and
changed the way an array of `bool` is, and is stored as the number .NET expects.

```mist
FileAttributes found = File.GetAttributes(path);

if(found[FileAttributes.ReadOnly])
{
    found[FileAttributes.ReadOnly] = false;
    File.SetAttributes(path, found);
}

File.SetAttributes(
    path,
    [FileAttributes.Hidden, FileAttributes.System]);

foreach(FileAttributes one in found)
{
    Console.WriteLine($"{one}");
}
```

Mist code cannot declare a flags enum. That, and the bitwise operators, are postponed; see "Not Covered".

> **Status: use of .NET flags enums approved by the owner on 2026-12-22, not implemented.** The approval is
> the last of the statements quoted next. The details below are the draft's.

### What the owner has said (2026-12-22)

About flags in general:

- "isn't flags more of a union of enum values? I don't like flags, but I get it's value."
- "You can ONLY flags on a number with bitwise operations. It's like such an enum has synthetic members, which are the combos."
- "A flag enum is really a bool array for it's backing type, but backed by a number for efficiency reasons?"
- "I do think we need to expose bitwise operators as convenience, but getting it work with just the array first would be step 1?"

After the first draft of this document, in this order:

- "I think for now flags is something that you cannot write in mist only consume from .NET. Then we do the proper flags support later."
- "The bool/bit array thing we hammer out later."
- "We do keep the recommended thing for consumption/interacting you had though"

The coordinating session reads the last three together as follows: the array form for using a value stays as the
first draft recommended it, for .NET enums marked `[Flags]`; declaring a flags enum in Mist and the bitwise
operators do not. That reading is the session's, not the owner's words.

### What happens today

Measured at `b0fb333dc` with the `mist` binary built from that commit.

| Program | Today |
|---|---|
| `FileAttributes f = [FileAttributes.ReadOnly, FileAttributes.Hidden];` | `MIST0157`, an array is not a `FileAttributes` |
| `f[FileAttributes.Hidden]` | `MIST0354`, `FileAttributes` cannot be indexed |
| `foreach(var one in f)` | `MIST0373`, no element type |
| `(FileAttributes)3` | a present value that prints `ReadOnly, Hidden` |
| `f is FileAttributes.Hidden`, where `f` is `ReadOnly` and `Hidden` | `False` |
| `int n = f;` | refused by the C# compiler (`MIST0003`), although the enums spec's Requirement 7.1 accepts it |
| `[AttributeUsage([AttributeTargets.Class, AttributeTargets.Method])]` | refused by the C# compiler (`MIST0003`) |
| a `switch` over `FileAccess` with an arm for each member and no `_` | compiles with no warning; stops with `SwitchExpressionException` on `(FileAccess)0` |

## Glossary

- **Flag**: one on/off position in a number, that is, one bit. This document says "flag" for the position and keeps `switch` for the expression.
- **Flags_Enum**: a .NET enum marked `[Flags]`, such as `FileAttributes` or `FileAccess`.
- **Combination**: a value of a Flags_Enum. It is the enum's own type, whether or not a member names it.
- **Flag_Member**: a member with exactly one flag on, such as `FileAccess.Read`.
- **Combined_Member**: a member with several flags on, such as `FileAccess.ReadWrite`.
- **Empty_Member**: a member with no flag on, such as `FileAttributes.None`.
- **Unnamed_Flag**: a flag that is on in a value and on in no member of the enum.
- **Flags_Literal**: an array literal that builds a Combination rather than an array.
- **Expected type**: the type the surrounding code gives an expression, such as the declared type of the variable it initializes. The target-typed-new spec's Requirement 3 calls it the target type.
- **Compiler**: the Mist compiler, from source text to emitted code.

## Requirements

### Requirement 1: Which Enums This Covers

**User Story:** As a Mist developer calling .NET, I want its flags enums to work as combinations, so that I can use .NET methods that take several options at once.

#### Acceptance Criteria

1. WHEN a .NET enum is marked `[Flags]`, THE Compiler SHALL treat it as a Flags_Enum.
2. A .NET enum without that mark SHALL NOT be one, whatever its members are called or hold. An enum declared in Mist SHALL NOT be one.
3. THE Compiler SHALL take a Flags_Enum's members as .NET declares them, including several members with one value, members with several flags of which some have no Flag_Member, and negative values.
4. A Flags_Enum SHALL stay one type. A .NET member that takes or returns one SHALL keep its signature, and passing or receiving a single member SHALL keep working as it does today.

### Requirement 2: Building a Combination

**User Story:** As a Mist developer, I want to list the flags I want on, so that I can build a combination without knowing any numbers.

```mist
FileAttributes both =
    [FileAttributes.ReadOnly, FileAttributes.Hidden];

FileAttributes none = [];
FileAttributes more = [both, FileAttributes.System];

var typed = (FileAccess)[FileAccess.Read];
```

`more` has all three flags on. `typed` is a `FileAccess`, not an array.

#### Acceptance Criteria

1. WHEN an array literal is written where a value of a Flags_Enum E is expected, THE Compiler SHALL build the Combination of type E in which a flag is on exactly when it is on in at least one element.
2. A value of E is expected in every position the target-typed-new spec's Requirement 3 lists, and also:
   - as an element of another Flags_Literal, or of an array literal whose element type is E;
   - as an arm of a `switch` expression, or the body of a lambda, whose own result is expected to be an E;
   - as the right side of `??` whose left side is an `E?`;
   - as the other operand of `==` or `!=` when one operand is an E;
   - as the operand of a cast to E. The cast `(E)[...]` SHALL have the type E, not `E?`;
   - inside the brackets of a flag read or write (Requirements 4 and 5).
3. WHERE the expected type is `E?`, or another union with exactly one Flags_Enum member and no member that could take the literal as an array, THE Compiler SHALL build the Combination and place it in the union. WHERE it is a refinement of E, the literal SHALL have the type E, and the refinement SHALL be judged as for any other E.
4. Each element SHALL be any expression that could be assigned to a variable of type E: a member, a variable, a call, a Combined_Member or another Flags_Literal. IF an element could not, THEN THE Compiler SHALL report an error at that element. A number is not an E.
5. Elements SHALL be evaluated once each, left to right. Their order and any repetition SHALL NOT affect the result.
6. `[]` SHALL build the Combination with nothing on, whether or not the enum has an Empty_Member.

### Requirement 3: When a Literal Stays an Array

**User Story:** As a Mist developer, I want every array literal that compiles today to keep its meaning, so that adding flags changes none of my arrays.

```mist
var list = [FileAccess.Read, FileAccess.Write];
FileAccess[] same = [FileAccess.Read, FileAccess.Write];

FileAccess[] wanted = LoadWanted();
FileAccess access = wanted;
```

`list` and `same` are arrays of two elements. The last line is refused: a variable that holds an array does not turn into a Combination.

#### Acceptance Criteria

1. WHERE no type is expected, as with `var`, an array literal of E SHALL be an `E[]`, as it is today.
2. WHERE an array type is expected, or a type that takes an array, such as `unknown`, a type parameter being inferred or a union with an array member, the literal SHALL be treated as it is today.
3. WHEN a call, a construction or an index could reach several overloads, THE Compiler SHALL first choose among them with no literal read as a Combination, exactly as it chooses today. Only when that finds no overload that can be called SHALL it choose again with the literals that could be one read as Combinations. This SHALL hold for `[]` too:

   ```mist
   private static string Show(FileAccess one)
   {
       return "one";
   }

   private static string Show(string[] many)
   {
       return "many";
   }
   ```

   `Show([])` gives `many`, as it does today.
4. THE Compiler SHALL NOT convert a value of type `E[]` to E. A program combines the flags of an array with a loop and Requirement 5.
5. WHEN a value of type `E[]` is refused where an E is expected, the error SHALL say that a Combination is written as an array literal with the enum's type expected.

### Requirement 4: Reading a Flag

**User Story:** As a Mist developer, I want to ask whether one flag is on, so that I do not have to compare whole combinations.

```mist
FileAccess access = [FileAccess.Read];

bool read = access[FileAccess.Read];
bool readWrite = access[FileAccess.ReadWrite];
bool hidden = File.GetAttributes(path)[FileAttributes.Hidden];
```

`read` is true. `readWrite` is false, because `Write` is off.

#### Acceptance Criteria

1. WHEN `x` has a Flags_Enum type E and `m` is an expression that could be assigned to an E, THE expression `x[m]` SHALL have the type `bool` and be true exactly when every flag that is on in `m` is on in `x`.
2. `x` SHALL be any expression of type E, including a call result. IF `x` is an `E?` that has not been narrowed, THEN THE Compiler SHALL report an error, as for any other use of an optional value.
3. `x` SHALL be evaluated before `m`, each once.
4. IF `m` is written as an Empty_Member or as `[]`, THEN THE Compiler SHALL report an error saying that it names no flag, and that "nothing on" is asked with `x == []`. Such a test would always be true. WHERE `m` is another expression that turns out to have nothing on when the program runs, the result SHALL be true.

### Requirement 5: Changing a Flag

**User Story:** As a Mist developer, I want to turn one flag on or off in a variable, so that I do not have to list every other flag again.

```mist
FileAttributes now =
    [FileAttributes.ReadOnly, FileAttributes.Hidden];
FileAttributes before = now;

now[FileAttributes.Hidden] = false;
now[FileAttributes.System] = true;

EnumerationOptions options = new EnumerationOptions();
options.AttributesToSkip[FileAttributes.Hidden] = false;
```

`now` is `ReadOnly` and `System`. `before` is still `ReadOnly` and `Hidden`. The last line changes one flag of a .NET property and leaves its other flags alone.

#### Acceptance Criteria

1. WHEN `x[m] = value;` is written, where `x` has a Flags_Enum type E, `m` could be assigned to an E and `value` is a `bool`, THE program SHALL store in `x` the Combination that has every flag of `m` on if `value` is true, or off if it is false, and every other flag as it was, Unnamed_Flags included.
2. THE assignment gives `x` a new value. It SHALL NOT change any other variable that was given the same value, nor any member of E.
3. THE Compiler SHALL accept the assignment exactly where it accepts `x = [x, m];`, and SHALL give the same error where it does not. So a local, a field, an array element, a `ref` that may be written, and a property or indexer with a setter are accepted. A readonly local, a readonly field, a property without a setter, a member of E and a call result are refused.
4. IF `m` is written as an Empty_Member or as `[]`, THEN THE Compiler SHALL report the error of Requirement 4.4.
5. THE parts of `x` that find what is written, that is, its receiver and its index if it has them, then `m`, then `value` SHALL be evaluated in that order, each once. The current value of `x` SHALL be read after them, just before the new value is stored. A change that `m` or `value` makes to `x` is therefore kept, as it is when a struct's own indexer is assigned through.
6. WHERE `x` is a property or an indexer, its getter SHALL be called exactly once, after `value` is evaluated, and its setter exactly once, after the getter. "Every other flag as it was" means as that one call returned it, so a getter that answers differently each time gives a result based on a single answer.
7. As an expression, the assignment SHALL have the value `value`, as any other assignment has the value assigned.
8. A flag is not a variable of its own. `ref x[m]`, passing `x[m]` to a `ref` or `out` parameter, and any assignment to `x[m]` other than `=` SHALL be refused.

### Requirement 6: Looping Over the Flags That Are On

**User Story:** As a Mist developer, I want to visit each flag that is on, so that I can act on them one at a time.

```mist
FileAccess access = [FileAccess.ReadWrite];

foreach(FileAccess one in access)
{
    Console.WriteLine($"{one}");
}
```

This prints `Read` and `Write`.

#### Acceptance Criteria

1. WHEN a `foreach` loops over a value of a Flags_Enum E, the loop variable SHALL have the type E and take, once each, the Flag_Member of every flag that is on.
2. THE order SHALL be from the lowest flag to the highest, whatever order built the value.
3. Combined_Members and Empty_Members SHALL NOT be visited. A value with nothing on SHALL run the body no times.
4. THE loop SHALL visit the flags that were on when it started. Changing the variable inside the body SHALL NOT change what is visited.
5. WHERE a flag has no Flag_Member, the loop SHALL NOT visit it. WHERE several members name the same flag, the loop SHALL visit that flag once.
6. A Combination SHALL NOT thereby become a sequence. It SHALL NOT be accepted where an `IEnumerable<E>` is expected, and passing one to a `params E[]` parameter SHALL pass one element, as it does today.

### Requirement 7: Equality and Text

**User Story:** As a Mist developer, I want two values with the same flags on to be the same value, so that how I built one never matters.

```mist
FileAttributes first =
    [FileAttributes.ReadOnly, FileAttributes.Hidden];
FileAttributes second =
    [FileAttributes.Hidden, FileAttributes.ReadOnly];
FileAccess access = [FileAccess.Write, FileAccess.Read];

Console.WriteLine($"{first == second}");
Console.WriteLine($"{first}");
Console.WriteLine($"{access}");
```

This prints `True`, `ReadOnly, Hidden` and `ReadWrite`.

#### Acceptance Criteria

1. `==`, `!=` and hashing SHALL compare which flags are on and nothing else. Equal values SHALL have equal hashes.
2. THE text of a value SHALL be the text it has today, however the value was built. That is .NET's: the name of a member that has exactly its flags; otherwise the names of members that together have exactly its flags, joined by a comma and a space; otherwise the number.

### Requirement 8: `is` and Patterns

**User Story:** As a Mist developer, I want `is` to mean the same for a flags enum as for any other enum, so that arms of a `switch` never overlap by surprise.

```mist
FileAccess access = [FileAccess.Read, FileAccess.Write];

bool exactly = access is FileAccess.Read;
bool on = access[FileAccess.Read];

string text = access switch
{
    FileAccess.Read => "read only",
    _ when access[FileAccess.Write] => "can write",
    _ => "something else"
};
```

`exactly` is false, `on` is true, and `text` is `can write`.

#### Acceptance Criteria

1. `x is E.Member` SHALL be true exactly when `x == E.Member`: the same flags on, no more and no fewer. This is the enums spec's Requirement 8.1, and what happens today.
2. A `switch` arm that names a member SHALL match under the same rule.
3. A list pattern SHALL NOT apply to a Combination, so `x is [FileAccess.Read]` stays an error. The error SHALL say to write `x == [FileAccess.Read]` or `x[FileAccess.Read]`.

### Requirement 9: Numbers

**User Story:** As a Mist developer, I want to store a combination as a number and get it back, so that I can save it and send it.

```mist
FileAttributes found = File.GetAttributes(path);
int stored = found;

FileAttributes? loaded = (FileAttributes)stored;
FileAttributes known = loaded ?? [];
```

`known` equals `found`.

#### Acceptance Criteria

1. A value of a .NET enum, a Flags_Enum or not, SHALL convert implicitly to its underlying type where a value of that type is expected: in an initializer, an assignment, an argument, a return value, a union that holds that type, and a comparison with a number. This is the enums spec's Requirement 7. What Mist's own checks refuse today stays refused, and which overload a call reaches does not change.
2. A number SHALL NOT convert implicitly to a Flags_Enum. The cast `(E)number` SHALL accept the operands the enums spec's Requirements 15.3 and 15.4 accept, and SHALL have the type `E?`.
3. THE cast SHALL always give a present value with that number, Unnamed_Flags included. This is the enums spec's Requirement 15.9, and what happens today.
4. For every value `x` of a Flags_Enum E, `(E)number` with the number `x` converts to SHALL give `x` back.
5. THE Compiler SHALL produce no way for a program to fail when it runs in Requirements 2 to 9.

### Requirement 10: Flags That No Member Names

**User Story:** As a Mist developer, I want a value .NET gave me to go back to .NET unchanged, so that a flag my program has no name for is not lost.

#### Acceptance Criteria

1. WHEN .NET returns a value with an Unnamed_Flag, THE program SHALL keep that flag on when it stores, copies, compares or converts the value, adds it to a Flags_Literal, changes another flag of it, or passes it back to .NET.
2. Such a value SHALL print as its number (Requirement 7.2), and a loop SHALL pass over that flag (Requirement 6.5).

### Requirement 11: Flags in Attribute Arguments

**User Story:** As a Mist developer, I want to write several flags in an attribute, so that I can use .NET attributes that take them.

```mist
[AttributeUsage([AttributeTargets.Class, AttributeTargets.Method])]
public class MarkAttribute : Attribute
{
}
```

#### Acceptance Criteria

1. WHEN an array literal is written as an attribute argument, and every constructor of the attribute that could take the arguments has a Flags_Enum E at that position, THE Compiler SHALL build the Combination of type E. The same SHALL hold for a named argument whose property or field has the type E.
2. Requirement 3 SHALL hold for attribute arguments: a literal for a parameter that takes an array stays an array.
3. Each element SHALL be a member of E or another Flags_Literal, because an attribute argument is a constant.

### Requirement 12: A `switch` Needs an Arm for Everything Else

**User Story:** As a Mist developer, I want to be told when a `switch` misses combinations, so that a value no arm expects does not stop my program.

```mist
string text = access switch
{
    FileAccess.Read => "r",
    FileAccess.Write => "w",
    FileAccess.ReadWrite => "rw"
};
```

This names every member, and `[]` still has no arm.

#### Acceptance Criteria

1. A `switch` over a Flags_Enum SHALL be complete only when an unguarded arm takes every value: `_`, `var`, or the enum's own type. The switch-expressions spec's Requirement 6.1 asks that arms cover all possible values of the scrutinee's static type, and a Flags_Enum always has values that no list of members covers.
2. WHERE a `switch` over a Flags_Enum is not complete, THE Compiler SHALL report the finding it reports for every incomplete `switch`, `MIST0148`, at the same severity. The finding SHALL name `_` as missing and SHALL say that members of a flags enum can be combined.
3. Criteria 1 and 2 SHALL hold wherever completeness is judged part by part: for an E inside an optional, a union or a tuple.
4. A .NET enum that is not marked `[Flags]` SHALL be judged as it is today.

This Requirement stands alone. None of the others depends on it.

### Requirement 13: What Stays the Same

**User Story:** As a Mist developer, I want a flags enum to be an enum in every other way, so that I have nothing else to learn.

#### Acceptance Criteria

1. Every rule the enums spec and other specs state for a .NET enum SHALL hold for a Flags_Enum, except where this document says otherwise.
2. A Flags_Enum SHALL have no default value, as today. A field that should start with nothing on writes `= []`.
3. No operator is added, and `|`, `&`, `~` and `^` SHALL mean what they mean today.
4. A program that compiles today SHALL compile, print the same and give the same findings, except for those listed under "Programs That Change".

### Requirement 14: Sample and Book

**User Story:** As a Mist developer, I want a running example and a chapter, so that I can learn the feature and see that it works.

#### Acceptance Criteria

1. A sample named `ClrFlags` SHALL demonstrate Requirements 2 to 11 with labelled output, and SHALL be part of `AllFeaturesV2`. Its output SHALL NOT depend on the machine, the operating system, the culture or any file.
2. THE book SHALL document the use of .NET flags enums in its .NET interop chapter.

## Programs That Change

One kind of program behaves differently. It is changed by Requirement 12 alone.

**A `switch` over a .NET flags enum that lists every member and has no arm for the rest**, on its own or inside an optional or a tuple. The example is Requirement 12's.

- Today it compiles with no finding.
- With Requirement 12 it still compiles and prints the same, and gets the warning `MIST0148`. In a project that raises warnings to errors it is refused.
- The warning is right today as well: with a value no arm names, such as `(FileAccess)0`, the program stops with `SwitchExpressionException`.

`MIST0148` is a warning for every incomplete `switch`. The switch-expressions spec's Requirement 6.6 says it should be an error; MIST-106, a Decision of the owner's, holds that question. This document takes whichever answer stands.

No other program changes. These were checked because they came close:

| Program that works today | Kept by |
|---|---|
| `Show([])` with an overload that takes an array | Requirement 3.3 |
| `Many(FileAttributes.Hidden)` with `params FileAttributes[]` | Requirement 6.6 |
| `$"{DayOfWeek.Monday + 1}"`, which prints `Tuesday` | "Not Covered": arithmetic is left alone |
| `Show(FileAttributes.Hidden)` with `Show(int)` and `Show(unknown)`, which reaches `unknown` | Requirement 9.1 |
| `(FileAttributes)3` and its text | Requirements 7.2 and 9.3 |

## Not Covered

**Declaring a flags enum in Mist, and the bitwise operators.** Postponed by the owner's words above. The first draft of this specification, commit `05d414607`, designs the declaration in full and outlines the operators. Three choices were left to the owner there and wait with that work. How does an enum opt in: the draft recommends a word, `flags enum`, over the attribute `[Flags]`. May two members have the same value: it recommends no, for flags enums. Do the bitwise operators also work on whole numbers: it recommends flags enums only at first.

**`[Flags]` written on a Mist enum.** MIST-3399 gives it a Mist error in place of the C# compiler's.

**Arithmetic on a .NET enum.** Mist types `FileAttributes.Hidden + 1` as `int`, but the program runs C#'s arithmetic, which gives a `FileAttributes`: it prints `ReadOnly, Hidden`, and `is int` on it is false. Correcting that changes what a running program prints, for every .NET enum, and flags need none of it.

**Choosing an overload through the conversion to a number.** `Pick(int)` and `Pick(string)` called with an enum value match no overload today, for Mist enums as well, although the enums spec's Requirement 7.2 accepts such an argument. Changing that could change which overload existing calls reach.

**.NET enums without `[Flags]`** that .NET itself fills with values no member has. A `switch` over one can stop the same way as Requirement 12's example. It is a different rule about a different set of enums.

**Patterns that test single flags**, such as "at least `Read`". Requirement 8.3 keeps the list-pattern form free for them.
