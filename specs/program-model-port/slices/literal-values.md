# Integer and character literal values

The path starts with a token's spelling in construction. Expression, operator, pattern, enum,
type argument and array or pack binders keep their syntax, source anchors and diagnostics.
The helpers borrow the string only during the call. Results are eager scalar values compared
by value. No model entity crosses the boundary and no lookup or interning changes.

| C# form | Mist signature | Result and failure | Evaluation and storage |
|---|---|---|---|
| Nullable tuple from Parse | `IntegerSpelling? Parse(string lexeme)` | Explicit readonly struct with ulong magnitude and unsigned and wide flags, absent on invalid digits or overflow | One scan for suffix letters, substring and separator removal as needed, invariant parse, no retained text |
| CLR TryParse with out magnitude | `ulong.Parse(text, style, CultureInfo.InvariantCulture)` returning `ulong?` | Absence propagates, including empty digits | CLR interop, no exception on overflow |
| Read tuple | `object? Read(string lexeme)` | First fitting int, uint, long or ulong allowed by suffix, absent on parse failure | One parse and one box on success |
| ReadNegated tuple | `object? ReadNegated(string lexeme)` | Only signed minima, with L allowed only for long and U excluded | One parse and one box on success |
| NegatedType | `bool NegatesToLong(string lexeme)` | True only for unsuffixed uint above int.MaxValue, false on failure | One parse |
| Length | `int? Length(string lexeme)` | Any suffix, absent above int.MaxValue or on failure | One parse without boxing the constant |
| Decode | `char? Decode(string lexeme)` | Raw code unit or one of seven escapes, otherwise absent | Fixed indexing, no allocation on success |

No source out parameters, iterator, record copies or materialized iterations occur here.
The internal WellKnownType record stays in Mist.Core. IntegerLiterals.cs projects the box
to the existing singleton and pairs it with the same object, or returns absence. Remove this
adapter when the model's well-known types and consumers move to Mist. CharacterLiterals.cs turns absence into the original
FormatException with its spelling because Mist has no throw statement. Remove it when
Mist callers consume the optional directly or can express this exception. Remove IntegerLiteralValues.ProgramModelSeed.cs and
CharacterLiteralValues.ProgramModelSeed.cs when the default compiler bootstraps these Mist sources.

IntegerLiteralReadingTests and CharacterLiteralValueTests exercise the decisions at Tier 1.
NumericLiteralBindingTests and CharacterLiteralBindingTests exercise the consumers at Tier 2,
including MIST0377 and dependent type identity. Check both helper assemblies against the
selected target on both builds.
