# Parser recovery for partial declarations

MIST-1161 specifies recovery in the standard Mist parser. It takes up the
[compiler architecture's parser recovery deferral](../mist-compiler-architecture/requirements.md#non-goals-deferred-to-later-refactor-pass)
for the boundaries below. Stage 3 can return syntax for inspection after a
syntax error, while compilation still requires error-free input. Razor is
one consumer of that syntax.

## R1. Preserve surrounding syntax

1. With a clean token stream, the parser shall retain a recognized enclosing
   declaration and independently parsed siblings on either side of a damaged
   item when it can establish their boundaries. The covered lists are
   compilation-unit items, block- and file-scoped namespace items, type and
   extension members, and statements in a brace-delimited block. This covers
   native and translated source.
2. A recognized named local declaration with a missing or malformed initializer
   shall retain its actual name when the grammar establishes the declaration
   prefix through `=` and an initializer boundary. When the parser cannot
   establish that prefix, it shall represent the damaged item without claiming
   any name tokens within it.
3. Every skipped token shall belong to an explicitly damaged region. Nodes shall
   retain source spans and origin. Missing syntax shall use a zero-width
   insertion location. Recovery shall preserve valid syntax, trivia and source
   mapping, including the existing lexer-error gate.

## R2. Synchronize and make progress

1. Recovery shall respect enclosing braces and balanced nested delimiters.
   A nested semicolon, newline or identifier alone shall never establish a
   sibling boundary. A boundary belonging to an enclosing list shall remain
   available to its owner.
2. Each recovery step shall advance through at least one real token, transfer
   control to a strictly enclosing frame, or terminate at end of file.
   Strict parsing, recovery and syntax validation at the compilation-unit
   entry shall use host call-stack space independent of source nesting.
   Nesting alone shall neither reject valid syntax nor prevent a parse result
   for malformed syntax. At EOF, a chain of recognized bodies that lack
   closing delimiters shall return the retained tree with one missing-close
   marker per open body and share one EOF MIST0122 when truncation is their
   only failure. The parser shall not retry the same failed recovery state.

## R3. Report independent syntax errors

1. Each committed damaged region shall have at most one primary parser
   diagnostic. The parser shall report a later independent region after
   successfully resuming. Nested failures and obligatory closes caused by the
   same failure shall share its diagnostic. Speculative failures shall never
   produce occurrences.
2. MIST0122 shall report a recovered generic syntax failure at its offending
   token or insertion point. MIST0123 shall remain the fallback for a terminal
   unconsumed suffix without a primary diagnostic for that failure. A recovered
   unit shall emit no MIST0123 merely because it contains error nodes.
3. The parser shall preserve MIST0124–MIST0126 and MIST0128 where their
   existing conditions apply. MIST0127 shall report default bodies on direct
   abstract property and indexer slots, including damaged bodies whose slot
   and body opener are confirmed. Every initializer on a direct abstract
   property slot shall be refused before program model construction with one
   MIST0127 at the initializer's `=`, including `= x => x`, `= (x) => x` and
   `= 1`. A slot such as `int P { get; }` remains valid. A field initializer's
   lambda arrow shall produce no MIST0127. A syntactically complete field in
   an abstract type shall still be refused by the existing MIST0335 rule.
   A more specific error shall own the damaged region it accounts for, and any
   independent occurrence shall still be reported.
   The namespace token normalization that enables parsing shall continue to
   work.

## R4. Keep partial syntax at the syntax boundary

1. The parser shall return partial syntax and its diagnostics to syntax
   consumers that explicitly accept an incomplete tree. The driver shall
   refuse compilation with front-end errors before building the program model.
   Partial syntax shall never enter binding, program analysis, emission or
   the clean standard-library AST cache.
2. Recovery markers shall represent compile-time syntax damage. The Mist
   `Result` model and the explicit `System.Exception.Catch` runtime boundary
   retain their existing contracts. The parser shall use ordinary control and
   diagnostic data to represent malformed input, including in a self-hosted
   compiler.

## R5. Report both independently decidable Razor errors

1. Under [Razor Requirements 4 and 12](../razor-components/requirements.md), a
   single compilation of a component with `var __k = 1;` beside `i++` shall
   report one *Reserved identifier* (MIST0472) at `__k` and one syntax error
   at the invalid statement in the original `.razor` file. This applies in
   `@code` and in a markup code block. Diagnostic collection shall complete
   before refusing the component.
2. With `var __k = ;`, when the name and the initializer boundary are
   established under R1.2, the same compilation shall report MIST0472 at
   `__k` and a syntax error at the missing initializer. Synthesized names,
   references and names inside opaque skipped regions shall produce no
   MIST0472.
3. Syntax alone shall produce only its syntax diagnostic. A reserved declaration
   alone shall produce only MIST0472. A clean control shall compile, and the
   existing nested-namespace refusal in `@code` shall keep its Razor diagnostic
   at the namespace name.
