# Parser recovery delivery and verification

This is the implementation and verification sequence for the design.
Carbonek records assignments and execution. MIST-1161 delivers this design, its requirements and the verification sequence.

## Implementation sequence

| Task | Requirements and design | Verification |
| --- | --- | --- |
| T1. Add opt-in Storm metadata and generate the dispatcher and transactional list recovery. | R1.1, R2 and R3.1. D1–D2. | Test metadata validation, including rejection of zero-consumption cycles, and synchronization and progress decisions in isolation with hand-built token sequences (Tier 1). Test the generated parser over hand-built tokens for a small fixture grammar generated at build time (Tier 2). Cover strict success after a failed alternative, rollback from a discarded recovery, memo reuse with no duplicate diagnostic, delimiter ownership, unmatched openers, EOF and consecutive malformed items. Compare opted-in and unannotated entry points. Verify the dispatcher bound as described below. |
| T2. Add the Mist recovery sites, AST variants and parse-result contract. | R1–R2 and R4.1. D1–D3. | Feed Mist parsing a hand-built token stream (Tier 2). Prove prefix preservation, parent and sibling retention, the initializer placeholder and opaque fallback, correct token and trivia ownership, and progress for the native cases below. Exercise a long token list at the recovery decision tier and both balanced and truncated deep inputs at the parser tier. |
| T3. Integrate parser diagnostic ownership and verify the scan replacements. | R3. D4. | Test diagnostic selection and anchors with explicit failure and location data (Tier 1). Test Mist parsing and validation over built token streams (Tier 2). Cover the scan cases below, retained modifiers, independent errors after resuming, and one EOF primary. Drive an unconsumed-suffix outcome directly into diagnostic selection to pin the MIST0123 fallback and its suppression when the suffix already has a primary. For the property controls, assert the single `=`-anchored MIST0127, precedence over a forbidden accessor body, suppression within the damaged initializer, and acceptance of the plain slot and the concrete control. Reuse the clean-AST gate check with a supplied MIST0127 and a model-construction spy to confirm early refusal. Use the manual CLI controls to verify the abstract property refusals and existing MIST0335 field refusal before removing the MIST0127 scan. |
| T4. Wire partial syntax to Stage 3.5 checks and keep the compiler's clean-AST gate. | R4.1 and R5. D3–D5. | Test Razor name selection with hand-built syntax and origin segments (Tier 2), including a deeply nested declaration, names in complete declarations, a retained local name beside an error expression, generated names, references, and opaque spans. Test the Stage 3.5 collection seam with bounded real Mist parsing for one mixed `@code` case and one mixed markup case (Tier 4), supplying the translated source and mapping at that seam. Assert both original spans, one occurrence of each descriptor, and absence of a compilation AST. Prove both refusal paths using supplied outcomes and stage spies (Tier 2). Reuse the existing clean Razor sample and compiler gate coverage. |
| T5. Check compatibility and bootstrap contracts. | R1.3 and R4.2. D1, D3 and D6. | Run the existing Storm consumer suite for grammars without recovery annotations and the existing `AllFeaturesV2` stdout baseline for valid programs. Review stage dependencies and portable metadata against the architecture and MIST-1048, including foreign IO responsibility and the order of bootstrap dependencies. Retain or rerun existing CLR Catch proofs where those implementation commits are present. |

Tag new runnable tests with exactly one tier. Keep lexer/parser composition
out of tests of individual synchronization or selection rules. The two
Stage 3.5 seam cases prove that real parser failures, restored names and
source maps are admitted together. Exercise the remaining Razor decision
matrix with hand-built stage inputs. Reuse or migrate the existing Razor
rows when they assert the same invariant. Use the existing full-system
orchestrator for compatibility, with no additional system test.

For T1, use a fixture with nested bodies and exercise two input depths on
both strict success and strict failure followed by recovery. Inspect dispatcher
transitions to verify that advancing a child or resuming its parent stays in
one dispatch loop while the explicit frame depth grows. Verify that recovery
reuses failed strict outcomes across the truncated chain. For T2, construct
the balanced and truncated Mist token streams below at 128 and 10,000 inner
blocks, covering the range where the old parser returned and where it aborted.
Assert the cursor, root, retained block count, origins and diagnostics using
iterative inspection. Include nested expressions in the fixture to exercise
rule recursion outside list synchronization.

## Baseline and acceptance probes

The current observations below were verified at the assigned baseline
`9c98e9b7d0d93901ecbff7ce91ad37ec927a085f`, whose compiler sources match
`razor-components` at `50e7d23e68476903bb456142e564938192794def`, with Storm pinned at
`86dfd33895ba15ec7a3187e00340b236e666ab19`. The expected results describe
the implementation specified here. Native observations came from the
`MistLexer` and `MistParser` entry points, inspecting the root, default-channel
cursor and both diagnostic outlets. Razor observations came from separate
`mist build --verbose` runs over minimal projects with the ASP.NET Core
framework reference. Abstract member build controls used separate minimal
Mist libraries.

