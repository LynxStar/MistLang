# Slice: what a written receiver answers for a name

The [requirements](../requirements.md) and the [design](../design.md) govern this slice. Its task is MIST-5012. The
behavior is requirement 4 of [extension-method-binding](../../extension-method-binding/requirements.md), requirements 9
to 11 of [unknown-type](../../unknown-type/requirements.md) with
[unknown-readonly-semantics](../../unknown-readonly-semantics/requirements.md), and the property subpatterns of
[pattern-matching](../../pattern-matching/requirements.md).

**Path.** It starts where a binder already knows which type to ask: a qualified access, a member named by an
initializer, a property subpattern, a conditional access and a Drop. It covers which type answers for the one written,
the order in which the sources of members are asked, which methods of a group survive, which member is storage, and
which refusal is reported. The sources themselves are not in it: the [inherited walk](inherited-member-lookup.md),
[candidate merging](lookup-groups.md), [the unknown filter](unknown-view-filtering.md), spread projections, extension
lookup, receiver access and CLR lifting keep their own slices or stay C#.

The implementation is `MemberRouting.mist` and `AmbiguousMembers.mist` in
`Source/Mist.ProgramModel/Construction/Binding/`.

## Mapping

"Borrowed" has the meaning the design gives it. Nothing here outlives the access being bound, except the result object
the access keeps.

| C# helper | Form | Mist contract | Ownership and lifetime | Identity and equality | Errors | Evaluation and allocation |
|---|---|---|---|---|---|---|
| The eight arguments of `Resolve` | optional arguments | `readonly struct MemberRequest`: `Type`, `Name`, `Node`, `AdmitsInstance`, `AdmitsStatic`, `HasCallSite`, `AllowsProperties`, `ReportsMissing` | Type and node are borrowed | Not compared | None | No allocation. The two `Admits` flags are the four values of `MemberVisibility` |
| `MemberLookup` | record struct | The existing `MemberAnswer`: `Found`, `Constructed`, `IsReported` | Borrowed | By reference. `Constructed` is the construction the written type normalizes to | `IsReported` is kept with an unusable result | No allocation |
| `Answering(type)` | static | `IMistType MemberRouting.Answering(IMistType, ITypeReading)` | Pure | Returns the entity it reaches | None | One alias, then one refinement, lifted value, unknown value or capture. Neither step repeats |
| `Resolve(...)` | static | `MemberAnswer Resolve(MemberRequest, IMemberSteps, ITypeReading, IMemberFacts)` | The steps live for one lookup | The found object is the source's own unless methods were removed or added | A type that is no model type answers nothing, without a construction or a report | Declared members, unknown filter, reachability, projection, extensions. Each later source is asked only on a miss, because asking one can intern types |
| `UnknownViews.Filter` and `FilterExtensions` | `out` | `readonly struct VisibleMembers`: `Found`, `Hidden` | Borrowed | `Found` is the original group when nothing was removed | Absent `Found` is a miss. The first refusal is kept, a declared one before an extension one | One call for each group judged |
| `Reached(...)` | static | Private to the rules, over `Reachable(found)` and `Regroup(found, methods)` | `Regroup` makes a new group with the paths of the old one and nothing else of it | The same group when every method is reachable | No reachable method keeps the declared group for Stage 5, unless an extension method answers | Extensions are asked without properties, and asked again by the miss that follows, as before |
| The universal `ToString` branch | static | Private to the rules, over `UniversalToString()` | One new list of both groups' methods | Declared methods first, in order | None | Asked only for an existing group seen from an instance with a call site and no parameterless `ToString` |
| `ResolveExtensionMethods(...)` | static | `MemberAnswer ExtensionMethods(IMistType, IExtensionSteps, ITypeReading)` | Borrowed | As `Resolve` | Never reports | The lookup precedes the normalization |
| `StorageLookup` with its `init` | record struct | `readonly struct StorageAnswer`: `Type`, `Found`, `IsReported` | Borrowed | By reference | An absent type is a member that is no instance storage, or one already reported | No allocation |
| `ResolveStorage(...)` | static | `StorageAnswer ResolveStorage(MemberRequest, IStorageSteps, ITypeReading, IMemberFacts)` | The closing is borrowed for the call and recorded by the registry | The record holds the same substitution the type is closed with | As `Resolve` | The request has no call site, so nothing widens it. Close, record, apply, then lift |
| `StorageName(found, written)` | static | `string StorageName(LookupResult, string, IMemberFacts)` | Pure | None | None | The field's own name only on a tuple newtype |
| `IsStaticStorage(found)` | static | None | | | | No caller. Removed; the [initializer](object-initializer-binding.md) and [subpattern](property-pattern-binding.md) slices decide it |
| `AnswersMembers(type)` | static | `bool AnswersMembers(IMistType, ITypeReading, IMemberFacts)` | Pure | None | False for the error type, `unknown`, a type that is not projected and a rejected newtype | The newtype is asked last |
| `Report(...)` | static | Private to the rules, over `ReportHidden`, `ReportMissing` and `ReportAmbiguous` | None | None | At most one report, and none for a type that answers no members | The withheld frames are collected only for a miss that is reported |
| `Describe(ambiguous)` | LINQ iterators | `IReadOnlyList<CandidateSymbol> AmbiguousMembers.Describe(AmbiguousResult, ICandidateReading, ITypeReading)` | Caller owns the list | Value: `Identity` and `Spelling` | An unknown kind is named by its class | Eager, as the sequence built from it was. Candidate order, with a group's methods in place |

