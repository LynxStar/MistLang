# Slice: overload failure retention and diagnostic selection

MIST-5005, within MIST-1061. This mapping follows the [requirements](../requirements.md) and
[design](../design.md). The path begins at `OverloadFailure.Retain` or `Report` and ends with a
retained error, a diagnostic occurrence, or candidate descriptions used by call resolution.

## Contracts before implementation

There are no source `out` parameters, record copies, or iterator methods in the original
`OverloadFailure`. `PrintAlike` returns a deferred LINQ grouping; that deferred evaluation is part
of its contract. The choice, conflict, enum refusal and diagnostic records are borrowed, never
copied or replaced. No equality operation on those records moves into this slice.

| Path | Mist signature | Ownership, lifetime and equality | Failure and evaluation |
|---|---|---|---|
| Retention | `bool OverloadRetention.Retain(bool failedEarlier, IOverloadRetentionSite site)` | Site borrows retained children, report action and bag for one call; returned bool says an occurrence is pending | FailedEarlier first, then all prior-failure checks before any dependency check; suppress, withhold exactly one and discard, or report immediately. Explicit children remain distinct from diagnostic arguments |
| Diagnostic choice | `void OverloadReporting.Report(IOverloadReportSite site)` | Site borrows choice, candidates, arguments, source and frames for one call; no model mutation | Failed arguments first, then all failed signatures, then arity, stated type count, enum refusal, conflict, uninferred, unresolvable, ambiguity. Only the selected branch reads its evidence |
| Signature facts | `IOverloadDescriptionFamily` | Indexed view over the original overload family; types and constraints use published contracts, preserving entity identity | Exposes parameter types, method and enclosing conditions, failed parameters, names and snapshot identities. Formatting, condition separation and namespace comparison ask existing operations |
| Descriptions | `string OverloadDescriptions.Describe(family, index, qualified, conditioned, structural)` | Fresh strings, ordinal equality | Parameter and condition order preserved, structural spelling takes priority over qualification. Copied conditions retain their special wording |
| Grouping | `IReadOnlyList<IReadOnlyList<int>> OverloadDescriptions.Group(family, structural)` | Fresh bounded lists of indices in first-key and input order | The C# iterator bridge snapshots candidate references and invokes Mist only on first MoveNext. Each enumeration reads current candidates and recomputes signatures. No signature reads at sequence creation or GetEnumerator |
| Ambiguity | `IReadOnlyList<OverloadDescription> OverloadDescriptions.Tied(family)` | Fresh spellings, entities remain borrowed for snapshotting | Colliding signatures require qualification; distinct extension namespaces prefix method names. Ordinary candidates include inherited conditions only when the existing separation rule requires it |
| Snapshot entry | `class OverloadDescription(int index, string spelling)` | New immutable entry per candidate, owned by the returned list; not compared | Holds the original candidate index, so filtering extension methods cannot shift entity identity |
| Callee | `string OverloadDescriptions.CalleeIdentity(family)` | Ordered snapshot identities joined with a pipe; value equality | Does not deduplicate or reorder candidates |

`IOverloadReportSite` has typed reporting operations for each refusal. The C# operations use the
existing descriptors, `DiagnosticSnapshot`, `TypeDisplay`, `ProjectedWithholding` and frame arrays.
They do not choose a refusal. The operations call Mist's count and description helpers at their
original argument-evaluation positions, after the callee snapshot. Counts are sorted and
deduplicated in Mist. Conflict snapshots use the existing distinguished-type formatting
operation, preserving typed slots and source anchors.

## Bridges and removal conditions

| File | Role | Removed when |
|---|---|---|
| `OverloadRetention.ProgramModelSeed.cs`, `OverloadReporting.ProgramModelSeed.cs`, `OverloadDescriptions.ProgramModelSeed.cs` | Default C# twins, discovered by the existing filename glob | Default compilation starts with Mist |
| `OverloadFailure.cs` | Stable generic entry points, error construction, deferred iterator adapter and enum snapshot operation | Callers, error expressions and diagnostics are Mist's |
| `OverloadFailure.Family.cs` | Narrow indexed facts and existing formatting/snapshot operations | Overload entities and their formatting are Mist's |
| `OverloadFailure.Reporting.cs` | Choice facts and typed diagnostic operations | Choices, diagnostics and snapshots are Mist's |
| `OverloadFailure.Retention.cs` | Prior/dependency facts and existing withholding operations | Bound expressions and diagnostic bag are Mist's |

