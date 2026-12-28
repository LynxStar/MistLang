# Audit of Tier 4 parsing and lexing tests

**MIST-4729 · Main at `a5bcd8bc25e348b19d7da10531ef6c9539214c61`**

Of **557 tagged cases**, 511 use Mist syntax and 46 exercise the Storm generator. **None** builds a Mist program model, runs semantic analysis, emits C# from a Mist program or launches a process. The largest opportunity is the **323 cases** that test the syntax module alone. Another **70** use parsing to supply a tree to a Mist formatting check. The two groups need different treatment. The first can usually stay source-driven at Tier 2. The second can take a small tree directly.

I would keep **18 fixed boundary examples** across this area, including two in place of the randomized lexer migration comparison. The remaining goals belong in local tests or can be consolidated where they repeat. This is a coverage proposal. No tests or traits changed.

## Scope and count

| Under `Test/` | Classes | Methods | Facts | Theory rows | Properties | Cases | Property iterations |
|---|---:|---:|---:|---:|---:|---:|---:|
| `Mist.Tests/Parsing` | 93 | 424 | 311 | 101 | 92 | 504 | 9,850 |
| `Mist.Tests/Lexing` | 1 | 1 | 1 | 0 | 0 | 1 | 0 |
| Two named files in `Mist.Tests` | 2 | 5 | 4 | 2 | 0 | 6 | 0 |
| `Mist.StormIntegration.Tests` | 4 | 46 | 45 | 0 | 1 | 46 | 50 |
| **Total** | **100** | **476** | **361** | **103** | **93** | **557** | **9,900** |

The brief's 505 cases match the first two directories. The other two locations add 52. Each fact, each row of the 22 theories and each property method counts once in **Cases**. The iteration column expands properties separately, including two inside facts. Replacing those 95 cases with their scheduled trials gives **10,362** checks before extra parses within a check. These are source counts, with no allowance for early exits, discarded draws, failures or shrinking.

**Ran.** I enumerated the 155 tracked C# files in scope with Git and inspected effective class and method attributes with Python. I independently parsed the C# declarations with SDK Roslyn in F# Interactive and matched all 476 method names and row counts. I also traced invocation expressions through local helpers to check the parser and printer counts, applying the loop bounds by hand. I queried the installed FsCheck 3.1.0 configuration in F# Interactive. Both Default and Quick report 100. The three properties in 80 omit MaxTest. Across the 95 properties including the two inside facts, 88 use 100, five use 200 and two use 50.

**Read only.** I followed assertions, generators, fixtures, grammar, parser, tree accessors, printer and Storm entry points. I read the audit method from `origin/spike/architecture`. I did not build Mist, run xUnit, measure durations or run a sample. The Roslyn calls described under Storm are in the tests. The inventory check inspected test source without compiling it.

**Exclusions.** The numbers below identify classes in the tables. In 01 and 34 I excluded 28 and 16 Tier 3 cases. In 12, 19, 59 and 62 I excluded the second, printer-only Tier 2 property in each. In 20, 29 and 53 I excluded 13, six and five Tier 2 cases respectively. In 24 only the theory at lines 73–87 carries Tier 4. Four other theories (15 rows) have no tier, despite the file header. No other class in these files contributes tagged tests.

## Reading the inventory

Each class appears once, in its largest bucket by tagged case count, with ties going to Seam, then Module. **Split** assigns every case to one bucket by its actual assertion. The final totals show both views. Counts use **f** for facts, **r** for rows, **p** for property methods and **×** for trials per property. A property count flags generated inputs, including programs. **Parses** gives planned calls to the Mist parser on the full path. **Keep** gives the proposed fixed seam cases from that class, zero unless shown.

- **M · Module** starts with in-memory Mist text, calls `MistLexer.Lex` then `MistParser.Parse`, and inspects syntax or diagnostics. This includes generated strings and the separately discussed timing check. The owner treats the lexer and parser as one module.
- **S · Seam** in the Mist tables checks agreement between the parser and `MistPrettyPrinter`. Normally the test parses source, prints the tree, reparses the result and compares printed text or structure. “Stable” means the printed texts agree. It cannot detect a loss already present on the first print. **AST** marks a generated tree printed before the only parse. Exceptions 11 and 24 check the forward direction only. The printer produces Mist text and reads no semantic model (`Source/Mist/Parsing/MistPrettyPrinter.cs:7–38`).
- **F · Function exists** in the Mist tables parses once to supply a tree for a formatting decision. Direct inputs and expected results follow the inventory.
- **U · Unclear** marks just the repeated facts identified below. No entire class lacks a discernible purpose. Storm uses different stages, detailed separately.

The class name is the file stem in `Test/Mist.Tests/Parsing`, except 20 and 24 at the project root, 29 in `Lexing` and 41–44 in `Test/Mist.StormIntegration.Tests`. The input column names the local entry or shared fixture. “Direct” calls the lexer and parser in the test. All source wrappers use the same in-memory pair.

### Module · Mist

