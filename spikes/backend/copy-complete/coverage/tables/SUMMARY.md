## Totals

| Scope | Files | Executable | Run off | Run on | Only off | Only on | Neither | Executions off | Executions on |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Source/Mist/Backends | 697 | 81966 | 48288 | 48098 | 617 | 427 | 33251 | 507272112 | 532400670 |
| Lowering | 269 | 29604 | 19204 | 19220 | 288 | 304 | 10096 | 303055075 | 324547083 |
| Emitter | 348 | 47032 | 25457 | 25251 | 329 | 123 | 21452 | 125487252 | 128377428 |
| d_gen_slots | 25 | 4587 | 3189 | 3190 | 25 | 26 | 1372 | 75355016 | 88201645 |
| d_gen_witness | 20 | 2922 | 1705 | 1642 | 66 | 3 | 1214 | 5355422 | 5601290 |
| d_gen_copies | 43 | 5143 | 2740 | 2902 | 16 | 178 | 2225 | 21570509 | 24936717 |
| d_gen_other | 18 | 3018 | 2036 | 1973 | 118 | 55 | 927 | 70430532 | 70883765 |
| d_struct | 9 | 1216 | 761 | 760 | 1 | 0 | 455 | 7025023 | 8090465 |
| The five groups | 115 | 16886 | 10431 | 10467 | 226 | 262 | 6193 | 179736502 | 197713882 |

## d_gen_slots

| Mechanism | Files | Executable | Run off | Run on | Only off | Only on | Neither | Executions off | Executions on |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| SlotRoutes | 4 | 620 | 563 | 563 | 2 | 2 | 55 | 30428606 | 39384768 |
| SlotBases | 4 | 792 | 620 | 618 | 2 | 0 | 172 | 18318859 | 18590393 |
| SlotReach | 2 | 591 | 342 | 350 | 0 | 8 | 241 | 130571 | 159071 |
| SlotSensitivity | 3 | 697 | 606 | 606 | 0 | 0 | 91 | 16534905 | 19982588 |
| SlotAnchors | 1 | 244 | 221 | 221 | 0 | 0 | 23 | 553105 | 571437 |
| SlotPredicates | 1 | 85 | 69 | 69 | 0 | 0 | 16 | 329188 | 334793 |
| PassedClosings | 1 | 140 | 32 | 32 | 0 | 0 | 108 | 2324 | 7395 |
| DividedSlots | 1 | 32 | 0 | 0 | 0 | 0 | 32 | 0 | 0 |
| LengthClosings | 1 | 292 | 82 | 82 | 0 | 0 | 210 | 830841 | 831001 |
| SlotLift | 1 | 281 | 208 | 187 | 21 | 0 | 73 | 6605773 | 6720917 |
| AppliedSlotLifts | 1 | 34 | 25 | 25 | 0 | 0 | 9 | 981867 | 977480 |
| SlotOptionals | 1 | 119 | 52 | 52 | 0 | 0 | 67 | 35210 | 35774 |
| HiddenSlot | 1 | 166 | 99 | 115 | 0 | 16 | 51 | 146290 | 146684 |
| SlotWriters | 1 | 75 | 17 | 17 | 0 | 0 | 58 | 37908 | 38226 |
| DefaultClosings | 1 | 286 | 240 | 240 | 0 | 0 | 46 | 401254 | 401258 |
| HiddenSlotRelays | 1 | 133 | 13 | 13 | 0 | 0 | 120 | 18315 | 19860 |

## d_gen_witness

| Mechanism | Files | Executable | Run off | Run on | Only off | Only on | Neither | Executions off | Executions on |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| ClosingWitnesses | 3 | 725 | 432 | 432 | 0 | 0 | 293 | 1565840 | 1621910 |
| ConstructorWitnesses | 3 | 590 | 334 | 316 | 21 | 3 | 253 | 1014364 | 1064528 |
| DefaultWitnesses | 3 | 463 | 352 | 336 | 16 | 0 | 111 | 1343090 | 1429443 |
| ContextKeyWitnesses | 1 | 80 | 76 | 59 | 17 | 0 | 4 | 628337 | 659776 |
| EnclosingWitnesses | 1 | 88 | 19 | 19 | 0 | 0 | 69 | 108790 | 108819 |
| ConstructorConstraintInterfaces | 1 | 83 | 80 | 80 | 0 | 0 | 3 | 6012 | 5594 |
| ZeroedFactories | 1 | 277 | 82 | 81 | 1 | 0 | 195 | 71018 | 73642 |
| HeldFactories | 1 | 102 | 14 | 14 | 0 | 0 | 88 | 6943 | 7034 |
| DefaultSynthesis | 1 | 131 | 120 | 120 | 0 | 0 | 11 | 196880 | 206406 |
| DefaultConstraintWitness | 1 | 43 | 43 | 32 | 11 | 0 | 0 | 127510 | 133281 |
| StaticDefaults | 1 | 68 | 67 | 67 | 0 | 0 | 1 | 26814 | 27274 |
| StaticDefaultOrder | 1 | 98 | 57 | 57 | 0 | 0 | 41 | 17059 | 18288 |
| StoredDefaults | 1 | 81 | 29 | 29 | 0 | 0 | 52 | 242765 | 245295 |
| ReceiverDefaults | 1 | 93 | 0 | 0 | 0 | 0 | 93 | 0 | 0 |

