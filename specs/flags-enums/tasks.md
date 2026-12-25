# Implementation Plan

> **Replaced by [packed-types](../packed-types/requirements.md), Requirements 9 to 12.**
> The bracket syntax described below is historical and is refused. Build values with `|`,
> test members with `is`, change flags with `|=`, `&=` and `^=`, and write `default` for zero.


Carbonek project MIST is the record of this work; this list is the spec's own breakdown, not a queue.

Each numbered task lands on `main` alone, with its tests, and leaves every program that compiles today compiling and
printing the same. Task 9 alone adds a finding to such programs; it is last and nothing depends on it, so it can be held
back. Every new test declares its tier. Each task also makes the edits to other documents that `design.md` lists for it.

| Task | Needs |
|---|---|
| 1. The model says which enums are flags enums | -- |
| 2. A .NET enum converts to its number | -- |
| 3. The array form builds a combination | 1 |
| 4. Reading one flag | 1, 3 |
| 5. Changing one flag | 4 |
| 6. Looping over the flags that are on | 1 |
| 7. Flags in attribute arguments | 3 |
| 8. Sample and book | 2, 3, 4, 5, 6, 7 |
| 9. A `switch` needs an arm for everything else | 1 |

Tasks 1 and 2 can run at the same time. After task 1, so can 3 and 6. After task 3, so can 4 and 7. Tasks 3, 4 and 5 all add
rows to `BodyWalker.cs` and to the ownership table, and code to the new `BodyEmitter.Flags.cs`.

The files listed are those expected to change, from reading the code at `b0fb333dc`. `main` has moved since, in
`LiteralBinder.cs`, `ExpressionBinder.cs` and `BodyEmitter.cs` among others. Paths without a folder are under
`Source/Mist/`: `Binding/` stands for `ProgramModel/Construction/Binding/`, and `Emitter/` for
`Backends/CSharpTranspiler/Emitter/`. Tests are under `Test/Mist.Tests/`.

- [ ] 1. The model says which enums are flags enums
  - [ ] 1.1 Add `IsFlags` to `EnumType` and `IEnumType`; `EnumProjector` sets it from .NET metadata.
  - [ ] 1.2 The cast in `BodyEmitter` reads `IsFlags`; delete its search for `System.FlagsAttribute`.
  - [ ] 1.3 Add `FlagSet` with the design's two questions.
  - [ ] 1.4 Tier 1: `FlagSet`. Tier 2: a projected flags enum and a projected ordinary one. `CastEmissionTests` stays green, its hand-built enum setting the fact instead of the attribute.
  - Files: `ProgramModel/Model/Types/EnumType.cs`, `ProgramModel/Contracts/Types/IEnumType.cs`, `ProgramModel/FlagSet.cs` (new), `Backends/CSharpTranspiler/AmbientProvider/EnumProjector.cs`, `Emitter/BodyEmitter.cs`; `Backend/ClrEnumConstantProjectionTests.cs`, `Backend/CastEmissionTests.cs`, `Test/Mist.Tests.InteropFixtures/EnumConstantFixtures.cs`.
  - Changes no program.
  - _Requirements: 1.1 to 1.3, 9.2, 9.3_

- [ ] 2. A .NET enum converts to its number
  - [ ] 2.1 Emit the C# cast wherever Mist accepts a .NET enum for its number: initializer, assignment, argument, return, array element, `switch` arm, optional. Emit it for the operand of a comparison with a number.
  - [ ] 2.2 Leave arithmetic alone, and leave the choice of overload alone.
  - [ ] 2.3 Tier 2: one emission row per position; `DayOfWeek.Monday + 1` emitted as today; a Mist enum emitted as today.
  - Files: `Emitter/BodyEmitter.Conversions.cs`, `Emitter/BodyEmitter.cs`; `Backend/ImplicitConversionEmissionTests.cs`.
  - Every program it affects is refused by the C# compiler today, except a comparison with the literal `0`, whose result stays the same. It covers all .NET enums, not only flags enums.
  - _Requirements: 9.1, 9.4_

