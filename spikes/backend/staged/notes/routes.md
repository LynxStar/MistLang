# Routes and value closings

## Responsibilities

The Routes programs each isolate an observable conversion, closing or dispatch decision for manual comparison. Their manifests make them independently runnable.

* `Facts/PackedFacts.cs` projects the packed shape, valid bit ranges and comparison information into storage inputs.
* `Storage/PackedRegionLayout.cs` describes the byte locations and C# field representations for a packed region.
* `Tree/TreeBuilder.Packed.cs` constructs C# storage access, initialization and nested component writes.
* `Tree/TreeBuilder.PackedBits.cs` holds the reversible mapping from a component to its bits.
* `Tree/TreeBuilder.PackedNumbers.cs` builds checked numeric entry and exit on the same layout.

## Conversion decisions

I recorded the input, target and explicitness at the route query in a temporary census build. These are all the distinct missing pairs at the starting revision. Repeated uses of a pair share the answer.

| Input and destination | Decision |
| --- | --- |
| `Header ↔ ushort`, `IdentityPacket ↔ byte`, `SignedByte ↔ sbyte`, `Protocol → ushort`, `int → Protocol`, `int → OffPacket`, `uint → RealPacket` | Packed-types requirement 7. `ValueConversions.Route` consults `PackedCasts` for an explicit cast. The outbound step assembles the number. The inbound step returns an optional, checking excess high bits, enum membership and refinements. Skipped bits do not participate. |
| `BaseTag<unknown>?` to `ExtraTag<unknown, 3>`, `BaseClassTag<unknown>?` to `DerivedClassTag<unknown>`, `LoopTag<unknown>?` to `LoopTag<15>` | No such conversion. Optional-types requirement 5.8 makes `??=` a statement. `BodyLowering.Writes` follows the absent branch, converts the incoming value into storage and finishes with unit. Reading the optional back as the incoming type would require an unjustified narrowing even on the present path. |
| `Both` to `ISized<Above1>`, `UpdatingMeter` to `IUpdatingMeter<Above1>` | Runtime-dependent-values requirement 11. The fixed implementations close the contract at 1 and 2. Only 2 satisfies the requested refinement. `RuntimeValues.FixedContract` keeps that closing and `FixedArgument` carries its projected literal. The existing upcast route applies. |
| `TupleSlot` to `ITupleSlot<unknown>`, `ResultSlot` to `IResultSlot<unknown>` | The same unique closing query supplies 3 and 7 respectively. The route remains an upcast inside the tuple or callable. |
| `GridClassGet<unknown>` to `GridGet<15>` | `RuntimeValues.ForwardedContracts` sees forwarded slots across both classes and structs. They share storage and report the slot on the receiver. The existing upcast applies. |

`PackedStorage.Compares` answers the built-in packed equality question. The existing anonymous comparison answer is unchanged. Packed-types requirement 8 compares component values. The generated equality method reads the same leaves as hashing and uses numeric equality for floating point. Bit copying uses the same pieces for reads and writes, including unaligned components. The generated wrapper constructor and enum position are assembly-visible so packed accessors can reconstruct immutable values and distinguish equal-number variants.

## Closing and member ownership

* `RuntimeValues` supplies slot domains, fixed and forwarded contracts, nested witnesses, operator carriers and test evidence. `ProgramFacts` supplies the per-program lookup. `ExtensionReceivers` locates a dependent argument on the receiver. The slot reader already knows how to read that argument.
* `ValueClosings` canonicalizes storage. A union can coalesce equal layouts. Its carrier preserves a callable's entry separately from the storage type. `ValueConversions.Probes` asks for callable entry identity. `FlowContent` supplies array stamp operands, default captures and the original test target. `BodyLowering` consumes those answers in the existing allocation, construction, pattern and conversion paths. Runtime-dependent-values requirements 9.5 and 9.7 require `as` and mixed unknown and literal tests to check the retained slots.
* Requirement 10 gives each closing its own static values. The existing lazy store uses the closing arguments as keys. The declaration queue reaches the initializer body, and the store constructor executes that checked body against its own fields. This avoids recursively requesting the same lazy value while it is being initialized.
* Method-overloading requirements 3.11 and 3.12 leave selection with Mist. `Representation` distinguishes colliding C# signatures at name allocation. A reference, a method group and a forwarder all use the chosen member's signature.
* The only wait-related adjustment adapts a retyped delegate whose destination has a different calling convention. A pure function widened in a tuple or union needs the existing callback bridge. Constructor waits and other place work stay outside this change.

## Census

