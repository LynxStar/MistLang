# Requirements Document

## Introduction

Some values answer several yes-or-no questions at once: a file is read-only, and hidden, and not a
system file. .NET stores such a value as an enum marked `[Flags]`: one number, one bit per question.
Mist can receive these values today and cannot do much with them. It cannot build a combination except by
casting a number, cannot ask whether one flag is on, and cannot declare such an enum of its own.

This specification adds **flags enums** in two steps. Step 1, specified here, is the array form: a
combination is written, read and changed the way an array of `bool` is, and stored as a number. Step 2
adds the bitwise operators as a shorter way to write what step 1 already does; Requirement 14 states only
what step 1 leaves open for it.

```mist
public flags enum Access
{
    None = 0,
    Read,
    Write,
    Execute,
    ReadWrite = [Access.Read, Access.Write]
}

Access rights = [Access.Read, Access.Execute];
bool canWrite = rights[Access.Write];
rights[Access.Write] = true;

foreach(Access one in rights)
{
    Console.WriteLine($"{one}");
}
```

The loop prints `Read`, `Write` and `Execute`.

> **Status: proposed, not implemented.** Nothing here has been ruled on by the owner except the words
> quoted next. The last section lists the choices that are his. The text is written for the
> recommended answer to each.

### What the owner has said (2026-12-22)

- "isn't flags more of a union of enum values? I don't like flags, but I get it's value."
- "You can ONLY flags on a number with bitwise operations. It's like such an enum has synthetic members, which are the combos."
- "A flag enum is really a bool array for it's backing type, but backed by a number for efficiency reasons?"
- "I do think we need to expose bitwise operators as convenience, but getting it work with just the array first would be step 1?"

### What happens today

Measured at `b0fb333dc` with the `mist` binary built from that commit.

| Program | Today |
|---|---|
| `[Flags] public enum Access { Read, Write }` | refused by the C# compiler: `MIST0003: Attribute 'FlagsAttribute' is not valid on this declaration type` |
| `FileAttributes f = [FileAttributes.ReadOnly, FileAttributes.Hidden];` | `MIST0157`, an array is not a `FileAttributes` |
| `f[FileAttributes.Hidden]` | `MIST0354`, `FileAttributes` cannot be indexed |
| `(FileAttributes)3` | a present value that prints `ReadOnly, Hidden` |
| `f is FileAttributes.Hidden`, where `f` is `ReadOnly` and `Hidden` | `False` |
| `int n = f;` | refused by the C# compiler (`MIST0003`), although the enums spec's Requirement 7.1 accepts it |
| a `switch` over `FileAccess` with an arm for each member and no `_` | compiles; stops with `SwitchExpressionException` on `(FileAccess)0` |

## Glossary

- **Flag**: one on/off position in a number, that is, one bit. This document says "flag" for the position and keeps `switch` for the expression.
- **Flags_Enum**: an enum whose values are combinations of flags: a Mist enum declared with the word `flags`, or a .NET enum marked `[Flags]`. **Mist_Flags_Enum** and **NET_Flags_Enum** name the two where they differ.
- **Backing_Number**: the number a value of a Flags_Enum is stored as, of the enum's underlying type.
- **Combination**: a value of a Flags_Enum. It is the enum's own type, whether or not a member names it.
- **Flag_Member**: a member with exactly one flag on, such as `Read`.
- **Combined_Member**: a member with several flags on, such as `ReadWrite`.
- **Empty_Member**: a member with no flag on, such as `None`.
- **Unnamed_Flag**: a flag that is on in a value and on in no member of the enum. Only a value of a NET_Flags_Enum can have one.
- **Flags_Literal**: an array literal that builds a Combination rather than an array.
- **Expected type**: the type the surrounding code gives an expression, such as the declared type of the variable it initializes. The target-typed-new spec's Requirement 3 calls it the target type.
- **Compiler**: the Mist compiler, from source text to emitted code.

## Requirements

### Requirement 1: Declaring a Flags Enum

