# Slice: diagnostic templates

**Path.** It starts at the template text of a descriptor and ends at the message, or at the reason there is none. It
covers parsing, listing the slots, choosing a conditional body, finding the argument of a slot and substitution. The
factory, the registry validator and the renderer are its callers. Work item: MIST-4878, under MIST-1061.

The Mist sources are in `Source/Mist.ProgramModel/Common/Diagnostics`. Each has a seed twin of the same name in
`Source/Mist/Common/Diagnostics`, ending in `.ProgramModelSeed.cs`. Types keep the namespace `Mist.Common.Diagnostics`.

## Mapping

"Borrowed" means the helper keeps the reference it was given and never changes it.

| C# helper | Form | Mist contract | Ownership and lifetime | Identity and equality | Errors | Evaluation and allocation |
|---|---|---|---|---|---|---|
| `TryParse(template, out segments, out error)` | two `out` | `TemplateParse TemplateParser.Parse(string template)` with `ImmutableArray<TemplateSegment>? Segments` and `string? Error` | Caller owns the result. The renderer keeps one per descriptor | By reference | Exactly one of the two is present. An empty template has no segments and no error | Eager. One result object and one parser more than before |
| `ParseSegments(template, ref position, insideConditional, out error)` | `ref` and `out` | Private `ReadSegments` and `ReadSlot` on `TemplateParser`, which holds the position and the error | The parser lives for one parse | Not compared | The first fault stops the parse | Recursion is one level deep, since a nested conditional is refused |
| `Segment` | abstract record | `class TemplateSegment` with a protected constructor | Immutable | By reference | None | One object |
| `Literal` | record | `class TemplateLiteral`: `Text` | Immutable | By reference | None | One object, with adjacent text and escapes joined |
| `Placeholder` | record | `class TemplatePlaceholder`: `Name` | Immutable | By reference | None | One object |
| `Conditional` | record | `class TemplateConditional`: `Name`, `Body` | Owns its body | By reference | None | One object |
| `Placeholders(segments)` | iterator | `IReadOnlyList<string> TemplateSlots.Placeholders(segments)` | Caller owns the list | Strings, in written order with repeats. A conditional comes before its body | None | Eager. Bounded by the slots of one template |
| `ConditionalNames(segments)` | LINQ sequence | `IReadOnlyList<string> TemplateSlots.Conditionals(segments)` | Caller owns the list | Strings, in written order | None | Eager, with the same bound |
| `IsPositional(segments)` | function | `bool TemplateSlots.ArePositional(segments)` | Pure | Value | False without placeholders | One list |
| `IsName(name)` with `int.TryParse(out)` | function | `bool TemplateName.IsValid(name)`, `bool IsIndex(name)`, `int? IndexOf(name)` | Pure | Value | Absent for an empty name, another character or a value over `int` | No allocation. Reads the digits itself |
| `Append(text, segments, descriptor, arguments)` | function | `string? TemplateExpansion.Expand(segments, ITemplateArguments arguments)` | Borrows both for one call | Value | Absent when a slot it reaches has no argument, so no partial message escapes | One string builder, as before |
| `Argument(name, descriptor, arguments)` | function | Private `ArgumentOf` and `SlotOf` on `TemplateExpansion` | Borrowed | Index of the first slot with the name | Absent for an unknown name, a missing argument or a null one | No allocation |

No consumer compared two segments or two parses, so losing value equality changes nothing.

Kept as before:

- Every error text, and the offset of the opening or stray brace it names.
- `}}` is an escape inside a conditional too, so `{a? x}}` is an unclosed conditional.
- An index may have leading zeros. One over `int` is refused when the template is parsed, because the factory and its
  tests read an index with `int.Parse`.
- Only ASCII letters, digits and `_` make a name.
- An absent optional value drops the conditional body without reading its slots. An empty one keeps it.
- A value or descriptor that throws while it is read still gives the fallback, since the renderer catches around the
  whole expansion.

The old `TryParse` also had an `unexpected '}'` error. Its loop ended only at the end of the text outside a
conditional, so no input reached it. It is not carried over.

## The bridge

| File | Role | Removed when |
|---|---|---|
| `TemplateSegment`, `TemplateParser`, `TemplateName`, `TemplateSlots` and `TemplateExpansion`, each `.ProgramModelSeed.cs` | Seed twins for the default build | The default build starts from a Mist compiler (MIST-1061 and the bootstrap) |
| `TemplateSyntax.cs` | Gives C# tests the `out` signature they use. It decides nothing. The [occurrence](diagnostic-occurrences.md) and [registry](diagnostic-registry.md) rules call the parser directly | The tests call `TemplateParser` |
| `DescriptorArguments.cs` | `ITemplateArguments` over a descriptor and its values, which are C# records | `MistDiagnostic` and `SlotValue` are Mist's |
| `DiagnosticRenderer.cs` | The parse cache, the fallback, and the typed text of each slot value | The same |

## Cost

Best of five rounds of 1,000,000 calls after warm-up, in a Release harness over the Debug compiler assemblies, on an
Apple arm64 machine with .NET 10. The machine was shared, so read small time differences as noise. The template has
three literals, one placeholder and one conditional with two placeholders in its body.

| Operation | Before | Seed twin | Mist |
|---|---|---|---|
| Parse, once per descriptor for rendering | 1,018 ns, 1,432 B | 850 ns, 1,512 B | 924 ns, 1,800 B |
| All placeholders | 175 ns, 224 B | 69 ns, 88 B | 63 ns, 88 B |
| The first placeholder only | 38 ns, 112 B | 67 ns, 88 B | 61 ns, 88 B |
| Conditional names | 40 ns, 104 B | 66 ns, 216 B | 30 ns, 88 B |
| Is the template positional | 184 ns, 312 B | 73 ns, 88 B | 73 ns, 128 B |
| Render from the cache | 313 ns, 800 B | 458 ns, 832 B | 386 ns, 832 B |

The list is dearer only for a caller that stops at the first name, and production callers read all of them. A render
adds the adapter object and calls through its interface.

## Proof

| Claim | Where |
|---|---|
| Segments, exact errors and offsets, slot order, empty against absent, null and repeated slots | `DiagnosticTemplateContractTests`, Tier 1 |
| The Mist path ran | `TheSelectedTargetHoldsTheTemplateDecisions` in the same file compares the assembly of the helpers and of parsed segments with the one the build selected, and finds no twin beside it |
| Callers are unchanged | `TemplateSyntaxTests`, `RenderingTests`, `RegistryValidationTests` and `TextFreezeTests`, unedited, on both builds |
