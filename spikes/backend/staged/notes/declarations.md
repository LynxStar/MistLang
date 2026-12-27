# Declarations in the staged emitter

The comparison starts at `8663bd457` on `spike/staged-declarations`. The two
questions are how far the emitter can read a program and whether the whole
program prints the right result. The [census](../CENSUS.md) answers the first.
The runs below answer the second.

## What crossed the boundary

| Starting refusal | Result | What runs and where it stops |
| --- | --- | --- |
| Class inheritance (40) | Partly | Mist classes keep one closed base with its fields, constructors and nonvirtual methods. Class calls use the declaring receiver. Only interface calls dispatch. All 40 refusals clear. Five `StandardList` declarations reach a supplied list base or its descendant without a layout. |
| Nested type (38) | Brought over | Walk nested declarations and emit distinct top-level C# names. A nested type in a generic owner closes on demand with its enclosing arguments. Nested enums reach the enum refusal. |
| Base constructor without a layout (28 bodies) | Partly | The selected class constructor delegates to the closed base. Same-owner delegation still calls `this`. Of the 28, 22 lower, two hit member assignments, two retain this refusal (`StandardList.Branch` and `Leaf`) and two disappear behind missing list layouts. Cleanup still refuses delegation after other steps or inside a guard. |
| Extension blocks (18) | Partly | Per-program carriers hold methods and standalone getters. Block parameters and method parameters close separately. Instance calls pass the receiver once, static calls omit it, and a bound reference method group saves it at formation. Owned receivers, setters and calls via a type parameter's constraint remain limited. |
| Declared operator (12) | Partly | Unary, binary, compound and conversion calls use the selected operation. All 12 declaration refusals were synthesized `CopiesClone` conversions. Primitive wrappers and matching field copies run. Class copies allocate without replaying a constructor. Ten bodies need non-field storage and six need readonly, owned or dependent storage. |
| Ref struct (3) | Brought over | The representation keeps stack-only storage and prints `ref struct`. Members involving spans or stack allocation still need those expressions. |
| Static or generic slot (3) | Brought over for legal slots | All three are generic instance slots, `IWeakMaker.Make`, `IStructMaker.Fresh` and `KeyReader.Get`. A reached method closing queues matching implementations on earlier and later conformers and emits a closed interface signature and forwarders. By-reference slot parameters remain refused. |
| Abstract conformance (about 15 in the brief) | Partly | The complete TSV has 82 distinct owner/member/reason rows, including infrequent reasons outside the printed table. Three remain, the supplied contracts `IDisposable`, `IComparable<ClearingItem>` and `IComparable<UnreadableItem>`. Mist contracts keep distinct closings for slot answers and shared defaults. |

The [abstract type spec](../../../../specs/abstract-type-unification/requirements.md)
clarification of 2026-10-21 requires `MIST0048` on a static member of a Mist
abstract. Criterion 14.8 excludes projected static CLR members from instance
slots. There is no static slot to implement after the diagnostic gate.

## Which members answer the three disputed slots?

The qualified declarations win for `Clock.Ticking.Tick()`,
`Counter.Counted.Count` and `Counter.Counted.Label`. The
[explicit closing spec](../../../../specs/explicit-closing-implementations/requirements.md)
defines a non-generic abstract's sole closing as itself. Requirements 3, 5 and
6.1–6.3 give the qualified method or property precedence at that closing.
A default becomes eligible only after qualified, mapped and plain answers
have been exhausted.

`MemberInheritance.Answers` now passes the actual receiver and closing to
the same `ConformanceAnswers` queries used by analysis. No rule changes.
A hand-built test checks all three identities, including the property with a
setter. In the sample, `Tick` lowers, `Count` reaches the refusal for `Length`
and `Label` needs a setter. The latter two are property work.

## AllFeaturesV2

Run the staged build with `MIST_STAGED_CENSUS` pointing to a fresh TSV and
pass it to `spikes/backend/staged/measure.py`. The census follows references
from successful bodies, so the population changes.

| Measure | Before | After |
| --- | ---: | ---: |
| Distinct declaration refusals | 344 | 155 |
| Reached bodies | 2,148 | 2,347 |
| Lowered bodies | 1,486 | 1,654 |
| Refused bodies | 662 | 693 |
| Reached statements | 10,436 | 10,935 |
| Lowered statements | 3,473 | 3,829 |
| Statements in refused bodies | 6,963 | 7,106 |
| Checker rejections / crashes | 0 / 0 | 0 / 0 |
| Waiting members | 71 | 75 |

The gain is 168 bodies and 356 statements. Counting occurrences by owner,
member, origin and size gives 180 added lowered bodies with 368 statements
and 12 fewer one-statement bodies on derived owners. Ten were copies now
shared with the base class. The other two, `StandardList.Leaf.Drop` and
`StandardList.RelevantShelf.Trim`, disappear behind the list layout refusals.

