# Generics in the staged emitter

At `ea9092f26`, 6,196 statements lowered. Now **6,914** do, a gain of **718**.
All 2,306 lowered bodies passed the check. The standalone comparison gained
**12 matches**, including the test library. The remaining limit most visible
in this work is a supplied list that owes releases for its elements.

## What crossed the boundary

| Original refusal | Result | Evidence and limits |
| --- | --- | --- |
| Generic construction | Partial | Known arguments reach closed copies, including nested Mist types, supplied storage and ownership projections. Of 61 blocked bodies with 1,042 statements, 40 with 432 statements now lower. The other 21 hit further obstacles below. Borrowed list elements work. Supplied storage that needs an element release chain gets a named refusal. |
| Construction of a type parameter | Brought over | All 22 bodies and 23 statements lower. The closed view selects the constructor from the substituted signature. The two overloads in `GenericsConstraints` select different constructors. |
| Call through a constraint | Brought over | All six bodies lower. `MemberRun.Implementation` identifies the method. Accessors use the closed conformance answer. An unconstrained use of an unresolved associated slot still lacks storage. |
| Supplied generic methods | Brought over | No declaration refusal remains for the 19 closed keys of `Empty`, `FirstOrDefault`, `Sort`, `GetValues` and `SizeOf`, or the additional `Exchange` key in the census. `Testing` exercises `Equal` separately. The printer retains CLR names and explicit type arguments. Declaration reach alone does not prove a whole caller runs. |
| Default expression | Partial | Both originally stopped samples run. Four of six stopped census bodies now lower. Text, intrinsic zeros, enum defaults, field initializers, literal block entries, nested bindings and readonly storage work. Computed entries, overriding an initializer, owned fills, some base defaults and unsupported storage such as tuples and ambient DateTime can still be refused. |
| Generic method call | Brought over | Both census bodies lower. Projected generic extension calls work. Stated and inferred arguments close Mist copies and supplied signatures. Reference receivers and calls needing the separate argument machinery remain limited. |
| Generic enum | Brought over for a generic enclosing type | The grammar places the parameters on the enclosing declaration. Each closed owner has its own enum, payload and default. `GenericsEnum` uses two owners. The gate for an open declaration remains. |
| Abstract conformance to a supplied contract | Partial | All three original conformance cases clear. `GenericsContracts` dispatches through IDisposable and IComparable. Explicit CLR forwarding includes the enumerable and enumerator adapters. Generic contract methods, setters and indexers on supplied contracts still get named refusals. |
| Supplied nested type and list base | Brought over | A nested CLR type retains the closed outer type. A supplied base contributes its actual storage type even without emitted fields. `Iterators`, `GenericsNested` and `GenericsClosed` run. List element releases are a separate limit. |

The existing declaration queue and structural closing keys still make one
Mist copy per reached argument set. A supplied definition stays external.
The extension carrier reconstructs a static supplied signature with the
receiver first. The ordinary input actions settle evaluation order. This is
the portion of call lowering needed for supplied generic extensions.

## Census and cost

I ran the [census](../CENSUS.md) on `samples/AllFeaturesV2` under SDK
10.0.113 at the starting revision and with the changes. The counts cover
the first four stages, including the check between lowering and waits.

| Measure | Before | After |
| --- | ---: | ---: |
| Bodies lowered / reached | 2,186 / 2,680 | 2,306 / 2,718 |
| Statements lowered / reached | 6,196 / 11,601 | 6,914 / 11,671 |
| Bodies refused | 494 | 412 |
| Statements in refused bodies | 5,405 | 4,757 |
| Bodies of at least 20 statements lowered / reached | 44 / 110 | 54 / 110 |
| Distinct declaration refusals | 30 | 9 |
| Check rejections / crashes | 0 / 0 | 0 / 0 |
| Waiting members | 91 | 93 |

Comparing owner, signature, origin and statement count, no previously
lowered body was lost. The 120 additional lowered bodies include 38 newly
reached bodies. Two inherited field initializer refusals remain and seven
closed list release chains are now visible. The census can lower a caller
whose declaration dependencies are refused. A normal build stops at the
first such refusal.

I took the union of the original body rows for generic construction,
parameter construction, constraint calls, default expressions, generic
calls, generic access through a base and base constructors without layout.
Of those 102 bodies, 77 now lower. Here is one remaining reason per body,
grouped by the first reason in the census file. A body may have several.

