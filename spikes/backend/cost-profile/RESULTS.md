# Emission cost profile

MIST-4558 measures the standard backend at base commit `2449e4922a9fbfdee71f60c2bef50283097f2d3f`. The workloads were `AllFeaturesV2`, `HelloMist`, `OpenUnions` for open generic union and specialization paths, and `Ownership` for lifetime planning. Every workload includes the Standard library units reached by the compiler.

## Method

- Apple M5 Pro, Mac17,16, with 18 physical and logical cores (6 performance and 12 efficiency). macOS 27.0.1 (26A434). .NET SDK 10.0.113, arm64 Release CLI build.
- Three fresh CLI processes per sample, interleaved in the stated sample order. Each process compiled and ran its sample once. Builds and sample runs used macOS background priority via `taskpolicy -a`. The CLI cleaned each sample’s output before compiling. Timings are medians of the three per-process totals for each probe, in wall-clock milliseconds. JIT, GC and scheduler effects can influence individual probes.
- Emission spans `Transpile`, including source generation, name resolution and writes. The C# compile spans `CSharpCompilationDriver.Compile`, including reference selection, Roslyn parsing and emit, and artifact deployment. Facade origin lookup is timed between them. Stage 5 and execution of the sample are outside these timers.
- Parent probes include their nested work. Top-level pass times stop when the call returns, so they exclude scope cleanup and include argument discovery inside the probe. `files.Write` includes final C# name resolution and output I/O. `Body printing` measures the outermost body-emitter block, method, statement and expression entry points, including lowering inside those calls. Declaration work and generated support files appear under their printing passes.
- Probe accounting remains in instrumented timings. Size inspection and profile output occur after the measured compile. The flag defaults to off. Raw stderr records begin with `MIST_PROFILE` and include per-root counts and source offsets where available.

```sh
taskpolicy -a dotnet build Mist.slnx -c Release
MIST_SPIKE_PROFILE=1 taskpolicy -a dotnet Source/Mist.CLI/bin/Release/net10.0/osx-arm64/mist.dll run samples/AllFeaturesV2 --quiet > stdout.log 2> profile.tsv
cmp stdout.log samples/__baselines__/AllFeaturesV2.out
```

## Timings

### Emission and C# compile

| Sample | Emission (ms) | Facade origins (ms) | C# compile (ms) |
| --- | --- | --- | --- |
| AllFeaturesV2 | 3,140.895 | 0.106 | 1,282.694 |
| HelloMist | 523.028 | 0.072 | 445.497 |
| OpenUnions | 576.672 | 0.073 | 484.075 |
| Ownership | 571.013 | 0.077 | 484.933 |

### Top-level scope and pass timings

Each cell gives milliseconds and the rank within that sample, with the largest elapsed value ranked first. A dash means no call was recorded. Rows follow the AllFeaturesV2 ranking. Timer overhead can affect the ordering of the shortest probes.

