# Object creation binding

The four named and contextual productions in Mist.storm enter ExpressionBinder.BindPrimary.
Primitive construction joins at Construct. ConstructorChains enters at BindConstructorCall
and attribute binding can ask ConstructorsOf directly. Both internal C# signatures stay fixed.
The decisions below implement target-typed-new 3–5, method-overloading 2, variadic pack
binding and runtime-dependent slot capture. See the [port design](../design.md).

| Source operation | Mist signature | State, lifetime and order | Failure and equality |
|---|---|---|---|
| BindObjectCreation, BindObjectCreationNoArgs, BindNamedCreation | IFailureValue Named(QualifiedIdentifierNode, TypeArgumentListNode?, ObjectCreationNestedNode?, IObjectCreationSite) | A fresh site borrows syntax, arguments (absent for initializer-only), initializer and contexts. One slot binder per named call. Resolve nested with values, or definition then arguments and pack, then expand alias or record the enclosing closing before constructing. Plain names require a single type. | Stop at failed generic definition, abstract or refused refinement. Check shape only on a built creation. Keep the same type, capture and syntax objects. |
| BindTargetTypedNew, RefuseTarget | IFailureValue Contextual(IObjectCreationSite) | Failed target or rejected newtype retains an attempt even without a type. Missing or error target gets its own diagnostic without binding arguments. Parameters require evidence after construction. Other targets require a concrete definition before refinement. | A refusal keeps a built child only when attempted. Prior argument failure owns its diagnostic. |
| Definition, ConstructionTarget, ConstructorsOf | IMistType Definition(IMistType), IMistType Target(IMistType, bool), bool Instance(IConstructor) | Unwrap one closing, follow only an accepted newtype source. Fresh ordered list of instance references. Apply accessibility only for expression construction. | No concrete target gives an empty list. No member copies or structural comparison. |
| BindConstructorCall, SelectConstructor | void Call(IMistType, IObjectCreationSite) | Constrained helper first. Otherwise use supplied candidates or collect defaults, bind once, then refined scalar, nonconcrete, runtime or declared trials. Preserve retry arguments and inferred form. | Retain failed declared choice before settlement. Only successful calls settle. The site returns the original choice and BoundArguments value with replaced arguments. |
| ImplicitConstruction, LacksParameterlessConstructor | void Implicit(IConcreteType, IMistType, IObjectCreationSite), bool LacksParameterless(IConcreteType, string) | Check wrapped intrinsic conversion only for one argument. Compare the exact generic ValueTask qualified name by value. | Retain arity failure using an empty set or one synthetic public parameterless candidate. |
| BindConstruction | IFailureValue Construct(IMistType, IObjectCreationSite) | Try regex only without initializer and with one value. Substitute parameter types, hide constrained constructor, convert and mark ownership before binding initializer, then substitute context types. | Publish a finished expression or wrap it with the original deferred failure. No mutable site escapes. |

No source out parameters or iterators occur here. FindAll remains eager and Any short-circuits.
The sole record copy is ArgumentBinder.BoundArguments, owned outside this slice. The adapter's
WithArguments operation keeps Written, WrittenRef and EmptySpreads by reference. Tuple
deconstruction stays at service boundaries. No new equality keys or caches.

## Cost

A Release harness invokes BindingFragments.Bind on the same parsed new Int32() primary
and prebuilt fixture 10,000 times per batch on macOS arm64, .NET 10 Debug assemblies.
GC.GetAllocatedBytesForCurrentThread includes dispatch and reflection. The third batch
before the port measured 2,184 bytes per call. The default twin measured 2,168 bytes
per call. The site adds one short-lived object and shares state across callbacks.
These figures describe that path only.
No argument or candidate sequence is materialized for the bridge.

## Removal

* ObjectCreationBinding.ProgramModelSeed.cs goes when the default compiler starts from Mist.
* ObjectCreationSite.cs goes when the resolver, concrete expressions and overload services
  are callable directly from Mist. Its fields are scratch for one invocation.
* ExpressionBinder.cs loses its forwarding methods and tuple/list adaptations when primary
  dispatch, chains and attribute consumers use Mist contracts directly.
