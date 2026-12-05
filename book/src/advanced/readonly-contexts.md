# Readonly Contexts

Mist provides two mechanisms for enforcing immutability at specific points in your code: the `frozen` parameter modifier and the `readonly` block statement. Both are compile-time guarantees — the compiler verifies that no mutation occurs, and the enforcement is erased in the emitted C#. There is no runtime overhead.

These constructs complement the ownership system introduced in the previous chapter. Where ownership tiers control *who* can access a value and *how*, readonly contexts let you create scoped regions where mutation is structurally impossible.

## The `frozen` Parameter Modifier

A `frozen` parameter lets the callee read an owned value with the
guarantee that it will stay unchanged for the whole loan. The callee
cannot keep the loan after it ends. Use a [`readonly` parameter](#readonly-parameters)
for an ordinary type when only the callee needs to refrain from changing it.
Other holders of that shared reference may still make changes.

{{#tabs }}
{{#tab name="Mist" }}
```mist
{{#include ../../snippets/advanced/readonly-contexts/frozen-parameter.mist}}
```
{{#endtab }}
{{#tab name="Emitted C#" }}
```csharp
{{#include ../../snippets/advanced/readonly-contexts/frozen-parameter.cs}}
```
{{#endtab }}
{{#endtabs }}

`FreezeAndRead` reads the pair's sum. It cannot call `SetX` or assign to
`p.X`. After the call, the owner can change the pair again.

## While a Value Is Frozen

While the loan is out, the owner can still read the value or lend it as
`frozen` or `readonly ref`. The owner cannot change it, move it or make a
mutable borrow. For a synchronous call the loan ends when the call returns.
For an async call it ends when the task is awaited.

{{#tabs }}
{{#tab name="Mist" }}
```mist
{{#include ../../snippets/advanced/readonly-contexts/lent-frozen.mist}}
```
{{#endtab }}
{{#tab name="Emitted C#" }}
```csharp
{{#include ../../snippets/advanced/readonly-contexts/lent-frozen.cs}}
```
{{#endtab }}
{{#endtabs }}

In this example the reader sees 100. After the loan ends, the owner changes
the reading to 200.

## The `readonly` Block Statement

The `readonly { }` block creates a lexical scope where all field access is treated as immutable. Inside the block, you cannot assign to fields, call mutating methods on `this`, or perform any operation that would modify state. You can still read fields, call readonly methods, and work with local variables.

{{#tabs }}
{{#tab name="Mist" }}
```mist
{{#include ../../snippets/advanced/readonly-contexts/readonly-block.mist}}
```
{{#endtab }}
{{#tab name="Emitted C#" }}
```csharp
{{#include ../../snippets/advanced/readonly-contexts/readonly-block.cs}}
```
{{#endtab }}
{{#endtabs }}

The restriction is on what the block was given, not on what the method made. On an object the enclosing method owns, such as one it just created, the block may still assign fields, write through an index, and call `local` members, so it may `Add` to a list the method built. [Pure and Local Members](./purity.md#what-a-pure-scope-may-call) explains ownership and `local`.

In the emitted C#, the `readonly` keyword is stripped and the block becomes a plain `{ }` scope. The immutability guarantee exists only at compile time — the Mist compiler rejects any mutation attempt inside the block before code generation.

## Readonly Blocks in Constructors

A particularly useful application of `readonly` blocks is inside constructors. Constructors normally have *constructor privilege* — they can assign to readonly fields and call setters. A `readonly` block inside a constructor **suspends** this privilege, creating a region where even the constructor cannot mutate fields.

{{#tabs }}
{{#tab name="Mist" }}
```mist
{{#include ../../snippets/advanced/readonly-contexts/readonly-constructor.mist}}
```
{{#endtab }}
{{#tab name="Emitted C#" }}
```csharp
{{#include ../../snippets/advanced/readonly-contexts/readonly-constructor.cs}}
```
{{#endtab }}
{{#endtabs }}

This pattern is useful when a constructor needs to perform validation or computation after field initialization but wants to guarantee it doesn't accidentally modify the fields it just set.

## Readonly Parameters

A `readonly` parameter promises the caller that the method will not change the argument through it. The promise covers what the argument's fields and properties reach, however deep: `panel.Main.Raise()` and `panel.Main.Level = 0` are refused exactly as `panel.Raise()` and `panel.Level = 0` would be. Reading through the chain, and calling readonly methods and readonly setters along it, stays fine.

{{#tabs }}
{{#tab name="Mist" }}
```mist
{{#include ../../snippets/advanced/readonly-contexts/readonly-parameter.mist}}
```
{{#endtab }}
{{#tab name="Emitted C#" }}
```csharp
{{#include ../../snippets/advanced/readonly-contexts/readonly-parameter.cs}}
```
{{#endtab }}
{{#endtabs }}

Adding `panel.Main.Raise();` and `panel.Main.Level = 0;` to `Report` is refused at each statement, naming the receiver and the parameter it was reached through:

```text
error MIST0253: Cannot call 'Raise' on 'panel.Main', reached through readonly parameter 'panel': it is not readonly.
error MIST0252: Cannot assign to field 'Level' of 'panel.Main', reached through readonly parameter 'panel'.
```

Only the chain written on the parameter is followed: a local that copies `panel.Main` is an ordinary local. A field written through a `readonly ref` parameter is refused at any depth too; its calls follow [`readonly ref` Parameters](./ref-parameters.md#readonly-ref-parameters).

A method also cannot change its own `readonly` parameter. Assigning it, compound-assigning it, incrementing it, or passing it as a `ref` or `out` argument is refused. A `readonly` parameter passed by value is a copy, so every line of the method sees the value the caller passed. A `readonly ref` parameter is a live view of the caller's variable, so its value can still change through another alias of that variable while the method runs; only the method itself cannot change it:

```text
error MIST0207: Readonly parameter 'count' cannot be reassigned.
error MIST0207: Readonly parameter 'count' cannot be passed as a ref argument.
```

To work with a changing value, copy the parameter into a local first.

## Readonly Generics and Formatting

Interpolating a value, or concatenating it into a string, calls its `ToString(format, provider)` when its type implements `System.IFormattable`, and formatting an optional or a tuple calls it on the value inside. In a readonly context that call must be readonly too. When the value's type is a type parameter, the readonly member cannot know which `ToString` it will run, so the promise is checked where the parameter is given a type: at each call, and at each place a generic type is named with one.

{{#tabs }}
{{#tab name="Mist" }}
```mist
{{#include ../../snippets/advanced/readonly-contexts/readonly-generic-formatting.mist}}
```
{{#endtab }}
{{#tab name="Emitted C#" }}
```csharp
{{#include ../../snippets/advanced/readonly-contexts/readonly-generic-formatting.cs}}
```
{{#endtab }}
{{#endtabs }}

`Celsius.ToString` only reads, so it is inferred readonly and `Label(new Celsius(21.5))` is admitted, as is `Label(7)`. Had it changed a field, the call that gives `T` the type `Celsius` would be refused:

```text
error MIST0258: Cannot use 'Celsius' as type argument 'T': readonly method 'Label' formats it, and the 'ToString' of 'Celsius' is not readonly.
```

The check follows the type parameter wherever it goes. A generic method that is not readonly but passes its own parameter on to `Label` is refused where its parameter is given `Celsius`, a readonly extension method formatting its block's type parameter is refused at the call whose receiver gives it that type, and a readonly method that calls an unmarked generic formatter with such a type is refused at that call. A method that is not readonly may still format a value whose `ToString` changes it.

## When to Use Each Construct

Use `frozen` parameters when you want to accept an owned value and rely on it not changing for as long as you hold it. This is stronger than `readonly ref` — a frozen borrow also stops the owner from changing the value while the loan is out. For an ordinary type, use a `readonly` parameter.

Use `readonly` blocks when you want to create a safe region within a method where you can reason about immutability locally. This is especially valuable in methods that mix mutation and reading — you can isolate the reading portion in a `readonly` block to make the intent explicit and compiler-verified.

Both constructs have zero runtime cost. They exist purely to help you communicate and enforce immutability invariants at compile time.
