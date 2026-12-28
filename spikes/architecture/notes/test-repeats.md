# MIST-4673 — Repeated test cases

## Calls that differed only by label

The assignability theories pass the source, destination and constant to `Assignability.Judge`. The refusal theory also distinguishes expected diagnostic codes. The four ambiguity labels all called `JudgeSelection(2)`, so that case now sits beside the zero- and one-selection cases. The pattern theory builds a plain `TypeTestPattern` and calls `PatternAnalyzer.TypeFinding` with the input type. The labels below identify rows in the previous tests.

### `AssignabilityDecisionTests.AdmittedSlotRemainsSilent`

| Retained label | Removed labels for the same call and expectation |
| --- | --- |
| `int \| void o2 = void;` | `int? o4 = void;` |
| `int c1 = opt ?? 0;` | `int c2 = opt ?? o3 ?? 0;`, `o3 ??= 1;`, `o3 ??= 1; int n = o3;`, `o3 ??= 1; { int n = o3; }`, `o3 ??= 1; o3 = 5; int n = o3;`, `int df = default;`, `int awaited = Helpers.Async();`, `foreach(int e in arr) { }` |
| `byte? ob = 2;` | `Helpers.TakeOptional(2);`, `byte? later = void; later = 2;` |
| `var bytes = new Bytes(); int ib = bytes[2]; bytes[3] = ib;` | `var keyed = new Keyed<byte>(); string ik = keyed[2];` |
| `var overloaded = new Overloaded(); string io = overloaded["a"];` | `var differing = new Differing(); string ds = differing["a"]; int di = differing[1]; differing["b"] = ds; differing[2] = di;`, `string cat = "a" + x;` |
| `int ci = color;` | `Helpers.Take(color);` |
| `Animal a = dog;` | `Animal up = Helpers.Up(dog);` |
| `var idv = Helpers.Id(1);` | `Box<int> ini = new Box<int> { Count = 1 };`, `int[] xs = [1, 2];` |
| `Level declared = priority;` | `Level.Take(priority);`, `Level[] levels = [priority];`, `Level chosen = flag switch { true => priority, false => Priority.High };`, `Priority[] priorities = [priority]; foreach(Level each in priorities) { }`, `(Priority, int) pairOfPriority = (priority, 1); (Level first, int second) = pairOfPriority;` |
| `var keyed = new Keyed<int>(); int within = keyed.Ne(3);` | `Ne<int> counted = 3;` |
| `func<int, int> f2 = y => y + 1;` | `func<int, int> mg = Helpers.Twice;`, `func<int, int> same = fn;`, `Helpers.TakeFn(y => y * 2);`, `Helpers.TakeFn(Helpers.Twice);`, `Helpers.TakeFn(fn);` |
| `long l = 1;` | `(long la, long lb) = pair;`, `foreach(long lw in arr) { }` |
| `(int, int) unnamed = named;` | `var (da, db) = named;` |
| `long[] ls = [1, 2];` | `long rl = flag switch { true => 1, false => 0 };` |
| `int z = neverDeclared;` | `Helpers.Take(neverDeclared);` |
| `return void; in a void body` | `return Log(); in a void body` |

### `AssignabilityRefusalTests.RefusedSlotKeepsItsDiagnostic`

| Retained label | Removed labels for the same call and expectation |
| --- | --- |
| `argument` | `assignment`, `async-return-value`, `coalesce-right-operand`, `coalescing-assignment`, `constructor-argument`, `constructor-chain-argument`, `enum-variant-value`, `field-initializer`, `getter-block-return`, `getter-expression-body`, `index-argument`, `index-into-a-string-with-a-string`, `index-into-an-array-with-a-string`, `lambda-block-return`, `local-initializer`, `object-initializer-value`, `property-initializer`, `return-value`, `top-level-return-of-text`, `tuple-literal` |
| `constant-outside-a-refined-indexer-base` | `constant-outside-a-refined-parameter-base` |
| `constant-out-of-range` | `enum-variant-out-of-range`, `index-into-selected-indexer` |
| `BoundConversionSelectionKeepsItsDiagnostic(2, "MIST0156")` | `foreach-element-ambiguous`, `implicit-conversion-ambiguous-between-signed-and-unsigned`, `implicit-conversion-ambiguous`, `deconstruction-element-ambiguous` |
| `index-into-a-string-with-a-long` | `index-into-an-array-with-a-long`, `numeric-narrowing`, `top-level-return-of-a-long` |
| `foreach-element` | `lambda-result`, `tuple-deconstruction-element` |
| `optional-into-its-inner` | `optional-narrowing-lost-on-void-reassignment`, `optional-read-before-coalescing-assignment` |
| `array-literal-element` | `switch-arm` |
| `unknown-into-a-local` | `unknown-into-a-parameter` |

### `PatternRefusalTests.ImpossibleTypeKeepsItsDiagnostic`

| Retained label | Removed labels for the same call and expectation |
| --- | --- |
| `conjunct-never-matches` | `negated-test-never-matches` |
| `type-test-never-matches` | `tuple-element-never-matches` |