| ID | Class | Tagged cases | Split | Input | Parses | Keep | What must hold |
|---|---|---|---|---|---:|---:|---|
| 00 | `AbstractDefaultMethodClassificationPropertyTests` | 1p × 200 | M1 | `ParseMember` | 200 | 0 | Abstract methods with bodies must be defaults and bodyless methods must be slots. |
| 01 | `AbstractDefaultMethodParsingTests` | 13f | M13 | `Parse`, `ParseAbstract` | 13 | 0 | Abstract members must distinguish defaults and slots, and report MIST0127 for property bodies in the right enclosing type. |
| 03 | `AnonymousTypeDisambiguationPropertyTests` | 2p × 100 | M2 | `ParseSource` | 200 | 0 | Initializer contents must distinguish an anonymous object from no-argument target-typed creation. |
| 05 | `ArrayLiteralDisambiguationPropertyTests` | 2p × 100 | M2 | `ParseSource` | 200 | 0 | Brackets following a receiver must select indexing while brackets starting a value must select an array literal. |
| 06 | `ArrayLiteralElementCountPropertyTests` | 1p × 100 | M1 | `ParseSource` | 100 | 0 | A literal must have exactly the generated number of elements. |
| 07 | `ArrayLiteralParserTests` | 14f | M14 | `ParseOrFail` | 15 | 0 | Nested, empty and trailing-comma arrays must parse in value positions and stay distinct from indexes, list patterns and array type literals. |
| 08 | `ArrayLiteralPatternDisambiguationPropertyTests` | 1p × 100 | M1 | `ParseSource` | 100 | 0 | Brackets in an is-pattern, including a rest pattern, must produce a list pattern. |
| 13 | `AssociatedTypeDisambiguationPropertyTests` | 4p × 100 | M4 | `ParseSource` | 500 | 0 | Abstract associated slots and aliases must have distinct nodes and an unconstrained slot must lack a constraint clause. |
| 20 | `ClosingQualifierParseTests` | 4f | M3 S1 | Template · `AssertSourceMembers`, `Parse` | 5 | 1 | Method and property qualifiers must stay separate from return and method type arguments and retain member identity through printing. |
| 21 | `CompletenessSilencePropertyTests` | 1f + 1p × 200 | M2 | `ParseAndGetDiagnostics` | 216 | 0 | Complete inputs must not trigger the incomplete-input error MIST0123. |
| 22 | `ConstraintClauseParsingTests` | 30f | M30 | `ParseWithoutErrors` | 30 | 0 | Constraint kinds, order, constructor parameters and optional where clauses must attach to the right declaration. |
| 26 | `DefaultBlockParsingPropertyTests` | 2f (2 × 100) | M2 | `ParseSource` | 200 | 0 | Default blocks must retain entry order, field names and kinds, and a default expression must retain its type. |
| 29 | `EnumKeywordTests` | 1f | M1 | Direct | 1 | 0 | Using enum as a variable name must give an error or leave no usable items. |
| 34 | `FunctionTypeSuffixParseTests` | 4f + 24r | M24 S4 | `Parse`, `Shape` | 32 | 1 | Array and optional suffixes must attach to the correct function or parenthesized type and survive reprinting on functions. |
| 37 | `LambdaExpressionParserTests` | 18f | M18 | Template · `ParseOrFail` | 18 | 0 | Lambda parameters, bodies and modifiers must parse in order, with correct assignment, nesting, guard and non-lambda alternatives. |
| 38 | `LambdaPrecedencePropertyTests` | 2f + 2p × 100 | M2 U2 | `TopLevelExpression` | 202 | 0 | Assignment must contain the lambda on its right and nested lambdas must associate to the right. |
| 39 | `LambdaReachabilityPropertyTests` | 1p × 100 | M1 | `ParseOrFail` | 400 | 0 | The same lambda must occupy the value slot in assignment, argument, return and nested body positions. |
| 45 | `MultiNamespaceParsingPropertyTests` | 5f + 3p × 100 | M8 | `ParseSource` | 305 | 0 | Mixed file and block namespaces must produce compilation units with the expected top-level items. |
| 47 | `NewtypeMissingSemicolonPropertyTests` | 1p × 100 | M1 | `ParseSource` | 100 | 0 | Removing a newtype semicolon must report an error or prevent a newtype node. |
| 48 | `NewtypeParserPropertyTests` | 1p × 100 | M1 | `ParseOrFail` | 100 | 0 | A newtype must retain its name and underlying type text. |
| 50 | `NullablePrefixParsingTests` | 9f | M9 | `ParseSource` | 9 | 0 | Optional grammar prefixes must not swallow namespace contents, modifiers, members or constructor assignments. |
| 51 | `OperatorAndIntrinsicGrammarTests` | 8f + 14r | M22 | Template · `ParseSource` | 22 | 0 | Intrinsics, constructors and operators must retain their modifiers, symbol variants and block or semicolon bodies. |
| 52 | `OptionalOperatorParsingPropertyTests` | 3f + 3r + 1p × 50 | M7 | `GetExpressionFromStatement` | 56 | 0 | Optional chains must retain each suffix and coalescing must keep flat operands between logical OR and assignment in precedence. |
| 53 | `OptionalTypeSuffixPropertyTests` | 13r + 2p × 100 | M15 | `GetVariableTypeRef`, direct | 213 | 0 | The optional marker must be accepted in type positions and bind outside array rank but inside a union. |
| 56 | `ParserCompletenessPropertyTests` | 1p × 100 | M1 | Direct | 100 | 0 | Trailing garbage after a valid prefix must give MIST0123 with the expected stage, severity, file and line. |
| 57 | `ParserOriginAssignmentPropertyTests` | 2p × 100 | M2 | Direct | 200 | 0 | Walked nodes must share a parsed origin pointing at the original source. |
| 58 | `ParserRuleTests` | 21f | M21 | `ParseSource` | 21 | 0 | Empty and trivia inputs should parse cleanly and operator precedence, statements, declarations and imports must yield the expected nodes. |
| 63 | `ReadonlyLocalParsingTests` | 7f | M7 | `ParseSource` | 7 | 0 | Readonly must attach to inferred, typed, tuple and owned declarations while leaving blocks and plain locals distinct. |
| 67 | `StackallocMissingSizeRecoveryPropertyTests` | 1p × 100 | M1 | Direct | 100 | 0 | A missing or empty stackalloc size must yield MIST0124 and no allocation node. |
| 73 | `SwitchGuardLambdaPrecedencePropertyTests` | 3f + 1p × 200 | M4 | `ParseOrFail` | 203 | 0 | A guard must stop at the switch arm arrow with separate guard and result spans and no captured lambda. |
| 74 | `TargetTypedNewDisambiguationPropertyTests` | 3p × 100 | M3 | `ParseSource` | 300 | 0 | Typed construction, target-typed calls and new with a property initializer must produce distinct primary nodes. |
| 76 | `TopLevelStatementParsingTests` | 5f | M5 | `ParseSource` | 5 | 0 | File-scope statements must produce statement items and coexist with type declarations. |
| 78 | `TupleDisambiguationTests` | 7f | M7 | `ParseOrFail` | 7 | 0 | Tuple expressions, types and deconstructions must stay distinct from grouping, single types and simple locals. |
| 81 | `TypeAliasParserPropertyTests` | 1p × 100 | M1 | `ParseOrFail` | 100 | 0 | An alias must retain its name, ordered type parameters and target type node. |
| 83 | `TypeArgumentParsingPerformanceTest` | 2f | M2 | Generated · Direct | 38 | 0 | No individual lex and parse in either arity series should take over ten seconds. |
| 84 | `TypeLiteralParserPropertyTests` | 3p × 100 | M3 | `ParseSource` | 300 | 0 | Primitive keywords and array types in expression positions must yield type literals while annotations must not. |
| 87 | `TypeReferencePreservationPropertyTests` | 7f + 1p × 200 | M6 U2 | `GetVariableTypeRef` | 207 | 0 | Union, generic, primitive, tuple, void and unknown references must retain the expected kind, count or rank. |
| 88 | `UninitializedGenericLocalParseTests` | 1f + 13r | M14 | Template · `ParseStatement` | 14 | 0 | Generic locals without initializers must remain declarations with their ownership, distinct from casts, calls and assignments. |
| 89 | `UnionParserPropertyTests` | 2p × 100 | M2 | `GetVariableTypeRef` | 200 | 0 | Union constituents must retain count and source order including array types. |
| 91 | `UnionTypeRefParsingTests` | 9f | M9 | Template · `GetVariableTypeRef` | 9 | 0 | Unions must retain constituent order, primitive kinds and array ranks including a parenthesized inner union. |
| 92 | `UnknownTypeParserTests` | 9f | M9 | `ParseSource` | 14 | 0 | Unknown must work as a type and namespace and fail as a class, variable, method or generic parameter name. |
| 94 | `VarForeachParseTest` | 3f | M3 | `ParseAndGetErrors` | 3 | 0 | Foreach with inferred or explicit element types and member accesses must parse without errors. |
| 95 | `VariadicsGrammarParsingTests` | 16f | M16 | `ParseOrFail` | 16 | 0 | Packs, ranks, spreads and params must have position-specific nodes and flat and bracketed arguments must stay distinct. |
| 98 | `WithStatementParsingTests` | 14f | M14 | `ParseSource` | 14 | 0 | With declarations, discards, pushes, blocks and callable clauses must retain the correct children and names. |

