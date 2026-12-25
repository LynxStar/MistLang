# Results

`Result<T, E>` carries either a success of type `T` or a failure of type `E`.
`Result<T>` abbreviates `Result<T, Error>`. It is a sealed class with private
construction. `Value` holds the active payload as `T | E`, and `IsSuccess`
records which alternative it is, even when the payload types are identical,
optional, `void`, or another Result. There is no default Result and no
implicit conversion from a Result to its success payload.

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
A following optional access, such as `ReadPerson()!?.Name`, tests the optional
success payload for presence. Identity propagation on a plain value preserves its
type and optionality, and is allowed in a constructor. A proven failure payload
is not a successful identity value. Prefix `!` remains logical negation.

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
