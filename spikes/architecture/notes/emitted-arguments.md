# Emitted arguments

The survey found seven predictions in six binder files. They now use one
description, `EmittedArgument`, and one result, `ConversionEvidence`, in
[the Stage 4 ambient provider](../../../Source/Mist/Backends/CSharpTranspiler/AmbientProvider/Conversions/).
The binder needs the answer before it can commit a binding. Waiting until
Stage 6 would lose the original choice of element type for an array literal.
These are in-memory queries on the projected model. They need no assembly
load, emitter run or trial C# compilation.

A result carries a reason and one of three degrees of certainty. A possible
conversion can keep a candidate alive. Only proof can justify choosing it.
For a composite value the weakest part limits the result. A failed part
retains its reason. For example, a possible interface conversion inside a
tuple remains possible for the tuple.

## Readers

| Earlier decision | What it reads now |
| --- | --- |
| `TypeParameterConstruction.ReachOf` | `EmittedArgument.To` on the original value and on the result of a successful target-directed trial. Only the latter can join the proven set after Mist declines the original. |
| `TypeParameterConstruction.ReachesByParts` | The same query descends into slots, switch arms and lambda results. `Contains` shares the walk of bound inputs for array and flags literals. |
| `ConstraintSignatureOrder.Reaches` | `EmittedConversion.BetweenTargets` supplies directional evidence. `SameTarget` accepts emitted identity or proof in both directions. Exact matches use the argument's tuple slots and lambda result. |
| `RuntimeConstructorJudgment.IsTakenByCSharp` | `StandardTo` asks about standard conversions, span elements and callable shapes. The binder supplies the trial for a callable and retries the remaining arguments with Mist selection. |
| `ShapeConstruction.MayConvert` | After prior failures and ordinary assignment, `ToPresentValue` checks absence and range before using `To` for the held type. |
| `StandardConversion.Exists` | `Check(...).CanPass` retains the conservative answer for equality, ref-struct text, comparability, common arms and tuple entry. A missing CLR interface fact can no longer be mistaken for proof in the evidence. |
| `UnprovenConversion.MayExist` | `EmittedConversion.BeyondMist` supplies the same fallback for arguments and target comparisons, including dynamic values, folded constants, operators and foreign types. Its success is always possible. |

The kinds of conversion allowed at a slot still matter. For example,
`200 + 200` has constant-expression form, but cannot initialize the held
`byte` of an optional. An intrinsic's runtime constructor can take text
as a span of characters. That check cannot license a conversion in an
ordinary Mist call. Both standard and speculative delegate conversions
use the same parameter and return directions, with the standard relation
also requiring matching delegate families.

`Best` and `MayBeBest` read one pairwise comparison. A better rival at any
position rules out a win. An uncertain position can prevent proof even
when another position favors the candidate. The emitted order can prefer
`sbyte` over `byte`. Mist's own `OverloadResolution` still ties them as
[method overloading §3.3](../../../specs/method-overloading/requirements.md)
requires. `ConstructorConstraintSelection.Fits`, `Assignability` and the
Mist conversion classifier do not ask the new argument question.

Each retargeting attempt keeps the Mist fit and discarded trial result
once per argument position and target type identity. The winner is bound
again to retain its declarations. Nothing is shared between calls.

## Boundaries and checks

The binder still knows when to leave a call to C#, when to retry with
erased lengths, how to enter a result, and which callable to trial.
It still consults projected facts for tuple inference and flags. Equality
and ref-struct formatting have their own operator choices. This change
does not move those policies, change any diagnostic or correct a language
decision. Stage 5 readers of the moved type and standard conversion facts
change imports only.

Seven Tier 1 cases added, none removed or migrated at any tier. They cover
constant versus nonconstant input, range, nested uncertainty, foreign
targets, signed ordering, and both positions of an uncertain comparison.
Existing binding and constructor tests exercise the reader decisions.

No new fields or settable properties are assigned outside construction.
The trial dictionaries are local to a single call. No thread-static,
thread-local or async-local field was added. No owner document, Storm
source or sample baseline changed.

## For the owner

Should Mist commit to a proven alternative when a conversion of the
original arguments is only possible, or keep the original arguments for
the target compiler?

[Generic constraints §§6.5–6.6](../../../specs/generic-constraints/requirements.md)
require that the argument types “match one of the declared constructor
constraint signatures” and require an error when none match. Section 8.4
requires “factory method constraints or equivalent C# pattern” for
parameterized constructors. [Method overloading §4.3](../../../specs/method-overloading/requirements.md)
requires an ambiguity diagnostic for an ambiguous constructor call.
These rules leave open what counts as a match when a foreign conversion
is uncertain and another argument would change under a new target.

### Keeping the original arguments preserves a valid conversion

```mist
public class Pick
{
    public int Code;
    public Pick(long number, string text) { Code = 1; }
    public Pick(System.Object number, regex pattern) { Code = 2; }
}
public class Program
{
    static T Make<T>(System.IntPtr n) where T : new(long, string), new(System.Object, regex)
    {
        return new T(n, "x");
    }
    public static void Main()
    {
        Console.WriteLine(Make<Pick>(new System.IntPtr(3)).Code);
    }
}
```

With the original string the corresponding .NET 10 overload probe chose
`(long, string)`. Targeting the literal as a regex could change that choice.

### Retargeting can make an otherwise impossible call work

```mist
public class Pick
{
    public int Code;
    public Pick(byte number, string text) { Code = 1; }
    public Pick(System.Object number, regex pattern) { Code = 2; }
}
public class Program
{
    static T Make<T>(System.IntPtr n) where T : new(byte, string), new(System.Object, regex)
    {
        return new T(n, "x");
    }
    public static void Main()
    {
        Console.WriteLine(Make<Pick>(new System.IntPtr(3)).Code);
    }
}
```

Here the .NET 10 probe refused the original string call with `CS1503`
because `nint` cannot implicitly convert to `byte`. With an explicit regex
it chose `(object, Regex)`.

Both Mist programs reached `MIST0736` for an open argument slot before and
after this change. The overload results above are separate C# probes.
Neither Mist program printed a constructor choice. The policy remains open.