| Pass | AllFeaturesV2 | HelloMist | OpenUnions | Ownership |
| --- | --- | --- | --- | --- |
| `Print source declarations and bodies` | 1,193.936 (1) | 225.051 (1) | 264.345 (1) | 253.449 (1) |
| `EmitMonomorphs` | 301.872 (2) | 0.465 (44) | 0.475 (44) | 0.493 (44) |
| `SlotBases.Withholding` | 287.848 (3) | 15.024 (7) | 15.008 (8) | 15.923 (7) |
| `AsyncPromotion.Enter` | 214.707 (4) | 16.937 (6) | 18.612 (6) | 22.482 (5) |
| `EmitUnionCarriers` | 162.202 (5) | 14.327 (8) | 15.604 (7) | 14.075 (9) |
| `files.Write` | 118.680 (6) | 12.260 (10) | 13.529 (10) | 14.256 (8) |
| `RuntimeFiles.Emit` | 90.642 (7) | 1.176 (31) | 1.637 (30) | 2.647 (23) |
| `ClosingWitnesses.Enter` | 82.656 (8) | 18.032 (5) | 19.002 (5) | 19.481 (6) |
| `StorageLimits.Refused` | 74.977 (9) | 0.126 (62) | 0.134 (61) | 0.120 (62) |
| `SlotBases.Enter (model)` | 72.563 (10) | 37.717 (3) | 40.275 (3) | 40.018 (3) |
| `SpecializeUnions` | 59.272 (11) | 46.557 (2) | 49.707 (2) | 48.113 (2) |
| `DiscoverMonomorphs` | 48.640 (12) | 2.896 (22) | 2.790 (22) | 2.821 (21) |
| `SlotRoutes.Enter` | 42.828 (13) | 8.736 (12) | 11.049 (12) | 9.337 (12) |
| `ZeroedFactories.Enter` | 38.662 (14) | 1.119 (32) | 1.130 (33) | 1.110 (32) |
| `ClosingProperties.Enter` | 35.221 (15) | 26.949 (4) | 24.486 (4) | 25.811 (4) |
| `UnknownClosingRelays.Enter` | 32.535 (16) | 4.860 (15) | 6.163 (13) | 5.258 (15) |
| `CloneDemand.Enter` | 29.855 (17) | 5.112 (14) | 5.324 (15) | 6.230 (13) |
| `HeldUnions.Enter` | 28.530 (18) | 4.290 (17) | 4.839 (16) | 4.862 (16) |
| `OverloadNames.Enter` | 28.023 (19) | 11.110 (11) | 11.732 (11) | 12.235 (11) |
| `ConstructionLowering.DiscoverCalls` | 20.351 (20) | 3.667 (19) | 3.707 (19) | 3.885 (19) |
| `StackSuspensions.Refused` | 19.452 (21) | 4.339 (16) | 4.372 (17) | 4.433 (17) |
| `SlotBases.Enter (erased)` | 18.098 (22) | 13.136 (9) | 13.563 (9) | 13.573 (10) |
| `ClosedUnions` | 14.963 (23) | 3.183 (21) | 2.775 (23) | 2.436 (24) |
| `AsyncReceiverSignatures.Enter` | 12.419 (24) | 5.770 (13) | 5.895 (14) | 5.999 (14) |
| `ChainGuards.Enter` | 11.525 (25) | 3.510 (20) | 3.546 (20) | 3.544 (20) |
| `StampRepresentation.Enter` | 11.089 (26) | 1.417 (30) | 1.503 (31) | 1.529 (31) |
| `DelegateCeiling.Enter` | 9.454 (27) | 2.220 (25) | 1.910 (26) | 1.986 (27) |
| `ClassBounds.Enter` | 8.769 (28) | 2.216 (26) | 2.229 (25) | 2.331 (26) |
| `ConstraintClosureMap.Build` | 7.676 (29) | 2.764 (23) | 2.875 (21) | 2.768 (22) |
| `ViewedBodies.Enter` | 7.442 (30) | 0.812 (35) | 0.802 (36) | 0.838 (36) |
| `ReplacedProperties.Enter` | 5.364 (31) | 0.572 (39) | 0.636 (40) | 0.680 (39) |
| `MadeClosings.Enter` | 5.360 (32) | 0.556 (40) | 1.387 (32) | 0.675 (40) |
| `EnumObjects.Enter` | 5.066 (33) | 0.781 (36) | 0.820 (35) | 0.920 (34) |
| `IntrinsicMemberEmitter.EmitFile` | 4.236 (34) | 1.706 (29) | 1.667 (29) | 1.677 (30) |
| `EmitDependentCarriers` | 3.274 (35) | 2.340 (24) | 2.338 (24) | 2.407 (25) |
| `IntrinsicSupply.Enter` | 3.012 (36) | 4.192 (18) | 3.733 (18) | 4.420 (18) |
| `UsingSelection.Of` | 2.379 (37) | 0.699 (37) | 0.757 (37) | 0.754 (37) |
| `PackedCodecEmitter.Prepare` | 1.918 (38) | 0.318 (49) | 0.342 (48) | 0.321 (48) |
| `UnionCarriers.Enter` | 1.804 (39) | 1.785 (27) | 1.803 (27) | 1.743 (28) |
| `UnionCarrierNames.Disambiguating` | 1.688 (40) | 1.773 (28) | 1.741 (28) | 1.721 (29) |
| `NativeSlotNullability.Enter` | 1.579 (41) | 0.668 (38) | 0.685 (39) | 0.691 (38) |
| `PassedClosings.Enter` | 1.351 (42) | 0.974 (33) | 1.068 (34) | 0.996 (33) |
| `StaticDefaults.Enter` | 1.331 (43) | 0.279 (54) | 0.277 (54) | 0.298 (52) |
| `UnknownViewAccess.Enter` | 1.244 (44) | 0.165 (58) | 0.162 (58) | 0.164 (58) |
| `StaticCopyReach.Enter` | 1.231 (45) | 0.547 (41) | 0.565 (42) | 0.571 (41) |
| `OvertakenDefaults.Enter` | 1.192 (46) | 0.322 (48) | 0.568 (41) | 0.341 (47) |
| `RuntimeBinding.Enter` | 1.054 (47) | 0.853 (34) | 0.749 (38) | 0.850 (35) |
| `ReadonlySetters.Enter` | 1.018 (48) | 0.330 (47) | 0.310 (50) | 0.311 (50) |
| `ErasedArguments.Enter` | 1.004 (49) | 0.516 (42) | 0.537 (43) | 0.494 (43) |
| `AsyncMemberUses.Refused` | 0.746 (50) | 0.302 (51) | 0.320 (49) | 0.314 (49) |
| `ProjectFileEmitter.Emit` | 0.616 (51) | 0.469 (43) | 0.467 (45) | 0.504 (42) |
| `EnumAttributes.Enter` | 0.568 (52) | 0.431 (45) | 0.425 (46) | 0.448 (45) |
| `SlotOptionals.Enter` | 0.410 (53) | 0.302 (50) | 0.305 (51) | 0.301 (51) |
| `NativeSlotFills.Enter` | 0.364 (54) | 0.146 (59) | 0.141 (60) | 0.138 (61) |
| `CopyReach.Enter` | 0.363 (55) | 0.301 (52) | 0.302 (52) | 0.294 (53) |
| `Startup.Of` | 0.334 (56) | 0.398 (46) | 0.387 (47) | 0.397 (46) |
| `initializerAccessors.Emit` | 0.278 (57) | 0.247 (55) | 0.248 (55) | 0.244 (55) |
| `SlotAnchors.Enter` | 0.212 (58) | 0.279 (53) | 0.292 (53) | 0.286 (54) |
| `EmitStructInitMarker` | 0.205 (59) | 0.193 (56) | 0.209 (56) | 0.200 (57) |
| `LocaleStartup.EmitFile` | 0.170 (60) | 0.141 (61) | 0.133 (62) | 0.139 (60) |
| `EmissionDiagnostics.Enter` | 0.167 (61) | 0.191 (57) | 0.190 (57) | 0.214 (56) |
| `NamedDefaults.Enter` | 0.156 (62) | 0.142 (60) | 0.161 (59) | 0.148 (59) |
| `OverloadNames.Emit` | 0.154 (63) | 0.108 (64) | 0.109 (63) | 0.112 (64) |
| `InitializerConstructors.Enter` | 0.111 (64) | 0.113 (63) | 0.107 (64) | 0.113 (63) |
| `Find entry point declarations` | 0.102 (65) | 0.076 (69) | 0.077 (70) | 0.077 (70) |
| `InvariantCulture.Reset` | 0.099 (66) | 0.093 (66) | 0.099 (65) | 0.092 (67) |
| `EmitVoidStandIn` | 0.095 (67) | 0.090 (67) | 0.088 (67) | 0.093 (66) |
| `CarriedOperatorUses.Enter` | 0.085 (68) | 0.072 (72) | 0.073 (71) | 0.080 (69) |
| `ReportForeignConformances` | 0.083 (69) | 0.075 (70) | 0.071 (72) | 0.068 (72) |
| `File.WriteAllText` | 0.083 (70) | 0.087 (68) | 0.083 (68) | 0.088 (68) |
| `ConstructionLowering.Enter` | 0.075 (71) | 0.073 (71) | 0.080 (69) | 0.074 (71) |
| `UnknownClosings.Reset` | 0.069 (72) | 0.096 (65) | 0.099 (66) | 0.096 (65) |
| `SlotPredicates.Enter` | 0.059 (73) | 0.062 (73) | 0.053 (73) | 0.061 (73) |
| `BodyEmitter.ResetTemporaries` | 0.051 (74) | 0.046 (74) | 0.050 (74) | 0.047 (74) |
| `StorageStamping.Enter` | 0.044 (75) | 0.043 (75) | 0.043 (76) | 0.044 (75) |
| `InitializerAccessors` | 0.030 (76) | 0.029 (76) | 0.029 (77) | 0.029 (76) |
| `TypeNames.Defer` | 0.027 (77) | 0.023 (78) | 0.023 (79) | 0.023 (79) |
| `LifetimeLowering.Reset` | 0.027 (78) | 0.022 (79) | 0.022 (80) | 0.024 (78) |
| `ArrayEnumeration.Reset` | 0.027 (79) | 0.027 (77) | 0.048 (75) | 0.027 (77) |
| `ClrOutEnums.Reset` | 0.024 (80) | 0.021 (80) | 0.028 (78) | 0.022 (80) |
| `ConstructorConstraintInterfaces.Reset` | 0.022 (81) | 0.020 (82) | 0.021 (82) | 0.020 (82) |
| `NullableLocations.Reset` | 0.022 (82) | 0.021 (81) | 0.021 (81) | 0.021 (81) |
| `UnknownEntries.Used reset` | 0.015 (83) | 0.015 (83) | 0.015 (83) | 0.015 (83) |
| `BorrowMarker.Used reset` | 0.015 (84) | 0.014 (84) | 0.015 (84) | 0.014 (84) |
| `FlowGraphs.Enter` | 0.013 (85) | 0.011 (90) | 0.011 (93) | 0.011 (90) |
| `FlowGraphs.Shared.PublishConstructors` | 0.013 (86) | 0.013 (85) | 0.013 (87) | 0.013 (86) |
| `BorrowedCarrier.UsesOptional reset` | 0.013 (87) | 0.013 (87) | 0.013 (88) | 0.013 (87) |
| `GenericReadonlyLoan.Used reset` | 0.012 (88) | 0.012 (88) | 0.012 (89) | 0.013 (88) |
| `UnknownReturns.Used reset` | 0.012 (89) | 0.012 (89) | 0.012 (90) | 0.012 (89) |
| `StoredLists.Reset` | 0.012 (91) | 0.011 (91) | 0.013 (85) | 0.011 (91) |
| `AsyncLoanRuntime.Used reset` | 0.012 (90) | 0.013 (86) | 0.013 (86) | 0.013 (85) |
| `PackedEmitter.Reset` | 0.012 (92) | 0.011 (93) | 0.011 (95) | 0.011 (92) |
| `InitializerWrites.Reset` | 0.011 (93) | 0.011 (92) | 0.011 (94) | 0.011 (93) |
| `HeldFactories.Reset` | 0.011 (94) | 0.011 (94) | 0.010 (97) | 0.011 (94) |
| `CapturedReceivers.Reset` | 0.010 (95) | 0.010 (95) | 0.011 (96) | 0.010 (95) |
| `ContextLowering.Reset` | 0.010 (96) | 0.008 (97) | 0.008 (98) | 0.009 (96) |
| `ClosingWitnesses.Reset` | 0.009 (97) | 0.009 (96) | 0.011 (92) | 0.009 (97) |
| `ArrayLowering.Reset` | 0.008 (98) | 0.007 (98) | 0.007 (99) | 0.008 (98) |
| `TaskCombinators.Reset` | 0.007 (99) | 0.006 (99) | 0.007 (100) | 0.007 (99) |
| `IndexerLocations.Reset` | 0.006 (100) | 0.006 (100) | 0.006 (102) | 0.006 (100) |
| `ClrExceptionKeys.Reset` | 0.006 (101) | 0.006 (101) | 0.006 (101) | 0.006 (101) |
| `ExchangeLowering.Reset` | 0.005 (102) | 0.005 (102) | 0.006 (103) | 0.005 (102) |
| `StaticHolders.Reset` | 0.005 (104) | 0.005 (104) | 0.011 (91) | 0.005 (104) |
| `FlagChanges.Reset` | 0.005 (103) | 0.005 (103) | 0.005 (104) | 0.005 (103) |
| `TypeNameEmitter.Oblivious` | 0.000 (105) | 0.001 (105) | 0.001 (105) | 0.001 (105) |

