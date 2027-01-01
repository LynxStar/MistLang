# Second wave of the staged emitter

The join adds 861 lowered bodies and 4,260 lowered statements. It takes
the original 115 standalone executables from 42 matches to 77. Across
[all 124 projects](../SAMPLES.md), 80 match and 44 refuse. No staged
project emits C# that fails to compile. The eight expected differences in
the [first wave](wave-1.md) remain the only differences among running
staged probes.

## Join order

All four heads descend from `ea9092f26`. I merged them in this order,
then added the four mixed programs in `531bb306c` and repaired the CLR
cases exposed by the sample scan in `b82bb2446`.

| Input | Head | Merge | Conflicting regions |
| --- | --- | --- | ---: |
| [Generics](generics.md) | `149a9606f` | `2c71aaca2` | 0 |
| [Unions](unions.md) | `1b043238a` | `6abb62c08` | 5 |
| [Contexts](contexts.md) | `b9375504e` | `1a3d3b6d7` | 8 |
| [Calls](calls.md) | `0c3e2517a` | `23b1c4db7` | 22 |

### Unions

| File | Resolution |
| --- | --- |
| TypeClasses.cs | Admit unknown and closed supplied generics and enums while keeping the open-type guard. |
| Representation.cs | Use the unions branch’s dedicated union and Result carriers in place of the two-primitive shortcut. Delegate closed CLR types to `SuppliedTypes.Closed`. |
| TypeLayout.cs | Generate view forwarders alongside bases represented by `CsType`, so constructed bases retain arguments. |
| TreeBuilder.cs | Keep a named entry owner and emit the carrier files needed by union uses. |
| FACTS.md | Keep both T11’s guards and T12’s defaults as separate decisions. |

The intrinsic `Standard.Type.Of` uses the union implementation’s `GetType`
mapping. This removes the temporary generics refusal for the same call.

### Contexts

| File | Resolution |
| --- | --- |
| CloseDeclarations.cs | Keep the supplied-base fallback and allow inherited initializers through the context branch’s initialization path. |
| BodyLowering.Patterns.cs, Plain | Allow captures and refinements, retaining the guards on moving and tuple patterns. |
| BodyLowering.Patterns.cs, TestedCore | Perform the slot test and missing-proof refusal inside the refinement guard so both use its evidence. |
| TreeBuilder.cs, files | Emit context holders, static stores and carriers together with the named main type. |
| TreeBuilder.cs, declarations | Combine keyed statics and dynamic initializers with stored units, contract forwarders and default constructors. |
| TreeBuilder.cs, StaticPlace | Resolve keyed storage first, context storage next and ordinary `CsType` owners last. |
| FACTS.md, T14–15 | Preserve context installation separately from case release. |
| FACTS.md, P23–25 | Keep the generic and union probes alongside run-time intervals. |

### Calls

