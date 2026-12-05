# Ownership v3 book switch

MIST-2234 starts from `c4909b835`. The [ownership requirements](../requirements.md)
and the compiler at that revision determine what the examples show. The
24 chapter commits end at `fff25cc012d6e076b5b2c08111bbb92375822434`.

## Chapter changes

| Chapter | Mist examples | Prose |
| --- | --- | --- |
| Ownership | Rewrote `auto-derived-clone`, `cooperation-contract`, `derived-subclass-clone`, `field-provenance`, `field-type-restriction`, `iclonable`, `move-semantics`, `owned-binding`, `owned-type-full-access`, `owned`, `ownership-inference`, `this-tier-inference`, `value-types` and `with-annotation`. The change to the `Pair` declaration in `owned` also fixes the `borrowed`, `frozen` and `readonly-ref` examples that compile with it. Added `exchange-operators` and `type-patterns`. Replaced `unrestricted` with `shared-references`. Removed seven files listed below. | Introduces owned types and ordinary shared references, parameter loans, field assignment, exchange, moving and lending patterns, method access, local ownership, and cloning. Describes the restrictions at the .NET and async boundaries. |
| Drop Semantics | Rewrote `drop-elision` and `path-sensitive-drop` with explicit owned parameters and returns. | Explains who releases an owned value after a move, an exchange, a pattern or a context installation. |
| Nested Scoping | Rewrote `ownership-scopes` with an owned resource and a frozen local. | Explains when the loan ends and when the resource can change again. |
| Purity | Rewrote `owned-and-frozen`, `accessor-promises` and `promises-on-types`. | Explains why a pure function may change an ordinary object it made, and how it can read a changing owned type through a frozen loan. |
| Readonly Contexts | Rewrote `frozen-parameter` and `lent-frozen` to use owned classes. | Explains what the frozen loan guarantees for its duration and when the owner regains access. |
| Ref Parameters | Rewrote `borrowed` and `readonly-ref` to use owned classes. Added `slot-borrow`. | Explains object borrows, slot borrows, ordinary ref aliases and the rules for borrowing a copyable field. |
| Structured Context | Added `owned-context`, completed `type-keyed` and removed `compile-time-verification`, a fragment with a missing context. | Replaces the old permissions to replace a value during installation. Explains loans to readers, restoration and cleanup, and describes the missing-context error in prose. |
| Structured Concurrency | Completed `no-orphans` as a task-return example. | Explains task fields in relevant types, ownership loans that last until an await, and why a task cannot produce an owned result for multiple awaits. |
| Substructural Field Discipline | Rewrote `compatibility-matrix`, `constraint-satisfaction`, `drop-guarantee-reasoning` and `generic-constraints`. | Puts the rules for owned fields alongside the drop rules. Shows why a linear argument can fill an affine constraint and cannot fill a relevant constraint. |
| Introduction | Rewrote `ticket-desk` to track seats with a string and a count. | Explains what a linear desk can keep in its fields. |
| Results | Added `owned-payload`. | Replaces ownership claims about Result payloads with an owned union example that releases a linear ticket. |
| Newtypes | Rewrote `clonable-classes` and `self-typed-field` with fresh ordinary clone results. | Explains what each ordinary cast copies. |
| Readonly | The existing readonly examples introduce no new snippet files. | Clarifies the required owned type for `readonly owned` and the difference between a fixed shared reference and frozen data. |
| First-Class Functions | The existing capture example still applies. | Updates the capture rules for shared references, ownership loans and owned values. |
| Namespaces | Completed `global-usings` and `same-namespace` with project sidecars and support sources. | Shows the emitted tab beside each example. |
| Variables | Completed `scoping` with a declared condition. | Shows the emitted tab beside the scoping example. |
| Unknown Type | Completed `chained-checks` with a callable example. | Shows the emitted tab for the chained type tests. |
| Hello World | Replaced the five `hello-world-*` fragments with line ranges of `hello-world`. | Shows the same lines from the compiled program. |
| Installation | Added the C# tab for `installation-verify`. | Shows both tabs for the installation check. |
| Project Structure | Replaced `project-structure-using` with the import line from `using-declarations`. | Shows the import from the existing multi-file program. |
| Cast Operators | Folded the successful cast into `compile-time-resolution` and removed the `cast-ok` and `cast-error` fragments. | Explains the unavailable cast on the base type in prose. |
| Dependent Types | Completed `pattern-matching` with the existing `syntax` companion. | Shows the emitted tab for the dependent-type pattern. |
| Variadics | Moved `declaration-kinds` and `declaration-syntax` into the page under the declaration-only exception in the book policy. | Keeps the marked C# illustrations for declarations that produce no C#. |
| Stampability | Regenerated the C# tab for `generic-allocation` with the switched compiler. | The same example still teaches generic arrays and stack allocation. |
| Diagnostics | The catalog matched the compiler at the starting tip. | The catalog and text-freeze tests verify the page and diagnostic text. |