**User Story:** As a Mist developer, I want to say that an enum's members can be combined, so that ordinary enums keep their guarantee that a value is always one listed member.

```mist
public flags enum Access
{
    Read,
    Write
}

public enum Color
{
    Red,
    Green
}
```

`Access` can be combined. `Color` cannot, and nothing about it changes.

#### Acceptance Criteria

1. WHEN the word `flags` stands directly before `enum` in a declaration, after any attributes and modifiers, THE Compiler SHALL declare a Mist_Flags_Enum.
2. THE word `flags` SHALL stay usable as a name everywhere else, so `int flags = 4;` keeps compiling.
3. THE Compiler SHALL accept `flags enum` wherever it accepts `enum`, including nested in a type.
4. WHEN a .NET enum is marked `[Flags]`, THE Compiler SHALL treat it as a NET_Flags_Enum. A .NET enum without that mark is not one, whatever its members are called.
5. THE Compiler SHALL treat every other enum as the enums spec describes, unchanged.
6. IF the .NET attribute `[Flags]` is written on an enum declared in Mist, THEN THE Compiler SHALL report an error at the attribute that says to write `flags enum` instead.
7. Printing a parsed `flags enum` declaration as source and parsing it again SHALL give the same declaration.

### Requirement 2: The Backing Number

**User Story:** As a Mist developer, I want the compiler to insist on a whole number behind a flags enum, so that every member has a place for its on/off state.

```mist
public flags enum Access : ushort
{
    Read,
    Write
}

public flags enum Permission : string
{
    Read,
    Write
}
```

`Access` is accepted. `Permission` is refused: text has no on/off positions.

#### Acceptance Criteria

1. THE Compiler SHALL accept as the underlying type of a Mist_Flags_Enum exactly `byte`, `sbyte`, `short`, `ushort`, `int`, `uint`, `long` and `ulong`, or an alias of one.
2. IF the underlying type is anything else -- a `string`, a `char`, a `bool`, a `float`, `double` or `decimal`, a struct, a class, a refinement or a union -- THEN THE Compiler SHALL report an error naming the enum and that type, and saying that a flags enum needs a whole number.
3. WHERE no underlying type is written, THE Compiler SHALL infer it from the members that write a number, as the enums spec's Requirement 3 does. WHERE no member writes a number, it SHALL be `byte`. A member written as an array of members (Requirement 3.3) takes no part in this.
4. THE number of flags a Mist_Flags_Enum has room for SHALL be:

   | Type | Flags | Type | Flags |
   |---|---|---|---|
   | `byte` | 8 | `sbyte` | 7 |
   | `ushort` | 16 | `short` | 15 |
   | `uint` | 32 | `int` | 31 |
   | `ulong` | 64 | `long` | 63 |

   A signed type has one fewer because no member's value may be negative (Requirement 3.7).

### Requirement 3: What Members Mean

**User Story:** As a Mist developer, I want each member to be its own on/off flag without doing arithmetic, so that I cannot give two members overlapping values by accident.

```mist
public flags enum Access
{
    None = 0,
    Read,
    Write,
    ReadWrite = [Access.Read, Access.Write],
    Execute
}
```

The values are `None` 0, `Read` 1, `Write` 2, `ReadWrite` 3 and `Execute` 4.

#### Acceptance Criteria

1. WHEN a member writes no value, THE Compiler SHALL make it a Flag_Member for the flag just above the highest flag used by any number written or given before it, starting with the lowest flag. Members written as arrays are not counted. The count-on-by-one rule of the enums spec's Requirement 4 SHALL NOT apply to a Mist_Flags_Enum.
2. WHEN a member writes a whole-number literal, THE Compiler SHALL give it that value.
3. WHEN a member writes an array literal of members of the same enum, THE Compiler SHALL give it every flag that is on in any of them, wherever in the enum they are declared. `[]` SHALL give it no flag.
4. IF a member writes any other expression, THEN THE Compiler SHALL report an error saying to write a whole number or an array of members.
5. IF a Combined_Member has a flag that no Flag_Member of the enum names, THEN THE Compiler SHALL report an error naming the member. Each flag has a name of its own, so a value can always be read one flag at a time:

   ```mist
   public flags enum Access
   {
       Read = 1,
       All = 7
   }
   ```

   `All` is refused: its flags 2 and 4 have no member of their own.
