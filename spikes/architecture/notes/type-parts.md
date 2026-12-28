# Visiting and rebuilding type parts

MIST-4696 implements model proposal 3. At `911735199`, eight functions in
four files enumerated type shapes independently. The eight readers now use
one traversal in [TypeParts](../../../Source/Mist/ProgramModel/Construction/Binding/TypeParts.cs).
Its single dispatch pairs each child role with the code that rebuilds its
parent. The readers select roles and supply their own decision at a node.

The structural roles are type and dependent arguments, the enclosing
construction, union constituents, tuple elements, function inputs and the
result. A search stops at its first match. A rewrite visits each occurrence
and copies a child list only on the first change. Unchanged branches keep
their identity. Tracking the current path by reference breaks cycles while
allowing the same object in two positions to be rewritten in both.

## Readers

| Reader | What it reads or changes |
| --- | --- |
| `TypeParameterOccurrences.Collect` | Structure, alias targets, refined bases, lifted domains, pack elements and spread operands. An indexed parameter contributes its pack. A bare member or enum contributes its own parameters and those of its enclosing declarations. |
| `TypeParameterOccurrences.BearsUnknown` | Structure except dependent arguments, plus alias targets and refined bases. Parameter ordinals identify dependent positions. An unknown length leaves the element type known. |
| `TypeParameterOccurrences.BearsCapture` | Structure, alias targets, refined bases and pack elements. Only captures accepted by the supplied predicate count. |
| `TypeArgumentInference.Mentions` | Parameter identity through structure, qualifications, refined bases and spread operands. |
| `CaptureScope.Mentions` | Capture identity in structural positions. |
| `CaptureScope.Without` | Replaces captures made in the departing body in those same positions. Keeps tuple labels, function purity and unrelated captures. |
| `ReturnLengths.Holds` | A parameter value reachable through arguments and union constituents. |
| `ReturnLengths.Replace` | Closes those positions with the existing per-call capture map. Enclosing constructions stay intact. |

## Boundaries

No language correction or new program. The visibility differences above
are preserved. Alias targets belong to declarations and are search-only.
The interner can reuse a lifted value with a changed domain while keeping
its normalized representation. Pack expansion and deferred substitution
remain in `TypeSubstitution.Apply`. Runtime dependent values requirements
1.6 and 8.10 still govern escaping captures and returned lengths.

## Tests and state

Three Tier 1 cases cover a cyclic alias leading to a bare nested declaration,
qualification versus alias visibility in inference, and pack element versus
domain visibility in capture listing. Three Tier 2 cases exercise the
interner with repeated enclosing types in a pure function returning a named
tuple, a qualified spread in a pack, and return length closure beside an
unchanged owner. No tests were removed or moved. No tests were added at
other tiers.

Fields or settable properties added with writes after initialization: none.
No thread-static, thread-local or async-local field exists in the compiler.
The emitted `AsyncLocal` reference in `TreeBuilder.Contexts.cs` is unchanged.
No owner document, Storm source or baseline changed.

## CLI comparisons

The built .NET 10 CLI gave matching exit codes and byte-identical stdout
and stderr for all 472 projects on `911735199` with and without the
traversal change. All three libraries also built with empty output.
Both `AllFeaturesV2` runs matched the 112,314-byte baseline. Both
`mist test` runs on `Testing` passed five cases. Only restore time
(138 and 145 ms) and duration (13 and 14 ms) differed in the runner output.

| Projects | Count | Exit codes on both builds |
| --- | ---: | --- |
| Samples | 125 | 118 succeeded, three libraries reported MIST0450 and four projects without an entry point reported MIST0108 |
| Staged programs | 293 | 250 exited 0, 41 exited 1, one exited 7 and one exited 134 |
| Staged facts | 39 | 14 exited 0 and 25 exited 1 |
| Architecture programs | 15 | Five exited 0 and ten exited 1 |

A second comparison on `409b4a060` covered all 16 architecture probes
after the context contract change. All matched again, including the
successful `PureQualifiedSlotContext` and the new refusal
`PureQualifiedSlotContextMismatch`. Together the runs covered 473
distinct projects.

## For the owner

No decisions needed. The visibility boundaries in the table are intentional
compatibility choices for this refactor. For example, only inference enters
a qualification, and tracking a capture inside a pack for interning does
not make it eligible for replacement on leaving a body.