| File | Resolution |
| --- | --- |
| SourcePrinter.cs | Narrow the constructor owner to a named type and print readonly reference results. |
| BodyLowering.Attempts.cs, admission | Use the general closed signature for static references, which also covers context calls. |
| BodyLowering.Attempts.cs, target | Evaluate the receiver once, use the closed result and keep the arity check. |
| BodyLowering.Attempts.cs, formal | Compare against the closed parameter, so substitutions participate in the test. |
| BodyLowering.Calls.cs, admission | Remove the superseded loan, reference and context guards now handled by the schedule. |
| BodyLowering.Calls.cs, inputs | Capture before construction and let the scheduler consume empty spreads. |
| BodyLowering.Deferred.cs, groups | Admit waiting and context method groups while retaining the reference guard. |
| BodyLowering.Deferred.cs, lambda | Support both waiting lambdas and functions carried in unions. |
| BodyLowering.Expressions.cs | Keep selected clones and the wider set of absence representations. |
| BodyLowering.Extensions.cs | Schedule empty spreads and context inputs, preserving the catch refusal. |
| BodyLowering.Places.cs, owner | Use `WrittenOwner` for the static holder while retaining the custom clone receiver. |
| BodyLowering.Places.cs, access | Keep projected places and captured member places. |
| BodyLowering.Statements.cs | Dispatch context blocks, local functions, reference rebindings and tuple statements independently. |
| CSharpTree.cs | Carry `CsType` owners, attributes, type arguments and readonly result mode together. |
| Representation.cs, signature | Preserve the readonly result bit alongside the other signature metadata. |
| Representation.cs, tuples | Represent the empty tuple as well as arities one through seven. |
| Representation.cs, carriers | Use the dedicated carriers over the partial tuple encoding and keep CLR delegates in `SuppliedTypes`. |
| TreeBuilder.cs, imports | Retain the model import for `WellKnownTypes`. |
| TreeBuilder.cs, members | Keep clone visibility and the parameterless getter convention. |
| TreeBuilder.cs, operations | Retain narrow unary operations alongside boxed holds, type tests and tag tests. |
| TreeBuilder.cs, constants | Render type literals and function constants through their respective cases. |
| FACTS.md | Keep copy and delegate decisions alongside the interval and generic probes. |

Two adjacent edits merged textually but needed a distinct pattern variable
for unknown-view construction and a named owner for keyed properties.

## Mixed programs

Both pipelines exited 0 with identical stdout. Slashes separate lines.

| Program | Observed stdout | What it shows |
| --- | --- | --- |
| [Joined2ResultList](../programs/Joined2ResultList/Program.mist) | `first 17 / failure empty` | Propagation unwraps a `Result<List<int>, string>` for iteration and passes failure through to the caller’s switch. |
| [Joined2LocalContext](../programs/Joined2LocalContext/Program.mist) | `8 / 16 / 9` | A captured local changes from 5 to 6. Its local function calls a method requiring the current offset, first 3, then 10 and again 3. |
| [Joined2UnionSpread](../programs/Joined2UnionSpread/Program.mist) | `pair / 7 seven` | One evaluation supplies two spread union arguments. The callee tests different alternatives. |
| [Joined2RuntimeDefault](../programs/Joined2RuntimeDefault/Program.mist) | `id-3 / id-8` | Two run-time closings of `Label<string, n>` feed a call to `JsonEncodedText.Encode` with its optional encoder omitted. |

In `Mist.storm`, `LocalFunctionDeclaration` has no context clause and
`Parameter` has no default initializer. The programs exercise these
combinations through a method with a context clause and a supplied method
with a default. Neither requires a grammar change.

## Measurement

I built the shared parent, each input head and the result with SDK
10.0.113. The [census](../CENSUS.md) visits closed bodies in stages 1–4.
Additional reachable code changes the denominators.

| Revision | Bodies lowered / reached | Statements lowered / reached |
| --- | ---: | ---: |
| Before | 2,186 / 2,680 | 6,196 / 11,601 |
| Generics | 2,306 / 2,718 | 6,914 / 11,671 |
| Unions | 2,373 / 2,746 | 7,321 / 11,796 |
| Contexts | 2,367 / 2,797 | 6,956 / 11,838 |
| Calls | 2,330 / 2,778 | 6,880 / 11,878 |
| Joined | 3,047 / 3,189 | 10,456 / 12,653 |

Matching lowered rows by owner, member, origin and statement count with
multiplicities retained every parent and branch row. The join alone
accounts for 229 bodies and 973 statements beyond their combined set.
The shared lowering callback checks every built body. No check rejected
a body and none crashed. The 142 refusals account for 2,197 statements.
There are 92 distinct body blockers and eight declaration refusals.
An ordinary staged build of `AllFeaturesV2` stops at `MIST0736` on
tuple-to-tuple conversion. Census coverage measures lowering only.