6. IF two members have the same value, THEN THE Compiler SHALL report an error naming both, however each value was written.
7. IF a member's value is negative or does not fit the underlying type, THEN THE Compiler SHALL report an error. WHEN a member that writes no value has no flag left, the error SHALL name the member and the first wider type that has room, if there is one.
8. IF a member written as an array includes itself, directly or through other members, THEN THE Compiler SHALL report an error, as it does today for a member whose value depends on itself.
9. A member's name SHALL carry no meaning. A member called `None` that writes no value is a Flag_Member like any other; "nothing on" is written `None = 0` or `None = []`.
10. THE Compiler SHALL accept a Mist_Flags_Enum with no Empty_Member. The Combination with nothing on still exists and is written `[]`.

### Requirement 4: Building a Combination

**User Story:** As a Mist developer, I want to list the flags I want on, so that I can build a combination without knowing any numbers.

```mist
Access both = [Access.Read, Access.Write];
Access none = [];
Access more = [both, Access.Execute];

var typed = (Access)[Access.Read, Access.Write];

File.SetAttributes(
    path,
    [FileAttributes.ReadOnly, FileAttributes.Hidden]);
```

`more` has all three flags on. `typed` is an `Access`, not an array.

#### Acceptance Criteria

1. WHEN an array literal is written where a value of a Flags_Enum E is expected, THE Compiler SHALL build the Combination of type E in which a flag is on exactly when it is on in at least one element.
2. A value of E is expected in every position the target-typed-new spec's Requirement 3 lists, and also:
   - as an element of another Flags_Literal, or of an array literal whose element type is E;
   - as an arm of a `switch` expression, or the body of a lambda, whose own result is expected to be an E;
   - as the right side of `??` whose left side is an `E?`;
   - as the other operand of `==` or `!=` when one operand is an E;
   - as the operand of a cast to E. The cast `(E)[...]` SHALL have the type E, not `E?`;
   - inside the brackets of a flag read or write (Requirements 6 and 7);
   - as an attribute argument whose parameter or property has the type E, such as `[AttributeUsage([AttributeTargets.Class, AttributeTargets.Method])]`.
3. WHERE the expected type is `E?`, or another union with exactly one Flags_Enum member and no member that could take the literal as an array, THE Compiler SHALL build the Combination and place it in the union.
4. Each element SHALL be any expression that could be assigned to a variable of type E: a member, a variable, a call, a Combined_Member or another Flags_Literal. IF an element could not, THEN THE Compiler SHALL report an error at that element. A number is not an E.
5. Elements SHALL be evaluated once each, left to right. Their order and any repetition SHALL NOT affect the result.
6. `[]` SHALL build the Combination with nothing on, whether or not the enum has an Empty_Member.

### Requirement 5: When a Literal Stays an Array

**User Story:** As a Mist developer, I want every array literal that compiles today to keep its meaning, so that adding flags enums changes none of my arrays.

```mist
var list = [Access.Read, Access.Write];
Access[] same = [Access.Read, Access.Write];

Access[] wanted = LoadWanted();
Access rights = wanted;
```

`list` and `same` are arrays of two elements. The last line is refused: a variable that holds an array does not turn into a Combination.

#### Acceptance Criteria

1. WHERE no type is expected, as with `var`, an array literal of E SHALL be an `E[]`, as it is today.
2. WHERE an array type is expected, or a type that takes an array, such as `unknown`, a type parameter being inferred or a union with an array member, the literal SHALL be an array, as it is today.
3. WHEN a call could reach several overloads, THE Compiler SHALL first choose among them reading the literal as an array, exactly as it would choose for a variable of type `E[]`. Only when no overload can be called that way SHALL it read the literal as a Combination. So with `Show(Access one)` and `Show(Access[] many)`, the call `Show([Access.Read])` reaches `Show(Access[] many)`.
4. THE Compiler SHALL NOT convert a value of type `E[]` to E. A program combines the flags of an array with a loop and Requirement 7.
5. WHEN a value of type `E[]` is refused where an E is expected, the error SHALL say that a Combination is written as an array literal with the enum's type expected.