### Nested passes and measured operations

Nested ranks are within this table. Measurements overlap, including the union loop and its trial rows, so their sum would count time multiple times.

| Pass | AllFeaturesV2 | HelloMist | OpenUnions | Ownership |
| --- | --- | --- | --- | --- |
| `Body printing` | 1,171.963 (1) | 155.923 (1) | 194.026 (1) | 186.535 (1) |
| `LocalLifetimes.Plan` | 298.140 (2) | 14.961 (11) | 17.383 (11) | 21.267 (11) |
| `SlotBases.Withheld` | 287.649 (3) | 14.619 (12) | 14.600 (12) | 15.515 (12) |
| `UnionSpecialization.Enter` | 223.594 (4) | 45.417 (3) | 48.468 (3) | 46.984 (3) |
| `UnionSpecialization.Converted` | 222.973 (5) | 44.821 (4) | 47.884 (4) | 46.397 (4) |
| `UnionSpecialization.Settled` | 222.070 (6) | 44.628 (5) | 47.690 (5) | 46.207 (5) |
| `UnionSpecialization.Plan` | 152.366 (7) | 29.822 (8) | 31.259 (8) | 30.919 (8) |
| `UnionSpecialization.Attempt` | 150.440 (8) | 29.377 (9) | 30.823 (9) | 30.472 (9) |
| `UnionSpecialization.Discover` | 148.287 (9) | 27.217 (10) | 28.644 (10) | 28.274 (10) |
| `SlotBases.Enter model` | 72.425 (10) | 37.571 (6) | 40.134 (6) | 39.870 (6) |
| `SlotBases.Discover` | 70.880 (11) | 36.315 (7) | 38.883 (7) | 38.596 (7) |
| `SpecializeSlotOptionals` | 56.812 (12) | 45.775 (2) | 48.834 (2) | 47.341 (2) |
| `SlotBases.Enter state` | 53.843 (13) | 12.850 (13) | 13.295 (13) | 13.280 (13) |
| `SlotRoutes.Discover` | 33.855 (14) | 6.016 (14) | 8.118 (14) | 6.433 (14) |
| `DefaultMemberDuplication.For` | 17.829 (15) | 3.573 (15) | 3.821 (15) | 3.895 (15) |
| `SlotRoutes.Discover closure solver` | 10.702 (16) | 2.175 (16) | 2.188 (16) | 2.303 (16) |
| `StructFlattener.Flatten` | 1.809 (17) | 0.461 (17) | 0.449 (17) | 0.479 (17) |
| `SlotBases.Erased` | 0.860 (18) | 0.080 (20) | 0.067 (20) | 0.082 (20) |
| `SlotOptionals.Lift` | 0.248 (19) | 0.168 (19) | 0.173 (18) | 0.167 (19) |
| `SlotBases.Withholding state` | 0.176 (20) | 0.173 (18) | 0.172 (19) | 0.175 (18) |
| `SlotRoutes.Widen` | 0.041 (21) | 0.012 (21) | 0.017 (21) | 0.016 (21) |
| `ClosingProperties.Enter after widening` | — | — | — | — |
| `FlowGraphBuilder.Build` | — | — | — | — |
| `Union trial: converted optional results` | — | — | — | — |
| `Union trial: converted result types` | — | — | — | — |
| `Union trial: converted view extension` | — | — | — | — |
| `Union trial: converted view types` | — | — | — | — |

