# Staged emitter switch defects

The starting revision was `ffa988b88`, after the closed-name changes. The
implementation is `efb57f97e`. For the staged run I applied the four changes
from `9ecd5fead` to the CLI parser, arguments, help and driver options, then
reversed them before committing. The CLI and driver still default to
`standard`. Test expectations and checked-in book tabs stayed unchanged.

## Results

| Measurement | Passed | Failed | Total |
| --- | ---: | ---: | ---: |
| Trial suite with staged default | 39,790 | 6 | 39,796 |
| This suite with staged default | 39,846 | 1 | 39,847 |
| This suite after restoring standard | 39,847 | 0 | 39,847 |
| Trial book with staged default | 419 | 76 | 495 |
| [Starting book measurement](names.md) | 487 | 8 | 495 |
| This book with staged default | 495 | 0 | 495 |

The trial report lives on `origin/spike/staged-trial-switch`. The suite
grew by 51 cases since that trial, including seven here. Both full runs
used SDK 10.0.113, macOS background priority, polling file watching and
`tools/test-ledger/run.sh Mist.slnx --blame-hang-timeout 10m`. This runs
`dotnet build Mist.slnx` followed by `dotnet test Mist.slnx --no-build`
with TRX logging. Both builds had zero warnings and zero errors.

| Default | Ledger under `TestResults/ledger/` | Test exit | Skipped |
| --- | --- | ---: | ---: |
| staged | `20261227-170411-6-saiA1W` | 1 | 0 |
| standard | `20261227-170816-7-HreFEC` | 0 | 0 |

`dotnet format Mist.slnx --verify-no-changes` exited 0.

The switched `SnippetEmitter` processed a disposable copy of
`book/snippets` with a scratch `samples` link for the companion file.
It updated 495 tabs in scratch, with zero unchanged and zero failed
(exit 0). This checks compilation of the snippets. Execution probes
appear below.

### Remaining failures with staged as the default

| Trial category | Suite | Book |
| --- | ---: | ---: |
| A. Direct old-emitter coverage | 0 | 0 |
| B. Staged refusal, `MIST0736` | 0 | 0 |
| C. Changed program output or diagnostic | 0 | 0 |
| D. Emitted C# text assertion | 0 | 0 |
| E. Old-emitter-only diagnostic expectation | 0 | 0 |
| F. Rejected C#, internal compiler error or hang | 0 | 0 |
| G. Other | 1 | 0 |

The single G case is Tier 1 `CliPipelineArgumentTests.NoPipeline_SelectsStandard`.
It expects `"standard"` and received `"staged"`. That is exactly the
temporary change under measurement. It passes after restoring the default.
The explicit selector tests and
tests that call a backend directly continue to exercise their own paths.

## Reproductions and ownership

The four Tier 5 cases in ledger `20261227-165203-1-j0qAD8` gave one pass
and three failures at the starting revision. All four pass with the
switch in place. I also reproduced all eight outstanding book failures
on their own before changing the emitter.

### C# consumers and storage

The trial's `MissingFieldException` for `Lib.Widget.Name` was already
gone. With staged selected for both the application and the nested
library build, `CSharpReferences_RunsFromACleanTree` passes. The two
`Lib.Widget.g.cs` files compare byte for byte, including the public
`Name` and `Marks` properties. Before and after, the bridge prints

```text
bridge:widget-1
list:True:2
owner:True 3,99,2
```

A separate two-project probe exposed the remaining dependency on the
consumer. The library declares a public class `Money` with a get-only
`int Amount`. The consumer declares `type Cash = new Money;` and assigns
`new Cash(5)` to a `Money`. At the start the library emitted
`public int Amount { get; }` and the app emitted `public int Amount;`.
Both now emit `public int Amount { get; internal set; }` and the app
prints `5`. The contract here is the member a separately compiled C#
caller can use. Internal helper suffixes can vary with reach order.

**Fixed duplicate decision.** `TypeLayout.Automatic` owns public auto-property
storage. `TreeBuilder` no longer turns a property into a field when a
transfer reaches it. A non-public or absent setter gets internal write
access for generated transfers. Reflection can see that setter.

### Conditional values and invariant text

The Turkish culture case first failed body check rule 2. A by-value
extension received the payload place of `maybe?.ToString()`. Both supplied
and Mist extension paths now use `ReceiverValue` to read the place.
The tree unwraps a payload read and reserves the address path for
locations. The check itself is unchanged.

Once the body passed, the program revealed culture-sensitive output.
**Fixed duplicate decision.** `TreeBuilder.Text` owns invariant formatting
for conversions, Standard output, parameterless text calls and intrinsic
wrappers. It also selects invariant casing, conversion and sorting.
Regex construction and full matching request invariant culture. Formatting
and sorting that reach nested CLR values save the caller's culture and
restore it in `finally`. The Tier 5 program observes `tr-TR` and prints
the expected text, including `I`, `1.5`, `abBiI`, `(1.5, -2)` and
`{ Price = 1.5, Delta = -2 }`.

