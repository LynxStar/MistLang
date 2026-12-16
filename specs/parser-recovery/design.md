# Parser recovery design

## D1. Put recovery at grammar-owned boundaries

The [architecture requirements](../mist-compiler-architecture/requirements.md)
defer parser recovery and retain lexer recovery. The
[architecture design](../mist-compiler-architecture/design.md) preserves the
stage boundaries for that later work. This design extends Stage 3 for partial
declarations and blocks. It uses the ordered alternatives and ownership of the
[current grammar](../../Source/Mist/Grammar/Mist.storm) as the source of truth.

The pinned Storm emitter uses backtracking PEG rules. Optional groups,
repetitions and ordered alternatives restore their cursor, error state and
diagnostic bag on failure. A failed inner statement can therefore end the
statement repetition and fail the enclosing closing-brace check. At the unit
level `CompilationUnit` can succeed with an empty list or with only its
`using` prefix. `MistParser` detects the unconsumed suffix through
`LastPosition` and points MIST0123 at its first token.

| Approach | Effect on this grammar |
| --- | --- |
| Opt-in Storm recovery annotations | The generated parser can recover inside a recognized list and reuse the grammar, cursor, memoization, token spans and trivia. This requires extending Storm's grammar reader, IR and generation, and proving that unannotated consumers retain strict behavior. |
| Mist layer over the current Storm entry points | A wrapper can retry a top-level fragment, but the public entries reset parser state and expose the end cursor of the attempted rule. Retaining a method inside a class would require the wrapper to rediscover grammar boundaries, synthesize wrapper input or reassemble generated node types. That duplicates grammar decisions and complicates trivia and offsets. |

Use opt-in Storm annotations for recovery sites and their separator, exit and
commit rules. Keep the generic mechanism in Storm and the Mist boundary
configuration, error-node variants and diagnostic policy in Mist. Use strict
parsing for unannotated grammars and standalone fragment entries by default.
Enable the configured recovery for the compilation-unit entry. Strict
completion there requires the cursor to reach EOF. Try the ordinary
alternatives before selecting a repair. A strict, complete success
outranks recovery in the same choice. After failure, enter the recovery path
only through an alternative whose annotated prefix established its role. A
recovered child may contribute to a successful container once the grammar
establishes its header and enters a configured list. For example, the method production
owns `Block` after recognizing its callable header. A call-like expression
never becomes a declaration just because the method alternative advanced
farther during speculation.

Record failures separately from emitted diagnostics. At a list boundary,
retain only failure information from that item's normal consuming alternatives.
The farthest viable failure within the selected item gives the location, with
grammar order breaking ties. Exclude failed predicates, optional and repetition
probes that merely test for a normal end, and alternatives discarded by a strict
success. A recognized prefix can commit the structure even when a nested list
contains errors. If the selected strict parse accepted a shorter expression prefix
before the statement failed, the first unexpected token after that prefix is a
usable anchor. Commit recovery and its diagnostic with the chosen parse branch.
Rollback also discards its damage records. Memoized results must distinguish
strict attempts from recovery in a particular enclosing boundary. Memo hits
reuse syntax and failure data without admitting a second diagnostic. Leaving
an annotated list in strict mode skips the recovery machinery.

## D2. Synchronization and progress

Synchronize on default-channel tokens. Keep the original tokens and source
buffer for spans and trivia. The current list owner sets the admissible entry
and exit rules.

| List owner | Restart at the owner's delimiter depth | Exit |
| --- | --- | --- |
| Compilation unit | A same-depth semicolon after a damaged item, a skipped balanced body, or a grammar-confirmed next top-level item | EOF |
| Block namespace | A same-depth semicolon, a skipped balanced body, or a grammar-confirmed namespace item | Its `}` or EOF |
| File-scoped namespace | The same restart rules as a block namespace | EOF, or the first grammar-confirmed item that belongs to the enclosing unit and cannot start a namespace item |
| Type or extension body | A same-depth semicolon, a skipped balanced member body, or a header recognized by the applicable member rule | Its `}` or EOF |
| Statement block | A same-depth semicolon, a skipped balanced body, or a grammar-confirmed statement start | Its `}` or EOF |

Consume a recovery semicolon with the damaged item. A balanced skipped body
can end the region when the next token begins a new item or closes the owner.
Leave a restart token and any enclosing delimiter unread for the next
production. Restart without a separator only when the expected list grammar
establishes a new item, using a complete simple form or an unambiguous header
through its body opener. An identifier-led expression can supply a restart only at an established
item boundary. If two lists could own an
item, honor the innermost established list. For instance, a nested type in a
class can be a class member.

