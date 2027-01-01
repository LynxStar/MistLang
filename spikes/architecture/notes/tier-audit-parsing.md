# MIST-4711 · Parsing and lexing test tiers

The audit covers `Test/Mist.Tests/Parsing` and `Test/Mist.Tests/Lexing`. Native
xUnit `Tier` traits now classify 575 previously unclassified cases across
468 test methods in 100 files. The change adds 134 trait declarations. Each case
resolves to one tier. Existing declarations were preserved.

A lexer-only token decision runs the lexing module and its generated scanner
at Tier 2. A printer-only decision over a directly constructed AST runs the
printer at Tier 2. A case that invokes the lexer and parser together uses
Tier 4 infrastructure, including cases that then invoke the printer. Method
traits record the differences within mixed classes. The variadics fixture
named `VariadicsCompilerFixture` lexes and parses in memory.

## Cases per tier

Counts join ledger TRX results to class and method metadata. Each executed
theory row counts once. An FsCheck property counts as one runner case, and
its iterations are accounted for below.

| Tier | Parsing before | Parsing after | Lexing before | Lexing after | Total before | Total after |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Unclassified | 499 | 0 | 76 | 0 | 575 | 0 |
| 1 | 88 | 88 | 102 | 102 | 190 | 190 |
| 2 | 207 | 216 | 2 | 77 | 209 | 293 |
| 3 | 205 | 205 | 0 | 0 | 205 | 205 |
| 4 | 14 | 504 | 0 | 1 | 14 | 505 |
| 5 | 0 | 0 | 0 | 0 | 0 | 0 |
| 6 | 0 | 0 | 0 | 0 | 0 | 0 |
| **Total** | **1,013** | **1,013** | **180** | **180** | **1,193** | **1,193** |

## Candidates for focused coverage

These counts identify the cases within each class whose assertions center on a
single owner. In classes that also check a round trip, the count covers only
the single-owner cases.

Hand-built tokens can exercise a grammar production or parser recovery path.
Directly constructed nodes can exercise AST projection or printer spelling.
The parser performance tests can prepare the token inputs before measuring the
parser. The two standard-library cases use corpus files as parser inputs. A
small token fixture can cover the corresponding incomplete-parse diagnostic.

