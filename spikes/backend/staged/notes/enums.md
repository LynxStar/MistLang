# MIST-4605 · Enums in the staged C# emitter

Compared `8663bd457` and the implementation at `40ef73e59` on
`spike/staged-enums`. Two more whole samples run on staged.
`samples/Enums` prints 2,360 bytes and `samples/EnumReadonlyRestriction`
prints 1,582. Both previously stopped at MIST0736 for an enum declaration.
Both now exit 0 with empty stderr and byte-identical stdout on the two pipelines.
The subsequent test-only change at `03bfe40d3` updates the earlier storage
refusal in `HeldStorageTests` to require value storage for integral enums.
The newtype refusal remains covered.

## Coverage

The [census](../CENSUS.md) runs through stage 4. A row below counts the
original bodies carrying that refusal. A body can occur in several rows.
The last column counts entire bodies, including all their statements.

| Original refusal | Before | Status and reason | Now lowered from this row |
| --- | ---: | --- | ---: |
| `type: enum` | 49 bodies, 883 statements | Brought over. An enum travels by value, including when closed over a type parameter. | 31 bodies, 355 statements |
| `access: enum member` | 40 bodies, 818 statements | Brought over. A static read names the selected member and its closed owner. | 24 bodies, 347 statements |
| `type: optional of enum` | 9 bodies, 230 statements | Brought over. Nullable storage separates absence from member zero, including for a class payload. | 4 bodies, 133 statements |
| `declaration EnumType …` | 50 declarations | Brought over for all 50 top-level declarations. Nested and generic declarations remain partial. | 50 declarations |

None of the four original refusal strings remains. Reaching more bodies
also exposes `NestedScoping.Outer.Status` and `NestedScoping.Registry.Category`.
Both stop at `nested or generic enum`. A method can lower and still refer to
a declaration outside the supported layouts.

| Census measure | Before | After |
| --- | ---: | ---: |
| Reached bodies | 2,148 | 2,226 |
| Lowered bodies | 1,486 | 1,592 |
| Refused bodies | 662 | 634 |
| Reached statements | 10,436 | 10,520 |
| Lowered statements | 3,473 | 3,903 |
| Refused statements | 6,963 | 6,617 |
| Check rejections | 0 | 0 |
| Crashes | 0 | 0 |
| Waiting members | 71 | 75 |
| Distinct body blockers | 291 | 271 |
| Distinct declaration refusals | 344 | 299 |

Matching by closed owner, member signature and origin keeps all 1,486 old
successes. Of the old refusals, 32 bodies with 356 statements now lower.
Another 74 bodies with 74 statements enter and lower, including 63 enum
initializer bodies. The four newly reached refusals are two closings of
`EnumObjects.Program.Again` at defaulted arguments and two closings of
`NestedScoping.Box.Wrapper.Info` at a type literal and the `Name` getter.

### What still stops the 18 original bodies

| Bodies | Remaining obstacles |
| --- | --- |
| `BitwiseOperators.RunDemo` | Local functions, primitive bitwise operations, from-end and regex patterns |
| `ClrFlags.ArrayDemo`, `PositionDemo` | Arrays, supplied calls with omitted arguments and generic conversions or tests |
| `ClrFlags.AttributeDemo`, `ClrCallDemo` | Type literals and missing supplied getters for `ValidOn` and `InvariantCulture` |
| `ClrFlags.ChangeDemo`, `ChangeOrderDemo`, `UnnamedDemo` | Property and indexer reads or writes |
| `EnumObjects.Exchanges`, `Json` | Primitive boxing, supplied generic collections, omitted arguments and iteration. The queue also refuses supplied generic `Interlocked.Exchange`. |
| `EnumTypeArguments.Json`, `RunDemo`, `Values` | Supplied generics, the `Converters` getter, a nested enum in `Panel<int>` and enum arrays |
| `OptionalDefaultability.RunDemo` | Other default expressions |
| `PackedTypes.EnumDemo.Run`, `PackedTypes.Program.RunDemo` | Initializer blocks, arrays, property operations, other casts and calls |
| `StampableTypes.ShowDefaults` | Arrays and omitted arguments |
| `TuplePatternMatching.RunDemo` | Tuple conversions and patterns over tuple values |

The existing standalone getter restriction also stops the whole
`EnumObjects` and `EnumTypeArguments` projects. This change leaves generic
.NET calls, enum arrays, general property lowering, nested declarations
and packed containers to their respective areas. It reuses the staged
boxed union representation for the two-way primitive and string payloads
in the samples. Wider union layouts remain outside this coverage.
The generated JSON constructor is present, but the whole JSON and
interlocked sample still cannot run on staged.

## Programs and decisions

All seven [programs](../programs/) exit 0 with empty stderr on both
pipelines. The stdout comparisons use the complete streams.