The census uses `MIST_STAGED_CENSUS` on a staged build of `samples/AllFeaturesV2`, read by `measure.py`. The baseline is `3000cae492b3ee5ab3420206043809a70947bc4f`. The starting reasons overlap. PackedTypes accounts for both the operator row and one of the nine conversion bodies.

| Initial reason | Bodies | Statements | Result |
| --- | ---: | ---: | --- |
| Analysis gives no route | 9 | 278 | Brought over. The pair table above covers all observed sites. |
| Built-in operator over a non-primitive | 1 | 155 | Brought over by packed component equality. |
| Union alternatives sharing a value closing | 3 | 32 | Brought over by common payload storage, retained delegate entry and slot tests. |
| DefaultExpression | 1 | 27 | Brought over by evaluating nested captures before construction. |
| Value parameter N without storage | 1 | 1 | Brought over by reading the extension receiver's slot. |

| Reading | Bodies reached | Lowered | Refused | Statements reached | Lowered | Refused | Check findings | Crashes |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Start | 3,409 | 3,392 | 17 | 12,880 | 12,369 | 511 | 0 | 0 |
| Routes | 3,434 | 3,431 | 3 | 12,883 | 12,710 | 173 | 0 | 0 |

All 14 distinct refused bodies in scope now lower. Reach changes as the queue follows their references and specializes storage, including implicit constructors and static initialization. Both censuses report no declaration refusals. `StagedProgram` keeps `BodyCheck.Lower` on the body callback. The three unaffected refusals are the query expression tree in `DropSemantics.Program.AnyOverHeldResources` (30), the supplied `ToUpper` in `NewtypeClones.Program.RunDemo` (141), and the field place in `ResultFoundation.Resources.Wrap` (2). A census covers lowering and the check. The three samples are also run individually to exercise the later stages.

## Manual programs

| Program | Both pipelines, exit 0 | What the output distinguishes |
| --- | --- | --- |
| RoutesMembers | `1 2` | Generic body and concrete caller select different declarations after closing. |
| RoutesPacked | `2653 -2 165 True` then `True True` | The signed field survives the round trip, the next field straddles two bytes, and both an invalid range and excess high bits decode to absence. |
| RoutesClosings | `True False 2 1` | Captured and literal arguments share the right witness, while distinct values get independent static initialization. |

## Ownership and stop checks

No mutable field was added. The fixed-closing lookup and shared declarations are built once by `ProgramFacts.Closings` and consumed through the instance of `ValueClosings`. The new operation and layout data are immutable after construction. Tree construction uses method-local lists, a sorted set of byte offsets and a stack of component assignments. The generated program's closing cache belongs to the existing storage implementation.

| Stopping result | Seen | Evidence |
| --- | --- | --- |
| A stage must decide a language fact | No | `FlowContent.Entry` reads the selected constituent. `RuntimeValues.PatternTests` and the stamp operand schedule supply the evidence for tests and allocation. `PackedFacts` reads the existing layout, requirements and cast answers. |
| A rule must inspect the surrounding construct | No | The refusal on three optional writes came from an unnecessary result conversion. Every absent write now follows the same guarded write plan. A saved slot or a declared closure travels with the operation. |
| Forbidden state, position table or old emitter | No | The two STAGES searches give only `using Mist.ProgramAnalysis.Content;` and no hits respectively. Scope and output still travel through `StepScope` and `StatementWriter`. The compiled assembly has 2,740 writable static fields in analysis, model and staged code, all compiler-generated delegate caches. Outside the old folders the only local state fields are nine in the exempt generated parser. The source spelling of AsyncLocal is the generated context cell type. No static table was changed. |

Duplicate decisions fixed during development included the fallback stamp walk in lowering (now the flow operand schedule), the lookup of an entry from erased storage (now the selected entry), and independent tests for dependent arguments in views and patterns (shared slot tests). A diagnostic build exposed separate payload layouts for a single nominal type when a test's tag was reached as a declaration. Keeping the tag separate from the tested storage fixed it. A prototype also confused supplied containers with Mist witness carriers. The carrier walk now excludes supplied definitions. A repeated independent witness for the same slot has no unambiguous field key here and gets a named MIST0736. A boxed binding requiring distinct remaining physical layouts retains its named refusal.

## Samples and differences

`bash spikes/backend/staged/samples.sh` ran 124 projects on both pipelines. Matches rose from 109 to 112 and refusals fell from 15 to 12, with zero output differences and zero C# failures. Of 115 runnable samples, 107 now match, up from 104. The checked-in [sample table](../SAMPLES.md) is the starting reading for this branch.

