# Slice: diagnostic locations and occurrences

**Path.** It starts at a node's origin or a location a producer built, and at the arguments of a report. It ends at a
verdict: where the finding is, which frames explain it, and which compiler faults go with it. Work item: MIST-4925,
under MIST-1061. It serves requirements 5, 7 and 8 of [the diagnostics spec](../../diagnostics/requirements.md).

The Mist sources are in `Source/Mist.ProgramModel/Common/Diagnostics`. Each has a seed twin of the same name in
`Source/Mist/Common/Diagnostics`, ending in `.ProgramModelSeed.cs`.

## Mapping

"Borrowed" means the helper keeps the reference it was given and never changes it. The path has no source `out`
parameter of its own, and no iterator. `Breach` called `TryParse(out, out)`; it reads the `TemplateParse` result of
[the template slice](diagnostic-templates.md) instead.

| C# helper | Form | Mist contract | Ownership and lifetime | Identity and equality | Errors | Evaluation and allocation |
|---|---|---|---|---|---|---|
| `Fault(source, start, length)` | function | `string? LocationRules.Fault(ISourceFile file, int start, int length)` | Borrows the file for one call | Value | The exact fault text. The end is 64-bit | No allocation when the span fits |
| The switch of `Place(location, frames)` | record patterns | `string? LocationRules.Fault(LocationReading location)` | `LocationReading` is a struct that borrows its file | Not compared | As above. An `Unplaced` reading has no fault, and a point has no length | No allocation when it fits. C# returns the same location object |
| `Location.Contains` and `Extent` | function returning a tuple | `bool? LocationRules.Contains(LocationReading outer, LocationReading inner)` | Borrowed for one call | Files by `IsSameFile`, which is `SourceIdentity` equality | Absent unless both are a range or a point. C# then compares the records | The file is compared first, as before. No allocation |
| `ResolveLocation(node, span)` | switch over records | `OriginTrace OriginChain.Resolve(NodeOrigin? origin, int start, int length, IOriginReader reader)` | Caller owns the trace; origins are borrowed | Origins by reference | `Absence` when `File` is absent, and `Fault` for a misfit | Eager. One trace and one list more than before |
| `ResolveSyntheticChain` and its `HashSet` | loop | Private `Follow` | The visited list lives for one walk | By reference, so two equal links are not a cycle | `CutDepth` and `IsCyclic` say how a chain was cut. The limit is 100 | Reasons outermost first, at most 101. A scan replaces the hash table |
| `Breach(descriptor, values)` | function | `string? ArgumentSchema.Breach(ISchemaArguments arguments)` | Borrowed for one call | Kinds by number | The first breach, in the order below | Stops at the first |
| `Malformed`, `Payload` | recursion over records | Private, over `ISlotValueReading` | Borrowed | Kinds by number | The first null, foreign or missing item, named by its path | One reader per value visited |
| `ValidateRelated(related, ref boundsFault)` | `ref` and record copies | `OccurrenceVerdict.MisplacedRelated`, positions in order | Caller owns the list | Related locations that fit stay the same objects | The first fault is kept | Without a misfit, the input array is used and not copied |
| `Create` | record copies with `with`, a builder | `OccurrenceVerdict OccurrenceValidation.Validate(string? resolvedFault, LocationReading primary, ImmutableArray<LocationReading> related, ISchemaArguments arguments)` | Caller owns the verdict | By reference | `Breaches`, in the order they are reported | One verdict, two lists and one object per breach |

The public signatures of `DiagnosticHelper`, `Location` and `DiagnosticFactory` are unchanged.

Kept as before:

- A schema breach is reported before a bounds fault, and there is at most one of each.
- A fault the producer already resolved wins over every other, even when it is empty, and its location is always
  absent. Then comes the primary location's fault, then the first related one.
- A breach takes the occurrence's final location, frames and analyzer name, but not its cause, provider code or related
  locations.
- The schema is checked in this order: template, missing position, argument count, then each slot for null, kind,
  element kind and payload. Without placeholders nothing is checked. A positional template checks every argument,
  including one it does not name.
- A synthetic root that is missing, foreign, a test or a misfit keeps the frames that led to it.

## The bridge

All paths are under `Source/Mist/Common`.

| File | Role | Removed when |
|---|---|---|
| `Diagnostics/LocationRules`, `OriginChain`, `ArgumentSchema` and `OccurrenceValidation`, each `.ProgramModelSeed.cs` | Seed twins for the default build | The default build starts from a Mist compiler |
| `Diagnostics/OriginReader.cs` | Reads the three origin records | `ParsedOrigin`, `SyntheticOrigin` and `TestOrigin` are Mist's |
| `Diagnostics/SlotValueReading.cs` | Reads one slot value | `SlotValue` is Mist's |
| `Diagnostics/DescriptorArguments.cs` | The template slice's adapter, which now also gives kinds and values | `MistDiagnostic` and `SlotValue` are Mist's |
| `Location.Reading` in `Diagnostics/Location.cs` | Reads a location's file and span | `Location` is Mist's |
| `ISourceFile` on `Source/SourceIdentity.cs` | Gives the path, length and equality of a file | `SourceIdentity` is Mist's |
| `Diagnostics/DiagnosticHelper.cs`, `DiagnosticFactory.cs` | Build locations, frames and occurrences from a verdict. They decide no validity | Those records are Mist's |

`SlotValueReading` is a separate object because `SlotValue` is a public, unsealed record. Implementing the contract on
it explicitly is CA1033 in the Mist build, where the contract is public.

## Cost

Best of nine rounds after warm-up, in the better of two runs, in a Release harness over the Debug compiler assemblies, on
an Apple arm64 machine with .NET 10. Other work ran on the machine, so read small time differences as noise.

| Operation | Before | Seed twin | Mist |
|---|---|---|---|
| Resolve a parsed origin | 42 ns, 56 B | 60 ns, 144 B | 63 ns, 144 B |
| Resolve through two synthetic links | 112 ns, 440 B | 176 ns, 592 B | 172 ns, 496 B |
| Resolve through 100 links | 3.0 us, 12,792 B | 8.8 us, 8,720 B | 15.7 us, 8,624 B |
| A range contains a point | 59 ns, 0 B | 74 ns, 0 B | 74 ns, 0 B |
| Create with one slot | 413 ns, 1,120 B | 462 ns, 1,152 B | 571 ns, 1,696 B |
| Create with a sequence, an optional and two related locations | 968 ns, 2,240 B | 1,162 ns, 2,440 B | 1,622 ns, 4,488 B |
| Create with a schema breach | 874 ns, 2,288 B | 1,036 ns, 2,448 B | 1,356 ns, 4,120 B |

The reference scan is quadratic in the chain, which the limit bounds. Mist refuses `ReferenceEqualityComparer.Instance`
as the comparer of a `HashSet`, so the walk keeps a list and compares references itself.

## Proof

| Claim | Where |
|---|---|
| The selected assembly holds the decisions, and `Mist.Core` holds no twin beside it | `OccurrenceContractTests`, Tier 1 |
| Exact fault text, 64-bit ends, mapped and manifest ranges, containment, the depth limit, unusable roots, schema order and nesting, breach order, producer data | `OccurrenceContractTests`, Tier 1 |
| Callers are unchanged | `FactorySchemaValidationTests`, `FactoryLocationBoundsTests`, `FactoryRelatedLocationBoundsTests` and `LocationResolutionTests`, unedited, on both builds |
| Failed names keep their anchors, and valid programs their output | `ProgramModelTargetTests`, Tier 4, and the full suite on both builds |