| Class | Cases | Focus |
| --- | ---: | --- |
| `AbstractDefaultMethodClassificationPropertyTests` | 1 | Parser decisions and syntax shape |
| `AbstractDefaultMethodParsingTests` | 41 | Abstract member grammar and default-body diagnostics |
| `AccessorPromiseSyntaxTests` | 1 | Parser decisions and syntax shape |
| `AnonymousTypeDisambiguationPropertyTests` | 2 | Parser decisions and syntax shape |
| `ArrayLiteralDisambiguationPropertyTests` | 2 | Parser decisions and syntax shape |
| `ArrayLiteralElementCountPropertyTests` | 1 | Parser decisions and syntax shape |
| `ArrayLiteralParserTests` | 14 | Parser decisions and syntax shape |
| `ArrayLiteralPatternDisambiguationPropertyTests` | 1 | Parser decisions and syntax shape |
| `ArrayLiteralPrettyPrinterTests` | 4 | Printing from a constructed AST |
| `ArrayLiteralTrailingCommaPropertyTests` | 1 | Trailing-comma grammar and AST equivalence |
| `AssociatedTypeDisambiguationPropertyTests` | 4 | Parser decisions and syntax shape |
| `AsyncAwaitRoundTripPropertyTests` | 1 | Printing from a constructed AST |
| `AsyncParsingTests` | 14 | Async grammar, precedence and printer spelling |
| `AttributeDeclarationPositionDisambiguationPropertyTests` | 1 | Parser decisions and syntax shape |
| `BinaryChainPrettyPrinterRoundTripTests` | 5 | Printing from a constructed AST |
| `CompletenessSilencePropertyTests` | 2 | Parser diagnostics and source positions |
| `CompoundRefinementSyntaxTests` | 1 | Parser decisions and syntax shape |
| `ConstraintClauseParsingTests` | 30 | Parser decisions and syntax shape |
| `DefaultBlockParsingPropertyTests` | 2 | Parser decisions and syntax shape |
| `DefaultConstraintRoundTripPropertyTests` | 1 | Printing from a constructed AST |
| `EnumKeywordTests` | 1 | Parser decisions and syntax shape |
| `EnumRoundTripPropertyTests` | 1 | Printing from a constructed AST |
| `FuncTypeRefPrettyPrinterTests` | 5 | Printing from a constructed AST |
| `FunctionTypeSuffixParseTests` | 36 | Parser decisions and syntax shape |
| `GeneratedAstFidelityTests` | 2 | Constructed AST projection |
| `LambdaExpressionParserTests` | 18 | Parser decisions and syntax shape |
| `LambdaPrecedencePropertyTests` | 4 | Parser decisions and syntax shape |
| `LambdaReachabilityPropertyTests` | 1 | Parser decisions and syntax shape |
| `MultiNamespaceParsingPropertyTests` | 8 | Parser decisions and syntax shape |
| `NewtypeMissingSemicolonPropertyTests` | 1 | Parser diagnostics and source positions |
| `NewtypeParserPropertyTests` | 1 | Parser decisions and syntax shape |
| `NullablePrefixParsingTests` | 9 | Parser decisions and syntax shape |
| `OperatorAndIntrinsicGrammarTests` | 22 | Parser decisions and syntax shape |
| `OptionalOperatorParsingPropertyTests` | 7 | Parser decisions and syntax shape |
| `OptionalSuffixPrintingTests` | 11 | Printing from a constructed AST |
| `OptionalTypeSuffixPropertyTests` | 15 | Parser decisions and syntax shape |
| `OwnershipRoundTripPropertyTests` | 1 | Printing from a constructed AST |
| `ParserCompletenessPropertyTests` | 1 | Parser diagnostics and source positions |
| `ParserOriginAssignmentPropertyTests` | 2 | Parser diagnostics and source positions |
| `ParserRuleTests` | 21 | Parser decisions and syntax shape |
| `PropertyPatternParsingTests` | 2 | Parser decisions and syntax shape |
| `PuritySyntaxTests` | 1 | Parser decisions and syntax shape |
| `ReadonlyLocalParsingTests` | 7 | Parser decisions and syntax shape |
| `SlotBorrowAndMovingPatternSyntaxTests` | 8 | Parser decisions and syntax shape |
| `StackallocMissingSizeRecoveryPropertyTests` | 1 | Parser diagnostics and source positions |
| `StackallocRoundTripPropertyTests` | 1 | Constructed AST projection |
| `StampableSyntaxTests` | 1 | Parser decisions and syntax shape |
| `StdlibParseCompletenessTests` | 2 | Parser diagnostics and source positions |
| `SubstructuralModifierRoundTripPropertyTests` | 11 | Printing from a constructed AST |
| `SwitchExpressionRoundTripPropertyTests` | 1 | Printing from a constructed AST |
| `SwitchGuardLambdaPrecedencePropertyTests` | 4 | Parser decisions and syntax shape |
| `TargetTypedNewDisambiguationPropertyTests` | 3 | Parser decisions and syntax shape |
| `TopLevelStatementParsingTests` | 5 | Parser decisions and syntax shape |
| `TopLevelStatementRoundTripTests` | 2 | Printing from a constructed AST |
| `TupleDisambiguationTests` | 7 | Parser decisions and syntax shape |
| `TuplePositionalPatternRoundTripPropertyTests` | 1 | Printing from a constructed AST |
| `TypeAliasParserPropertyTests` | 1 | Parser decisions and syntax shape |
| `TypeArgumentParsingPerformanceTest` | 2 | Parser timing with tokens prepared before measurement |
| `TypeLiteralParserPropertyTests` | 3 | Parser decisions and syntax shape |
| `TypeReferencePreservationPropertyTests` | 8 | Parser decisions and syntax shape |
| `UninitializedGenericLocalParseTests` | 14 | Parser decisions and syntax shape |
| `UnionParserPropertyTests` | 2 | Parser decisions and syntax shape |
| `UnionPrettyPrinterPropertyTests` | 3 | Printing from a constructed AST |
| `UnionTypeRefParsingTests` | 9 | Parser decisions and syntax shape |
| `UnknownTypeParserTests` | 9 | Parser decisions and syntax shape |
| `VarForeachParseTest` | 3 | Parser decisions and syntax shape |
| `VariadicsGrammarParsingTests` | 16 | Parser decisions and syntax shape |
| `VariadicsPrettyPrinterTests` | 10 | Printing from a constructed AST |
| `WithStatementParsingTests` | 14 | Parser decisions and syntax shape |
| `WithStatementPrettyPrinterTests` | 14 | Printing from a constructed AST |
| **Total** | **461** | |

## Existing declarations contradicted by the code

The counts include the cases with the cited existing trait. Mixed classes can
have further cases at another tier.

