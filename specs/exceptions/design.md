# Result and FFI design

The [requirements](requirements.md) record the selected direction: panic-free
Mist operations, ordinary Results, proof before payload access, and division whose
type depends on proof. Raw FFI lowers the guarantee and remains the developer's
responsibility. System.Exception.Catch provides an optional boundary for CLR
failures, including cancellation. Compiler and library implementation must
satisfy the contracts below without adding a general exception language or
effect system.

## Result representation

The selected public surface supports user-defined error types through
`Result<T, E>`, an ordinary Standard `Error` for general failures, and
`Result<T>` as shorthand for `Result<T, Error>`. Different operations can
describe different failure domains:

```text
Result<Person, ParseError> ParsePerson(string text);
Result<void, SaveError> Save(Document document);
```

Named error types can carry their own data and expose distinguishable cases.
For example, a ParseError can identify a field and source location; a caller
need not interpret a message string to determine the failure kind.

The initial Standard API omits `Error<Payload>`. A generic wrapper around a
string adds little when the string is just a message, while a named error type
can carry richer data directly. This does not prohibit user-defined generic
error types. A bare string is not itself an error merely because it contains
a failure message.

Standard's concrete `Error` is the default error value. An explicit `E` can
retain its own structure and optionally implement the shared `IError`
contract. Only error types required by the feature's actual operations are
introduced. The shorthand forwards the full qualification of `T` into the
projected slot and fixes `E` to `Error`.

The owner selects an internal success/error discriminant without a required
public Success<T> wrapper. Result<Error, Error> distinguishes a successful error
value from a failed operation, and nested Results retain separate layers.
Implicit construction selects an unambiguous case, explicit projections select
a case when needed, and closed Result factories remain available. Direct
matching uses the existing type patterns on the Result. A separate public
Failure<E> wrapper is not required merely to represent an already typed error.

The current `Optional<T>` is `T | void` in `Source/Standard/Optional.mist`.
Result likewise uses a union for its payload. Its `IsSuccess` tag identifies
the selected case even when both slots admit the same payload.

Result is not defaultable. An all-zero backing struct must not become an
observable invalid Result through Mist construction. The declaration projects
its discipline from the success slot using
[generic disciplines](../generic-discipline-and-borrow-contracts/requirements.md).

```mist
public sealed @discipline class Result<@discipline T, E>
{
    public T | E Value { get; private set; }
    public bool IsSuccess { get; private set; }
}
```

The construction paths establish the payload and tag together and keep
that pair fixed for the Result's lifetime. `Value` exposes the union and
uses ordinary ownership rules for reading a field-backed property.

The storage and member bodies must satisfy this contract for every admitted
projection. The same nominal Result can carry an ordinary success or take
ownership of a disciplined success. The closed type determines the whole
Result's discipline, including when the error alternative is active. A failed
Result holds no success resource. Error storage follows the projected
container's ordinary ownership rules.

### Selected construction API

The owner selects safe implicit construction, explicit AsSuccess()/AsFailure()
projections, and closed Result<T, E> factories as a fallback. Normal returns
do not require repeating the closed Result type. These are selected contracts;
current compiler support remains implementation work.

Explicit factory examples, with method names illustrative:

```text
var success = Result<Document, ValidationError>.Success(document);
var failure = Result<Document, ValidationError>.Failure(error);
var completed = Result<void, ValidationError>.Success(void);
```

These are methods, not public Success<T>/Failure<E> wrapper types. The explicit
factories work for overlapping payload types, standalone construction without
an expected Result type, and deliberately nested Results. Constructing a domain
error and selecting a Result alternative are separate operations. A domain
factory such as ValidationError.MissingTitle() produces the error payload;
callers should not then have to repeat the enclosing Result type to return it.

The declared Result destination permits implicit construction when the source
is statically assignable to exactly one payload alternative:

```text
Result<Document, ValidationError> Validate(Document document)
{
    if (!document.HasTitle)
    {
        return ValidationError.MissingTitle();
    }

    return document;
}
```

If neither alternative accepts the source, construction is refused. If both
alternatives accept the source, including a broad T that can contain
the error type, refuse to guess. In particular, returning an Error directly
into Result<Error, Error> is ambiguous. Explicit construction or a projection
can identify the intended branch. Existing Results retain their layers; no
recursive flattening or arbitrary Result covariance is introduced. A plain
var binding does not create a Result merely because the value could be an
error; a Result destination or explicit construction supplies that intent.

Explicit projections make ambiguous returns concise:

```text
return error.AsSuccess();
return error.AsFailure();
```

These methods select the case for an input payload; they never assert
that an existing Result succeeded or extract an unchecked payload. One possible
library design returns a small typed projection carrying the payload and case,
then converts that projection into the expected Result type. Callers need not
name projection implementation types. The projection is not a complete Result
until its target supplies the other payload type. Projections preserve ordinary
ownership and cleanup obligations. Their internal representation is an
implementation choice, not an unresolved construction policy.

`ResultSuccess<T>` declares `T` as its discipline slot. A projection of an owned
payload is therefore an owned value: forming it consumes the payload, and
leaving its scope unconverted drops the payload under the payload's discipline.
Converting it moves the whole projection into the Result, so a second conversion
is a use after a move. Every other payload yields an ordinary projection, which
can be converted repeatedly. An owned `E` has no such form because Result
does not project its error slot.

Current generic method inference learns type arguments from arguments and
callable signatures, not from an enclosing return type. A naive
AsSuccess<T, E>(T value) returning Result<T, E> cannot infer E from the receiver
alone. Typed projection values avoid assuming a new target-return inference
feature. Implementing the selected API requires verifying conversion behavior
against Mist's operator lookup and generic rules and extending those mechanisms
where needed. No current-compiler execution probe has established support for
this API; that verification does not reopen the selected construction design.