### Native parser controls

| Input | Current result | Expected result |
| --- | --- | --- |
| `class C { void Go() { var __k = 1; i++ } }` alone and with `using System;` on the preceding line | No type item. The prefixed version keeps its one using. MIST0123 at the class opener on line 1 or 2. | Keep `C`, `Go`, `__k` and the optional using. One MIST0122 within `i++`. Ordinary Mist permits the name in this syntax. |
| `class C { void Go() { var first = 1; i++; var next = 2; var bad = ; var last = 3; } int sibling; } class Tail {}` | No items. MIST0123 at the first class. | Keep both types, `Go`, `sibling` and the recognized locals including `bad`. Report two independent MIST0122 occurrences at `i++` and the missing initializer. |
| `class C { int broken = ; int sibling; } class Tail {}` and `namespace N { class C { int broken = ; int sibling; } class Tail {} }` | No items. MIST0123 at the class or namespace opener. | Keep the containing declarations, the field `sibling` and the type `Tail`. One MIST0122 for the malformed field and an opaque member in `C`. |
| File-scoped `namespace N;` followed by `class C { int broken = ; int sibling; } class Tail {}` | One empty namespace item. MIST0123 at the first class. | Keep both types in the namespace and retain `sibling`. One MIST0122 for the malformed field. |
| `extension (int value) { int Bad() { var wrong = ; } int Good() { return 1; } } class Tail {}` | No items. MIST0123 at `extension`. | Keep the extension, both methods and `Tail`. One MIST0122 at the missing initializer. |
| `var bad = ;` followed by `class Tail {}` | No items. MIST0123 at `var`. | Keep `Tail` and the recognized top-level declaration with a missing initializer. One MIST0122. |
| `class C { void Go() { for (var i = ; i < 2; i = i + 1) { var inner = 0; } var next = 1; } }` | No items. MIST0123 at `class`. | One damaged statement and one MIST0122, with `next` visible. The two header semicolons and the skipped body's `inner` cannot become siblings. |
| EOF after `class C { void Go() { var k = 1;` | No items. MIST0123 at `class`. | Keep `C`, `Go`, and `k` with two missing closers and one EOF MIST0122. |
| A backtick as the only token inside `Go` in `class C { void Go() { } }` | MIST0120; the probe skips parsing after lex failure. | Same lexer diagnostic and refusal, with no parser cascade. |
| `using System;` followed by `class C { void Go() { var i = 0; var k = 1; i = i + 1; } }` and `using Some.Namespace.type.Foo;` followed by `class C {}` | Each consumes all tokens with one using and one type and no diagnostics. | Same syntax and diagnostics, including the keyword segment in the qualified name. |

### Nesting controls

Use `class C { void Go() {` followed by *n* opening braces. The balanced
control appends *n* + 2 closing braces. The truncated control ends immediately
after the last opener. Baseline runs used separate parser probe processes to
observe the abort.

| Input | Current result | Expected result |
| --- | --- | --- |
| Balanced, 128, 1,000 and 10,000 inner blocks | Returns a root with zero diagnostics at 128 and 1,000. Aborts with stack overflow at 10,000 after clean lexing. | Strict parse consumes all input and returns `C`, `Go` and all inner blocks with zero diagnostics at every tested depth. |
| Truncated, 128, 1,000 and 10,000 inner blocks | Returns a root with one diagnostic at 128 and 1,000. Aborts with stack overflow at 10,000 after clean lexing. | Return `C`, `Go` and all inner blocks at EOF, with one zero-width missing-close marker per open body (*n* + 2), all sharing one EOF MIST0122. |

### Diagnostic controls