### Seam · Mist

| ID | Class | Tagged cases | Split | Input | Parses | Keep | What must hold |
|---|---|---|---|---|---:|---:|---|
| 02 | `AdhocRefinementRoundTripPropertyTests` | 1p × 100 | S1 | `ParseOrFail` | 200 | 0 | Inline refinement constraints must print stably after reparsing. |
| 04 | `AnonymousTypeExpressionRoundTripPropertyTests` | 1p × 100 | S1 | `ParseOrFail` | 200 | 0 | Anonymous object members and projections must print stably. |
| 10 | `ArrayLiteralRoundTripPropertyTests` | 1p × 100 | S1 | `ParseSource` | 200 | 0 | Generated array literals must print stably. |
| 11 | `ArrayLiteralTrailingCommaPropertyTests` | 1p × 100 | S1 | `ParseSource`, `GetPrettyPrintedOutput` | 200 | 0 | Adding a trailing comma must preserve element count and printed text across two independent parses. |
| 12 | `AsExpressionRoundTripPropertyTests` | 1p × 100 | S1 | AST · Direct | 100 | 0 | A generated program containing an as-expression must print identically after parsing. |
| 14 | `AssociatedTypeRoundTripPropertyTests` | 1p × 100 | S1 | `ParseOrFail` | 200 | 0 | Associated type slots must print stably. |
| 15 | `AsyncAwaitRoundTripPropertyTests` | 2p × 100 | S1 F1 | `ParseOrFail` | 300 | 0 | Async and await examples must print stably and retain the async keyword. |
| 18 | `BinaryLiteralRoundTripPropertyTests` | 1p × 100 | S1 | `ParseSource` | 200 | 0 | Binary, hex, decimal and floating literals with separators and suffixes must print stably. |
| 19 | `CastOperatorRoundTripPropertyTests` | 1p × 100 | S1 | AST · Direct | 100 | 0 | Programs declaring cast operators must print identically after parsing. |
| 23 | `ConstraintClauseRoundTripPropertyTests` | 1p × 100 | S1 | `ParseOrFail` | 200 | 0 | Generic constraint lists must print stably. |
| 24 | `ConstructedGenericMemberAccessParseTests` | 2r | S2 | Template · `Parse`, `Descendants` | 2 | 1 | Both plain and qualified receivers must retain int on the type and string on Make in the tree and printed call. |
| 25 | `ContextRoundTripPropertyTests` | 1p × 100 | S1 | Direct | 200 | 0 | Generated context constructs must print stably and retain `with`. |
| 27 | `DefaultConstraintRoundTripPropertyTests` | 2p × 100 | S1 F1 | `ParseOrFail` | 300 | 0 | Default constraints must print stably and keep the default keyword. |
| 28 | `DependentTypeRoundTripPropertyTests` | 1p × 100 | S1 | AST · Direct | 100 | 0 | Dependent type parameters and arguments must print identically after parsing. |
| 30 | `EnumRoundTripPropertyTests` | 2p × 100 | S1 F1 | `ParseOrFail` | 300 | 0 | Enum declarations must print stably and keep the enum keyword. |
| 31 | `ExtensionBlockRoundTripPropertyTests` | 1p × 100 | S1 | Direct | 200 | 0 | Extension blocks must print stably and retain extension. |
| 33 | `FunctionAllocationParseTests` | 4r | S4 | Template · `Parse`, `Shape` | 8 | 1 | New and stack allocations with function elements must retain literal or call sizes and node shape. |
| 35 | `GenericRoundTripPropertyTests` | 1p × 100 | S1 | AST · Direct | 100 | 0 | Generic declarations, methods and type arguments must print identically after parsing. |
| 36 | `InheritanceRoundTripPropertyTests` | 1p × 100 | S1 | AST · Direct | 100 | 0 | Generated classes with inheritance clauses must print identically after parsing. |
| 40 | `LambdaRoundTripPropertyTests` | 1p × 100 | S1 | `PrintOnce` | 200 | 0 | Generated lambdas must print stably. |
| 46 | `NamespaceRoundTripPropertyTests` | 6f + 2p × 100 | S7 F1 | `RoundTripProperty`, `AssertRoundTrip`, `ParseSource` | 411 | 0 | Namespace files with types or imports must print stably and an empty file must print blank. |
| 49 | `NewtypeRoundTripPropertyTests` | 1p × 100 | S1 | `ParseOrFail` | 200 | 0 | Newtype declarations must print stably. |
| 54 | `OwnershipRoundTripPropertyTests` | 2p × 100 | S1 F1 | `ParseOrFail` | 300 | 0 | Ownership annotations must print stably and at least one ownership spelling must remain. |
| 55 | `OwnershipV2RoundTripPropertyTests` | 1p × 200 | S1 | `TryParse` | 400 | 0 | Both parses of generated ownership v2 forms must succeed and their printed texts must agree. |
| 59 | `PatternMatchingRoundTripPropertyTests` | 1p × 100 | S1 | AST · Direct | 100 | 0 | Generated pattern matching programs must print identically after parsing. |
| 60 | `PropertyInitializerRoundTripPropertyTests` | 1p × 100 | S1 | `ParseOrFail` | 200 | 0 | Property initializers must print stably. |
| 61 | `PropertyPatternParsingTests` | 16r | M2 S14 | Template · `Parse`, `AssertPropertyPattern` | 30 | 2 | Property patterns must keep prefixes and whole bindings up to a guard or conjunction without changing plain type patterns. |
| 62 | `PropertyRoundTripPropertyTests` | 1p × 100 | S1 | AST · Direct | 100 | 0 | Generated property declarations must print identically after parsing. |
| 64 | `RefParameterRoundTripPropertyTests` | 1p × 100 | S1 | `ParseOrFail` | 200 | 0 | Ref-annotated parameter syntax must print stably. |
| 65 | `RefinementTypeRoundTripPropertyTests` | 1p × 100 | S1 | `ParseOrFail` | 200 | 0 | Refined type aliases must print stably. |
| 66 | `RegexPrettyPrinterRoundTripTests` | 1p × 100 | S1 | `ParseSource` | 200 | 0 | Regex literals in expressions, patterns and type annotations must print stably. |
| 68 | `StackallocRoundTripPropertyTests` | 2p × 100 | M1 S1 | `ParseOrFail` | 300 | 0 | A stack allocation must carry its type and size children and retain the keyword and structure on reparse. |
| 69 | `StampableSyntaxTests` | 1f + 4r | M1 S4 | `Parse`, `Shape` | 9 | 1 | Stampable must stay a keyword as modifier or constraint and preserve node shape on reparse. |
| 70 | `StructInheritanceRoundTripTests` | 6f | S6 | `AssertRoundTrip` | 12 | 0 | Structs with and without bases, generic arguments and abstract lists must print stably. |
| 72 | `SwitchExpressionRoundTripPropertyTests` | 2p × 100 | S1 F1 | `ParseOrFail` | 300 | 0 | Switch expressions must print stably and retain switch. |
| 75 | `TargetTypedNewRoundTripPropertyTests` | 1p × 100 | S1 | `ParseOrFail` | 200 | 0 | Target-typed creation must print stably. |
| 77 | `TopLevelStatementRoundTripTests` | 11f | S9 F2 | `AssertRoundTripPreserved`, `ParseOrFail` | 20 | 1 | Top-level statements must retain item kinds, counts and stable text with indentation only inside blocks. |
| 79 | `TuplePositionalPatternRoundTripPropertyTests` | 2p × 100 | S1 F1 | `ParseOrFail` | 300 | 0 | Tuple positional patterns must print stably and keep the is-pattern opening. |
| 80 | `TupleRoundTripPropertyTests` | 3p × 100 default | S3 | `AssertRoundTripPreserved` | 600 | 0 | Tuple types, values and variable deconstructions that parse must reprint stably. |
| 82 | `TypeAliasRoundTripPropertyTests` | 1p × 100 | S1 | `ParseOrFail` | 200 | 0 | Type aliases must print stably. |
| 85 | `TypeLiteralPrettyPrinterPropertyTests` | 1p × 100 | S1 | `ParseSource` | 200 | 0 | Reparsed primitive type literals must retain their count and ordered descriptions. |
| 86 | `TypeParameterRoundTripPropertyTests` | 1p × 100 | S1 | AST · Direct | 100 | 1 | Regular, named-constraint and dependent parameters must keep their order and constraint forms through printing and parsing. |
| 93 | `UnknownTypeRoundTripPropertyTests` | 7f + 1p × 100 | S8 | `AssertRoundTripPreserved`, direct | 214 | 0 | Unknown in locals, generic arguments, parameters and results must survive printing with stable text. |
| 97 | `VariadicsRoundTripPropertyTests` | 1p × 100 | S1 | `VariadicsCompilerFixture.Parse` | 200 | 1 | A variadic program must reparse with the same node kinds, token kinds and lexemes and ordered children. |

