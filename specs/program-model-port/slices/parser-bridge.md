# Slice: the compilation-unit parser adapter

The [requirements](../requirements.md) say what a slice owes, and the [design](../design.md) how one is built.

**Path.** It starts with the tokens the lexer gave and ends with the root the rest of the compiler reads. It covers
the keywords that are names after `using` and `namespace`, the call to the generated `CompilationUnit` rule with its
end and farthest positions, the decision that a file was not fully consumed, the token that finding is anchored at, and
the order in which the parser's findings are reported.

The lexer, the grammar, the code Storm generates and the pretty printer are outside it. So are the recovery and
validation passes, which the slice calls at their place in the order and does not restate.

## Mapping

Every row is implemented in Mist. "Borrowed" means the reference is stored, never copied or changed.

| C# form | Form | Mist contract | Ownership and lifetime | Identity and equality | Errors | Evaluation and allocation |
|---|---|---|---|---|---|---|
| `MistParser.ReclassifyKeywordsInQualifiedNames(tokens)` | static method, no `out` | `ImmutableArray<Token> QualifiedNameTokens.Prepare(ImmutableArray<Token> tokens)` | Pure. The input array is never changed | Without a keyword to change, the same array comes back. A changed token differs in its kind only: span, positions, channel and lexeme are kept, and hidden tokens stay in place | None. A kind the grammar does not declare ends the name | Eager. One copy of the array, only when a token changes |
| `(Root, End, Farthest)` of `Grammar.Read` | tuple | `class CompilationUnitParse`: `Stream`, `Root`, and its positions held privately; constructor `(path, contents, tokens)`, `Read()`, `Report(host)` | One per file, for one parse. It owns the stream and the parser's own entries; the root is the parser's | By reference. `Root` is the node the generated parser built | `Root` is absent before `Read`, and stays absent when `Read` did not return | One object and no delegate for the rule |
| The body of `MistParser.Parse` after the read | statements in order | `void Report(ICompilationUnitHost host)` | Borrows the host for the call | None | The order below | Eager |
| The diagnostic calls in that body | calls on C# types | `abstract ICompilationUnitHost`, below | The C# adapter implements it and lives for one parse | By reference | The host chooses descriptors and locations | One object |

There is no iterator and no record on the path, and no iteration is materialized. `ParseResult` is a record whose
members are C# types of the lexer and the diagnostics. It stays as the parser's public result.

### The order

`Report` calls the host in this order. A call that does not apply is skipped.

1. `ReportEntry(entry)` for each entry of the generated parser, in the order it was added.
2. `ScanTokens(stream, root)`, with or without a root.
3. With a root, when its end is before the last content token: `RecoverIncomplete(farthest)`, and
   `ReportIncomplete(token, described)` when that answers false. The end-of-file token is not content. The farthest
   position is held to the last token, and the token there is described as `end of file` or as its quoted lexeme.
4. With a root: `Validate(root)`, which assigns source origins and runs the syntax refusals.

## Beside the path

| C# code | Why it stays |
|---|---|
| `TypeArgumentRecovery` | Recovery. The slice decides when it is asked and with which position |
| `ValidateSyntax`, `ParserSyntaxRefusals`, the `stackalloc`, removed-keyword and abstract-default scans | Validation. They report through the C# diagnostic bag |
| `Grammar.Read`, `Grammar.ReadAt` | Trial parses of the recovery and validation passes |
| `StormEntryLocation`, `ParsedOrigin` | C# location and origin types |

## Cost

To be measured with the implementation.

## The bridge

| File | Role | Removed when |
|---|---|---|
| `Source/Mist/Parsing/QualifiedNameTokens.ProgramModelSeed.cs`, `Source/Mist/Parsing/CompilationUnitParse.ProgramModelSeed.cs` | Seed twins for the default build | The default build starts from a Mist compiler |
| `Source/Mist/Parsing/MistParser.CompilationUnitHost.cs` | Gives the slice the C# diagnostic bag, recovery and validation | Those are Mist's |
| `MistParser.Parse` | Keeps `IParser`, sets the stage and turns a `NotImplementedException` from `Read` into the stub finding. Mist has no exception handling, and `Report` still runs after the failure, as before | The lexer and diagnostic contracts are Mist's and the stub finding is retired or stays at a host boundary |
