# One destination for a params argument

MIST-4728 applies the owner's ruling on the five examples in
[the call form review](call-form.md#for-the-owner). The selected form
decides whether a homogeneous `params` slot takes the collection whole
or collects elements. Every supplied argument has one destination,
`ArgumentMatch.Target`. This applies to indexers under Variadics 13.8
as well as methods.

## Where the choice lives

Previously an argument had three fields for the same question
(`Target`, `ConversionTarget` and `Alternative`). Method names also read
a separate list of substituted parameters by position. One match now
supplies the destination. Both extra types and the positional list are
gone. The parameter on the match still describes storage.

An array literal's inferred type is provisional until it has a destination
(Array literals 5.1 and 5.3). When a single candidate survives inference
without an applicability check, `CallForm.ForLoneCandidate` can still take
the literal whole if its elements fit. It uses the form's closed collection
type, updates the target and clears expansion before returning the winner.
No extra literal flag or second destination survives on the match.

| Reader | What it reads |
| --- | --- |
| Overload applicability, ranking, flags, lambdas, tuples and array settlement | Each argument's target on the candidate or winner. Selection still owns retries. |
| `ImplicitConversions.AtParameters` | The selected target and storage requirement. Cast operators 7.3 and 7.5 search both sides of that conversion. Exceptions 1.13 constructs a `Result` when just one payload type accepts the value. |
| `ArgumentBinder.Settle` and `MethodGroupConversion.Settle` | The winner's individual matches supply function signatures, including each expanded position after inference (First-class functions 6.8 and 7.7, Variadics 13.2). |
| `IndexBinder` and `Indexability.WrittenAgainst` | The same targets for index conversions and the single written index. The closed collection remains the accessor's storage type. |
| `ContextualExpressionTrials.AcceptsConstruction` | A nested constructor's selected argument target, even while the outer call is on trial. |
| `ArgumentTargets`, `ArgumentInput` and `UsesTable.ArgumentDestination` | `TakesCollectionWhole` on the form. Value checks, proofs, flow inputs, packing, purity and ownership reports keep the selection through later closings. A generic ownership diagnostic still names the declared slot. |
| Constructor chains | `BoundChain` passes the form through installation. `ValueTargets`, `ClosingSites`, `RefinementAnalyzer`, `FlowContent`, `ChainCalls` and `UsesTable` read it alongside the chain's closed parameter types. |

No reader tests a selected argument against the other destination.
For an unchecked lone element, `ValueTargets` preserves the declared
collection name for reporting an incompatible enumerable. Only the
diagnostic uses that name. Both compilers report MIST0157 from `string[]`
to `int[]` for a `string[]` variable passed to `params int[]`.

Inference still uses enumerability before there is a closed candidate.
Calls without a selected form keep their previous fallback. Heterogeneous
value packs keep positional expansion. Purity still protects a read of
an external enumerable even when it supplies one element. This is a
read obligation independent of conversion.

## Programs

Each output cell gives successive lines. The overloaded indexer uses
two possible tag types to defer binding the method names. A single
non-generic indexer can supply their context immediately.

| Method | Indexer | Before | After |
| --- | --- | --- | --- |
| [Element](../programs/ParamsElement/Program.mist) | [IndexElement](../programs/ParamsIndexElement/Program.mist) | MIST0736 | `cast`, `1` |
| [Whole](../programs/ParamsWhole/Program.mist) | [IndexWhole](../programs/ParamsIndexWhole/Program.mist) | MIST0157 | `cast`, `2` |
| [Wrap](../programs/ParamsWrap/Program.mist) | [IndexWrap](../programs/ParamsIndexWrap/Program.mist) | MIST0736 | `1` |
| [GroupGeneric](../programs/ParamsGroupGeneric/Program.mist) | [IndexGroupGeneric](../programs/ParamsIndexGroupGeneric/Program.mist) | MIST0387 | `2` |
| [Retype](../programs/ParamsRetype/Program.mist) | | `2` | `2` |

A separate probe passed the same `Box` as in Whole through `: base(box)`
to a constructor with `params int[]`. It changed from MIST0157 to
`cast` followed by `2`.

## Tests and state

One new Tier 1 case checks the form on the chain's projected call.
Six additional Tier 2 cases cover conversion to the whole array,
a Result payload, two deferred method names, a literal narrowed to byte,
the incompatible enumerable message and the ownership report. The
existing array-to-element operator case now checks the conversion.
Existing Tier 1 cases check the selected index and analysis destinations.
No tests were removed or moved between tiers.

One new property has a writer after construction. `BoundDelegate.Install`
writes `Constructor.ChainForm` with the rest of the bound chain.
`BoundChain.Form` and `ValueTarget.ReportedParameterType` are init-only.
No compiler field uses thread-static, thread-local or async-local state.
Neither frontend directory references `Mist.Backends`. No sample, baseline,
Standard, Storm, spec, book or instruction file changed in this work.

## Verification

The .NET 10 solution build produced zero warnings and zero errors. The
solution format check passed. All 247 focused cases and all 29,198 tests
in the full solution passed on the change rebased onto `5870c057c`.
SnippetEmitter compiled all 14 book pairs mentioning `params` in a scratch
copy. Every emitted tab matched.

The built CLI compared `5870c057c` with `aef015877` across 567 projects.
It ran all projects with `run --quiet` and also built the libraries.
Exit status, stdout and stderr matched exactly for all 125 sample
projects, 293 staged programs, 39 staged facts programs and 102 of 110
architecture programs. Only the eight corrections above differed.

`AllFeaturesV2` matched the 112,314-byte baseline. The three sample
libraries built successfully and `mist test samples/Testing` passed all
five tests in both runs. Only its runner timings differed. Four samples
have no standalone entry point and still report MIST0108 when invoked
directly (`ClrRefReadonly`, `Tuples`, `TypeAliases` and `TypeUnions`).

## For the owner

None.