### Requirement 6: Reading a Flag

**User Story:** As a Mist developer, I want to ask whether one flag is on, so that I do not have to compare whole combinations.

```mist
Access rights = [Access.Read, Access.Execute];

bool read = rights[Access.Read];
bool readWrite = rights[Access.ReadWrite];
bool hidden = File.GetAttributes(path)[FileAttributes.Hidden];
```

`read` is true. `readWrite` is false, because `Write` is off.

#### Acceptance Criteria

1. WHEN `x` has a Flags_Enum type E and `m` is an expression that could be assigned to an E, THE expression `x[m]` SHALL have the type `bool` and be true exactly when every flag that is on in `m` is on in `x`.
2. `x` SHALL be any expression of type E, including a call result. IF `x` is an `E?` that has not been narrowed, THEN THE Compiler SHALL report an error, as for any other use of an optional value.
3. `x` SHALL be evaluated before `m`, each once.
4. IF `m` is written as an Empty_Member or as `[]`, THEN THE Compiler SHALL report an error saying that it names no flag, and that "nothing on" is asked with `x == []`. Such a test would always be true. WHERE `m` is another expression that turns out to have nothing on when the program runs, the result SHALL be true.

### Requirement 7: Changing a Flag

**User Story:** As a Mist developer, I want to turn one flag on or off in a variable, so that I do not have to list every other flag again.

```mist
Access rights = [Access.Read, Access.Write];
Access before = rights;

rights[Access.Write] = false;
rights[Access.Execute] = true;

file.Attributes[FileAttributes.Hidden] = true;
```

`rights` is now `Read` and `Execute`. `before` is still `Read` and `Write`. The last line, where `file` is a `FileInfo`, hides the file and leaves its other attributes alone.

#### Acceptance Criteria

1. WHEN `x[m] = value;` is written, where `x` has a Flags_Enum type E, `m` could be assigned to an E and `value` is a `bool`, THE program SHALL store in `x` the Combination that has every flag of `m` on if `value` is true, or off if it is false, and every other flag as it was, Unnamed_Flags included.
2. THE assignment gives `x` a new value. It SHALL NOT change any other variable that was given the same value, nor any member of E.
3. THE Compiler SHALL accept the assignment exactly where it accepts `x = [x, m];`, and SHALL give the same error where it does not. So a local, a field, an array element, a `ref` that may be written and a property with a setter are accepted. A readonly local, a readonly field, a property without a setter, a member of E and a call result are refused.
4. IF `m` is written as an Empty_Member or as `[]`, THEN THE Compiler SHALL report the error of Requirement 6.4.
5. THE expressions inside `x` that find what is written, then `m`, then `value` SHALL be evaluated in that order, each once. "Every other flag as it was" is read after them, just before the new value is stored.
6. A flag is not a variable of its own: `ref x[m]` and passing `x[m]` to a `ref` parameter SHALL be refused.

### Requirement 8: Looping Over the Flags That Are On

**User Story:** As a Mist developer, I want to visit each flag that is on, so that I can act on them one at a time.

```mist
Access rights = [Access.Execute, Access.ReadWrite];

foreach(Access one in rights)
{
    Console.WriteLine($"{one}");
}
```

This prints `Read`, `Write`, `Execute`.

#### Acceptance Criteria

1. WHEN a `foreach` loops over a value of a Flags_Enum E, the loop variable SHALL have the type E and take, once each, the Flag_Member of every flag that is on.
2. THE order SHALL be from the lowest flag to the highest, whatever order built the value.
3. Combined_Members and Empty_Members SHALL NOT be visited. A value with nothing on SHALL run the body no times.
4. THE loop SHALL visit the flags that were on when it started. Changing the variable inside the body SHALL NOT change what is visited.
5. WHERE a flag of a NET_Flags_Enum has no Flag_Member, the loop SHALL NOT visit it. WHERE several members name the same flag, the loop SHALL visit that flag once.
6. A Combination SHALL NOT thereby become an `IEnumerable<E>`: it can be looped over, and cannot be passed where a sequence is expected.