## d_gen_copies

| Mechanism | Files | Executable | Run off | Run on | Only off | Only on | Neither | Executions off | Executions on |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| UnionSpecialization | 22 | 2438 | 1152 | 1244 | 9 | 101 | 1185 | 7735816 | 10570843 |
| CopyReach | 1 | 181 | 123 | 123 | 0 | 0 | 58 | 1411598 | 1412156 |
| SpecializationGrowth | 1 | 109 | 82 | 95 | 0 | 13 | 14 | 52476 | 147591 |
| SpecializationCycles | 1 | 38 | 30 | 36 | 0 | 6 | 2 | 5894 | 32863 |
| NestedUnionPlacement | 1 | 212 | 68 | 72 | 0 | 4 | 140 | 112832 | 240008 |
| NestedUnionDependencies | 10 | 961 | 363 | 395 | 0 | 32 | 566 | 2886408 | 3275908 |
| CarrierVisibility | 1 | 124 | 68 | 82 | 0 | 14 | 42 | 423080 | 513479 |
| UnionEntry | 1 | 209 | 179 | 179 | 0 | 0 | 30 | 1087803 | 1106820 |
| UnionCarrierNames | 1 | 102 | 94 | 94 | 0 | 0 | 8 | 3432632 | 3432632 |
| HeldUnions | 1 | 257 | 179 | 187 | 0 | 8 | 70 | 2890707 | 2892492 |
| DependentCarrierNames | 1 | 183 | 157 | 150 | 7 | 0 | 26 | 1398275 | 1173080 |
| StaticHolders | 1 | 310 | 235 | 235 | 0 | 0 | 75 | 132758 | 138575 |
| ClosingStatics | 1 | 19 | 10 | 10 | 0 | 0 | 9 | 230 | 270 |

## d_gen_other

| Mechanism | Files | Executable | Run off | Run on | Only off | Only on | Neither | Executions off | Executions on |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| MonomorphSet | 1 | 179 | 160 | 106 | 54 | 0 | 19 | 50582813 | 50585587 |
| PackWidthGrowth | 1 | 35 | 25 | 25 | 0 | 0 | 10 | 591902 | 591902 |
| StampInstantiations | 1 | 178 | 171 | 171 | 0 | 0 | 7 | 4583149 | 4584266 |
| ConstraintClosureMap | 1 | 82 | 64 | 64 | 0 | 0 | 18 | 4504 | 4873 |
| RespelledAnswers | 1 | 101 | 7 | 23 | 0 | 16 | 78 | 3594 | 3642 |
| StorageStamping | 1 | 231 | 203 | 177 | 26 | 0 | 28 | 81027 | 88446 |
| StampRepresentation | 1 | 121 | 76 | 76 | 0 | 0 | 45 | 586188 | 586558 |
| DelegateCeiling | 1 | 216 | 129 | 129 | 0 | 0 | 87 | 2262391 | 2265799 |
| StorageLimits | 1 | 154 | 140 | 140 | 0 | 0 | 14 | 1279508 | 1279511 |
| UnknownUnions | 1 | 104 | 58 | 58 | 0 | 0 | 46 | 1110375 | 1127663 |
| RespelledGroups | 1 | 223 | 154 | 153 | 1 | 0 | 69 | 17895 | 18857 |
| OverloadPinning | 1 | 168 | 137 | 137 | 0 | 0 | 31 | 554917 | 557952 |
| QualifiedCall | 1 | 453 | 237 | 276 | 0 | 39 | 177 | 2547189 | 2570587 |
| StampVisibility | 1 | 123 | 104 | 104 | 0 | 0 | 19 | 2503438 | 2914941 |
| Monomorph | 1 | 128 | 99 | 67 | 32 | 0 | 29 | 539159 | 514910 |
| StructStamp | 1 | 279 | 194 | 189 | 5 | 0 | 85 | 82163 | 85144 |
| UnknownClosings | 1 | 193 | 28 | 28 | 0 | 0 | 165 | 95646 | 97824 |
| ClosingFills | 1 | 50 | 50 | 50 | 0 | 0 | 0 | 3004674 | 3005303 |

## d_struct