The Mist-selected build excludes all seed twins through existing discovery. No build setting,
caller, ranking rule, descriptor, baseline, analysis rule or shared fixture changes are required.

## Verification and allocation

Dedicated direct decision tests and internal-chain tests exercise the selected helper assembly,
refusal precedence, retention, lazy grouping and signature evidence. Existing consumer coverage
is run on default and Mist-selected builds in separate checkouts of the same checkpoint.
The allocation measurements below cover both targets; verification results belong to the Session report.

### Allocation probe

A Release scratch harness on Apple arm64, .NET runtime 10.0.13, calls the Debug compiler
assemblies 100,000 times after 10,000 warm-up calls. The before implementation is the current
frontend's `OverloadFailure` at `086b858d8`, compiled alongside the harness under a different
name, using the same model objects. Four methods each take the same one-parameter signature.
These are allocation measurements, not timing thresholds.

| Operation | Before, default build | Seed twin | Before, Mist-selected dependencies | Mist slice |
|---|---:|---:|---:|---:|
| Describe four signatures | 1,264 B | 1,256 B | 1,840 B | 2,696 B |
| Create grouping without enumerating | 280 B | 80 B | 280 B | 80 B |
| Enumerate grouping of four equal signatures | 1,920 B | 1,968 B | 2,496 B | 3,408 B |
| Retain one sound input with a no-op report | 160 B | 144 B | 160 B | 144 B |

Grouping now allocates an indexed family view, a reference snapshot, ordinal dictionary,
ordered index buckets and result lists. Its storage remains bounded by candidate count. The
iterator bridge preserves deferral and captures candidate references before yielding any group.
Description lists replace LINQ closures; retained errors use one site instead of predicate
closures. In the integrated Mist build, the existing type formatter allocates more than its
seed, so the before implementation is also measured against those same dependencies. The new
Mist path adds 856 B for describing four signatures and 912 B for enumerating their group,
relative to that before implementation. Generated Mist string joins materialize strings through
the runtime text adapter. These costs grow with the candidate descriptions; there is no new
unbounded cache or model-lifetime storage. No performance threshold is claimed.

## Proof obligations

| Claim | Coverage |
|---|---|
| Retention order, FailedEarlier, explicit children, one pending occurrence and discard | `OverloadRetentionContractTests`, Tier 1 decision probes and Tier 2 retention chain |
| Ordered refusal precedence, failed-input suppression, nonempty all-failed rule, sorted distinct counts | `OverloadReportingContractTests`, Tier 1 with stub sites |
| Selected assembly owns helpers and Mist.Core contains no duplicate in the variant | `OverloadReportingContractTests.OnlyTheSelectedAssemblyHoldsTheFailureDecisions`, Tier 1 |
| Deferred repeatable grouping, ordinal keys, input order, structural spelling, conditions and stable identity | `OverloadDescriptionContractTests`, Tier 2 |
| Inference typed slots, declared order, quotes, frames and enum source anchors | `OverloadFailureSnapshotTests`, Tier 1 |
| Calls, indexing and construction retain their inputs and diagnostics through real consumers | Existing `FrontendDiagnosticProducerTests`, `OperationFailureTests`, `FailedOverloadRetentionBindingTests`, `FailedParameterOverloadTests`, `ExplicitTypeArgumentCountTests`, `ExtensionAmbiguityTests`, `ConstraintTieTests` |
| Binding-to-analysis ownership and sample outputs remain intact | Existing `FailureProvenanceTargetTests` and the single aggregate test in both full suites |

No new integration, system or aggregate test is introduced. The parent migration and overall
sample acceptance remain open; these checks establish this slice's behavior only.
