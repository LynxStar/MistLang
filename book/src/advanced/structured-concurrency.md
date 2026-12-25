# Structured Concurrency

Mist gives each task a place to finish. You can await it yourself, let
Mist await it when the scope exits, or return it to the caller. You can
also store a `Task<T>` in a field of a `relevant` type for cleanup.
Both sync and async methods can start tasks.

The entire program executes within a task scheduler. Concurrency is expressed through a small set of composable primitives:

- **`async` modifier** — declares a method whose return type is implicitly wrapped in `Task<T>`
- **`async` functor** — lifts any method invocation into a scheduled task
- **`await` functor** gives you the result of a `Task<T>` or a `ValueTask<T>`

## Sync vs Async Contexts

The behavior of async method calls depends on the context they appear in. A method body is a **sync context** unless the method is declared `async`, in which case it is an **async context**.

| Context | Async method call behavior | `Task<T>` obtainable via |
|---|---|---|
| Sync Context | Auto-unwrap to `T` by default (implicit await) | Explicit `Task<T>` destination or `async` functor |
| Async Context | Returns `Task<T>` (explicit control) | Direct call or `async` functor |

This distinction gives you sequential-by-default behavior in sync code while providing full concurrency control in async code — without requiring different function signatures or call-site annotations.

## The `async` Modifier

The `async` modifier on a method declaration tells the compiler to wrap the return type in `Task<T>` automatically. You write the inner type; the compiler handles the wrapping.

