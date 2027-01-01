# MIST-4698 — Declared names

Three functions drew separate inventories from a member type. One collection
now records each name, original declaration, kind, qualifying closing and
source node. The declaration pass collects each type by identity when it
first needs it, including ancestors reached during redeclaration checks.
Nested names shed their arity when collected. The source node for a nested
body is the body itself, and a nested newtype uses its newtype declaration.

| Reader | Evidence it uses |
| --- | --- |
| `DeclarationShapeAnalyzer.DependentNameConflicts` | Fields, properties, methods and nested types, including qualified implementations and nested aliases. It checks non-pack dependent parameters in declaration order. |
| `DeclarationShapeAnalyzer.Members` | Unqualified methods, indexers, properties and fields, in that order. Ordinary type-parameter collisions use the first matching member. Inherited redeclaration checks use this view for both types and still compare overload signatures and exclude native slot fills. |
| `DuplicateNames.InType` | Unqualified fields, properties, methods and declared nested types with sites. Nested aliases are excluded. Field, property, method and nested-type order determines name-group order and breaks equal-offset ties. Within each name group the later declaration points to the first incompatible earlier declaration in source order. |

A field and a method can clash. Two methods proceed to the existing overload
check. Two nested types still use the type-declaration rules. The task calls
for a behavior-preserving refactor. There are no language corrections or
changed-output programs.

## Tests and state

- Added three Tier 1 cases covering dependent-name collisions with a nested
  alias and a qualified method, plus the duplicate check's group ordering and
  equal-offset tie. Removed no cases.
- The inherited-member case checks the collector directly. The nested newtype
  case checks the collector's name and site, including the nested body site
  and arity stripping. The Tier 2 ordinary-parameter case now includes a
  field before the matching methods in source order to check member priority.
- No added field or settable property is assigned outside its declaration or
  constructor. No tracked compiler field uses thread-static, thread-local or
  async-local state.

## Declaration probes

| Probe | Before and after |
| --- | --- |
| Method, field and overload named `Clash` | Exit 1. MIST0722 at 3:5 points to the method at 2:5. MIST0722 at 4:5 points to the field at 3:5. The JSON diagnostics match in full. |
| Dependent parameter and method named `N` | Exit 1. MIST0282 at 1:1 with the same message. |
| Ordinary type parameter and two methods named `T` | Exit 1. MIST0724 at 2:5 with the same message. |
| Two ordinary overloads of `Select` called with different signatures | Exit 0. Stdout is `3` followed by a newline and stderr is empty. |

## Compatibility

The built .NET 10 CLIs compared base `911735199` with the declaration
refactor on that base. They ran 125 sample projects, 293 staged programs,
39 staged facts programs, 15 architecture probes and four focused
declaration probes. Libraries used `mist build`, and `Testing` used
`mist test`. All 476 exit statuses and stderr streams matched.
Stdout matched byte for byte for 475 projects. `Testing` passed all five
cases on both builds, with restore time changing from 171 to 370 ms and
test time from 16 to 14 ms.

The original, refactored and rebased `AllFeaturesV2` runs each matched all
112,314 bytes of the checked-in stdout baseline, with empty stderr. On
base `c78328ce7`, the 16 architecture projects agreed with the earlier
recorded behavior after the concurrent context correction.
`PureQualifiedSlotContext` succeeded with empty stdout and stderr.
`PureQualifiedSlotContextMismatch` retained two MIST0133 and two MIST0144
findings at 4:5.

## For the owner

No open questions.