### Requirement 9: Equality, Text and Default

**User Story:** As a Mist developer, I want two values with the same flags on to be the same value, so that how I built one never matters.

```mist
Access first = [Access.Read, Access.Write];
Access second = [Access.Write, Access.Read];
Access all = [first, Access.Execute];

Console.WriteLine($"{first == second}");
Console.WriteLine($"{first}");
Console.WriteLine($"{all}");
```

This prints `True`, `ReadWrite` and `ReadWrite, Execute`.

#### Acceptance Criteria

1. `==`, `!=` and hashing SHALL compare which flags are on and nothing else. Equal values SHALL have equal hashes.
2. THE text of a value SHALL be:
   - the name of the member that has exactly its flags, if there is one;
   - otherwise, when every flag that is on is on in some member, the names found by going from the member with the largest value to the smallest and taking each member all of whose flags are on and still unaccounted for. The names SHALL be written smallest value first, joined by a comma and a space;
   - otherwise the Backing_Number, which is also the text of a value with nothing on when there is no Empty_Member: `0`.

   This is what a .NET flags enum prints in Mist today, so both kinds print by one rule. WHERE a NET_Flags_Enum has several members with one value, or members with negative values, the text SHALL be the one printed today.
3. A Flags_Enum SHALL have a default value exactly when one member is marked `default`, as the defaultability spec's Requirement 3.8 says of every enum. "Nothing on" SHALL NOT be a default that nobody wrote. A field that should start empty writes `public Access Rights = [];`.

### Requirement 10: `is` and `switch`

**User Story:** As a Mist developer, I want `is` to mean the same for a flags enum as for any other enum, so that arms of a `switch` never overlap by surprise.

```mist
Access rights = [Access.Read, Access.Write];

bool exactly = rights is Access.Read;
bool on = rights[Access.Read];

string text = rights switch
{
    Access.Read => "read only",
    _ when rights[Access.Write] => "can write",
    _ => "something else"
};
```

`exactly` is false, `on` is true, and `text` is `can write`.

#### Acceptance Criteria

1. `x is E.Member` SHALL be true exactly when `x == E.Member`: the same flags on, no more and no fewer. This is the enums spec's Requirement 8.1, and what a .NET flags enum does today.
2. A `switch` arm that names a member SHALL match under the same rule.
3. A `switch` over a Mist_Flags_Enum SHALL be complete when it has an arm that takes everything, or when its unguarded arms name every Combination the enum's flags can form. Naming every member is not enough in itself:

   ```mist
   public flags enum Door
   {
       Closed = 0,
       Locked,
       Alarmed
   }

   string text = door switch
   {
       Door.Closed => "closed",
       Door.Locked => "locked",
       Door.Alarmed => "alarmed"
   };
   ```

   This is refused, because `[Door.Locked, Door.Alarmed]` has no arm. Adding a member for that Combination and an arm for it, or a `_` arm, completes it.
4. A `switch` over a NET_Flags_Enum SHALL be complete only when it has an arm that takes everything, because .NET may return a value with an Unnamed_Flag.
5. THE error for an incomplete `switch` SHALL show a Combination that has no arm, or `_` where that would need an Unnamed_Flag, and SHALL say that members of a flags enum can be combined.
6. Criteria 3 to 5 SHALL hold wherever completeness is judged part by part: for an E inside an optional, a union or a tuple.
7. A list pattern SHALL NOT apply to a Combination in step 1, so `x is [Access.Read]` stays an error. The error SHALL say to write `x == [Access.Read]` or `x[Access.Read]`.

### Requirement 11: Numbers and Flags

**User Story:** As a Mist developer, I want to store a combination as a number and get it back, so that I can save it and send it.

