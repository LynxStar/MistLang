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
| The pattern in `TypeNameValues.AsValue` | `static bool TypeLiteralReading.IsTypeValue(IMistType? named, ITypeReading reading)` | `void` is an expression that names no type. A pack, a dependent parameter and a lifted value or pack keep their reference. The expression itself returns unchanged | Pure. In Mist, the comparison of a type parameter's pack kind boxes, because that enum is a contract's. Any other type allocates nothing |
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

## Cost

Apple arm64, .NET 10, Debug compiler assemblies, one process for each build. Best of eight batches of 50,000 calls of the
entry points after 20,000 warm-up calls. Allocation is that of the calling thread and did not vary between runs. Other
builds ran on the machine, and repeated runs of one build differed by up to 80%, so the times only show the order of
magnitude.

| Call | C# before | This contract, in Mist | Seed build |
|---|---:|---:|---:|
| `void`, no target | 297 ns, 304 B | 595 ns, 336 B | 340 ns, 336 B |
| `void` for `Result<void, string>` | 285 ns, 256 B | 279 ns, 248 B | 314 ns, 248 B |
| `void` for `int?` | 283 ns, 256 B | 274 ns, 288 B | 305 ns, 288 B |
| A finished postfix that names a type | 85 ns, 128 B | 127 ns, 160 B | 137 ns, 160 B |
| A finished postfix that is another value | 7 ns, 0 B | 9 ns, 0 B | 8 ns, 0 B |
| `int.Zero`, a static answer | 756 ns, 944 B | 612 ns, 992 B | 1,029 ns, 992 B |
| `int.Name`, a reflected answer | 1,173 ns, 2,056 B | 1,280 ns, 2,104 B | 1,747 ns, 2,104 B |
| A member of any other receiver | 22 ns, 0 B | 17 ns, 0 B | 18 ns, 0 B |

The steps object is the added allocation: 32 B for a reading and 48 B for a keyword member. The two common calls, a
postfix that is no type name and a receiver that is no type value, make none.

## Proof

| Claim | Where |
|---|---|
| Each target's reading, the written or target type it has, the order, the early stop, the attribute refusal, and which names are values already | `TypeLiteralReadingTests`, Tier 1, on recorded effects |
| The three lookups in order, ambiguity as an answer, the receiver of each, the report and the spellings that are not looked up | `KeywordMembersTests`, Tier 1 |
| The selected assembly decides, and the compiler holds no twin beside it | Both, Tier 1 |
| The readings through the real resolver, with their diagnostics | `VoidLiteralReadingBindingTests` and `TypeNameValueBindingTests`, Tier 2 |
| An open attribute type is refused | `AttributeBindingTests` |
| Members through the real lookup, with extension properties, one report for a miss and one for an ambiguity | `KeywordTypeStaticLookupTests`, Tier 2. It also passes on the C# before the port |
