# Implementation Plan: Explicit Closing Implementations

## Overview

Let a class or struct fill one closing's slot with a member qualified by that closing. The work runs
through the pipeline in order: grammar and printer, program model, slot answering and refusals in
Stage 5, then emission. The sample, the book section and the gates come after. MIST-2353.

## Tasks

- [x] 1. Grammar and printer
  - [x] 1.1 Add `ClosingQualifier` and put `closing:ClosingQualifier?` before the name in
    `MethodDeclaration` and both `PropertyDeclaration` forms.
    - _Requirements: 1.1, 1.2, 1.3, 1.4_
  - [x] 1.2 Print the qualifier in `MistPrettyPrinter`.
    - _Requirements: 1.1, 1.2_

- [x] 2. Program model
  - [x] 2.1 Add `ImplementedClosing` to `Method` and `Property`; resolve the qualifier in
    `QualifiedMembers.Closing`, from `MethodBuilder` and `PropertyBuilder`.
    - _Requirements: 1.3, 2.3_
  - [x] 2.2 Refuse access, `static`, `sealed` and `intrinsic` with `MIST0636` in `QualifiedMembers.Admit`.
    - _Requirements: 4.1 to 4.4, 9.3_
  - [x] 2.3 Leave qualified members out of `TypeMemberLookup` and out of the duplicate-signature check.
    - _Requirements: 5.2, 5.3_

- [x] 3. Slot answering
  - [x] 3.1 `QualifiedAnswers.Method` and `.Property` find the qualified member answering one closing's
    slot along the class chain; `ConformanceAnswers` asks it first.
    - _Requirements: 3.1, 3.2, 5.1, 5.4, 6.1 to 6.3_
  - [x] 3.2 Pass each reached closing to `ConformanceAnswers` from `ConformanceAnalyzer`, `SlotFillers`,
    `PurityInference`, `ContextCalls` and `RefinementContracts`.
    - _Requirements: 3.6_
  - [x] 3.3 `QualifiedAnswers.Claims` keeps a refused member's slot from also being reported unfilled.
    - _Requirements: 9.7_

- [x] 4. Refusals
  - [x] 4.1 `QualifiedMemberAnalyzer` reports `MIST0634`, `MIST0635` and `MIST0637`.
    - _Requirements: 2.1, 2.2, 2.4, 3.4, 3.5, 6.4, 6.5, 6.6, 9.1, 9.2, 9.4_
  - [x] 4.2 `QualifiedAnswers.Call` counts the Answers of a call on the type; the analyzer reports
    `MIST0638` where more than one answers.
    - _Requirements: 7.2, 7.3, 7.5 to 7.8, 9.5_

- [x] 5. Emission
  - [x] 5.1 Emit the body as a public member under the hidden name and a forwarding explicit
    implementation, for methods and properties.
    - _Requirements: 8.1_
  - [x] 5.2 Write a call or property access that one Qualified_Member answers to the hidden name.
    - _Requirements: 7.4, 8.2_
  - [x] 5.3 Do not restate a default whose slot a Qualified_Member fills.
    - _Requirements: 8.3_
  - [x] 5.4 Restate no default of an abstract the type splits (`QualifiedAnswers.Splits`), and count
    `with` mappings and those defaults among the Answers of a call on the type.
    - _Requirements: 7.3, 7.9, 7.10, 8.4_
  - [x] 5.5 In a restated default, answer a call on `this` of a split abstract's slot at the closing the
    default reaches (`QualifiedCall.Restating`).
    - _Requirements: 8.5_

- [x] 6. Tests (Tier 1 and 2)
  - [x] 6.1 Parse and printer round-trip.
  - [x] 6.2 `MIST0636`.
  - [x] 6.3 The slot-filling decision.
  - [x] 6.4 `MIST0634`, `MIST0635`, `MIST0637`, `MIST0638`.
  - [x] 6.5 The backend's decisions for a split abstract (`QualifiedDefaultRestatementTests`).

- [x] 7. Programs e1 to e7 through the built `mist` binary.

- [x] 8. Sample `samples/ExplicitClosingImplementations`, banked in `samples/AllFeaturesV2`.
  - _Requirements: 10.1_

- [x] 9. Book section "Implementing one closing" in the Abstract Types chapter, snippets regenerated for
  that folder only.
  - _Requirements: 10.2_

- [x] 10. Gates: zero warnings, format clean, AllFeaturesV2 baseline, full ledger.
