# Contexts and run-time type arguments

The staged emitter lowers **181 more bodies and 760 more statements** in
`AllFeaturesV2`. All eight original diagnostic categories disappear from the
census. The check accepts every lowered body. The same **42** sample projects
match both ways. Five others reach a later, independent refusal.

## Body coverage

I ran the [census](../CENSUS.md) on `ea9092f26` and on the changes here with
SDK 10.0.113. Reaching calls and initializer bodies grows the queue.

| Revision | Lowered / reached bodies | Refused bodies | Lowered / reached statements | Refused statements | Rejected | Crashed |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Base | 2,186 / 2,680 | 494 | 6,196 / 11,601 | 5,405 | 0 | 0 |
| Contexts | 2,367 / 2,797 | 430 | 6,956 / 11,838 | 4,882 | 0 | 0 |

Matching owner, signature, origin and statement count with multiplicity loses
no previously lowered body. The eight rows overlap. They account for 83 distinct
bodies containing 920 statements, of which 63 bodies and 487 statements now
lower. The remaining 20 encounter the limitations below. The last two numbers
in each row count whole bodies freed and the statements in them.

| Original obstacle | Status and remaining obstacles | Freed / original | Statements freed |
| --- | --- | ---: | ---: |
| `statement: WithBlockStatement` | Brought over for representable keys. Remaining bodies need Result element reads, construction and propagation, tuple deconstruction, closed-class conversions, composite tests, `as`, default expressions, function adaptation or async blocks. | 15 / 23 | 319 |
| `call: context clause` | Brought over. Three bodies need Result operations and one needs `as`. | 10 / 14 | 221 |
| `local: receiver or context binding` | Brought over. Receiver parameters, installed locals and entry bindings have distinct storage. Remaining bodies need closed-class conversions, tuple deconstruction, `as`, default expressions or function adaptation. | 29 / 32 | 217 |
| `construction: closing, spread or context machinery` | Partly. Constructors take value arguments and can bind contexts. Spread stays with calls. Remaining bodies need generic lists, unknown, conversions, composite tests and abstract slot reads. | 3 / 6 | 169 |
| `access: dependent captures` | Partly. Concrete fields and properties use captured keys. Abstract slot reads, missing generic owners, conversions, unknown and composite tests still block bodies. | 3 / 12 | 26 |
| `declaration: dependent captures` | Brought over. Remaining bodies need local functions, composite tests, unknown, abstract slot reads, conversions or generic lists. | 2 / 6 | 23 |
| `call: additional captures on FromSource` | Brought over. The destination length comes from the closing. Relocation allocates once and copies the source elements in order. | 15 / 15 | 90 |
| `member: context clause` | Brought over. Readers bind the current value on entry. | 28 / 28 | 31 |

Across the full census, generic construction still blocks 61 bodies, Result
construction 60 and unknown 39. Stage 4 marks 99 members as waiting.
`RuntimeDependentValues.S.Statics` and `S.Domains` both lower. The inherited
initializers on `BaseTag<unknown>` and `ConstantTag<15>` no longer block
declarations. The explicit stamp in `ClosingEvaluation.BodyOrder` gets past
initialization. A closed-class conversion and tuple deconstruction still stop
that body.

Against the base, Git counts 582 insertions and 145 deletions under
`Staged/`, 123 insertions and one deletion under `ProgramAnalysis/`.
That is **705 / 760 = 0.93 added lines per newly lowered statement**.
Five further insertions and three deletions in the driver pass existing
slot refinements into staged emission. Tests, probes and prose are excluded.

## What determines the result

* [Structured context](../../../../specs/structured-context/requirements.md)
  requires exact keys, lexical restoration and execution flow inheritance.
  Analysis supplies the key, loan scope, ownership and release. Each key uses
  a typed `AsyncLocal`. The saved value lives in a temporary. The inner
  cleanup restores it before the outer cleanup ends an owned installation.
  A borrowed view owes no drop. A guard protects acquisition when an
  initializer loan ends before entry.
* The ordinary slot parameters and fields carry run-time arguments. Construction
  initializes the slot fields before invoking field initializers, including
  inherited ones. An implicit constructor goes through the same queue and
  body check. A stamp uses that constructor for each element.
* [Run-time dependent values, requirements 9 and 10](../../../../specs/runtime-dependent-values/requirements.md)
  distinguish a test against the proven interval from storage keyed by the
  actual value. The test uses Stage 5's intervals for that capture.
  A static field and its initializer live in a lazily initialized store per
  closed owner and tuple of slot values. Literal and captured arguments can
  reach the same store. A legal refinement-only static call cannot observe
  the missing value under 10.4.
* The small overlap with calls is a closed static function reference carrying
  a context requirement. It uses its substituted signature. General function
  adaptation, spread and defaulted arguments stay outside this change.

Remaining named refusals include stack-only context values, dependent default
blocks and constructor delegation, operators on run-time closings, static
storage with more than seven value arguments, and slot tests without the
required carrier or proof. The probes cover same-declaration integral slots
and array lengths. They do not establish tests through abstract receivers,
unknown or unions, or the semantics of recursive static initializers.