Remaining blockers overlap. Arrays or spans stop 157 bodies, properties
without a standalone getter 73, generic construction 61, result construction
60 and enum types 49. In `ExtensionMethods`, the body reaches a type literal
and properties. In `GenericExtensionMethods`, constraint calls, default
expressions and construction through a type parameter still stop bodies.
The declaration count also includes newly visible properties, indexers,
enums and the missing list bases.

`git diff --numstat 8663bd457` over the two implementation directories gives
501 additions and 133 deletions under `Staged/`, 125 additions and 19 deletions
under `ProgramAnalysis/`. That is 626 added lines / 356 additional lowered
statements = **1.76** per statement (474 net lines, **1.33** net). Tests,
programs and notes are excluded.

## Program observations

Run each directory under [programs](../programs) with `mist run`,
`--quiet` and each pipeline selector. These new programs exit successfully
on both pipelines and stdout matches byte for byte. Each table entry lists
the lines in order.

| Program | Observation | Output |
| --- | --- | --- |
| `DeclaredInheritance` | Private generic base storage, two subclasses, upcast and constructor delegation | `12 27 2 1 1` |
| `DeclaredNested` | Same inner name on two owners and two closings of one owner | `nested 42 7` |
| `DeclaredExtensions` | Static factory, instance method, getter, generic call and captured method group | `9 12 item 21 22` |
| `DeclaredOperators` | Implicit and explicit conversion, unary minus, addition and compound update | `8 14` |
| `DeclaredCopies` | Independent storage for a class with a private field, one constructor effect, struct round trip | `construct 42 10 8` |
| `DeclaredStack` | Mutable stack-only receiver | `9` |
| `DeclaredSlots` | A generic abstract, two qualified answers and a generic method at two types | `42 number text 12 echo` |
| `DeclaredQualified` | Qualified mutating method and getter, one default at two value closings | `1 2 77 20 30` |

Nine whole samples newly run and match standard stdout. The additional
facts probe `CompoundReceiverAlias` now prints `9` on both pipelines after
the previous refusal on a declared operator.

| Sample | First staged refusal before | Matching stdout in bytes after |
| --- | --- | ---: |
| `CastOperators` | Class inheritance on Weight | 250 |
| `ClosedOperators` | Class inheritance on Leaf | 363 |
| `FullAccessibilityModel` | Class inheritance on Square | 249 |
| `GenericTypes` | Generic construction of `IGenericContainer<Int32>` | 87 |
| `Inheritance` | Class inheritance on Dog | 570 |
| `NestedGenericTypes` | Nested type on `Box<Int32>` | 179 |
| `Newtypes` | Declared operator on Position | 461 |
| `OperatorOverloads` | Declared operator in a body | 432 |
| `TargetTypedNew` | Class inheritance on Circle | 345 |

The comparison covers the 51 original staged programs, 39 additional facts
programs and 119 standalone sample projects. All 51 original programs keep
identical exit status, stdout and stderr, including the eight refusals and
`ConstructorThatThrows` (134). Across the 209 projects all 64 prior successful
runs stay identical, as do 101 failures. Ten refusals become successful
runs. The 31 changed `MIST0736` refusals all advance past a declaration
covered here. Two pre-existing internal errors retain the same diagnostic
with shifted stack locations.

The standard `AllFeaturesV2` run matches all 112,314 bytes of the checked-in
baseline. The staged census checked every lowered body and finished stage 4.
It does not run the full sample through printing.

## Stopping conditions

| Did the task need … | Evidence |
| --- | --- |
| A language decision in a stage? | No. The door asks `MemberInheritance` for declaring receivers and closed slot answers, `ExtensionReceivers` for the block input and `CloneConversions` for matching fields. The nine hand-built Tier 1 cases exercise answers, signatures, identity and layouts. |
| A rule about an expression's surroundings? | No. The operator lookup reads the evaluation step, even for a compound write with an earlier read. Calls follow the selected run and method groups use activation. Both an ordinary call and a captured extension run in `DeclaredExtensions`. |
| A forbidden mechanism? | No. The two searches in [STAGES.md](../STAGES.md) find only `using Mist.ProgramAnalysis.Content;` outside `Facts/` and no old-emitter or thread-static references. Carriers belong to one run and use block identity. Slot keys use declaration and closing. Neither uses source positions or mutable static state. |

## Observations outside this change

- `facts/programs/ArgumentIndexerRef` already gives `MIST0423` at the start revision, checker rule 2 requires a place for `t2` and receives a value.
- `samples/DefiniteAssignment` already gives `MIST0423` at the start revision when casting `CsArray` to `CsNamed`.