| Program | Observable distinction | Bytes |
| --- | --- | ---: |
| `EnumPlain` | A nonzero default, byte numbering, a 64-bit value, ordering and exhaustive switch | 55 |
| `EnumComparisons` | A field starts at `High`, a constrained generic prints its name, and either side of a comparison can supply the member | 76 |
| `EnumOptional` | Lookup reads once, failure prints `[Void]`, and a successful pattern binds its member | 69 |
| `EnumPayloads` | Computed member values run once. Equal members keep their names, lookup picks the first, and boxed tests preserve nominal identity. | 93 |
| `EnumFlags` | Exact and containment tests differ. Skipped bits read off, an unknown bit fails, the signed high bit is `-128`, and mutation leaves iteration unchanged. | 86 |
| `EnumClr` | An unnamed .NET bit survives and iteration skips it | 46 |
| `EnumWide` | A three-byte round trip, a set above bit 64, an 8,096-byte reservation, named sets and a packed newtype copy | 105 |

The [enum answers](../FACTS.md#enum-answers) keep comparison, lookup
order, flag masks, iteration and formatting order in analysis. The
emitter represents ordinary integral constants with C# enums. A readonly
value type keeps a position and one stored payload per member when native
storage cannot preserve the names. Packed values outside native layouts
use explicit byte offsets and the declared size. The wide probe checks
the values and text. The storage test checks offsets and size directly.
A separate probe with `public packed(65536) enum Oversized { Low, High }`
exits 1 with empty stdout on both pipelines. Above 65,535 bytes, `FlagLayout`
uses the staged refusal MIST0736 under [rule 6](../STAGES.md#seven-rules).
Standard reports the specific MIST0733 from the
[packed types specification](../../../../specs/packed-types/requirements.md).

## Size

Physical C# lines from `git diff --numstat 8663bd457 40ef73e59`, excluding
tests, probes and Markdown. The denominator is the 430 additional lowered
statements, including newly reached initializers.

| Scope | Added | Removed | Net | Added per statement |
| --- | ---: | ---: | ---: | ---: |
| Staged emitter | 842 | 29 | 813 | 1.96 |
| Analysis | 151 | 1 | 150 | 0.35 |
| Both | 993 | 30 | 963 | 2.31 |

Net growth is 2.24 lines per additional statement. Counting only the
356 statements in previously refused bodies gives 2.79 gross lines each.

## Stopping results

1. **No missing analysis answer.** `EnumSemantics.Compare` distinguishes
   same-member or equal-payload tests, boxed equality, numeric or other
   underlying comparisons and flag containment. `EnumFacts` exposes those
   decisions and `ConversionFacts` projects the routes in `ValueConversions`.
   The existing diagnostic rules and standard emitter are unchanged.
2. **No rule depends on the expression’s location.** `EnumRead` uses
   the selected `EnumMember`. `EnumCompare` consumes the same answer for
   operators, `is` and switch arms. Exactness comes from the bound
   comparison pattern. The same conversion path serves assignments,
   arguments and returns.
3. **No forbidden mechanism.** The two searches in [STAGES.md](../STAGES.md#the-facts-interface)
   found only `using Mist.ProgramAnalysis.Content;` outside the door
   and zero references to the old emitter namespaces or thread-static state.
   A queued initializer has its member as identity. The ordinary
   `BodyCheck.Lower` path checks it before the queue follows its references.

## Verification

The staged regression set covers the 51 existing programs, three call
observation probes and five previously running samples. Before and after,
50 exit 0, eight give the same MIST0736 message and `ConstructorThatThrows`
exits 134 with the same exception. The exit codes, stdout, stderr and
152 generated C# files match byte for byte.

Of seven further samples, `ClrFlags` retains its refusal at `Rights`.
Six previously stopped at enum declarations. Two now run, two stop at
the `Mode` property, `PackedTypes` stops at the `Number` property and
`BitwiseOperators` stops at a primitive bitwise operator. Standard
`AllFeaturesV2` exits 0 with empty stderr and matches all 112,314 bytes
of the checked-in baseline.

The .NET 10.0.113 solution build has zero warnings and errors.
`dotnet format Mist.slnx --verify-no-changes` exits 0 with no diagnostics.
All 12 Tier 1 cases in `EnumSemanticsTests` and `EnumStorageTests` pass
with hand-built inputs. The rebuilt CLI reproduces the same census file and
the same output from all nine comparisons.

The unfiltered `dotnet test Mist.slnx` run at `03bfe40d3` passes all
39,713 tests across four assemblies, including the updated Tier 1 storage
checks and the Tier 6 baseline. The ledger at
`TestResults/ledger/20261227-061332-4-sKV8OC` records zero skips and an
empty failure file.

## Incidental observation

`DeclarationShapeAnalyzer` rejects equal written constants with MIST0167, although [enum requirement 4.4](../../../../specs/enums/requirements.md) allows them. `EnumPayloads` exercises equal computed values.