### Function exists · Mist

| ID | Class | Tagged cases | Split | Input | Parses | Keep | What must hold |
|---|---|---|---|---|---:|---:|---|
| 09 | `ArrayLiteralPrettyPrinterTests` | 6f | S2 F4 | `PrettyPrint`, `ParseOrFail` | 8 | 0 | Flat, nested and empty arrays and the int array type literal need correct brackets and spacing, with stable reprinting for nonempty examples. |
| 16 | `AsyncParsingTests` | 17f | M5 S3 F9 | `PrettyPrint`, `ParseOrFail` | 20 | 0 | Async modifiers and unary async and await must print correctly, bind before addition and survive a round trip. |
| 17 | `BinaryChainPrettyPrinterRoundTripTests` | 6f | S1 F5 | `PrettyPrint`, `AssertRoundTripStable` | 7 | 0 | Additive, multiplicative, equality and relational chains must retain all operands and reprint stably. |
| 32 | `FuncTypeRefPrettyPrinterTests` | 6f | S1 F5 | `PrettyPrint`, `ParseOrFail` | 7 | 0 | Function types must use lowercase func across arities, nesting, void returns and unions and reprint stably. |
| 71 | `SubstructuralModifierRoundTripPropertyTests` | 10r + 2p × 100 | S1 F11 | `ParseOrFail` | 310 | 0 | Affine, linear and relevant modifiers must survive alone and in combinations and declarations must reprint stably. |
| 90 | `UnionPrettyPrinterPropertyTests` | 4p × 100 | S1 F3 | `PrettyPrintProgram`, `ParseOrFail` | 500 | 0 | Union text must have one spaced pipe per boundary and print stably. |
| 96 | `VariadicsPrettyPrinterTests` | 10f | F10 | `PrintNormalized` | 10 | 0 | Variadic declarations, spreads, pack parameters and flat or bracketed arguments must retain exact spelling. |
| 99 | `WithStatementPrettyPrinterTests` | 22f | S8 F14 | `PrettyPrint`, `ParseOrFail` | 30 | 0 | With forms and clauses on methods, constructors and abstract methods must keep their spelling and reprint stably. |