| Tracked C# under Source/Mist | Before | After | Added | Removed | Net |
| --- | ---: | ---: | ---: | ---: | ---: |
| Backends/CSharpTranspiler/Staged | 12,175 | 14,267 | 2,478 | 386 | 2,092 |
| ProgramAnalysis | 86,278 | 86,736 | 486 | 28 | 458 |
| Combined | 98,453 | 101,003 | 2,964 | 414 | 2,550 |

Physical lines include blanks and comments. Across both directories,
`git diff --numstat` against the parent gives **0.70 lines added per
newly lowered statement** (2,964 / 4,260), or 0.60 net. This excludes
driver wiring, probes and documentation.

## Largest remaining obstacles

Each row charges the full size of each affected body once. Bodies can
appear in multiple rows. The last column counts bodies with no other
recorded blocker.

| Construct | Bodies | Statements | Only blocker |
| --- | ---: | ---: | ---: |
| conversion: closed class to closed class | 15 | 328 | 5 |
| conversion: closed struct to closed struct | 11 | 213 | 5 |
| operator: built-in operator over a non-primitive | 2 | 189 | 0 |
| call: open argument slot | 2 | 168 | 1 |
| expression: RegexLiteralExpression | 2 | 165 | 1 |
| pattern: moving an owned scrutinee | 6 | 164 | 6 |
| expression: CastExpression | 4 | 163 | 2 |
| default storage of (Boolean, Byte) | 1 | 155 | 0 |
| default storage of DateTime | 1 | 155 | 0 |
| pattern: member outside the supported places | 3 | 149 | 1 |

## Probe comparisons

I ran all 164 manifests in `programs` and `facts/programs` on both
pipelines. Running the same 164 inputs on the parent’s standard compiler
gave identical exit codes, stdout and stderr after normalizing the scratch
output directory in diagnostics. I also ran each earlier revision’s own probe set with its
staged compiler, plus the 42 baseline sample matches and the additional
matches reported on each branch. All earlier staged successes retained
their output, including all 87 successes on the shared parent. The
intentional throw retained its output and exit status. A repeat of all
164 staged probes after the CLR repairs gave identical exit codes,
stdout and stderr to the first joined run.

Of the 164, **127** match with exit 0, **7** exit 0 on staged and differ
as expected, **1** deliberately throws, **16** have identical refusals and
**13** have different refusal outcomes. No other running difference was
carried from a branch.

### Expected differences already on the parent

| Program | Standard | Staged | Reason |
| --- | --- | --- | --- |
| L00 | `conversion:  read after` | `conversion:  read before` | Save the tuple input before conversion. |
| L01 | Default construction prints `bump ran` then `threw: True` | Only `threw: True` | The earlier initializer throws first. |
| L02 | Property pattern prints `N 0, matched True` | `N 1, matched True` | Copy on transfer. |
| L03 | Interpolation and concatenation both read `after` | Both read `before` | Save the input before formatting. |
| L05 | Tuple over abstract reads `after` | Reads `before` | Save the input before the getter. |
| L06 | List pattern reads `after` | Reads `before` | Save the input before reading Count. |
| ConstructorThatThrows | Ends at `Handle(60) opened` | Adds `Handle(60).Drop() called` | Unwind the acquired field. Both throw ArgumentOutOfRangeException and exit 134. |
| ArgumentIndexerRef | Empty stdout, `MIST0626` on the ref indexer | `2 / 2` | The staged accessor can lend the index argument. |

### Already refused on the parent

These 13 staged probes produce empty stdout and `MIST0736`. The first
ten have the same refusal as before. The final three reached a different
guard inside the wave. The standard compiler error on
`ArgumentRefReturnPack` and the standard runtime error on
`AbstractAfterRebind` predate this join and arise outside the staged emitter.