{{#tabs }}
{{#tab name="Mist" }}
```mist
{{#include ../../snippets/advanced/structured-concurrency/async-modifier.mist}}
```
{{#endtab }}
{{#tab name="Emitted C#" }}
```csharp
{{#include ../../snippets/advanced/structured-concurrency/async-modifier.cs}}
```
{{#endtab }}
{{#endtabs }}

The `async` modifier is valid on instance methods, static methods, top-level functions, and abstract type method signatures. It cannot be combined with `intrinsic`, and it cannot be applied to constructors or operators.

An async method must not explicitly declare `Task<T>` as its return type — the compiler wraps it for you. Writing `async Task<int> Compute()` is a compile-time error.

## The `async` Functor

The `async` keyword can also be used as a prefix functor on any method invocation. This lifts the call into a scheduled task, returning `Task<T>` regardless of whether the method itself is declared `async`.

{{#tabs }}
{{#tab name="Mist" }}
```mist
{{#include ../../snippets/advanced/structured-concurrency/async-functor.mist}}
```
{{#endtab }}
{{#tab name="Emitted C#" }}
```csharp
{{#include ../../snippets/advanced/structured-concurrency/async-functor.cs}}
```
{{#endtab }}
{{#endtabs }}

The `async` functor requires a method invocation as its operand. Applying it to a variable, literal, or property access is a compile-time error.

On an explicitly async target, the functor preserves the task and suppresses automatic completion. On a synchronous target it schedules the call and produces `Task<T>`, including when that target calls async methods internally. The C# backend awaits that promoted target inside the scheduled lambda, so the resulting task completes with `T` and the invocation runs once. A task-typed target also permits capturing a task directly in a sync context.

## The `await` Functor

Write `await` before a `Task<T>` or a `ValueTask<T>` to wait for it and
get its result. You can do this in both sync and async methods.

{{#tabs }}
{{#tab name="Mist" }}
```mist
{{#include ../../snippets/advanced/structured-concurrency/await-functor.mist}}
```
{{#endtab }}
{{#tab name="Emitted C#" }}
```csharp
{{#include ../../snippets/advanced/structured-concurrency/await-functor.cs}}
```
{{#endtab }}
{{#endtabs }}

An `async valuetask` block gives you a linear `ValueTask<T>`. Here
`await task` returns `42`. Awaiting consumes the task, so you can await
it only once.

{{#tabs }}
{{#tab name="Mist" }}
```mist
{{#include ../../snippets/advanced/structured-concurrency/await-value-task.mist}}
```
{{#endtab }}
{{#tab name="Emitted C#" }}
```csharp
{{#include ../../snippets/advanced/structured-concurrency/await-value-task.cs}}
```
{{#endtab }}
{{#endtabs }}

## Auto-Unwrap in Sync Contexts

In a sync context (a method without the `async` modifier), calling an async method automatically awaits the result. The developer writes sequential code; the scheduler handles yielding transparently.

{{#tabs }}
{{#tab name="Mist" }}
```mist
{{#include ../../snippets/advanced/structured-concurrency/auto-unwrap.mist}}
```
{{#endtab }}
{{#tab name="Emitted C#" }}
```csharp
{{#include ../../snippets/advanced/structured-concurrency/auto-unwrap.cs}}
```
{{#endtab }}
{{#endtabs }}

Notice that `result` has type `int`, not `Task<int>`. The auto-unwrap is implicit — you don't need to write `await`. Execution within the sync method is guaranteed sequential: each statement completes before the next begins, even when calling async methods.

Use the `async` functor to schedule a synchronous call or preserve an async call for later coordination. A declaration or return position explicitly typed as `Task<T>` also preserves that task.

## Promotion, Callables and Dispatch

A synchronous Mist method retains its result type when its body completes async work. The C# backend may emit a task-returning implementation and await its callers; this also applies to extension methods and their local functions.

A synchronous function value and a synchronous abstract slot retain their declared signatures. At these boundaries the C# backend uses a completion adapter: invoking the function or slot returns only after the promoted implementation finishes. Synchronous abstract default bodies complete their task calls within the slot as well. These adapters block a thread; they do not introduce another scheduler.

For an optional call, the receiver is evaluated once. An absent receiver skips the invocation and its arguments and yields void; a present receiver completes the promoted call before yielding its result.

{{#tabs }}
{{#tab name="Mist" }}
```mist
{{#include ../../snippets/advanced/structured-concurrency/promotion-dispatch.mist}}
```
{{#endtab }}
{{#tab name="Emitted C#" }}
```csharp
{{#include ../../snippets/advanced/structured-concurrency/promotion-dispatch.cs}}
```
{{#endtab }}
{{#endtabs }}

Automatic completion in getters and constructors remains an open lowering policy: these bodies cannot become C# async methods. This promotion support applies to method bodies and does not settle those two cases.

## Discarded Tasks and Scope-Exit Await

In an async context, calling an async method returns `Task<T>` — it does not auto-unwrap. If you don't assign or await the result, the task becomes a *discarded task*. Discarded tasks are automatically awaited when the enclosing block scope exits.

{{#tabs }}
{{#tab name="Mist" }}
```mist
{{#include ../../snippets/advanced/structured-concurrency/scope-exit-await.mist}}
```
{{#endtab }}
{{#tab name="Emitted C#" }}
```csharp
{{#include ../../snippets/advanced/structured-concurrency/scope-exit-await.cs}}
```
{{#endtab }}
{{#endtabs }}

Both `FetchData()` and `SendNotification()` run concurrently. At the end of `ProcessAll`, the compiler awaits outstanding tasks through scope-exit cleanup, ensuring both complete before the method returns.

This also applies to `Task<T>` variables that are assigned but never explicitly awaited within the same scope — they are treated as discarded and awaited at scope exit.

## The Structured Concurrency Guarantee

Mist makes sure each task has somewhere to complete. A task can be:

1. Explicitly awaited with `await`
2. Implicitly awaited at scope exit (discarded task handling)
3. Returned to the calling scope
4. Held in a field for cleanup

Here `GetTask()` hands the task back to `Main()`. The explicit `Task<int>`
local keeps the task so `Main()` can choose when to await it.

{{#tabs }}
{{#tab name="Mist" }}
```mist
{{#include ../../snippets/advanced/structured-concurrency/no-orphans.mist}}
```
{{#endtab }}
{{#tab name="Emitted C#" }}
```csharp
{{#include ../../snippets/advanced/structured-concurrency/no-orphans.cs}}
```
{{#endtab }}
{{#endtabs }}

A [`relevant` type](./drop-semantics.md#relevant-types) can hold an ordinary
task in a field. A task that holds an ownership loan must stay inside the
lender's scope. Await the call directly or give its task a new local of its
own. Pending tasks finish before the lender leaves scope.

A `Task<T>` can be passed as a method argument because the callee's scope is nested within the caller's scope — the task remains governed by the caller's structured concurrency guarantee.

## Yield Points and Scheduler Behavior

Every invocation of an async method — whether called directly or via the `async` functor — is a *yield point*. At a yield point, the task scheduler gains control and may run other pending tasks before resuming the current one.

{{#tabs }}
{{#tab name="Mist" }}
```mist
{{#include ../../snippets/advanced/structured-concurrency/yield-points.mist}}
```
{{#endtab }}
{{#tab name="Emitted C#" }}
```csharp
{{#include ../../snippets/advanced/structured-concurrency/yield-points.cs}}
```
{{#endtab }}
{{#endtabs }}

In a sync context, yield points don't affect the visible execution order — the method resumes after the yield and proceeds to the next statement sequentially. Other tasks may execute during the yield, but this is invisible to the developer's code.

If no other tasks are enqueued when a yield point is reached, the scheduler resumes the current task immediately without delay. You can also create an explicit yield point using `Task.Yield()` to give other tasks a chance to run.

## Multi-Await on Completed Tasks

A `Task<T>` can be awaited multiple times. Each `await` on a completed task returns the same result immediately without re-executing the work. This is useful when multiple parts of your code need the same computed value.

{{#tabs }}
{{#tab name="Mist" }}
```mist
{{#include ../../snippets/advanced/structured-concurrency/multi-await.mist}}
```
{{#endtab }}
{{#tab name="Emitted C#" }}
```csharp
{{#include ../../snippets/advanced/structured-concurrency/multi-await.cs}}
```
{{#endtab }}
{{#endtabs }}

The computation runs once. Both `first` and `second` receive the same
value. A `Task<T>` cannot carry a changeable owned result because two
awaits would hand out the same value twice. A linear `ValueTask<T>` can
carry an owned result because awaiting it consumes the task.


## Foreign task failures

For a task-returning callable, `System.Exception.Catch` produces
`Task<Result<T, System.Exception>>`. The generated boundary covers both invoking
the callable and awaiting its task. In a synchronous context, normal auto-await
unwraps this adapted task; an async context can await it explicitly.

{{#tabs }}
{{#tab name="Mist" }}
```mist
{{#include ../../snippets/advanced/structured-concurrency/catch-task.mist}}
```
{{#endtab }}
{{#tab name="Emitted C#" }}
```csharp
{{#include ../../snippets/advanced/structured-concurrency/catch-task.cs}}
```
{{#endtab }}
{{#endtabs }}

A caught `OperationCanceledException`, including a derived cancellation exception,
is a failure Result carrying the original object. The adapter task completes
normally with that Result. Postfix `!` propagates its error under the ordinary
Result contract. Raw CLR tasks keep their cancellation and failure behavior.