| Bodies | Remaining reason | Sites |
| ---: | --- | --- |
| 4 | Spread, variadic or defaulted arguments | Both enum JSON methods, AncestorEntries, SizedChoices |
| 4 | Conversions between closed types or to unknown | NestedAllocations, StoredAncestors, BodySites, Literals |
| 1 | Closed abstract conversion | Refinements |
| 3 | Initializer blocks | ClassAncestorEntries, StandardList Indexed and Stored |
| 2 | Generic access through a base | Both updating meter Add methods in RuntimeDependentValues |
| 3 | Capture or context machinery, or an unsupported field place | GridValues.Captures, Boundary, GridBox.Values |
| 3 | Coalescing, a function value or a local function | FirstClassFunctions Filter and RunDemo, Purity Spread |
| 2 | Loan of an optional owned struct or a clone expression | LendableComposites and Ownership.DefaultDemo |
| 3 | Output argument, bitwise assignment or index expression | AssemblyTypeProvider, BitwiseOperators and StandardSurface |

Production C# additions from `git diff --numstat ea9092f26` are **515** in
`Staged/` and **127** in `ProgramAnalysis/`. The combined 642 additions
are **0.89 lines per newly lowered statement** (642 / 718). Deletions are
68 and 4 respectively. These figures exclude tests, programs and notes.

## Observable results

The [sample comparison](../samples.sh) covers 124 projects. It moved from
42 matches and 82 refusals to 54 matches and 70 refusals, with zero
differences and zero failed compilations in either run. The original 42
kept their output. Ten additional executables match byte for byte.

- `AdhocRefinementConstraints`, `ArityOverloads`, `AssociatedTypes`
- `ConstructorConstraintSignatures`, `DefaultKeyword`, `ExtensionMethodBinding`
- `GenericAbstractMembers`, `GenericConstraints`, `Iterators`, `OptionalDefaultability`

The other two matches are `CSharpReferences/Lib` (both builds succeed)
and `Testing` (five tests pass on each pipeline).

| New program | Matching stdout in line order |
| --- | --- |
| GenericsClosed | `value 12 1` |
| GenericsConstraints | `tag 4 12`, `second 12` |
| GenericsContracts | `3`, `done` |
| GenericsDefaults | `7`, `[] 0 3`, `9 7 7` |
| GenericsEnum | `Left Right True` |
| GenericsNested | `32`, `32` |
| GenericsOwnership | `1`, `6`, `end 6` |
| GenericsSupplied | `7 2 0` |

A separate probe combined `Enum.GetValues<Choice>()`, inferred
`FirstOrDefault()` and `Unsafe.SizeOf<int>()`. Both printed `Left`,
`Right`, `5 4`.

## Differences and refusals

I ran both pipelines on all projects under `programs/` and
`facts/programs/`, including the receiver fixture described in
[CALLS.md](../facts/CALLS.md). Of 125 existing programs, 88 retained
their staged stdout and exit, including the intentional exception. Another
36 retained the exact refusal and one advanced to a local function. The
eight new programs match. There is no new disagreement on a program that
runs on both pipelines.

These eight differences are **expected** by the brief and
[wave 1](wave-1.md). They reproduce on the starting compiler.

| Program | Standard | Staged | Reason |
| --- | --- | --- | --- |
| L00 | Conversion reads after | Reads before | Save tuple input before conversion |
| L01 | Bump runs before the exception | Only the exception | First initializer throws |
| L02 | Pattern sees 0 | Pattern sees 1 | Copy on transfer |
| L03 | Interpolation and concatenation see after | Both see before | Save input before formatting |
| L05 | Tuple over abstract reads after | Reads before | Save input before getter |
| L06 | List pattern reads after | Reads before | Save input before Count |
| ConstructorThatThrows | Ends after opening handle 60 | Also drops handle 60 | Constructor unwinds its field, both exit 134 |
| ArgumentIndexerRef | MIST0626 | Prints 2 twice | Existing standard limit on lending the indexer |