## Recomputations

Cells show **calls / distinct inputs**. Counts and output sizes agreed across all three runs. For whole-program algorithms, each input fingerprint includes the identity of the model’s type interner, its construction, union and lifted-value counts, and the explicit request sets where present. This distinguishes observed request shapes and collection growth. The fingerprint approximates whole-program input identity because the passes also read mutable ambient state. The low-level slot-base state uses member, local and pattern identity sets plus mapping keys.

Body roots, struct definitions and `TypeNameEmitter.Emit` input types use reference identity. Type-name counts include recursion through the canonical overload and count calls before substitution. Default-member requests use the receiver definition and the ordered method identities supplied to `For`. The union rows count nested entries. One `Attempt` invokes one `Discover`, and several attempts can belong to a single `Plan`. Trial rows count the relevant subcalls. The `SlotRoutes.Widen grew` row gives successful extensions of the route set and distinct installed route objects.

| Probe | AllFeaturesV2 | HelloMist | OpenUnions | Ownership |
| --- | --- | --- | --- | --- |
| `UnionSpecialization.Enter` | 3 / 2 | 1 / 1 | 1 / 1 | 1 / 1 |
| `UnionSpecialization.Converted` | 3 / 2 | 1 / 1 | 1 / 1 | 1 / 1 |
| `UnionSpecialization.Settled` | 3 / 2 | 1 / 1 | 1 / 1 | 1 / 1 |
| `UnionSpecialization.Plan` | 3 / 2 | 1 / 1 | 1 / 1 | 1 / 1 |
| `UnionSpecialization.Attempt` | 3 / 2 | 1 / 1 | 1 / 1 | 1 / 1 |
| `UnionSpecialization.Discover` | 3 / 2 | 1 / 1 | 1 / 1 | 1 / 1 |
| `Union trial: converted result types` | 0 / 0 | 0 / 0 | 0 / 0 | 0 / 0 |
| `Union trial: converted optional results` | 0 / 0 | 0 / 0 | 0 / 0 | 0 / 0 |
| `Union trial: converted view types` | 0 / 0 | 0 / 0 | 0 / 0 | 0 / 0 |
| `Union trial: converted view extension` | 0 / 0 | 0 / 0 | 0 / 0 | 0 / 0 |
| `SlotBases.Enter model` | 1 / 1 | 1 / 1 | 1 / 1 | 1 / 1 |
| `SlotBases.Enter state` | 5 / 3 | 3 / 1 | 3 / 1 | 3 / 1 |
| `SlotBases.Discover` | 1 / 1 | 1 / 1 | 1 / 1 | 1 / 1 |
| `SlotBases.Withheld` | 1 / 1 | 1 / 1 | 1 / 1 | 1 / 1 |
| `SlotBases.Withholding state` | 3 / 1 | 1 / 1 | 1 / 1 | 1 / 1 |
| `SlotBases.Erased` | 5 / 2 | 3 / 1 | 3 / 1 | 3 / 1 |
| `SlotRoutes.Discover` | 1 / 1 | 1 / 1 | 1 / 1 | 1 / 1 |
| `SlotRoutes.Widen` | 1 / 1 | 1 / 1 | 1 / 1 | 1 / 1 |
| `SlotRoutes.Widen grew` | 0 / 0 | 0 / 0 | 0 / 0 | 0 / 0 |
| `LocalLifetimes.Plan` | 9,579 / 3,172 | 793 / 333 | 951 / 373 | 1,012 / 406 |
| `FlowGraphBuilder.Build` | 0 / 0 | 0 / 0 | 0 / 0 | 0 / 0 |
| `DefaultMemberDuplication.For` | 1,388 / 1,006 | 28 / 11 | 64 / 24 | 61 / 43 |
| `StructFlattener.Flatten` | 448 / 151 | 3 / 3 | 2 / 2 | 4 / 3 |
| `TypeNameEmitter.Emit` | 192,756 / 18,553 | 10,820 / 3,636 | 12,770 / 3,876 | 12,909 / 3,701 |

