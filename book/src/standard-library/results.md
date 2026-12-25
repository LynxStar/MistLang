# Results

`Result<T, E>` carries either a success of type `T` or a failure of type `E`.
`Result<T>` abbreviates `Result<T, Error>`. It is a sealed class with private
construction. `Value` holds the active payload as `T | E`, and `IsSuccess`
records which alternative it is, even when the payload types are identical,
optional, `void`, or another Result. There is no default Result and no
implicit conversion from a Result to its success payload.

The examples below cover building a Result, reading it, passing a failure on, and
deliberately ignoring one. .NET exceptions, arithmetic and cleanup use the same rules.

## Building a Result

A declared Result destination accepts a payload that fits exactly one alternative.
If both alternatives accept it, select the case with `AsSuccess()` or
`AsFailure()`. The destination supplies the other type argument. For construction
without a destination, use the closed type's `Success(value)` or `Failure(error)`
factory. These operations construct a case; applying them to an existing Result
creates a deliberate outer layer. Ordinary Result assignment preserves its case
and layers. A plain `var` binding does not turn a payload into a Result.
`var p = token.AsSuccess()` stores the selected case until `p` reaches a Result
destination. When the payload is owned, `p` owns it: converting `p` moves it into
the Result, and an unconverted `p` cleans it up at the end of its scope.

## Reading a Result

A type pattern on a Result tests its active payload: `result is int value`
matches an `int` payload, and a `switch` can name each alternative. A `var`
pattern, a discard, or a pattern naming the Result's own type sees the whole
Result. When the alternatives share a type, as in `Result<string, string>`, the
pattern establishes only the type; read `IsSuccess` to tell success from failure.
A pattern can also bind an optional or union payload whole, as
`result is int? value` does for a `Result<int?, string>`. One `switch` can mix
payload arms with an arm naming the whole Result, and it still evaluates the
Result once.

