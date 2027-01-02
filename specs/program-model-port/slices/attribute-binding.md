# Slice: Attribute lookup and argument targeting

The [requirements](../requirements.md) and the [design](../design.md) govern this slice. Its task is MIST-4936.
Requirements 3 and 4 of [attributes](../../attributes-and-test-command/requirements.md) and Requirement 11 of
[flags enums](../../flags-enums/requirements.md) are the behavior it keeps.

**Path.** It starts at the attribute lists of a declaration. It covers which spelling names the attribute, when that is
settled, what closes the name, which arguments wait for a target, what target each gets, and which constructors are
ranked. Overload ranking, flags literals, value packs, conversions, reflection and emission are not in it.

## Mapping

There is no `out` parameter on the path. "Borrowed" means the helper stores the reference it was given, never copies or
changes it, and keeps it no longer than the question or, for a pending attribute, the batch.

| C# helper | Form | Mist contract | Ownership and lifetime | Identity and equality | Failures | Evaluation and allocation |
|---|---|---|---|---|---|---|
| `FindAttributeDefinition`, `WithArity`, `ProbeWithoutReporting` | pattern | `IMistType? AttributeLookup.Find(AttributeNode node, bool allowFallback, IAttributeNames names, ITypeReading reading)` | Borrowed for one question | The model's own types | Absent before the final pass when neither spelling is an attribute, and always for a written value with no suffixed attribute | Both spellings are always asked, the written one first, at the written arity. A probe reports nothing |
| `ScopeResolver.IsDependentValue` | pattern | `bool AttributeLookup.IsDependentValue(TypeResult? found, ITypeReading reading)` | Pure | None | False for a pack or no answer | The parameter a name closes, then the type itself. `ScopeResolver` keeps its method and asks this one |
| `DerivesFromAttribute` | loop | `bool AttributeLookup.DerivesFromAttribute(IMistType? subject)` | Owns its set for one walk | Types by reference, the root by its qualified name | A cycle or another kind of type is no attribute | Alias target, definition, then base. Stops at the first repeat |
| `ResolveAttributeType` and the open type refusal | branches | `IMistType AttributeLookup.Resolve(AttributeNode node, IMistType? verified, IAttributeTypes types, ITypeReading reading)` | Borrowed | The definition itself without type arguments | The ordinary resolver reports a missing written name. An open type becomes the failed type | A verified definition is not looked up again. The naming is recorded before an alias expands or a type closes, and the refusal comes last |
| `Defer` | closure over a list | `AttributeBatch AttributeDeferral.Open()`, `void Close(AttributeBatch batch)`, `void AttributeBatch.Resolve()` | The batch owns its list and borrows the enclosing batch | By reference | The C# caller closes in a `finally`, so a failed pass restores the enclosing batch | Written order within a batch. Nothing binds before `Resolve` |
| `Build`, `AllAttributes` | iterator | `void AttributeDeferral.Take(ImmutableArray<AttributeListNode> lists, IAttributeTarget target, ITypeReading reading)` | One target per declaration, kept by its pending attributes | None | None | Eager, in written order. No list |
| `PendingAttribute` | record | `class PendingAttribute` | Owned by its batch | By reference. Nothing compares two | None | One object for a deferred attribute, none otherwise |
| `AllArguments`, `BindNamed`, `Literal`, `BindValue` and settling | iterator, patterns | `void AttributeArgumentBinding.Bind(AttributeArgumentListNode list, IAttributeValues values, AttributeTargeting targeting)` | The adapter owns both result lists | The bound nodes themselves | An expression of another kind is an error value | In written order, a named literal against its target at once. Positional literals wait until every other argument is bound |
| `UnboundContextualExpression` in the argument list | node | `readonly struct AttributeArgument`: `Literal` or `Value` | Borrowed | None | None | No object |
| `Named` | pattern | `IEnumType? AttributeTargeting.Named(string name)` | Borrowed | The member's own enum | Absent for no member or another type | The declared type is closed through the member before the question |
| `Positional`, `Signatures`, `Forms`, `Takes`, `FitsAsArray`, `FitsAsFlags`, `Shared` | iterators, predicates | `IReadOnlyList<IEnumType?> AttributeTargeting.Positional(IReadOnlyList<AttributeArgument> arguments)` | The caller owns the list | One enum by reference | Absent where an array is taken or the slots disagree | No signature is read without a literal. Whole form, then expanded. Every slot is asked before the answer, since asking interns an array |
| `Reaches`, `NeedsCast`, `IsZero` | predicates | `bool AttributeTargeting.Reaches(IFailureValue argument, IMistType slot)` | Pure | None | An enum reaches a number only by a cast, so not here | Conversion, then constant, then zero. A literal answers for zero itself and is never folded |
| `Select`, `Accessible` | nullable struct | `void AttributeTargeting.Select(IReadOnlyList<IFailureValue> arguments, IAttributeRanking ranking)` | Borrowed | The constructors themselves | A failed type or argument, or no constructor and no argument, ranks nothing. A refusal names every reachable constructor | By count, in declared order. The ranking keeps the form |

