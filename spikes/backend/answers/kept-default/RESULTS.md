# L22 kept defaults on a derived ref struct

The emitter already uses the same kept-default selection and call spelling for ordinary structs and ref structs when the body can run on either. In L22/b, the kept body passes the derived receiver as an `IHold` value. C# would have to box that receiver. Roslyn rejected the exact call emitted when the two checks that prevent this copy were bypassed. The investigation stops at that restriction, with a report-only commit.

## Probe results

Measured on destination base `dd1abf332fdb7839b70b27d76a55891f3f16167d` using .NET SDK 10.0.113 on macOS. All program runs, builds and tests used `taskpolicy -a`. Each tracked probe ran once before the experiment and again with the verified compiler.

| Probe | Before | After |
| --- | --- | --- |
| [L22/a](../../probes/L22/a/Program.mist) | Empty stdout, exit 1, `MIST0626` at 6:5 | Same bytes and exit code |
| [L22/b](../../probes/L22/b/Program.mist) | `Go on the base:    101` then `Go on the derived: -1`, empty stderr, exit 0 | Same bytes and exit code |
| [L22/c](../../probes/L22/c/Program.mist) | Empty stdout, exit 1, `MIST0626` at 5:5 | Same bytes and exit code |

Both `MIST0626` messages say that the C# backend cannot lend a location to `Label` because the abstract default has no storage cell for the implementing struct.

## Where the copy fails