### Direct inspection

Ordinary and owned Results both use `IsSuccess` and the existing type
patterns on the Result itself. For an ordinary `Result<string, Error>`,
the payload types distinguish the two cases.

```mist
var description = result switch
{
    string text => text,
    Error error => error.Message
};
```

If `T` and `E` are both `int`, the pattern `result is int value` can
bind either. The caller can read `result.IsSuccess` to distinguish them.
A pattern can bind an optional payload as a whole or test its present
and `void` alternatives separately. For success with no value, the tag
alone is enough to examine the outcome. For a nested Result payload, a
typed pattern can bind the immediate inner Result and preserve its tag
for a later match. Exhaustiveness uses the cases and payload types that
are still possible at that point.

The compiler recognizes Standard's Result when binding a payload type
pattern in `is` or `switch`. It selects `Value`, then uses the ordinary
union matching rules. The hook applies only to Result and projects one
layer. An untyped binding or a pattern explicitly naming the outer Result
type matches the whole value.

For example, `result is System.Object value` uses the ambient CLR type
and follows the same matching and ownership rules as that pattern applied
to a union holding the active payload.

The target API omits `Inspect()`. The implementation must migrate callers
that use its tuple snapshot to direct matching. Inspection that moves an
owned payload consumes the Result and transfers the payload and its cleanup
obligation. The same transfer applies on the success path of postfix `!`.
A failure propagates without creating a success payload.

### Error storage

