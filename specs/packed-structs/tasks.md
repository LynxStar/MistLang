# Implementation Plan

Carbonek project MIST is the record of this work; this list is the spec's own breakdown, not a queue. It is a
**proposal** like the rest of the spec.

The first version is built on `capacity/packed-structs` in the steps below, each a commit that builds. Every
step leaves every program that compiles today compiling and printing the same. Every new test declares its
tier.

| Task | Needs |
|---|---|
| 1. The comparison and the spec | -- |
| 2. The grammar and the model | 1 |
| 3. The layout and its refusals | 2 |
| 4. Emission of a group and its fields | 3 |
| 5. `==` and the two conversions | 4 |
| 6. The sample | 5 |
| 7. Faults found in review | 6 |

Paths without a folder are under `Source/Mist/`: `Binding/` stands for `ProgramModel/Construction/Binding/`, and
`Emitter/` for `Backends/CSharpTranspiler/Emitter/`. Tests are under `Test/Mist.Tests/`. New code goes in new
files; an existing file gets the smallest hook that reaches it.

- [x] 1. The comparison and the spec
  - [x] 1.1 Run the explorations' programs again; `comparison.md`.
  - [x] 1.2 `requirements.md`, `design.md` and this plan.
  - _Requirements: all_

- [x] 2. The grammar and the model
  - [x] 2.1 `PackedGroupDeclaration`, `PackedEntry` and `PackedWidth` in the grammar; no token.
  - [x] 2.2 `PackedGroup` and its entries; `ConcreteType.PackedGroups`; `Property.Packed`; the storage field that
        no name reaches; `HasBackingStorage` false for a packed field.
  - [x] 2.3 `PackedGroupBuilder`: the two words checked, the group and its members built.
  - [x] 2.4 The pretty printer prints the form.
  - [x] 2.5 Tier 2: the form parses, prints and parses again; `packed` and `reserved` stay names; a misspelled
        word is reported; the built struct has one hidden field and a property for each packed field.
  - Files: `Grammar/Mist.storm`, `ProgramModel/Model/Members/PackedGroup.cs` (new),
    `ProgramModel/PackedGroups.cs` (new), `ProgramModel/Model/Members/Property.cs`,
    `ProgramModel/Model/Types/ConcreteType.cs`, `ProgramModel/Model/Scopes/TypeMemberLookup.cs`,
    `ProgramModel/Construction/Types/PackedGroupBuilder.cs` (new),
    `ProgramModel/Construction/Types/ConcreteTypeBuilder.cs` and `AbstractTypeBuilder.cs`,
    `Parsing/MistPrettyPrinter.Packed.cs` (new), `Parsing/MistPrettyPrinter.Declarations.cs`,
    `Common/Diagnostics/Descriptors/ProgramModelDiagnostics.Packed.cs` (new).
  - Until step 4 a packed field is emitted as an ordinary property: nothing is packed yet and a default that
    is not 0 is not yet right.
  - _Requirements: 1.1 to 1.4, 1.7, 1.10, 8.1_

- [x] 3. The layout and its refusals
  - [x] 3.1 `PackedSlot` and `PackedLayout`: offsets, needed widths, signed ranges, enums, defaults, which
        numbers are values.
  - [x] 3.2 `PackedGroupAnalyzer`: storage type, struct only, modifiers, no fixed width, width not written,
        width too small, width out of range, does not fit, no default, initializer not a constant.
  - [x] 3.3 `StorageLocations`: a packed field is not a storage location, in its own words.
  - [x] 3.4 Tier 1: every row of the design's testing table for the layout, the slot arithmetic and the
        refusals. Tier 2: each refusal reported once, at its place, with its text.
  - Files: `ProgramAnalysis/Packed/PackedSlot.cs`, `ProgramAnalysis/Packed/PackedLayout.cs`,
    `ProgramAnalysis/Rules/PackedGroupAnalyzer.cs` (all new), `ProgramAnalysis/ProgramAnalysisRunner.cs`,
    `ProgramAnalysis/StorageLocations.cs`,
    `Common/Diagnostics/Descriptors/ProgramAnalysisDiagnostics.Packed.cs` (new),
    `book/src/reference/diagnostics.md` and the tests' `TextFreezeTable.cs` (both generated).
  - _Requirements: 1.5, 1.6, 1.8, 1.9, 2, 3, 4.5, 5.2, 5.3, 7_

- [x] 4. Emission of a group and its fields
  - [x] 4.1 `PackedEmitter`: the accessors of each kind of field, with clear storage as the default.
  - [x] 4.2 The hooks that keep a packed field from being emitted, cloned, tracked or reached as an automatic
        property with storage of its own.
  - [x] 4.3 A readonly struct that inherits a group is refused, as one that declares a group is.
  - [x] 4.4 Tier 1: the emitted text of an accessor for each kind, with and without a default that is not 0,
        over unsigned and signed storage.
  - [x] 4.5 Programs 2 and 5 of the guide, run by hand; `AllFeaturesV2` against its baseline.
  - Files: `Emitter/PackedEmitter.cs` (new), `Emitter/PropertyEmitter.cs`, `Emitter/UnsafeReach.cs`,
    `Emitter/CloneCopyEmitter.cs`, `Lowering/StructAncestorFactory.cs`,
    `Lowering/ConstructionLowering.Properties.cs`, `ProgramAnalysis/Rules/PackedGroupAnalyzer.cs`,
    `ProgramModel/PackedGroups.cs`.
  - _Requirements: 4, 5.1, 5.4, 5.5, 8_