### Calls per body root

The histogram includes every root seen by the operation. The raw profile lists the count per root and labels each root by its source file and character offset when available. Root IDs are local to a compile. Emission can reuse flow graphs that Stage 5 built. The lifetime count covers `LocalLifetimes.Plan`. Constructor-chain calls directly to `Solved` fall outside this measurement.

| Sample | Operation | Calls | Roots | Min / median / max | Calls × roots |
| --- | --- | --- | --- | --- | --- |
| AllFeaturesV2 | `LocalLifetimes.Plan` | 9,579 | 3,172 | 1 / 3 / 52 | 1 × 61, 2 × 445, 3 × 2,463, 4 × 107, 5 × 25, 6 × 21, 7 × 16, 8 × 30, 52 × 4 |
| AllFeaturesV2 | `FlowGraphBuilder.Build` | 0 | 0 | — | — |
| HelloMist | `LocalLifetimes.Plan` | 793 | 333 | 2 / 2 / 20 | 2 × 278, 3 × 47, 4 × 4, 20 × 4 |
| HelloMist | `FlowGraphBuilder.Build` | 0 | 0 | — | — |
| OpenUnions | `LocalLifetimes.Plan` | 951 | 373 | 2 / 2 / 20 | 2 × 278, 3 × 55, 4 × 31, 5 × 4, 6 × 1, 20 × 4 |
| OpenUnions | `FlowGraphBuilder.Build` | 0 | 0 | — | — |
| Ownership | `LocalLifetimes.Plan` | 1,012 | 406 | 2 / 2 / 20 | 2 × 278, 3 × 120, 4 × 4, 20 × 4 |
| Ownership | `FlowGraphBuilder.Build` | 0 | 0 | — | — |