```mist
int stored = rights;

Access? loaded = (Access)stored;
Access known = loaded ?? [];

Access? unknownFlag = (Access)64;
```

`known` equals `rights`. `unknownFlag` is `void`, because no member of `Access` names that flag.

#### Acceptance Criteria

1. A value of any Flags_Enum SHALL convert implicitly to its Backing_Number, as the enums spec's Requirement 7.1 says of every enum.
2. A number SHALL NOT convert implicitly to a Flags_Enum. The cast `(E)number` SHALL accept the operands the enums spec's Requirements 15.3 and 15.4 accept, and SHALL have the type `E?`.
3. WHERE E is a Mist_Flags_Enum, the cast SHALL give the Combination with that Backing_Number when every flag that is on in it has a Flag_Member, and `void` otherwise. `(E)0` SHALL give the Combination with nothing on.
4. WHERE E is a NET_Flags_Enum, the cast SHALL always give a present value with that Backing_Number, Unnamed_Flags included.
5. Every value of a Mist_Flags_Enum SHALL therefore be a combination of its Flag_Members, and THE Compiler SHALL produce no way for a program to fail when it runs in this feature: a number that is not a Combination is `void`, never an exception.
6. For every value `x` of a Flags_Enum E, `(E)number` with the number `x` converts to SHALL give `x` back.
7. This Requirement SHALL replace the enums spec's Requirement 15.9, and Requirements 15.5 and 15.6 for a Flags_Enum.

### Requirement 12: .NET Flags Enums

**User Story:** As a Mist developer calling .NET, I want its flags enums to work like mine, so that I can use .NET methods that take several options at once.

```mist
FileAttributes found = File.GetAttributes(path);

if(found[FileAttributes.Hidden])
{
    found[FileAttributes.Hidden] = false;
    File.SetAttributes(path, found);
}
```

#### Acceptance Criteria

1. Requirements 4 to 11 SHALL hold for every NET_Flags_Enum. Requirements 2 and 3 judge Mist declarations only: .NET enums with negative values, aliases or masks SHALL be taken as they are.
2. A Flags_Enum SHALL stay one type. A .NET method that takes or returns a `FileAttributes` SHALL keep its signature, and passing or receiving one member SHALL keep working as it does today.
3. WHEN .NET returns a value with an Unnamed_Flag, THE program SHALL keep it: the value compares, converts to its number and is passed back to .NET with that flag still on. It prints as its number (Requirement 9.2), and a loop passes over that flag (Requirement 8.5).
4. A .NET enum not marked `[Flags]` SHALL keep the member lookup of the enums spec's Requirement 15.

### Requirement 13: What Stays the Same

**User Story:** As a Mist developer, I want a flags enum to be an enum in every other way, so that I have nothing else to learn.

#### Acceptance Criteria

1. Every rule the enums spec and other specs state for an enum SHALL hold for a Flags_Enum, except where this document says otherwise. That includes member access, use as a type, visibility, extension blocks, relational comparison and the refusal of a newtype over an enum.
2. A valid program that compiles today SHALL compile and print the same, except for the programs listed under "Programs That Change".

### Requirement 14: What Step 1 Leaves Open

**User Story:** As a Mist developer, I want the bitwise operators to be a shorter spelling of the array form when they come, so that nothing I learn in step 1 has to be unlearned.

#### Acceptance Criteria

1. Step 1 SHALL add no operator and SHALL give no other meaning to `|`, `&`, `~` or `^`.
2. Every value step 2's operators could produce SHALL already have a meaning in step 1: "every flag of `a` and `b`" is `[a, b]`.
3. `|` between types SHALL keep meaning a union of types, and `^` before a value SHALL keep meaning "from the end".

`design.md` outlines step 2. It is not specified here.

### Requirement 15: Sample and Book

**User Story:** As a Mist developer, I want a running example and a chapter, so that I can learn the feature and see that it works.

#### Acceptance Criteria

