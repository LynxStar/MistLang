# Implementation Plan

Carbonek project MIST is the record of this work; this list is the spec's own breakdown, not a queue. Nothing here
starts before the owner has answered the open questions in `requirements.md`: Question 1 shapes task 8, Question 2 decides
whether task 6 exists, and Question 3 shapes task 8.

Each numbered task lands on `main` alone, with its tests, and leaves every program working. Tasks 1 to 7 need only .NET
flags enums, so the array form can be used and judged before Mist can declare one. Each task also makes the edits to other
documents that `design.md` lists for it. Every new test declares its tier.

- [ ] 1. The model says which enums are flags enums
  - [ ] 1.1 Add `IsFlags` to `EnumType` and `IEnumType`; `EnumProjector` sets it from .NET metadata.
  - [ ] 1.2 The cast in `BodyEmitter` reads `IsFlags`; delete its search for `System.FlagsAttribute`.
  - [ ] 1.3 Add `FlagSet` with the questions in the design's table.
  - [ ] 1.4 Tier 1: `FlagSet`, including a member on the top flag of `ulong`, a negative member, an alias and a mask. Tier 2: a projected flags enum and a projected ordinary one. The existing `CastEmissionTests` stay green.
  - Changes no program.
  - _Requirements: 1.4, 1.5, 12.4_

- [ ] 2. A .NET enum converts to its number
  - [ ] 2.1 Emit the C# cast wherever an implicit enum-to-number conversion is applied: initializers, assignments, arguments, returns, operands and entry into a union.
  - [ ] 2.2 Tier 1: one emission row per position.
  - Fixes a defect in the enums spec's Requirement 7.1, for all .NET enums. Independent of every other task.
  - _Requirements: 11.1_

- [ ] 3. A `switch` over a flags enum covers combinations
  - [ ] 3.1 `MatchedValues` and `FiniteCoverage` number a Flags_Enum's combinations, with the extra point for a NET_Flags_Enum.
  - [ ] 3.2 The error shows the missing combination, or `_`.
  - [ ] 3.3 Tier 1: a member list without `_` refused for .NET; the same inside an optional, a union and a tuple; every combination listed accepted for a hand-built Mist_Flags_Enum; a guarded arm not counted; ordinary enums unchanged.
  - [ ] 3.4 Run `AllFeaturesV2` and search `samples/` and `book/snippets/` for a member-only `switch` over a .NET flags enum. Any hit is reported before landing.
  - **The one task that refuses programs that compile today.** Its completion report says so.
  - _Requirements: 10.3 to 10.6_

- [ ] 4. The array form builds a combination
  - [ ] 4.1 `FlagsLiteralExpression`, its place in the body walkers, and the literal decision in `LiteralBinder`.
  - [ ] 4.2 Pass the expected type to the right side of `??`, the other operand of `==` and `!=`, and a cast's operand, when it is a Flags_Enum.
  - [ ] 4.3 Overloads: the second choice, made only when the first finds nothing callable.
  - [ ] 4.4 Emission; the improved errors for an `E[]` value and for a list pattern.
  - [ ] 4.5 Tier 1: the decision table, one row per expected type; emission of zero, one and several elements. Tier 2: each position, nested literals, elements evaluated once in order, `var` and `E[]` still arrays, both overload orders.
  - _Requirements: 4 except attribute arguments, 5, 10.7, 12.1 to 12.3_

- [ ] 5. Reading one flag
  - [ ] 5.1 `FlagReadExpression`, its place in the body walkers, `IndexBinder`, and the refusal of an index that names no flag.
  - [ ] 5.2 Tier 1: the refusal, and emission with constant and non-constant indexes. Tier 2: a combined member, a literal index, a call result as receiver, an optional receiver refused.
  - Needs task 4 for a literal index.
  - _Requirements: 6, 10.1, 10.2_

- [ ] 6. Changing one flag
  - [ ] 6.1 `FlagWriteExpression`, judged through the routines that judge a compound assignment's target.
  - [ ] 6.2 Emission for a variable and for a property.
  - [ ] 6.3 Tier 1: emission of both shapes. Tier 2: accepted and refused targets match `x = [x, m]`; a write to a field counts as one for purity and readonly; what was known about the variable's value is forgotten; `ref x[m]` refused.
  - Needs task 5.
  - _Requirements: 7_

- [ ] 7. Looping over the flags that are on
  - [ ] 7.1 `EnumerableElement` answers for a Flags_Enum; `ForEachStatement` records it; emission filters the source.
  - [ ] 7.2 Tier 1: emission, with an alias, a mask and a flag without a member. Tier 2: element type with `var` and with E written; not accepted where an `IEnumerable<E>` is expected.
  - _Requirements: 8_

- [ ] 8. Declaring a flags enum in Mist
  - [ ] 8.1 Grammar, pretty printer, TextMate grammar and book highlighter gain `flags`.
  - [ ] 8.2 `EnumTypeBuilder` and `EnumMemberBinder`: the backing type, member values, and the errors of Requirement 3.
  - [ ] 8.3 `DeclarationShapeAnalyzer`: a flag with no name; equal values compared after they are computed.
  - [ ] 8.4 Emission as a C# enum: the one question "is this written as a C# enum", asked at every site the design lists; the cast's mask test.
  - [ ] 8.5 Tier 1: member values, each error once, the cast's mask test for signed and unsigned types, each listed site's answer for the three kinds of enum. Tier 2: a declaration through the builder, with members in every order. The round trip at the tier of its neighbours; `flags` still usable as a name.
  - Needs tasks 1 to 7, so that everything a flags enum promises holds on the day one can be declared.
  - _Requirements: 1.1 to 1.3, 1.7, 2, 3, 9, 11.2 to 11.7, 13_

- [ ] 9. Flags in attribute arguments
  - [ ] 9.1 `AttributeBuilder` gives an argument its parameter's type when that is a Flags_Enum; the argument stays a constant.
  - [ ] 9.2 Tier 2: positional and named arguments. Tier 1: emission.
  - Needs task 4.
  - _Requirements: 4.2_

- [ ] 10. `[Flags]` on a Mist enum says what to write
  - [ ] 10.1 The backend reports it at the attribute.
  - [ ] 10.2 Tier 1: on an ordinary enum and on a flags enum; not on another attribute that is only named alike.
  - Needs task 8, because the message names its syntax.
  - _Requirements: 1.6_

- [ ] 11. Sample and book
  - [ ] 11.1 `samples/Flags`, referenced from `samples/AllFeaturesV2/mist.toml`, called from its `Program.mist`, with its lines checked by hand and added to the baseline; provenance in `samples/AGENTS.md`.
  - [ ] 11.2 The Enums chapter's section with compiled snippets, the attributes chapter's row, the diagnostics reference.
  - Tier 6 is the existing `AllFeaturesV2` test; no test is added.
  - _Requirements: 15_

- [ ] 12. Step 2: the bitwise operators
  - A placeholder. It needs its own requirements, starting from Question 4 and the outline in `design.md`.
  - _Requirements: 14 states what it may rely on_