Scan parentheses, brackets and braces by token kind, including the contexts
provided by the lexer for literal contents. Use the grammar for angle brackets,
which also appear in comparisons. Skip matched nested pairs as a unit. A
`for` header's semicolons remain inside its parentheses, and a brace in a
nested body cannot close the current list. A real closer owned by the current
frame has priority over an unmatched opener in the damaged fragment. When no
sibling can be established, stop at the owner's closer or EOF. Missing
statement delimiters inside arbitrary expressions, ambiguous declaration
headers, and repair within parameter, argument, enum or switch-arm lists do
not get independent recovery rules in this design. The enclosing list handles
the whole damaged item in those cases.

Keep a monotonically advancing recovery cursor over real tokens. Each
recovery iteration advances it, returns to a strictly enclosing frame with the
boundary token unread, or finishes at EOF. Restart requires either a consumed
item or a changed frame. Process a failed candidate at most once per
cursor and boundary context. Reuse delimiter matching and skip balanced
regions as units rather than rescanning their interiors at each enclosing
frame. Recovery adds at most one primary for each committed region with
consumed tokens, with a single terminal primary at EOF for a chain of
missing closes. This bounds added diagnostics by the real token count plus
one. Keep synchronization iterative. Its additional state is bounded by the token
stream and active grammar frames.

For the opted-in compilation-unit entry, Storm generates a dispatcher over
explicit frames from the same grammar IR. Use it from the first strict
attempt, including lookahead and restart probes, through recovery and
unwinding. A rule invocation pushes a frame with its continuation, entry
cursor and branch checkpoint. Completion or failure pops that frame and
returns its outcome to the dispatcher. Build nodes as frames complete.
The dispatcher owns all rule transitions. Keep the existing
strict path for unannotated consumers and standalone fragment entries.

For a fixed grammar, there is at most one live invocation per rule and entry
cursor on a branch, which bounds outstanding rule frames by the number of
rules times the number of cursor positions, including EOF. Reject recursive
cycles and repetitions that can advance without consuming input when
generating the dispatcher. A repair that inserts missing syntax returns to
its owner or closes the frame. Another iteration of the same list requires
token progress. Reuse completed strict outcomes, including failures, across
restart probes and recovery of the enclosing items. Keep recovery decisions
keyed by cursor and boundary context as above. This prevents a truncated
nested chain from being parsed from scratch at every enclosing body.

The host-stack bound is constant with source depth. The explicit frames can
grow with the input, so there is no grammar nesting cutoff or diagnostic for
exceeding a fixed depth. A balanced nested chain completes normally. At EOF,
finish a truncated recognized chain from its innermost frame out, attach a
zero-width missing-close marker to each open body, and return the partial
unit at EOF with one MIST0122 for the missing closes. Use iterative walks
for Mist's origin assignment and parser validation and for the Razor name
check that reads this tree. Preserve the existing traversal order.

## D3. Represent what was actually parsed

Use explicit syntax variants for a damaged top-level item, namespace item,
member and statement, in the corresponding list element types. Each
carries the skipped token interval and its source range. Keep enclosing
syntax nodes whose headers and body openers parsed. Record missing closers
on the owning nodes as zero-width recovery markers, including one per
unclosed recognized frame when EOF closes several frames. Link their damage
to the same primary when a single suffix caused them. An opaque damaged item
has no declaration children.

Use a separate error expression for a damaged initializer in a named
ordinary local declaration. Try the normal declaration first. Recover the
initializer when the declaration grammar has recognized its prefix, real
name and `=`, and the boundary can be established. In `var __k = ;` it is a
zero-width error expression at the semicolon. The declaration owns the
semicolon. The name remains a real identifier token, while the expression
has no inferred type or value. Use the enclosing list's opaque variant
where the prefix itself is ambiguous or required header tokens are missing.
The first design does not salvage names from damaged parameters,
deconstruction targets or member signatures.

Keep token ownership disjoint across adjacent spans. A skipped interval
excludes an unread delimiter and an insertion contributes zero width. Keep
hidden tokens in source order and attach them once. Assign the existing
`ParsedOrigin` over the returned tree before AST validators run. Syntax
consumers can distinguish recognized declarations with damaged descendants
from opaque nodes, which expose source information for diagnostics only.

| Consumer | Visibility |
| --- | --- |
| Lexer and parser entry | The lexer keeps its diagnostic and token contract. The driver continues to skip parsing a unit with lexical errors. The parser returns the partial root and reports errors through its parse-result and diagnostic-bag contract. |
| Parser validation and Stage 3.5 translation | May inspect partial syntax explicitly. Checks use recognized nodes and real tokens, and skip opaque regions and missing names. |
| Driver, project catalog and standard-library cache | Keep the existing clean-AST admission gate. Recovered syntax used for diagnostics never becomes a compilation unit's semantic AST or a reusable clean cache entry. |
| Stage 4, Stage 5 and Stage 6 | The existing front-end error gate refuses the compilation before Stage 4. Later stages have no recovery syntax to handle. The existing policy for errors from an already built program model continues to apply. |

