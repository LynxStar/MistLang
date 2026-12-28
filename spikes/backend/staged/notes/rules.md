# Language checks before C# emission

Four checks now run in compiler Stage 5. Six small programs demonstrate them. A separate guard ends expanding discovery in the staged emitter. Five other proposed refusals have no matching language rule in the specs. The distinction matters for programs such as the ordinary generic method in [GrowingUse](../programs/GrowingUse/Program.mist), which standard can compile without enumerating its specializations.

## Shared refusals

Both emitters run after the same analysis gate. The two new analyzers use the existing descriptors and source nodes. The program pass exposes the model's conformance declarations, including targets outside the source type walk. The attribute walk keeps its target kind. The pattern walk exposes its existing input calculation. No existing analyzer changes a decision.

All tests below use hand-built inputs. Tier 1 tests call the decision directly. Tier 2 tests use the analysis body walk or the discovery queue with a supplied body callback. The programs below are manual CLI probes, outside the test suite.

### R01 · Flags on a Mist declaration

[flags-enums 1.1–2](../../../../specs/flags-enums/requirements.md#L97) reserves the mark for a .NET enum. “An enum declared in Mist SHALL NOT be one.” The [design](../../../../specs/flags-enums/design.md#L28) says “No Mist declaration sets it.” The [specific diagnostic instruction](../../../../specs/flags-enums/requirements.md#L410) calls for a Mist error on a written marker. I applied the restriction to the resolved ambient `System.FlagsAttribute` on Mist declarations. A type with the same name declared in Mist does not trigger it.

`ClrDeclarationAnalyzer.FlagsTarget` reports MIST0702 at the attribute, once per written node. An enum gets the subject “A Mist enum”. Other targets get “This declaration”. Tier 1 `ClrDeclarationTests.OnlyTheClrFlagsMarkerIsRefused` covers both subjects, a project homonym, another namespace and another attribute. [FlagsDeclaration](../programs/FlagsDeclaration/Program.mist) previously reached Roslyn on staged with MIST0003. A separate enum probe went from a successful staged build to MIST0702 at (2,2) on both paths.

### R05 · Retroactive conformance

[abstract-type-unification 20.9](../../../../specs/abstract-type-unification/requirements.md#L395) specifies “a CLR assembly (an ambient/imported type not defined in Mist source)”. A referenced Mist project is eligible. I preserved the current MIST0019 text, including both types, as the brief requires. It differs from the message prescribed by 20.9.

`ClrDeclarationAnalyzer.ForeignTarget` checks the target assembly at the `with` declaration, independently of its mappings. Tier 1 `ClrDeclarationTests.AWithBlockCanAdaptMistSourceAcrossProjects` covers self, referenced Mist, Standard and ambient, with empty mappings. [ForeignWith](../programs/ForeignWith/Program.mist) supplies a mapping as required by the grammar. Staged previously built it successfully.

### R13 · A type object cannot hold a capture

The [runtime-dependent-values design](../../../../specs/runtime-dependent-values/design.md#L2342) explicitly retains the refusal until replaced. “A type value of a value-routed closing, `var t = Ring<n>;`. A CLR `Type` cannot hold the value.” [Identity by value](../../../../specs/runtime-dependent-values/design.md#L949) identifies MIST0492 and leaves the long-term representation unsettled. This check preserves the specified interim refusal for a captured argument. It makes no decision about how a future type object might represent one.

`RuntimeTypeAnalyzer.CapturedSlot` checks a bound type literal, including enclosing slots. `CapturedParameters` follows forwarding edges from captures in the recorded closings. A literal alone or an open parameter with no capture evidence does not trigger the rule. Array and span lengths use their own representation. Tier 1 `RuntimeTypeTests` covers forwarding, a cycle and a literal control. Tier 2 `ATypeObjectCannotCarryACapturedValue` covers a direct capture and a literal on a hand-built expression.

Writing a local directly as `var t = Ring<n>;` already produces MIST0487 in binding, as `BodySiteClosingBindingTests` requires. [CapturedTypeValue](../programs/CapturedTypeValue/Program.mist) passes the local to `Show<N>` and takes `Ring<N>` there. This reaches the audited type-object decision. Staged previously built it successfully.

### R18 · A length that a runtime test cannot observe

[dependent-types 8.7, sized-sequence correction](../../../../specs/dependent-types/tasks.md#L165) says “A sequence whose elements carry a length is refused as `MIST0013`.” [runtime-dependent-values 9.2 and 9.5](../../../../specs/runtime-dependent-values/requirements.md#L489) require every tested slot to meet its refinement and apply that test to narrowing `as`. The [design](../../../../specs/runtime-dependent-values/design.md#L2346) also names a length inside a generic argument.

`RuntimeTypeAnalyzer` checks `is`, switch arms and runtime-checked `as` conversions. `UnobservedLengths.Find` distinguishes a checkable outer length from a check required for every element. A tuple can expose its own parts. A generic argument may already be established by the input, including through a base or contract. An alternative with the same runtime representation and no length evidence prevents that conclusion.

Tier 1 `RuntimeTypeTests` covers a tuple containing a sized array, an array of that tuple, and unions with fixing, disjoint and erased alternatives. Tier 2 covers an unknown input with sized or unsized elements, a narrowing or identity conversion, and a positional pattern with and without static evidence. Staged previously built [NestedLength](../programs/NestedLength/Program.mist), [LengthAs](../programs/LengthAs/Program.mist) and [LengthArgument](../programs/LengthArgument/Program.mist) successfully.

### Paired CLI output

The command for each row was `taskpolicy -a dotnet Source/Mist.CLI/bin/Debug/net10.0/osx-arm64/mist.dll build spikes/backend/staged/programs/NAME --pipeline PIPELINE --quiet` with separate `--output` and `--bin` directories. Each pipeline exited 1 with empty stdout and exactly one stderr line per project. Standard's original line is unchanged. The following lines are common to both pipelines.

```text
spikes/backend/staged/programs/FlagsDeclaration/Program.mist(3,2): error MIST0702: This declaration cannot be a flags enum. '[Flags]' applies to .NET enums only.
spikes/backend/staged/programs/ForeignWith/Program.mist(4,1): error MIST0019: Type 'StringBuilder' is not declared in Mist, so it cannot be declared to conform to 'Contract'. The C# backend satisfies a retroactive conformance by adding the interface to the conforming type's declaration, which a precompiled type cannot receive.
spikes/backend/staged/programs/CapturedTypeValue/Program.mist(7,41): error MIST0492: 'Ring<N>' cannot be taken as a type value: its dependent parameter 'N' is carried in each instance rather than in the C# type, so a CLR Type cannot hold the value.
spikes/backend/staged/programs/NestedLength/Program.mist(5,48): error MIST0013: A value cannot be tested against 'int[3][2]' at run time yet, because its elements carry a length that only a check of every element could establish.
spikes/backend/staged/programs/LengthAs/Program.mist(5,44): error MIST0013: A value cannot be tested against 'int[3][2]' at run time yet, because its elements carry a length that only a check of every element could establish.
spikes/backend/staged/programs/LengthArgument/Program.mist(6,48): error MIST0013: A value cannot be tested against 'List<int[3]>' at run time yet, because its elements carry a length that only a check of every element could establish.
```

### R07 · Discovery must finish

[generics-type-arguments](../../../../specs/generics-type-arguments/requirements.md), [type-unions](../../../../specs/type-unions/requirements.md) and [variadics](../../../../specs/variadics/requirements.md#L286) state no general language prohibition or diagnostic for an ever-growing set of specialized copies. Variadics 16.1 explicitly keeps pack arity unbounded in the front end. [Stampability 2](../../../../specs/stampability/requirements.md#L58) requires termination of its storage classifier, a different decision. The old emitter reports MIST0027 for union specialization and MIST0678 for increasing pack width. It can leave an ordinary generic method open.

Staged Stage 2 now retains the path that reached each queued body. `ClosingPath` checks repeated declaration identities along that path, including the source of a synthesized accessor. It checks nesting at a corresponding position and increasing pack width. It allows a fixed argument to propagate through the positions before treating repeated growth as unsupported. Independent roots and siblings have no shared growth history. Exact-key deduplication still handles cycles with no growth. This guard covers expanding paths. Arbitrary callbacks have no such termination guarantee.

Tier 2 `ClosingPathTests` covers direct and mutual growth, wider packs, regenerated accessors, immediate field recursion, finite siblings and a finite recursion that shifts a fixed argument through two positions. The [earlier bounded observation](coverage.md#rules-with-an-audit-gap) reached its sixth visit without stopping. The tests bound body callbacks at six and require the named refusal. [GrowingUse](../programs/GrowingUse/Program.mist) uses `Grow<Box<T>>()`. I used `build` because executing the program would itself recurse indefinitely.

| Pipeline | Exit | Stdout | Stderr |
| --- | --- | --- | --- |
| standard | 0 | empty | empty |
| staged | 1 | empty | `error MIST0736: The staged pipeline cannot emit unbounded specialization of 'Grow'.` |

## Diagnostic inventory

I counted **44 distinct numbers** at the reporting sites under `Backends/CSharpTranspiler/{Emitter,Lowering}`. Of these, **21** belong to the retiring implementation, **11** concern a limitation also present on staged, and **12** concern language checks or proposed checks. A number with several call sites counts once. The last group includes the cases where the spec only covers part of what the old emitter checks.

I traced the descriptor arguments through `EmissionDiagnostics.Refuse`, `RefuseOnce`, `Report`, `Fallback`, the implicit-drop and struct-default delegates, `SlotLift`, `SpecializationUse`, direct bag calls and factory admissions. The split by declaring class is 39 Backend, two ProgramModel and three ProgramAnalysis. Six further descriptors in `BackendDiagnostics.cs` have **no reporting site** in the two folders. MIST0002 (empty output), MIST0003 (Roslyn), MIST0004 (reference version conflict), MIST0005 (framework reference), MIST0006 (assembly load) and MIST0736 (staged stop) are outside the count.

Program names below refer to [programs](../programs/) or [facts/programs](../facts/programs/). A related control demonstrates the named operation only. In particular it cannot prove that every shape formerly refused now works. An internal failure or missing target template need not have a valid source reproducer.

Two other descriptor names appear without being reported. `FieldEmitter` uses `nameof(DeclarationModifierDiagnostics.RefOnField)` in an internal exception. MIST0047 comes from DeclarationModifierPlacement under [ref parameters](../../../../specs/ref-parameters/requirements.md#L115). `ParameterEmitter` mentions ParamsArrayNotLast only in an XML documentation link. MIST0413 comes from ParameterBuilder under [variadics](../../../../specs/variadics/requirements.md#L64).

### Retiring implementation · 21

| Number | Old diagnostic and disposition | Staged evidence or scope |
| --- | --- | --- |
| MIST0001 | MissingIntrinsicEmissionTemplate. No entry in the old C# substitution table. | Staged builds calls and operators directly. CallsOperators exercises intrinsic operations. |
| MIST0009 | ReadonlyRefReturn. The old ambiguous-signature guard. | R08 below. The struct probe built on staged. |
| MIST0010 | UnsupportedUnionPattern. A single C# pattern cannot address several carrier accessors. | Staged lowers tests to steps. UnionsTests exercises the carrier and PatternsCorrelation exercises alternative payloads. |
| MIST0011 | UnsupportedEnumPattern. The old combinator needs a C# constant for an enum variant. | Staged builds comparisons. EnumFlags exercises variant and exact tests. |
| MIST0012 | UnsupportedUnknownPropertyPattern. A combinator does not supply the old C# binding. | Staged makes observations explicit. CallDiscardedProperty exercises property matching. |
| MIST0014 | UnsupportedImplicitSlice. The old C# implicit slice cannot inject a wait or an inaccessible call. | PatternsReads exercises explicit count, index and range calls. Wait safety still applies. |
| MIST0016 | ForeignConstructorConstraintClosure. The old synthetic interface would have to be added to an imported type. | Staged closes the constructor call directly. GenericsConstraints exercises the constrained call on a Mist type. |
| MIST0017 | MethodGroupReachedEmission. An unresolved group reaches the old expression writer. | An internal invariant. CallsFunctions exercises a resolved method group. |
| MIST0020 | UnboundedParameterizedTypeSlot. The old lifted parameter needs an abstract bound for erasure. | Staged specializes concrete uses. DeclaredSlots exercises closed contracts. No proof of arbitrary higher-kinded slot support. |
| MIST0021 | ParameterizedTypeSlotInParameter. The old return-only bridge cannot receive an erased slot. | No such bridge in staged. An unresolved constraint member can still stop discovery. |
| MIST0022 | UnboundRefinementPredicate. The old pattern writer lacks a bound predicate. | A damaged model. PatternsSlots exercises a bound refinement. |
| MIST0023 | DependentTypeParameter. The old writer encounters a value in a type parameter list. | ClosingsRuntime and ClosingsSlots exercise runtime arguments. |
| MIST0024 | UnhoistedUnitCall. No statement position for an old unit-valued expression. | Staged keeps intermediate operations explicit. UnionsUnit and FunctionsCatch exercise unit results. |
| MIST0025 | UnspecializedPack. An open pack reaches an old C# signature. | ClosingsPack and CallsPacks exercise closed signatures. |
| MIST0026 | UnionOverPackElement. No old union copy for that pack element in that host. | Joined2UnionSpread exercises spread and union handling. It does not cover every host. |
| MIST0424 | EmissionFallback. Internal failure, including the invariant frame from the shared fallback. | No old fallback on staged. The staged body check and named stops are separate mechanisms. |
| MIST0502 | SlotSensitiveClosingArgument. An old shared generic body cannot obtain the hidden description. The [witness design](../../../../specs/runtime-dependent-values/design.md#L1800) retains refusals for type objects, nested CLR tests and CLR generics that may manufacture a zeroed struct pending an owner decision. | ClosingRoutedCalls and ClosingsInterop exercise closed calls. Neither guarantees arbitrary CLR storage can carry a dependent value. |
| MIST0572 | UnsharedDrop. The old virtual Drop method needs one return convention. | R16 below. The parent and child probe built on staged. |
| MIST0628 | AccessorLocalReceiverUnavailable. The old accessor helper loses the struct receiver in a local function. | LocalWaiting and WritingWait exercise local waits and receiver storage separately. |
| MIST0721 | ConfinedStructBase. Flattening would copy a hidden .NET type name into inaccessible code. | The old visibility check and its copying convention retire. StackDefaults exercises inherited struct bodies. No exact protected CLR fixture in the two program trees. |
| MIST0729 | ConfinedMemberUse. An old relay would have to name an inaccessible type at a call. | Staged uses closed member tables. InheritedDefault exercises a default answer. No exact protected CLR fixture in the two program trees. |

### Limits also present on staged · 11

The usual staged stop is MIST0736 from `UnsupportedConstructException`. The premise that **every** common limit already has that diagnostic does not hold. The two runtime capacity rows distinguish a downstream limit from an explicit staged check.

| Number | Old diagnostic | Staged counterpart |
| --- | --- | --- |
| MIST0007 | UnsupportedStatement | `BodyLowering.Statements` names the unsupported statement kind. |
| MIST0008 | UnsupportedExpression | `BodyLowering.Expressions` names the unsupported expression kind. |
| MIST0018 | IntrinsicStructBase | R04. A direct Int32 base gives MIST0736 for `base Int32`. |
| MIST0027 | UnboundedSpecialization | R07. Growing method or owner arguments exhaust closed discovery. `ClosingPath` now stops the expansion. |
| MIST0028 | DelegateCeilingExceeded | `FunctionStorage.Choose` still builds Func or Action. A 17-input func parameter produced MIST0028 on standard and **MIST0003** on staged. [Variadics 16.1–4](../../../../specs/variadics/requirements.md#L286) assigns the ceiling and MIST0028 exclusively to the backend. No Stage 5 arity rule. |
| MIST0581 | LentLocationInAsync | A surviving location must be reconstructible. `WaitSafety` refuses a live stack-only value or a reference signature that waits. ChosenPlaceAcrossWait exercises a recoverable lender. |
| MIST0626 | AsyncLenderUnavailable | `WaitSafety` can refuse a place lent to a member that waits. R15 addresses the old slot convention separately. WritingWait and ArgumentIndexerRef exercise working cases. |
| MIST0627 | AsyncMemberPosition | `WaitSafety` can refuse a wait in a host such as an initializer. FunctionsWait and WaitsConstructor run on staged despite the old position restriction. |
| MIST0678 | UnboundedPackSpecialization | R07. A pack that grows on each recurrence needs endlessly many signatures. The width case now stops with the construct named. |
| MIST0697 | StackValueAcrossAwait | `WaitSafety` checks liveness and names the stack-only local. DeclaredStack is a synchronous control. |
| MIST0733 | StorageTooLarge | [Packed types](../../../../specs/packed-types/requirements.md#L448) explicitly assigns the 524,280-bit ceiling to the backend. The CLR still limits loadable storage. No equivalent general staged byte-size preflight was found. Packed storage controls do not prove oversized layouts load. |

### Language decisions and proposed restrictions · 12

| Number | Diagnostic | Owner outside both emitters or extent of the spec |
| --- | --- | --- |
| MIST0013 | UnsupportedSizedElementTest | R18 above. RuntimeTypeAnalyzer and UnobservedLengths. |
| MIST0015 | StructInheritanceFieldCollision | [struct-inheritance 3.3](../../../../specs/struct-inheritance/requirements.md#L62) forbids hiding an ancestor field. DeclarationShapeAnalyzer.CheckRedeclarations reports the source redeclaration. MIST0015 is the extra flattening diagnostic. |
| MIST0019 | ForeignConformance | R05 above. ClrDeclarationAnalyzer. |
| MIST0209 | ReferenceToNonLocation | PositionAnalyzer and UnknownViewPlaces check addressability. R11 below separates the missing implementation relay. |
| MIST0409 | UnprovenPackIndex | [variadics 6.4](../../../../specs/variadics/requirements.md#L143) names indexing in a type position. PackTypePositions checks that. MissingPackElements also uses the code for a projected member absent at one emitted width. The criterion does not prescribe that lowering check. |
| MIST0492 | TypeValueOfValueRoutedClosing | R13 above. RuntimeTypeAnalyzer. |
| MIST0499 | ValueRoutedSlotOutOfReach | [Runtime-dependent values](../../../../specs/runtime-dependent-values/design.md#L2360) distinguishes unreachable reads from attribute arguments. ScopeResolver.RefuseOpenAttributeSlot and RefuseOpenAttributeType check constant attribute arguments. A hidden argument unavailable inside a substituted old union copy is specific to that representation. |
| MIST0500 | ValueRoutedParameterAsType | [Runtime-dependent values](../../../../specs/runtime-dependent-values/design.md#L2366) gives `x is N` and `List<N>`. ScopeResolver.NameLookup reports DependentValueUsedAsType when a value is named as a type. The old descriptor is a last check when spelling a routed parameter. |
| MIST0516 | ExchangeOperandNotALocation | [ownership-v3 8.2](../../../../specs/ownership-v3/requirements.md) requires a named storage location. ExchangeAnalyzer checks operands. The displaced index after spreading a preceding pack is a check on the old emitted tuple. |
| MIST0679 | RefStructPatternAcrossAwait | [Drop semantics 7.11](../../../../specs/drop-semantics/requirements.md#L170) counts pattern cleanup as a suspension. PatternSuspensionAnalyzer uses PatternSuspensions.Conflicts over the flow graph and cleanup plan. The emitter also checked promoted waits. |
| MIST0702 | FlagsOnMistDeclaration | R01 above. ClrDeclarationAnalyzer. |
| MIST0734 | PackElementOfUnknownType | No exact specification for the old ShiftedPackElements consumer and position matrix. [Variadics 10.1](../../../../specs/variadics/requirements.md#L197) defines the projections at a given width. It does not require refusing a particular open use merely because one emitted width shifts its element. No new prohibition. |

## Restrictions left out

The following five probes distinguish the rules in the specs from the conventions in the old backend. These were scratch builds using the starting compiler. A successful build says nothing about the behavior of an uncalled member. The [audit](coverage.md#rules-with-an-audit-gap) supplies the exact synthetic inputs for R11 and R15.

### R04 · Intrinsic base struct

[Struct inheritance 2.1–6](../../../../specs/struct-inheritance/requirements.md#L44) requires the builder to “resolve the base struct type and store it on the StructType as a BaseType property.” It excludes missing bases, classes, interfaces, cycles and chains over 64 levels. It makes no exception for an intrinsic struct. The [diagnostic crosswalk](../../../../specs/diagnostics/crosswalk.md#L29) records a number only. `StructFlattener.ReportIntrinsicBase` reports MIST0018 on the direct child, once even with a grandchild. For `public struct Child : Int32 {}` standard gave MIST0018 at (2,1) and staged gave MIST0736 naming `base Int32`. No declaration rule added.

### R08 · Readonly receiver and ref result

[Ref parameters 4.2 and 4.4](../../../../specs/ref-parameters/requirements.md#L81) recognizes “`ref readonly` (or `readonly ref`)” as a ref-readonly return modifier and requires a location that outlives the call. There is no additional refusal for the two modifier flags. [The port note](../../../../specs/ownership-v3/port/book-switch.md#L135) describes the discrepancy. `MethodEmitter.ReportReadonlyRefReturn` reports MIST0009 at the owner for a readonly method returning by ref without the readonly-result flag. For a struct with static field X and `public readonly ref int View() { return ref X; }`, standard gave MIST0009 at (2,1) and staged built successfully. No ambiguity rule added.

### R11 · Missing relay through an unknown view

[Unknown type 9.2](../../../../specs/unknown-type/requirements.md#L145) considers a field that “transitively contains T at a Storage_Location position” when deciding whether a write reaches T. Requirement 10 controls member visibility. Neither makes availability of a generated relay a condition of a legal write. In `Box<T>`, the field `Point At` and its `int X` are independent of T. The old `BodyEmitter.UnknownRelays` path reports MIST0209 on the intermediate access in `view.At.X = 1` when it has neither a usable base nor a relay. No such language check added.

A declared Mist class supplies the relay missing on the synthetic owner. With `Box<unknown> view` standard built it. Staged reached Roslyn with MIST0003 because the return value of `Box_Of_Unknown.At` is not a variable. This is a storage issue. Forbidding the source write would reject the working standard program.

### R15 · Lending convention of a slot

[Abstract type unification 14.5](../../../../specs/abstract-type-unification/requirements.md#L292) says “verify name, return type, and parameter types all match exactly.” [Ownership 12.2](../../../../specs/ownership-v3/requirements.md#L806) says that a lease passed to an async member lasts “until the task that call produces is awaited”. Neither requires matching the positions of generated lending cells. The [MIST0626 examples](../../../../specs/explicit-closing-implementations/design.md#L242) concern waits and receiver storage at calls.

`AsyncLentLocations.RefusesSlot` reports MIST0626 on the async side when the slot and answer disagree on cells, including the audited borrowed linear struct. A source control pairing `int Read(borrowed Token value)` with an explicitly async answer already got MIST0184 at (2,125) on both pipelines for different signatures. That control does not reproduce the hand-built pair with matching result types. `SlotSignatures.Answers` is unchanged.

### R16 · Result of Drop in a class hierarchy

[Drop semantics 2.2](../../../../specs/drop-semantics/requirements.md#L54) allows “any return type, including `void`”. [10.1, 10.3 and 10.9](../../../../specs/drop-semantics/requirements.md#L211) require synthesis for droppable fields and a void synthesized result. The effective inherited method provision is for structs. [Ownership 1.2](../../../../specs/ownership-v3/requirements.md#L149) constrains repeatable cleanup on an unrestricted base. No requirement bans the audited pair of linear classes. The [port map](../../../../specs/ownership-v3/port/map-A-model-binder.md#L247) retains MIST0572 as a backend check.

`DropEmitter.ReportUnshared` reports MIST0572 on the child where there is no common result convention. With a Parent returning its field from `owned Token Drop()` and a Child needing cleanup for another Token, standard gave MIST0572 at (2,153) and staged built successfully. No additional discipline check added.

## Verification

I compared the CLI built from `713594d2093e169d0cd07d78b1b842470ee81757` with the one built from `ea1e95f25`. Each pipeline was compared with itself. The set of manifests matched the starting Git tree exactly. It includes failing probes and the 38 projects from the prior audit.

| Project tree | Projects |
| --- | ---: |
| `samples` | 125 |
| `spikes/backend/staged/programs` | 191 |
| `spikes/backend/staged/facts/programs` | 39 |
| `spikes/backend/staged/notes/old-tests` | 38 |

On each pipeline, I used `run` for 359 projects, `build` for 33 (libraries and the WindowsLocale cross-build) and `test` for the Testing library. Each command used `--quiet` and an explicit pipeline. The two nested C# builds that invoke Mist needed the corresponding CLI directory on PATH. The following counts held both before and after.

| Pipeline | Exit 0 | Exit 1 | Exit 7 | Exit 134 |
| --- | ---: | ---: | ---: | ---: |
| standard | 362 | 28 | 1 | 2 |
| staged | 368 | 23 | 1 | 1 |

All 786 exit statuses and stderr streams matched. All 784 run and build stdout streams matched byte for byte, including the output of programs returning a nonzero status. `AllFeaturesV2` exited 0 with empty stderr and matched all 112,314 bytes (3,863 lines) of `samples/__baselines__/AllFeaturesV2.out` on both pipelines. Both `mist test` commands passed 5 of 5. The only raw stdout differences were the elapsed milliseconds printed by restore and VSTest. No previously working project had to be excluded. No existing test, sample, baseline, old emitter file or Storm source changed.

Both STAGES searches passed. Outside Facts the only analysis import was `Mist.ProgramAnalysis.Content`. The tracked source scan found no thread-static, thread-local or async-local field beyond the retiring folders. The string in `TreeBuilder.Contexts` describes a type for the user's compiled program. Of 36,181 fields reflected in Mist.Core, the only such fields were in Lowering (139), Emitter (162) and the excluded generated parser (9 in build output). Of 19,456 fields in ProgramAnalysis, ProgramModel and Staged, all 2,879 writable statics were compiler-generated delegate caches. Source review found no new shared mutable state. Field metadata alone cannot detect writes through readonly references.

The macOS runs used `taskpolicy -a` and SDK 10.0.113. `dotnet build Mist.slnx` succeeded with zero warnings and zero errors. `dotnet format Mist.slnx --verify-no-changes` exited 0 with no diagnostics. The focused ledger `TestResults/ledger/20261227-191707-4-hJ01fL` passed all 29 new cases (14 Tier 1 and 15 Tier 2).

The full `dotnet test Mist.slnx` run through `tools/test-ledger/run.sh` passed all 39,934 tests. The ledger at `TestResults/ledger/20261227-192414-5-Nb4LgR` recorded 38,620 Mist tests, 333 CLI tests, 46 Storm integration tests and 935 generator tests. The command exited 0 and `failures.txt` was empty.
