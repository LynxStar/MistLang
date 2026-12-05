# Ownership v3 book switch

MIST-2234 starts from `c4909b835`. The [ownership requirements](../requirements.md)
and the compiler at that revision determine what the examples show. The
first 24 chapter commits end at `fff25cc012d6e076b5b2c08111bbb92375822434`.
The review corrections span seven chapter commits from `79a27f221`
through `2f9d4a2dbd93a9ba48918cf5ef9fa49c94ee7c2b`.
The latest review corrections are `b92ee49f165aa1c9a220f3143c926594fb07ce07`
and `ab27c6b3d10bd532b6bc72b35e574282527f01ee`.

## Chapter changes

| Chapter | Mist examples | Prose |
| --- | --- | --- |
| Ownership | Rewrote `auto-derived-clone`, `cooperation-contract`, `derived-subclass-clone`, `field-provenance`, `field-type-restriction`, `iclonable`, `move-semantics`, `owned-binding`, `owned-type-full-access`, `owned`, `ownership-inference`, `this-tier-inference`, `value-types` and `with-annotation`. The change to the `Pair` declaration in `owned` also fixes the `borrowed`, `frozen` and `readonly-ref` examples that compile with it. Added `exchange-operators` and `type-patterns`. Replaced `unrestricted` with `shared-references`. Removed seven files listed below. | Introduces owned types and shared references, loans, exchange, type patterns, method access, local ownership, and cloning. Names `s.Current` in the field assignment example and notes the limits of struct borrows and temporary patterns. Describes the restrictions at the .NET and async boundaries. |
| Drop Semantics | Rewrote `drop-elision` and `path-sensitive-drop` with explicit owned parameters and returns. | Explains who releases an owned value after a move, an exchange, a pattern or a context installation. Distinguishes explicit drops, ordinary scope cleanup and cleanup under `with`, including for union members. |
| Nested Scoping | Rewrote `ownership-scopes` with an owned resource and a frozen local. | Explains when the loan ends and when the resource can change again. Clarifies which locals get automatic cleanup at ordinary scope exit. |
| Purity | Rewrote `owned-and-frozen`, `accessor-promises` and `promises-on-types`. | Explains why a pure function may change an ordinary object it made, and how it can read a changing owned type through a frozen loan. |
| Readonly Contexts | Rewrote `frozen-parameter` and `lent-frozen` to use owned classes. | Explains what the frozen loan guarantees for its duration and when the owner regains access. |
| Ref Parameters | Rewrote `borrowed` and `readonly-ref` to use owned classes. Added `slot-borrow`. | Explains object and slot borrows, the C# `ref readonly` and `in` shown in the tab, and bare `ref` for ordinary types and copyable values. Covers the restriction on copyable fields in calls that return by reference under Requirement 9.4, and the current limit on declaring a readonly ref return in Mist. |
| Structured Context | Added `owned-context`, completed `type-keyed` and removed `compile-time-verification`, a fragment with a missing context. | Replaces the old permissions to replace a value during installation. Explains loans to readers, restoration and cleanup, and describes the missing-context error in prose. |
| Structured Concurrency | Completed `no-orphans` as a task-return example. Added `await-value-task` with its generated C# tab. | Covers relevant fields in the opening summary and explicitly typed task capture in the sync comparison. Explains ownership loans that last until an await. The opening summary, await section and multi-await discussion now cover the linear `ValueTask<T>`, which is consumed by the await and can carry an owned result under Requirements 5.4 and 9.5. |
| Substructural Field Discipline | Rewrote `compatibility-matrix`, `constraint-satisfaction`, `drop-guarantee-reasoning` and `generic-constraints`. Added a linear box using `where T : owned` to `generic-constraints` and regenerated its C# tab. | Puts the rules for owned fields alongside the drop rules and compares the types each generic constraint accepts. |
| Introduction | Rewrote `ticket-desk` to track seats with a string and a count. | Explains what a linear desk can keep in its fields. |
| Results | Added `owned-payload`. | Replaces ownership claims about Result payloads with an owned union example that releases a linear ticket. |
| Newtypes | Rewrote `clonable-classes` and `self-typed-field` with fresh ordinary clone results. | Explains what each ordinary cast copies. |
| Readonly | The existing readonly examples introduce no new snippet files. | Clarifies the required owned type for `readonly owned` and the difference between a fixed shared reference and frozen data. |
| First-Class Functions | The existing capture example still applies. | Updates the capture rules for shared references, ownership loans and owned values. Explains that a `readonly ref` alias of a function variable grants no ownership. |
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