{{#tabs }}
{{#tab name="Mist" }}
```mist
{{#include ../../snippets/standard-library/results/inspection.mist}}
```
{{#endtab }}
{{#tab name="Emitted C#" }}
```csharp
{{#include ../../snippets/standard-library/results/inspection.cs}}
```
{{#endtab }}
{{#endtabs }}

`ReadTitle` has a domain error with its own fields, so `Label` can name each type in its
`switch`. The labels are strings in both cases, so `Show` asks `IsSuccess`.

A test of `IsSuccess` also proves the case of that same Result. After `if (!result.IsSuccess)`,
a payload read from `result` is known to be an error, and the compiler refuses to treat it as
a success with `!`. Assigning a new Result to the variable ends the proof.

## Passing a Failure On

{{#tabs }}
{{#tab name="Mist" }}
```mist
{{#include ../../snippets/standard-library/results/propagation.mist}}
```
{{#endtab }}
{{#tab name="Emitted C#" }}
```csharp
{{#include ../../snippets/standard-library/results/propagation.cs}}
```
{{#endtab }}
{{#endtabs }}

Postfix `!` evaluates one Result once, yields its success payload, or returns
its failure from the nearest callable. That callable's return destination must
accept the error, including an admitted error-union constituent. For a Result
return, only its error alternative is considered.
Match the error and map it explicitly when the error types differ. Constructors
cannot propagate failures; use a Result-returning factory. Lambdas, local
functions, and async bodies each use their own return destination. Propagation
performs ordinary context restoration and owed cleanup.

One `!` handles one layer. Parenthesize a compound expression before applying it.
Identity propagation on a plain value preserves its
type and optionality, and is allowed in a constructor. A proven failure payload
is not a successful identity value. Prefix `!` remains logical negation.

## `!` and the Optional Operators

`!` is about failure and `?` is about absence. They answer different questions, so a value can
need both.

| Form | Effect |
| --- | --- |
| `result!` | Yields the success, or returns the error from this callable |
| `optional?.Member` | Reads the member if a value is present, and otherwise yields `void` |
| `optional ?? fallback` | Yields the value, or the fallback if it is absent |
| `!flag` | Logical negation |

{{#tabs }}
{{#tab name="Mist" }}
```mist
{{#include ../../snippets/standard-library/results/optional-success.mist}}
```
{{#endtab }}
{{#tab name="Emitted C#" }}
```csharp
{{#include ../../snippets/standard-library/results/optional-success.cs}}
```
{{#endtab }}
{{#endtabs }}

`Find` can fail, find nobody, or find a person. `Find(id)!` returns early only for the failure.
What remains is a `Person?`, and `?.Name ?? "nobody"` handles absence without leaving the method.
`!` never asserts that an optional value is present.

## Using or Discarding an Outcome

A statement that silently drops a possible failure is an error:

```text
Save(document);                 // MIST0730: discards a possible Result error
document?.Save();               // MIST0730: the call may still produce a Result
```

{{#tabs }}
{{#tab name="Mist" }}
```mist
{{#include ../../snippets/standard-library/results/disposition.mist}}
```
{{#endtab }}
{{#tab name="Emitted C#" }}
```csharp
{{#include ../../snippets/standard-library/results/disposition.cs}}
```
{{#endtab }}
{{#endtabs }}

`_ = Save("")` evaluates the call once and deliberately ignores either outcome. Any cleanup the
Result owes still happens. Discarding does not mean the operation succeeded.

Binding, assigning, storing, passing or returning a Result also acknowledges it. The compiler
does not require you to read it afterwards, and you may overwrite it.

The check looks at the type known at the statement. In generic code, a bare `T` is not a Result
unless its constraints say so. In an async method, an unawaited call has a task type: the task is
awaited when the scope ends, and that automatic wait leaves the Result unread. Write
`_ = await pending;` to wait at a chosen point and discard the outcome. `_ = pending;` discards only the
expression, so the scope still waits for the task.

## Arithmetic

Integer division and remainder use their own numeric width. When operand facts
prove safety the expression is numeric; known zero divisors or unrepresentable
signed quotients are compile-time errors; uncertainty produces
`Result<T, DivisionError>`. This includes narrow signed minimum divided by negative
one. Signed minimum remainder negative one is zero. Integer addition, subtraction,
multiplication and signed negation wrap. Float and double keep IEEE values.

Decimal binary arithmetic follows the same three-way rule for overflow and zero
division, returning `Result<Decimal, System.Exception>` when safety is unknown.
Decimal remainder needs no representable quotient. Constants, declared refinements
and sound guards can prove safety; an expected numeric destination cannot.
Arithmetic facts do not survive writable reference exposure or assignment, and
a check of a property or call does not prove a later evaluation.

Standard declares arithmetic composition for all numeric types in Result/value,
value/Result and Result/Result arrangements. Native integer and decimal error
channels retain their types. Generic overloads retain the input error domain exactly, or an explicit union
of two domains, adding a native numeric error only when the operation can fail: `Result<int, System.Exception> + int`
stays `Result<int, System.Exception>`. Where the operation can fail (integer `/` and `%`, decimal arithmetic),
operands already in `Result<T, Error>` stay in that shared Error contract.
Different error destinations can be mapped explicitly by matching the error. These declarations preserve one Result layer, evaluate both
operands before entering the operator, and select the left failure when both fail.
A final grouped postfix `!` propagates from the caller; operators themselves do
not cause an implicit return from it.


{{#tabs }}
{{#tab name="Mist" }}
```mist
{{#include ../../snippets/standard-library/results/arithmetic.mist}}
```
{{#endtab }}
{{#tab name="Emitted C#" }}
```csharp
{{#include ../../snippets/standard-library/results/arithmetic.cs}}
```
{{#endtab }}
{{#endtabs }}

## Catching .NET Exceptions

Mist methods report failures through Results, but a .NET method can still throw.
`System.Exception.Catch` takes a callable and its arguments, calls it once, and returns
`Result<T, System.Exception>`.

{{#tabs }}
{{#tab name="Mist" }}
```mist
{{#include ../../snippets/standard-library/results/foreign-boundary.mist}}
```
{{#endtab }}
{{#tab name="Emitted C#" }}
```csharp
{{#include ../../snippets/standard-library/results/foreign-boundary.cs}}
```
{{#endtab }}
{{#endtabs }}

The boundary has a beginning and an end:

- **Preparation is outside.** With `Catch(File.ReadAllText, PathFor(name))`, `PathFor` runs before
  the boundary and its exception escapes. Passing a lambda, as `Read` does, moves it inside.
- **Invocation is inside**, including callbacks the method calls before it returns.
- **Task completion is inside.** For a callable that returns a task, `Catch` covers the call and the
  wait. Cancellation becomes a failure carrying the original `OperationCanceledException`, and the
  adapted task itself completes normally.
- **Later work is outside.** Advancing a returned iterator, disposing a returned object and callbacks
  that run after the call need their own `Catch`.

`Catch` cannot undo work the method did before it threw. An uncaught exception stays an ordinary
runtime failure, and returning a Result does not make the .NET calls inside a method safe. See
[Capturing foreign failures](../advanced/dotnet-interop.md#capturing-foreign-failures) and
[Foreign task failures](../advanced/structured-concurrency.md#foreign-task-failures).

## Returning an Owned Value or an Error

A Result can carry an owned success, such as a linear ticket, when it is
declared `owned` and its error is an ordinary or unchangeable type. Here
`Reserve` gives the caller either a ticket or an error string. The `is owned`
pattern consumes the Result and moves the ticket to its own local, which
releases the seat exactly once. A failed match leaves the Result live, so its
own cleanup still runs. An error type that is neither owned nor unchangeable,
such as `System.Exception`, cannot accompany an owned success.

{{#tabs }}
{{#tab name="Mist" }}
```mist
{{#include ../../snippets/standard-library/results/owned-payload.mist}}
```
{{#endtab }}
{{#tab name="Emitted C#" }}
```csharp
{{#include ../../snippets/standard-library/results/owned-payload.cs}}
```
{{#endtab }}
{{#endtabs }}

## Cleanup

Returning through `!` runs the same cleanup as an explicit `return`. Contexts are restored and each
owned value is released once.

{{#tabs }}
{{#tab name="Mist" }}
```mist
{{#include ../../snippets/standard-library/results/cleanup.mist}}
```
{{#endtab }}
{{#tab name="Emitted C#" }}
```csharp
{{#include ../../snippets/standard-library/results/cleanup.cs}}
```
{{#endtab }}
{{#endtabs }}

`Copy(3, -1)` opens the first connection, fails to open the second, and closes the first before its
caller sees the failure. `_ = Open(4)` closes the connection held by the discarded Result.

Automatic cleanup has limits:

- If `Drop()` returns a Result, automatic cleanup leaves an ordinary Result unread. Call `Drop()`
  yourself when its failure matters. That call follows the discard rule above.
- A failure in the body and a failure during cleanup are not combined.
- A .NET exception thrown by a `Drop()` is not converted. It escapes in place of the Result that was
  being returned. Use `Catch` inside `Drop()` if you need to contain it.

## Reference

| API | Contract |
| --- | --- |
| `Result<T, E>.Success(T value)` | Explicit success construction |
| `Result<T, E>.Failure(E error)` | Explicit failure construction |
| `value.AsSuccess()` / `value.AsFailure()` | Select a case using a Result destination |
| `result is T value` / `result switch` | Test the active payload |
| `result.IsSuccess` | Which alternative is active |
| `IError.Message` | Shared abstract error contract |
| `new Error(message)` | Default concrete error carrying a message |
| `error.GetOriginalException()` | The CLR exception an `Error` was converted from, or `void` |

Domain error types can carry additional structured data and conform to `IError`
through the ordinary abstract-type mechanisms. They do not inherit from a CLR
exception.