## Cases by method

| Test method before | Test method after, if renamed | Tier | Rows before | Rows after |
| --- | --- | --- | ---: | ---: |
| `AssignabilityDecisionTests.AdmittedSlotRemainsSilent` | | 1 | 102 | 67 |
| `AssignabilityRefusalTests.RefusedSlotKeepsItsDiagnostic` | | 1 | 73 | 37 |
| `AssignabilityRefusalTests.AnUnambiguousBoundConversionRemainsSilent` | `BoundConversionSelectionKeepsItsDiagnostic` | 1 | 2 | 3 |
| `PatternRefusalTests.ImpossibleTypeKeepsItsDiagnostic` | | 1 | 9 | 7 |
| `DeclarationTierDecisionTests.TierOnAnOrdinaryTypeIsRefused` | | 1 | 100 | 12 |
| `OwnershipRefusalTests.ADisciplinedMoveRefusesTheNextMemberReadAtItsUse` | | 2 | 48 | 11 |
| `FactoryLocationBoundsTests.BothFactoryOverloadsRejectInvalidSourceBounds` | `FactoryRejectsInvalidPrimarySourceBounds` | 1 | 42 | 4 |
| `FactoryLocationBoundsTests.BothFactoryOverloadsKeepValidBoundaries` | `FactoryKeepsValidPrimaryBoundaries` | 1 | 16 | 4 |
| `FactoryRelatedLocationBoundsTests.BothFactoryOverloadsRejectInvalidRelatedBounds` | `FactoryRejectsInvalidRelatedBounds` | 1 | 42 | 4 |
| `FactoryRelatedLocationBoundsTests.BothFactoryOverloadsKeepValidRelatedBoundaries` | `FactoryKeepsValidRelatedBoundaries` | 1 | 16 | 4 |

Tier 1 drops 260 runner cases net. Tier 2 drops 37. The selection row moves within Tier 1.
The real-site tests still walk hand-built bodies and check the reported locations.

## Coverage of the old grids

Each rule below maps every discarded grid row to the retained checks of its inputs.
Different arguments in these grids can make distinct calls. The mapping follows the decision
branch and expectation, while the tables above record literal call duplicates.

- **Declaration tiers.** For an old row `(keyword, shape, position)`, use the retained
  `(keyword, class, Local)`, `(Owned, shape, Local)` and `(Owned, class, position)` rows.
  All three expect `TierOnOrdinaryType`. Each shape in the grid fails `OwnedTypes.TakesTier`,
  each keyword sets `WritesKeyword`, and none of the five positions reaches an earlier
  refusal. The separate field cases keep the priority of `LeaseField` for borrowed or
  frozen fields and the site tests keep attribution.
- **Disciplined moves.** For an old row `(shape, discipline, operation)`, use
  `(shape, Linear, initialize)`, `(struct, discipline, initialize)` and
  `(struct, Linear, operation)`. Each keeps MIST0227 on the read of `source` at column 38.
  Initialization and assignment exercise declaration and existing storage. Owned arguments,
  owned receivers, owned field stores and `Drop` each keep their own path into the move.
  The affine `Drop` row also covers the affine alternative in the consuming-receiver check.
  The replacement control still checks every shape and discipline and requires the read after
  replacement to succeed. The existing replace-expression tests still check moving the incoming
  source and the return test still checks the moved state directly.
- **Invalid primary or related bounds.** For each old `(kind, offset, length, overload)` row,
  use the retained row for the same side and kind at `(9, 0)`. The direct resolution test
  `AnInvalidSpanIsAbsentOutOfBoundsAndNeverFabricated` owns the six numeric pairs for ranges,
  including wide ends that would overflow 32-bit arithmetic. The existing
  `AHandBuiltPointThatDoesNotFitIsAbsentOutOfBoundsThroughTheFactory` explicitly retains
  `(-1, 0)`, `(9, 0)` and `(int.MaxValue, 0)` for points. The factory tests require an
  absent location, the original frames and one internal bounds error. The related test
  preserves the primary location, related roles and ordering, and valid neighbors.
- **Valid primary or related bounds.** For each old row, use the retained row for the same
  side and kind at `(8, 0)`. `AValidSpanResolvesToARangeWithDerivedLines` retains
  `(0, 1)` and `(8, 0)` for source ranges. Each factory test also checks the retained
  location and frames. Primary tests check formatter paths and line coordinates. The related
  tests check every related role and the source coordinates of mapped and key spans.
- **Factory overloads.** The range case in each of the four methods passes an
  `OriginResolution` and the other kinds use the `Location` overload. The latter delegates
  with the same location and frames. The existing mixed-fault cases retain both overloads,
  prior fault precedence, primary preservation, and one bounds error for multiple failures.

## Scope

The compiler, sample baseline, reporting sites and rule decisions have no changes in this
task. There are no correction programs, new fields or settable properties.

## For the owner

No open questions.