| Program | Standard stdout or failure | First staged refusal |
| --- | --- | --- |
| CallWaitingExtension | `MIST0627` on the extension accessor | Local function call |
| CallWaitingPattern | `MIST0627` on the property pattern | Local function call |
| CopyOfNestedOwned | `rpm 5` | Copy into an owned parameter with nontrivial storage |
| ReadLentOptional | `spun: 11 / after: 11` | Optional or union of a lent owned struct |
| ReadLentSlot | `slot: 1111` | Reference parameter on abstract slot Spin |
| ReadReferenceSlot | `slot: 1111` | Reference parameter on abstract slot Change |
| ReadSelfCaptured | `captured: 55` | Struct storage captured by Later |
| StructMemberThatWaits | `Slow(5) ran / Slow(7) ran / Slow(3) ran / left=5 right=0 mine=3` | Struct storage used by waiting member AddSlow |
| WaitInGetter | `current=4` | Wait in getter Current |
| WaitingFunctionToSuppliedCode | `Slow(5) ran / got 5 / Slow(4) ran / got 4 / done` | Waiting function passed to supplied For |
| AbstractAfterRebind | Empty, exit 134, runtime binder rejects the argument to `Sink.Inspect<object>` | Construction of a generic view closed with unknown. Unions got as far as rebinding, now handled by calls. |
| ArgumentRefReturnPack | Empty, `MIST0003`, Pick result has narrower escape scope than result | Reference rebind without a surviving place, as on calls |
| CallWaitingConstructor | `7` | Wait in constructor Checkpoint. Generics got past List and calls got past the local declaration. |

Of 37 staged refusals on the parent, 26 retain their exact messages and
eight are fixed. Calls supplies `ArgumentFrozenPackSuffix` (`5`),
`ArgumentPackControl` (`0 / 1 / 2`), `PackRefTail`, `ReturnedPackTail`
and `ReturnedAfterRebind` (`9` each) and `RefRebind` (`1 9`). The join
also fixes `ArgumentContextPackSuffix` (`0`) and `OutOverwrite` (`9`).
Both pipelines agree on each result.

## Sample comparisons

| Scope | Before | After |
| --- | ---: | ---: |
| Original standalone executables | 42 / 115 | 77 / 115 |
| All manifests except AllFeaturesV2 | 42 / 124 | 80 / 124 |

All 42 parent matches remain. Generics adds 12 matches including
`CSharpReferences/Lib` and `Testing`, unions adds ten, contexts adds
none alone and calls adds three. The 13 additional matches are
`AssemblyTypeProvider`, `CallableInference`, `ClrRefInterop`,
`CompoundAssignment`, `DisposableDropInterop`, `Purity`,
`StructuredContext`, `Variadics` and the five fixes below. Libraries
compare build success. For `Testing`, all five tests pass on generics and
on both joined pipelines. The test runner prints different paths and timings.

### Fixed during the join

The first scan had 75 matches, four differences, one C# failure and
44 refusals. The second scan reproduced standard on all five repairs.

| Sample | First staged result | Standard and final staged result | Repair |
| --- | --- | --- | --- |
| CSharpReferences/App | No stdout, exit 134, missing `Lib.Widget.get_Name()` | `bridge:widget-1 / list:True:2 / owner:True 3,99,2` | Preserve visible automatic properties and reach referenced members used across the assembly boundary. |
| ClrFlags | `positional: All`, no named or array lines | `positional: Class, Method / named: ReadWrite / an array parameter: 3 elements` | Carry positional, named and array arguments on type attributes. |
| ClrSlotFilling | `MIST0003`, Catalog lacks `KeyedCollection<string, Item>.GetKeyForItem(Item)` | `inserts=2 count=0 / keyed=7 has=True / True / tally of 1 / oops from mist` | Preserve the constructed native base, override signatures and property names. |
| EnumTypeArguments | `json {"Mode__8":2}` | `json {"Mode":"Paused"}` | Keep the public property name and converter attribute. |
| GenericExtensionMethods | Both operands of `<-` empty in stated, widened, inferred and group | CLR names for Shelf of Animal on the left, Shelf of Dog on the right except Shelf of Animal in widened | Dispatch universal ToString to the CLR and preserve generic identity for eligible empty classes. |

