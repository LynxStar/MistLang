# Extension call fallback and trial reuse

MIST-4974 covers `PostfixBinder → ExtensionFallback.Bind` and the context's shared
`ExtensionReadings`. Extension-methods 11.3/11.5 and method-overloading 3 require the
specific group to answer before the widened group is considered. A call neither
answers retains the specific failure. Ranking and argument settlement are separate.

## Contract mapping

This table is the preimplementation mapping under the parent requirements and design.
Entities and syntax anchors are borrowed, never cloned. Decisions live for one body;
trial construction state stays in `BindingAttempt`, and only the chosen attempt is applied.

| Source form | Published Mist signature | Ownership, equality and failure | Evaluation and allocation |
| --- | --- | --- | --- |
| `ExtensionFallback.Bind` and its local tuple-returning `decide` | `object ExtensionCalls.Bind(IExtensionCallSite site)`; `ExtensionDecision Decide(IExtensionCallSite site)` | Site borrows the group, context, syntax and binder. Decision holds the original `IExtensionTrial`, specificity and whether it answers. Bound result keeps entity identity. | Arity checks precede spread checks; both precede cache access. Specific trial precedes widened trial. The second is never created after a first answer. Cached choices bind directly. |
| `EnumReading.Withhold<T>` tuple | `ExtensionDecision IExtensionCallSite.Withhold(Func<ExtensionDecision> decide)` plus `WantsEnums` and `EnumsWithheld` facts | Adapter owns only the wanted result; existing context owns exception-safe withholding and request relay. | Withhold exactly one decision; repeat only when enums were wanted, neither trial answered and the outer context is not withholding. Discarded attempts are never applied. |
| `answers` | `bool ExtensionCalls.Answers(IExtensionTrial trial)` with Mist-owned call/target traversal | Adapter exposes `Failed`, `PriorFailed`, `IsError` and lazy `Calls()` and `Targets(part)` streams, and individual ref/receiver/conversion facts. Existing ref, receiver, assignability, lambda-return, switch and array judgments stay adapters. | Short circuit in original order. `CallsOf` stays a lazy syntax/entity adapter: same-syntax invocations are checked outermost first and stop at the first refusal. |
| `Meeting.Words(SyntaxNode)` | `IReadOnlySet<string>? ExtensionWords.Of(string? source)` | Adapter extracts the exact source span or supplies null for unknown origin. Ordinal word set is owned by the body's syntax cache. | CLR regex `\w+` semantics, including words in strings/comments, are preserved. Compute once per syntax node; no parsing or binding. |
| `Meeting.Visible` scope walk / iterator | `IReadOnlyList<IExtensionLocal> ExtensionReuse.Visible(IReadOnlySet<string>? names, Standard.IEnumerable<IExtensionLocal> outward)` | Adapter lazily exposes locals innermost first. Mist filters words, keeps first local per name and returns ordinal order. Entities remain identical; scope identity is absent. | Original return already materializes a sorted dictionary. New return adds a bounded list of selected locals; no eager call-chain traversal. |
| `Meeting` immutable struct and hash | `struct ExtensionMeeting(IReadOnlyList<IExtensionPart> parts)` with private readonly fields and value equality/hash | Owns a defensive list copy. Ordinary `IExtensionPart` adapters supply existing object equality and hash values; Mist combines hashes and compares the full sequence after hash equality. Hash collisions cannot reuse a different context. | Same ordered hash inputs. No source `out` parameters or record copies on this path. CLR `TryGetValue(out ...)` remains interop (`ref` in Mist). |
| `Known` / `Made` | `bool? ExtensionDecisionCache.Known(ExtensionMeeting key)`; `void Made(ExtensionMeeting key, bool specific)` | Body-local mutable dictionary; absent differs from false. C# `Meeting` wraps the Mist value and keeps the existing LambdaReadings interface. | Known choices skip speculative attempts. Only selection is shared between trials, never their effects. |
| `Meeting(call, group, names, ctx)` | `ExtensionMeeting ExtensionReuse.At(IExtensionEnvironment environment, IReadOnlySet<string>? names)` | Borrowed syntax, member name, target/return types and their failures, operand/async/lambda modes, both flag modes, settled method-group syntax identity, enum withholding, selected local names/types/narrowings. | Mist owns field selection/order; adapter only reads context facts and the outward locals. Narrowing is queried only for selected locals. |

`MethodGroupExpression.Widened` already names its copy and remains unchanged. No source
`out` result or additional record copy needs restating. Existing judgments and attempt
application retain diagnostics, source anchors, emitted behavior and failure provenance.