The first two programs compile and exit successfully on the switched
compiler. Their stdout differs from the requirements. The corresponding
Ownership sections state the expected behavior and note the limitations.
The third program is refused. Ref Parameters notes that limitation.

### Borrowing an owned struct shares its owned field

Ownership v3 Requirement 7.1 says of a borrowed struct that “it passes a
copy, which is a clone.” The copy should own a separate `Part`, so the
program should print `1`. It prints `2`. The generated C# passes a struct
copy into `Change`, with the same `Part` in both copies.

```mist
using Standard;

public owned class Part
{
    public int Value;
    public Part(int value) { this.Value = value; }
}

public owned struct Kit
{
    public Part Inner;
    public Kit(owned Part inner) { this.Inner = inner; }
}

public class Program
{
    public static void Change(borrowed Kit kit) { kit.Inner.Value = 2; }

    public static void Main()
    {
        var original = new Kit(new Part(1));
        Change(original);
        Console.WriteLine(original.Inner.Value);
    }
}
```

### A temporary linear union loses its drop after a type match

Ownership v3 Requirement 10.2 says that for a temporary owned value “the
pattern variable SHALL be its owner.” Requirement 21.8 says that when a
scope exits, “what it declared ends in reverse order of declaration.”
Requirement 19.1 includes “the end of a scope, for a linear or relevant
member” in the drop rules for unions. The match below should print `1`
followed by `released` when `t` goes out of scope. It prints only `1`.

```mist
using Standard;

public linear class Ticket
{
    public int Seat;
    public Ticket(int seat) { this.Seat = seat; }
    public void Drop() { Console.WriteLine("released"); }
}

public class Program
{
    public static owned Ticket | string Get() { return new Ticket(1); }

    public static void Main()
    {
        if (Get() is Ticket t) { Console.WriteLine(t.Seat); }
    }
}
```

The rework session reproduced these cases with the Mist CLI. The projects
and logs are in `TestResults/book-rework/probes/borrowed-composite` and
`TestResults/book-rework/probes/temporary-pattern-drop`.

### Mist class methods cannot declare a readonly ref return

[Ref Parameters Requirement 4.2](../../ref-parameters/requirements.md)
requires either spelling to be recognized as “a ref-readonly return modifier.”
Requirement 4.4 permits a storage location that outlives the call, such as
the static field below. The program should print `42`. Both spellings
are refused with `MIST0009`, which describes an ambiguity on struct
methods even though `Program` is a class.

```mist
using Standard;

public class Program
{
    public static int Shared = 42;

    public static readonly ref int View() { return ref Shared; }

    public static void Main()
    {
        readonly ref int view = View();
        Console.WriteLine(view);
    }
}
```

Both variants and their CLI logs are under
`TestResults/book-final-rework/probes/mist-readonly-ref-static-field` and
`TestResults/book-final-rework/probes/mist-ref-readonly-static-field`.
The bare `ref` control printed `42`. The book's .NET `readonly ref`
example printed `first=10, copied=1`.

## Verification

The starting revision and the recorded book checkpoints passed the same filtered
test run. This covers 44 SnippetEmitter cases, five catalog cases and two
text-freeze cases. The existing tests use Tier 1 for decisions, Tier 2 for
output-kind inference and Tier 3 for file and tool behavior. All builds
reported zero warnings and zero errors.

```sh
/usr/sbin/taskpolicy -a tools/test-ledger/run.sh Test/Mist.Tests \
  --filter 'FullyQualifiedName~Mist.Tests.Tools.Snippet|FullyQualifiedName~DiagnosticCatalogTests|FullyQualifiedName~TextFreezeTests'
```

