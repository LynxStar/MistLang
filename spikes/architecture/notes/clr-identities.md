# MIST-4699 — CLR type identities

Two tables held 60 import pairs and 30 emission pairs. They repeated 23
exact pairs and listed 34 delegate arities individually.
[WellKnownTypeMap](../../../Source/Mist/Backends/CSharpTranspiler/AmbientProvider/WellKnownTypeMap.cs)
now declares 34 identities once. It derives both read-only indexes from
each declaration's direction.

| Direction | Declarations | How the CLR name is formed |
| --- | ---: | --- |
| Both, same metadata name each way | 23 | Translate the Standard name into its CLR namespace and arity. The two spans erase the length slot. The metadata name for the array base erases both slots. |
| Both, delegate family | 1 | Import Func with zero through sixteen parameters plus one result slot. Emit the bare family name `System.Func`. |
| Import only | 4 | Void, non-generic Task and ValueTask, and Action with zero through sixteen parameters and no result slot. Zero parameters give the unnumbered `System.Action`. |
| Emit only | 6 | Math, Console, Convert, Type, Regex and List keep their explicit emission direction. |

## Readers

- `AmbientTypeProviderV2.ResolveWellKnownTypes` uses each import's
  Standard declaration to resolve the existing instance. Registration still
  excludes names generic on either side from qualified CLR lookup.
- `AmbientTypeResolver.NominalDelegate` reads the family flag on the import.
  Other delegates keep their nominal identity. The resolver still fills
  missing length arguments with an unknown value.
- `ClrSpelling.MetadataName`, `MistNames` and `IsListed` use the emission
  index. Target-stored projections still look up their source declaration.
  `NameIntrinsicRuntimeTypes` and `NamedIntrinsics` use those names for
  runtime storage and metadata. The emitter's `TypeClasses`,
  `SuppliedTypes` and `Representation` keep their separate decisions
  about supplied contracts, closed types and non-generic names.

## Tests and fields

- Tier 1 adds four checks for names outside the two delegate families.
- Tier 2 replaces 38 alias rows, one comparison with their duplicate list,
  and 34 delegate rows with 13 cases. One checks import, spelling and
  qualified lookup across the non-delegate imports. Six independent
  examples cover a primitive, both spans, Array and two emission-only
  types. Six check the endpoints and an interior arity of each family.
  These cases use a hand-built model with no assemblies loaded.
- No cases added or removed at higher tiers. Two fixture loops read the
  new import value. The missing-name checks and Standard declaration
  checks remain.

No new field or settable property is written outside initialization or
construction. The compiler has no thread-static, thread-local or async-local
fields. The `AsyncLocal` reference in `TreeBuilder.Contexts` describes
generated C#.

## Compatibility

This is a restructuring with no corrections or new programs. No reader
needed an exception. No diagnostic, baseline, owner document or Storm
source changed.

A comparison of the compiled tables against `911735199` matched all 60
imports in registration order, including delegate classification, and all
30 spellings by Mist name. The two .NET 10 CLI builds produced identical
relative paths and bytes for all 1,343 C# files emitted for
`AllFeaturesV2` (2,288,619 bytes). Both runs matched the 112,314-byte
stdout baseline with empty stderr.

The same builds matched exit status, stdout and stderr byte for byte
under `mist run --quiet` for 472 projects. These included 125 samples,
293 staged programs, 39 staged facts programs and 15 architecture
programs. The samples retained three library refusals (MIST0450) and
four missing entry points (MIST0108). All three libraries built with
empty stdout and stderr. Both `mist test` runs for `Testing` passed
five cases. Only the runner's restore time (196 and 149 ms) and test
duration (15 and 16 ms) differed.

A second comparison against `e720f5981` after rebasing matched all 90
lookup entries, all 1,343 generated C# files and all three CLI results
for `AllFeaturesV2` and the 16 architecture programs then on main.
This includes the concurrent context correction. On both sides
`PureQualifiedSlotContext` succeeded and `PureQualifiedSlotContextMismatch`
exited 1.

## For the owner

None.