| Mechanism | Files | Executable | Run off | Run on | Only off | Only on | Neither | Executions off | Executions on |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| StructFlattener | 1 | 189 | 137 | 137 | 0 | 0 | 52 | 58210 | 60001 |
| FlattenedStruct | 1 | 18 | 18 | 18 | 0 | 0 | 0 | 24719 | 25563 |
| DefaultMemberDuplication | 1 | 493 | 234 | 234 | 0 | 0 | 259 | 183420 | 191637 |
| KeptDefaults | 1 | 47 | 3 | 3 | 0 | 0 | 44 | 255 | 273 |
| HiddenBaseCall | 1 | 100 | 91 | 91 | 0 | 0 | 9 | 304457 | 306464 |
| AbsorbedOverloads | 1 | 44 | 40 | 40 | 0 | 0 | 4 | 990 | 990 |
| StructAncestorFactory | 1 | 78 | 74 | 74 | 0 | 0 | 4 | 22321 | 23104 |
| BaseMembers | 1 | 187 | 114 | 113 | 1 | 0 | 73 | 5605874 | 6608643 |
| AbsorbedAbstracts | 1 | 60 | 50 | 50 | 0 | 0 | 10 | 824777 | 873790 |

## Files that run with the switch off and never with it on

None.

## Classes that run with the switch off and never with it on

None.

## Methods that run with the switch off and never with it on

| File | Class | Method | Executable | Run off |
| --- | --- | --- | ---: | ---: |
| Backends/CSharpTranspiler/Lowering/ConstructorInitializers.cs | ConstructorInitializers | Apply | 26 | 23 |
| Backends/CSharpTranspiler/Lowering/MonomorphReference.cs | MonomorphReference | SpecializedArguments | 18 | 18 |
| Backends/CSharpTranspiler/Emitter/BodyEmitter.Conversions.cs | BodyEmitter | Bounds | 18 | 18 |
| Backends/CSharpTranspiler/Emitter/ShiftedPackElements.cs | ShiftedPackElements | Position | 16 | 14 |
| Backends/CSharpTranspiler/Lowering/Monomorph.cs | Monomorph | Parameters | 13 | 13 |
| Backends/CSharpTranspiler/Emitter/AccessorHolder.cs | AccessorHolder | Write | 13 | 13 |
| Backends/CSharpTranspiler/Lowering/SlotLift.cs | SlotLift | AtEachClosing | 10 | 10 |
| Backends/CSharpTranspiler/Emitter/BodyEmitter.CaptureLocals.cs | BodyEmitter | OutsideBody | 10 | 10 |
| Backends/CSharpTranspiler/Emitter/AccessorHolder.cs | AccessorHolder | Place | 9 | 9 |
| Backends/CSharpTranspiler/Emitter/AccessorHolder.cs | AccessorHolder | MoveNext | 9 | 9 |
| Backends/CSharpTranspiler/Emitter/AccessorTarget.cs | AccessorTarget | Arguments | 11 | 9 |
| Backends/CSharpTranspiler/Lowering/ConstructorWitnesses.cs | ConstructorWitnesses | Member | 13 | 7 |
| Backends/CSharpTranspiler/Lowering/StorageStamping.cs | StorageStamping | Writes | 8 | 7 |
| Backends/CSharpTranspiler/Lowering/StorageStamping.cs | StorageStamping | RegistryValue | 9 | 7 |
| Backends/CSharpTranspiler/Emitter/MonomorphEmitter.cs | MonomorphEmitter | EmitSpecialization | 7 | 7 |
| Backends/CSharpTranspiler/Emitter/ShiftedPackElements.cs | ShiftedPackElements | Elements | 8 | 7 |
| Backends/CSharpTranspiler/Lowering/DefaultConstraintWitness.cs | DefaultConstraintWitness | Supplied | 6 | 6 |
| Backends/CSharpTranspiler/Lowering/LifetimeLowering.cs | LifetimeLowering | Release | 10 | 6 |
| Backends/CSharpTranspiler/Emitter/AbstractDispatch.Kept.cs | AbstractDispatch | Constrains | 9 | 6 |
| Backends/CSharpTranspiler/Emitter/ShiftedPackElements.cs | ShiftedPackElements | Shifted | 11 | 6 |
| Backends/CSharpTranspiler/Emitter/TypeNameEmitter.cs | TypeNameEmitter | IsReshaped | 8 | 6 |
| Backends/CSharpTranspiler/Lowering/DependentCarrierNames.cs | DependentCarrierNames | CarrierRead | 5 | 5 |
| Backends/CSharpTranspiler/Lowering/Monomorph.cs | Monomorph | Enter | 5 | 5 |
| Backends/CSharpTranspiler/Lowering/StructStamp.cs | StructStamp | Supplied | 5 | 5 |
| Backends/CSharpTranspiler/Emitter/AccessorHolder.cs | AccessorHolder | NameFor | 5 | 5 |
| Backends/CSharpTranspiler/Emitter/BodyEmitter.BaseReach.cs | BodyEmitter | Entered | 7 | 5 |
| Backends/CSharpTranspiler/Emitter/BodyEmitter.OwedReleases.cs | BodyEmitter | Owed | 7 | 5 |
| Backends/CSharpTranspiler/Lowering/ConstructionLowering.cs | ConstructionLowering | CarriesFieldState | 4 | 4 |
| Backends/CSharpTranspiler/Lowering/DefaultWitnesses.cs | DefaultWitnesses | Encloses | 4 | 4 |
| Backends/CSharpTranspiler/Lowering/Monomorph.cs | Monomorph | Element | 4 | 4 |
| Backends/CSharpTranspiler/Emitter/ConstraintEmitter.cs | ConstraintEmitter | MoveNext | 16 | 4 |
| Backends/CSharpTranspiler/Emitter/UnsafeAccessors.cs | UnsafeAccessors | HolderName | 4 | 4 |
| Backends/CSharpTranspiler/Lowering/ConstructorWitnesses.Slots.cs | ConstructorWitnesses | Receiver | 3 | 3 |
| Backends/CSharpTranspiler/Lowering/ContextKeyWitnesses.cs | ContextKeyWitnesses | Name | 3 | 3 |
| Backends/CSharpTranspiler/Lowering/ContextKeyWitnesses.cs | ContextKeyWitnesses | Spell | 3 | 3 |
| Backends/CSharpTranspiler/Lowering/ContextKeyWitnesses.cs | ContextKeyWitnesses | Erase | 3 | 3 |
| Backends/CSharpTranspiler/Lowering/Monomorph.cs | Monomorph | Owns | 3 | 3 |
| Backends/CSharpTranspiler/Lowering/Monomorph.cs | Monomorph | ElementCount | 3 | 3 |
| Backends/CSharpTranspiler/Lowering/Monomorph.cs | Monomorph | Dispose | 3 | 3 |
| Backends/CSharpTranspiler/Lowering/MonomorphSet.cs | MonomorphSet | TypeSpecialization | 3 | 3 |
| Backends/CSharpTranspiler/Lowering/UnionSpecialization.Blocks.cs | UnionSpecialization | <Require>g__isOpen|6 | 3 | 3 |
| Backends/CSharpTranspiler/Emitter/AccessorHolder.cs | AccessorHolder | IsInsideAGeneric | 3 | 3 |
| Backends/CSharpTranspiler/Emitter/AccessorHolder.cs | AccessorHolder | Width | 3 | 3 |
| Backends/CSharpTranspiler/Emitter/AccessorTarget.cs | AccessorTarget | Suffix | 3 | 3 |
| Backends/CSharpTranspiler/Emitter/AccessorTarget.cs | AccessorTarget | IsSpecialized | 3 | 3 |
| Backends/CSharpTranspiler/Emitter/BodyEmitter.Arguments.cs | BodyEmitter | SpreadPack | 3 | 3 |
| Backends/CSharpTranspiler/Emitter/CloneCopyEmitter.cs | CloneCopyEmitter | Holder | 3 | 3 |
| Backends/CSharpTranspiler/Emitter/ConstraintEmitter.cs | ConstraintEmitter | Refused | 3 | 3 |
| Backends/CSharpTranspiler/Emitter/MethodEmitter.cs | MethodEmitter | Spelled | 3 | 3 |
| Backends/CSharpTranspiler/Lowering/ZeroedFactories.cs | ZeroedFactories | get_Possible | 1 | 1 |
| Backends/CSharpTranspiler/Emitter/AccessorHolder.cs | AccessorHolder | get_Name | 1 | 1 |
| Backends/CSharpTranspiler/Emitter/AccessorHolder.cs | AccessorHolder | get_Widths | 1 | 1 |
| Backends/CSharpTranspiler/Emitter/UnsafeAccessors.cs | UnsafeAccessors | get_Members | 1 | 1 |