1. A sample named `Flags` SHALL demonstrate Requirements 3, 4, 6, 7, 8, 9, 10 and 11 on a Mist_Flags_Enum and on a NET_Flags_Enum, printing labelled output, and SHALL be part of `AllFeaturesV2`.
2. THE book SHALL document flags enums in the Enums chapter, and SHALL correct the attributes chapter's row that shows `[Flags] enum Permissions { }` as valid.

## Programs That Change

One kind of program that compiles today is refused under this document.

**A `switch` over a .NET flags enum that lists every member and has no `_` arm** (Requirement 10.4), including one inside an optional, a union or a tuple:

```mist
string text = access switch
{
    FileAccess.Read => "r",
    FileAccess.Write => "w",
    FileAccess.ReadWrite => "rw"
};
```

Today it compiles, and runs as long as only listed values arrive. With any other value the program stops with a .NET `SwitchExpressionException`. The switch-expressions spec's Requirement 6.1 already asks that arms cover every possible value, and Mist has no exceptions, so this document follows it. The fix is to add a `_` arm.

Nothing else changes meaning. Every other program in this document that behaves differently is refused today. In particular, `(E)number` for a .NET flags enum gives what it gives on `main` today.

## Not Covered

- The bitwise operators, on flags enums or on whole numbers (step 2).
- Patterns that test single flags, such as "at least `Read`". Requirement 10.7 keeps the list-pattern form free for them.
- Attributes on individual members, which Mist enums do not have.
- Moving any existing sample or Standard type to a flags enum.

## Open Questions for the Owner

Four choices, most important first. The requirements above are written for each recommendation.

### Question 1: How does a Mist enum say its members can be combined?

```mist
public flags enum Access
{
    Read,
    Write
}
```

| Option | What the program gets |
|---|---|
| **A. The word `flags`** (recommended) | A Mist word for a Mist rule. It works the same for any backend, and `flags` stays usable as a name elsewhere. `[Flags]` on a Mist enum is an error that says what to write. |
| B. The attribute `[Flags]` | The spelling C# programmers know, and the one the book shows today. It would be the first attribute that changes what a Mist program means: the book says the compiler does not interpret attributes. |

Recommendation: **A**. Choosing B changes Requirement 1 and the declarations in the examples, and nothing else.

### Question 2: Can one flag be changed in a variable?

```mist
Access rights = [Access.Read, Access.Write];
rights[Access.Write] = false;
```

| Option | What the program gets |
|---|---|
| **A. Yes** (recommended) | The variable gets a new value; other variables and the members are untouched. It follows from seeing the value as an array of `bool`, and it works on a property such as `file.Attributes`. |
| B. No, values are only built whole | Nothing about an enum can look changeable. But step 1 then has no short way to turn a flag off: the program must rebuild the value in a loop until step 2 brings `&` and `~`. |

Recommendation: **A**. Choosing B removes Requirement 7.

### Question 3: May two members of a flags enum have the same value?

```mist
public flags enum Access
{
    Read = 1,
    View = 1
}
```

Two records disagree about enums in general. The enums spec's Requirement 4.4 accepts equal values. The compiler refuses them when both are written as numbers (`MIST0167`) and accepts them when one is written as `View = Access.Read`.

| Option | What the program gets |
|---|---|
| **A. Refused** (recommended) | Each combination has at most one name, so printing never has to pick one. It is what the compiler does today for written numbers. |
| B. Accepted | An old name can live on beside a new one. Printing would use the member declared first. |

Recommendation: **A** for flags enums. Which record is right for ordinary enums is a separate question, and this document does not settle it.

### Question 4: In step 2, do the bitwise operators also work on whole numbers?

```mist
Access both = Access.Read | Access.Write;
int low = number & 255;
```

| Option | What the program gets |
|---|---|
| **A. Flags enums only, for now** (recommended) | The first line. The operators are a shorter spelling of the array form and nothing else. |
| B. Whole numbers too | Both lines, and probably shifts. That is a feature of its own, with its own questions about narrow types and signs. The standard-library spec's Requirement 13.1 puts it off to "a later stdlib version". |

Recommendation: **A**. Nothing in step 1 depends on the answer.