The nullability project stopped at `MIST0736` for `UnknownValueType (value)`
on `numbers?.Length ?? 0`. `ValueClosings.ValueType` uses the runtime
domain for value storage while preserving optional presence and retaining
dependent identities in closing keys. Both length paths use
`IsSequenceLength` and the guarded read emits `ArrayLength`. The generated
project now passes its nullable-warning check under MSBuild.

### Calls and waiting

* Native interface defaults failed with `MIST0736` for `unfilled slot Greet`.
  **Fixed duplicate decision.** `InheritedMembers` consults `NativeDefaults.Answer`
  for the reached contracts. `ProgramFacts.Resolve` retains the closed native
  interface so the tree can call it through a cast. The Tier 5 direct and
  interface calls pass for a default, a concrete answer and a restatement,
  including `hello plain`, `custom loud` and `HELLO shouter`.
* `advanced/structured-concurrency/catch-task` lacked a closing for a
  static member of a generic type (`MIST0736`). **Fixed duplicate decision.**
  Calls and method values pass the written owner to the same callee check.
  Both pipelines print `completed=1`.
* `async-functor`, `auto-unwrap`, `await-functor`, `multi-await` and
  `yield-points` in the same directory produced invalid C# with awaits
  in synchronous bodies or values returned in place of tasks.
  `WaitFacts.Roots` supplies every emitted local function, including
  uncalled and nested functions, to the existing `MemberWaits` analysis.
  The analysis remains the only judge of which members wait.
  In separate scratch copies I appended `Main();` to exercise these
  declarations. In order they printed `6`, `Value: 100`, `42`, a single
  `Computing...` followed by `True`, and `42`.

### Newtypes

* `type-system/newtypes/clonable-classes` still exposed internal `Jaguar`
  through a public closed `IClonable` at the start. The trial's second
  error about `Tiger.made` was already gone through `CopiedStorage`.
  **Fixed duplicate decision.** The facts layer uses `Declarations.Effective`
  on the closing for emitted views, concrete copies and enums. Both
  pipelines print the same four lines, ending in `kept stripes=13 made=3`.
* The additional refusal in `type-system/newtypes/newtype-over-newtype`
  was `MIST0736` for a missing route from `Years` to `Int32`.
  `ValueConversions.Route` follows each declared source before reaching
  the backing value. The staged facts adapter is its only production
  caller. No analysis rule changes its decision. Storage copies can both
  read a backing field and build a destination wrapper, and operators
  wrap each level. Both pipelines print `cash=5 money=5 fromCash=5 fromMoney=5`
  and `years=30 age=30 raw=30`.

## Regression and state checks

I replayed all 343 projects under `samples`, `spikes/backend/staged/programs`
and `spikes/backend/staged/facts/programs` with staged before and after,
using the same paths and capturing exit, stdout and stderr. Both runs
selected `--pipeline staged` and put the corresponding switched CLI first
on the path for nested builds. All program
output, diagnostics and exits matched byte for byte. The only varying
text was restore and test duration in the `Testing` runner log. Its five
tests passed both times. The 125 samples include 121 successes and four
unchanged missing-entry diagnostics. The 218 probes include 199 successes,
18 exits of 1 and the same deliberate `ConstructorThatThrows` exception
(exit 134). This comparison covers those three project trees.

Explicit `--pipeline standard` and `--pipeline staged` runs of
`AllFeaturesV2` after restoring the default each matched the checked-in
baseline byte for byte (3,863 lines, 112,314 bytes, empty stderr).

The staged `MIST_STAGED_CENSUS` for `AllFeaturesV2` recorded 3,470 of
3,470 bodies and 12,917 of 12,917 statements lowered, 81 waiting members,
zero refusals, zero rejections and zero crashes. `StagedProgram` still
routes each requested body through `BodyCheck.Lower`. Unsupported constructs
retain the `MIST0736` refusal path.

Five new Tier 1 cases exercise nested wait roots, effective type access,
native interface ownership, optional runtime domains and nested numeric
copy routes. Two Tier 2 cases exercise a generic static method value and
the by-value read of a conditional extension receiver. All use directly
built inputs. The existing Tier 5 cases and Tier 6 baseline exercise the
full paths.

The only mutable field added is `TreeBuilder.invariantMethods`, a per-tree
ordered dictionary. Its sole writer is `InvariantCall` on first use.
`Build` checks the count and `TextFile` reads the methods. Culture syntax
nodes are immutable. The generated program's saved culture is a local.

A reflection scan of `Mist.Core.dll` found no thread-static, thread-local
or async-local fields outside `Emitter`, `Lowering` and the excluded generated
parser. In ProgramModel, ProgramAnalysis and staged, all 2,777 writable
static fields were compiler-generated delegate caches. The change adds
no shared mutable objects. Source searches found no staged dependency on
the old emitter and only `ProgramAnalysis.Content` outside the facts
layer. No additional duplicated decisions surfaced in the changed paths.