The [struct-inheritance spec](../../../../specs/struct-inheritance/requirements.md#introduction) gives struct inheritance static dispatch, without overriding. In the original C#, both `Root.Go` and the copy in `Leaf.Go` spell the call `Label()`. It reaches the abstract default on Root and Leaf's declaration on Leaf. Making Leaf an ordinary struct in a scratch copy printed `101` on both. The ordinary `Leaf.Go` called the kept `__mistDefaultλ1()`, which called Leaf's `__mistDefaultλ0(IHold who)` by passing `this`. Keeping Leaf a ref struct and changing only the scratch probe to zero-argument `Taking()` also printed `101` on both. It used the same two generated methods, with the argument removed.

For the original ref struct, `BoxesThis` recognizes the `ThisExpression` in argument position. `DefaultMemberDuplication.Select` also consults the recursive `RefStructDefaults.Boxed` check. Either guard excludes this copy, and the existing short circuit checks `boxed` first. The storage conditions in `KeptDefaults.Refused` are independent of this synchronous case.

A scratch compiler built with only those two checks bypassed for the kept-copy branch emitted the following on the original program. The source substitutions and build outputs were confined to `TestResults/kept-default/bypass-compiler/`.

```csharp
public int Go()
{
    return __mistDefaultλ1();
}

public int __mistDefaultλ1()
{
    return __mistDefaultλ0(this);
}
```

The call target `__mistDefaultλ0` still takes `IHold who`. Mist reported the C# error as `MIST0003`. Building the emitted project directly confirmed `CS1503` at `L22b/Program.cs:100:32` with “Argument 1: cannot convert from 'L22b.Leaf' to 'L22b.IHold'”. Leaf already provided the explicit interface implementation in this emitted project. That lets Leaf satisfy the CLR interface contract while its values remain stack-only. Mist's [ref-struct requirements 3.11 and 3.12](../../../../specs/ref-structs/requirements.md#requirement-3-stack-only-usage-restrictions) distinguish implementing an interface from passing a ref struct as an interface argument. [C# ref struct reference](https://learn.microsoft.com/en-us/dotnet/csharp/language-reference/builtin-types/ref-struct)

## Routines that select or preserve the target

The two synchronous controls exercised `DefaultMemberDuplication.Select` and `QualifiedCall.KeptDefaultName` on both kinds of struct. The following are the related decisions on the inspected revision.

| Routine | Role |
| --- | --- |
| [`DefaultMemberDuplication.Select`](../../../../Source/Mist/Backends/CSharpTranspiler/Lowering/DefaultMemberDuplication.cs#L82), [`AncestorsCalling`](../../../../Source/Mist/Backends/CSharpTranspiler/Lowering/DefaultMemberDuplication.cs#L447), [`AnswersByDefault`](../../../../Source/Mist/Backends/CSharpTranspiler/Lowering/DefaultMemberDuplication.cs#L458), [`CallsOnSelf`](../../../../Source/Mist/Backends/CSharpTranspiler/Lowering/DefaultMemberDuplication.cs#L486) | Find the closure and ancestor whose source body calls its own default and attach that ancestor as `CalledFrom` on the generated copy. `AnswersByDefault` checks concrete, qualified and mapped answers before treating the ancestor's answer as a default. |
| [`NamedDefaults.Includes` and `Call`](../../../../Source/Mist/Backends/CSharpTranspiler/Lowering/NamedDefaults.cs#L28), [`DefaultMemberDuplication.CalledOnThis` and `NamedOnThis`](../../../../Source/Mist/Backends/CSharpTranspiler/Lowering/DefaultMemberDuplication.cs#L405) | Track name uses and the selected slots on `this`, including function references, and find further default copies reachable from a restated body. |
| [`KeptDefaults.Refused`, `BoxesThis` and `CallsForStorage`](../../../../Source/Mist/Backends/CSharpTranspiler/Lowering/KeptDefaults.cs#L24), [`RefStructDefaults.Boxed`](../../../../Source/Mist/ProgramAnalysis/RefStructDefaults.cs#L35), [`Called`](../../../../Source/Mist/ProgramAnalysis/RefStructDefaults.cs#L80) | Check whether the body can be emitted on the chosen receiver. The first group checks receiver storage and direct boxing. The second checks receiver escape and follows answers of calls on the receiver through the conformance. |
| [`QualifiedCall.Name`](../../../../Source/Mist/Backends/CSharpTranspiler/Lowering/QualifiedCall.cs#L55), [`KeepsDefault`, `KeptDefaultName` and `InheritedDefaultName`](../../../../Source/Mist/Backends/CSharpTranspiler/Lowering/QualifiedCall.cs#L275), [`ThroughSelectedDefault`](../../../../Source/Mist/Backends/CSharpTranspiler/Lowering/QualifiedCall.cs#L535), [`StructRestatement` and `Restatement`](../../../../Source/Mist/Backends/CSharpTranspiler/Lowering/QualifiedCall.cs#L570) | Select the emitted target name. The kept-default lookup uses the original writer and substituted closing to select its copy. The other lookups handle inherited and explicitly selected defaults, and the chosen name can prevent an interface cast. |
| [`QualifiedCall.Plain`, `Answering` and `RestatedAnswer`](../../../../Source/Mist/Backends/CSharpTranspiler/Lowering/QualifiedCall.cs#L151), [`Within`](../../../../Source/Mist/Backends/CSharpTranspiler/Lowering/QualifiedCall.cs#L600), [`QualifiedAnswers.Call` and `At`](../../../../Source/Mist/ProgramAnalysis/QualifiedAnswers.cs#L137), [`Answer`](../../../../Source/Mist/ProgramAnalysis/QualifiedAnswers.cs#L257), [`ConformanceAnswers.Method`](../../../../Source/Mist/ProgramAnalysis/ConformanceAnswers.cs#L31) | Find the slot's qualified, mapped, plain or default answer for a closing. These queries also supply information for calls inside the restated default, such as `Taking` in the kept `Label`. |
| [`KeptDefaults.Rivalled`](../../../../Source/Mist/Backends/CSharpTranspiler/Lowering/KeptDefaults.cs#L31), [`AbsorbedOverloads.Rechosen` and `Rechooses`](../../../../Source/Mist/Backends/CSharpTranspiler/Lowering/AbsorbedOverloads.cs#L17), [`ErasedAnswers.TakeOver` and `Rechosen`](../../../../Source/Mist/Backends/CSharpTranspiler/Lowering/ErasedAnswers.cs#L19), [`OverloadNames.Enter`](../../../../Source/Mist/Backends/CSharpTranspiler/Emitter/OverloadNames.cs#L67), [`NameApartInherited`](../../../../Source/Mist/Backends/CSharpTranspiler/Emitter/OverloadNames.cs#L352) | Detect where C# would reselect a member after flattening, including erased signatures, so the emitter keeps a separate default or gives a concrete overload a distinct name. |
| [`RestatedCalls.Answer` and `Rivalled`](../../../../Source/Mist/Backends/CSharpTranspiler/Lowering/RestatedCalls.cs#L19), [`ReceiverDefaults.RunOn` and `RunOnCell`](../../../../Source/Mist/Backends/CSharpTranspiler/Lowering/ReceiverDefaults.cs#L25), [`ReceiverRivals.Any`](../../../../Source/Mist/Backends/CSharpTranspiler/Lowering/ReceiverRivals.cs#L48), [`SelfRunDefaults.Among` and `Runs`](../../../../Source/Mist/Backends/CSharpTranspiler/Lowering/SelfRunDefaults.cs#L25) | Resolve or check calls inside a copied default. These routines cover overload pinning and whether a default can run in place without changing what its body calls or where its receiver goes. |
| [`AbstractDispatch.Answer`](../../../../Source/Mist/Backends/CSharpTranspiler/Emitter/AbstractDispatch.cs#L175), [`DefaultMemberDuplication.ClosingCallName`](../../../../Source/Mist/Backends/CSharpTranspiler/Lowering/DefaultMemberDuplication.cs#L572), [`ConfinedDefaultRelays.Name`](../../../../Source/Mist/Backends/CSharpTranspiler/Emitter/ConfinedDefaultRelays.cs#L31) | Resolve dispatched defaults, closing-specific copies and visibility relays. Abstract dispatch consults `KeepsDefault` before choosing a concrete answer. |
| [`QualifiedCall.Callee` and `StorageAnswer`](../../../../Source/Mist/Backends/CSharpTranspiler/Lowering/QualifiedCall.cs#L236), [`StoredDefaults.Called` and `IsKeptForWriter`](../../../../Source/Mist/Backends/CSharpTranspiler/Lowering/StoredDefaults.cs#L46), [`CellDefaults.Called` and `RunsDefault`](../../../../Source/Mist/Backends/CSharpTranspiler/Lowering/CellDefaults.cs#L60) | Resolve the storage-aware callees where a body needs the receiver's location. `StoredDefaults` also checks `CalledFrom` against the original writer. |

The guards and the existing selection routines remain in place because the shared path emits an illegal argument for this body. The shipped compiler and its test expectations are unchanged.

## Alternatives and their limits

- **Box a copy of the ordinary base.** The emitted conversion from Leaf to Root copies the base value. Passing `(Root)this` in the scratch C# printed `101` on both in L22/b because `Taking` ignores the argument. In a second scratch C# control, `Taking` tested whether `who.GetType() == typeof(Root)`. The ordinary-struct route printed `100` on Root and `101` on Leaf. The ref-struct route with the base copy printed `100` on both. Forwarding the whole call to a Root copy would also move receiver writes off Leaf.
- **Use a constrained call or specialize the receiving body.** A C# generic method constrained by `IHold, allows ref struct` can call members on a ref struct without boxing, but its type parameter still cannot be passed to an `IHold` parameter. Specializing `Taking` or proving its argument unused would require a different lowering of the call and callee. It could cover this small closed example. A body can otherwise observe, store or pass on the interface value, so preserving its general behavior would require a different representation or a language rule. [C# generic constraints](https://learn.microsoft.com/en-us/dotnet/csharp/programming-guide/generics/constraints-on-type-parameters)
- **Define a language rule for the unrepresentable case.** A rule could specify base projection or reject the inherited call. That would change observable behavior or the set of accepted programs. Both are outside this spike.

## Regression checks

- `dotnet build Mist.slnx` exited 0 with 0 warnings and 0 errors. `dotnet format Mist.slnx --verify-no-changes` exited 0 with empty output.
- The full suite through `tools/test-ledger/run.sh` passed all 39,301 tests across four assemblies. It ran with `LEDGER_NO_BUILD=1` after the solution build and `DOTNET_USE_POLLING_FILE_WATCHER=1`. The ledger is `TestResults/ledger/20261226-102309-1-35vGGH/`. Its failure report is empty.
- Both `AllFeaturesV2` runs exited 0 with empty stderr. All 3,863 stdout lines matched `samples/__baselines__/AllFeaturesV2.out` byte for byte. All 248 emitted C# files matched byte for byte across the two runs, with 0 lines added and 0 removed. The comparison covered generated C# and excluded build artifacts.
- Delivered source diff was +0/-0 lines and delivered test diff was +0/-0 lines, with 0 existing expectations changed. Existing kept-default tests include direct and transitive receiver escape cases and in-memory emission cases marked Tier 2. The [receiver escape theory](../../../../Test/Mist.Tests/Backend/KeptDefaultsTests.cs#L22) carries existing Tier 1 metadata, although its call to `DefaultMemberDuplication.For` walks bodies. The scratch programs are investigation evidence outside the test suite. A corrective body-walking decision would require Tier 2 coverage.
- The failed compiler bypass is sufficient to rule out emitting the ordinary body verbatim. The investigation checked one positive ref-struct control and one counterexample to substituting the base copy. It did not implement a generalized lowering or change either async case. The verified compiler still prints `-1` on derived Leaf in the original L22/b.