The Ownership chapter removed the following examples and retains the relevant concepts in the surrounding prose.

| Removed file | Construct and requirement |
| --- | --- |
| `field-restoration.mist` | Moving one field and later restoring it. Requirements 9.1 and 15.1 remove partial moves. |
| `partial-move.mist` | Moving a field and continuing to use its siblings. Requirements 9.1 and 15.1 replace this with exchange. |
| `jagged-ownership.mist` | Choosing owned fields on an ordinary class. Requirements 1.6 and 15.1 remove owned values in ordinary fields. |
| `owned-field-declaration.mist` | An explicit owned field on an ordinary class. Requirements 1.6 and 15.1. |
| `non-owned-readonly.mist` | An ordinary instance held as `owned`. Requirements 1.4, 3 and 15.1 remove this binding and its old access rules. |
| `re-lend.mist` | An unused incomplete fragment. The valid concept remains in Ref Parameters. Requirements 7.5 and 21.3 describe relending. |
| `use-after-move.mist` | An unused example deliberately illustrating a refusal. The compiled move example shows the move and the text explains the refusal. Requirement 9.3 retains moves of locals and parameters. |

The unpaired files in the other chapters were verified according to the book
policy. A support source participates in its parent compilation. Display
fragments now come from a checked example, complete programs have generated
tabs, and the variadic declaration illustrations use the explicit policy
exception.

## Where the compiler and the requirements disagree

No disagreement was found in the chapter examples and runtime probes checked here.
The first draft of the task return example hit `MIST0297` because a synchronous
`var` initializer gets the already awaited result. Giving the local its
explicit `Task<int>` type makes it hold the task as described in the same
chapter.

## Verification

The starting revision and the book checkpoint both passed the same filtered
test run. This covers 44 SnippetEmitter cases, five catalog cases and two
text-freeze cases. The existing tests use Tier 1 for decisions, Tier 2 for
output-kind inference and Tier 3 for file and tool behavior. Both builds
reported zero warnings and zero errors.

```sh
/usr/sbin/taskpolicy -a tools/test-ledger/run.sh Test/Mist.Tests \
  --filter 'FullyQualifiedName~Mist.Tests.Tools.Snippet|FullyQualifiedName~DiagnosticCatalogTests|FullyQualifiedName~TextFreezeTests'
```

- Starting ledger. `TestResults/ledger/20261204-190509`. 51 passed, none failed.
- Book checkpoint ledger. `TestResults/ledger/20261204-193311`. 51 passed, none failed.

### Regeneration by chapter

Each row used this command with the named directory as its selector. Each
invocation had a 180-second limit that stops its process group. The tool
compiles the example with its declared project imports and support files,
then validates the emitted C# with Roslyn.

```sh
/usr/sbin/taskpolicy -a dotnet run --no-build --project tools/SnippetEmitter -- --jobs 1 book/snippets/<chapter>
```

The `getting-started` run selected the root-level files explicitly so the
`getting-started/top-level-statements` run could handle its own folder.
The initial command selected only `hello-world.mist`. The final command
selected `hello-world.mist` and `installation-verify.mist`.

The entries give the tool's **updated / unchanged / failed** counts.
An unchanged input with a passing result uses the starting revision's
evidence. Changes to book text do not enter snippet compilation.
Full logs, including the commands and initial diagnostics, are under
`TestResults/book-switch`.