## Programs

Each [probe](../programs/) was refused with `MIST0736` by the base staged
compiler. All eight now exit zero and match the standard compiler byte for
byte. Slashes separate output lines.

| Program | Earlier obstacle | Matching output |
| --- | --- | --- |
| [ContextsNested](../programs/ContextsNested/Program.mist) | With block | `inner / inner 7 / outer / outer` |
| [ContextsRelease](../programs/ContextsRelease/Program.mist) | With block | `1 / after loan / 2 / drop 2 / drop 1` |
| [ContextsConstruction](../programs/ContextsConstruction/Program.mist) | With block | `12 5 / 5 6 5 / 5 5` |
| [ContextsArray](../programs/ContextsArray/Program.mist) | Call returning a reference or loan | `5 / 7` |
| [ContextsOrder](../programs/ContextsOrder/Program.mist) | Assignment to member access | `sa / sa 8 / ssa 8` |
| [ContextsStatics](../programs/ContextsStatics/Program.mist) | Additional captures on Next | `8 3 8 / 1 4 1 / 9 3 9 / 9` |
| [ContextsKeys](../programs/ContextsKeys/Program.mist) | Assignment to member access | `14 / 15 / 24 / 15` |
| [ContextsTest](../programs/ContextsTest/Program.mist) | Type test through dependent captures | `True / True / False / False` |

## Pipeline differences

[The sample comparison](../samples.sh) reports 124 projects, 42 matches,
82 refusals, zero differences among completed runs and zero C# compilation
failures. No additional sample runs whole. The exact matching set remains
the one in [SAMPLES.md](../SAMPLES.md). The other first diagnostics there
are unchanged apart from these five. All five are kept as `MIST0736`
because the next construct is still unsupported.

| Sample | Base obstacle fixed | Next obstacle kept |
| --- | --- | --- |
| DropSemantics | With block | Generic method |
| ResourceTransfer | With block | Type test through a union, refinement or dependent captures |
| RuntimeDependentValues | Inherited field initializer on ConstantTag | Type test through a union, refinement or dependent captures |
| StructuredContext | Context clause | Representation of Boolean or Int32 union |
| SubstructuralFieldDiscipline | With block | Async block |

I compared exit, stdout and stderr for all 125 existing spike and facts
projects. The 87 successful staged programs and one intentional throw are
unchanged. Of 37 refusals, 16 agree on both pipelines. The [21 differences
in refused probes](wave-1.md#other-probe-refusals) are kept for the reasons
listed there, except that `ArgumentContextPackSuffix` passes the with block
and now stops at spread, variadic or defaulted arguments. Standard prints
`0`. No unrelated refusal changed. The only standard log changes were the
scratch path on the existing `ArgumentRefReturnPack` diagnostic and the
paths and timings from `Testing` (five tests passed both times).

The eight expected exceptions in [wave 1](wave-1.md#differences-between-pipelines)
remain the only differences involving a running staged program.

| Program | Standard | Staged | Assessment |
| --- | --- | --- | --- |
| L00 | after | before | Expected, snapshot before conversion |
| L01 | bump ran, then threw | threw | Expected, first initializer throws |
| L02 | N 0, matched True | N 1, matched True | Expected, copy at transfer |
| L03 | after twice | before twice | Expected, snapshot before formatting |
| L05 | after | before | Expected, snapshot before getter |
| L06 | after | before | Expected, snapshot before Count |
| ConstructorThatThrows | Stops after opening Handle(60) | Also drops Handle(60) | Expected, both exit 134 |
| ArgumentIndexerRef | MIST0626 | 2 / 2 | Expected, staged supports the indexer reference |

## Stopping results and verification

1. No missing analysis answer forced a decision in a stage. `FlowContent`,
   `BodyLifetimes`, `BodyLoans`, `ValueEndings` and `RuntimeValues` provide
   the schedule, release duties and slot answers through `Facts/`.
2. No expression needed a rule based on its enclosing construct or source
   position. The same scheduled captures feed declarations, accesses, tests
   and installations. `ContextsOrder` observes capture before argument
   evaluation for a store, a call and construction.
3. No forbidden mechanism was necessary. Source searches find no old
   emitter or lowering namespace and no thread-static field. All 28
   analysis imports outside `Facts/` are `Mist.ProgramAnalysis.Content`.
   Storage uses value keys, and temporary lookups use bound identities.

The standard run of `AllFeaturesV2` matches all 112,314 bytes of the checked-in
baseline. Three Tier 1 tests exercise owning and borrowed installations and
proof identity. One Tier 2 test checks restoration before release on return.
All four use hand-built inputs.

The solution build finished with zero warnings and zero errors.
`dotnet format Mist.slnx --verify-no-changes` passed after three style
corrections. The full unfiltered `dotnet test Mist.slnx` ledger run
`TestResults/ledger/20261227-112029-2-FI0z0O/` passed 39,739 tests across
four assemblies with no skips or failures.