| Sample | Status | Change |
| --- | --- | --- |
| OpenUnions | Brought over, fixed | The identical closed signature refusal clears. Both runs exit 0 with the same 27 lines, including the abstract call and the bound function. |
| PackedTypes | Brought over, fixed | The cast and operator refusals clear. Both runs exit 0 with the same 77 lines, including reserved bits, enum identity, signed numbers, nested writes and float refinement. |
| RuntimeDependentValues | Brought over, fixed | All 13 previously refused bodies lower. Both runs exit 0 with the same 370 lines, including captured defaults, static constructors, nested witnesses, callable unions and the extension property. |

During development, unaligned bits shifted in the wrong direction and a newtype read tried to assign readonly storage. Both are fixed. The initial runtime comparison also exposed a false match on an abstract literal, lost checks on `as` and mixed-slot patterns, unset element and static fields, merged witnesses, a skipped static constructor and a null read. The corrected run matches in full. No sample baseline changed.

The eight other executable differences are expected on this branch. `DropSemantics` needs an expression tree, `EnumObjects` needs by-reference optional storage, `NewtypeClones` needs a supplied intrinsic member, `ProofArithmetic` needs a multiplication signature, `ResultFoundation` needs a field place, `StandardList` needs a readonly reference parameter, `StandardSurface` needs the array enumerator representation and `SubstructuralFieldDiscipline` waits in a constructor. The four shared MIST0108 refusals are `ClrRefReadonly`, `Tuples`, `TypeAliases` and `TypeUnions`.

### Expected differences in the manual corpus

The [wave-three comparison](wave-3.md) records the individual observations. No new difference is accepted.

* `L00`, `L01`, `L02`, `L03`, `L05` and `L06` preserve the earlier read, throw or transfer order. `StructMemberThatWaits` retains receiver mutation. `ConstructorThatThrows` releases its acquired field on staged and both programs exit 134.
* `ArgumentIndexerRef`, `CallWaitingExtension`, `CallWaitingPattern` and `FunctionsWait` run on staged while standard reports MIST0626 or MIST0627.
* `AbstractAfterRebind` retains the unknown-view refusal against a standard runtime binder failure. `ArgumentRefReturnPack` retains the reference rebind refusal against a standard escape failure. `CallWaitingConstructor` retains the constructor wait refusal against a successful standard run.

## Verification

* I ran the 203 existing manifests in `programs` and `facts/programs` with both pipelines from the starting compiler and compared them with the changed compiler. A final staged rerun preserved all 183 prior successes, the deliberate exit 134 and all 19 refusals. Raw stdout matched in all 203 cases and raw refusal stderr matched in all 19. The three Routes programs bring the corpus to 206, with 175 matching successes, seven expected stdout differences on success, one shared throw, 16 shared refusals and seven differing acceptance or failure outcomes described above.
* I reran the 124 projects with the starting staged compiler for a direct comparison. All previously successful executables retained byte-identical stdout. All 12 unaffected refusals retained raw diagnostics. The `Testing` library passed 5/5 on both revisions. Its runner reports different temporary paths and elapsed times. Standard `AllFeaturesV2` exited 0 with empty stderr and matched all 112,314 bytes (3,863 lines) of the repository baseline. No old emitter, analysis rule, program model, Storm or sample source changed.
* The .NET 10.0.113 build of `Mist.slnx` passed with zero warnings and errors. `dotnet format Mist.slnx --verify-no-changes` exited 0 with no output. Builds, tests and runs used macOS background priority and `DOTNET_USE_POLLING_FILE_WATCHER=1`.
* The focused ledger `TestResults/ledger/20261227-160348-2-4UDiNr` passed 63/63. Tier 1 covers structural C# signature identity, explicit packed routes and refusals, unique fixed contracts, mixed slots, generic witnesses, union layout and callable identity. Tier 2 checks the optional-write branch and its steps from a hand-built body. The lowering class carries Tier 2 because it exercises the module chain. No new test invokes a compiler.
* The full solution ledger `TestResults/ledger/20261227-160639-3-AL4wgh` rebuilt cleanly and passed 39,803/39,803 across four assemblies in 135 seconds of test execution. Its failure log is empty.

## Limits for the join

The fixed-contract optimization requires a single distinct fitting literal closing in the program's implementations. Ambiguous layouts retain separate keys. The evidence here covers the admitted pairs in this census and the regressions above. It does not establish support for all possible combinations of generic arguments. The staged emitter still refuses unsupported supplied code, constructor waits and places by name. The new code has no dependency on the other work branches.