| Input | Current result | Expected result |
| --- | --- | --- |
| `var a = stackalloc int;`, `var b = stackalloc int[];` and `var c = stackalloc int[1];` in one method, plus a separate method with only the sized declaration | Mixed case produces two MIST0124 occurrences and MIST0123. Sized case parses cleanly. | Two MIST0124 occurrences only in the mixed case. Neither damaged expression produces a normal stack allocation node. The sized form parses cleanly in both cases. |
| `interface OldI {}` then `trait OldT {}` then `class Tail {}` | MIST0125, MIST0126 and MIST0123. Tail is lost. | MIST0125 and MIST0126 once each, with `Tail` retained. |
| `var interface = 1; var trait = 2;` in a method | The tree consumes all tokens. The compatibility scans report MIST0125 and MIST0126. | Preserve both diagnostics and their real token locations. |
| An abstract type with `int P { get => 1; }`, `int Q { get; }` and `int F() { return 1; }`. Separate forms with `int P => 1;` and `int Q { get { return 1; } }`. A clean type with only a slot and a default method. | Parses to EOF. Reports one and two MIST0127 occurrences respectively on the types with forbidden bodies. Slot and method controls have no diagnostic. | Preserve the same occurrences and their source anchors without reporting on clean controls. |
| `abstract A { int this[int i] { get => i; } }` and the same indexer with `get { return i; }` or `get;` | All parse to EOF. The two implemented accessors each produce MIST0127 at `(1,30)`, the opening accessor brace. The slot-only form is clean. | Preserve both refusals and the clean slot control. |
| `abstract A { int this[int i] { get => ; } int P { get; } }` | Loses `A`. MIST0127 at `(1,30)` plus MIST0123 at `(1,1)`. | Retain `A` and slot `P`. Report MIST0127 alone at `(1,30)` for the confirmed forbidden indexer body. |
| `abstract A { class C { int P => 1; } abstract B { int P => 1; } }` | Parses to EOF. MIST0127 at `(1,57)`, on the arrow of `B.P` only. | Preserve that single occurrence. |
| `abstract A { int P { get; } = x => x; }` | Parses to EOF. The build reports MIST0127 at the lambda arrow `(1,33)` and emits no C#. | One MIST0127 at `=` `(1,29)`. Refuse before program model construction. |
| `abstract A { int P { get; } = (x) => x; }` and `abstract A { int P { get; } = 1; }` | Both parse to EOF and build without diagnostics. Both emit the same C# as the plain slot. | One MIST0127 at `=` `(1,29)` for each. Refuse before program model construction. This acceptance change is intentional. |
| `abstract A { int P { get; } }` and `class C { int P { get; } = 1; }` | Both parse to EOF and build without diagnostics. | Both continue to build without diagnostics. |
| `abstract A { int P { get; } = ; int Q { get; } }` | Loses `A` and reports MIST0123 at `(1,1)`. | Retain `A` and slot `Q`. One MIST0127 at `=` `(1,29)` owns the damaged initializer. |
| `abstract A { int P { get => 1; } = 2; }` | Parses to EOF and reports MIST0127 at the opening accessor brace `(1,20)`. | One MIST0127 at `=` `(1,34)`, with no second occurrence for the accessor body. |
| `abstract A { Func<int, int> f = x => x; }` and `abstract A { int f = 1; }` | Both parse to EOF. The lambda case produces MIST0127 at `(1,35)`. Only the non-lambda field reaches the existing MIST0335 refusal. | Both parse as fields without parser diagnostics. A manual `mist build --verbose` of each, with `using System;` before the lambda case, reports MIST0335 at the field declaration, with no MIST0127 or generated C# for that refused program. |
| `class C { public private int member; }` | Parses to EOF and emits MIST0128. | Preserve that AST validation and its descriptor. |

For each refused abstract property control, build in a fresh project and
check that the diagnostic is singular, has the specified source anchor and
leaves no generated C# for the unit.

### Razor controls

The `@code` shape is `@code { private void Go() { var __k = 1; i++ } }`
with the method header on line 2 and the two statements on lines 3 and 4.
The markup shape is `@{ var __k = 1; i++ }` with the two statements on
lines 2 and 3. Use a separate line for each statement in the probes to
make the original locations distinguishable.

| Input in `Probe.razor` | Current compile result | Expected compile result |
| --- | --- | --- |
| Mixed `@code` and mixed markup shapes | Both fail with MIST0123 only, mapped to `(1,1)` from the generated class at `(4,1)`. | Both fail with MIST0472 at `__k` and MIST0122 within `i++`. |
| `@code` shape with only `var __k = ;` | Fails with the same MIST0123 alone. | MIST0472 at the recognized name and MIST0122 at the initializer insertion point before `;`. |
| `@code` mixed shape with `k` replacing `__k` | Fails with the same MIST0123 alone. | MIST0122 alone at the invalid statement. |
| `@code` shape with only `var __k = 1;` | Fails with MIST0472 only at `(3,13)`. | Same. |
| `<p>Ready</p>` and the `@code` shape with only `var k = 1;` | Succeeds with zero diagnostics. | Same, including admission of the generated render parameter. |
| `@{ var k = __builder; }` | Succeeds. The name is a reference to the generated render parameter. | Same. |
| `@{ return __k + ; }` | Fails with MIST0123 alone. | MIST0122 alone. The damaged statement yields no declaration name. |
| `@code` with `namespace Inner { }` on line 2 | Fails with MIST0471 only at `Inner` (`2,15`). | Same. The named refusal and token fallback are already present in the Razor translator from `8ce51e5653abb6ee2975d768d38df7ad90fff72d`, restored on the destination by `50e7d23e6`. |

Record baseline and implementation results separately. Update the delivered
Razor documentation of the clean-parse limitation and its pinned test rows
when the mixed, same-declaration and control cases behave as specified.