## Which cases use which boundary

The syntax-only cases in 20 are the three `SourceTo…` facts. They batch seven, three and five members into three parses. In 34 the first six tagged methods check 20 rows and four facts before the four print/reparse rows. In 61 the two plain type pattern controls stop at the tree. In 68 the first property inspects the type and size children. In 69 the constraint fact checks node kind. In 16 the three node checks and two checks of the left operand stay in Module. The other cases in these classes either cross the printer boundary or appear in the formatting table below.

In 11 the printer acts as a proxy for equality of two parsed trees. They can differ where the printer ignores a field. In 24 the two variants check receiver and method arguments on both the parsed node and the printed invocation. Neither class reparses printed text. For the other Mist seam cases, disagreement is observable when text produced from an accepted tree fails to parse, changes the selected structure or changes on the next print. Keep the representative cases listed at the end. Move the other input variations to the parser or direct printer, with expected trees or text that identify first-print losses.

### Function exists · direct Mist printer rows

All 70 formatting cases in 16 classes can use `MistPrettyPrinter.Print(SyntaxNode, string)` at `Source/Mist/Parsing/MistPrettyPrinter.cs:34`. Supply a hand-built compilation unit containing the indicated node, with matching name text and spans where necessary. The overload at line 24 takes the tree alone when token lexemes suffice. The visitor starts at a compilation unit (lines 41–50). A bare nested node would give an empty result. The rows below specify the current single-print cases. The rest of each class's printer cases check the seam.

| ID | Function cases | Direct inputs and expected result |
|---|---:|---|
| 09 | 4f | Flat, nested and empty array expressions and an array type literal give comma-space separators and the right bracket pairs. |
| 15 | 1p × 100 | Async method declarations retain `async`. |
| 16 | 9f | Instance, static and void method modifiers, two async calls, two await operands and two sums retain modifier order, keywords and operand text. |
| 17 | 5f | Mixed addition, four terms, multiplication, equality and comparison chains include each operator and operand in order. |
| 27 | 1p × 100 | A default constraint prints its keyword. |
| 30 | 1p × 100 | An enum declaration includes `enum`. |
| 32 | 5f | Function parameter, no-input, void-result, nested and union-member types use `func` and ordered arguments. |
| 46 | 1f | An empty unit produces blank text. |
| 54 | 1p × 100 | The four ownership forms print their corresponding specifier. The current predicate accepts any one of the four. |
| 71 | 10r + 1p × 100 | Each discipline on class or struct, alone or with other modifiers, retains the requested whole keywords. |
| 72 | 1p × 100 | A switch suffix retains `switch`. |
| 77 | 2f | A statement at file scope starts at column one and a nested statement has indentation. |
| 79 | 1p × 100 | A positional tuple pattern prints the opening ` is (`. |
| 90 | 3p × 100 | For two to five constituent types, expect one space either side of each pipe and one fewer pipe than types. The two spacing predicates overlap. |
| 96 | 10f | Compare normalized output for params and explicit packs, unsized and sized ranks, field and argument spreads, value parameters and flat versus bracketed arguments. |
| 99 | 14f | Check with declarations, discard, push and block forms with simple and compound values, then single and multiple clauses on callable declarations. |

