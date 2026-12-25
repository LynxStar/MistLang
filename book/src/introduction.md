# Mist

Mist is a programming language for .NET that compiles to C#. Its type system
lets you specify which values a method accepts, how it can fail and who
owns each resource.

## Get Started

1. [Install Mist](getting-started/installation.md) and [set up your editor](tooling/editor-support.md).
2. [Run your first program](getting-started/hello-world.md) with `mist run`.
3. [Organize a project](getting-started/project-structure.md) or try [top-level statements](getting-started/top-level-statements.md).

Read the [design tenets](tenets.md) or see [what’s new](updates/index.md).

<div class="mist-tour">

## A glimpse of Mist

### Type Aliases

A [type alias](type-system/type-aliases.md) gives an existing type another
name. A `type` declaration can also define a generic alias by leaving
one or more type arguments open.

{{#tabs }}
{{#tab name="Mist" }}
```mist
{{#include ../snippets/introduction/glimpse/aliases.mist:6:7}}
```

```mist
{{#include ../snippets/introduction/glimpse/aliases.mist:13:18}}
```
{{#endtab }}
{{#tab name="Emitted C#" }}
```csharp
{{#include ../snippets/introduction/glimpse/aliases.cs:10:15}}
```
{{#endtab }}
{{#tab name="Full program" }}
```mist
{{#include ../snippets/introduction/glimpse/aliases.mist}}
```
{{#endtab }}
{{#endtabs }}

`AccountId` and `int` are interchangeable. `ByAccount<T>` fixes the key type
and leaves the value type open. Both `names` and `lookup` refer to the same
`Dictionary<int, string>`.

### Newtypes

A [newtype](type-system/newtypes.md) clones an existing type under a
distinct identity. Writing `= new int` gives each newtype its own copy of
the members and operators of `int`.

{{#tabs }}
{{#tab name="Mist" }}
```mist
{{#include ../snippets/introduction/glimpse/ids.mist:5:6}}
```

```mist
{{#include ../snippets/introduction/glimpse/ids.mist:10:13}}
```

```mist
{{#include ../snippets/introduction/glimpse/ids.mist:17:19}}
```
{{#endtab }}
{{#tab name="Emitted C#" }}
```csharp
{{#include ../snippets/introduction/glimpse/ids.cs:209:212}}
```

```csharp
{{#include ../snippets/introduction/glimpse/ids.cs:216:218}}
```
{{#endtab }}
{{#tab name="Full program" }}
```mist
{{#include ../snippets/introduction/glimpse/ids.mist}}
```
{{#endtab }}
{{#endtabs }}

The declared types tell Mist how to interpret the literals `42` and `7`.
Mist rejects `GrantAccess(project, user)` because the IDs are reversed.
An existing `int` variable needs an explicit cast to `UserId`.

### Type Unions

A [type union](type-system/type-unions.md) lists the types a value can have.
`int | string` accepts either an integer or a string.

{{#tabs }}
{{#tab name="Mist" }}
```mist
{{#include ../snippets/introduction/glimpse/union.mist:5:5}}
```

```mist
{{#include ../snippets/introduction/glimpse/union.mist:9:16}}
```

```mist
{{#include ../snippets/introduction/glimpse/union.mist:20:21}}
```
{{#endtab }}
{{#tab name="Emitted C#" }}
```csharp
{{#include ../snippets/introduction/glimpse/union.cs:7:10}}
```

```csharp
{{#include ../snippets/introduction/glimpse/union.cs:14:15}}
```
{{#endtab }}
{{#tab name="Full program" }}
```mist
{{#include ../snippets/introduction/glimpse/union.mist}}
```
{{#endtab }}
{{#endtabs }}

**Output**

```text
Port 443
https
```

The `switch` matches each type and binds its value to `port` or `name`.
Mist checks
[exhaustiveness](type-system/switch-expressions.md) against the union.
Remove the second arm and the compiler warns that `string` is missing.

### Optional Types

Mist has no `null`. The [optional type](type-system/optional-types.md)
`T?` means `T | void`, where the single value of [`void`](basics/void-type.md)
represents absence.

{{#tabs }}
{{#tab name="Mist" }}
```mist
{{#include ../snippets/introduction/glimpse/optional.mist:9:15}}
```
{{#endtab }}
{{#tab name="Emitted C#" }}
```csharp
{{#include ../snippets/introduction/glimpse/optional.cs:9:14}}
```
{{#endtab }}
{{#tab name="Full program" }}
```mist
{{#include ../snippets/introduction/glimpse/optional.mist}}
```
{{#endtab }}
{{#endtabs }}

**Output**

```text
5
0
```

In C#, `string?` annotates a reference and `int?` means `Nullable<int>`.
In Mist, both use the same union rule. The assignment from `label` to
`name` needs no conversion because their types are identical.

Mist rejects `name.Length` because `void` has no `Length`. The operator `?.`
reads the member when the value is present and yields `void` otherwise.
`??` supplies the fallback when the value is absent.

### Refinement Types

A [refinement type](type-system/refinement-types.md) restricts an existing
type to the values that satisfy a condition. A parameter of type `Percent`
requires the caller to prove that its argument lies between 0 and 100 inclusive.

{{#tabs }}
{{#tab name="Mist" }}
```mist
{{#include ../snippets/introduction/glimpse/volume.mist:5:5}}
```

```mist
{{#include ../snippets/introduction/glimpse/volume.mist:9:21}}
```
{{#endtab }}
{{#tab name="Emitted C#" }}
```csharp
{{#include ../snippets/introduction/glimpse/volume.cs:7:21}}
```
{{#endtab }}
{{#tab name="Full program" }}
```mist
{{#include ../snippets/introduction/glimpse/volume.mist}}
```
{{#endtab }}
{{#endtabs }}

**Output** for `Apply(42)`

```text
50
42
```

`is Percent p` tests the condition at runtime. If it succeeds, `p` has type
`Percent` inside the branch. The C# backend represents both `x` and `p`
as integers.

| Call in `Apply` | Compiler decision |
| --- | --- |
| `AdjustVolume(50)` | Accepted. The literal is in range. |
| `AdjustVolume(-20)` | Compile-time error. The minimum is 0. |
| `AdjustVolume(200)` | Compile-time error. The maximum is 100. |
| `AdjustVolume(x)` before the test | Compile-time error. The parameter `x` could be any `int`. |
| `AdjustVolume(p)` inside the branch | Accepted. The pattern established the range. |

#### Flow Analysis

[Flow analysis](type-system/refinement-types.md#proof-follows-the-program)
tracks what must be true at each point in the program. An ordinary comparison
can establish a refinement without an explicit `is Percent` test.

{{#tabs }}
{{#tab name="Mist" }}
```mist
{{#include ../snippets/introduction/glimpse/volume.mist:23:30}}
```
{{#endtab }}
{{#tab name="Emitted C#" }}
```csharp
{{#include ../snippets/introduction/glimpse/volume.cs:23:30}}
```
{{#endtab }}
{{#tab name="Full program" }}
```mist
{{#include ../snippets/introduction/glimpse/volume.mist}}
```
{{#endtab }}
{{#endtabs }}

**Output** for `ApplyInRange(69)`

```text
69
99
```

Inside the branch, `x` ranges from 20 to 69, so `x + 30` ranges from 50 to 99.
Both calls compile without an extra range check. Change `30` to `32` and the
diagnostic identifies the failing case, `x == 69`, which would produce 101.

#### Parameter Constraints

A [`where` clause](type-system/refinement-types.md#ad-hoc-refinement-constraints)
can refine a parameter for a single method. Its bounds can refer to other
arguments in the same call.

{{#tabs }}
{{#tab name="Mist" }}
```mist
{{#include ../snippets/introduction/glimpse/bounds.mist:7:20}}
```
{{#endtab }}
{{#tab name="Emitted C#" }}
```csharp
{{#include ../snippets/introduction/glimpse/bounds.cs:7:19}}
```
{{#endtab }}
{{#tab name="Full program" }}
```mist
{{#include ../snippets/introduction/glimpse/bounds.mist}}
```
{{#endtab }}
{{#endtabs }}

In `Last`, the check `data.Length > 0` proves that `data.Length - 1` is a valid
index. `Last([10, 20, 30])` prints `30`. Passing `data.Length` itself to `At`
violates the strict upper bound.

#### Refinement Predicates

A predicate is the condition a value must satisfy. Mist supports literal
patterns and comparisons, which you can combine with `and`, `or` and `not`.

{{#tabs }}
{{#tab name="Mist" }}
```mist
{{#include ../snippets/introduction/glimpse/predicates.mist:5:13}}
```
{{#endtab }}
{{#tab name="Emitted C#" }}
```csharp
{{#include ../snippets/introduction/glimpse/predicates.cs:9:16}}
```
{{#endtab }}
{{#tab name="Full program" }}
```mist
{{#include ../snippets/introduction/glimpse/predicates.mist}}
```
{{#endtab }}
{{#endtabs }}

`Port` inherits the lower bound from `Positive` and adds an upper bound of
65535. `NonZero` excludes one value, while `Enabled` accepts only `true`.
`Outside` accepts precisely the integers that `Percent` excludes.

#### String Refinements

A string refinement can require a value to match a regular expression.
A pattern in backticks matches the entire string.

{{#tabs }}
{{#tab name="Mist" }}
```mist
{{#include ../snippets/introduction/glimpse/patterns.mist:5:5}}
```

```mist
{{#include ../snippets/introduction/glimpse/patterns.mist:9:13}}
```

```mist
{{#include ../snippets/introduction/glimpse/patterns.mist:17:18}}
```
{{#endtab }}
{{#tab name="Emitted C#" }}
```csharp
{{#include ../snippets/introduction/glimpse/patterns.cs:7:16}}
```

```csharp
{{#include ../snippets/introduction/glimpse/patterns.cs:20:21}}
```
{{#endtab }}
{{#tab name="Full program" }}
```mist
{{#include ../snippets/introduction/glimpse/patterns.mist}}
```
{{#endtab }}
{{#endtabs }}

**Output**

```text
LHR
Invalid airport code
```

`[A-Z]{3}` requires exactly three uppercase letters. The runtime check
accepts `"LHR"` and rejects `"LH1"`. Assigning `"LH1"` directly to
`AirportCode` is a compile-time error.

#### Unions of Refined Types

Each alternative in a union can have its own predicate. Refining both
alternatives of the earlier `Service` union limits which integers and
strings `Describe` accepts.

{{#tabs }}
{{#tab name="Mist" }}
```mist
{{#include ../snippets/introduction/glimpse/services.mist:5:8}}
```

```mist
{{#include ../snippets/introduction/glimpse/services.mist:12:19}}
```
{{#endtab }}
{{#tab name="Emitted C#" }}
```csharp
{{#include ../snippets/introduction/glimpse/services.cs:7:10}}
```
{{#endtab }}
{{#tab name="Full program" }}
```mist
{{#include ../snippets/introduction/glimpse/services.mist}}
```
{{#endtab }}
{{#endtabs }}

`Describe(443)` and `Describe("https")` still compile. Mist rejects
`Describe(0)` and `Describe("HTTPS")` at the call site.

### The Top Type

Mist's [top type](advanced/unknown-type.md), `unknown`, can hold a value
of any type. A pattern must establish the concrete type before you can use
its members or operators.

{{#tabs }}
{{#tab name="Mist" }}
```mist
{{#include ../snippets/introduction/glimpse/box.mist:13:16}}
```
{{#endtab }}
{{#tab name="Emitted C#" }}
```csharp
{{#include ../snippets/introduction/glimpse/box.cs:24:32}}
```
{{#endtab }}
{{#tab name="Full program" }}
```mist
{{#include ../snippets/introduction/glimpse/box.mist}}
```
{{#endtab }}
{{#endtabs }}

`value + 1` would be a compile-time error. Inside the branch, `i` is an
`int` and integer addition is available. `PrintNext(42)` prints `43`.

#### Widening Generic Types

A [widened view](advanced/unknown-type.md#widening-a-generic-container)
lets code read a generic container even when it doesn't know the element
type. The compiler blocks writes that depend on that type.

{{#tabs }}
{{#tab name="Mist" }}
```mist
{{#include ../snippets/introduction/glimpse/box.mist:5:9}}
```

```mist
{{#include ../snippets/introduction/glimpse/box.mist:20:28}}
```
{{#endtab }}
{{#tab name="Emitted C#" }}
```csharp
{{#include ../snippets/introduction/glimpse/box.cs:5:15}}
```

```csharp
{{#include ../snippets/introduction/glimpse/box.cs:36:45}}
```
{{#endtab }}
{{#tab name="Full program" }}
```mist
{{#include ../snippets/introduction/glimpse/box.mist}}
```
{{#endtab }}
{{#endtabs }}

**Output**

```text
43
7
```

`PrintNext` narrows the value to `int`. Assigning `view.Value = 7`
is illegal even though `7` happens to fit. Narrowing the container to
`Box<int>` permits the write, and the original box now holds `7`.

### Arrays and Bounds

#### Dependent Types

A [dependent type](type-system/dependent-types.md) takes a value as a type
argument. In an array type, `int[2]` specifies a fixed length of two and
`int[N]` takes its length from the value `N`.

{{#tabs }}
{{#tab name="Mist" }}
```mist
{{#include ../snippets/introduction/glimpse/frames.mist:5:5}}
```

```mist
{{#include ../snippets/introduction/glimpse/frames.mist:9:16}}
```

```mist
{{#include ../snippets/introduction/glimpse/frames.mist:31:34}}
```
{{#endtab }}
{{#tab name="Emitted C#" }}
```csharp
{{#include ../snippets/introduction/glimpse/frames.cs:7:13}}
```

```csharp
{{#include ../snippets/introduction/glimpse/frames.cs:30:33}}
```
{{#endtab }}
{{#tab name="Full program" }}
```mist
{{#include ../snippets/introduction/glimpse/frames.mist}}
```
{{#endtab }}
{{#endtabs }}

`N:Channels` restricts the length to 1 through 64. Using the same `N`
in both parameters requires equal lengths. Mist infers `N = 2` from `left`
and rejects an `int[8]` destination even though 8 is a valid channel count.

#### Runtime Dependent Types

A [runtime dependent type](type-system/dependent-types.md#values-known-only-when-the-program-runs)
can depend on a value the compiler cannot know, such as a length read from
a file header. The compiler can still check that two arrays share that length.

{{#tabs }}
{{#tab name="Mist" }}
```mist
{{#include ../snippets/introduction/glimpse/frames.mist:18:27}}
```
{{#endtab }}
{{#tab name="Emitted C#" }}
```csharp
{{#include ../snippets/introduction/glimpse/frames.cs:15:26}}
```
{{#endtab }}
{{#tab name="Full program" }}
```mist
{{#include ../snippets/introduction/glimpse/frames.mist}}
```
{{#endtab }}
{{#endtabs }}

After the early return, flow analysis proves `count` satisfies `Channels`.
Both arrays have length `count`, and the lower bound of 1 makes `count - 1`
a valid index. Mist can prove all three facts without knowing the actual
count. `Process(8)` prints `42`. `Process(0)` returns before either allocation.

#### Array Initialization

[Definite assignment](type-system/definite-assignment.md) requires every
element to have a value before the array can be read. A bare allocation
such as `new int[6]` requires a [stampable](type-system/stampability.md)
element type, one whose default can safely fill every slot.

{{#tabs }}
{{#tab name="Mist" }}
```mist
{{#include ../snippets/introduction/glimpse/seats.mist:5:9}}
```

```mist
{{#include ../snippets/introduction/glimpse/seats.mist:15:17}}
```
{{#endtab }}
{{#tab name="Emitted C#" }}
```csharp
{{#include ../snippets/introduction/glimpse/seats.cs:5:14}}
```

```csharp
{{#include ../snippets/introduction/glimpse/seats.cs:20:21}}
```
{{#endtab }}
{{#tab name="Full program" }}
```mist
{{#include ../snippets/introduction/glimpse/seats.mist}}
```
{{#endtab }}
{{#endtabs }}

C# allows `new Seat[6]` and initializes the references to `null`. Mist rejects
that allocation. The [initializer](type-system/definite-assignment.md#initializer-based-array-construction)
receives each index and constructs six distinct seats, labelled `A1` through `A6`.

### Error Handling

#### Result Types

[`Result<T, E>`](standard-library/results.md) records success with a value
of type `T` or failure with an error of type `E`. Returning a value that
matches exactly one alternative selects that case.

{{#tabs }}
{{#tab name="Mist" }}
```mist
{{#include ../snippets/introduction/glimpse/results.mist:5:5}}
```

```mist
{{#include ../snippets/introduction/glimpse/results.mist:9:13}}
```
{{#endtab }}
{{#tab name="Emitted C#" }}
```csharp
{{#include ../snippets/introduction/glimpse/results.cs:7:16}}
```
{{#endtab }}
{{#tab name="Full program" }}
```mist
{{#include ../snippets/introduction/glimpse/results.mist}}
```
{{#endtab }}
{{#endtabs }}

`AsPercent(0)` succeeds with zero. `AsPercent(101)` fails with an `Error`.
A Result records which case it holds even if `T` and `E` are the same type.

#### Error Propagation

Postfix `!` extracts a successful value or immediately returns the failure
from the enclosing method. A caller can handle either case with `switch`.

{{#tabs }}
{{#tab name="Mist" }}
```mist
{{#include ../snippets/introduction/glimpse/results.mist:15:28}}
```
{{#endtab }}
{{#tab name="Emitted C#" }}
```csharp
{{#include ../snippets/introduction/glimpse/results.cs:18:32}}
```
{{#endtab }}
{{#tab name="Full program" }}
```mist
{{#include ../snippets/introduction/glimpse/results.mist}}
```
{{#endtab }}
{{#endtabs }}

**Output** for `Show(0)` and `Show(101)`

```text
0%
Expected 0 through 100
```

`Format` changes the success type from `Percent` to `string` and preserves
the error type. For `101`, `!` returns the
error before the formatting expression runs. In C#, postfix `!` suppresses
a nullable warning. In Mist it changes control flow.

#### Panic-Free Arithmetic

Integer division produces a number when Mist can prove the operation is
safe. If division can fail, the expression has a Result type.

{{#tabs }}
{{#tab name="Mist" }}
```mist
{{#include ../snippets/updates/2026-12-16/division.mist:7:17}}
```

```mist
{{#include ../snippets/updates/2026-12-16/division.mist:27:29}}
```
{{#endtab }}
{{#tab name="Emitted C#" }}
```csharp
{{#include ../snippets/updates/2026-12-16/division.cs:7:15}}
```

```csharp
{{#include ../snippets/updates/2026-12-16/division.cs:29:31}}
```
{{#endtab }}
{{#tab name="Full program" }}
```mist
{{#include ../snippets/updates/2026-12-16/division.mist}}
```
{{#endtab }}
{{#endtabs }}

**Output**

```text
5
True
```

With unrestricted integers, `PerPerson` returns `Result<int, DivisionError>`.
In `Split`, a positive divisor rules out division by zero and the overflow
case of the smallest signed integer divided by −1. The result is an `int`.
A provably invalid expression such as `20 / 0` is a compile-time error.

### Effects and Context

#### Purity

A [pure function](advanced/purity.md) has no observable side effects and
produces the same outcome for the same inputs. It can still mutate an object
it creates internally, such as the `Counter` in `Sum`.

{{#tabs }}
{{#tab name="Mist" }}
```mist
{{#include ../snippets/introduction/glimpse/effects.mist:5:11}}
```

```mist
{{#include ../snippets/introduction/glimpse/effects.mist:15:21}}
```
{{#endtab }}
{{#tab name="Emitted C#" }}
```csharp
{{#include ../snippets/introduction/glimpse/effects.cs:5:24}}
```

```csharp
{{#include ../snippets/introduction/glimpse/effects.cs:28:34}}
```
{{#endtab }}
{{#tab name="Full program" }}
```mist
{{#include ../snippets/introduction/glimpse/effects.mist}}
```
{{#endtab }}
{{#endtabs }}

`local` limits `Add` to the counter's own state. `local readonly` lets
`Read` inspect that state without changing it. `Sum` creates the counter,
so both calls are legal inside `pure`. `Sum(19, 23)` returns `42`. The caller
can print the result, but writing to the console inside `Sum` would be a
compile-time error.

#### Structured Context

[Structured context](advanced/structured-context.md) makes a scoped value
available through a call chain. A method declares the type it needs with
`with`, and the compiler checks that callers supply it.

{{#tabs }}
{{#tab name="Mist" }}
```mist
{{#include ../snippets/introduction/glimpse/context.mist:5:5}}
```

```mist
{{#include ../snippets/introduction/glimpse/context.mist:9:15}}
```
{{#endtab }}
{{#tab name="Emitted C#" }}
```csharp
{{#include ../snippets/introduction/glimpse/context.cs:56:65}}
```
{{#endtab }}
{{#tab name="Full program" }}
```mist
{{#include ../snippets/introduction/glimpse/context.mist}}
```
{{#endtab }}
{{#endtabs }}

`Route` requires an `Origin`. The requirement passes through `Ticket`
even though `Ticket` has no origin parameter. The exact type is the key,
so a plain `string` cannot supply an `Origin`.

##### Nested Contexts

A `with` declaration supplies a value for the rest of its scope. A nested
`with` block temporarily replaces the value for that type.

{{#tabs }}
{{#tab name="Mist" }}
```mist
{{#include ../snippets/introduction/glimpse/context.mist:19:27}}
```
{{#endtab }}
{{#tab name="Emitted C#" }}
```csharp
{{#include ../snippets/introduction/glimpse/context.cs:69:95}}
```
{{#endtab }}
{{#tab name="Full program" }}
```mist
{{#include ../snippets/introduction/glimpse/context.mist}}
```
{{#endtab }}
{{#endtabs }}

**Output**

```text
LHR to JFK
CDG to JFK
LHR to JFK
```

Leaving the inner block restores `london` as the `Origin` for the final call.

### Generic Types

#### Associated Types

An [associated type](type-system/associated-types.md) is a type member
chosen by the implementation of an [abstract type](object-model/abstract-types.md).
Generic code can refer to that member through a type parameter.

{{#tabs }}
{{#tab name="Mist" }}
```mist
{{#include ../snippets/introduction/glimpse/cursor.mist:5:10}}
```

```mist
{{#include ../snippets/introduction/glimpse/cursor.mist:29:34}}
```
{{#endtab }}
{{#tab name="Emitted C#" }}
```csharp
{{#include ../snippets/introduction/glimpse/cursor.cs:5:11}}
```

```csharp
{{#include ../snippets/introduction/glimpse/cursor.cs:59:65}}
```
{{#endtab }}
{{#tab name="Full program" }}
```mist
{{#include ../snippets/introduction/glimpse/cursor.mist}}
```
{{#endtab }}
{{#endtabs }}

`type Cursor : struct` requires each `ISequence` implementation to supply
a struct named `Cursor`. For `Second(new Counter())`, `T.Cursor` resolves
to `Counter.Cursor`. Its `Index` is `1`.

#### Variadic Types

A [variadic type parameter](type-system/variadics.md) represents an
ordered sequence of types. `params T` collects the sequence and `T...`
expands it in a tuple or function signature.

{{#tabs }}
{{#tab name="Mist" }}
```mist
{{#include ../snippets/introduction/glimpse/values.mist:5:12}}
```

```mist
{{#include ../snippets/introduction/glimpse/values.mist:18:22}}
```
{{#endtab }}
{{#tab name="Emitted C#" }}
```csharp
{{#include ../snippets/introduction/glimpse/values.cs:9:12}}
```
{{#endtab }}
{{#tab name="Full program" }}
```mist
{{#include ../snippets/introduction/glimpse/values.mist}}
```
{{#endtab }}
{{#endtabs }}

`Row<string, int>` requires a callback taking a string and an integer.
`Row<int, int, int>` requires three integers. `fields...` passes the
stored values as separate arguments. Mist checks the count, order and
types at each call. It infers `string` for `code` (`"A7"`) and `int` for `sum` (`9`).

### Ownership and Lifetimes

#### Owned Types

Declaring a class or struct [`owned`](advanced/ownership.md#owned-types)
gives each value a single owner. Applying `owned` to a local cannot turn a
shared class into an owned type.

{{#tabs }}
{{#tab name="Mist" }}
```mist
{{#include ../snippets/introduction/glimpse/pages.mist:5:9}}
```
{{#endtab }}
{{#tab name="Emitted C#" }}
```csharp
{{#include ../snippets/introduction/glimpse/pages.cs:5:20}}
```
{{#endtab }}
{{#tab name="Full program" }}
```mist
{{#include ../snippets/introduction/glimpse/pages.mist}}
```
{{#endtab }}
{{#endtabs }}

Assigning a `Page` to another owner moves it. The compiler rejects further
uses of the original binding until it receives a new value.

#### Borrowing and Moves

A [borrow](advanced/ownership.md#passing-owned-values) grants temporary
access to an owned value, while a move transfers ownership. The parameter
modifier tells you which happens at a call.

{{#tabs }}
{{#tab name="Mist" }}
```mist
{{#include ../snippets/introduction/glimpse/pages.mist:38:40}}
```

```mist
{{#include ../snippets/introduction/glimpse/pages.mist:44:47}}
```
{{#endtab }}
{{#tab name="Emitted C#" }}
```csharp
{{#include ../snippets/introduction/glimpse/pages.cs:51:64}}
```

```csharp
{{#include ../snippets/introduction/glimpse/pages.cs:68:71}}
```
{{#endtab }}
{{#tab name="Full program" }}
```mist
{{#include ../snippets/introduction/glimpse/pages.mist}}
```
{{#endtab }}
{{#endtabs }}

**Output**

```text
8
8
```

- `borrowed` gives `Edit` exclusive access to change the page. The caller gets the same page back, now numbered 8.
- `frozen` lets `Inspect` read the page and guarantees it stays unchanged during the loan.
- `owned` moves the page into `Print`. A subsequent `Inspect(page)` would be a compile-time error.

#### Exchange Operators

The [exchange operators](advanced/ownership.md#moving-out-of-a-field-the-exchange-operators)
move an owned value out of a location and specify what replaces it in the
same operation. Here `pending` is a `Page?` field.

{{#tabs }}
{{#tab name="Mist" }}
```mist
{{#include ../snippets/introduction/glimpse/pages.mist:19:33}}
```
{{#endtab }}
{{#tab name="Emitted C#" }}
```csharp
{{#include ../snippets/introduction/glimpse/pages.cs:32:46}}
```
{{#endtab }}
{{#tab name="Full program" }}
```mist
{{#include ../snippets/introduction/glimpse/pages.mist}}
```
{{#endtab }}
{{#endtabs }}

| Expression | Effect |
| --- | --- |
| `pending :=: other` | Swaps the two values. `borrowed ref` gives the method access to the caller's location. |
| `pending =: next` | Stores `next` and returns the previous contents of `pending`. |
| `page := pending` | Moves the contents into `page` and leaves the default value, `void`, in `pending`. |

#### Substructural Types and Drop Semantics

A [substructural discipline](advanced/drop-semantics.md) controls how
often a value's `Drop()` method runs and whether ownership can be shared.
`linear` requires exactly one drop.

{{#tabs }}
{{#tab name="Mist" }}
```mist
{{#include ../snippets/introduction/glimpse/tasks.mist:5:13}}
```
{{#endtab }}
{{#tab name="Emitted C#" }}
```csharp
{{#include ../snippets/introduction/glimpse/tasks.cs:5:19}}
```
{{#endtab }}
{{#tab name="Full program" }}
```mist
{{#include ../snippets/introduction/glimpse/tasks.mist}}
```
{{#endtab }}
{{#endtabs }}

Moving a linear value transfers its cleanup obligation. If the owner still
holds it at scope exit, Mist calls `Drop()` automatically.

| Discipline | Ownership | Cleanup |
| --- | --- | --- |
| `linear` | One owner | Exactly once |
| `affine` | One owner | At most once |
| `relevant` | Sharing permitted | At least once |

#### Structured Concurrency

[Structured concurrency](advanced/structured-concurrency.md#the-structured-concurrency-guarantee)
ties a task's lifetime to a scope. In Mist, `async void` produces a task,
and the enclosing async scope awaits outstanding tasks it still owns before
it exits.

{{#tabs }}
{{#tab name="Mist" }}
```mist
{{#include ../snippets/introduction/glimpse/tasks.mist:17:28}}
```
{{#endtab }}
{{#tab name="Emitted C#" }}
```csharp
{{#include ../snippets/introduction/glimpse/tasks.cs:23:54}}
```
{{#endtab }}
{{#tab name="Full program" }}
```mist
{{#include ../snippets/introduction/glimpse/tasks.mist}}
```
{{#endtab }}
{{#endtabs }}

**Output** from one run of the full program

```text
Ada read A glimpse of Mist
Lin read A glimpse of Mist
Closed A glimpse of Mist
Done
```

Both calls borrow the same `frozen Draft`. Mist prevents the owner from
changing it while either task is reading. The emitted C# awaits both tasks
before calling `draft.Drop()`, so neither task can outlive its input.

#### Generic Disciplines

A [generic discipline](advanced/ownership.md#storing-owned-and-borrowed-values)
lets a container take its ownership rules from a type argument. In
`@discipline class UserList<@discipline T>`, the caller chooses whether
the list borrows or owns each element.

{{#tabs }}
{{#tab name="Mist" }}
```mist
{{#include ../snippets/introduction/glimpse/list.mist:17:27}}
```
{{#endtab }}
{{#tab name="Emitted C#" }}
```csharp
{{#include ../snippets/introduction/glimpse/list.cs:25:60}}
```
{{#endtab }}
{{#tab name="Full program" }}
```mist
{{#include ../snippets/introduction/glimpse/list.mist:1:1}}

{{#include ../snippets/introduction/glimpse/list.mist:4:}}

{{#include ../../samples/QualifiedArrayStorage/UserList.mist:5:}}
```
{{#endtab }}
{{#endtabs }}

**Output**

```text
list dropped with item
1
4
list dropped with item
Drop 1
Drop 2
Drop 3
```

`loans.Add(page)` borrows the page until the inner block ends. Reading
`page.Number` inside that block after the call would be an error. Outside,
the read prints `1`. Then `pages.Add(page)` transfers ownership to the list.

The third insertion grows the backing array from two slots to four.
The [list implementation](advanced/ownership.md#from-a-cell-to-a-growable-list)
in **Full program** uses a runtime length for the new array and moves the
entries across. At scope exit the list drops each page exactly once.

</div>

<script>
{{#include ../theme/glimpse.js}}
</script>