## Emitted output

The C# columns cover files written by the emitter, including generated support and Standard’s emitted units. The project file is shown separately. Bytes are on-disk sizes and lines include blank lines.

| Sample | C# files | C# lines | C# bytes | Project files | Project lines | Project bytes |
| --- | --- | --- | --- | --- | --- | --- |
| AllFeaturesV2 | 248 | 78,591 | 2,805,861 | 1 | 20 | 700 |
| HelloMist | 16 | 2,223 | 74,834 | 1 | 13 | 419 |
| OpenUnions | 15 | 3,331 | 111,594 | 1 | 13 | 420 |
| Ownership | 17 | 3,551 | 112,238 | 1 | 13 | 419 |

### Generic declarations

Counts are distinct source declarations observed at the type, method, operator and extension printing sites. A shared declaration retains its generic spelling. A copied declaration is tallied by its closed model type name or generated method name, including copies that keep residual C# type parameters. Variadic declarations emitted per pack width and declarations whose generic parameters all erase have separate counts. The tally deduplicates closings within each source declaration. A method repeated inside different enclosing receiver copies counts once for its own form. Helper carriers and forwarding stubs are outside this tally. The closing statistics exclude variadic widths.

| Sample | Shared | Copied | Per pack width | Erased | Closing copies | Closings per copied declaration (min / median / max) |
| --- | --- | --- | --- | --- | --- | --- |
| AllFeaturesV2 | 289 | 59 | 29 | 103 | 159 | 1 / 2 / 49 |
| HelloMist | 3 | 1 | 0 | 0 | 18 | 18 / 18 / 18 |
| OpenUnions | 4 | 16 | 0 | 0 | 47 | 1 / 2 / 18 |
| Ownership | 3 | 1 | 0 | 0 | 18 | 18 / 18 / 18 |