| Class | Declared tier | Cases | Infrastructure |
| --- | ---: | ---: | --- |
| `AbstractDefaultMethodParsingTests` | 3 | 28 | Runs both the lexer and parser. |
| `AccessorPromiseSyntaxTests` | 3 | 14 | Runs both the lexer and parser. |
| `AttributeDeclarationPositionDisambiguationPropertyTests` | 3 | 1 | Runs both the lexer and parser. |
| `CompoundAssignmentParsingTests` | 1 | 10 | Runs generated parser productions and their subrules on hand-built tokens. |
| `CompoundAssignmentTokenTests` | 1 | 8 | Runs the real lexer from source text. |
| `CompoundRefinementSyntaxTests` | 3 | 5 | Runs both the lexer and parser. |
| `DefaultPrettyPrinterPropertyTests` | 3 | 1 | Runs both the lexer and parser. |
| `ExchangeParsingTests` | 1 | 7 | Runs generated parser productions and their subrules on hand-built tokens. |
| `ExchangeTokenTests` | 1 | 5 | Runs the real lexer from source text. |
| `ExpressionFormPrintingTests` | 3 | 3 | Runs both the lexer and parser. |
| `FunctionTypeSuffixParseTests` | 3 | 16 | Runs both the lexer and parser. |
| `GeneratedAstFidelityTests` | 3 | 3 | Runs both the lexer and parser. |
| `GenericMethodGroupPrettyPrinterTests` | 1 | 1 | Runs the printer's AST dispatch over a hand-built compilation unit. |
| `LexerRoundTripPropertyTests` | 1 | 2 | Runs the real lexer from source text. |
| `LexerTokenKindTests` | 1 | 78 | Runs the real lexer from source text. |
| `LogicalChainPrettyPrinterTests` | 1 | 1 | Runs the printer's AST dispatch over a hand-built compilation unit. |
| `NamedSizedArrayRankParsingTests` | 1 | 9 | Runs generated parser productions and their subrules on hand-built tokens. |
| `OptionalSuffixPrintingTests` | 3 | 11 | Runs both the lexer and parser. |
| `ParenthesizedElementTypeParsingTests` | 1 | 7 | Runs generated parser productions and their subrules on hand-built tokens. |
| `PrinterArmRoundTripTests` | 3 | 51 | Runs both the lexer and parser. |
| `PureLambdaPrettyPrinterTests` | 1 | 1 | Runs the printer's AST dispatch over a hand-built compilation unit. |
| `PuritySyntaxTests` | 3 | 53 | Runs both the lexer and parser. |
| `ResultPropagationPrettyPrinterTests` | 1 | 1 | Runs the printer's AST dispatch over a hand-built compilation unit. |
| `SlotBorrowAndMovingPatternSyntaxTests` | 3 | 17 | Runs both the lexer and parser. |
| `StdlibParseCompletenessTests` | 3 | 2 | Reads standard-library files and runs both the lexer and parser. |
| `StormLexerDiagnosticTests` | 1 | 1 | The invalid-range case asserts the real diagnostic factory's bounds check through the lexer reporter. |
| **Total** | | **336** | |

## Property iteration cost

The following existing properties exercise the lexer and parser with more than
50 configured iterations. The per-class counts identify affected runner cases.
The limits are per property. Some iterations run more than one parse. The
round-trip invariants use both stages, and their input breadth can be tested
separately at the grammar and printer. The counts in this table overlap the
candidate table for single-owner properties.