- [ ] 3. The array form builds a combination
  - [ ] 3.1 `FlagsLiteralExpression`, and the literal table in `LiteralBinder`.
  - [ ] 3.2 Pass the expected type to the right side of `??`, the other operand of `==` and `!=`, and a cast's operand, when it is a Flags_Enum.
  - [ ] 3.3 Overloads: the first choice with no literal read as a Combination, `[]` included; the second only when the first finds nothing callable.
  - [ ] 3.4 Emission; the added sentence for an `E[]` value and for a list pattern. The list pattern's names only `==` until task 4.
  - [ ] 3.5 Tier 1: the literal table. Tier 2: each position; nested literals; elements evaluated once in order, with an `await` in one; `var`, `E[]`, `unknown` and generic targets still arrays; `Show([])` with `Show(FileAccess)` and `Show(string[])` still reaching the array; emission of zero, one and several elements.
  - Files: `ProgramModel/Model/Expressions/FlagsLiteralExpression.cs` (new), `Binding/Expressions/LiteralBinder.cs`, `Binding/Expressions/FlagsBinder.cs` (new, because `ExpressionBinder.cs` is near the size limit), `Binding/Expressions/ArgumentBinder.cs`, `Binding/Expressions/OperatorBinder.Comparisons.cs`, `Binding/Expressions/OperatorBinder.Cast.cs`, `Binding/Expressions/PatternBinder.cs`, `Binding/OverloadResolution.cs`, `Binding/FailureDependency.cs`, `Binding/PriorFailure.cs`, `ProgramAnalysis/BodyWalker.cs`, the `UsesTable` part in `ProgramAnalysis/Ownership/` that fits, `ProgramAnalysis/ValueTargets.cs`, `ProgramAnalysis/Rules/AssignabilityAnalyzer.cs`, `ProgramAnalysis/Rules/RefinementFindings.cs`, `Emitter/BodyEmitter.cs`, `Emitter/BodyEmitter.Flags.cs` (new), `Emitter/UnitHoisting.Operands.cs`, the diagnostic descriptors; new test classes in `Semantics/` and `Backend/`.
  - _Requirements: 1.4, 2, 3, 7, 8.3, 10.1, 13.2_

- [ ] 4. Reading one flag
  - [ ] 4.1 `FlagReadExpression`, `IndexBinder`, and the refusal of an index that names no flag.
  - [ ] 4.2 `x[m] = value` stays refused with a Mist error until task 5. `ref x[m]`, `out x[m]` and `x[m] += ...` are refused for good.
  - [ ] 4.3 The list pattern's error also names `x[m]`.
  - [ ] 4.4 Tier 1: the refusal. Tier 2: a combined member, a literal index, a call result as receiver, an optional receiver refused, a write refused; emission with constant and other indexes.
  - Files: `ProgramModel/Model/Expressions/FlagReadExpression.cs` (new), `Binding/Expressions/IndexBinder.cs`, `Binding/Expressions/FlagsBinder.cs`, `Binding/FailureDependency.cs`, `Binding/PriorFailure.cs`, `ProgramAnalysis/BodyWalker.cs`, the `UsesTable` part in `ProgramAnalysis/Ownership/` that fits, a new rule in `ProgramAnalysis/Rules/` and `ProgramAnalysis/ProgramAnalysisRunner.cs`, `Emitter/BodyEmitter.cs`, `Emitter/BodyEmitter.Flags.cs`, `Emitter/UnitHoisting.Operands.cs`, the diagnostic descriptors, `book/src/reference/diagnostics.md`; `Semantics/IndexabilityBindingTests.cs`.
  - Needs task 3 because the index may be a literal and the error for an index with no flag tells the reader to write `x == []`.
  - _Requirements: 4, 5.8, 8.1, 8.2_

- [ ] 5. Changing one flag
  - [ ] 5.1 `FlagChangeExpression` and the operator kind `SetFlags`; the write bound as a `CompoundAssignmentExpression` whose target is `x`.
  - [ ] 5.2 Read each place that treats a compound assignment's `Type` as its target's type, and each that switches on the operator kind.
  - [ ] 5.3 Emission for a constant change, for a variable, and for a property or an indexer, in the order of Requirement 5.5.
  - [ ] 5.4 Tier 2: accepted and refused targets match `x = [x, m]`; a write to a field counts as one for purity and readonly; nothing stays known about the variable's value; emission of each shape, with the getter called once and after `value`, and with an `await` in `value`.
  - Files: `ProgramModel/Model/Expressions/FlagChangeExpression.cs` (new), `ProgramModel/Model/Expressions/BinaryExpression.cs` (the operator kinds), `Binding/Expressions/ExpressionBinder.cs`, `Binding/Expressions/FlagsBinder.cs`, `Binding/OperatorAdmissibility.cs`, `ProgramAnalysis/BodyWalker.cs`, the `UsesTable` part in `ProgramAnalysis/Ownership/` that fits, `ProgramAnalysis/Rules/OperatorAnalyzer.cs`, `ProgramAnalysis/Rules/RefinementFindings.cs`, `Emitter/BodyEmitter.CompoundAssignment.cs`, `Emitter/CarriedOperator.cs`, `Emitter/BodyEmitter.Flags.cs`, `Emitter/RuntimeFiles.cs`; `Semantics/CompoundAssignmentBindingTests.cs`, `ProgramAnalysis/CompoundAssignmentAnalysisTests.cs`, `Backend/CompoundAssignmentEmissionTests.cs`.
  - _Requirements: 5, 10.1_