#### AllFeaturesV2 · largest 20 copied declarations

| Declaration | Kind | Closings |
| --- | --- | --- |
| `Standard.ResultʹOwnedʹUnrestricted<,>` | type | 49 |
| `SourceList.ListʹOwnedʹUnrestricted<>` | type | 6 |
| `` ProofArithmetic.Program.Division`1 `` | method | 5 |
| `QualifiedArrayStorage.UserListʹOwnedʹUnrestricted<>` | type | 5 |
| `` TExtensions_Result_0.<local>.AsSuccess`0 `` | extension method | 4 |
| `` OpenUnions.Api.Pick`2 `` | method | 4 |
| `` QualifiedArrayStorage.Program.Size`1 `` | method | 4 |
| `QualifiedArrayStorage.UserList<>` | type | 4 |
| `OpenUnions.Pair<,>` | type | 3 |
| `PackedTypes.Tagged<>` | type | 3 |
| `Standard.ResultSuccessʹOwnedʹUnrestricted<>` | type | 3 |
| `VariadicSpecialization.Pick<>` | type | 3 |
| `` ClrCatch.GenericForwarding.Forward`2 `` | method | 2 |
| `` OpenUnions.Api.Forward`1 `` | method | 2 |
| `` OpenUnions.Api.UseSlot`1 `` | method | 2 |
| `` OptionalTypeParameters.Api.Bare`1 `` | method | 2 |
| `` OptionalTypeParameters.Api.Echo`1 `` | method | 2 |
| `` ResultFoundation.Composition.Describe`1 `` | method | 2 |
| `` StandardList.Program.Open`1 `` | method | 2 |
| `` VariadicSpecialization.Program.Maybe`1 `` | method | 2 |

