# Binding trials

## Stated arguments

Two paths used to resolve a competing list against the live model. One
read it for each distinct slot pattern and one supplied the shared pack
fallback. Both now use `BindingAttempt`. Equal patterns share an attempt,
and packing changes the arguments while preserving the reading that
produced them. A list with no competing slot interpretation still binds
directly.

`PostfixBinder` supplies the selected overload to
`MethodGroupExpression.SettleStated`. `MethodGroupConversion` supplies
the match before it is mapped to the declaration used in the function
reference. Both reach one decision about which attempt to apply.
With no winner, a clean reading still suppresses the errors of the
others. Otherwise the shared diagnostic or the first candidate's
diagnostic survives, without publishing its records. Shared spread
diagnostics still precede spread validation.

## Correction

At `ee9e304c2`, [ValueSlot](../programs/ValueSlot/Program.mist) exited
1 with empty stdout and `MIST0160` at 8,38 for the private type
`Box.N`. The integer argument selects the value slot, so the type
reading has no use to record. The corrected program exits 0 and prints
`value` with empty stderr. The review's `ValueOnly` and `PublicType`
controls print `value` on both builds. Changing the call to
`Pick<Box.N>("x")` selects the type slot and still gives `MIST0160`
at 8,38.

## Where a trial writes

Five temporary redirects are gone from binding attempts. One child
builder now owns the model view and diagnostic bag. The body binder
passes that builder alongside the child binding context. The 20 body
attempt sites and three builder-only probes use one child builder
constructor. Applying a result writes to the parent captured at creation.
Dropping a result, including by exception, requires no restoration.

| Previously redirected | Where the child writes now |
| --- | --- |
| Model record stack | Each model view has one `BindingRecords`. The seven registries merge on selection. Probe ownership follows the records' parent links. Declarations and assembly identity stay shared. |
| Body scope layers | `BodyScope.Changes` keys writes by original scope identity. The child reads through to its parent until the first write. A winning direct binding publishes its scope contents. Enclosing scopes accumulate invalidations and alias rebindings across independent arguments. Integer and decimal operand facts use the original identity too. |
| Interner capture stack | Each interner view writes to its own capture list. A shared pool preserves canonical identity, first-use order and the visibility rule for pending captures. A retained inner capture waits for its outer trial. Newtype discovery still gets a separate pool because it can intern placeholders. |
| Diagnostic list | Each child has a separate bag and ownership cursor. It shares the operation for ordinal allocation and severity policy. Committing transfers occurrences in order and advances owned failure replay. Import ambiguity follows the requesting resolver or binder through the lookup request. |
| Index queue | `IndexTarget` passes a replay context to the nested bind. It shares the output list with the binding it contributes to and has its own input cursor. Selecting an element trial advances only its immediate caller's cursor. |

Ordinary binding allocates no trial context, overlay, diagnostic bag or
replay cursor. A body scope no longer starts with a list of layers.
There is one canonical pool per ordinary interner. These observations
come from inspecting allocation sites. Timing and concurrent compilation
were outside the comparison.

## Readers

| Reader | Input or result |
| --- | --- |
| `StatedMethodArguments`, `PostfixBinder`, `MethodGroupConversion` | Per-pattern arguments and captures, with the chosen records and diagnostics settled as above. |
| `ExtensionFallback` and `PostfixBinder` | Each specific or widened call binds with both child contexts. The selected answer contributes its effects. |
| `IndexBinder` and `IndexTarget` | Element retry requests, positional readings, indexer choices and target failures. |
| `LambdaTrials`, `LambdaReadings`, `ContextualExpressionTrials` | Stated parameters, candidate results, failures and cached retry requests. A nested lambda finds the enclosing probe through its records. |
| `FlagsBinder`, `AttributeFlags`, `FlagsConstruction`, `TypeParameterConstruction` | Natural types and targeted conversions. Only a chosen constructor or conversion trial is applied. |
| `ParenthesizedValue` and `PatternBinder` | Type and enum-member probes use the child resolver. The refinement binder can retain the predicate tree's captures without its reports. |
| `ScopeResolver`, `PackTypePositions`, `IdentifierBinder`, `OperatorBinder`, `PatternBinder` | The active diagnostic sink travels to shared imports. Inherited ambiguity arguments use a probe with the requesting resolver's configuration. Its own slot binder reads dependent values such as `Part<n>` without appending to the calling binder's captures. |
| `NewtypeSourceDeclarations` and `NewtypeCloner` | Discovery reads through an isolated resolver. The cloner keeps the declaration replacements. |
| `StorageWriteRoots` | Detached bodies use the probe builder and the compilation's existing summary cache. |

No binding attempt redirects and restores a shared sink. Diagnostic-only
deferral still uses `DiagnosticBag.Withhold` for clone filtering,
newtype conversion reports, enum retry precedence, result-pattern
classification, failed operands and receivers, index failures, comparison
recovery and overload errors. These sites decide which reports to keep
independently of retaining the binding. Local target pushes, flags and
enum retry controls, declaration completion and the extension and lambda
answer caches keep their existing roles.

## Tests and state

Four new Tier 2 cases check that selecting a value or a type against an
ordinary or pack overload publishes only the selected naming once.
Five more Tier 2 cases exercise a parent resolver used during a trial,
import ambiguity, clone replay, nested scope writes across a local
function and a parent capture made while a trial runs.

The Tier 1 index reading cases now take the cursor explicitly. The
Tier 1 slot binder stub forks independently. The Tier 2 attempt, capture,
extension, lambda, newtype and detached-accessor fixtures pass the child
contexts.
No tests were removed or moved between tiers.

Two members have a writer outside initialization.

- `BodyScope.state` is replaced only by `Changes.Apply` on a winning
  direct binding. A nested winner writes into its parent's overlay.
- `Scope.Parent` has a private setter used only by `Scope.WithParent`
  on a fresh shallow copy of a scope between two body scopes. The
  original chain stays intact.

The compiler has no thread-static, thread-local or async-local field.
The one source match in `TreeBuilder.Contexts` describes a type in the
generated program. No owner documents, Storm files, samples or baselines
changed.

## Comparison

The first comparison covered 125 samples, 293 staged programs, 39 staged
fact programs and 17 architecture programs. Only `ValueSlot` changed.
The second compared the published correction at `5ae77d230` with the
restructured compiler based on `4745bbaa1`. It included 17 additional
architecture programs. All 491 projects matched on exit status, stdout
and stderr. The three controls above also matched. `AllFeaturesV2`
matched all 112,314 bytes of the checked-in baseline.

Seven sample projects returned nonzero on both builds. Four declare
no entry point and three are libraries. Separate builds of
`CSharpReferences/Lib`, `EfCoreMigrations/App.Data` and `Testing`
all exited zero with both compilers.

## For the owner

None.