## Files that run in neither mode

| File | Executable |
| --- | ---: |
| Backends/CSharpTranspiler/AmbientProvider/NativeSlotOverrides.cs | 77 |
| Backends/CSharpTranspiler/AssemblyConflictRule.cs | 6 |
| Backends/CSharpTranspiler/Emitter/AsyncConstructorEmitter.cs | 159 |
| Backends/CSharpTranspiler/Emitter/AsyncMemberPosition.cs | 3 |
| Backends/CSharpTranspiler/Emitter/AsyncReceiverStorage.cs | 68 |
| Backends/CSharpTranspiler/Emitter/BodyEmitter.CarrierLeases.cs | 76 |
| Backends/CSharpTranspiler/Emitter/BodyEmitter.CoalescedLocations.cs | 69 |
| Backends/CSharpTranspiler/Emitter/BodyEmitter.ConstructionConditional.cs | 87 |
| Backends/CSharpTranspiler/Emitter/BodyEmitter.ConstructionReceiver.cs | 48 |
| Backends/CSharpTranspiler/Emitter/BodyEmitter.DeferredMemberSwitch.cs | 101 |
| Backends/CSharpTranspiler/Emitter/BodyEmitter.DeferredPatternReads.cs | 116 |
| Backends/CSharpTranspiler/Emitter/BodyEmitter.FieldLenders.cs | 68 |
| Backends/CSharpTranspiler/Emitter/BodyEmitter.InitializerPaths.cs | 267 |
| Backends/CSharpTranspiler/Emitter/BodyEmitter.MatchedMemberProjection.cs | 96 |
| Backends/CSharpTranspiler/Emitter/BodyEmitter.MixedAsyncLoans.cs | 143 |
| Backends/CSharpTranspiler/Emitter/BodyEmitter.ProjectedUnionLoans.cs | 118 |
| Backends/CSharpTranspiler/Emitter/BodyEmitter.SelectedPatternStorage.cs | 112 |
| Backends/CSharpTranspiler/Emitter/BodyEmitter.StackOptionalLocations.cs | 72 |
| Backends/CSharpTranspiler/Emitter/BodyEmitter.SuspendedSelections.cs | 156 |
| Backends/CSharpTranspiler/Emitter/BodyEmitter.SwitchBindingLiveness.cs | 31 |
| Backends/CSharpTranspiler/Emitter/BodyEmitter.SwitchCarrierObservations.cs | 42 |
| Backends/CSharpTranspiler/Emitter/BodyEmitter.SwitchGuardValue.cs | 162 |
| Backends/CSharpTranspiler/Emitter/BodyEmitter.SwitchListObservations.cs | 77 |
| Backends/CSharpTranspiler/Emitter/BodyEmitter.SwitchObservationFlow.cs | 56 |
| Backends/CSharpTranspiler/Emitter/BodyEmitter.SwitchObservations.cs | 273 |
| Backends/CSharpTranspiler/Emitter/BodyEmitter.UnionPatternLenders.cs | 45 |
| Backends/CSharpTranspiler/Emitter/GenericStructConstruction.cs | 73 |
| Backends/CSharpTranspiler/Emitter/LiftedCloneEmitter.cs | 8 |
| Backends/CSharpTranspiler/Emitter/NewtypeEmitter.cs | 76 |
| Backends/CSharpTranspiler/Emitter/OpenClrSlotCall.cs | 61 |
| Backends/CSharpTranspiler/Emitter/ReadonlyConstruction.cs | 52 |
| Backends/CSharpTranspiler/Emitter/SelectionTarget.cs | 7 |
| Backends/CSharpTranspiler/Emitter/SharedNullableStorage.cs | 83 |
| Backends/CSharpTranspiler/Emitter/StructCopyEmitter.cs | 93 |
| Backends/CSharpTranspiler/Emitter/TupleNewtypeEmitter.cs | 60 |
| Backends/CSharpTranspiler/Emitter/UnitHoisting.Initializers.cs | 56 |
| Backends/CSharpTranspiler/Emitter/UnsafeReach.Suspending.cs | 31 |
| Backends/CSharpTranspiler/Emitter/UnsafeReach.Writes.cs | 18 |
| Backends/CSharpTranspiler/FacadeEmitter.cs | 71 |
| Backends/CSharpTranspiler/Inspection/InspectionReport.cs | 60 |
| Backends/CSharpTranspiler/Inspection/ProjectionInspector.cs | 179 |
| Backends/CSharpTranspiler/Lowering/AncestorCalls.cs | 30 |
| Backends/CSharpTranspiler/Lowering/BackendFacts.cs | 4 |
| Backends/CSharpTranspiler/Lowering/BareSlotOptionals.cs | 142 |
| Backends/CSharpTranspiler/Lowering/ClosingWitnesses.Handed.cs | 28 |
| Backends/CSharpTranspiler/Lowering/DividedSlots.cs | 32 |
| Backends/CSharpTranspiler/Lowering/NominalDelegates.cs | 47 |
| Backends/CSharpTranspiler/Lowering/PackSlotAnswers.cs | 18 |
| Backends/CSharpTranspiler/Lowering/PlaceReads.cs | 111 |
| Backends/CSharpTranspiler/Lowering/ReceiverDefaults.cs | 93 |
| Backends/CSharpTranspiler/Lowering/ReceiverRivals.cs | 104 |
| Backends/CSharpTranspiler/Lowering/SelfRunDefaults.cs | 41 |
| Backends/CSharpTranspiler/Lowering/SlotReach.Outside.cs | 28 |
| Backends/CSharpTranspiler/Lowering/SpecializedSlot.cs | 8 |
| Backends/CSharpTranspiler/Lowering/StaticStorageReach.cs | 51 |
| Backends/CSharpTranspiler/Lowering/UnionSpecialization.ClosedBodies.cs | 129 |
| Backends/CSharpTranspiler/Lowering/UnionSpecialization.CopiedBodies.cs | 375 |
| Backends/CSharpTranspiler/Lowering/UnionSpecialization.CopyNames.cs | 41 |
| Backends/CSharpTranspiler/Lowering/UnknownBodyCloser.cs | 237 |
| Backends/CSharpTranspiler/Runtime/PackedAccess.cs | 28 |
| Backends/CSharpTranspiler/Runtime/PackedBits.cs | 28 |
| Backends/CSharpTranspiler/Runtime/PackedReflection.cs | 245 |
| Backends/CSharpTranspiler/Runtime/PosixLocale.cs | 34 |
| Backends/CSharpTranspiler/TypeInspector.cs | 76 |
| Backends/Contracts/ForwardedType.cs | 1 |
| Backends/Contracts/ForwardingCandidate.cs | 5 |