The contracts ask C# services the slice cannot name.

| Type | Asks |
|---|---|
| `abstract IAttributeNames` | What a name finds, without a report |
| `abstract IAttributeTypes` | The resolver's own steps for one written attribute: an unresolved name, a naming, an alias, a closing, the open type refusal |
| `abstract IAttributeTarget` | The declaration an attribute is added to |
| `abstract IAttributeValues` | The bound value of an argument, and where it goes |
| `abstract IAttributeFacts`, `abstract IAttributeSignature` | Constructors, access, expanded parameters, flags targets, trials, conversions and constants |
| `abstract IAttributeRanking` | The ranking of the constructors left, and its report |

## The bridge

| File | Role | Removed when |
|---|---|---|
| `Construction/Members/AttributeLookup.ProgramModelSeed.cs`, `AttributeDeferral.ProgramModelSeed.cs`, `AttributeTargeting.ProgramModelSeed.cs`, `AttributeArgumentBinding.ProgramModelSeed.cs` | Seed twins for the default build | The default build starts from a Mist compiler |
| `Construction/Members/AttributeBuilder.cs` | Keeps the interface of the declaration builders, the `finally`, and the scope and resolver steps | Scopes, the resolver and `DeclaredAttribute` are Mist's |
| `Construction/Members/AttributeArguments.cs` | Reads parameters, access, conversions, constants and trials, and calls the ranking | Those rules and the bound expressions are Mist's |
| `Construction/Members/AttributeValues.cs` | Binds an argument in a context of its own | The expression binder is Mist's |

## Cost

Measured on an Apple arm64 machine with .NET 10, over the Debug compiler assemblies: 2,000 applications after 1,000 to
warm up, through `AttributeBuilder`. The machine was shared, so the times are rough.

| Application | Before | Seed twin | This contract, in Mist |
|---|---|---|---|
| `[Marker]` | 3,912 B, 2.8 us | 3,920 B, 2.8 us | 3,952 B, 6.2 us |
| `[Marker]`, deferred | 4,152 B, 2.3 us | 4,152 B, 3.3 us | 4,184 B, 8.0 us |
| A number and a string | 8,305 B, 7.2 us | 8,473 B, 6.8 us | 8,545 B, 18.0 us |
| A flags literal of two members | 59,811 B, 72.9 us | 57,587 B, 69.2 us | 58,123 B, 75.1 us |

A trial binding makes one deferral with its builder, as large as the field it replaces and an object header.

## Proof

| Claim | Where |
|---|---|
| Spelling, arity and fallback; the steps of a closing; what reaches a slot; when constructors are ranked; array priority | `AttributeDecisionTests`, Tier 1 |
| Nested batches keep their order and the enclosing one resumes | `AttributeDeferralTests`, Tier 2 |
| The Mist path ran | `AttributeDecisionTests` compares the assembly of each type with the one the build selected |
| A failed pass restores binding at once | `AttributeClassResolutionTests`, Tier 2 |
| Real names, values, aliases, params forms, constants and access answer as before | `AttributeClassResolutionTests`, `AttributeBindingTests`, `AttributeFlagsBindingTests`, `OperatorAttributeTests`, Tier 2, unchanged |
| Everything else is unchanged | The full suite on both builds |
