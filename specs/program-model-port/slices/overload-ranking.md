# Slice: overload ranking and signature tie breaking

MIST-4888, a child of MIST-1061. The [requirements](../requirements.md) say what a slice owes, and the
[design](../design.md) says how one is built.

**Path.** It starts with the applicants a call left standing, each closed and known to take the arguments. It ends with
the one chosen, the ones that tie, or none. It covers comparing two applicants argument by argument, keeping the
maxima, the tie break on signatures, and the choice between a winner and an ambiguity.

Closing a candidate, applicability, hiding, constraints, conversion classification, inference and the diagnostics are
other paths. This slice asks them narrow questions and does not repeat their answers.

## Mapping

No helper on this path has a source `out` parameter or is an iterator. `RankConstructors` and `Rank` use LINQ or a
callback over a list. "Borrowed" means the helper stores or reads the reference it was given and never copies or
changes the entity.

| C# helper | Form | Mist contract | Ownership and lifetime | Identity and equality | Failures | Evaluation and allocation |
|---|---|---|---|---|---|---|
| `Applicant<T>` as ranking reads it | record | `abstract IRankedApplicant : IRankedSignature`: `TargetCount`, `Target(i)`, `StatedTypeArity`, `ErasesLengths`, `RetypesArrays`, `ReadsEnums`, `Targeted` | The C# record implements it, so no copy is made. Lives for one selection | The same object goes in and comes out. Ranking compares applicants by reference; the record keeps its own equality for its other callers | None | No allocation |
| The call's arguments, interner, lambda trials and `accepts` | parameters | `abstract IRankedCall` | The adapter borrows them for one ranking | Not compared | None | One adapter object per ranking |
| `IOverload` as the tie break reads it | interface | `abstract IRankedSignature`: `TypeParameterCount`, `HasPack`, `ParameterType(argumentCount, i)` | Borrowed | Not compared | None | No allocation for an applicant. One small view per side for the three callers outside ranking |
| `OverloadChoice<T>` as `Rank` fills it | class | `class RankedOutcome`: `Winner`, `Tied` | Applicants are borrowed; owns the `Tied` list | By reference | Both empty: nothing was admitted. `Tied` holds two or more, in candidate order: a genuine ambiguity | One object and one list |
| `Rank` | generic method | `RankedOutcome OverloadRanking.Rank(applicants, call, relations)` | Caller owns the outcome | The winner is the first maximum | As above | A lone applicant is returned with nothing compared. Constraints are asked only where extension blocks rival, and closings only where the rest cannot separate the tie |
| The filter in `RankConstructors` | `RemoveAll` with LINQ | `RankedOutcome OverloadRanking.RankAdmitted(applicants, call, relations)` | As `Rank` | Candidate order is kept | Nothing admitted gives an outcome with neither, which the adapter turns into the arity failure or the unresolvable set | Each applicant in order, each target in order, stopping at the first refusal |
| `Maximal` | list method | private in `OverloadRanking` | Owns its list | By reference | None | Every applicant against every other, stopping at the first that beats it |
| `IsBetter`, `CompareEnumNumbers`, `BeatsOnSignature` | methods | private in `OverloadRanking` | Pure but for the questions asked | Not compared | None | Arguments left to right, stopping at the first one lost. The contextual answer comes first, then target order, then erasure, each only on a tie |
| `CompareConversions`, `CompareTargets`, `CompareErasures` | methods | `int ConversionOrder.Conversions`, `.Targets`, `.Erasures` | Pure but for the questions asked | Types through `IRankingRelations` | Zero is a tie, never an error | No allocation |
| `MoreSpecificSignature`, `PrefersFixedTypeArity`, `CompareSpecificity`, `CompareParts` | methods | `bool SignatureOrder.IsMoreSpecific`, `bool SignatureOrder.PrefersFixedTypeArity` | Pure but for the questions asked | Definitions through `IRankingRelations` | False or zero is a tie | A list per side for a function type, as before |

`OverloadResolution` keeps the signatures its callers use: `Select`, `RankConstructors`, `CompareConversions`,
`MoreSpecificSignature` and `PrefersFixedTypeArity`.

## Questions asked of other paths

| Question | Answered by |
|---|---|
| `IRankingRelations.IsIdentity`, `IsNarrower` | `ConversionRelation` |
| `IRankingRelations.AgreesUpToUnknownValues` | `ConversionClassifier` |
| `IRankingRelations.ArrayElement`, `OptionalInner`, `IsVoid` | `LiteralBinder`, `OptionalUnion` |
| `IRankedCall.CompareContextual`, absent for an argument that has a type of its own | `TupleLiteralConversion`, `ILambdaTrials` |
| `IRankedCall.Normalized`, `EnumNumber` | `ConversionClassifier`, `OverloadResolution.EnumNumber` |
| `IRankedCall.CompareForms` | `CallForm.Prefer` |
| `IRankedCall.Accepts` | The `accepts` callback of `RankConstructors` |
| `IRankedCall.HasExtensionRival`, `MeetsConstraints` | `ExtensionRanking`, `AdmitsConstraints` |
| `IRankedCall.AreDistinguishable`, `ClosingCount` | `OverloadFailure`, `DefaultOverloads` |

## The bridge

| File | Role | Removed when |
|---|---|---|
| `ConversionOrder`, `SignatureOrder` and `OverloadRanking`, each `.ProgramModelSeed.cs` | Seed twins for the default build | The default build starts from a Mist compiler (MIST-1061 and the bootstrap) |
| `OverloadResolution.Ranking.cs` | Closes constructors, answers `IRankedCall`, turns an outcome into an `OverloadChoice<T>` | Applicants, call forms and choices are Mist's |
| `OverloadResolution.Signature.cs` | The two signature rules for callers that hold an `IOverload` | Members are Mist's |
| `RankingRelations.cs` | Answers `IRankingRelations` | Conversion classification is Mist's |

## Cost

No iterator became a list on this path. Measured on an Apple arm64 machine with .NET 10, over the Debug compiler
assemblies, 100,000 iterations per sample after warm-up. Each time is the best of fourteen samples from two runs on a
busy machine, so a difference of a few hundred nanoseconds is noise. The bytes are exact.

| Operation | C# before | Seed twin | Mist slice |
|---|---|---|---|
| Select between two methods | 4,393 ns, 6,744 B | 4,311 ns, 6,808 B | 4,425 ns, 6,840 B |
| Select among four methods that tie in part | 26,373 ns, 20,760 B | 21,130 ns, 20,824 B | 22,040 ns, 20,856 B |
| Select by the signature tie break | 7,173 ns, 8,448 B | 7,002 ns, 8,512 B | 6,569 ns, 8,544 B |
| Rank two constructors | 1,439 ns, 1,728 B | 1,689 ns, 1,872 B | 1,503 ns, 1,904 B |
| `MoreSpecificSignature` from outside ranking | 95 ns, 0 B | 130 ns, 48 B | 128 ns, 48 B |

The added bytes are the call adapter, the outcome and the admitted list. They do not grow with the arguments.

## Proof

| Claim | Where |
|---|---|
| Order of evaluation, maxima, tie breaks, admission and the three outcomes | `OverloadRankingContractTests`, Tier 1 |
| The slice came from the selected assembly, and `Mist.Core` holds no twin of it when Mist's is selected | `OverloadRankingContractTests`, Tier 1 |
| A constructor keeps its selected declaration, ambiguity order and failure set | `ConstructorRankingTests`, Tier 1. It passes unchanged on the C# before the port |
| Methods, extensions, erased lengths, captures, stated arity and the diagnostics | The suites that held them before, on both builds |
