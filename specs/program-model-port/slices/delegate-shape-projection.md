# CLR delegate shape projection

The binding path runs from `DelegateShape` to `DelegateProjection` in
`Construction/Binding`. CallableSteps needs a nominal projection. Invocation,
conversion and inference can instead ask for a signature or its original method.
See [port design](../design.md), delegate-func-conversion requirements 1–3 and
6–8, and first-class-functions on structural identity and ambient projection.
Conversion policy and ambient projection remain with their callers.

## Contract map

There are no source out parameters, iterator methods, records or record copies
on this path. List.Find and Any are short-circuit searches. ConvertAll eagerly
closes exactly the selected method's parameters. All entities and live member
lists are borrowed for the call. No diagnostic or source anchor is created here.
Missing information returns to the same caller for recovery.

| Mist signature | Identity, failure and evaluation |
| --- | --- |
| `IMethod? InvokeOf(IMistType subject, IDelegateFacts facts)` | Unwrap one construction. Walk only concrete definitions and concrete bases, checking each immediate base's exact fully qualified name against System.MulticastDelegate before advancing. Never unwrap a base. Search only the starting definition in list order for the first exact Invoke. Return that entity or absence. |
| `IFunctionType? Of(IMistType subject, IDelegateFacts facts)` | Return a structural function unchanged. Otherwise use InvokeOf once, eliminating a duplicate ancestry walk. Absent method means absent shape. Make one receiver substitution, apply without interning in parameter order then to the result. A fresh function owns the sized list and borrows its types. |
| `IMistType Projected(IMistType subject, object interner, IDelegateFacts facts)` | Preserve functions and misses by reference. Intern a successful shape with the original receiver as the CLR delegate. The model's interner owns the result and distinguishes nominal keys. |
| `bool UsesReferences(IMistType subject, IDelegateFacts facts)` | False on a miss. Check the selected method's return first, then parameters to the first ref flag. No substitution. |
| `bool SameShape(IFunctionType left, IFunctionType right)` | Compare count, result name, then ordered parameter names, stopping at the first mismatch. Fully qualified string equality ignores entity identity, passing mode and nominal origin. |

## Bridges

* Remove `Source/Mist/ProgramModel/Construction/Binding/DelegateProjection.ProgramModelSeed.cs`
  when bootstrap builds the default compiler with Mist. The variant excludes it.
* Remove sibling `DelegateShape.cs` when callers can use the Mist API and the
  concrete entities, receiver substitution and interner are available in Mist.
  Its stateless facts adapter narrows model types, applies the existing closing
  and constructs or interns functions. The interner is an opaque borrowed handle.
  Method and parameter reads use published contracts directly.

## Allocation and proof

Debug net10.0, Apple arm64, current-thread allocated bytes per call over
100,000 calls after 10,000 warmups. Input is Callback<T> with T Invoke(T),
closed over Probe.Item, with a warm interner. At ed5e268eb the open shape costs
488 B, the closed shape 1,000 B and its projection 1,376 B. Structural and
ordinary Of, reference detection and shape comparison cost 0 B.

The seed measures 400 B, 912 B and 1,288 B respectively. The indexed loop
avoids capturing the substitution for ConvertAll. The four zero-allocation
cases remain at zero. These measurements include the existing function naming
and interner work and exclude fixture construction.

`DelegateProjectionTests` covers ancestry, selection and name comparison at
Tier 1, then recovery, identity, substitution and interning at Tier 2.
`DelegateReferenceSignatureTests` covers ref returns and parameter directions.
The invocation binding and signature tests exercise consumers on both builds.
