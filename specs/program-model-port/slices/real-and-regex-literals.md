# Real numbers, strings and regex literals

The selected path is `LiteralBinder.BindFloatLiteral`, `RealValue`, `Numeric`,
`BindStringLiteral`, `AsRegexLiteral`, `BindRegexLiteral` and `Quoted`. Expression
and pattern dispatch, integer and character decoders, casts, construction, analysis
and emission retain their interfaces and responsibilities. The grammar's
`FLOAT_LITERAL`, `STRING_LITERAL` and `REGEX_LITERAL`, and regex requirements 3–6,
set the spellings and literal/runtime distinction.

## Mapping

| Source form | Mist signature | Ownership, lifetime and equality | Failure and evaluation |
| --- | --- | --- | --- |
| `RealValue` tuple | `RealLiteralValue Read(string lexeme)` with readonly `Value` and `Kind` | Borrow spelling during call; eager scalar result; boxed number has value equality; kind selects the existing well-known singleton in the adapter | Remove separators once, trim all terminal m/M/f/F/d/D, then select from the last untrimmed suffix; decimal precision and invariant `NumberStyles.Float`; absent value retains Decimal, Single or Double kind |
| CLR `TryParse(out value)` | Intrinsic optional `decimal.Parse`, `float.Parse`, `double.Parse` over CLR `TryParse` | Primitive interop only; no model entities | Parse failure becomes absence; Single and Double must also be finite; no exception for invalid numeric text |
| Shared `Numeric` decision | `IFailureValue Bind(SyntaxNode node, string lexeme, object? value, INumericLiteralSite site)` | Borrow node, spelling and site for call; result is the original model expression object | Failure reports original lexeme, selected type payload and source node without resolving a type; success alone resolves the type and constructs the constant; integer callers share this decision |
| String body slicing | `string Body(string lexeme)` | Result owns a substring, or retains the original string for fewer than two characters | Remove first and last characters without decoding escapes; preserve short spelling fallback |
| Target classification | `bool IsRegex(IMistType subject)` | Borrow type, compare fully qualified name by value | Only `Standard.Regex`, regardless of short name; no normalization or replacement of target identity |
| String binding | `IFailureValue BindString(SyntaxNode node, string lexeme, IMistType? target, ITextLiteralSite site)` | Site creates an immutable result retaining node and exact target object | Body first, then target check; lookup String only for ordinary string; no validation here |
| Bound-string shortcut | `string? RegexBody(object? literalValue, IMistType target)` | Adapter supplies only a bound literal's value; result borrows existing string | Only a string value of a bound literal and fully qualified regex target qualify; runtime expressions and interpolation stay on their existing paths |
| Raw regex binding | `IFailureValue BindRegex(SyntaxNode node, string lexeme, ITextLiteralSite site)` | Eager owned body and immutable expression; original node retained | Remove delimiters before quoting, then lookup Regex; malformed regex validation remains Stage 5 |
| Quoting | `string Quoted(string raw)` | Borrow input; own replacement strings | Backslash before quote, then CR, LF, NEL, Unicode line separator and paragraph separator, in that order; no regex interpretation |

There are no source out parameters, iterators, record copies, retained construction
state or lazy sequences on this path. CLR out parameters remain narrow interop.
The new readonly real result struct carries no entity and needs no copy method.
No helper changes model equality, interning or mutable construction ownership.
The real result stores `System.Object?`, the CLR box, rather than Mist's `object`
alias for `unknown`, which is not a storage type. Numeric binding accepts the
unknown only as a parameter and checks absence before forwarding it. Body slicing
spells out the range proof. The three Unicode separator strings are initialized
once through `System.Convert` primitive interop, because Mist string syntax has
no Unicode escape form; quoting has no per-call codepoint conversion allocation.

## Bridges and removal conditions

- `RealLiteralValues.ProgramModelSeed.cs`, `NumericLiteralReading.ProgramModelSeed.cs`
  and `TextLiteralReading.ProgramModelSeed.cs` are default-build twins, discovered
  by the existing wildcard. Remove them when the default compiler bootstraps Mist.
- `LiteralSites.cs` implements ordinary model construction, lookup and diagnostic
  facts against the C# entities. Remove it when those entities and consumers move
  to Mist. Its per-call sites borrow the builder and selected well-known type and
  escape nowhere. It makes no numeric or text classification decisions.
- The retained `LiteralBinder` entry points adapt the real kind to the existing
  well-known singleton and extract a bound literal's value for the shortcut. Remove
  those adaptations when their concrete C# model types move to Mist.

## Verification and cost

`RealLiteralReadingTests`, `NumericLiteralReadingTests` and
`TextLiteralReadingTests` cover accepted and refused real readings, selected types,
precision, spelling, classification and numeric dispatch with stub sites at Tier 1.
`RealAndTextLiteralBindingTests` checks model construction, pattern consumers,
diagnostics, source anchors, target identity and selected helper assemblies at
Tier 2. Existing culture, range, regex and literal consumer coverage runs on both
compiler variants. Separate checkouts and fresh external
Storm and ProgramModel outputs prevent cross-build contamination. Exact
verification results belong to the Session report.

Allocation measurements use .NET 10.0.13 on macOS arm64, a Release harness over
Debug compiler assemblies, 10,000 warm-up calls and 100,000 measured calls with
`GC.GetAllocatedBytesForCurrentThread`. The C# comparison repeats the selected active binder
operations from `6092f44c8` in the harness, never classic. Both selected compiler
builds use `41436670d`.

| Operation and input | C# before port (B/call) | Default twin (B/call) | Mist selected (B/call) |
| --- | ---: | ---: | ---: |
| `RealValue("1_000.25m")` | 224 | 224 | 152 |
| `Quoted`: raw `\d+"` followed by CR, LF, NEL, LS, PS | 408 | 408 | 408 |
| Successful `BindFloatLiteral("1_000.25m")` | 320 | 352 | 280 |
| `BindStringLiteral` for quoted `abc`, no target | 128 | 152 | 152 |

The figures include existing substring, boxing, type lookup and expression costs.
The numeric site adds 32 bytes and the text site 24 bytes per call; neither site
escapes its call. The real result struct adds no heap object. Unicode separator
strings initialize once and are excluded by warm-up. Read-only static properties
cache them while satisfying both the private-field rule and the formatter's
static-readonly naming rule. No iterator or lazy sequence is materialized.