- [x] 5. `==` and the two conversions
  - [x] 5.1 `PackedGroups.OnlyGroup`, and the two decisions that rest on it: which pair of operands compares, and
        which cast is a conversion to or from the number.
  - [x] 5.2 `OperatorAdmissibility` admits `==` and `!=`; the cast's type in `OperatorBinder.Cast`; `CastAnalyzer`
        admits both conversions, and refuses a number the storage type would not take with `MIST0743`.
  - [x] 5.3 Emission of the comparison, of the Number and of the checked way back.
  - [x] 5.4 Tier 1: `OnlyGroup`; the two decisions admitted and refused; the emitted text of the check. Tier 2:
        the new refusal's position and text.
  - [x] 5.5 Programs 1 and 3 of the guide, run by hand; every number of a 16-bit and of a signed 8-bit group
        cast there and back.
  - Files: `ProgramModel/PackedGroups.cs`, `Binding/OperatorAdmissibility.cs`,
    `Binding/Expressions/OperatorBinder.Cast.cs`, `ProgramAnalysis/Rules/CastAnalyzer.cs`,
    `ProgramAnalysis/Packed/PackedLayout.cs`, `Emitter/BodyEmitter.cs`, `Emitter/TypeEmitter.cs`,
    `Emitter/PackedEmitter.cs`, `Descriptors/ProgramAnalysisDiagnostics.Packed.cs`.
  - _Requirements: 6_

- [x] 6. The sample
  - [x] 6.1 `samples/PackedStructs`: programs 1, 2 and 3; every field of one group at its lowest and highest
        value with its neighbours and the group's number printed; defaults in `new T()`, an array, a nested
        field, a class field, generic code and a list.
  - [x] 6.2 Reference it from `AllFeaturesV2`, call its `RunDemo()`, check its lines by hand, add them to the
        baseline, and record the provenance in `samples/AGENTS.md`.
  - [x] 6.3 The measured sizes into `design.md`; the mistakes of program 6 tried by hand, the two tasks
        included.
  - [x] 6.4 The spec brought in line with what building showed: the diagnostics as numbered and worded, a
        `readonly struct` that inherits a group, the number a cast takes, and the limits found by trying.
  - Files: `samples/PackedStructs/mist.toml` and `Program.mist` (new), `samples/AllFeaturesV2/mist.toml`,
    `samples/AllFeaturesV2/Program.mist`, `samples/__baselines__/AllFeaturesV2.out`, `samples/AGENTS.md`.
  - Tier 6 is the existing `AllFeaturesV2` test; no test is added.
  - _Requirements: 9_

- [x] 7. Faults found in review
  - [x] 7.1 The storage is named by its struct's whole name and by a letter no source name holds, so a base
        struct of the same name and a field named like the storage are both accepted.
  - [x] 7.2 A range over `ulong` is read exactly on both sides of the largest `long`; a default above it is
        read too.
  - [x] 7.3 The struct's own `==` is left out of the C# only where the struct declares one over itself.
  - [x] 7.4 The builder's tests hand-build their syntax nodes; Tier 1 tests for 7.1 to 7.3.
  - Files: `ProgramModel/Construction/Types/PackedGroupBuilder.cs`, `ProgramAnalysis/Packed/PackedLayout.cs`,
    `ProgramAnalysis/Packed/PackedUnsigned.cs` (new), `Emitter/PackedEmitter.cs`,
    `Construction/PackedGroupConstructionTests.cs`, `Construction/PackedStorageNameTests.cs` (new),
    `ProgramAnalysis/Packed/PackedLayoutTests.cs`, `Backend/PackedEmitterTests.cs`
  - _Requirements: 2.9, 4.7, 6.1, 6.3_

- [x] 8. A fault found in the second review
  - [x] 8.1 A comparison of two values is written as their two Numbers at the place it stands, from the
        binder's choice. The struct holds no C# `==` of its own, so an `==` it declares over a wider type runs
        wherever Mist selected it. This replaces 7.3.
  - [x] 8.2 The two hidden conversion methods are named as the storage is, so a method the program names
        `__PackedNumber` or `__PackedFrom` is accepted.
  - [x] 8.3 Tier 1 tests of which comparisons are written as Numbers; Tier 2 tests of the text written.
  - Files: `Emitter/PackedEmitter.cs`, `Emitter/BodyEmitter.cs`, `Emitter/TypeEmitter.cs`,
    `Backend/PackedEmitterTests.cs`, `Backend/PackedComparisonEmissionTests.cs` (new)
  - _Requirements: 6.1, 8.2_

## Later, if the owner wants them

Not tasks of this version. Each is described under "Not Covered" in `requirements.md`.

- The short form `packed(byte) struct`.
- "All of these are on": the array form for a struct of `bool` fields, or the bitwise operators.
- The member form for .NET flags enums.
- Positions written on a field.
- A packed struct as a packed field.
- `readonly` packed fields, groups in classes, .NET enums as packed fields.
- Atomic groups.
- A book chapter.
