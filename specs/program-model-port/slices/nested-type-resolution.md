# Nested type resolution

This path implements nested-scoping 7–9 and generics-type-arguments 7–10 and 13.
`ScopeResolver.NestedTypes.cs` connects ResolveNamed, IdentifierBinder, ExpressionBinder
and GenericTypeMemberBinder to `NestedQualification` in Construction/Resolution.
Associated slots and clone spelling remain the responsibility of the existing resolver.

## Contract before migration

There are no source out parameters, iterator methods or record declarations on this path.
The one LINQ projection is immediately spread into a collection. The one record copy is
the member request below. No path, definition, token or closing is copied for equality.
All operations are synchronous. The site borrows the resolver, scope and syntax anchor
for one call. Only the existing construction registries and interner retain results.

| Source and Mist signature (site argument implicit) | Order, identity, failure and cost |
|---|---|
| TryResolveDottedType → IMistType? Dotted(string stem, TypeArgumentListNode? args, int arity, bool qualifier, QualifiedIdentifierNode? written) | Check the whole spelling, then its arity family, then successively shorter prefixes by ordinal dots. Only a declared type commits the walk. Absence returns control to normal resolution. Allocate prefix strings only as probed. Record the selected prefix before expanding or enclosing it. |
| ResolveOuterGeneric and ResolveGenericQualifier → IMistType Outer(QualifiedIdentifierNode outer, TypeArgumentListNode args) | Try dotted first, then the definition service. Stop on error. Resolve arguments and bind packs before alias expansion or recording and interning the qualifier. |
| ResolveNestedGeneric → IMistType Nested(outer, args, name, optional arguments, optional ObjectCreationNestedNode continuation) and ResolveConstructedReceiver → IMistType Receiver(outer, args, IReadOnlyList<ConstructedTypeQualifierNode> parts) | Borrow syntax and list. Read each continuation or list element only when reached, in source order. An outer is a qualifier even with an empty list. Stop on error. |
| ResolveNestedSegment and ResolveNestedPath → IMistType Walk(receiver, qualified name, start, optional arguments, qualifier) and Step(receiver, spelling, optional arguments, qualifier, written name, index) | Index tokens directly instead of allocating the Select iterator and array. Only the last identifier takes arguments. A following identifier or part makes this a qualifier. Lookup failure reports UnresolvedType at the written token (anchor span if unavailable) and returns the error singleton. Record the declaration before forming the inherited substitution, then bind arguments, recover the actual enclosing construction and expand an alias or record the closing before applying or interning. Substitutions are local to a step. |
| LookupRequest.Member(...) with ResolveBase → TypeResult? Member(IMistType receiver, string name) | The site installs the resolver on a fresh request. Its value semantics stay inside lookup. Borrow the original result and base path only for a declared member. No candidate or wrong kind returns absence. |
| CloseNamed and IsNamedWithinItsOwner → IMistType Close(TypeResult found, string written) | Inherited constructions bypass the owner check. Clone and construction scopes disable lexical openness. Compare owners by reference. Pass the original spelling to the enclosing service before deciding to expand or construct. No enclosing instance leaves the name unchanged. |

The default twin `NestedQualification.ProgramModelSeed.cs` goes when the default
compiler bootstraps from Mist. The ordinary partial `ScopeResolver.NestedTypes.cs`
can go when the resolver, scopes, lookup requests, alias and diagnostic services and
substitutions are directly available in Mist. Neither branch requires a second model.

## Allocation probe

On Darwin arm64, .NET 10, Debug assemblies, reuse hand-built syntax and a resolver for
`Box<Item>.Inner`. After 1,000 warmups, divide the current thread's allocated byte
delta over 10,000 resolutions, checking reference identity each time. This includes
lookup, substitutions and growth of the recording lists. The original measured 5,428 B/call
and the seed twin 5,356 B/call. One site per call and one substitution view per
successful segment replace the projection and spread. The site also supplies the
CLR substring operation for the offsets selected by PreviousDot. Without a syntax
name, the suffix is read one segment at a time from the stem.

## Verification

NestedQualificationTests exercises split boundaries and owner identity at Tier 1,
then precedence, fallback, token spans, continuations and rebound scopes at Tier 2.
ConstructedGenericMemberAccessTests checks identity across written and inferred types.
ClosingSiteRecordingTests covers alias expansion and the qualifier marker. For either
build, the calls from the resolver to Dotted, Nested, Receiver and Close must all
resolve to the selected assembly, Mist.Core or MistProgramModel respectively.
