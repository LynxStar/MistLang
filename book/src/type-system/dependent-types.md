# Dependent Types

> **⚠️ Unvetted Content:** From this chapter onward, the book content is auto-generated from spec documents and sample code using Opus and has not been manually reviewed for accuracy. Descriptions may be incorrect or misleading. All code snippets are at least valid compilable Mist, and the `samples/` directory in the repository contains working programs that fully demonstrate each feature end-to-end — trust the code over the prose when in doubt.

Dependent types let you parameterize a type by a value rather than another type. Where generics say "this works for any type T," dependent types say "this is specifically sized to 5" or "this has exactly 3 rows." The value may be a literal or a value known only when the program runs. A literal becomes part of the type's identity; a value known only at run time closes the type with what the compiler can prove about it, and the object carries the value itself (see [Values Known Only When the Program Runs](#values-known-only-when-the-program-runs)). Either way you get compile-time guarantees about dimensions, capacities, and configurations.

Mist dependent types are related to but distinct from refinement types. Refinement types constrain the *range* of values an existing type can hold (e.g., "an int that is positive"). Dependent types parameterize the *type itself* by a value, creating a family of types indexed by that value.

## Dependent Parameter Syntax

A dependent type parameter uses the `Name:ValueType` syntax inside the type parameter list. The colon separates the parameter name from its value type — this distinguishes it from a regular generic type parameter. A named domain can be namespace-qualified: `N:Models.Positive` resolves the same domain as `N:Positive` when that alias is in scope. Named aliases and refinements of permitted scalar types retain their underlying domain restrictions and validate closed values against the refinement. Unknown names and inaccessible domains are reported at the annotation.