- [ ] 6. Looping over the flags that are on
  - [ ] 6.1 `EnumerableElement.OfLoop`; the loop's readers ask it. `Of` is unchanged.
  - [ ] 6.2 Emission that filters the loop's source.
  - [ ] 6.3 Tier 1: `OfLoop` answers E and `Of` stays silent. Tier 2: the element type with `var` and with E written; a Combination refused where an `IEnumerable<E>` is expected; one member passed to `params E[]` still one element; emission with an alias, a mask and a flag without a member.
  - Files: `Binding/EnumerableElement.cs`, `Binding/StatementBinder.cs`, `ProgramAnalysis/ValueTargets.cs`, `ProgramAnalysis/Rules/RefinementAnalyzer.cs`, `ProgramAnalysis/Rules/RefinementAnalyzer.Sites.cs`, `Emitter/BodyEmitter.ForEach.cs`; `Semantics/EnumerableElementConformanceTests.cs`, `Semantics/ParamsCollectionTests.cs`.
  - _Requirements: 6, 10.2_

- [ ] 7. Flags in attribute arguments
  - [ ] 7.1 `AttributeBuilder` gives an array literal its parameter's type when Requirement 11.1 says so, and refuses an element that is not a member or a nested literal.
  - [ ] 7.2 Tier 2: positional and named arguments; an attribute with an array parameter unchanged; emission as a C# constant.
  - Files: `ProgramModel/Construction/Members/AttributeBuilder.cs`, the diagnostic descriptors, `book/src/reference/diagnostics.md`; `Semantics/AttributeBindingTests.cs`, `Backend/AttributeEmissionTests.cs`.
  - _Requirements: 11_

- [ ] 8. Sample and book
  - [ ] 8.1 `samples/ClrFlags`. It uses only values and calls that answer the same everywhere:
    - `FileAttributes` and `FileAccess` as plain values, with no file opened or read;
    - `EnumerationOptions.AttributesToSkip`, a .NET property that starts as `Hidden, System` and touches no file;
    - `BigInteger.Parse` with `NumberStyles` and `CultureInfo.InvariantCulture`;
    - `(FileAttributes)1073741824` for a flag with no name, which prints its number;
    - a property of the sample's own whose getter and setter print, to show the order of a write;
    - an attribute of the sample's own with two `AttributeTargets`.
  - [ ] 8.2 Reference it from `AllFeaturesV2`, call its `RunDemo()`, check its lines by hand, add them to the baseline, and record the provenance. Every `switch` in it has a `_` arm, so task 9 does not change it.
  - [ ] 8.3 A section in the .NET interop chapter with compiled snippets. It does not say how a `switch` is judged; task 9 does.
  - Files: `samples/ClrFlags/mist.toml` and `Program.mist` (new), `samples/AllFeaturesV2/mist.toml`, `samples/AllFeaturesV2/Program.mist`, `samples/__baselines__/AllFeaturesV2.out`, `samples/AGENTS.md`, `book/src/advanced/dotnet-interop.md`, `book/snippets/advanced/dotnet-interop/`.
  - Tier 6 is the existing `AllFeaturesV2` test; no test is added.
  - _Requirements: 14_

- [ ] 9. A `switch` needs an arm for everything else
  - [ ] 9.1 The extra point in `MatchedValues`; `FiniteCoverage` names it `_`; the finding says that members can be combined.
  - [ ] 9.2 Tier 1: a member list without `_` found incomplete; the same in an optional and a tuple; `_`, `var` and the type itself complete; a guarded arm not counted; an ordinary .NET enum and a Mist enum unchanged.
  - [ ] 9.3 Run `AllFeaturesV2`, and look for the new warning in every sample and book snippet. A search of `samples/`, `book/` and `Test/` for arms over the common .NET flags enums found none at `b0fb333dc`.
  - Files: `ProgramAnalysis/Refinements/MatchedValues.cs`, `ProgramAnalysis/Rules/FiniteCoverage.cs`, `ProgramAnalysis/Rules/ExhaustivenessAnalyzer.cs`, `Common/Diagnostics/Descriptors/ProgramAnalysisDiagnostics.cs`, `book/src/advanced/dotnet-interop.md`, `book/src/type-system/switch-expressions.md`; `ProgramAnalysis/ExhaustivenessDecisionTests.cs`.
  - **The one task that gives a finding to programs that have none today.** Its completion report says so. It adds a warning, not an error; MIST-106 holds that question.
  - _Requirements: 12_