The last repair applies to empty top-level classes without bases,
contracts, views or attributes. It leaves other generic layouts specialized.

### First refusal by construct

Standard succeeds on the 40 staged-only refusals below. They report
`MIST0736` with the construct shown. The four entry-point refusals are
shared `MIST0108` diagnostics. Of all 44 first refusals, 18 are unchanged
from the parent. The other 26 reached a different obstacle. The full
[project table](../SAMPLES.md) gives the exact diagnostics.

| First refusal | Projects |
| --- | --- |
| `No entry point (MIST0108)` | `ClrRefReadonly`, `Tuples`, `TypeAliases`, `TypeUnions` |
| `call: local function` | `ClrCatch`, `EfCoreMigrations/App`, `ProofArithmetic`, `ResultFoundation` |
| `conversion: closed class to class` | `CSharpInteropV2`, `StandardList` |
| `conversion: primitive to class` | `ClrCallContracts`, `EnumObjects` |
| `expression: AsyncBlockExpression` | `QualifiedArrayStorage`, `SubstructuralFieldDiscipline` |
| `expression: RegexLiteralExpression` | `RegexLiterals`, `StandardSurface` |
| `pattern: RegexPattern` | `BitwiseOperators`, `FlowFacts` |
| `pattern: moving an owned scrutinee` | `Ownership`, `ResourceTransfer` |
| `access: conditional through closed class` | `DelegateFuncConversion` |
| `access: property with accessor bodies or on an abstract` | `DependentTypes` |
| `access: static member of a generic type no closing is known for` | `NewtypeClones` |
| `base constructor without a layout` | `EfCoreMigrations/App.Data` |
| `bodyless member Clone` | `AutomaticClone` |
| `bodyless member Set_Label` | `ExplicitClosingImplementations` |
| `call: open argument slot` | `StampableTypes` |
| `call: static member of a generic type no closing is known for` | `GenericSelfReceivers` |
| `coalescing: over closed class` | `FirstClassFunctions` |
| `constructor delegation after other steps or inside a guarded region` | `VoidType` |
| `conversion: tuple to tuple` | `TuplePatternMatching` |
| `different wait conventions on abstract slot Read` | `StructuredConcurrency` |
| `discard of CsElement` | `SourceList` |
| `expression: CastExpression` | `PackedTypes` |
| `expression: IndexExpression` | `SliceableTypes` |
| `newtype conversion with readonly, owned or dependent storage` | `OpenUnions` |
| `parameter: an optional or a union of an owned struct lent as its lender's storage` | `LendableComposites` |
| `pattern: member outside the supported places` | `SwitchExpressions` |
| `pattern: tuple over a tuple value` | `SizedSequencePatterns` |
| `pattern: type test through a union, a refinement or dependent captures` | `RuntimeDependentValues` |
| `release of elements in supplied storage ListʹUnrestricted<SharedResource>` | `DropSemantics` |
| `top-level statements or an unresolved entry point` | `TopLevelStatements` |
| `type: AnonymousType (local)` | `AnonymousTypes` |
| `unfilled slot Apply` | `VariadicSpecialization` |

## Verification

The standard `AllFeaturesV2` run matched the baseline byte for byte
(3,863 lines, 112,314 bytes, empty stderr). The driver forwards existing
slot refinements only on the staged path. The old emitter and analysis
rule files have no changes. The [boundary searches](../STAGES.md) found
only `Mist.ProgramAnalysis.Content` outside `Facts/` and no imports of the
old namespaces or uses of thread-static storage.

The full solution built with zero warnings and errors. The format check
passed after whitespace cleanup. The ledger recorded 39,763 passing tests
and zero failures. Wave coverage includes Tier 1 storage, printing and
analysis decisions and Tier 2 body lowering and flow tests. The join adds
Tier 1 checks of the shared generic definition and attribute type
arguments. The mixed programs are manual CLI comparisons. The existing
Tier 6 baseline test remains the sole full-system orchestrator.