## What the lines that run with the switch on are reached by

| Scope | Run on | Also in the program without run-time closings | Only with run-time closings | Also in GenericTypes alone | Also in HelloMist alone |
| --- | ---: | ---: | ---: | ---: | ---: |
| Source/Mist/Backends | 48098 | 43471 | 4627 | 22151 | 22995 |
| Lowering | 19220 | 17389 | 1831 | 8978 | 9187 |
| Emitter | 25251 | 22455 | 2796 | 9824 | 10454 |
| d_gen_slots | 3190 | 2531 | 659 | 1655 | 1674 |
| d_gen_witness | 1642 | 1174 | 468 | 833 | 835 |
| d_gen_copies | 2902 | 2656 | 246 | 1717 | 1739 |
| d_gen_other | 1973 | 1866 | 107 | 941 | 990 |
| d_struct | 760 | 700 | 60 | 355 | 361 |
| The five groups | 10467 | 8927 | 1540 | 5501 | 5599 |
| SlotRoutes | 563 | 469 | 94 | 396 | 397 |
| SlotBases | 618 | 489 | 129 | 292 | 296 |
| SlotReach | 350 | 188 | 162 | 95 | 95 |
| SlotSensitivity | 606 | 567 | 39 | 389 | 393 |
| SlotAnchors | 221 | 45 | 176 | 45 | 45 |
| SlotPredicates | 69 | 34 | 35 | 20 | 20 |
| PassedClosings | 32 | 32 | 0 | 32 | 32 |
| DividedSlots | 0 | 0 | 0 | 0 | 0 |
| LengthClosings | 82 | 72 | 10 | 49 | 49 |
| SlotLift | 187 | 181 | 6 | 74 | 74 |
| AppliedSlotLifts | 25 | 25 | 0 | 22 | 22 |
| SlotOptionals | 52 | 52 | 0 | 49 | 49 |
| HiddenSlot | 115 | 108 | 7 | 20 | 30 |
| SlotWriters | 17 | 17 | 0 | 17 | 17 |
| DefaultClosings | 240 | 239 | 1 | 142 | 142 |
| HiddenSlotRelays | 13 | 13 | 0 | 13 | 13 |
| ClosingWitnesses | 432 | 285 | 147 | 241 | 244 |
| ConstructorWitnesses | 316 | 175 | 141 | 92 | 96 |
| DefaultWitnesses | 336 | 278 | 58 | 215 | 215 |
| ContextKeyWitnesses | 59 | 55 | 4 | 43 | 43 |
| EnclosingWitnesses | 19 | 7 | 12 | 4 | 4 |
| ConstructorConstraintInterfaces | 80 | 80 | 0 | 9 | 9 |
| ZeroedFactories | 81 | 37 | 44 | 34 | 34 |
| HeldFactories | 14 | 7 | 7 | 7 | 7 |
| DefaultSynthesis | 120 | 118 | 2 | 92 | 92 |
| DefaultConstraintWitness | 32 | 32 | 0 | 16 | 16 |
| StaticDefaults | 67 | 56 | 11 | 41 | 41 |
| StaticDefaultOrder | 57 | 15 | 42 | 14 | 14 |
| StoredDefaults | 29 | 29 | 0 | 25 | 20 |
| ReceiverDefaults | 0 | 0 | 0 | 0 | 0 |
| UnionSpecialization | 1244 | 1221 | 23 | 830 | 833 |
| CopyReach | 123 | 123 | 0 | 110 | 110 |
| SpecializationGrowth | 95 | 95 | 0 | 46 | 46 |
| SpecializationCycles | 36 | 36 | 0 | 16 | 16 |
| NestedUnionPlacement | 72 | 72 | 0 | 17 | 17 |
| NestedUnionDependencies | 395 | 395 | 0 | 258 | 259 |
| CarrierVisibility | 82 | 81 | 1 | 52 | 52 |
| UnionEntry | 179 | 169 | 10 | 79 | 97 |
| UnionCarrierNames | 94 | 84 | 10 | 51 | 51 |
| HeldUnions | 187 | 185 | 2 | 133 | 133 |
| DependentCarrierNames | 150 | 139 | 11 | 79 | 79 |
| StaticHolders | 235 | 46 | 189 | 46 | 46 |
| ClosingStatics | 10 | 10 | 0 | 0 | 0 |
| MonomorphSet | 106 | 106 | 0 | 85 | 85 |
| PackWidthGrowth | 25 | 25 | 0 | 16 | 16 |
| StampInstantiations | 171 | 171 | 0 | 105 | 105 |
| ConstraintClosureMap | 64 | 64 | 0 | 13 | 13 |
| RespelledAnswers | 23 | 23 | 0 | 0 | 0 |
| StorageStamping | 177 | 165 | 12 | 48 | 55 |
| StampRepresentation | 76 | 70 | 6 | 62 | 62 |
| DelegateCeiling | 129 | 129 | 0 | 118 | 118 |
| StorageLimits | 140 | 140 | 0 | 4 | 4 |
| UnknownUnions | 58 | 53 | 5 | 45 | 45 |
| RespelledGroups | 153 | 153 | 0 | 33 | 33 |
| OverloadPinning | 137 | 125 | 12 | 57 | 69 |
| QualifiedCall | 276 | 259 | 17 | 137 | 125 |
| StampVisibility | 104 | 104 | 0 | 45 | 45 |
| Monomorph | 67 | 67 | 0 | 43 | 43 |
| StructStamp | 189 | 134 | 55 | 65 | 107 |
| UnknownClosings | 28 | 28 | 0 | 21 | 21 |
| ClosingFills | 50 | 50 | 0 | 44 | 44 |
| StructFlattener | 137 | 137 | 0 | 88 | 92 |
| FlattenedStruct | 18 | 18 | 0 | 16 | 16 |
| DefaultMemberDuplication | 234 | 211 | 23 | 69 | 69 |
| KeptDefaults | 3 | 3 | 0 | 0 | 0 |
| HiddenBaseCall | 91 | 91 | 0 | 42 | 39 |
| AbsorbedOverloads | 40 | 37 | 3 | 0 | 0 |
| StructAncestorFactory | 74 | 74 | 0 | 74 | 74 |
| BaseMembers | 113 | 79 | 34 | 31 | 36 |
| AbsorbedAbstracts | 50 | 50 | 0 | 35 | 35 |

