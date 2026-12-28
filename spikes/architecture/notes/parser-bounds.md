# Parser recovery boundaries

## Size and qualified names

The grammar and the size scan had two definitions of an element type. Only
`ElementTypeRef` defines it now. The size check reads the end returned by that
production, replacing `SkipElementType`, `SkipBalancedAngles` and the 15-kind
primitive table. It reports at the original keyword. A bare `func` or an
unfinished generic name still leaves the error to the parser. Requirements
3.4–5 of `stack-only-types` cover absent and empty sizes.

The two walks over qualified names and the 23 exclusions become one pass.
Storm numbers token kinds in the order of the grammar imports. Only the
`keywords.storm` group before the first operator-file token is eligible for
conversion. Hidden tokens keep their kind and channel. The original stream is
returned to the caller. `QualifiedIdentifier` still decides where the name ends
and whether its dots and segments are legal.

`Grammar.Read` captures the result and both positions together. In particular,
a later trial cannot move the compilation unit's failure point.

## CLI probes

Each project under `spikes/architecture/programs` contains the single line in
the task. The built CLI exits 1 with empty stdout in all six runs.

| Project | Before | After |
| --- | --- | --- |
| StackallocNestedType | MIST0124 at 1,9 | MIST0298 at 1,20 for undeclared `A<>`. The size is accepted. |
| StackallocEmptyTupleSize | MIST0123 at 1,31 | MIST0124 at 1,9 followed by the same MIST0123 at 1,31 |
| NumericNamespace | MIST0108 for a missing entry point | MIST0123 at 1,11 on `42` |

## Tests and state

Tier 2 uses hand-built token streams. Of 16 primitive and unknown rows, retain
one primitive and the separate unknown alternative. The other 14 covered only
the deleted table. Add four cases for the three probes and keyword segments.
No changes at other tiers.

No fields or settable properties assigned outside initialization were added.
No owner documents, baselines or Storm sources changed.

## For the owner

Storm exposes token kinds in declaration order without an import membership
query. A generated token-group predicate would remove the dependence on the
boundary between the keyword and operator imports.