Select the Result's ownership and discipline from the qualified `T`, then
apply the ordinary rules for that projection to `E`. A bare copyable `T`
selects the ordinary, unrestricted projection. This includes primitives such
as `int`, which ownership v3 classifies as both Owned_Type and Copyable_Value.
The ordinary projection can hold any `E` admitted by ordinary generic
arguments and containment. An owned projection applies the
[owned-field rule](../ownership-v3/requirements.md#requirement-4-fields-of-an-owned-type)
and the [generic owned-argument rule](../ownership-v3/requirements.md#requirement-5-generic-code-over-owned-types)
to its independent error slot. The closed `E` must be owned or Unchangeable
and satisfy the applicable discipline containment and generic argument
rules. A projection that is disciplined and aliasable uses its ordinary
ownership and its own discipline's containment rule. Ownership and discipline
are separate conditions.

| Closed Result type | Error slot |
| --- | --- |
| `Result<int, System.Exception>` | Ordinary storage admits the shared CLR exception. |
| `Result<Token>` | With linear `Token`, the owned projection admits the Unchangeable default `Error`. |
| `Result<Token, string>` | The same owned projection admits an Unchangeable string. |
| `Result<Token, System.Exception>` | Compile-time error because a shared mutable CLR exception fails owned storage. |

A linear Result can hold an unrestricted `E`. Both default `Error` and
`string` satisfy owned storage by being Unchangeable. A raw
`System.Exception` is an unrestricted but ordinary mutable reference and
can have aliases outside the Result. Allowing one active alternative at a
time does not change that reference's ownership.

This is a generic type-formation requirement. The type checker uses the
declared projection and the settled type arguments. The same condition applies
to aliases, signatures and inferred type arguments. A generic declaration
using `Result<int, E>` needs only the ordinary facts about `E`. A declaration
using an owned projection with a variable `E` must establish compatible
storage from its declared bounds. When the projection is also open, the
declared facts must establish the implication for every admitted pair.
The body is checked once under those facts. Callers can validate the public
type without examining the body or relying on which branch it returns.

This applies the existing ownership rule to the selected projection. It
requires no new constraint syntax. The compiler must represent the conditional
storage requirement in the public generic contract, use it when checking
each projected declaration, and enforce it at type formation. The shorthand
must also forward the existing projection.

Main currently rejects a plain independent `E` at the declaration of a
projected carrier. It also selects an owned projection for bare `int` in
a plain `@discipline` class, because that selection sees the primitive's
`owned` declaration. The Result projection must account for its Copyable_Value
standing so existing numeric Results continue to accept shared errors.

### Owned inspection

Ownership v3 records a `Result<Token, string>` factory with a linear `Token`
as the acceptance case for G2. Inspection must permit the caller to move the
Token once. The Result itself supplies the case tag, including for
`Result<Token | Error, Error>`, where an `Error` value can occur in either
case. Owned inspection uses this discriminant directly. It needs neither a
second tagged value nor public case wrappers.

The Result hook lets the existing moving type pattern test the active
payload and transfer it after the match. Reading `Value` directly remains
an ordinary property read.

```mist
var result = ReadToken(path);

if (result is owned Token token)
{
    Console.WriteLine(token.Id);
}
else if (result is Error error)
{
    Console.WriteLine(error.Message);
}
```

The first pattern can match only success. On a match, it consumes the
whole Result and moves the token into the binding, including its cleanup
obligation. This requires permission to consume the Result. On a mismatch,
the Result remains live for the second test.
Because the first pattern covers every success value in this example,
a mismatch also proves failure. A narrower pattern may leave both cases
possible on a mismatch.

If a payload type pattern can match both cases, either case can supply
the binding. A matching `Error` may come from either slot of
`Result<Token | Error, Error>`. The read-only `IsSuccess` property observes
the existing tag and narrows the same Result to one case when the caller
needs to distinguish the two. This example binds an `Error` from either
case and then checks its origin.

```mist
if (result is Error error)
{
    if (result.IsSuccess)
    {
        Console.WriteLine(error.Message);
    }
    else
    {
        Report(error);
    }
}
else if (result is owned Token token)
{
    Console.WriteLine(token.Id);
}
```

A tag read leaves the payload in place. As with other flow proofs, a change
to the binding or an alias that may replace it invalidates the proof.
If a caller needs the tag for a match that moves the payload, it reads the
tag before the move consumes the Result. The implementation needs
Result-aware binding and flow analysis, using the existing type pattern
syntax and ownership rules.

A Match method accepting success and error callbacks could be ordinary library
convenience over the same cases. It is not required for this feature.
Access to a specific payload type still requires a matching pattern or
the proof used by propagation.

The owner selects no default value for Result. Construction selects a valid
alternative; default(Result<T, E>) and an implicit parameterless construction
are refused. Local initialization and array construction follow the existing
defaultability, definite-assignment, and stampability rules. No invalid third
state is exposed.

### Default Error and CLR adaptation

`Catch` supplies the original `System.Exception` as its error value. Standard
supplies a single implicit conversion to the concrete `Error` used by
`Result<T>`. On the failure path, postfix `!` uses the destination's ordinary
error conversion. Subsequent propagation of the same `Error` carries the same
key. An explicit `E` continues to control the destination's error type.

The default value stores immutable Mist data and an optional opaque key.
The sketch shows the message constructor, CLR conversion and FFI accessor.

```mist
public struct Error : IError
{
    public string Message { get; }
    private readonly ClrExceptionKey? cause;

    public Error(string message)
    {
        Message = message;
        cause = void;
    }

    private Error(string message, ClrExceptionKey cause)
    {
        Message = message;
        this.cause = cause;
    }

    public static implicit operator Error(System.Exception exception)
    {
        return new Error("CLR exception", ClrExceptionReferences.Capture(exception));
    }

    public System.Exception? GetOriginalException()
    {
        if (cause is ClrExceptionKey key)
        {
            return ClrExceptionReferences.Get(key);
        }

        return void;
    }
}
```

`ClrExceptionKey` is an empty sealed readonly class used internally by
Standard. `Capture` makes a fresh key and associates it with the exception
in a private CLR `ConditionalWeakTable<ClrExceptionKey, System.Exception>`.
The table retains that exact object while the key is reachable from any copy
of the error and allows the entry to be collected when the key dies.
`Get` looks it up across the FFI boundary. The key's readonly state gives the
error its Unchangeable storage, and the accessor yields an ordinary CLR
reference subject to the usual FFI rules. Its Mist message is
`"CLR exception"`. Capture leaves the original's properties untouched.
[CLR weak table documentation](https://learn.microsoft.com/en-us/dotnet/api/system.runtime.compilerservices.conditionalweaktable-2?view=net-10.0#remarks)

An owned return can use that conversion before creating its success value.

```mist
Result<Token> ReadToken(string path)
{
    var text = System.Exception.Catch(System.IO.File.ReadAllText, path)!;
    return new Token(text);
}
```

The declaration and FFI lookup were probed on main with an owned field and
`Result<int, Error>`. Recovering the exception after `!` returned the same
object by `Object.ReferenceEquals`. The owned Result example requires the
projected storage and shorthand support above.

## Propagation spelling

Conventional postfix precedence and postfix `!` are selected, expressing
success extraction or early return of an error, while `?` remains associated
with optional values.

| Form | Meaning |
| --- | --- |
| `T?` | Optional type, an alias for `T` or `void` |
| `value?.Member` | Access the member if the optional receiver is present |
| `value ?? fallback` | Substitute for an absent optional value |
| `value ??= fallback` | Assign a fallback when the optional value is absent |
| `expression!` | Produce success or return the error from this callable |

Examples:

```text
var scaled = (x / y * scale)!;
var person = ReadPerson()!;
var name = ReadPerson()!?.Name;
```

In the arithmetic example, the parentheses make the whole calculation the
operand. `x / y * scale!` would apply propagation only to `scale`.

The final example assumes `ReadPerson` returns `Result<Person?, Error>` and
`Person.Name` returns `string`. Postfix `!` produces `Person?` on success;
`?.Name` then produces `string?`. Its cases are:

| Result from ReadPerson | Outcome |
| --- | --- |
| Error | Return the error from the enclosing callable before member access |
| Success containing `void` | The expression produces `void`; the callable continues |
| Success containing a Person | Read `Name` and use that string as the expression's value |

This follows the existing Optional contract. `?.` propagates absence through
the expression, not out of the enclosing callable. Making absence itself exit
would require a separate decision; it is not implied by combining these two
operators.

If `ReadPerson` instead returns `Result<Person, Error>`, success already
establishes a present Person and the expression is `ReadPerson()!.Name`.
Existing Optional Requirement 3.4 refuses `?.` on a nonoptional receiver. A
property whose own type is `string?` remains optional when read with ordinary
`.`; `?.` tests the receiver rather than the returned property value.

The lexer already distinguishes `!`, `!=`, `?.`, `??`, and `??=`. The
`!?.` chain can tokenize as `!` followed by `?.`; it needs no combined token.
Prefix `!flag` retains logical negation, while postfix `result!` would be the
new propagation expression. The parser and semantic model must distinguish
these operations by position. Postfix propagation checks the alternative and
returns on error; it must never assert success and panic on a failed assertion.

Propagation on a proven successful plain value is selected as identity. This
keeps `(x / y)!` valid when a refinement makes the division return an `int`.
Identity preserves optionality: applying it to `Person?` does not prove that a
person exists. An error alternative does not become identity merely because
narrowing has established which error it is.

Compatible errors propagate through ordinary assignability, including error
unions; incompatible errors require explicit mapping. Where nested Results are
admitted, each propagation operation processes one layer. Error propagation
requires a compatible enclosing return contract. Fallible construction uses a
Result-returning factory; a constructor has no error return destination. Async
Result methods must preserve these rules through existing await semantics, not
interpret a Result error as a faulted task.

## Acknowledging and discarding Results

The owner selects a compile-time error for a silently discarded Result and
permits deliberate discard through `_ =`. The following uses a proposed `Save`
returning `Result<void, SaveError>`:

```text
Save(document);                 // Refused: outcome silently discarded.
var pending = Save(document);   // Accepted, including when pending is never read.
Save(document)!;               // Propagate failure; continue on success.
return Save(document);         // Transfer the outcome to this method's caller.
_ = Save(document);            // Accepted explicit choice to ignore the outcome.
```

These lines illustrate separate alternatives. Propagation continues on success
and returns on failure; returning the Result exits on either outcome. At the
end of a compatible Result<void, E> method, propagating then completing with
void success can have the same outcome as returning the Result directly.
Elsewhere, subsequent statements distinguish them. Propagation makes the save
a prerequisite for continuing successfully. Explicit discard permits continuing
after either ordinary outcome.

Binding or assigning the Result acknowledges the produced outcome. An unread
local is accepted, as are subsequent overwrites, subject to ordinary ownership
and cleanup rules. Passing, returning, storing, use as a receiver or operand,
and explicit discard also acknowledge it. Saving an error or Result into a
field or collection is enough, including when that storage is never read.

The compiler requires proof before payload access. Propagation supplies a
convenient success path and returns on failure. A caller can instead choose to
inspect the outcome and provide application-specific behavior. An acknowledged
Result may also be left unused. A Result-returning Save still reports failure
through its return value.

Explicit handling can match the error directly when its type identifies it.
Here `Save` returns `Result<void, SaveError>`.

```mist
var outcome = Save(document);
if (outcome is SaveError error)
{
    Report(error);
}
```

Here `Report` handles the error and returns void; the successful void case needs
no payload use.

The tag is enough when the caller only needs to know whether the save succeeded.

```mist
if (outcome.IsSuccess)
{
    ShowSaved();
}
```

Inspection supplies information for safe access to the selected payload.
Either branch may be empty, and a pattern binding may remain unused.
Acknowledgement introduces no later Result-specific requirement to track local
aliases, assignment generations, or error-branch handling. Proof validity still
follows the existing ownership, mutation, union, and refinement rules.

Acknowledgement is a local check on what the compiler knows at the source
discard site. For example, `operation();` in `void Run<T>(Func<T> operation)` is
accepted when `T` permits ordinary copying and discard. A call to `Run` can
supply a Result-returning function if the Result satisfies the ordinary
generic admission rules.
When the declared constraints establish that `T` is a Result, the ordinary
discard rule applies to `operation();` in that body.

## Proof-sensitive arithmetic

Division has a safe numeric route and a general Result route. The route is
selected from operand facts at compile time. The safe route cannot be selected
merely because a caller wants an `int`.

Standard should own the safety contracts; the compiler should apply shared
refinement reasoning. A reusable nonzero refinement is useful but insufficient
for every signed division: overflow at minimum-value divided by negative one
is a relation between the two operands. A positive denominator supplies a
simple sufficient proof for Int32 division.

| Operand evidence for Int32 division | Expression type |
| --- | --- |
| Both operands are constants with a valid quotient | `int` |
| Denominator is proven positive | `int` |
| Denominator is nonzero, overflow case still possible | `Result<int, DivisionError>` |
| Proven zero denominator or another invalid operand pair | Compile-time error |
| Neither safety nor invalidity proven | `Result<int, DivisionError>` |

The selected division policy distinguishes zero-divisor and overflow cases.
Existing wrapping addition is not made fallible by this feature. The numeric
contracts below specify the other families and operations.

The selected rule has three outcomes: proven safe yields a value; proven
invalid is a compile-time error; uncertainty yields a Result. Integer `1 / 0`
is refused. The refusal concerns a known invalid operation, not an ordinary
method deliberately returning an Error. A lack of proof of safety is not proof
of invalidity.

### Selected numeric policies

The owner accepts the policies below. They apply the three-way rule to each
operation's stated domain.

| Operation | Selected behavior |
| --- | --- |
| Fixed-width integer addition, subtraction, multiplication and signed negation | Preserve existing wrapping semantics; offer explicit overflow-detecting methods separately |
| Integer division | Truncate toward zero; zero divisor and an unrepresentable signed quotient are errors |
| Integer remainder | Zero divisor is an error; signed minimum remainder negative one is zero, with no quotient-overflow failure |
| Decimal addition, subtraction and multiplication | Preserve rounding; out-of-range results are errors |
| Decimal division | Preserve rounding; zero divisor and out-of-range results are errors |
| Decimal remainder | Zero divisor is an error; compute the representable remainder without requiring a representable quotient |
| Float and double arithmetic | Preserve IEEE nonfinite values and existing remainder semantics; NaN and infinity are values, not errors |

Applying the signed-division overflow policy uniformly to narrow integers
explicitly amends their existing wrapping division behavior. Wrapping remains
the policy for addition/subtraction/multiplication and signed negation.
The backend must implement signed remainder's minimum/negative-one case without
executing a target operation that could trap.

Under the floating-point policy, `1.0 / 0.0` is defined infinity, so it is not
a statically known panic. Code needing finite results can use a finite-value
refinement and operations returning errors when a finite result cannot be
produced. Rounding alone is not an error for decimal or floating-point values.

The CLR has a signed integer division overflow case even in unchecked code;
decimal arithmetic can throw for overflow or zero division, while float/double
arithmetic represents nonfinite outcomes as values. Mist's policies above are
explicit language choices, with backend work to meet them.
[Microsoft arithmetic reference](https://learn.microsoft.com/en-us/dotnet/csharp/language-reference/operators/arithmetic-operators)

The source expression has one static type at its location. A Result produced
earlier does not turn into a plain value because its operands are proven safe
later. Declared function return types remain contracts; a caller does not
automatically specialize them by inspecting the implementation.

Result's arithmetic overloads allow intermediate errors to remain ordinary
values through a composed expression. For example, if `x / y` produces
`Result<int, E>`, an appropriate multiplication overload can accept that Result
and `scale`, return the existing failure, or multiply the success payload. The
expression `x / y * scale` then produces a Result, and a final propagation
operation handles the return to the caller.

This behavior belongs to Standard's types and ordinary overload resolution.
The compiler does not automatically lift every operator, flatten nested
Results, or insert early returns. The overloads must compose any failure from
the underlying operation into their declared result type. Exact support for
Result/value, value/Result, and Result/Result combinations and distinct error
domains belongs to the API design. When both operands are errors, the selected
rule is to return the left error. Compatible error unions and explicit mapping
provide the agreed composition mechanisms.

Ordinary operator arguments are evaluated before the operator body runs. Thus
`x / y * GetScale()` still evaluates `GetScale()` when division has produced an
error Result. The multiplication overload can skip multiplication of payloads;
it cannot retroactively skip evaluation of its right operand. Explicit earlier
propagation can exit before that call. Lazy composition would require a
separate API accepting a deferred computation, not an implicit change to
ordinary arithmetic evaluation.

A stable Result-returning arithmetic method could also be useful when an API
intentionally keeps the same type across refinements.

## Raw foreign calls and optional wrappers

Consuming a raw CLR API requires the developer to understand its failure
behavior. Mist does not automatically make that API safe or change its return
type. Optional wrappers for selected foreign calls are required for self-hosting;
this does not restore blanket wrapping or a foreign exception analysis requirement.

The owner rejects a design presented as a separate named wrapper and explicit
exception mapper for each CLR method. The facility must scale across foreign
APIs without requiring users or Standard to author one-off adapters per member.
The owner selects System.Exception.Catch with a method reference and separate
arguments, implemented through the variadic type/value pack contract. A bare
File.ReadAllText(path) remains an ordinary invocation; this API needs no new
implicit invocation-to-callable conversion. The boundary captures catchable
System.Exception failures, including cancellation, as specified below.

The selected shape uses one generic facility whose emitter wraps the invocation
in exception handling. It passes a callable and its arguments separately,
preserving ordinary invocation syntax:

```text
var text = System.Exception.Catch(System.IO.File.ReadAllText, path)!;
System.Exception.Catch(System.IO.File.WriteAllText, path, text)!;
```

The owner selects the original System.Exception as the error payload, giving
Result<string, System.Exception> and Result<void, System.Exception> above.
This replaces mandatory generic Error mapping at the interception boundary.
Neither call requires a named adapter, a domain error, or a caller-supplied
mapper. Domain-specific conversion remains an optional ordinary Result operation.

The internal Result discriminant distinguishes success from error independently
of the payload's CLR ancestry. Standard's [implicit conversion to
`Error`](#default-error-and-clr-adaptation) retains the original exception
when the destination uses the default error channel. Later access to the
exception and its diagnostic context has the ordinary FFI contract.

The variadic specification provides one signature across argument counts,
with static types preserved. The selected shape with intrinsic interception is:

```text
intrinsic public static Result<TResult, System.Exception> Catch<params TArgs, TResult>(
    Func<TArgs..., TResult> operation,
    params TArgs args);
```

The value pack is declared with params TArgs args, not TArgs... args. Inside
the body, args is a tuple of type (TArgs...), and operation(args...) spreads it
back into the callable's argument list. Func<TArgs..., TResult> spreads the
type pack into the function signature. The existing Variadics sample's Apply
method uses this same parameter and forwarding shape. The CLR boundary
implementation supplies this declaration in `Source/Standard/Exception.mist`,
with callable inference over the closed pack.

The implementation invokes operation(args...) inside the conversion boundary.
Each receiver and argument is evaluated once before entering Catch, under the
ordinary argument evaluation rules. For Catch(File.ReadAllText, GetPath()),
GetPath executes before interception begins. The selected method-reference
form protects invocation after preparation, not work already performed while
evaluating its arguments.

An explicit zero-argument lambda can defer the whole expression instead:

```text
System.Exception.Catch(() => System.IO.File.ReadAllText(GetPath()))
```

That alternative makes both GetPath and ReadAllText execute inside the
protected invocation. It introduces ordinary closure capture and a callable
return scope, and uses an empty TArgs pack. The parameter shape can represent
it. The owner selects acceptance of any signature-compatible callable,
including Mist methods, lambdas, and stored delegates. The method-reference
form does not require callers to write a lambda.

Mist's extension-method specification permits static extension members
callable on a type name, providing a design route for a Mist-supplied Catch
on the projected System.Exception type. Catch is not an existing BCL member.

Catch invokes the supplied operation once inside the protected region and
captures covered CLR exceptions into the error alternative. The two callable
forms above differ in which work has already occurred before that invocation.

The selected coverage is catchable System.Exception failures escaping the
protected invocation or adapted task completion, under the runtime assumptions.
It does not promise recovery from process termination or failures the runtime
cannot deliver to that exception boundary. Success or converted failure becomes
a normal Result, with the usual handling/discard obligations.
The conversion needs trusted runtime or compiler support because ordinary Mist
has no exception-catching operation. No per-CLR-method compiler implementation
is implied.

Catch does not inspect callable provenance or require a direct projected CLR
member. Any compatible delegate is accepted; emitted exception handling
implements the boundary. A normal Result returned by the delegate stays a
successful payload of the outer Result, even when that inner Result is an
error. No implicit flattening or conversion of ordinary Mist errors into CLR
exceptions occurs. Closure ownership restrictions, by-reference arguments,
and overload selection still need their ordinary treatment. Synchronous callbacks can
throw during a foreign invocation, so matching exception types does not prove
where the exception originally arose. Retaining a foreign exception object
for diagnostics does not certify its later member accesses as safe.

The owner selects task-completion coverage: its adapter returns
Task<Result<T, System.Exception>> and protects both invocation and awaiting the
task inside its generated boundary. Result<Task<T>, E> alone only describes
successful task creation, not eventual completion. Mist's auto-await must act
on the adapted task rather than move the foreign await outside the boundary.

The compiler checks the types that the boundary actually returns.
A callback that would produce `Result<Token, System.Exception>` is
incompatible when `Token` is linear because the raw exception fails
owned storage. A task adapter also has to satisfy the enclosing `Task`'s
containment rule. Code returning `Result<Token>` can catch an ordinary
CLR operation and propagate its error before creating the token.

The owner selects cancellation as an ordinary error inside an explicitly chosen
Catch boundary. A caught OperationCanceledException, including a derived
cancellation exception, retains its identity as the failure payload. The adapter
task completes normally with that failure Result rather than becoming canceled
or faulted because of the captured cancellation. Postfix ! propagates the
failure under the ordinary Result return rules. This does not change the
cancellation behavior of raw CLR tasks outside the adapter or suppress
cancellation beyond the selected boundary.

Async overload selection and signature adaptation must preserve these contracts
and ordinary ownership and by-reference argument rules. A deferred iterator's
later MoveNext and disposal are not protected by wrapping its creation; those
operations require their own invocation boundary. Wrappers cannot undo partial
foreign mutations. Their declared result types must not imply broader
protection than they provide.

The boundary follows the operation's contract, not the implementation language
of generated code. Standard's Mist-defined division owes its panic-free behavior
even though the backend implements it in C#. An arbitrary projected CLR member
carries foreign behavior. A Mist-authored method inherits the foreign exposure
of its dependencies. Here Mist-only code is distinct from the `pure` modifier.

## Cleanup, infallibility and termination

Results replace internal failure signalling; scoped cleanup restores compiler
state and disposes resources. Propagation must honor the same scope obligations
as explicit return. The owner requires an account of cleanup failure, especially
when another error is already being propagated.

The existing [drop spec](../drop-semantics/requirements.md) permits any Drop
return type. Automatic drop and with-block cleanup may discard a return with
no further cleanup obligation, including an unrestricted Result. Task
completion at scope exit follows the same rule.

Three promises are distinct:

| Promise | Meaning |
| --- | --- |
| Panic free | No hidden language-level trap under the operation's contract |
| Infallible | The operation has no ordinary error outcome |
| Total | The operation produces a result for every admitted input and terminates |

A total function returning `Result<T, E>` can return an error: that is still a
valid result. Requiring cleanup to terminate successfully would therefore need
both termination and infallibility. Neither follows from purity. A termination
checker requires a restricted/provable subset and a policy for recursion,
loops, awaits, and foreign calls. It is not just another name for a void-returning
method. Totality systems such as Idris distinguish these termination obligations
explicitly. [Idris totality documentation](https://idris2.readthedocs.io/en/stable/tutorial/typesfuns.html#totality)

### Cleanup without an infallibility promise

The owner rejects introducing a panicfree keyword and asks whether leaving
cleanup unenforced is a missing verification tool or a soundness bug. No
checked infallible-Drop contract has been selected. Void return types and
purity do not establish absence of escaping foreign exceptions.

Under the selected guarantee, missing transitive no-escape analysis is a
verification gap rather than inherently a type-soundness defect: Mist-defined
operations represent their failures explicitly, while raw FFI may escape.
Implicit calls made by Drop participate in that FFI exposure. The compiler
must not assume cleanup is infallible, optimize away exceptional paths, or
claim successful cleanup solely from the absence of a Result return type.

The selected scope retains this ordinary FFI boundary without requiring a
transitive infallibility proof for Drop in this feature. A library author can explicitly use
Exception.Catch and ordinary Result handling where recovery is desired. No
automatic catch-and-discard or aggregation is implied. Inference or tooling
could provide additional diagnostics later without being required for this
contract.

The cost is runtime exposure at implicit scope exit. A foreign cleanup exception
can prevent a pending success or error Result from being returned, and a
cleanup exception during another exception's propagation can replace the
earlier failure. Cleanup may be incomplete. The emitter still owes every
cleanup attempt required by the exceptional-exit contract; abandoning promised
outer drops or context restoration is an implementation defect, not permission
granted by omitting an infallibility proof. Sequencing multiple drops in one
finally versus protecting each remaining obligation must be accounted for.

The programmer may call fallible Close, Commit, or Drop operations explicitly
and acknowledge their returns under Requirement 7. For a task-typed
`pending`, `_ = pending` discards the task expression and leaves completion
owed. `_ = await pending` completes the task and explicitly discards its
return. Binding that return to a local also acknowledges a Result, even if
the local is unread. An automatic wait may leave the Result unread.
Each relevant reference can use the same idempotent completion operation at
scope exit, including when the programmer already awaited through an alias.

Finally, capturing and discarding a close failure prevents its outward report
without proving resource release succeeded. The compiler cannot claim a
resource-specific postcondition from generic no-escape behavior. Total
termination is also outside the selected guarantee.

Automatic aggregation of body and cleanup errors is outside this feature.
Uncovered CLR failures remain FFI exposure; no global recovery is introduced.

For self-hosting, MIST-1049 identifies the foreign IO, Tomlyn, process and metadata
boundaries, internal parse failures, and state/resource restoration requirements.
The selected CLR boundary and ordinary Result methods can express those
requirements. Their implementation must be verified against the recorded
behavior before claiming the self-hosted port preserves it.

### Composing automatic cleanup

An explicit value-returning Drop fulfills the receiver's obligation and hands
its return to the caller. Automatic cleanup uses the same operation and must
account for that return. A return that permits implicit discard ends that part
of cleanup. A return with its own obligation can be passed to its declared
automatic cleanup operation. When the return has no valid automatic route,
the program must fulfill or transfer the obligation explicitly.

For example, automatic cleanup for Task<T> awaits the task and accounts for
the returned T. One possible lowering uses Finish to name the operation
that performs that work:

```text
Finish(Task<T> task), given an automatic disposition for T:
    value = await task
    Finish(value)
```

For Task<int>, the final disposition discards the integer. For
Task<Task<int>>, the immediate return uses the automatic operation for
Task<int>. This applies whether the outer task is a local or a field. A
container's generated Drop calls the selected automatic operation for each
owed field. Each operation checks its own calls, and users of the container
rely on the container's cleanup contract.

The same rule applies when an ordinary Drop returns a resource. A box can
hand back a linear handle whose cleanup returns a discardable string. The
box's automatic cleanup can delegate to the handle's cleanup. An explicit
`var handle = box.Drop();` instead gives the handle to the programmer under
its ordinary lifetime rules. An explicit await likewise observes one task
and returns its live result.

Generic admission follows the existing ownership and discipline rules.
A Result whose projected type permits ordinary usage can close a plain
parameter. A Result with an ownership or cleanup obligation needs an
admitting contract. Acknowledgement is checked at the source discard site.

The outer type's declared discipline is known even when its payload is
generic. `Task<T>` is relevant, so the existing containment rules permit
its stored completion value to be relevant or unrestricted and exclude
linear and affine payloads. `ValueTask<T>` is linear and can transfer an
owned completion value when consumed.
See the [field discipline rules](../substructural-field-discipline/requirements.md).

Apply the existing task payload rules to the closed Result type. In
particular, a relevant `Task` cannot be the owner of a linear Result.
A linear `ValueTask` can transfer an admissible owned Result when consumed.
An explicit await transfers only its immediate return.

Automatic cleanup can have a conditional contract, as with Task<T>. At a
generic use, the compiler establishes its availability from the declaration.
A discipline constraint establishes what usage is owed and does not by itself
specify a Drop return type.

The compiler checks the owning type's cleanup contract. Generated code can
fulfill it through direct calls, dispatch of cleanup actions, or a runtime
loop that tests whether a returned value supports the applicable automatic
cleanup operation. In such a loop, the successful test selects the next
operation. The other branch can finish when no return remains or the value
permits implicit discard. A test for a callable Drop member alone supplies
no guarantee about that branch or the value's discipline.

Handwritten and synthesized Drop implementations follow the same ownership
rules for owed cleanup and returned values. The compiler can choose the simplest
or most efficient equivalent lowering:

- With no cleanup obligation, emit no call.
- With an owed cleanup and a return known to permit implicit discard
  without further cleanup, emit one call.
- With an owed cleanup whose return may require further cleanup, use a
  validated continuation, such as a loop for a generic return whose
  concrete cleanup needs vary.

The correctness checks concern the obligations, ordering, and handling of
each return. The generated code carries out those operations at runtime,
without a fixed cutoff that leaves an obligation outstanding.

## Compiler responsibilities and verification

Frontend binding owns expression types, overload selection, and conversions.
Because proof now affects division's type, binding must obtain sound operand
facts before dependent member lookup and inference. Stage 5
cannot change a finished model's expression types or rebind dependent calls.
Reuse the shared refinement semantics and flow infrastructure; do not add a
second incompatible proof engine inside the emitter.

Stage 5 validates proof-backed access, return compatibility, ownership, and
cleanup decisions over the finished model. The backend emits the selected
numeric/Result route without choosing new policy.

The verification design follows the repository testing philosophy: Tier 1
decisions for result alternatives, safety predicates, and conversions; Tier 2
hand-built bodies for narrowing, propagation, evaluation order, and cleanup;
emitter tests over directly built inputs; a bounded seam check where necessary.
User-visible success and Result-valued failure behavior belongs in the existing
AllFeaturesV2 baseline. Refusal rules need their owning-tier tests. No second
full-suite orchestrator is justified by this feature.

The owned Result implementation follows the
[error storage](#error-storage) and [owned inspection](#owned-inspection)
contracts.
Requirement 7 can be implemented independently using the type and destination
of a bound expression. Replacing the bounded cleanup chain in Requirement 6
is general Drop and task work. Each cleanup operation must satisfy its
declared contract at its own boundary.


## Foundation implementation surface

The foundation on main declares `Standard.Result<T, E>` as a sealed class in
`Source/Standard/Result.mist` with plain type parameters. The one-argument
`Result<T>` is an alias for `Result<T, Error>`. The class's private readonly
state is the tagged tuple union `(True, T) | (False, E)`. A class avoids CLR
zero construction through a generic `struct` constraint.
A private constructor accepts that
state; the public `Success` and `Failure` factories establish the literal tag.
Private construction prevents Mist default construction, and Result assignment
is invariant even at `unknown` generic arguments. The current `Inspect()`
method returns the correlated representation. The revised API uses the
`T | E` property and separate success tag, with direct patterns bound
through that property.

Migrate the existing `Inspect()` uses in propagation, Result cleanup and
intrinsic clone arithmetic along with the source callers. Propagation and
cleanup must use the selected case and the Result's ownership contract
when transferring the payload. The same integer payload with opposite
tags must retain distinct propagation behavior after this migration.

`ResultSuccess<T>` and `ResultFailure<E>` are typed construction projections,
produced by generic extension methods `AsSuccess` and `AsFailure`. Target-directed
binding selects and records a `ResultConstructionExpression`. Existing Result
values use identity assignment; projections or closed factories express nesting.
The revised binder uses the Result's case and payload types when binding
direct patterns and judging exhaustiveness.

`ResultPropagationExpression` records its operand, success and failure tuple
constituents, error slot, and the nearest callable's failure return. Stage 5
validates that return's error destination. The flow graph gives failure its
ordinary return and scope-leave path. Emission sequences propagation through the
same statement-hoisting and lifetime machinery as other early returns.
The shipped compiler still contains Result-specific discipline and cleanup
paths. Ownership v3 refuses a linear payload in the existing plain `T` slot.
Restoring G2 requires the projected declaration and its public transfers to
work through the current ownership checks.

Main names the abstract domain-error contract `Error` and uses
`MessageError` for message values. The revised API names the abstract
contract `IError` and uses `Error` for its concrete default implementation.
Migrate message-only callers to `new Error(message)` and CLR-adapter callers
to `Error.GetOriginalException()`. Standard
operations that already propagate a native failure into the default channel,
including integer division, must supply the ordinary conversion to the
concrete `Error`. Typed errors such as `DivisionError` retain their own
structured fields in explicit error channels.

## Arithmetic implementation surface

Numeric Standard declarations expose the uncertain return contract: integer `/`
and `%` return `Result<T, DivisionError>` at their own width, including `SByte`
and `Int16`; decimal binary arithmetic returns `Result<Decimal, System.Exception>`.
The binder selects the numeric success type only from sound operand facts,
before dependent lookup. Stage 5 validates the finished model.

Each integer type declares reusable nested refinements: `Nonzero` excludes zero;
signed types also declare `QuotientDividend` (excluding their minimum) and
`QuotientDivisor` (excluding negative one). `ArithmeticProof` consumes these
predicates through `Requirement` and `Admitted`. Division requires `Nonzero`
and either quotient refinement. A proven violation reports `MIST0484`. Unknown
safety calls the corresponding `ResultArithmetic.DivideChecked*` or
`RemainderChecked*` API. Remainder needs only `Nonzero`; the guarded numeric
`Remainder*` route defines minimum remainder negative one as zero without a
trapping backend instruction. Fixed-width addition, subtraction, multiplication
and signed negation keep their wrapping behavior.

`OperandFacts` reads constants, declared refinements and lexical guard facts.
A name assigned anywhere in the callable, exposed through a ref argument, or
used as a typed or inferred ref-alias initializer, or returned by ref, supplies
no stored facts. This conservative
write scan includes nested callables, branches and loop backedges. `IntegerOperandFold`
uses the selected result width, including wrapping, rather than a wider intermediate.
Guard bounds use the same evaluated-value facts, including when an integral bound
is converted to Decimal. Unknown bounds do not narrow either domain. Exact integral
facts retain the full UInt64 range alongside the shared signed interval facts;
full-width constants are checked against Standard's predicates through the shared
Decimal set representation, which represents every UInt64 value exactly.
Properties and calls acquire no facts from a previous evaluation. Operands are
passed once to the selected helper or operator.

`DecimalOperandFacts` uses shared `RealRequirement`/`RealSet` semantics for
constants, declarations and guard narrowing under the same mutation gate.
`DecimalArithmeticProof` checks constant arithmetic and conservative interval
endpoints: safe operations keep Decimal, known overflow or zero division is
refused, and uncertainty calls the checked Decimal helpers. Remainder only needs
a nonzero divisor and never forms an overflowing quotient. The checked helpers
capture raw CLR Decimal operations through the pure-callable `Exception.CatchDecimal`
boundary, which shares the existing Catch implementation and accepts only a
pure binary Decimal callback. Float and double retain IEEE infinities and NaNs as values.

All eleven numeric types declare ordinary Result/value, value/Result and
Result/Result arithmetic overloads. Integer native errors remain `DivisionError`;
decimal native errors remain `System.Exception`. Generic overloads are the ordinary contract: they preserve the input error domain
exactly, or the union of two domains, and add the underlying operation's native failure only when the
operation can fail. The only concrete overloads keep `Result<T, Error>` operands in the shared `Error`
channel where the operation itself can fail (integer `/` and `%`, every decimal operator).
The revised API uses Standard's conversions from `DivisionError` and
`System.Exception` to construct that channel's error value.
Emitted C# defines a composition helper only for a declaration and specialization that emitted code calls. Assigning that
union to a different error contract requires explicit inspection/mapping. A final postfix `!`
propagates one layer after composition. Each overload propagates only from its
own body, so both operands are evaluated eagerly and two failures choose the left.
Result assignment remains invariant.

Operator declarations support inferred type parameters and ordinary constraints.
Resolution discovers composition declarations through a Result operand's numeric
payload type; bare numeric operands do not admit these candidates. This restriction
applies to Standard numeric declarations; user operators on either operand retain
ordinary lookup even when a parameter is a Result. Newtype clones
exclude Result composition operators before resolving their signatures, while
intrinsic numeric operators retain their fallible contracts. Their target
implementations invoke the checked source operation once and wrap only its success. Numeric Mist-bodied
operators become named target methods in `MistIntrinsics`, and generic operators
use the existing specialization registry so closed Result and union representations
agree at parameters, returns and calls.

## CLR boundary implementation surface

`Standard/Exception.mist` supplies the static extension intrinsic on
`System.Exception`. On main, `StandardErrorAdaptation` exposes the implicit
conversion to `ExceptionError` to ordinary cast selection from the foreign
source and its derived types. Under the revised API, a default error return
selects the direct conversion to the concrete `Error` and uses
`GetOriginalException()` to recover the captured reference.

`ClrCatch` identifies the intrinsic and adapts a task payload before PostfixBinder
inserts an ordinary task Drop. Variadic inference closes the argument pack before
querying a deferred callable's return shape. `ClrCatchEmitter` receives prepared
callable/argument values outside the protected region and invokes once inside it.
Its task form places both invocation and await in the same try, catching
System.Exception, including cancellation, into a normally completed Result. The
sample `ClrCatch` banks runtime behavior through AllFeaturesV2.
