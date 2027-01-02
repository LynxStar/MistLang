# Identifier expression binding

The identifier Primary, the Postfix group probe and slot names enter through
`IdentifierBinder.BindIdentifier/BindGroup/BindName`. The decisions below follow
nested-scoping 7–9, class-inheritance 4 and variadic spread projections. The existing
lookup, substitution, projection search and postfix binder remain separate operations.

## Contract before translation

There are no source out parameters, iterator declarations or record copies in this
binder. The ordinary wide lookup and receiver lookup construct the existing readonly
`LookupRequest` record struct by value. Scope narrowing owns its copies.
Lookup answers (including member copies from lookup) remain borrowed by identity.
Neither first-match traversal becomes an eager collection.

| Mist entry on IdentifierExpressions | Order, failure and cost |
| --- | --- |
| `IFailureValue Bind(string name, IIdentifierSteps site)` | One lookup. Only a miss ending in an ASCII digit asks for a member receiver, constructs self, tests projection and then binds through this at the method's declared tier. Otherwise check the encloser before local, type, storage, group and namespace routing. Ambiguity reports its description once, a miss reports with projected withholding frames once. Both retain an error at the original node. Unrepresented answers stay silently unresolved. |
| `IFailureValue? Group(IIdentifierSteps site)` | One lookup. Only nonempty groups qualify. Reuse enclosing access or retain methods, paths, owner and caller conditions. A non-group gives absence without projection or a binder report. |
| `IFailureValue Enclosing(LookupResult found, IMistType owner, IIdentifierSteps site)` | Outside the answering type or inside a conversion, apply the field/property path or just the first method path to the encloser before postfix access. Only successful storage reads acquire a through reference to that exact access. |
| `IMistType? Reached(IMistType declared, IReadOnlyList<IConstructedType> path, IIdentifierClosing site)` | Close nonempty inheritance first. Stop at the first copied condition even if it has no enclosing parameter. Apply its substitution to the reached or declared type. Compare against the declaration by reference, retaining the previous reach on identity. |

Open attribute checks precede recording. Type naming precedes failed result/alias
checks and slot read or named closing. Storage uses the same member substitution
for refusal and closure recording before computing reach. Bare storage retains
the implicit owner and properties keep their paths. Local reads use body narrowing.

One call owns one short-lived site borrowing syntax, spelling, binding and builder
contexts. Its contracts expose C# entity facts, substitutions, recording, reporting
and expression factories. No site escapes into a result. Expressions retain the
model's entities and syntax, without structural equality or a syntax index.
Registries and diagnostics remain construction state.

## Bridges and measurement

Remove `IdentifierExpressions.ProgramModelSeed.cs` when the default compiler builds
the Mist slice directly. Remove the site in `IdentifierBinder.cs` and the
`IIdentifierSteps` and `IIdentifierClosing` interfaces when Mist can call the
scope, resolver, interner, diagnostics and expression constructors directly.

On arm64 .NET 10, a Release probe over Debug assemblies used the clone in
`EnclosingMemberBindingTests`, 2,000 warmups and 20,000 calls with the same
parsed node and context. Thread allocation before the port was 7,840 B for
BindName(seed), 13,000 B for BindName(Next) and 1,312 B for BindGroup(absent).
The seed measured 7,888 B, 13,048 B and 1,360 B respectively, a 48 B increase
per call for the four-reference site. These figures include lookup and postfix
binding, with no parsing or fixture construction inside the measured loop.

`IdentifierExpressionTests` checks projection eligibility and copied reach directly
at Tier 1, then the receiver, group probe, silent fallback and diagnostic evidence
at Tier 2. The enclosing and inherited member suites exercise the real postfix
and closing paths on both targets.