#### HelloMist · largest 1 copied declaration

| Declaration | Kind | Closings |
| --- | --- | --- |
| `Standard.ResultʹOwnedʹUnrestricted<,>` | type | 18 |

#### OpenUnions · largest 16 copied declarations

| Declaration | Kind | Closings |
| --- | --- | --- |
| `Standard.ResultʹOwnedʹUnrestricted<,>` | type | 18 |
| `` OpenUnions.Api.Pick`2 `` | method | 4 |
| `OpenUnions.Pair<,>` | type | 3 |
| `` OpenUnions.Api.Forward`1 `` | method | 2 |
| `` OpenUnions.Api.UseSlot`1 `` | method | 2 |
| `OpenUnions.Box<>` | type | 2 |
| `OpenUnions.Held<>` | type | 2 |
| `OpenUnions.Helded<>` | type | 2 |
| `OpenUnions.ITaker<>` | type | 2 |
| `OpenUnions.Keep<>` | type | 2 |
| `OpenUnions.Lifted<>` | type | 2 |
| `OpenUnions.Slot<>` | type | 2 |
| `` OpenUnions.Api.Through`1 `` | method | 1 |
| `OpenUnions.Caller<>` | type | 1 |
| `OpenUnions.Derived<>` | type | 1 |
| `OpenUnions.Kept<>` | type | 1 |

#### Ownership · largest 1 copied declaration

| Declaration | Kind | Closings |
| --- | --- | --- |
| `Standard.ResultʹOwnedʹUnrestricted<,>` | type | 18 |

## Observations

- Source declaration and body printing ranked first for every sample. On AllFeaturesV2 it took 1,193.936 ms of 3,140.895 ms of emission (38%). Variadic declaration printing took another 301.872 ms. Roslyn and artifact work took 1,282.694 ms.
- AllFeaturesV2 entered union specialization three times across two observed input fingerprints. Two discoveries came from slot-base withholding, ahead of the main specialization pass. Union specialization entry took 223.594 ms in total, while the main specialization pass showed 59.272 ms. Each smaller sample discovered once. All four workloads recorded zero converted-view or converted-result trials and zero successful route widenings.
- Lifetime planning took 298.140 ms on AllFeaturesV2 across 9,579 calls and 3,172 roots. Four roots in Standard’s `Result.mist` were planned 52 times each, versus 20 each in the smaller workloads. There were zero flow graph builds during emission in all four workloads.
- AllFeaturesV2 called `TypeNameEmitter.Emit` 192,756 times across 18,553 input objects. It flattened 151 struct definitions across 448 calls in 1.809 ms, and default duplication took 17.829 ms for 1,388 calls across 1,006 observed inputs.
- Standard’s `ResultʹOwnedʹUnrestricted<,>` had 49 copies in AllFeaturesV2, 31% of the 159 recorded closing copies. It had 18 copies even in HelloMist, where it was the only copied declaration. OpenUnions emitted 47 closing copies across 16 declarations, including Standard’s Result.

## Verification

- The base revision and the instrumented CLI with profiling disabled both matched the checked-in AllFeaturesV2 stdout baseline. The three profiled AllFeaturesV2 runs also matched it, byte for byte (3,863 lines). All five runs produced identical emitted C# sources and project file by SHA-256.
- All 12 profiled sample runs exited successfully. Each sample’s stdout and generated source hashes agreed across its three runs. The opt-out run emitted no profile records.
- `taskpolicy -a dotnet build Mist.slnx -c Release` completed with zero warnings and zero errors. The spike required no full test run or new tests.
- `taskpolicy -a dotnet format whitespace Mist.slnx --verify-no-changes` passed. The full `dotnet format Mist.slnx --verify-no-changes` exited 2 at both the base revision and the spike. Comparing diagnostics by file, severity, code and message produced the same 1,038 records with zero additions or removals.