## The five groups by what each mechanism is for

| Purpose | Mechanisms | Executable | Run off | Run on | Only off | Run on without run-time closings | Only off there | Run on in HelloMist alone |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| A value known only at run time | 10 | 3030 | 2160 | 2168 | 2 | 1463 | 34 | 1079 |
| A fact about T passed into a shared body | 9 | 2451 | 1432 | 1369 | 66 | 958 | 255 | 670 |
| A view closed with unknown | 4 | 1276 | 820 | 817 | 3 | 649 | 131 | 400 |
| Struct inheritance and default methods | 8 | 1029 | 647 | 647 | 0 | 621 | 0 | 325 |
| Making and placing the copies | 8 | 4246 | 2043 | 2197 | 16 | 2162 | 31 | 1414 |
| One declaration per pack width | 3 | 342 | 284 | 198 | 86 | 198 | 86 | 144 |
| Associated types | 3 | 434 | 285 | 264 | 21 | 258 | 27 | 145 |
| An abstract's member on a struct | 3 | 374 | 129 | 145 | 0 | 138 | 5 | 60 |
| Union carriers | 3 | 568 | 452 | 460 | 0 | 438 | 0 | 281 |
| Defaults and storage that starts from them | 14 | 1975 | 1515 | 1484 | 31 | 1355 | 36 | 748 |
| Naming the member C# must call | 5 | 1161 | 664 | 718 | 1 | 689 | 3 | 345 |

