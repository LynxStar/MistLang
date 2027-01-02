# Requirements Document

## Introduction

The compiler's program model (`Source/Mist/ProgramModel`) is C#. It moves to Mist in slices. C# expresses many of
its helpers with forms Mist does not have: a source `out` parameter, an iterator method, and a record with its
generated equality and copy. This spec governs how each helper is restated before its slice moves, and holds the
mapping table in [design.md](design.md).

The frontend migration itself (MIST-1061), language changes and wider reflection are out of scope.

## Glossary

- **Slice**: the helpers on one path through the model that move together.
- **Mist slice**: the Mist sources in `Source/Mist.ProgramModel`, compiled to `MistProgramModel.dll`.
- **Seed twin**: the C# file with the same contract as a Mist source, which the default build compiles.
- **Entity**: a type, member or assembly of the model, which a helper refers to and does not own.

## Requirements

### Requirement 1: Contracts before code

1. WHEN a slice is chosen, THE design SHALL name its path and list every `out`, iterator and record helper on it.
2. THE list SHALL give each helper's Mist signature, ownership and lifetime, identity or equality, errors, and any
   change in evaluation or allocation.
3. A helper whose identity, equality or laziness a consumer needs and Mist cannot keep SHALL be isolated as a minimal
   failure and filed as its own task. It SHALL NOT be forced into the slice.

### Requirement 2: Restating the C# forms

1. A source `out` result SHALL become an optional, a tuple or a named result. A call to a CLR `TryX(out ...)` method is
   interop and is not restated.
2. An iterator SHALL become a concrete list where its order is kept and its length is bounded, with the cost measured.
3. A record SHALL become a class or struct with explicit constructors. Where C# used `with`, it SHALL have a method
   named for what the copy changes.

### Requirement 3: The same model

1. THE slice SHALL hold the same entity objects the C# model holds, so a consumer navigates from a result to its type
   or member without a lookup keyed by syntax.
2. A failed resolution SHALL keep the diagnostic number, message and source anchor it had.
3. THE emitted C# of a valid program SHALL be unchanged.

### Requirement 4: The bridge

1. Every transitional C# file SHALL be listed in the design with the condition that removes it.
2. THE Mist build SHALL NOT compile a seed twin, and SHALL fail to compile without the Mist slice.
3. THE final production closure SHALL contain no seed twin and no bridge file.
