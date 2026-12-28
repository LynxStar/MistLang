# Special calls

The survey counted **13 selections in five functions across five files**.
All five now make **zero** decisions from an owner or member spelling.
`CallAdaptations.Choose` classifies each closed target once in
`Representation.Choose`. The existing `OperationInputs` walk supplies the
`MethodKey` for discovery. That key identifies the declaration, owner and
closing. Its entry in `Representation.Signatures` carries the adaptation
alongside the emitted types and passing information. Renaming a signature
preserves the choice.

The classifier checks the declaring type or extension block, its assembly
kind and the signature. Standard's universal extensions have bodies, so
they are identified independently of supplied members. A matching name in
a project or reference gives no special behavior. A supplied instance
`ToString` returning text can also come from CLR metadata. The check uses
the runtime result type while preserving the signature's nullability.

| Reader | What it uses |
| --- | --- |
| `TreeBuilder.OperationValue` (3 selections) | Sends calls to `InvokeMember`. Explicit regex construction and the `Pattern` getter read their own signatures. The getter adaptation applies only to that property. |
| `TreeBuilder.InvokeMember` (3) | Reads the signature for runtime type, universal formatting or hashing, regex matching, identity clone, task combination and receiver formatting. The actual receiver still determines whether it can be boxed. |
| `TreeBuilder.AdaptText` (4 in `StandardCall`) | Applies invariant casing, a culture argument, console value formatting or the sort wrapper to the constructed call. The shared culture helper still restores the saved culture in a finally block. |
| `TreeBuilder.RegexCall` (2) | Uses the full-match choice to anchor exactly once. Both forms evaluate the receiver and input once. |
| `TaskStorage.Combine` (1) | Unwraps the winner when requested. The closed parameter and result storage still distinguish resultless tasks, where one evaluation supplies both the wait and the length of the unit array. |

Regex literals and casts have no selected constructor. Lowering carries
compilation and pattern text as conversion kinds, using the existing
single value input of a conversion. Ordinary and optional interpolation
share the choice of text conversion. No second traversal or method-name
table is needed.

## Scope and tests

This is a restructuring with no language corrections, new probe projects
or deferred readers. No owner document, sample, baseline or Storm source
changed.

| Tier | Added cases | Removed cases | Coverage |
| --- | ---: | ---: | --- |
| 1 | 11 | 0 | Assembly and extension identity, declaration versus emitted name, overload and getter selection, nullable text and the promised task result |
| 2 through 6 | 0 | 0 | Existing coverage retained |

Two existing Tier 1 task storage cases supply the adaptation on their
hand-built signatures. They still check the resulting call and evaluation
count.

No new field or settable property is assigned after construction.
`CsSignature.Adaptation` is init-only. There are no thread-static,
thread-local or async-local fields in `Source/Mist`. The `AsyncLocal`
string in `TreeBuilder.Contexts` names a type in emitted C#.

## Verification

The built CLI on `d743b6b4a` and the same base with this restructuring
gave identical exit codes, stdout and stderr for all 473 projects. The
three libraries used `build`. I also ran `mist test` on `Testing`. Both
runs passed all five cases with empty stderr. Only the external runner's
restore and test timings changed in its stdout.

| Projects | Count | Exit codes on both builds |
| --- | ---: | --- |
| Samples | 125 | 121 exited 0 and four without a standalone entry point kept MIST0108 and exit 1 |
| Staged programs | 293 | 250 exited 0, 41 exited 1, `ChosenExit` exited 7 and `ConstructorThatThrows` exited 134 |
| Staged facts with the CLR receiver fixture | 39 | 14 exited 0 and 25 exited 1 |
| Architecture programs | 16 | Six exited 0 and ten exited 1 |

Both `AllFeaturesV2` runs printed the 112,314-byte baseline with empty
stderr. All 1,343 generated C# files matched by relative path and byte
content (2,288,619 bytes). The focused ledger passed 431 cases and the
initial full ledger passed 29,056. The solution built with zero warnings
on SDK 10.0.113 and the solution format check passed.

## For the owner

None.