## The same comparison in the program without run-time closings

| Scope | Executable | Run off | Run on | Only off | Only on |
| --- | ---: | ---: | ---: | ---: | ---: |
| Source/Mist/Backends | 81966 | 44274 | 43475 | 1220 | 421 |
| Lowering | 29604 | 17809 | 17391 | 688 | 270 |
| Emitter | 47032 | 22838 | 22457 | 532 | 151 |
| d_gen_slots | 4587 | 2677 | 2531 | 162 | 16 |
| d_gen_witness | 2922 | 1430 | 1176 | 257 | 3 |
| d_gen_copies | 5143 | 2509 | 2656 | 31 | 178 |
| d_gen_other | 3018 | 1944 | 1866 | 123 | 45 |
| d_struct | 1216 | 735 | 700 | 35 | 0 |
| The five groups | 16886 | 9295 | 8929 | 608 | 242 |
| SlotRoutes | 620 | 476 | 469 | 9 | 2 |
| SlotBases | 792 | 585 | 489 | 96 | 0 |
| SlotReach | 591 | 203 | 188 | 15 | 0 |
| SlotSensitivity | 697 | 567 | 567 | 0 | 0 |
| SlotAnchors | 244 | 45 | 45 | 0 | 0 |
| SlotPredicates | 85 | 34 | 34 | 0 | 0 |
| PassedClosings | 140 | 32 | 32 | 0 | 0 |
| DividedSlots | 32 | 0 | 0 | 0 | 0 |
| LengthClosings | 292 | 82 | 72 | 10 | 0 |
| SlotLift | 281 | 208 | 181 | 27 | 0 |
| AppliedSlotLifts | 34 | 25 | 25 | 0 | 0 |
| SlotOptionals | 119 | 52 | 52 | 0 | 0 |
| HiddenSlot | 166 | 99 | 108 | 5 | 14 |
| SlotWriters | 75 | 17 | 17 | 0 | 0 |
| DefaultClosings | 286 | 239 | 239 | 0 | 0 |
| HiddenSlotRelays | 133 | 13 | 13 | 0 | 0 |
| ClosingWitnesses | 725 | 291 | 285 | 6 | 0 |
| ConstructorWitnesses | 590 | 306 | 175 | 134 | 3 |
| DefaultWitnesses | 463 | 352 | 278 | 74 | 0 |
| ContextKeyWitnesses | 80 | 76 | 55 | 21 | 0 |
| EnclosingWitnesses | 88 | 9 | 9 | 0 | 0 |
| ConstructorConstraintInterfaces | 83 | 80 | 80 | 0 | 0 |
| ZeroedFactories | 277 | 39 | 37 | 2 | 0 |
| HeldFactories | 102 | 14 | 7 | 7 | 0 |
| DefaultSynthesis | 131 | 120 | 118 | 2 | 0 |
| DefaultConstraintWitness | 43 | 43 | 32 | 11 | 0 |
| StaticDefaults | 68 | 56 | 56 | 0 | 0 |
| StaticDefaultOrder | 98 | 15 | 15 | 0 | 0 |
| StoredDefaults | 81 | 29 | 29 | 0 | 0 |
| ReceiverDefaults | 93 | 0 | 0 | 0 | 0 |
| UnionSpecialization | 2438 | 1142 | 1221 | 21 | 100 |
| CopyReach | 181 | 123 | 123 | 0 | 0 |
| SpecializationGrowth | 109 | 82 | 95 | 0 | 13 |
| SpecializationCycles | 38 | 30 | 36 | 0 | 6 |
| NestedUnionPlacement | 212 | 68 | 72 | 0 | 4 |
| NestedUnionDependencies | 961 | 363 | 395 | 0 | 32 |
| CarrierVisibility | 124 | 67 | 81 | 0 | 14 |
| UnionEntry | 209 | 169 | 169 | 0 | 0 |
| UnionCarrierNames | 102 | 84 | 84 | 0 | 0 |
| HeldUnions | 257 | 177 | 185 | 0 | 8 |
| DependentCarrierNames | 183 | 148 | 139 | 10 | 1 |
| StaticHolders | 310 | 46 | 46 | 0 | 0 |
| ClosingStatics | 19 | 10 | 10 | 0 | 0 |
| MonomorphSet | 179 | 160 | 106 | 54 | 0 |
| PackWidthGrowth | 35 | 25 | 25 | 0 | 0 |
| StampInstantiations | 178 | 171 | 171 | 0 | 0 |
| ConstraintClosureMap | 82 | 64 | 64 | 0 | 0 |
| RespelledAnswers | 101 | 7 | 23 | 0 | 16 |
| StorageStamping | 231 | 191 | 165 | 26 | 0 |
| StampRepresentation | 121 | 73 | 70 | 3 | 0 |
| DelegateCeiling | 216 | 129 | 129 | 0 | 0 |
| StorageLimits | 154 | 140 | 140 | 0 | 0 |
| UnknownUnions | 104 | 53 | 53 | 0 | 0 |
| RespelledGroups | 223 | 154 | 153 | 1 | 0 |
| OverloadPinning | 168 | 125 | 125 | 0 | 0 |
| QualifiedCall | 453 | 232 | 259 | 2 | 29 |
| StampVisibility | 123 | 104 | 104 | 0 | 0 |
| Monomorph | 128 | 99 | 67 | 32 | 0 |
| StructStamp | 279 | 139 | 134 | 5 | 0 |
| UnknownClosings | 193 | 28 | 28 | 0 | 0 |
| ClosingFills | 50 | 50 | 50 | 0 | 0 |
| StructFlattener | 189 | 137 | 137 | 0 | 0 |
| FlattenedStruct | 18 | 18 | 18 | 0 | 0 |
| DefaultMemberDuplication | 493 | 211 | 211 | 0 | 0 |
| KeptDefaults | 47 | 3 | 3 | 0 | 0 |
| HiddenBaseCall | 100 | 91 | 91 | 0 | 0 |
| AbsorbedOverloads | 44 | 37 | 37 | 0 | 0 |
| StructAncestorFactory | 78 | 74 | 74 | 0 | 0 |
| BaseMembers | 187 | 114 | 79 | 35 | 0 |
| AbsorbedAbstracts | 60 | 50 | 50 | 0 | 0 |

## Smaller programs

| Scope | HelloMist off | HelloMist on | GenericTypes off | GenericTypes on |
| --- | ---: | ---: | ---: | ---: |
| Source/Mist/Backends | 23013 | 23017 | 22573 | 22173 |
| Lowering | 9190 | 9201 | 9105 | 8992 |
| Emitter | 10467 | 10460 | 10112 | 9830 |
| d_gen_slots | 1675 | 1678 | 1656 | 1659 |
| d_gen_witness | 837 | 837 | 835 | 835 |
| d_gen_copies | 1733 | 1741 | 1711 | 1719 |
| d_gen_other | 994 | 994 | 945 | 945 |
| d_struct | 361 | 361 | 355 | 355 |
| The five groups | 5600 | 5611 | 5502 | 5513 |
