# Storm lexer bridge

`Mist.Lexing.MistLexer.Lex` enters `Mist.Lexing.StormLexerBridge`. The parser also uses the point calculation
through `StormEntryLocation.Of`. There are no source out parameters, iterator methods, record definitions or
record copies to restate. Storm supplies value types and already materialized collections. The compiler's
location and frame records stay in Core with their existing equality and bounds checks.

| Mist signature | Ownership and equality | Failure and evaluation cost |
|---|---|---|
| `ImmutableArray<Token> Lex(string path, string contents, IStormLexerSink sink)` | Borrows both strings and the sink for one synchronous scan. Returns Storm's original immutable array, including hidden tokens and EOF. | One Storm source and bag per scan. Visit entries in order, including multiple errors. Storm exceptions propagate. |
| `void Report(string path, string contents, DiagnosticEntry entry, ImmutableArray<Token> tokens, IStormLexerSink sink)` | Borrows the stream. The entry and token are values. Compare paths ordinally, accepting a missing entry path. | First Error at the exact start line and column wins. At most one linear search per local entry, none for a foreign file. Otherwise use Offset. |
| `int? Offset(string path, string contents, string? entryPath, int line, int column)` | Pure value. The entry path defaults to the source path. | Nonpositive coordinates, missing lines, foreign files and positions beyond EOF give absence. Count only LF, then add the one-based column less one, even across a newline. EOF itself is valid. Linear prefix search, no line table. |
| `IStormLexerSink.Range(string message, Token token)` and `Fallback(string message, string path, int? offset)` | One sink borrows the original Core source and bag. A range carries the token span and spelling. A present offset denotes a point, absence denotes file only. | Synchronous admission as MIST0120 with the bag stage and typed text. Only a range adds a StormEntryFrame. The factory handles invalid ranges. |

No iteration is newly materialized (zero additional lists or token buffers). The existing Core TokenStream
still projects the default channel once. The sink adds one small object per scan. No model entities are created.

## Temporary boundaries

* Remove `Source/Mist/Lexing/StormLexerBridge.ProgramModelSeed.cs` when the default bootstrap can compile
  `Source/Mist.ProgramModel/Lexing/StormLexerBridge.mist`. Only the default build needs the twin.
* `Lexing/MistLexer.cs` sets the Core stage and wraps the returned tokens with the same source. Fold it into
  the Mist implementation when ILexer, SourceText, TokenStream and the bag are available there.
* `Lexing/StormLexerDiagnostics.cs` implements the sink and preserves the existing Report entry point.
  Remove the adapter and sink when Mist can construct and admit Core diagnostics directly.
* `Lexing/StormEntryLocation.cs` constructs Core locations on the original source for both consumers.
  Retire it when the location types and parser caller can use Mist directly.

## Proof

`StormLexerBridgeTests` checks offsets directly at Tier 1 and the reporting chain and selected assembly
at Tier 2. The mixed stream goes through `LexedText.Scan` and the real ILexer. The existing
`StormLexerDiagnosticTests` cover partial matches and factory bounds checks. The lexer and parser
mapping properties exercise the shared point adapter. `ProgramModelTargetTests` and the full suite
exercise the downstream consumers on both builds.
