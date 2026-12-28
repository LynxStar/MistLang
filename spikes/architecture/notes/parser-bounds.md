# Parser recovery boundaries

## Size and qualified names

The grammar and the size scan had two definitions of an element type. Only
`ElementTypeRef` defines it now. The size check reads the end returned by that
production, replacing `SkipElementType`, `SkipBalancedAngles` and the 15-kind
primitive table. It reports at the original keyword. A bare `func` or an
unfinished generic name still leaves the error to the parser. Requirements
3.4 and 3.5 of `stack-only-types` cover absent and empty sizes.

The two walks over qualified names and the 23 exclusions become one pass.
Storm numbers token kinds in the order of the grammar imports. Only the
`keywords.storm` group before the first operator-file token is eligible for
conversion. Hidden tokens keep their kind and channel. The original stream is
returned to the caller. `QualifiedIdentifier` still decides where the name ends
and whether its dots and segments are legal.

## Abstract members and type arguments

| Reader | Before | Now |
| --- | --- | --- |
| Compilation unit and trials | Four sites read Storm's last or farthest position after a call | One adapter, `Grammar.Read`, captures both positions with the node. `ReadAt` returns positions in the caller's token stream. Later trials cannot move the compilation unit's failure point. |
| Abstract property defaults | Eight scanning helpers inferred member roles, including a four-keyword table and a parenthesis counter for types | Direct members come from the tree or a `MemberDeclaration` trial after backtracking. Property nodes supply the arrow or brace. Accessors supply their expression or block. The fallback asks `AttributeList`, `TypeReference` and `TypeKeyword` for boundaries. |
| Incomplete constructions and fields | A backward name recognizer repeated the dotted-name rule | `QualifiedIdentifier` finds the name ending at the angle. A `Primary` or `FieldDeclaration` trial tests its role. |
| Incomplete parameter declarations | Four separate tail dispatches, including `with`, `where` and constructor chains | The repaired compilation unit validates the entire declaration. A single depth walk serves angle candidates, parameter lists and prefix ends. Indexers still require a complete `IndexerBody`. |
| Ambiguous and split comparisons | `RecoveringTypeArgumentList` identified expression spans, and a repaired tree proved the enclosing role | The same productions run through the adapter. The comparison keeps its operators and the candidate spans on its origin. `Use<n + 1>(2)` raises no parser error. |

A walk of successful property nodes alone loses both MIST0127 diagnostics in
`abstract A { (int, int) Pair { get => ; } int P => 1; }`. Recovery resumes at
the next direct member. It also preserves the existing treatment of non-property
markers. For example, `abstract A { int fieldName = x => 1; }` still reports
MIST0127 at the arrow. A property-only filter would silently drop that finding.

The angle trials still mark one candidate close, replace the recovered
expressions in a private stream, and close unfinished scopes. The resulting
grammar nodes distinguish a declaration from a call even when the next
declaration is broken. The three enclosing expression lists (arguments, arrays
and tuples) still supply their own sibling order.

## CLI probes

Each of these projects under `spikes/architecture/programs` contains one line. The built CLI exits 1 with empty stdout in all six runs.

| Project | Before | After |
| --- | --- | --- |
| StackallocNestedType | MIST0124 at 1,9 | MIST0298 at 1,20 for undeclared `A<>`. The size is accepted. |
| StackallocEmptyTupleSize | MIST0123 at 1,31 | MIST0124 at 1,9 followed by the same MIST0123 at 1,31 |
| NumericNamespace | MIST0108 for a missing entry point | MIST0123 at 1,11 on `42` |

## Tests and state

Tier 2 uses hand-built token streams. Of 16 primitive and unknown rows, one
primitive and the separate unknown alternative remain. The other 14 covered
only the deleted table. Six new cases cover the three probes, keyword segments,
a qualified construction before a later error and a broken tuple property
followed by another default. The 29 existing type-argument recovery cases move
from Tier 1 to Tier 2 because their decisions call generated parser rules.
No changes at higher tiers.

No fields or settable properties assigned outside initialization were added.
No owner documents, baselines or Storm sources changed.

## For the owner

Storm exposes token kinds in declaration order without an import membership
query. A generated token-group predicate would remove the dependence on the
boundary between the keyword and operator imports.

Removing the angle substitutions would need a Storm entry point that bounds
an expression at a chosen delimiter and returns the role and span of a failed
alternative through backtracking. A successful PEG tree drops that information.

Should an indexer body in an abstract type count as a default? In
`abstract-type-unification`, Requirement 13.3 names a "property signature"
and says "Only methods can have defaults." The clarification to Requirement 1
distinguishes "a property or an indexer". Today the first member below gets
MIST0127 and the second does not. The argument-bearing attribute changes the
scan. Both decisions are preserved pending a language decision.

```mist
abstract A {
    int this[int i] { get => 1; }
    [Foo(1)] int this[string i] { get => 1; }
}
```