{{#tabs }}
{{#tab name="Mist" }}
```mist
{{#include ../../snippets/type-system/dependent-types/syntax.mist}}
```
{{#endtab }}
{{#tab name="Emitted C#" }}
```csharp
{{#include ../../snippets/type-system/dependent-types/syntax.cs}}
```
{{#endtab }}
{{#endtabs }}

In the emitted C#, the dependent parameter `Size:int` becomes a generic type parameter `TSize` constrained to the `IConstIntegral` witness interface. The compiler generates a public static property `Size` that reads the value through the carrier type and converts it to the declared `int`. For a literal closing, this encoding preserves type identity at the .NET level.

## Allowed Value Types

Dependent parameters support all integral types, `bool`, and `char`. These are the types a slot's value may have:

- `int`, `uint`, `long`, `ulong`
- `short`, `ushort`, `byte`, `sbyte`
- `bool`
- `char`

A slot's value is its identity, so a domain must be readonly and stampable. A readonly stampable struct of integral fields qualifies too, when the value is known only at run time (see [A readonly stampable struct as a domain](#a-readonly-stampable-struct-as-a-domain)). A class, a mutable struct, an enum, a newtype, and `float`, `double` and `decimal` (at any depth) are refused with MIST0407.

{{#tabs }}
{{#tab name="Mist" }}
```mist
{{#include ../../snippets/type-system/dependent-types/allowed-types.mist}}
```
{{#endtab }}
{{#tab name="Emitted C#" }}
```csharp
{{#include ../../snippets/type-system/dependent-types/allowed-types.cs}}
```
{{#endtab }}
{{#endtabs }}

The eight integral types share one witness, `IConstIntegral`, which holds the value as an `Int128`; `bool` and `char` each have their own (`IConstBool`, `IConstChar`). A carrier struct is named for the value itself (`Const_42`, `Const_Neg1`, `Const_True`, `Const_Char_0x0058`), so one value is one C# type whichever slot it fills, and each read converts it back to the reading parameter's declared type. The compiler only emits the witnesses for the kinds a parameter declares.

Every integral type admits its whole range, `ulong` included. Spellings of one value are one type argument: `Mask<0xFFFF_FFFF_FFFF_FFFF>` and `Mask<18446744073709551615>` are the same type, as `Size<5>`, `Size<5L>` and `Size<0b101>` are.

{{#tabs }}
{{#tab name="Mist" }}
```mist
{{#include ../../snippets/type-system/dependent-types/full-range.mist}}
```
{{#endtab }}
{{#tab name="Emitted C#" }}
```csharp
{{#include ../../snippets/type-system/dependent-types/full-range.cs}}
```
{{#endtab }}
{{#endtabs }}

The three kinds never mix, and a value must fit its slot's type. Each mismatch is refused where the type argument is written, whether in a construction, a method call, an alias, or a base clause:

```text
error MIST0280: Dependent type argument '256' of type 'int' is not assignable to dependent parameter 'N' of type 'byte'.
error MIST0280: Dependent type argument 'true' of type 'bool' is not assignable to dependent parameter 'N' of type 'int'.
error MIST0280: Dependent type argument 'A' of type 'char' is not assignable to dependent parameter 'N' of type 'int'.
```

A `char` never fills an integral slot, even though a `char` expression widens to `int`: `'A'` and `65` would then be two spellings of one type argument interned as two types.

## Using Dependent Parameters as Values

Inside the type body, a dependent parameter name acts as a static value. You can use it in expressions, return it from methods, embed it in string interpolation, or pass it to other methods — anywhere a value of that type is expected.

{{#tabs }}
{{#tab name="Mist" }}
```mist
{{#include ../../snippets/type-system/dependent-types/using-values.mist}}
```
{{#endtab }}
{{#tab name="Emitted C#" }}
```csharp
{{#include ../../snippets/type-system/dependent-types/using-values.cs}}
```
{{#endtab }}
{{#endtabs }}

Multiple dependent parameters each get their own carrier type parameter and static property. The values are available as static members, so they don't occupy instance storage.

A dependent parameter read as a value has its declared type, so `var doubled = Size * 2;` infers an `int`, and it answers that type's members: `Size.ToString()`.

## Reading a Dependent Value from Outside the Type

Each dependent parameter of a class, struct or abstract type is also a get-only property of that type, named after the parameter and typed by its annotation. Read it through a constructed type, through an alias of one, or through any type deriving from one. An instance answers it too: `buffer.Size` is the exact value the object was created with, whatever its type proves about that value ([Reading the slot through a value](#reading-the-slot-through-a-value) below).

{{#tabs }}
{{#tab name="Mist" }}
```mist
{{#include ../../snippets/type-system/dependent-types/properties.mist}}
```
{{#endtab }}
{{#tab name="Emitted C#" }}
```csharp
{{#include ../../snippets/type-system/dependent-types/properties.cs}}
```
{{#endtab }}
{{#endtabs }}

The read is spelled on the construction that declares the property, so `SmallBuffer.Size` becomes `FixedBuffer<Const_10>.Size`. An abstract type's property is read the same way through a type implementing it. The value never changes for the life of the object, and it cannot be assigned, through the type or through an instance:

```text
error MIST0215: Cannot assign to 'FixedBuffer.Size': it has no 'set' or 'init' accessor.
error MIST0210: Cannot assign to a computed value: the left-hand side of an assignment must be a variable, a field, a property, an indexer, an array or span element, or a result returned by ref.
```

The first is `FixedBuffer<5>.Size = 6;`, the second `buffer.Size = 6;`. An ordinary type parameter has no such property, a dependent parameter may not share its name with a member of its own type (`MIST0282`), and two parameters of one list may not share a name (`MIST0408`).

A type alias projects its own dependent parameters too, under the names the alias declares. `Sized<6>.Count` is `6`, and so is `Tagged<7>.Count` though the alias stands for `string` and never names the value: the read is the value the use supplies, so it is emitted as that value, `((int)6)`, rather than as a member of the target. The alias is still transparent everywhere else -- `Sized<6>` is `FixedBuffer<6>`, whose own `Size` reads through it -- and an alias forwarding to another keeps only its own names, so `type Outer<P:int> = Sized<P>;` answers `Outer<4>.P` and not `Outer<4>.Count`.

## Dependent Types on Classes

Classes are the most common host for dependent type parameters. You can mix regular type parameters with dependent parameters in the same parameter list.

{{#tabs }}
{{#tab name="Mist" }}
```mist
{{#include ../../snippets/type-system/dependent-types/classes.mist}}
```
{{#endtab }}
{{#tab name="Emitted C#" }}
```csharp
{{#include ../../snippets/type-system/dependent-types/classes.cs}}
```
{{#endtab }}
{{#endtabs }}

Regular type parameters (`T`) pass through unchanged. Dependent parameters (`Size:int`) are transformed into constrained carrier parameters (`TSize : IConstIntegral`). At the call site, `new TypedBuffer<string, 16>("hello")` supplies `string` for `T` and a carrier struct `Const_16` for `TSize`.

## Dependent Types on Structs

Structs support dependent type parameters with the same syntax and semantics as classes.

{{#tabs }}
{{#tab name="Mist" }}
```mist
{{#include ../../snippets/type-system/dependent-types/structs.mist}}
```
{{#endtab }}
{{#tab name="Emitted C#" }}
```csharp
{{#include ../../snippets/type-system/dependent-types/structs.cs}}
```
{{#endtab }}
{{#endtabs }}

Since structs are value types, a `FixedSpan<3>` carries no heap allocation. The dependent value is accessed through the static property, adding zero per-instance overhead.

## Dependent Types on Abstract Types

Abstract types can declare dependent type parameters to define contracts that depend on a constant value.

{{#tabs }}
{{#tab name="Mist" }}
```mist
{{#include ../../snippets/type-system/dependent-types/abstracts.mist}}
```
{{#endtab }}
{{#tab name="Emitted C#" }}
```csharp
{{#include ../../snippets/type-system/dependent-types/abstracts.cs}}
```
{{#endtab }}
{{#endtabs }}

When a class implements an abstract type with a dependent parameter, it supplies a concrete value (here `8`). The compiler emits the corresponding carrier struct (`Const_8`) as the type argument, and `TinyCollection.Size` reads `8`.

## Dependent Types on Methods

Methods can declare their own dependent type parameters, independent of the enclosing class. This is useful for operations that need a value in their types without requiring the entire class to be parameterized.

{{#tabs }}
{{#tab name="Mist" }}
```mist
{{#include ../../snippets/type-system/dependent-types/methods.mist}}
```
{{#endtab }}
{{#tab name="Emitted C#" }}
```csharp
{{#include ../../snippets/type-system/dependent-types/methods.cs}}
```
{{#endtab }}
{{#endtabs }}

At the call site, you supply the value as a type argument: `DependentMethods.Repeat<3>("hello")`. The compiler resolves `3` to the carrier struct `Const_3`. The argument may also be a value known only at run time, as `Zeroes<count>()` in [A relation through a signature](#a-relation-through-a-signature) below. The `Process` method demonstrates forwarding a dependent parameter — it accepts any `FixedBuffer<N>` and the `N` flows through as a type parameter.

## Forwarding and Widening

A dependent parameter can fill another type's dependent slot, as `N` fills `FixedBuffer<N>` above or a derived class forwards its own parameter to its base. The forwarded parameter's type must widen to the slot's: an `int` parameter may fill a `long` slot.

{{#tabs }}
{{#tab name="Mist" }}
```mist
{{#include ../../snippets/type-system/dependent-types/forwarding.mist}}
```
{{#endtab }}
{{#tab name="Emitted C#" }}
```csharp
{{#include ../../snippets/type-system/dependent-types/forwarding.cs}}
```
{{#endtab }}
{{#endtabs }}

Because a carrier names the value rather than the slot, `NarrowCounter<7>` derives from exactly the `WideCounter<7>` written directly: the assignment compiles, and an `is WideCounter<7>` test on a `NarrowCounter<7>` is true at runtime. Narrowing is refused at the forwarding site, as is any forward between `bool`, `char` and the integral types:

```text
error MIST0281: Dependent type parameter 'M' of type 'long' on 'Derived' cannot be forwarded to parameter 'N' of type 'int' on 'Base' because 'long' is not implicitly convertible to 'int'.
```

A slot whose type is a refinement also asks the forwarded parameter's own refinement to imply it (`MIST0279`).

## Relationship to Refinement Types

Dependent types and refinement types serve different purposes:

- **Refinement types** constrain the *values* a variable can hold at runtime. A `int where > 0` is still an `int`, but the compiler and runtime enforce that it's always positive. Arithmetic on a refined type produces the base type.

- **Dependent types** parameterize the *type itself* by a value. A `FixedBuffer<5>` is a different type from `FixedBuffer<10>` — they cannot be assigned to each other. A closing whose slot is a value known only at run time is typed by a refinement of the slot's domain, so the two features meet there: `FixedBuffer<n>` with `n` a `Range` is a `FixedBuffer<Range>`, which a `FixedBuffer<15>` fits.

Use refinement types when you want to restrict what values flow through a variable. Use dependent types when the constant should be part of the type's structure — dimensions, capacities, protocol versions, or any value that distinguishes one instantiation from another at the type level.

## Refinement Type Constraints

While the previous section explained the *conceptual* difference between refinement types and dependent types, there is a direct syntactic connection between the two: you can use a refinement type as a dependent parameter constraint.

When you write `Count:int`, you're saying "Count is an int." But you can also write `Count:PositiveInt` where `PositiveInt` is a refinement type alias — the compiler resolves the refinement's base type and uses that as the dependent parameter's value type. This lets you document intent at the type-parameter level: the parameter isn't just any int, it's specifically a positive int.

{{#tabs }}
{{#tab name="Mist" }}
```mist
{{#include ../../snippets/type-system/dependent-types/refinement-constraints.mist}}
```
{{#endtab }}
{{#tab name="Emitted C#" }}
```csharp
{{#include ../../snippets/type-system/dependent-types/refinement-constraints.cs}}
```
{{#endtab }}
{{#endtabs }}

The refinement type's base type must be in the set of allowed dependent value types (integral types, `bool`, and `char`). In the emitted C#, the constraint resolves to the same carrier-interface pattern as a plain primitive constraint — `PositiveInt` has base type `int`, so the emitted code uses `IConstIntegral` and reads the value as an `int`.

## Type Identity Semantics

Different literal values produce distinct types. `FixedBuffer<5>` and `FixedBuffer<10>` are not interchangeable — you cannot assign one to the other, and a function expecting `FixedBuffer<5>` will not accept a `FixedBuffer<10>`. Two literal closings are the same type exactly when their values are equal. A slot that is not a literal is judged by refinement instead: a value fits where what is provable about its slot lies inside the expected one ([A closing fits by refinement](#a-closing-fits-by-refinement) below).

{{#tabs }}
{{#tab name="Mist" }}
```mist
{{#include ../../snippets/type-system/dependent-types/type-identity.mist}}
```
{{#endtab }}
{{#tab name="Emitted C#" }}
```csharp
{{#include ../../snippets/type-system/dependent-types/type-identity.cs}}
```
{{#endtab }}
{{#endtabs }}

The function `AcceptFive` only accepts `FixedBuffer<5>`. Passing a `FixedBuffer<10>` is a compile-time error: 5 and 10 are different values, and the literal closings are emitted as different C# types, `Const_5` and `Const_10`. Passing a `FixedBuffer<n>` is accepted only where the facts prove `n == 5`. This gives you compile-time guarantees about dimensions and capacities that would otherwise require runtime checks.

You can also use pattern matching to check a value's slot at runtime:

{{#tabs }}
{{#tab name="Mist" }}
```mist
{{#include ../../snippets/type-system/dependent-types/pattern-matching.mist}}
```
{{#endtab }}
{{#tab name="Emitted C#" }}
```csharp
{{#include ../../snippets/type-system/dependent-types/pattern-matching.cs}}
```
{{#endtab }}
{{#endtabs }}

### Testing a sized array or span

Arrays and spans are dependent on their length too: `int[3]` is `Array<int, 3>`, and `Span<int, 3>` carries its length the same way. Their C# spelling drops it -- `int[3]` is `int[]` in the emitted code, and `Span<int, 3>` is `System.Span<int>` -- so a runtime test cannot be spelled as the C# type alone, or a five-element array would pass `is int[3]` and bind as one. The compiler writes the length into every runtime test instead: `int[] { Length: 3 } three`. Distinct sized switch arms stay distinct, and an unsized arm after them still catches every other length.

{{#tabs }}
{{#tab name="Mist" }}
```mist
{{#include ../../snippets/type-system/dependent-types/sized-patterns.mist}}
```
{{#endtab }}
{{#tab name="Emitted C#" }}
```csharp
{{#include ../../snippets/type-system/dependent-types/sized-patterns.cs}}
```
{{#endtab }}
{{#endtabs }}

The same check reaches a length inside a tuple, `(int[3], string)`, as `{ Item1: { Length: 3 } }`, and `as int[3]` answers `void` for any other length. A test of a sequence whose elements carry their own length, such as `int[3][2]`, is refused (`MIST0013`): no C# pattern can check every element.

## Values Known Only When the Program Runs

A dependent slot can take a value the program computes. The compiler cannot know that value, so it types the slot by what it can prove about it where the type is written: its bounds, a constant, and the values it is known not to be, including what a condition on the current path adds. That is the slot's *refinement*. The object created there carries the exact value. A literal is the refinement with one member, so `new int[3]` is an `Array<int, 3>` as before.

Every example below uses `type Range = int > 10 and < 30;`.

### A slot takes what is provable about a value

With `n` a `Range`, `new int[n]` is an `Array<int, Range>`, and the facts record `a.Length == n`, so `a[n - 1]` is proven in bounds. Inside `if (n > 20)` the facts know more, and `b` is an `Array<int, int > 20 and < 30>`. After `var seven = 7;` they prove the value is 7, so `c` is an `Array<int, 7>` and assigns to an `int[7]` with no test.

{{#tabs }}
{{#tab name="Mist" }}
```mist
{{#include ../../snippets/type-system/dependent-types/runtime-sizes.mist}}
```
{{#endtab }}
{{#tab name="Emitted C#" }}
```csharp
{{#include ../../snippets/type-system/dependent-types/runtime-sizes.cs}}
```
{{#endtab }}
{{#endtabs }}

The value still owes the slot's own contract where the type is written. `Length` is a `ZeroOrPositiveInt`, so a `Range` proves it, and a plain `int` does not. In `Plain`, `k` is an `int`, and `new int[k]` is accepted inside `if (k >= 0)`, where the facts prove the contract. Without that test it is refused:

```text
error MIST0272: Cannot assign 'int' to 'ZeroOrPositiveInt' without proving its refinement '>= 0' (fails when k <= -1): narrow the value with a pattern first.
```

No guard is emitted: the length is erased in C#, as for any array, and the proof is the compiler's.

### A closing fits by refinement

A value of one closing is used as another where what is provable about each slot lies inside the other's refinement. Both arrays below are `Array<int, Range>`, so `a = new int[m]` is accepted whatever `n` and `m` hold. `new Cell<n>()` is a `Cell<Range>`, but the creation records that its slot holds `n`'s value, so inside `if (n == 15)` it is a `Cell<15>`.

{{#tabs }}
{{#tab name="Mist" }}
```mist
{{#include ../../snippets/type-system/dependent-types/runtime-fits.mist}}
```
{{#endtab }}
{{#tab name="Emitted C#" }}
```csharp
{{#include ../../snippets/type-system/dependent-types/runtime-fits.cs}}
```
{{#endtab }}
{{#endtabs }}

Outside that test, `Cell<15> x = cell;` is refused, with a value the proof fails for. Nothing is checked when the program runs except a test the program writes:

```text
error MIST0626: 'Cell<n>' is not proven to be 'Cell<15>': 'n' and '15' are not proven identical (fails when n <= 14).
```

A type argument never widens. A `List<Cell<15>>` is not a `List<Cell<Range>>`, or adding a `Cell<20>` through the wider list would put a 20 where a `Cell<15>` is read. A `ref` or `out` argument and a `ref` local meet the same way. In the emitted C#, a struct closed with a refinement is one C# type for that refinement, `Cell<Anchor_Integral_11_29>`, and becomes the literal closing through a conversion where the proof holds.

### What is written in a slot

A slot takes a literal or a name: a local, a parameter, a field, a dependent parameter in scope, or a member reached by a dotted path of names, such as `source.Length`.

{{#tabs }}
{{#tab name="Mist" }}
```mist
{{#include ../../snippets/type-system/dependent-types/runtime-slot-names.mist}}
```
{{#endtab }}
{{#tab name="Emitted C#" }}
```csharp
{{#include ../../snippets/type-system/dependent-types/runtime-slot-names.cs}}
```
{{#endtab }}
{{#endtabs }}

No other expression is written in a slot. `new Array<string, n + 1>(...)` does not compile: give the value to a variable and name the variable, as `size` above. `new T[e]` still takes any expression. Where a name in a dependent slot is both a value in scope and a type, the value wins, and the type is written by its fully qualified name.

### Reading the slot through a value

Every type answers its dependent parameters through an instance. `ring.Capacity` is the exact value the ring was created with, and never changes. `Ring<unknown>` admits every capacity, and a value of it narrows like any other: inside `if (ring.Capacity == 4)` it is a `Ring<4>`. A field typed with the parameter, `int[Capacity] Slots`, has `Slots.Length == Capacity`.

{{#tabs }}
{{#tab name="Mist" }}
```mist
{{#include ../../snippets/type-system/dependent-types/runtime-instance-reads.mist}}
```
{{#endtab }}
{{#tab name="Emitted C#" }}
```csharp
{{#include ../../snippets/type-system/dependent-types/runtime-instance-reads.cs}}
```
{{#endtab }}
{{#endtabs }}

Through a value, a member's signature reads that value's own slot. With `t` a `Taker<Range>`, a method `void Take(int[N] a)` takes an `int[t.N]`, not any `int[Range]`, so an array of one length cannot reach an object closed with another. `t.Take(new int[n])` is refused unless the facts prove `n == t.N`:

```text
error MIST0626: 'int[n]' is not proven to be 'int[t.N]': 'n' and 't.N' are not proven identical (fails when n <= t.N - 1 and t.N >= 11 and t.N <= 29).
```

### A relation through a signature

A method's dependent parameter takes a value known at run time: `Zeroes<count>()` is an `Array<int, ZeroOrPositiveInt>` whose `Length` is `count`. An array's length slot in a return type may name a `readonly` value parameter, so `Ones(count)` carries the same relation through an ordinary argument. `Blit(a, b)` infers `N` from `a` and proves `b`'s length equal to it, because both are `count`.

{{#tabs }}
{{#tab name="Mist" }}
```mist
{{#include ../../snippets/type-system/dependent-types/runtime-signatures.mist}}
```
{{#endtab }}
{{#tab name="Emitted C#" }}
```csharp
{{#include ../../snippets/type-system/dependent-types/runtime-signatures.cs}}
```
{{#endtab }}
{{#endtabs }}

A shared refinement is not enough. Two `Array<int, ZeroOrPositiveInt>` values fit each other but may hold different lengths, so `Blit(p, q)` with `p = Zeroes<count>()` and `q = Zeroes<other>()` is refused:

```text
error MIST0626: 'int[other]' is not proven to be 'int[p.Length]': 'other' and 'p.Length' are not proven identical (fails when count <= other - 1).
```

### Testing a value against a closing

A name in a test's slot stands for the refinement the facts prove for it where the test is written. `thing is Ring<n>` passes for a `Ring<20>`, because 20 lies in `Range`. Inside `n == 15 &&` the same test asks for a capacity of 15. `Ring<unknown>` admits every closing of `Ring`, and a value that is not a `Ring` at all, such as a string, fails it.

{{#tabs }}
{{#tab name="Mist" }}
```mist
{{#include ../../snippets/type-system/dependent-types/runtime-tests.mist}}
```
{{#endtab }}
{{#tab name="Emitted C#" }}
```csharp
{{#include ../../snippets/type-system/dependent-types/runtime-tests.cs}}
```
{{#endtab }}
{{#endtabs }}

The emitted test compares the object's slot with the refinement's predicate, `__Capacity >= 11 && __Capacity <= 29`. Where the test passes, its binding's read lies inside the refinement; it is not proven equal to `n`. Compare them with `found.Capacity == n` when you need that.

### Static storage by value

Each closing with an exact value has its own static storage, whether the value is a literal or known only at run time. `Counter<n>.hits` with `n` equal to 1 is `Counter<1>.hits`, and `Counter<n>.slots` has length `n`.

{{#tabs }}
{{#tab name="Mist" }}
```mist
{{#include ../../snippets/type-system/dependent-types/runtime-statics.mist}}
```
{{#endtab }}
{{#tab name="Emitted C#" }}
```csharp
{{#include ../../snippets/type-system/dependent-types/runtime-statics.cs}}
```
{{#endtab }}
{{#endtabs }}

A closing written with a refinement, `Counter<ZeroOrPositiveInt>`, names no single value. A static method that reads no dependent parameter and no static field, as `Twice`, is reached through it; a static field is refused:

```text
error MIST0629: 'Counter<ZeroOrPositiveInt>' names no single value of 'N', so it cannot be created, defaulted or have its static field or auto-property 'hits' reached. Name a value instead.
```

### An abstract at more than one value

A class may implement one abstract at several values. A value held as the abstract holds exactly one of those closings and keeps it, so `b.N` has one answer. `ISized<Above1> b = new Both();` holds `ISized<2>`, the only closing of `Both` above 1, and `Use(b)` infers `N` from it. A test asks the object: `o is ISized<1>` passes, and `o is ISized<ZeroOrPositiveInt>` fails, because two closings fit.

{{#tabs }}
{{#tab name="Mist" }}
```mist
{{#include ../../snippets/type-system/dependent-types/runtime-abstracts.mist}}
```
{{#endtab }}
{{#tab name="Emitted C#" }}
```csharp
{{#include ../../snippets/type-system/dependent-types/runtime-abstracts.cs}}
```
{{#endtab }}
{{#endtabs }}

A conversion that two closings fit is refused. `ISized<ZeroOrPositiveInt> a = new Both();` does not compile:

```text
error MIST0631: 'Both' converts to 'ISized<ZeroOrPositiveInt>' through more than one of its closings: 'ISized<1>', 'ISized<2>'.
```

An abstract's slot never widens either. With `b` the `ISized<Above1>` above, `ISized<ZeroOrPositiveInt> a = b;` is refused, though `b` holds one closing:

```text
error MIST0633: A value held as 'ISized<Above1>' cannot widen to 'ISized<ZeroOrPositiveInt>'. Write the method over the slot, as 'void Use<N:ZeroOrPositiveInt>(ISized<N> s)'.
```

### Closings in containers

A closing written with a value known at run time is an ordinary type argument. A `List<Cell<x>>` gives back `Cell<x>` values, and a test reads a `Ring<x>` back out of a `List<Ring<x>>`. A closing's default is the closing with its own slot value, so `new Cell<x>[2]` with `x` equal to 15 stamps two `Cell<15>` values.

{{#tabs }}
{{#tab name="Mist" }}
```mist
{{#include ../../snippets/type-system/dependent-types/runtime-containers.mist}}
```
{{#endtab }}
{{#tab name="Emitted C#" }}
```csharp
{{#include ../../snippets/type-system/dependent-types/runtime-containers.cs}}
```
{{#endtab }}
{{#endtabs }}

### A readonly stampable struct as a domain

A domain may be a readonly stampable struct, or a refinement or alias of one. Such a slot is always closed with a value known at run time, since no literal spells a struct, and its name stands for the types it was written with. A written closing admits any closing whose type is within those types, so `Marker<p> other = new Marker<r>()` is accepted. Where one parameter binds two closings, as `Combine` does, the two must read one value: two closings over the same unchanged `p` do, while closings over two variables, or over one variable across a reassignment, are refused with MIST0626. Static storage is keyed by the struct's value, so `PointCounter<p>` and `PointCounter<q>` share their statics when `p` and `q` are equal.

{{#tabs }}
{{#tab name="Mist" }}
```mist
{{#include ../../snippets/type-system/dependent-types/runtime-domains.mist}}
```
{{#endtab }}
{{#tab name="Emitted C#" }}
```csharp
{{#include ../../snippets/type-system/dependent-types/runtime-domains.cs}}
```
{{#endtab }}
{{#endtabs }}