## Bridges and removal

| File | Role | Removed when |
| --- | --- | --- |
| `Construction/Binding/Expressions/ExtensionFallback.cs` | Bind, syntax/count, existing judgment and attempt adapters | Groups, expressions, judgments and binding contexts are Mist-authored |
| `Construction/Binding/ExtensionReadings.cs` | Syntax span, context/local facts and compatibility `Meeting` for lambda readings | Scopes, contexts and lambda readings are Mist-authored |
| `ExtensionCalls.ProgramModelSeed.cs`, `ExtensionReuse.ProgramModelSeed.cs`, `ExtensionWords.ProgramModelSeed.cs` | Default C# twins, discovered by the existing glob | Default bootstrap uses the Mist compiler |

Mist's `object` denotes `unknown`, which cannot be stored in mutable generic collections.
`IExtensionPart` exposes equality/hash facts without unknown-typed storage; the C# bridge
wraps raw CLR values and shares the null/boolean parts. `IExtensionLocal` borrows the local
and original scope, querying narrowing only if Mist selects that local. The key's fields
remain readonly, although the Mist struct itself is not marked `readonly`: that qualifier
would require readonly contracts on the external BCL collections and hash builder.
`Meeting(IReadOnlyList<object?>)` stays available for LambdaReadings, projecting its parts
through this bridge. LambdaReadings itself remains unchanged.

Regex matches are indexed in order rather than enumerated through CLR's nongeneric
collection view. Match values, word boundaries, ordinal equality and unknown-origin behavior
are unchanged. This materializes precisely the same word set.

The dictionary takes `ExtensionMeetings`, an explicit comparer that calls the key's typed
comparison and stored hash. Mist struct methods do not fill `ValueType` virtual slots, so
using the BCL's default comparer would hash boxed storage rather than the stored parts.
The existing C# `Meeting` wrapper retains its object equality override for its consumers.

The Mist variant excludes the twins. No central build configuration or neighboring
worker file is needed. Concrete helper exports are consumed by the ordinary adapters.

## Verification and measured costs

The direct decision/cache cases are Tier 1 (34 cases); the 16 context-key/cache-chain
cases, eight added adapter-chain cases and existing nested cost/state-isolation cases
are Tier 2. Assembly-selection
checks include all new helpers; existing ranking tests reach them through PostfixBinder.
A reflection probe of the real consumer's IL resolves its `ExtensionCalls.Bind` call to
`Mist.Core` in the default build and `MistProgramModel` in the Mist-backed build.
The collision case re-reads an equal key built from separate storage, rather than merely
checking that equal keys compute equal hashes.

Allocation measurements use .NET 10 on Darwin arm64, SDK 11.0.101, Debug compiler/test
assemblies, with the same in-process reflection harness for the pre-port checkout
`88dd76e04ca4ff6a25671d87a4581ddb9bab241e` and both builds of
`a503a366b67e81fcbda057769d537fc85f12ad32`. Thirty warmups precede 200 fresh-fixture
invocations per binding case. Byte counts cover the test invocation, including reflection
and assertions, but exclude fixture creation; these are allocation measurements, not
wall-clock performance assertions. Key construction has 100 warmups and 10,000 iterations.

| Probe | Bind count, all builds | Before, bytes | Default twin, bytes | Mist helper, bytes |
| --- | --- | --- | --- | --- |
| Specific answer, depth 8 | 8 | 55,376 | 54,416 | 54,416 |
| Widened answer, depth 8 | 44 | 170,648 | 165,784 | 165,784 |
| Neither answers, depth 8 | 44 | 155,960 | 151,608 | 151,608 |
| Two layouts holding the same two locals | 3 | 19,968 | 20,096 | 20,384 |
| Compatibility key from 13 parts (includes reflection boxing) | n/a | 160 | 440 | 440 |

The key bridge adds wrapper/projection storage, and visible-local selection adds a list.
The nested path avoids the delegates in the original call/target checks. Null and boolean
parts are shared. Equal local states reuse the same decision across different physical
scope layouts; the cost remains bounded rather than doubling at each nested call.

Both target scripts use fresh external output directories. The integrated default and
Mist-backed solution builds and ledgers use separate checkouts of the implementation
commit, with both `StormMistArtifacts` and `ProgramModelMistArtifacts` exported for the
variant. Actual run paths, test counts, build/format outcomes and provenance hashes are
reported in the session evidence. Sample sources, baselines and the sole aggregate test
remain unchanged; the overall frontend migration remains the parent's responsibility.