### Repetition and limits of the checks

- **Unclear · 38, two facts.** `TopLevelExpression` parses the same assignment and nested lambda as 37's `AssignmentRhs_IsTheLambda_NotTheOtherWayAround` and `NestedLambda_IsRightAssociative`. Both canonical facts in 38 check a subset of the tree assertions in 37. Keep the varied assignment and depth properties in 38 as Module.
- **Unclear · 87, two facts.** `GetVariableTypeRef` wraps the same union and parenthesized union array as 91's first and last facts. The latter also checks the inner primitive kinds. The other five facts and generated shape check in 87 cover additional forms.
- The three fixed guards in 73 and 37 share inputs but 73 checks source spans and 37 checks the guard and result nodes. Likewise the generated array cases in 05, 06 and 08 vary the examples in 07. These are opportunities to share examples without discarding distinct assertions.
- **A diagnostic blind spot.** `Source/Mist/Parsing/MistParser.cs:14–77` reports errors into the supplied bag and constructs the result with empty diagnostics. In 58 the empty, comments-only and whitespace-only facts (lines 23–53) and in 76 the first fact (lines 22–28) check only that empty array. Read the bag to test silence. The same distinction affects 22, 45, 46, 50, 51, 63, 95 and 98, even where separate tree assertions still carry information. All 22 cases in 51 return early if the root is not a compilation unit. The last 17 facts in 58 and last four in 98 also guard their tree checks by root type. Require the expected root before inspecting children.
- **Conditional success.** On some paths 45 (item check), 46, 56, 57 and 80 return success for a missing or unparseable initial tree. In 12, 19, 59 and 62 the MIST0121 fallback reprints the original tree. In 67 it skips the check. The normal path in 67 checks a diagnostic and absence of the node, with no assertion on a later statement. In 53 the three `SingleOptional…DoubleQuestionDoesNot` rows supply only a single question mark.
- **Generated work.** The 64 classes with property attributes include Storm. In addition, 26 runs two `Prop.ForAll` checks inside facts (lines 162–229 and 319–352). Both use `Check(Config.Default.WithMaxTest(100))`, with the default console runner. The first treats a failed parse as success. Use a failing xUnit property for falsification and make the intended admission explicit. Table entries marked Template also build source from fixed fragments. Property cases generate source or trees even where the class name omits “Property”.
- **Repeated calls.** On full paths the 511 Mist cases account for **14,393** lex/parse pairs. Most source round trips parse twice. The eight AST-first properties parse once per trial. In 07 the trailing-comma fact parses twice, 13 parses both slot and alias in its fourth property, 21 loops over 16 fixed inputs in one fact, 39 parses four programs per trial and 92 pairs five inputs with controls. The counts include these repetitions.
- **Timing exception · 83, two facts.** `GenerateClassWithNTypeParams` and `GenerateFuncActionSource` build 21 and 17 programs respectively (lines 20–175). Each stopwatch spans lexing and parsing. The tests log ratios through `ITestOutputHelper` but fail only on a single elapsed time above 10,000 ms. They ignore the tree and errors. This is a module performance probe with no interstage contract. It cannot establish a growth rate and lacks the repository's wall-clock collection. Treat timing separately before any Tier 2 relabelling.

## Storm generator tests

These use the Storm submodule at `b71f605438263e820b6271123f1eb703af458563`. Function paths below are relative to `Source/Storm.SourceGenerator/`. I count agreement with the actual Mist grammar or a consuming C# parser as a seam. Checks of what a generator does for a given input shape can use a small hand-built intermediate representation (IR). The generated C# implements the lexer or tree API. No case checks the output of a transpiled Mist application.

### 41 · MistDfaLexerIntegrationTests · Seam

**10 facts, S5 F5, keep 2.** The generated lexer must expose the expected API, tokens, hidden channels and interpolation machinery. `BuildMistEmissionContext` (lines 54–80) resolves the on-disk Mist grammar, builds and lowers it, then caches the context and `LexerEmitter.Emit` output. The tests search C# text. They never run the lexer.

- **Seam** between Mist token declarations and Storm's emitted lexer covers token kinds, interpolation tables, hidden tokens, mode actions and mode token names (facts 2, 5, 6, 9, 10). Presence of names alone cannot prove the correct token-to-mode mapping. Keep the inventory and mode-action examples.
- **Function exists** at `Emit/LexerEmitter.cs:15`, `LexerEmitter.Emit(EmissionContext)`. Facts 1, 3, 4, 7 and 8 can use rows for a minimal token, a repeating token and nested modes. Expect the public lexer and helper signatures, DFA tables, no regex matching and stack operations. The two API facts repeat the Lex signature.

### 42 · MistGrammarIntegrationTests · Function exists

**32 facts, S13 F19, keep 3.** Mist's declared list, initializer and trait contracts must reach generated node classes with valid C# syntax. `BuildMistEmissionContext` (lines 63–99) adds `TraitValidationPass.Run` and `TraitIRBuilder.Build` to resolution and lowering. Two facts check the context alone. Thirty use the same lazy `AstEmitter.EmitAstNodes` output. Most inspect text, including `ExtractInterfaceSection` and `ExtractClassDeclarationLine`. Facts 3 and 32 use `CSharpSyntaxTree.ParseText` for child order and syntax errors respectively, without compilation.