| Chapter under `book/snippets` | Starting revision | Book checkpoint | Checkpoint log directory |
| --- | ---: | ---: | --- |
| `advanced/attributes` | 0 / 4 / 0 | 0 / 4 / 0 | `base` |
| `advanced/default-keyword` | 0 / 14 / 0 | 0 / 14 / 0 | `base` |
| `advanced/dotnet-interop` | 0 / 15 / 0 | 0 / 15 / 0 | `base` |
| `advanced/drop-semantics` | 0 / 8 / 2 | 0 / 10 / 0 | `initial-edits` |
| `advanced/nested-scoping` | 0 / 5 / 1 | 1 / 5 / 0 | `initial-edits` |
| `advanced/ownership` | 0 / 5 / 19 | 16 / 5 / 0 | `initial-edits` |
| `advanced/purity` | 0 / 4 / 3 | 1 / 6 / 0 | `initial-edits` |
| `advanced/readonly-contexts` | 0 / 4 / 2 | 0 / 6 / 0 | `initial-edits` |
| `advanced/ref-parameters` | 0 / 2 / 2 | 1 / 4 / 0 | `initial-edits` |
| `advanced/stack-only-spans` | 0 / 2 / 0 | 0 / 2 / 0 | `base` |
| `advanced/structured-concurrency` | 0 / 9 / 0 | 1 / 9 / 0 | `remaining` |
| `advanced/structured-context` | 0 / 9 / 0 | 2 / 9 / 0 | `initial-edits` |
| `advanced/substructural-field-discipline` | 0 / 0 / 4 | 3 / 1 / 0 | `initial-edits` |
| `advanced/unknown-type` | 0 / 6 / 0 | 1 / 6 / 0 | `initial-edits` |
| `basics/array-literals` | 0 / 7 / 0 | 0 / 7 / 0 | `base` |
| `basics/compound-assignment` | 0 / 6 / 0 | 0 / 6 / 0 | `base` |
| `basics/control-flow` | 0 / 7 / 0 | 0 / 7 / 0 | `base` |
| `basics/functions` | 0 / 7 / 0 | 0 / 7 / 0 | `base` |
| `basics/indexes-and-ranges` | 0 / 8 / 0 | 0 / 8 / 0 | `base` |
| `basics/intrinsic-types` | 0 / 10 / 0 | 0 / 10 / 0 | `base` |
| `basics/namespaces` | 0 / 7 / 0 | 2 / 7 / 0 | `initial-edits` |
| `basics/regex-type` | 0 / 4 / 0 | 0 / 4 / 0 | `base` |
| `basics/tuples` | 0 / 5 / 0 | 0 / 5 / 0 | `base` |
| `basics/variables` | 0 / 5 / 0 | 1 / 5 / 0 | `remaining` |
| `basics/void-type` | 0 / 7 / 0 | 0 / 7 / 0 | `base` |
| `functions/first-class-functions` | 0 / 13 / 0 | 0 / 13 / 0 | `base` |
| `getting-started` | 0 / 1 / 0 | 1 / 1 / 0 | `remaining` |
| `getting-started/top-level-statements` | 0 / 4 / 0 | 0 / 4 / 0 | `base` |
| `introduction` | 0 / 1 / 1 | 1 / 1 / 0 | `remaining` |
| `object-model/abstract-types` | 0 / 12 / 0 | 0 / 12 / 0 | `base` |
| `object-model/anonymous-types` | 0 / 5 / 0 | 0 / 5 / 0 | `base` |
| `object-model/classes` | 0 / 8 / 0 | 0 / 8 / 0 | `base` |
| `object-model/enums` | 0 / 9 / 0 | 0 / 9 / 0 | `base` |
| `object-model/extension-methods` | 0 / 4 / 0 | 0 / 4 / 0 | `base` |
| `object-model/inheritance` | 0 / 3 / 0 | 0 / 3 / 0 | `base` |
| `object-model/method-overloading` | 0 / 4 / 0 | 0 / 4 / 0 | `base` |
| `object-model/properties` | 0 / 7 / 0 | 0 / 7 / 0 | `base` |
| `object-model/structs` | 0 / 5 / 0 | 0 / 5 / 0 | `base` |
| `object-model/target-typed-new` | 0 / 3 / 0 | 0 / 3 / 0 | `base` |
| `standard-library/results` | 0 / 2 / 0 | 1 / 2 / 0 | `remaining` |
| `type-system/accessibility` | 0 / 8 / 0 | 0 / 8 / 0 | `base` |
| `type-system/as-operator` | 0 / 9 / 0 | 0 / 9 / 0 | `base` |
| `type-system/associated-types` | 0 / 7 / 0 | 0 / 7 / 0 | `base` |
| `type-system/cast-operators` | 0 / 6 / 0 | 1 / 5 / 0 | `remaining` |
| `type-system/definite-assignment` | 0 / 4 / 0 | 0 / 4 / 0 | `base` |
| `type-system/dependent-types` | 0 / 13 / 0 | 1 / 13 / 0 | `remaining` |
| `type-system/generic-constraints` | 0 / 12 / 0 | 0 / 12 / 0 | `base` |
| `type-system/generics` | 0 / 9 / 0 | 0 / 9 / 0 | `base` |
| `type-system/list-slice-patterns` | 0 / 6 / 0 | 0 / 6 / 0 | `base` |
| `type-system/newtypes` | 0 / 9 / 2 | 1 / 10 / 0 | `remaining` |
| `type-system/optional-types` | 0 / 5 / 0 | 0 / 5 / 0 | `base` |
| `type-system/pattern-matching` | 0 / 11 / 0 | 0 / 11 / 0 | `base` |
| `type-system/refinement-types` | 0 / 18 / 0 | 0 / 18 / 0 | `base` |
| `type-system/stampability` | 1 / 2 / 0 | 0 / 3 / 0 | `recheck` |
| `type-system/switch-expressions` | 0 / 9 / 0 | 0 / 9 / 0 | `base` |
| `type-system/type-aliases` | 0 / 4 / 0 | 0 / 4 / 0 | `base` |
| `type-system/type-unions` | 0 / 9 / 0 | 0 / 9 / 0 | `base` |
| `type-system/variadics` | 0 / 9 / 0 | 0 / 9 / 0 | `remaining` |
| `updates/2026-10-28` | 0 / 1 / 0 | 0 / 1 / 0 | `base` |