**Kept** — the [sample table](../SAMPLES.md) gives the reason for each of
the 61 unchanged sample refusals, including four shared no-entry-point
diagnostics. Of the 36 unchanged probe refusals, 16 have identical
diagnostics on both pipelines. The other 20 retain the individual reasons
in [Other probe refusals](wave-1.md#other-probe-refusals), all rows except
`CallWaitingConstructor`.

**Kept** — nine samples and one program changed first refusal. Each passes its original generics obstacle
and stops with MIST0736 on the following construct.

| Project | Next construct |
| --- | --- |
| AssemblyTypeProvider | Output argument |
| CSharpReferences/App, StandardList | Collection initializer block |
| DisposableDropInterop | With block |
| EnumTypeArguments | Spread, variadic or defaulted arguments |
| GenericExtensionMethods | Standard.Type.Of(unknown) |
| PackedTypes | Cast expression |
| Purity | Function conversion |
| SourceList | Reference or loan result |
| CallWaitingConstructor | Local function statement |

In particular, the standard failures in `AbstractAfterRebind` (runtime
binding), `ArgumentRefReturnPack` (MIST0003), `CallWaitingExtension` and
`CallWaitingPattern` (MIST0627) remain **kept**. Staged still refuses
unknown, ref rebinding and local function calls at the same sites.
No new difference needed a spec exception.

### What the probes caught

- **Fixed** — `EnumWide` briefly produced MIST0003 on a cast to uint.
  Packed flags retain a numeric payload even without a native backing.
- **Fixed** — a property on a constrained receiver reached the bodyless
  declaration. Its closed conformance now supplies the getter.
- **Fixed** — the repeated definition in `Box<Box<Mark>>` tripped recursion
  detection. The path compares closed types. The inner value prints 7.
- **Fixed** — the first staged `Testing` command exited successfully with
  zero discovered tests. The minimal extra work for this probe carries
  supplied method attributes with positional constants through storage and
  printing. Both logs now show five passed, including the negative case.
- **Fixed refusal, kept limit** — `GenericExtensionMethods` reached the
  unavailable CLR call `Type.Of`. It now names the unknown argument.
- **Fixed refusal, kept limit** — in a scratch probe a list of two linear
  tokens printed `2`, `end 1`, `end 2` on standard. The CLR list has no
  Mist release method. Staged now refuses `release of elements in supplied
  storage List<Token>` instead of emitting a missing member. The borrowed
  case runs and drops only the owner.

## Stopping conditions

1. **No missing analysis decision forced into a stage.** The constructor
   and method come from the closed flow view. `MemberInheritance.Accessor`,
   `DefaultValues` and `EnumSemantics.Payload` supply further answers through
   `Facts/`. The only analysis import outside the door is
   `using Mist.ProgramAnalysis.Content;` (27 occurrences).
2. **No expression-position rule.** A closed key, the input plan or the
   default value plan drives lowering. The same default plan covers direct
   expressions, implicit construction and nested storage. The readonly
   constructor shape is a layout choice per closed type.
3. **No forbidden mechanism.** The [boundary searches](../STAGES.md) found
   no old emitter namespace or thread static. The new lookups use member
   and type identities. None uses a source position. The standard emitter
   and existing analysis rules are unchanged.

## Verification

Builds and runs used `taskpolicy -a` on macOS with the .NET 10.0.113 SDK
and `DOTNET_USE_POLLING_FILE_WATCHER=1`.

- `dotnet build Mist.slnx` succeeded with zero warnings and zero errors.
  `dotnet format Mist.slnx --verify-no-changes` exited 0 after a property
  pattern simplification. The [stage boundary checks](../STAGES.md) passed.
- Standard `AllFeaturesV2` matched the baseline byte for byte (3,863 lines,
  112,314 bytes). The staged census, including its check, reproduced
  byte for byte after cleanup.
- The sample runs are in `TestResults/staged-samples.zwoqXb` (before)
  and `TestResults/staged-samples.fC5kw6` (after). The final rerun of all
  eight new projects, EnumWide, ExtensionMethodBinding and AssociatedTypes
  also matched the recorded standard output.
- Tier 1 covers projected storage names, enclosing arguments, independent
  method and owner substitution, and generic and packed enum payloads.
  Tier 2 covers the nested default plan and the existing refusal walk
  with a still-unsupported expression. All inputs are built by hand.
- The first focused run caught a deterministic refusal of a hand-built
  class. After correcting default classification, all 311 focused cases
  passed in `TestResults/ledger/20261227-111019-2-kszsbn`.
- The unfiltered ledger run of `dotnet test Mist.slnx` passed all 39,741
  tests in four assemblies. Both `TestResults/ledger/20261227-111944-3-BZNwt1`
  and the final `TestResults/ledger/20261227-112445-4-0Fa6sG` recorded exit
  0 with empty failure files.