- **Seam** between Mist grammar and Storm covers ordered arguments, the field section and initializer traversal, trait ancestry, four concrete bindings, validation, lowering and known node names (facts 3, 8, 9, 19, 21, 24–29 and 31). Keep ordered arguments and the method's full delegate binding. Fact 32 is the separate Storm AST emitter to C# syntax seam. Keep it.
- **Function exists** at `Emit/AstEmitter.cs:203`, `AstEmitter.EmitAstNodes(EmissionContext)`. Facts 1, 2, 4–7, 10–18, 20, 22, 23 and 30 can use isolated contexts containing repeated node or token fields, an optional expression and traits with simple or list properties. Expect sealed classes, immutable arrays, nullable expression types, interfaces and typed getters. Nonempty output follows from concrete expected declarations. Localize assertions to the relevant class, since a whole-file substring can come from another field.

### 43 · MistGrammarMemoizationPlanTests · Seam

**3 facts, S2 F1, keep 1.** The expected Mist rules must receive stable, dense cache IDs. `BuildMistMemoizationPlan` (lines 68–93) resolves and lowers the real grammar once and caches the result of `MemoizationAnalysisPass.Run`. No lexer or AST code is emitted.

- **Seam** between grammar annotations and the Storm plan covers seven named rules and the lower bound of seven. Keep the named check. It implies the lower bound. The grammar also marks `ConstructedTypeQualifier` at `Source/Mist/Grammar/Mist.storm:778–779`. The list is not exhaustive, and plan membership alone cannot tell whether an annotation or the analysis heuristics selected a rule.
- **Function exists** at `Analyze/MemoizationAnalysisPass.cs:42`, `Run(GrammarIR, diagnostics)`. For the dense ID fact, supply zero, one and several eligible rules interleaved with ineligible ones. Expect consecutive IDs from zero in declaration order and a matching name lookup.

### 44 · MistGrammarMigrationPropertyTests · Seam

**1 property × 50, S1, keep 2 fixed comparisons in its place.** Equivalent explicit and regex grammar spellings must produce lexers returning identical token counts, kinds and lexemes. `GenerateLexerCode` resolves two in-memory grammars, lowers each and emits runtime and lexer C#. `CompileLexer` adds a node-origin stub, compiles and loads both assemblies using Roslyn, once per pair via lazy `Lexers` (lines 145–222, 286–292). `GenMistSourceSnippet` joins 1–15 fragments. `Tokenize` invokes each lexer by reflection (lines 224–320). Full cost is **two compilation calls and 100 tokenizations**, in process. There is no Mist parse or external execution.

The boundary is Storm generation through Roslyn to the generated lexer API. The fixtures are embedded grammar variants, independent of the checkout's Mist grammar. Equivalence can miss a defect shared by both. Retain fixed token expectations for the two examples below and exercise broader equivalence below the compilation boundary.

## For the owner

- I treated the parser and the Mist source printer as distinct contracts even though both live in `Mist.Parsing`. The ten proposed examples check agreement in both directions. If the owner counts the entire syntax service as one module, those ten can be functional checks and the Tier 4 proposal drops to eight. Direct formatting rows still have a smaller input.
- I would keep a bounded performance check for 83 separately from the functional suite. The owner can choose whether the supported guarantee is a machine-specific time ceiling or a scaling limit. The present stopwatch only enforces the former.
- I assumed continued support for both embedded Storm grammar spellings in 44. If migration parity is no longer a supported contract, omit its two comparison examples.
- I counted only effective Tier 4 metadata. The 15 unclassified rows in 24 are tree-only Module candidates if the owner extends the classification pass.

## Totals and dependencies

### Buckets

The first two numeric columns give each class and all its tagged cases one home. The remaining columns apply the per-case split to the **25 mixed classes**. A class can contribute to multiple rows in “Contributing classes”. Each case and iteration is counted once.

| Bucket | Primary classes | Cases in those classes | Contributing classes | Facts | Rows | Properties | Split cases | Iterations | Checks with trials expanded |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| Module | 44 | 323 | 48 | 219 | 65 | 39 | 323 | 4,450 | 4,732 |
| Seam | 47 | 119 | 57 | 63 | 28 | 44 | 135 | 4,450 | 4,541 |
| Function exists | 9 | 115 | 19 | 75 | 10 | 10 | 95 | 1,000 | 1,085 |
| No function | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 |
| Valid behaviour | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 |
| Unclear | 0 | 0 | 2 | 4 | 0 | 0 | 4 | 0 | 4 |
| **Total** | **100** | **557** | **100 distinct** | **361** | **103** | **93** | **557** | **9,900** | **10,362** |

### Shared helpers and bases

No class inherits a test base. IDs below map to the class inventory. Counts overlap across helpers. A generator counts only the cases taking its generated inputs. A production tree accessor is local to the syntax model and introduces no new compiler stage.