The initial paired sweep compiled 429 examples in 59
chapter folders and found 36 failures. The book checkpoint
compiled 437 examples in those folders with zero failures.
A tab marked updated was generated by the recorded command and committed
from that output.

### Starting snippet failures

- `advanced/drop-semantics` — `drop-elision.mist`, `path-sensitive-drop.mist`.
- `advanced/nested-scoping` — `ownership-scopes.mist`.
- `advanced/ownership` — `auto-derived-clone.mist`, `borrowed.mist`, `cooperation-contract.mist`, `derived-subclass-clone.mist`, `field-provenance.mist`, `field-restoration.mist`, `frozen.mist`, `iclonable.mist`, `jagged-ownership.mist`, `move-semantics.mist`, `non-owned-readonly.mist`, `owned-binding.mist`, `owned-field-declaration.mist`, `owned.mist`, `partial-move.mist`, `readonly-ref.mist`, `this-tier-inference.mist`, `value-types.mist`, `with-annotation.mist`.
- `advanced/purity` — `accessor-promises.mist`, `owned-and-frozen.mist`, `promises-on-types.mist`.
- `advanced/readonly-contexts` — `frozen-parameter.mist`, `lent-frozen.mist`.
- `advanced/ref-parameters` — `borrowed.mist`, `readonly-ref.mist`.
- `advanced/substructural-field-discipline` — `compatibility-matrix.mist`, `constraint-satisfaction.mist`, `drop-guarantee-reasoning.mist`, `generic-constraints.mist`.
- `introduction` — `ticket-desk.mist`.
- `type-system/newtypes` — `clonable-classes.mist`, `self-typed-field.mist`.

The files without tabs at the starting revision were also probed from
scratch with temporary twins. Fourteen of the 21 probes failed.

- Ownership. `re-lend` and `use-after-move`.
- Structured Context. `compile-time-verification` and `type-keyed`.
- Unknown Type. `chained-checks`.
- Namespaces. `global-usings` and `same-namespace`.
- Variables. `scoping`.
- Getting Started. `hello-world-class`, `hello-world-main` and `project-structure-using`.
- Cast Operators. `cast-error` and `cast-ok`.
- Dependent Types. `pattern-matching`.

The namespace support sources compiled with their parent example. The declaration-only variadic files
compiled without emitting their declared types. For these files the
SnippetEmitter fallback chose Standard's `DivisionError.cs`, which does
not illustrate the declarations. The book keeps the marked illustrations.
See the `base-unpaired` logs and `base-unpaired.tsv`.

### Runtime and book checks

The CLI ran the focused examples with `dotnet Source/Mist.CLI/bin/Debug/net10.0/osx-arm64/mist.dll run <scratch-project> --quiet`
under `/usr/sbin/taskpolicy -a` and a 120-second process-group limit.
The log records the concrete project path for each run.

- `TestResults/book-switch/runtime-early.log`. 16 programs exited 0.

- `TestResults/book-switch/runtime-late.log`. 10 programs exited 0.

The exchange example popped 3 then 2, retired page 1 while installing page 2,
and swapped 10 and 20. The moving pattern kept seat 13 after the loan changed
it. The slot borrow printed session 108 in the caller and session 2 in the
desk. The ticket desk closed with 2 reservations, and the owned union example
released seat 12 once. Eleven programs matched their expected output line
for line. The static check resolved 863 include targets and counted
437 standalone examples with nonempty tabs and five support files compiled
with their parents. See `TestResults/book-switch/output-check.txt` and
`TestResults/book-switch/book-check.txt`.

```sh
git grep -niE 'partial[ -]mov|binding-level ownership|jagged ownership|cooperation contract|non[- ]owned types appear readonly|MIST_OWN_THIS_TIER_INSUFFICIENT|unrestricted' -- book/src ':!book/src/reference/diagnostics.md'
```

The only match is the dated array release note in `book/src/updates/2026-10-28.md`,
where “unrestricted” describes an array with no drop discipline. The current
chapters describe ordinary objects as shared references. Generated diagnostics
are covered by the catalog and text-freeze tests.