- Starting ledger. `TestResults/ledger/20261204-190509`. 51 passed, none failed.
- Book checkpoint ledger. `TestResults/ledger/20261204-193311`. 51 passed, none failed.
- Rework starting ledger at `79a27f221`. `TestResults/ledger/20261204-194414`. 51 passed, none failed.
- Rework final ledger at `2f9d4a2db`. `TestResults/ledger/20261204-194729`. 51 passed, none failed.
- Latest rework starting ledger at `7c62caa3`. `TestResults/ledger/20261204-195854`. 51 passed, none failed.
- Latest rework final ledger at `ab27c6b3d`. `TestResults/ledger/20261204-200329`. 51 passed, none failed.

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

The rework changed only `generic-constraints.mist` and its tab under
`book/snippets/`. Running the command above for
`book/snippets/advanced/substructural-field-discipline` produced
**1 updated / 3 unchanged / 0 failed**. A second pass produced
**0 updated / 4 unchanged / 0 failed**. The logs are
`TestResults/book-rework/substructural-field-discipline.log` and
`TestResults/book-rework/substructural-field-discipline-match.log`.

The other 433 pairs in 58 folders reuse passing results in the table.
The snippet inputs and the compiler and tool trees match `79a27f221`
for that scope. Review also independently regenerated 148 of those pairs
across 19 folders with no differences. The review's per-folder counts
are in `TestResults/book-review/sweep.tsv` in session
`259c362c-9b17-40fa-a8f8-d93ea19de878`.

The latest rework ran the same SnippetEmitter command for these folders.
Each invocation used `--jobs 1` and a 180-second process-group limit.

| Chapter under `book/snippets` | Updated / unchanged / failed | Log under `TestResults/book-final-rework` |
| --- | --- | --- |
| `advanced/structured-concurrency` | 1 / 10 / 0 | `concurrency-generate.log` |
| `advanced/structured-concurrency` | 0 / 11 / 0 | `concurrency-compare.log` |
| `advanced/ref-parameters` | 0 / 5 / 0 | `ref-parameters.log` |

All 438 pairs are covered. The latest runs cover 16 pairs. The other 422
reuse passing runs for identical snippet, compiler and tool inputs. The
independent review at `7c62caa3` accounts for 137 pairs. The starting
sweep at `c4909b835` accounts for 285. The exact prior logs by folder
are listed in `TestResults/book-final-rework/reused-sweep.tsv`.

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

In rework, seven CLI probes exited 0 under a 120-second process-group
limit. The affine probe printed one `released` from the explicit drop.
The typed task capture and the copyable field passed by `ref` each
printed `42`. The function variable's `readonly ref` alias printed `2`.
The revised generic example printed `Boxed resource created`,
`OwnedBox<T>.Drop()`, `LinearBox<T>.Drop()` and `FileHandle(42).Drop()`
in that order. The other two probes are documented above. See the command
and output in each `runtime.log` under `TestResults/book-rework/probes/`.
The rework include audit resolved all 863 targets again. Its output is
in `TestResults/book-rework/book-check.log`.

The latest rework ran each Mist CLI probe separately under the same
120-second process-group limit. The new example and the variant that
returns an owned value each printed `42`. A second await of the
linear task was refused with `MIST0227`. A call that changes a copyable
field through `ref` printed `42`. Ref-returning calls with that field
as a `ref` argument, a `readonly ref` argument or the receiver were
refused with `MIST0615`. The two Ownership runtime disagreements again
printed `2` and `1`, respectively. The probe projects and logs are in
`TestResults/book-final-rework/probes`.

The latest include audit resolved 865 targets and found five support files
with parent snippets. See `TestResults/book-final-rework/include-audit.log`.
The host had neither `mdbook` nor `mdbook-tabs`, so site rendering was
outside this check.

```sh
git grep -niE 'partial[ -]mov|binding-level ownership|jagged ownership|cooperation contract|non[- ]owned types appear readonly|MIST_OWN_THIS_TIER_INSUFFICIENT|unrestricted' -- book/src ':!book/src/reference/diagnostics.md'
```

The only match is the dated array release note in `book/src/updates/2026-10-28.md`,
where “unrestricted” describes an array with no drop discipline. The current
chapters describe ordinary objects as shared references. Generated diagnostics
are covered by the catalog and text-freeze tests.