| Entry or shared test helper | Classes | Tagged cases | Reach |
|---|---:|---:|---|
| `MistLexer.Lex` and `MistParser.Parse` | 96 | 511 | All except 41–44, including 97 through its fixture. |
| `MistPrettyPrinter.Print` | 54 | 184 | All S and F portions of the Mist tables, 114 and 70 cases respectively. |
| `VariadicsCompilerFixture.Parse` and `ParsedCleanly` | 1 | 1 | 97. The fixture at `Test/Mist.Tests/Helpers/VariadicsCompilerFixture.cs:11–38` collects diagnostics and the tree twice per trial. |
| `MistMultiNamespaceGenerator` | 2 | 5 | 45 (3), 46 (2). |
| `MistNewtypeGenerator` | 3 | 3 | 47, 48, 49. |
| `MistStackallocGenerator` | 2 | 3 | 67 (1), 68 (2). |
| `MistTypeGenerator` | 7 | 7 | 28, 35, 86 directly, plus 12, 19, 59, 62 through feature generators. |
| `MistAstGenerator` | 4 | 4 | 12, 19, 59, 62. The generator calls in 20 belong to its excluded Tier 2 methods. |
| `BitwiseSyntax` | 5 | 5 | Expression construction in 12, 19, 35, 59, 62, including indirect calls. |
| `MistProgramGenerator.MakeProgram` | 2 | 2 | 12 and 59 wrap generated statements in a syntax tree. |
| `MistAsExpressionGenerator`, `MistCastOperatorGenerator`, `MistPatternGenerator`, `MistPropertyGenerator` | 1 each | 1 each | 12, 19, 59, 62 respectively. |
| `MistAsyncAwaitGenerator`, `MistEnumGenerator`, `MistOwnershipGenerator` | 1 each | 2 each | 15, 30, 54 respectively. |
| `MistSubstructuralModifierGenerator`, `MistSwitchExpressionGenerator`, `MistTuplePositionalPatternGenerator` | 1 each | 2 each | 71, 72, 79 respectively. |
| `MistContextRoundTripGenerator`, `MistOwnershipV2Generator`, `MistRefParameterRoundTripGenerator`, `MistTypeAliasGenerator`, `MistVariadicsGenerator` | 1 each | 1 each | 25, 55, 64, 81, 97 respectively. |
| `StormImportResolver.Resolve`, `StormGrammar.Build`, `GrammarIRLowering.Lower` | 4 | 46 | 41–43 each have their own `FindGrammarDirectory` and `FileSystemReader` for 45 facts. 44 uses `InMemoryFileReader` for two grammars. |
| `BuildMistEmissionContext` | 2 | 42 | Local copies in 41 and 42. Only 42 validates and builds traits. |
| `LexerEmitter.Emit` | 2 | 11 | 41 and 44. Only 44 runs generated lexers. |

The rest of the generators live in the test files. Repeated helper names often mean separate implementations. These counts follow the calls, including calls through another local method.

| Local copies | Classes | Cases using them | Class IDs |
|---|---:|---:|---|
| `ParseOrFail` | 43 | 238 | 02, 04, 07, 09, 14–17, 23, 27, 30, 32, 37–40, 48, 49, 52–54, 60, 64, 65, 68, 70–73, 75, 77–79, 81, 82, 87, 89–91, 93, 95, 96, 99 |
| `ParseSource` | 25 | 173 | 03, 05, 06, 08, 10, 11, 13, 18, 22, 26, 45–47, 50, 51, 58, 63, 66, 74, 76, 84, 85, 92, 95, 98 |
| `Parse` | 7 | 72 | 01, 20, 24, 33, 34, 61, 69 |
| `TryParse` | 2 | 4 | 55, 80 |
| `GetVariableTypeRef` | 4 | 33 | 53, 87, 89, 91 |
| `PrettyPrint` | 5 | 37 | 09, 16, 17, 32, 99 |
| `AssertRoundTrip` | 2 | 11 | 46, 70 |
| `AssertRoundTripPreserved` | 3 | 19 | 77, 80, 93 |
| `Shape` | 4 | 13 | 20, 33, 34, 69 |
| `Descendants` | 6 | 57 | 20, 24, 34, 61, 69, 88 |

The shared production extensions in `Source/Mist/Generated/` read children, tokens and lists. For example, `GetElements` appears in 06, 07 and 11, `GetTypeReference` and `GetTypeReferences` in 92 and 93, and type parameter `GetName` in 81 and 86.

### No function, ranked by case count

Empty. No class requires a whole Mist program model to reach a single decision. Real grammar inputs expose consumer contracts, and the individual Storm decisions already accept a grammar IR or emission context.

### Seams to retain

The keep counts are a shared budget per boundary. Replacing a property with a fixed example means one deterministic case, with no iteration loop. The current column counts tagged cases before reduction.

| Boundary | Current | Keep | Examples |
|---|---:|---:|---|
| Mist parser tree → Mist printer, forward checks only | 3 | 1 | 24's qualified receiver with separate method arguments. Move 11's comma equivalence to a direct tree comparison. |
| Mist text → tree → printed Mist → reparsed tree, including the reverse start | 111 | 9 | 20's mixed qualified members, 33's function stack allocation with call size, 34's optional array of functions, 61's qualified prefix and guarded whole binding (two rows), 69's stampable struct with constraint, 77's mixed statements, one all-variants tree from 86 and one bracketed pack from 97. |
| Mist token grammar → Storm lexer emitter | 5 | 2 | 41's token inventory and interpolation push/pop actions. |
| Mist rules and traits → Storm AST emitter | 12 | 2 | 42's ordered argument children and method implementing the full delegate interface. Context creation already checks validation and lowering. |
| Storm AST C# → Roslyn syntax parser | 1 | 1 | 42's whole generated AST with zero C# syntax errors. |
| Mist annotated rules → Storm memoization plan | 2 | 1 | 43's named membership check. |
| Storm lexer emitter → Roslyn compilation → loaded lexer | 1 | 2 | 44's two grammar variants on a keyword beside an identifier with a comment, then escaped literals beside suffixed numbers. Compile the pair once. |
| **Total** | **135** | **18** | **Ten Mist syntax examples and eight Storm examples.** |
