# Slice: diagnostic registry

**Path.** It starts at the entries `DiagnosticRegistry` discovers by reflection and the tombstones. It ends at the
descriptor a number names, and at the problems of the registry. Work item: MIST-4933, under MIST-1061. Requirements
1 to 4 and 17 of the [diagnostics spec](../../diagnostics/requirements.md) govern it.

The Mist sources are in `Source/Mist.ProgramModel/Common/Diagnostics`. Each has a seed twin of the same name in
`Source/Mist/Common/Diagnostics`, ending in `.ProgramModelSeed.cs`. Types keep the namespace `Mist.Common.Diagnostics`.

Discovery, the descriptor definitions, the catalog, rendering, policy and the checks of one occurrence are not in the
slice. Parsing is not either: the rules call `TemplateParser`, `TemplateSlots` and `TemplateName` of the
[template slice](diagnostic-templates.md), which `TemplateSyntax` wraps for C#.

## Mapping

"Borrowed" means the helper keeps the reference it was given and never changes it. There is no iterator and no record
copy on the path. The records `RegistryEntry`, `MistDiagnostic`, `Tombstone` and `Slot` stay C#, and no descriptor
crosses into Mist.

| C# helper | Form | Mist contract | Ownership and lifetime | Identity and equality | Errors | Evaluation and allocation |
|---|---|---|---|---|---|---|
| `RegistryValidator.Validate(entries, tombstones)` | function | `ImmutableArray<string> RegistryRules.Validate(IReadOnlyList<IRegistryDeclaration> declarations, IReadOnlyList<string> tombstones)` | Borrows both for one call. Caller owns the result | Numbers and slot names match ordinally | The problems, in the order below | Eager, as before. One adapter per entry and one list per distinct number |
| `NumberShape` regex | generated regex | `bool RegistryVocabulary.IsNumber(string? number)` | Pure | Value | False for an absent number | Reads the characters. No regex |
| `Enum.IsDefined` of a category or policy | reflection | `bool RegistryVocabulary.IsCategory(string category)`, `bool IsPolicy(string policy)` | Pure | The declared name of the enum value | False for a value without a name, which reads as its digits | No allocation |
| `ValidateTitle`, `ValidateTemplate` | functions that fill a builder | Private `CheckTitle`, `CheckTemplate` and `CheckSlots` on `RegistryRules`, which holds the builder | The rules object lives for one call | Not compared | Each adds its problems | Words are counted without splitting the title |
| The `byNumber` dictionary, filled by `TryAdd(..)` | construction | `RegistryNumbers(IReadOnlyList<string> numbers)` | The index owns it. Immutable once built | Ordinal. The first registration of a number wins | `ArgumentNullException` for an absent number | One dictionary, and one array of numbers for the call |
| `TryGet(number, out descriptor)` | `out` | `int? RegistryNumbers.PositionOf(string? number)` | Pure | The C# index returns its own descriptor object at the position | Absent for an unknown number. An absent number reads the empty one | No allocation |
| `Find(code)` | function | `int? RegistryNumbers.Find(string code)` | Pure | The same | Absent for an unknown code. `ArgumentNullException` for a null one | No allocation |
| `InCategory(category)` | LINQ sequence | `bool RegistryVocabulary.IsSameCategory(string category, string wanted)` | Pure | Value | None | Still lazy and in declaration order, since the C# index keeps the sequence. Reading the name of a category boxes it |

`IRegistryDeclaration` gives the facts of one entry: its field, number, texts, slots and related numbers, and the
declared names of its category, policy, severity and slot kinds. It decides nothing.

The order of the problems is fixed:

1. Duplicate groups, by the first appearance of the number, with the fields in declaration order.
2. Then, for each entry: number, title, description, category, policy, severity, template and related numbers.

Kept as before:

- An absent number is malformed and groups with the empty one, but a related number that is absent resolves only to a
  descriptor whose number is empty.
- Related numbers may name a later entry.
- A missing title, a missing template, a template that does not parse and a positional placeholder each end their own
  check. The other checks of the entry still run.
- A repeated placeholder is reported once. A repeated conditional is reported each time.
- A slot name declared twice still throws `ArgumentException`, after the positional check.

## The bridge

| File | Role | Removed when |
|---|---|---|
| `RegistryRules`, `RegistryNumbers` and `RegistryVocabulary`, each `.ProgramModelSeed.cs` | Seed twins for the default build | The default build starts from a Mist compiler (MIST-1061 and the bootstrap) |
| `RegistryDeclaration.cs` | `IRegistryDeclaration` over an entry | `MistDiagnostic` and `RegistryEntry` are Mist's |
| `RegistryValidator.cs` | Wraps the entries and reads the tombstone numbers | The same |
| `RegistryIndex.cs` | Turns a position into the descriptor and keeps the lazy sequences | The same, and discovery no longer needs C# reflection |

## Cost

Best of five rounds after warm-up, in a Release harness over the Debug compiler assemblies, on an Apple arm64 machine
with .NET 10 and the 640 entries of the registry. The machine was shared, so read small time differences as noise.

| Operation | Before | Seed twin | Mist |
|---|---|---|---|
| Build the index, once per process | 16 us, 48,136 B | 24 us, 64,832 B | 30 us, 64,832 B |
| Validate the registry | 1,070 us, 1,961,876 B | 1,174 us, 1,750,396 B | 1,236 us, 2,250,554 B |
| `Find` every number | 7 us, 0 B | 13 us, 0 B | 16 us, 0 B |
| `TryGet` every number | 7 us, 0 B | 21 us, 0 B | 20 us, 0 B |
| List one category | 7 us, 192 B | 12 us, 15,577 B | 9 us, 15,577 B |

Only tests validate the registry. A lookup costs at most 33 ns, and a command reads a few. No command lists a category.

## Proof

| Claim | Where |
|---|---|
| Exact problems and their order, duplicate groups, absent and empty numbers, word counts, every declared category and policy, repeated placeholders and conditionals, first registration, ordinal lookup, category order | `RegistryRulesContractTests`, Tier 1. All but the test of the selected target also pass on the C# rules this slice replaced |
| The Mist path ran | `TheSelectedTargetHoldsTheRegistryDecisions` in the same file compares the assembly of the helpers with the one the build selected, and finds no twin beside it |
| The registry is valid and the catalog page is unchanged | `RegistryValidationTests` and `DiagnosticCatalogTests`, unedited, on both builds |