## D4. Diagnostic selection and token scans

For each damaged region prefer a specific Mist diagnostic that explains the
failure, then the committed Storm expectation mapped to MIST0122. If Storm
has no useful expectation for the region, use MIST0122 with the offending
token and the expected syntactic category from the current list. Anchor the occurrence at that token or zero-width insertion, within the
damaged region. Emit MIST0123 at the first unconsumed
token only when the parser cannot continue and the terminal suffix has no
diagnostic accounting for that stop. A committed Storm syntax diagnostic
for that terminal failure accounts for it. Use existing descriptors, severity,
source origins and append-order collection from the
[diagnostics specification](../diagnostics/requirements.md#requirement-9-collection-identity-and-order).
Select among candidates before admitting occurrences. The parser's traversal
determines its emission order.

Link generic candidates and specific diagnoses to the recovered region or the
recognized syntax they describe. Suppress cascades inside one region, including
closer expectations raised while unwinding it. The next failed item at an
independently established boundary gets its own region. Multiple compatibility findings with independent token evidence can
still be reported within a skipped interval.
An exact syntax validation result on a retained node is independent when
recovery did not consume or invent the tokens it examines. Independent Razor
names are likewise preserved, even within a declaration with a damaged
initializer.

| Current MistParser handling | Recovery handling |
| --- | --- |
| `DetectStackallocSizeErrors`, MIST0124 | Recognize the two [stack-only types Requirement 3](../stack-only-types/requirements.md) failures in the selected `stackalloc` candidate. Report at `stackalloc` and account for the damaged region without creating a normal stack allocation node. A missing element type gets generic syntax handling. Keep the focused classifier for opaque regions until it is covered by the contextual rule. Remove the whole-stream scan only after checking parity for missing-size, empty-size and sized expressions, including ones deeper in damaged input. |
| `DetectRemovedInterfaceKeyword` and `DetectRemovedTraitKeyword`, MIST0125/0126 | Each currently matches every default-channel identifier with the removed spelling, including identifiers in a tree that otherwise parses. Preserve that compatibility rule and its messages under [abstract type unification Requirements 1 and 7](../abstract-type-unification/requirements.md). Associate occurrences in damaged declarations with their region so they replace its generic primary. Keep the compatibility check across opaque regions. Changing the behavior for names spelled `interface` or `trait` would require a separate language decision. |
| `DetectPropertyDefaultInAbstract`, MIST0127 | Replace the broad brace scan with the direct-member check below. |
| `ValidateAccessModifierCombinations`, MIST0128 | Retain the AST rule. Inspect only modifier lists actually parsed. |
| `ReclassifyKeywordsInQualifiedNames` | Keep input normalization ahead of the parse, with positions and channels intact. It enables valid qualified names and has no role in deciding where to resume. |

The shared `MemberDeclaration` grammar distinguishes properties, indexers
and fields. The [abstract type contract](../abstract-type-unification/requirements.md)
admits instance indexer slots under Requirement 1 and reserves defaults for
methods under Requirements 13 and 15. Validate each direct property and
indexer from its parsed production. Use the immediate containing type, so a
nested concrete type can have a property body and a nested abstract type is
checked in its own right. Slot-only accessors and default methods remain valid.

In `PropertyDeclaration`, the block property's optional initializer follows
the accessor block as `EQUAL Expression SEMICOLON`. Preserve the real `=` from
that production in the Mist validation input. A confirmed initializer on a
direct abstract property requires one parser-stage MIST0127 at that `=`,
regardless of expression form or whether the expression parses. The owner
approved rejecting every such initializer. This changes acceptance for forms
the parser currently allows through and `PropertyBuilder` discards.

If the member also has a forbidden accessor body, the initializer takes
precedence for the member's single MIST0127. For a member with a forbidden
body alone, anchor MIST0127 at the opening accessor brace for a block property
or indexer with a block or expression accessor body, or at the property's `=>`
for an expression-bodied property.

For a damaged member, let the committed recovery branch nominate MIST0127 when
the grammar has established the direct property or indexer and consumed the
real forbidden body opener or the property's initializer `=`. Use the same
anchor as for a complete member. The diagnostic owns the damage it explains,
including a generic expectation for an absent or malformed initializer
expression. Keep the enclosing list's ordinary recovery and any independent
diagnostics. When the failed production cannot confirm this structure, use
generic syntax recovery. The front-end error gate refuses a unit with MIST0127
before program model construction.

The current scan also reports MIST0127 on the lambda arrow of a direct field
initializer. Remove that occurrence. A complete field stays a field in syntax
and reaches the existing `AbstractTypeBuilder` refusal, MIST0335, at the
member declaration. This corrects the diagnostic while preserving the abstract
type's existing field restriction. Retire the scan after the body and plain-slot
controls confirm parity and the initializer and field controls confirm their
specified diagnostic changes.

## D5. Collect Razor diagnostics at the translated-source boundary

[Razor Requirement 12](../razor-components/requirements.md#requirement-12-diagnostics)
requires mapped locations and collection before stopping. On the baseline,
`ReservedIdentifiers.Refuse` returns early when its parse bag has errors.
Even dropping that guard would leave no declaration in the backtracked
tree. In addition, `RazorComponentTranslator.Translate` can refuse the unit
before `TranslationStage` admits the parser diagnostics. Both issues matter
when two diagnostics apply.

Make the final translated text available to Stage 3.5 for diagnostic
inspection with a Razor syntax check and its source map. Stage 3.5 runs
lexing and parsing of that text once at its canonical translated identity.
Run the Razor check on the returned syntax, including recognized nodes in
a partial tree. Gather the parse bag, any returned parse diagnostics and
the Razor check's diagnostics once, then decide whether to install the clean
compilation AST. Carry the syntax check with the translation result so the
driver can call it through the translation contract without depending on
Razor. A translator refusal can still supply text for diagnostic inspection
if it has a reliable mapping and syntax-checkable output. A markup failure
that prevents such translation keeps its own diagnostic path.

Read declaration names from known grammar nodes. Require each name token's
entire span to map verbatim into the component's original source. Apply
the existing directive exclusions, and ignore generated and skipped names.
A recovered local's real name is eligible even when its initializer is an
error expression. The diagnostic for `i++` maps to the invalid statement,
and the reservation diagnostic maps independently to `__k`. The syntax
failure still blocks the compilation AST and emission. When preparation
already diagnosed a construct, pass its claimed source range to the
translated parse as context for choosing diagnostic candidates.
A generic parser candidate for the same construct is covered by that Razor
occurrence. Make the ownership choice before admission, using mapped ranges
with source identity. Independent failures outside that construct still get
their own occurrences. The existing `namespace Inner { }` refusal at
`Inner` is the control. `CodeBlockMembers` uses a separate synthetic class
during preparation and keeps its own nested-namespace detection. Its
temporary diagnostics never enter the final bag.

## D6. Keep runtime failure and bootstrap contracts separate

The owner requested design after CLR error interop landed. The assigned
`razor-components` baseline `50e7d23e68476903bb456142e564938192794def`
includes the completed MIST-1048 [Results and foreign failure boundaries
specification](../exceptions/requirements.md) at `2b8283f2613ca1e00adde3c88a5a65b7eb410f86`.
The variadic Catch implementation and task method-group adaptation landed on
`origin/main` in `2087139d971cc1b494ffd5e703be40b53ffe41c1` and
`0611d65d811ac76453dc69e0966d3089c3423105`. The destination contains the
decision spec. The implementation commits are upstream references for the
runtime boundary.

| Kind of failure | Representation and owner |
| --- | --- |
| Invalid source syntax | Recovery markers and fixed compiler diagnostics, owned by parsing and used by syntax consumers. |
| Failure resolving valid syntax | ProgramModel placeholders such as `ErrorType` and `ErrorExpression`, with semantic diagnostics. |
| Ordinary failure of a running Mist program | A declared `Result<T, E>` under the existing propagation rules. |
| Foreign failure of a running operation | Raw exceptions retain CLR behavior. Explicit `System.Exception.Catch` protects the selected invocation and, for the task adapter, protected completion. It preserves the original covered exception, including cancellation, in the error alternative. |

For a self-hosted Mist compiler, port the explicit frames, cursor movement,
branch rollback, damage records and diagnostics as deterministic data and
control flow over the token stream. A syntax error is an expected outcome of
parsing source and needs no exception, arbitrary CLR adapter or program-level
Result payload. Explicit conversion at filesystem and other foreign boundaries
follows MIST-1048 and the MIST-1049 boundary inventory. Route unexpected compiler
failures through the internal failure path. Keep the recovery declarations portable
and free of C# callbacks. Storm's hand-written bootstrap reader and generator
are the first consumers of the new annotations. A future self-hosted Storm
reader and generator will need the same metadata and recovery invariants
before enabling the annotations. This design leaves the order of those
bootstrap projects as specified by the architecture.
