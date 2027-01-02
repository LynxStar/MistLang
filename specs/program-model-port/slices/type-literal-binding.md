# Type literal readings and keyword members

[Port contract](../requirements.md) and [build design](../design.md). The rules are requirements 1 to 4 of
[`specs/type-literals`](../../type-literals/requirements.md) and requirements 1 to 3 of
[`specs/void-value-literal`](../../void-value-literal/requirements.md). This file holds the mapping for MIST-4993.

**Path.** It starts at a type written where a value is expected, at a postfix expression that ends on a type name, or
at a member read on a type value. It ends with a bound expression or with the receiver and the lookup the member binder
continues from. Resolving the name, searching members and reporting stay with their own services.

## Mapping

The path has no source `out` parameter, iterator or record copy. Types, syntax nodes and expressions are borrowed and
compared by reference. No helper keeps one after the call, and there is no mutable state.

| C# helper | Mist contract | Identity and failure | Evaluation |
|---|---|---|---|
| `ExpressionBinder.BindTypeLiteral` | `static IFailureValue TypeLiteralReading.Bind(TypeLiteralExpressionPrimaryNode node, IMistType? target, ITypeLiteralSteps steps, ITypeReading reading)` | A type that fails to resolve is a failure at the node, and nothing else is asked. In a `Result` with a `void` or optional arm, `void` is the singleton of the written type. For a `void` target it is the singleton of the target, and for a target that contains `void` the absence of the target. Anything else is the type value | Resolve once, then the result, `void` and optional tests in that order. They run only for a written `void` with a target |
| `TypeNameValues.Literal` | `static IFailureValue TypeLiteralReading.Literal(SyntaxNode node, IMistType referenced, ITypeLiteralSteps steps)` | A type that depends on an open attribute value is a failure at the node | The refusal comes before the lookup of `Standard.Type` |
| The pattern in `TypeNameValues.AsValue` | `static bool TypeLiteralReading.IsTypeValue(IMistType? named, ITypeReading reading)` | `void` is an expression that names no type. A pack, a dependent parameter and a lifted value or pack keep their reference. The expression itself returns unchanged | Pure. No allocation |
| `KeywordTypeMemberLookup.Resolve` and its syntax pattern | `static KeywordMember? KeywordMembers.Resolve(SyntaxNode node, IFailureValue literal, IMistType represented, IKeywordMemberSteps steps)` | Absent unless the node is one primitive keyword with no rank, `?` or union. Only `NotFoundResult` is a miss, so an ambiguity ends the search. A static answer and the final miss have a new reference at the literal's node as receiver. A reflected answer keeps the literal | Static without a report, then instance on `Type` without a report, then static with the report. Each runs only after the one before it missed |
| The returned tuple | `readonly struct KeywordMember`: `Receiver`, `Answer` | By reference | By value |
| `MemberResolution.MemberLookup` | `readonly struct MemberAnswer`: `Found`, `Constructed`, `IsReported` | The lookup's own objects. Not compared | By value |

`PostfixBinder` reads a receiver before the postfix ends, so it never asks `IsTypeValue` about one. That keeps
`Widget` in `Widget.Count` a static receiver.

### What the contracts do not say

`TypeNameValues.Steps` implements `ITypeLiteralSteps` for one scope, and `KeywordTypeMemberLookup.Steps` implements
`IKeywordMemberSteps` for one member read. Each member reads one fact, calls one existing service or makes one
expression.

| Member | Calls |
|---|---|
| `Resolve`, `RefuseOpenAttribute` | `ScopeResolver.Resolve`, `RefuseOpenAttributeType` |
| `IsFailed` | The `ErrorType` test |
| `IsVoid`, `ContainsVoid` | `OptionalUnion` |
| `Failure`, `Singleton`, `Absence`, `TypeValue`, `Named` | The constructor of the expression. `TypeValue` looks up `Standard.Type` |
| `Static`, `Instance` | `MemberResolution.Resolve`, with extension properties allowed |

`ResultRecognition` and `ITypeReading` are those of the [result](result-binding.md) and
[spelling](type-spelling.md) slices.

## Bridge lifetime

Paths are under `Source/Mist/ProgramModel/Construction/Binding/Expressions`.

| File | Role | Removed when |
|---|---|---|
| `TypeLiteralReading.ProgramModelSeed.cs`, `KeywordMembers.ProgramModelSeed.cs` | Twins for the default build. The selected build excludes them | The default build starts from a Mist compiler |
| `TypeNameValues.cs` | The entry points callers use, and `ITypeLiteralSteps` | Expressions, scopes and the resolver are Mist's |
| `KeywordTypeMemberLookup.cs` | The entry point of `PostfixBinder`, and `IKeywordMemberSteps` | Expressions and member lookup are Mist's |
