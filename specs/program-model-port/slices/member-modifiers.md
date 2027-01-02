# Slice: member modifiers

**Path.** It starts where a builder has a declaration node with its parsed modifiers, and ends at the
`MemberModifiers` value and the refusals reported at that node. It covers reading the modifiers, the default
accessibility, what a member inherits from its type, and the placement and conflict rules. The
[requirements](../requirements.md) and the [design](../design.md) govern it.

## Mapping

Every row is implemented in Mist, in `Source/Mist.ProgramModel/Construction/Members/`. "Borrowed" means the helper
keeps the reference it was given, never changes it, and lives no longer than the call that made it.

| C# helper | Form | Mist contract | Ownership and lifetime | Identity and equality | Errors | Evaluation and allocation |
|---|---|---|---|---|---|---|
| The loop of `ModifierBuilder.Build`, `Wrote<T>`, `HasMultipleDisciplines`, `DeclaresIntrinsic` | record copies (`with`) in a loop, LINQ scans | `class WrittenModifiers(SyntaxNode node, ImmutableArray<ModifierNode> modifiers)` with one property per written flag and `Discipline` | Node is borrowed; the array is read once | By reference; never compared | None. An absent list reads as no modifiers | One pass and one object. It replaces up to eight scans |
| The rest of `Build`, `DefaultAccessibility`, `GetScopeDefault`, `ValidatePurity`, `Misplaced`, `AliasHint` | record struct result, reports as it goes | `ModifierJudgment WrittenModifiers.Declared(IMistType? declaringType)` | Caller owns the judgment; the type is borrowed for the call | By reference; never compared | `Findings`, in the order they were reported before | One object and one list |
| `ModifierBuilder.ForMember` after `Build` | record copies (`with`), reports as it goes | `ModifierJudgment WrittenModifiers.Inherited(IGenericDeclaration host)`; the host is an `IMemberType` or an `IExtensionBlock` | As above | As above | As above | One object and one list |
| `DeclarationModifierPlacement.Refusals` | lazy LINQ iterator | `IReadOnlyList<ModifierRefusal> DeclarationPlacement.Refusals(SyntaxNode declaration, ImmutableArray<ModifierNode> modifiers)` | Caller owns the list | Values, each once, in the order first written | The list is the errors; empty for an absent list | Eager. Two passes, and at most one entry per kind of refusal |
| A reported descriptor and its slots | call on `DiagnosticBag` | `enum ModifierRefusal`; `class ModifierFinding`: `Refusal`, `Written`, `Place`, `Hint` | Caller owns it | By reference; the enum by value | It is the error. The last three are empty except for `MisplacedPurity` | One object per finding, so none for a valid declaration |

There is no `out` helper on the path.

`MemberModifiers` keeps its form: a C# record struct compared by value, in the contracts assembly. Mist reads it but
does not build it, because an object initializer over an imported `init` property emits assignments C# refuses
(MIST-4898). So a judgment holds the five values a rule decides, `WrittenModifiers` holds the rest, and
`ModifierBuilder` copies both into the record without deciding anything.

A finding carries no anchor. Every rule on this path reports at the declaration node, which the caller already holds.

## Kept as they were

- Two or more access modifiers answer `Public`, and nothing on this path refuses them.
- The last discipline written is the one recorded, and two are refused once.
- A constructor defaults to public whatever declares it.
- A member is reported for its own declaration first, then for its placement, then for what its type gives it.

## Beside the path

| Helper | Why it stays |
|---|---|
| `AccessorBuilder`, `LambdaBinder` and the member builders' own `async` refusals | They read other syntax or judge after this path ends |
| `LocalFunctionBinder` and the type builders | They call `ModifierBuilder`, whose signatures are unchanged |
| The diagnostic catalog | The slice sits below `Mist.Core`, which holds the descriptors |

## Cost

Measured on an Apple arm64 machine with .NET 10, Debug assemblies, 1,000,000 calls of `ForMember` after warm-up. Each
figure covers both judgments and the placement list, the one iteration this slice makes eager.

| Member | C# before | Seed twin | Mist |
|---|---|---|---|
| `Int32 M()` | 68 ns, 32 B | 200 ns, 288 B | 192 ns, 288 B |
| `public static readonly Int32 M()` | 194 ns, 256 B | 229 ns, 288 B | 263 ns, 288 B |

It runs once per declaration, so 10,000 members cost about a millisecond more.

## The bridge

| File | Role | Removed when |
|---|---|---|
| `WrittenModifiers`, `DeclarationPlacement` and `ModifierFinding`, each `.ProgramModelSeed.cs` | Seed twins for the default build | The default build starts from a Mist compiler (MIST-1061 and the bootstrap) |
| `ModifierBuilder.cs` | Reports findings and copies a judgment into `MemberModifiers` | The diagnostic bag and the builders that call it are Mist's. The copy alone goes when Mist can initialize `init` properties |
| `DeclarationModifierPlacement.cs` | Gives each `ModifierRefusal` its descriptor | The catalog is Mist's |

## Proof

| Claim | Where |
|---|---|
| Default access, contradictory access, inheritance, places, order, anchors and absent lists | `WrittenModifiersTests`, Tier 1 |
| Placement and conflicts | `DeclarationModifierPlacementTests`, `DisciplineModifierConflictTests`, Tier 1; `ModifierPlacementBuildTests`, Tier 2 |
| Readonly and readonly ref members | `ReadonlyTypeMemberModifierTests`, `ReadonlyRefModifierTests`, Tier 1 |
| Purity through the declaration builders | `PurityModifierBindingTests`, Tier 2 |
| The Mist path ran | `WrittenModifiersTests` compares the assembly of each helper with the one the build selected, and checks that `Mist.Core` holds no twin beside it |
| Emitted behavior is unchanged | The full suite on both builds |
