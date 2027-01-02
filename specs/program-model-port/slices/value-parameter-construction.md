# Value parameter construction

DelegateResolver, IndexerBuilder and the other callers keep ParameterBuilder.Resolve.
The entry returns a fresh empty list for absent syntax without publishing it. For a
present list the adapter borrows the scope, attributes builder and resolver for one
call. ValueParameters walks the first node then the tail, completes attributes on
each original declaration, validates the list and returns control for publication
of that same list to a member scope. Only construction can change its parameters.

## Contracts

There are no source out parameters, iterator methods or record copies on this
path. Surplus is already eager. TypeResolution remains the existing value result.
The contract record struct ParameterModifier crosses by value with structural
equality and no with-expression. Entities and syntax cross by reference, never as
structural keys. The sink and facts interfaces are synchronous and retain no state
in the helper after return.

| Mist signature on ValueParameters | Result, failure, order and cost |
|---|---|
| `void Populate(ParameterListNode list, IValueParameterSink sink, IParamsFacts facts)` | Borrow the nodes in place. One sink per present list, one pre-sized list and one parameter per slot. No second node list or conversion closure. |
| `string? PackName(ParameterNode node)` | Borrow the lexeme only for an unadorned single name under params. Absent for every other shape. No lookup or allocation. |
| `TypeResolution Resolve(ParameterNode node, IValueParameterSink sink)` | Explicit spread reports on the parameter and fails with the error singleton. Only a candidate name pays for lookup. A pack becomes the interned tuple of one new spread. Otherwise keep the resolver's type and failure bit. |
| `void Declare(ParameterNode node, IValueParameterSink sink)` | Resolve first. Slot borrow supplies borrowed and ref. Written ownership wins over projection. Qualified borrowed, frozen and readonly ref project through the existing mapping, preserving explicit flags. Bare owned stays bare. Direction follows the final flags. Only an explicit leading ref can precede ownership. |
| `string? WhyMalformed(IParameter parameter, IParamsFacts facts)` | Skip fixed slots. Tuple, named tuple and error bypass collection lookup. Format a type only for failed collection, before testing ref. Null means no diagnostic. |
| `IReadOnlyList<int> Surplus(IReadOnlyList<IParameter> parameters, IParamsFacts facts)` | Caller owns one ordered list of indices after the first flattened slot, bounded by arity. |
| `void Validate(IValueParameterSink sink, IParamsFacts facts)` | Remember the first flattened slot, report all malformed declarations, then report and demote each surplus in order. Only a surviving well-formed non-pack before the end gets a placement diagnostic. Reports use original parameter nodes. |

## Bridge removal

* Remove ValueParameters.ProgramModelSeed.cs when the default compiler bootstraps the Mist slice.
* Remove ParameterBuilder.cs and IValueParameterSink when the resolver, syntax and diagnostic access, modifier mapping, attribute builder and member writes are available directly in Mist.
* Remove ParamsModifiers.cs and IParamsFacts when Mist can read concrete parameter and error facts and call the pack, collection and type display services directly.

## Measurement

Release .NET 10 harness against Debug assemblies on macOS arm64, 100,000 calls
after 10,000 warm-ups, current-thread allocated bytes per call. Before the port,
Surplus on fixed plus three flattened slots costs 72 B, WhyMalformed on a
flattened error costs 0 B and Resolve on absent syntax costs 64 B.
The seed measures 72 B, 0 B and 32 B respectively. Resolving a prebuilt
single unqualified T in a member scope with that type parameter registered
costs 832 B before and 680 B with the seed, including resolution, parameter
creation and publication. These are per-list costs, excluding parsing and setup.

## Proof

ValueParameterConstructionTests covers pack spelling at Tier 1 and resolution,
projection, attributes, identity and ordered recovery at Tier 2. ParamsModifiersTests
checks direct validation and SlotBorrowParameterBindingTests checks written order.
The same ParameterBuilder invokes ValueParameters.Populate in both builds.
