# Named type lookup

[Port contract](../requirements.md) and [assembly design](../design.md). The path begins at
`ScopeResolver.ResolveNamedType` after the caller chooses a lookup key, stem and optional
associated slot. It ends at the returned type and the effects on the current resolution frame,
naming registry and diagnostics. Dotted type construction, inheritance search, attribute name
selection and analysis remain separate consumers or suppliers.

## Mapping before implementation

There are no source out parameters, iterator methods or record copies on this path.
The caller's optional receiver/slot tuple stays with the site. LookupRequest is constructed
directly, and lookup results, their paths and syntax are borrowed by reference. Diagnostic
records (NameValue, TypeValue and SequenceValue) are constructed once as immutable values
by the effects adapter. No new structural keys or syntax indexes are needed.

| Mist entry | Inputs and lifetime | Decision, evaluation and cost |
| --- | --- | --- |
| `IMistType NamedTypeLookup.Resolve(string name, string stem, TypeArgumentListNode? arguments, QualifiedIdentifierNode? written, INamedTypeSite site, ITypeReading reading)` | One synchronous site per call holds the resolver, node, scope and optional slot. Types and results retain identity. | Exact lowercase object skips lookup. Otherwise request no members with the original diagnostic bag and base resolver. Reject dependent values before failed aliases. Mark failure before recording a type, return that same type. Only absence with a slot reports the receiver and slot. Other failures report once and return the error singleton. |
| `int FirstMissing(QualifiedIdentifierNode written, INamedTypeSite site)` | Borrow tokens, return zero for the head or a one-based tail index. | Only after unresolved lookup. Probe the head silently only for a qualified name, follow namespaces until the first break, never probe the last segment. Use its token span or the original node span without a written name. No token list. |
| `void Ambiguity(AmbiguousResult result, string key, string stem, TypeArgumentListNode? syntax, ITypeAmbiguitySite site)` | Borrow the original candidates. Snapshot storage lives only to freeze the diagnostic. | Replace OfType/ToArray with ordered passes over the stored list. Count types for positive depth, otherwise describe the whole answer. With two or more types a nested probe only fails the frame. Read the original generic text once, bind and pack separately per candidate in a discarded trial only with syntax, fall back to the first binding's display only without text. Snapshot each closed enclosing path in order. Join two with “ and ” and larger sets with comma-space. |
| `bool OpenAttribute.Slot(TypeResult found, IAttributeSite site, ITypeReading reading)`, `ITypeParameter? InType(IMistType subject, IAttributeSite site, ITypeReading reading)`, `ITypeParameter? Projection(LookupResult found, IAttributeSite site, ITypeReading reading)` | One call borrows the scope and optional projection substitution and interner. Return the original offending parameter or absence. | Reuse AttributeLookup dependent facts. Exclude lifted and error types and failed results before walking scope. Only substitute a projected property in attribute scope. Gate occurrence collection on scope, consume the existing reference set in order to the first dependent non-pack, without another collection. Report at the caller's node. |

## Bridge lifetime

* Remove `NamedTypeLookup.ProgramModelSeed.cs` and `OpenAttribute.ProgramModelSeed.cs` when bootstrap builds the default compiler with Mist.
* In `ScopeResolver.NameLookup.cs`, retire the site and effect adapters when scopes, resolution frames, typed diagnostics and source origins are available together in Mist. Retire the isolated binding and snapshot helpers with trial binding, substitution and the interner. Retire the attribute adapter when projected properties, substitutions and occurrence collection are accessible in Mist. The adapters hold no state on the finished model.

## Cost and proof

On macOS arm64 with .NET 10 Debug compiler assemblies, a Release harness compiled a direct
delegate for the three-argument resolver using one BindingFragments scope and node. After
10,000 warmups, the current thread's allocated bytes over 100,000 calls averaged 0 B for
`object` and 450.35 B for `Int32` on the original compiler (e64d3755c). With the seed
adapter they averaged 72 B and 522.35 B respectively. The 72 B site includes space for the
optional slot and snapshot builder reference. The Int32 measurement includes growth of the
naming registry. These successful lookups do not measure diagnostic or trial costs.

NamedTypeLookupTests checks the nested probe guard, per-candidate evaluation and open slot
exceptions at Tier 1. Tier 2 exercises failure and naming identity, general and inherited
diagnostics, missing slots and projected substitutions through ScopeResolver.
ScopeResolverNamedLookupFallbackTests covers exact token positions, original spelling,
closed identities and nested diagnostic admission.