`MemberResolution` has no source `out` parameter of its own and no iterator method. `MethodGroupResult` and `Scope` stay
C#, so a group crosses as its `LookupResult` and the call site as a flag.

## Temporary C# boundary

| File | Role | Removed when |
|---|---|---|
| `MemberRouting.ProgramModelSeed.cs`, `AmbiguousMembers.ProgramModelSeed.cs` | Seed twins for the default build | The default build starts from a Mist compiler |
| `MemberResolution.cs` | The callers' signatures, and the two results as C# types | `BuilderContext`, `Scope` and the binders are Mist's |
| `MemberSteps.cs` | Asks each source, rebuilds a method group, closes and records storage, and sends the typed diagnostics | `MethodGroupResult`, the lookup engines, `TypeSubstitution` and the diagnostic bag are Mist's |
| `MemberFacts.cs` | Tells the C# type classes apart, asks `PriorFailure`, `CloneDerivation` and `ExtensionLookup` for a fact each, and reads an ambiguous candidate | Those classes and the other scopes' results are Mist's |

## Cost

Measured through `MemberResolution` on an Apple arm64 machine with .NET 10.0.13 and Debug assemblies: the best of seven
runs of 20,000 calls after 3,000 warm-up calls. The receiver is a construction with one type argument. Bytes are exact;
the machine was shared, so the times only show that no row changes by an order of magnitude.

| Operation | C# at 50897df8e | Seed build | Mist build |
|---|---:|---:|---:|
| A field | 1,326 ns, 1,504 B | 1,600 ns, 1,568 B | 1,538 ns, 1,688 B |
| A method | 6,671 ns, 4,360 B | 3,574 ns, 4,424 B | 2,965 ns, 4,584 B |
| A method of a view closed with `unknown` | 6,363 ns, 5,256 B | 3,429 ns, 5,320 B | 3,530 ns, 5,536 B |
| `ToString` joined with the universal one | 3,498 ns, 5,792 B | 3,523 ns, 6,064 B | 2,969 ns, 6,248 B |
| An extension method, after a miss | 2,061 ns, 3,872 B | 2,032 ns, 3,936 B | 1,798 ns, 4,104 B |
| A miss that is not reported | 1,056 ns, 1,704 B | 1,314 ns, 1,768 B | 1,101 ns, 1,888 B |
| Extension methods alone | 944 ns, 2,552 B | 1,083 ns, 2,608 B | 869 ns, 2,656 B |
| The storage of a field | 1,277 ns, 2,080 B | 1,939 ns, 2,152 B | 1,208 ns, 2,272 B |
| `Answering` | 8 ns, 0 B | 22 ns, 0 B | 17 ns, 0 B |
| Describe a field and two methods | 2,165 ns, 3,408 B | 1,940 ns, 3,400 B | 1,808 ns, 5,168 B |

The seed build adds the steps object, 56 to 72 B for a lookup, and the joined list for the universal `ToString`. The
Mist build also runs every earlier slice in Mist, so its column is not this slice's cost alone. Mist boxes the operands
of an enum `==`, so the forms are compared as bytes.

## Proof

| Claim | Where |
|---|---|
| The order of the sources, reachability, the first hidden member, the universal `ToString`, silence, spans, normalization, and the storage steps | `MemberRoutingTests`, Tier 1, on recorded steps |
| The selected assembly decides, and the compiler holds no twin beside it | The same class, Tier 1 |
| The adapters over real entities: a protected method against an extension, storage that does not widen, CLR lifting, a silent `Clone`, and every kind of ambiguous candidate in order | `MemberResolutionBindingTests`, Tier 2. It passes unchanged on the C# base |
| Inherited paths and universal candidates | `UniversalToStringExtensionLookupTests`, Tier 2 |
| Views closed with `unknown` | `UnknownViewMemberBindingTests`, Tier 2 |
| Withheld members and recorded closings | `FrontendDiagnosticProducerTests` and `MemberClosingRecordingTests`, Tier 2 |
| Everything else is unchanged | The full suite on both builds |
