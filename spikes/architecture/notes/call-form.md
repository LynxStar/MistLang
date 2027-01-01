# Keeping the winning call form

MIST-4666 covers change 1 of the model survey. Seven functions in five files
reconstructed a parameter or chose a collection reading. One producer,
`CallForm`, now maps each supplied argument to its original slot, declaration,
expanded parameter, storage requirement and target. A position that can take
either a collection or one element also retains the alternative for trials.
The mapping uses `ValuePack` for fixed ends, expansion and omitted defaults.
A default and a zero-width spread consume no rows.

`OverloadChoice` carries the winning form alongside the substitution. Bound
method calls, constructions, indexers and initializer calls to `Add` retain it.
Constructor chains consume it during binding. The declared parameter types
remain available separately for signature consumers, including the CLR's
optional output types.

## Readers

| Survey reader | Source of the answer |
| --- | --- |
| `OverloadResolution.ParameterType` | Removed. Applicability, ranking, signature ties, enum fallback and length erasure read the match's CLR-adjusted target. The length-erasing trial has its own form. |
| `ArgumentBinder.Targets` | Removed. The sole candidate supplies a provisional form before expressions have types. It gives lambdas and tuple literals an element context. |
| `ArgumentBinder.Settle` | Reads each match's target, failed parameter and original declaration. Spread lending uses the expanded parameter. |
| `ArgumentBinder.ArrayTargets` | Removed. The literal takes one target. An unchecked lone candidate can accept the literal whole by retyping its elements. |
| `FlagsBinder.Slot` | Removed. Flags retries, lambda trials and index binding read the chosen match. |
| `ContextualExpressionTrials.AcceptsConstruction` | Reads the nested construction's form. This is still a trial, so it may check the alternative. |
| `ImplicitConversions.AtParameters` | Reads the recorded conversion target and storage requirement. Fixed operator and function signatures have no overload choice to read. |

## Scope and checks

There are no language corrections in this change. `TypeArgumentInference.InferCollected`
still asks about enumerability before a closing exists. Value packs retain
their existing conversion policy. The binder still gives deferred method groups
the expanded signature positionally. Stage 5 and emission are outside this
change.

Two new Tier 1 cases distinguish an array element from the whole collection.
Five new Tier 2 cases cover two middle-pack widths, an optional CLR output
beside a default, conversion of an enumerable, and retyping an array literal
after inference. Existing Tier 2 empty-spread cases also check the retained
form on a call and a construction. No tests were removed. No mutable fields or
settable properties assigned after construction were added. No owner document,
sample baseline or Storm source changed.

## For the owner

These are compatibility decisions. Each comparison used the same small
program with the original compiler and an experimental binder that applied
the ranking target unconditionally. The delivered binder preserves the
original result.

### Implicit conversions at a single collection argument

Should the selected destination also govern implicit operators and Result
construction when enumerability points to the other destination?
Variadics 13.2 collects arguments assignable to the element and 13.7 refuses
an incompatible element. Cast operators 7.3 and 7.5 consider a conversion
declared on either side. Exceptions 1.13 constructs a Result from a payload
accepted by exactly one alternative. The choice of destination determines
whether those rules apply. The form keeps a separate conversion target where
applying them would change the program.

- Passing an array to an element's operator gives MIST0736. Applying the
  element conversion prints `cast` then `1`.

```mist
using Standard;
namespace Element;
public class Box {
    public static implicit operator Box(int[] v) { Console.WriteLine("cast"); return new Box(); }
}
public class Program {
    public static void Show(params Box[] xs) { Console.WriteLine(xs.Length); }
    public static void Main(string[] args) { int[] a = [1, 2]; Show(a); }
}
```

- Converting a scalar to the entire array gives MIST0157. Applying the
  collection conversion prints `cast` then `2`.

```mist
using Standard;
namespace Whole;
public class Box {
    public static implicit operator int[](Box v) { Console.WriteLine("cast"); return [1,2]; }
}
public class Program {
    public static void Show(params int[] xs) { Console.WriteLine(xs.Length); }
    public static void Main(string[] args) { Show(new Box()); }
}
```

- An array as a Result payload gives MIST0736. Constructing the element
  prints `1`.

```mist
using Standard;
namespace Wrap;
public class Program {
    public static void Show(params Result<int[], string>[] xs) { Console.WriteLine(xs.Length); }
    public static void Main(string[] args) { int[] a = [1,2]; Show(a); }
}
```

### Deferred method groups

Should each expanded element supply a function context for a deferred method
group? First-class functions 6.8 and 7.7 use the inferred parameter and the
expected function signature. Variadics 13.2 supplies an element position for
each argument. Positional settlement against the collection gives MIST0387.
Using the function element for each group prints `2`.

```mist
using Standard;
namespace GroupGeneric;
public class Program {
    public static void Show<T>(T tag, params Func<int>[] xs) { Console.WriteLine(xs.Length); }
    public static int One() { return 1; }
    public static void Main(string[] args) { Show(1, One, One); }
}
```

### Array literals after inference

Should a lone closed candidate keep the chance to retype the entire literal?
Array literals 5.1 gives the literal its own array type and 5.3 checks
elements against an explicit array target. Variadics 13.7 requires an
expanded argument to fit one element. Here the second candidate cannot
infer `T`. The unchecked survivor accepts the whole array and prints `2`.
Forcing its provisional element reading gives MIST0157 for `int[2]` to
`byte[]`.

```mist
using Standard;
namespace Retype;
public class Program {
    public static void Show(params byte[] xs) { Console.WriteLine(xs.Length); }
    public static void Show<T>(string x) { Console.WriteLine("other"); }
    public static void Main(string[] args) { Show([1,2]); }
}
```