| Class | Property cases | Configured iterations per property |
| --- | ---: | --- |
| `AbstractDefaultMethodClassificationPropertyTests` | 1 | 200 |
| `AdhocRefinementRoundTripPropertyTests` | 1 | 100 |
| `AnonymousTypeDisambiguationPropertyTests` | 2 | 100 |
| `AnonymousTypeExpressionRoundTripPropertyTests` | 1 | 100 |
| `ArrayLiteralDisambiguationPropertyTests` | 2 | 100 |
| `ArrayLiteralElementCountPropertyTests` | 1 | 100 |
| `ArrayLiteralPatternDisambiguationPropertyTests` | 1 | 100 |
| `ArrayLiteralRoundTripPropertyTests` | 1 | 100 |
| `ArrayLiteralTrailingCommaPropertyTests` | 1 | 100 |
| `AsExpressionRoundTripPropertyTests` | 1 | 100 |
| `AssociatedTypeDisambiguationPropertyTests` | 4 | 100 |
| `AssociatedTypeRoundTripPropertyTests` | 1 | 100 |
| `AsyncAwaitRoundTripPropertyTests` | 2 | 100 |
| `BinaryLiteralRoundTripPropertyTests` | 1 | 100 |
| `CastOperatorRoundTripPropertyTests` | 1 | 100 |
| `CompletenessSilencePropertyTests` | 1 | 200 |
| `ConstraintClauseRoundTripPropertyTests` | 1 | 100 |
| `ContextRoundTripPropertyTests` | 1 | 100 |
| `DefaultConstraintRoundTripPropertyTests` | 2 | 100 |
| `DependentTypeRoundTripPropertyTests` | 1 | 100 |
| `EnumRoundTripPropertyTests` | 2 | 100 |
| `ExtensionBlockRoundTripPropertyTests` | 1 | 100 |
| `GenericRoundTripPropertyTests` | 1 | 100 |
| `InheritanceRoundTripPropertyTests` | 1 | 100 |
| `LambdaPrecedencePropertyTests` | 2 | 100 |
| `LambdaReachabilityPropertyTests` | 1 | 100 |
| `LambdaRoundTripPropertyTests` | 1 | 100 |
| `MultiNamespaceParsingPropertyTests` | 3 | 100 |
| `NamespaceRoundTripPropertyTests` | 2 | 100 |
| `NewtypeMissingSemicolonPropertyTests` | 1 | 100 |
| `NewtypeParserPropertyTests` | 1 | 100 |
| `NewtypeRoundTripPropertyTests` | 1 | 100 |
| `OptionalTypeSuffixPropertyTests` | 2 | 100 |
| `OwnershipRoundTripPropertyTests` | 2 | 100 |
| `OwnershipV2RoundTripPropertyTests` | 1 | 200 |
| `ParserCompletenessPropertyTests` | 1 | 100 |
| `ParserOriginAssignmentPropertyTests` | 2 | 100 |
| `PatternMatchingRoundTripPropertyTests` | 1 | 100 |
| `PropertyInitializerRoundTripPropertyTests` | 1 | 100 |
| `PropertyRoundTripPropertyTests` | 1 | 100 |
| `RefParameterRoundTripPropertyTests` | 1 | 100 |
| `RefinementTypeRoundTripPropertyTests` | 1 | 100 |
| `RegexPrettyPrinterRoundTripTests` | 1 | 100 |
| `StackallocMissingSizeRecoveryPropertyTests` | 1 | 100 |
| `StackallocRoundTripPropertyTests` | 2 | 100 |
| `SubstructuralModifierRoundTripPropertyTests` | 2 | 100 |
| `SwitchExpressionRoundTripPropertyTests` | 2 | 100 |
| `SwitchGuardLambdaPrecedencePropertyTests` | 1 | 200 |
| `TargetTypedNewDisambiguationPropertyTests` | 3 | 100 |
| `TargetTypedNewRoundTripPropertyTests` | 1 | 100 |
| `TuplePositionalPatternRoundTripPropertyTests` | 2 | 100 |
| `TupleRoundTripPropertyTests` | 3 | 100 |
| `TypeAliasParserPropertyTests` | 1 | 100 |
| `TypeAliasRoundTripPropertyTests` | 1 | 100 |
| `TypeLiteralParserPropertyTests` | 3 | 100 |
| `TypeLiteralPrettyPrinterPropertyTests` | 1 | 100 |
| `TypeParameterRoundTripPropertyTests` | 1 | 100 |
| `TypeReferencePreservationPropertyTests` | 1 | 200 |
| `UnionParserPropertyTests` | 2 | 100 |
| `UnionPrettyPrinterPropertyTests` | 4 | 100 |
| `UnknownTypeRoundTripPropertyTests` | 1 | 100 |
| `VariadicsRoundTripPropertyTests` | 1 | 100 |
| **Total** | **91** | |

`TypeArgumentParsingPerformanceTest` also runs up to 38 lex/parse pairs in two
wall-clock cases. Those cases lack the wall-clock collection.

## Change scope

The test diff consists of trait additions. Zero test bodies, fixtures, compiler
files, samples, baselines, Storm sources or owner documents were edited.
No fields or settable properties were added. The metadata gives each formerly
unclassified case a tier through the xUnit runner. Corrections to test
infrastructure were outside this audit.

No checked-in compiler field uses thread-static, thread-local or async-local
storage. The emitter's reference to `AsyncLocal` describes generated code.

## Verification

On .NET SDK 10.0.113, the solution built with zero warnings and errors both
before and after classification. Both ledger runs passed the same 29,074
cases. The four tier-filtered runs passed 190, 293, 205 and 505 cases
respectively. Their case identities are disjoint and together cover all
1,193 cases in the two folders. The source diff adds only tier attributes,
and `dotnet format Mist.slnx --verify-no-changes` passed.

The CLI comparison covered 125 samples, 293 staged programs, 39 staged facts
programs and 16 architecture programs. The built CLI was on the path for the
two samples that invoke it in a nested C# build. All 473 exit statuses and
stderr streams matched, as did 472 stdout streams byte for byte.
`AllFeaturesV2` matched the 112,314-byte baseline. All five `Testing` cases
passed on both runs. Its external runner reported restore times of 98 and
97 ms and test durations of 8 and 9 ms.

## For the owner

None.
